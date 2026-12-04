using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;
using VidPlay.Core.Browser;

namespace VidPlay.App;

/// <summary>
/// 미니 브라우저: 주소 · 검색창, 뒤로 · 앞으로, 팝업 · 추적 차단(uBlock Origin Lite + 기본 목록 + 팝업 막기),
/// 오른쪽 URL 리스트(끌어놓기 · 붙여넣기로 추가). 재생 창과 따로 움직이고 '항상 위'를 켜고 끌 수 있다.
/// </summary>
public partial class BrowserWindow : Window
{
    private readonly AppSettings _s;
    private readonly Action _save;
    private readonly BulkCollection<BrowserUrlItem> _items = new();

    private CoreWebView2Environment? _env;
    private CoreWebView2? _core;
    private bool _loading;
    private bool _basicFilterOn;
    private bool _ubolActive;
    private int _blockedPopups;
    private int _blockedRequests;
    private WindowState _beforeFullscreen = WindowState.Normal;
    private DispatcherTimer? _infoTimer;
    private Task? _ubolTask;

    // URL 리스트에 보여 줄 페이지 제목을 받아 오는 데 쓴다 (한 번에 4개까지)
    /// <summary>제목 받기 · 링크 확인에 함께 쓰는 연결 (플레이리스트도 이것을 쓴다).</summary>
    internal static readonly HttpClient TitleHttp = CreateTitleHttp();
    private static readonly SemaphoreSlim TitleGate = new(4);
    private readonly HashSet<string> _titleTried = new(StringComparer.Ordinal);

    public static string UserDataDir =>
#if DEBUG
        // 개발 빌드 시험용: 실제 브라우저 기록(로그인 · 쿠키)을 건드리지 않고 다른 폴더로 시험한다
        Environment.GetEnvironmentVariable("VIDPLAY_BROWSER_DIR") is { Length: > 0 } testDir ? testDir :
#endif
        Path.Combine(AppSettings.LocalDir, "browser");   // 개발 빌드는 VidPlay-Dev (설치본 브라우저 기록과 따로)

    public BrowserWindow() : this(new AppSettings(), () => { }) { }   // 디자이너용

    public BrowserWindow(AppSettings settings, Action save)
    {
        _s = settings;
        _save = save;
        InitializeComponent();
        VersionBadgeText.Text = AppVersion.Label;

        foreach (var u in _s.BrowserUrls.Where(u => BrowserAddress.IsWebUrl(u.Url)))
            _items.Add(new BrowserUrlItem(u.Url, u.Title));
        UrlList.ItemsSource = _items;
        _urlReorder = new ListReorder<BrowserUrlItem>(UrlList, _items, (_, _) => SaveList());   // 끌어서 순서 바꾸기
        _items.CollectionChanged += (_, _) => UpdateListHeader();
        UpdateListHeader();
        FetchMissingTitles();

        Topmost = _s.BrowserTopmost;
        UrlPanel.IsVisible = _s.BrowserShowList;
        RestoreBounds();
        UpdatePinUi();
        UpdateListToggleUi();
        UpdateShieldUi();
        Web.SetInPrivate(_s.BrowserPrivate);   // 마지막에 고른 시크릿 모드 그대로
        UpdatePrivateUi();

        // ---- 버튼 ----
        PrivateButton.Click += (_, _) => TogglePrivate();
        BackButton.Click += (_, _) => { if (_core?.CanGoBack == true) _core.GoBack(); };
        ForwardButton.Click += (_, _) => { if (_core?.CanGoForward == true) _core.GoForward(); };
        ReloadButton.Click += (_, _) => { if (_loading) _core?.Stop(); else _core?.Reload(); };
        HomeButton.Click += (_, _) => Go(BrowserAddress.HomeUrl);
        PinButton.Click += (_, _) => { Topmost = _s.BrowserTopmost = !Topmost; _save(); UpdatePinUi(); };
        UrlCollapseButton.Click += (_, _) => SetListOpen(false);
        UrlExpandButton.Click += (_, _) => SetListOpen(true);
        ShieldToggleItem.Click += async (_, _) => { _s.BrowserShield = !_s.BrowserShield; _save(); await ApplyShieldAsync(); };
        PopupSiteItem.Click += (_, _) => TogglePopupSite();
        PopupClearItem.Click += (_, _) =>
        {
            int n = _s.BrowserPopupSites.Count;
            _s.BrowserPopupSites.Clear(); _save(); UpdateShieldUi();
            ShowInfo("shield-check", $"팝업 허용한 사이트 {n}곳을 모두 지웠습니다. 이제 모든 사이트의 팝업을 막습니다.", seconds: 5);
        };
        UBlockInstallItem.Click += (_, _) => { _s.BrowserUBlockChoice = 1; _save(); _ubolTask = PrepareUBlockAsync(force: true, quiet: false); };
        UBlockUpdateItem.Click += (_, _) => _ubolTask = PrepareUBlockAsync(force: true, quiet: false);
        InfoClose.Click += (_, _) => HideInfo();

        UrlAddButton.Click += (_, _) => AddCurrentPage();
        UrlSaveItem.Click += async (_, _) => await SaveListToFileAsync();
        UrlOpenItem.Click += async (_, _) => await OpenListFromFileAsync();
        UrlPasteButton.Click += async (_, _) => await PasteUrlsAsync();
        UrlClearButton.Click += (_, _) => { _items.Clear(); SaveList(); };
        UrlList.Tapped += OnUrlTapped;

        // ---- 주소창 ----
        AddressBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Go(AddressBox.Text); e.Handled = true; }
            else if (e.Key == Key.Escape) { AddressBox.Text = DisplayAddress(_core?.Source); Web.FocusWeb(); e.Handled = true; }
        };
        AddressBox.GotFocus += (_, _) => Dispatcher.UIThread.Post(() => AddressBox.SelectAll());

        // ---- 끌어놓기 · 단축키 ----
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetDropHover(false));
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        // ---- 웹 화면 ----
        Web.Ready += OnWebReady;
        Web.Failed += ex => ShowWebError(ex);
        Opened += async (_, _) =>
        {
            await CreateEnvironmentAsync();
            await AskUBlockOnceAsync();
        };
        Closing += (_, _) => SaveState();
    }

    // ======================================================================
    // 웹 엔진 준비
    // ======================================================================

    private async Task CreateEnvironmentAsync()
    {
        try
        {
            Directory.CreateDirectory(UserDataDir);
            var opts = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true, Language = "ko-KR" };
#if DEBUG
            // 개발 빌드 진단용: 웹 엔진에 추가 인수 (예: --enable-logging --v=1 → 사용자 폴더의 chrome_debug.log)
            if (Environment.GetEnvironmentVariable("VIDPLAY_WEBVIEW_ARGS") is { Length: > 0 } wargs) opts.AdditionalBrowserArguments = wargs;
#endif
            _env = await CoreWebView2Environment.CreateAsync(null, UserDataDir, opts);
            Web.Environment = _env;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowWebErrorText("이 PC 에 Microsoft Edge WebView2 런타임이 없습니다.\n" +
                             "Microsoft 공식 페이지에서 'WebView2 Runtime' 을 설치한 뒤 다시 열어 주세요.");
        }
        catch (Exception ex) { ShowWebError(ex); }
    }

    private async void OnWebReady(CoreWebView2Controller controller)
    {
        try
        {
            controller.AllowExternalDrop = false;   // 페이지 위에 끌어놓아도 페이지가 바뀌지 않게 (URL 리스트에 놓기)
            controller.AcceleratorKeyPressed += OnAcceleratorKey;
            var core = _core = controller.CoreWebView2;
            var st = core.Settings;
            st.AreDevToolsEnabled = false;
            st.AreHostObjectsAllowed = false;
            st.IsStatusBarEnabled = true;
            await HookVideoLinksAsync(core);   // 동영상 링크는 영상플레이어로 (BrowserWindow.VideoLinks.cs)

            core.SourceChanged += (_, _) => { DivertIfVideoPage(); OnSourceChanged(); };
            core.DocumentTitleChanged += (_, _) => OnTitleChanged();
            core.HistoryChanged += (_, _) => { BackButton.IsEnabled = core.CanGoBack; ForwardButton.IsEnabled = core.CanGoForward; };
            core.NavigationStarting += (_, e) =>
            {
                // 웹 주소가 아닌 것(파일, 프로그램 연결 등)은 열지 않는다
                if (!BrowserAddress.IsWebUrl(e.Uri) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                    && !e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; return; }
                // 동영상 주소로 가려 하면 브라우저에서 열지 않고 영상플레이어에서 재생
                if (_playVideo != null && DivertVideoNavigation(e.Uri)) { e.Cancel = true; return; }
                SetLoading(true);
            };
            core.NavigationCompleted += (_, _) => SetLoading(false);
            core.NewWindowRequested += OnNewWindowRequested;
            core.PermissionRequested += OnPermissionRequested;
            core.ContainsFullScreenElementChanged += (_, _) => SetPageFullscreen(core.ContainsFullScreenElement);
            core.WebResourceRequested += OnWebResourceRequested;

            await ApplyShieldAsync();
            // 시작 주소: 설정의 '종료 시 URL 리스트 저장' 이 켜져 있으면 마지막에 보던 주소 그대로, 꺼져 있으면 빈 페이지.
            // (마지막 주소가 동영상이면 — 예전 버전에서 보던 것 — 열 때마다 플레이어로 보내지 않게 첫 페이지로)
            string start = _pendingUrl
                ?? (!_s.KeepUrlList ? "about:blank"
                    : BrowserAddress.IsWebUrl(_s.BrowserLastUrl) && !IsVideoUrl(_s.BrowserLastUrl) ? _s.BrowserLastUrl : BrowserAddress.HomeUrl);
            _pendingUrl = null;
            core.Navigate(start);
            if (start == "about:blank") AddressBox.Focus();   // 빈 페이지면 바로 주소를 입력할 수 있게
        }
        catch (Exception ex) { ShowWebError(ex); }
    }

    private void ShowWebError(Exception ex)
    {
        Program.Log(ex.ToString());
        ShowWebErrorText("웹 화면을 열지 못했습니다.\n" + ex.Message);
    }

    private void ShowWebErrorText(string text)
    {
        Web.IsVisible = false;
        WebError.IsVisible = true;
        WebErrorText.Text = text;
    }

    // ======================================================================
    // 이동 · 주소 · 제목
    // ======================================================================

    private string? _pendingUrl;   // 웹 화면이 준비되기 전에 입력한 주소

    /// <summary>주소창 입력(주소 또는 검색어)으로 이동한다.</summary>
    public void Go(string? input)
    {
        var url = BrowserAddress.Resolve(input);
        if (url == null) { ShowInfo("x", "열 수 없는 주소입니다.", seconds: 4); return; }
        if (_core == null) { _pendingUrl = url; return; }   // 준비되면 이 주소로 시작
        _core.Navigate(url);
        Web.FocusWeb();
    }

    private static string DisplayAddress(string? src) =>
        string.IsNullOrEmpty(src) || src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ? "" : src;

    private void OnSourceChanged()
    {
        var src = _core?.Source;
        if (!AddressBox.IsFocused) AddressBox.Text = DisplayAddress(src);
        if (BrowserAddress.IsWebUrl(src) && !Web.InPrivate) _s.BrowserLastUrl = src!;   // 시크릿 모드에서 본 주소는 남기지 않는다
        UpdateShieldUi();   // 방패 메뉴의 '이 사이트 팝업 허용' 이 지금 사이트를 가리키게
        foreach (var it in _items) it.IsCurrent = SameUrl(it.Url, src);
        // 지금 보는 페이지가 리스트에 있으면 그 줄을 강조 (없으면 마지막으로 고른 줄을 그대로 둔다)
        if (_items.FirstOrDefault(i => i.IsCurrent) is { } cur && !ReferenceEquals(UrlList.SelectedItem, cur))
        {
            UrlList.SelectedItem = cur;
            UrlList.ScrollIntoView(cur);
        }
    }

    private void OnTitleChanged()
    {
        var t = _core?.DocumentTitle?.Trim();
        Title = string.IsNullOrEmpty(t) ? "미니 브라우저" : $"{t} - 미니 브라우저";
        TitleText.Text = t ?? "";   // 제목 줄: 미니 브라우저 · 버전 표 · 페이지 제목
        if (string.IsNullOrEmpty(t)) return;
        bool changed = false;
        // 제목이 비어 있는 항목만 채운다 (받아 둔 이름을 페이지 제목 "… - YouTube" 등으로 바꾸지 않게)
        foreach (var it in _items.Where(i => SameUrl(i.Url, _core?.Source) && string.IsNullOrWhiteSpace(i.Title))) { it.Title = t; changed = true; }
        if (changed) SaveList();
    }

    private static bool SameUrl(string a, string? b) =>
        b != null && string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.Ordinal);

    private void SetLoading(bool on)
    {
        _loading = on;
        ReloadIcon.Kind = on ? "x" : "arrow-clockwise";
        ToolTip.SetTip(ReloadButton, on ? "멈추기 (Esc)" : "새로 고침 (F5)");
    }

    private void SetPageFullscreen(bool on)
    {
        // 페이지 안의 영상을 전체 화면으로 하면 창도 전체 화면으로
        if (on) { _beforeFullscreen = WindowState; WindowState = WindowState.FullScreen; }
        else WindowState = _beforeFullscreen == WindowState.FullScreen ? WindowState.Normal : _beforeFullscreen;
        foreach (var c in ((Grid)Content!).Children.Where(c => Grid.GetRow((Control)c) < 3)) c.IsVisible = !on && (c != InfoBar || InfoBar.Tag is true);
        UrlPanel.IsVisible = !on && _s.BrowserShowList;
        UrlStrip.IsVisible = !on && !_s.BrowserShowList;
        ShowExitChip(on);
    }

    // ---------- 페이지 전체 화면에서 오른쪽 위 '기본 화면으로' ----------
    // 웹 페이지(WebView2)는 창 전체를 덮는 별도 화면이라 그 위에 단추를 얹을 수 없다 → 작은 창을 따로 띄운다.
    // 자리 · 크기는 영상플레이어 전체 화면의 오른쪽 위 버튼과 같게(오른쪽 12 · 위 8, 36×36).
    private Window? _exitChip;

    private void ShowExitChip(bool on)
    {
        _exitChip?.Close();
        _exitChip = null;
        if (!on) return;
        var btn = new Button { Content = new PhIcon { Kind = "corners-in" } };
        btn.Classes.Add("pb"); btn.Classes.Add("exitmode");
        ToolTip.SetTip(btn, "기본 화면으로 · 전체 화면 나가기 (Esc)");
        btn.Click += (_, _) => ExitPageFullscreen();
        var chip = _exitChip = new Window
        {
            SystemDecorations = SystemDecorations.None, CanResize = false, ShowInTaskbar = false, ShowActivated = false,
            Background = Brushes.Transparent, TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            Width = 36, Height = 36, Topmost = true, Content = btn,
        };
        // 전체 화면으로 바뀐 뒤 화면 크기를 알 수 있으니 잠깐 뒤에 자리를 잡는다
        Dispatcher.UIThread.Post(() =>
        {
            if (_exitChip != chip || Screens.ScreenFromWindow(this) is not { } scr) return;
            double k = scr.Scaling;
            chip.Position = new PixelPoint(scr.Bounds.Right - (int)Math.Round((36 + 12) * k), scr.Bounds.Y + (int)Math.Round(8 * k));
            chip.Show(this);
        }, DispatcherPriority.Background);
    }

    /// <summary>페이지 안 영상의 전체 화면을 끝내고 창도 원래대로.</summary>
    private void ExitPageFullscreen()
    {
        _ = _core?.ExecuteScriptAsync("if (document.fullscreenElement) document.exitFullscreen();");
        if (WindowState == WindowState.FullScreen) SetPageFullscreen(false);
    }

    /// <summary>URL 리스트를 펼치거나 오른쪽으로 접는다 (접으면 얇은 막대만 남음).</summary>
    private void SetListOpen(bool open)
    {
        _s.BrowserShowList = open;
        _save();
        UpdateListToggleUi();
    }

    // ======================================================================
    // 팝업 · 추적 차단
    // ======================================================================

    /// <summary>새 창(팝업) 요청: 차단이 켜져 있으면 사용자가 누른 같은 사이트 링크만 이 창에서 연다.</summary>
    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;   // 따로 창을 띄우지 않는다 (작은 창 하나로 쓰는 브라우저)
        var uri = e.Uri;
        // 새 창으로 여는 동영상 링크(가운데 클릭 등)도 영상플레이어로
        if (e.IsUserInitiated && _playVideo != null && DivertVideoNavigation(uri)) return;
        bool web = BrowserAddress.IsWebUrl(uri);
        var page = _core?.Source;
        // 팝업을 허용한 사이트: 막지 않고 진짜 팝업 창으로 연다 (로그인 · 결제 창은 원래 페이지와 이어져 있어야 동작한다)
        if (_s.BrowserShield && _env != null && PopupAllowList.IsAllowed(_s.BrowserPopupSites, page)
            && !(web && BasicBlocklist.IsBlocked(uri)))
        {
            OpenPopupWindow(e);
            return;
        }
        if (!_s.BrowserShield)
        {
            if (web) _core?.Navigate(uri);
            return;
        }
        if (web && e.IsUserInitiated && !BasicBlocklist.IsBlocked(uri) && BrowserAddress.SameSite(uri, page))
        {
            _core?.Navigate(uri);
            return;
        }
        _blockedPopups++;
        UpdateShieldUi();
        // 빈 창(about:blank)으로 여는 팝업은 사용자가 누른 것이 아니면 조용히 막는다 (누른 것이면 로그인 · 결제 창일 수 있어 알린다)
        if (!web && !e.IsUserInitiated) return;
        var site = PopupAllowList.SiteOfUrl(page);
        var host = web && Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.Host : site ?? "";
        (string, Action)? allow = site == null ? null : ("이 사이트 팝업 허용", () =>
        {
            PopupAllowList.Allow(_s.BrowserPopupSites, page); _save(); UpdateShieldUi();
            ShowInfo("shield-check", $"{site} 의 팝업을 허용했습니다. 방금 누른 버튼 · 링크를 다시 눌러 주세요.", seconds: 8);
        });
        if (web)
            ShowInfo("shield-check", $"팝업을 막았습니다: {host}", allow,
                ("이 창에서 열기", () => { HideInfo(); _core?.Navigate(uri); }), seconds: 12,
                a3: ("URL 리스트에 추가", () => { HideInfo(); AddUrls(new[] { uri }); }));
        else
            ShowInfo("shield-check", $"{site} 에서 연 팝업 창을 막았습니다.", allow, seconds: 12);
    }

    // ---------- 팝업 허용 ----------

    /// <summary>방패 메뉴: 지금 보는 사이트의 팝업을 허용하거나 허용을 푼다.</summary>
    private void TogglePopupSite()
    {
        var page = _core?.Source;
        var site = PopupAllowList.SiteOfUrl(page);
        if (site == null) return;
        bool now = PopupAllowList.IsAllowed(_s.BrowserPopupSites, page);
        if (now) PopupAllowList.Disallow(_s.BrowserPopupSites, page);
        else PopupAllowList.Allow(_s.BrowserPopupSites, page);
        _save();
        UpdateShieldUi();
        ShowInfo("shield-check", now ? $"{site} 의 팝업을 다시 막습니다." : $"{site} 의 팝업을 허용했습니다. 팝업은 따로 작은 창으로 열립니다.", seconds: 5);
    }

    /// <summary>
    /// 허용한 사이트의 팝업을 작은 팝업 창으로 연다. 같은 웹 엔진 · 같은 프로필(시크릿 모드면 시크릿)로 만들어
    /// 원래 페이지와 이어지게(window.opener) 한다. 페이지가 창을 닫으면(window.close) 팝업 창도 닫힌다.
    /// </summary>
    private void OpenPopupWindow(CoreWebView2NewWindowRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        var f = e.WindowFeatures;
        var win = new BrowserPopupWindow(_env!, Web.InPrivate, ActualThemeVariant)
        {
            Topmost = Topmost,
            Width = f.HasSize && f.Width >= 200 ? Math.Min(f.Width, 1600) : 520,
            Height = f.HasSize && f.Height >= 200 ? Math.Min(f.Height, 1200) : 640,
        };
        if (f.HasPosition) { win.WindowStartupLocation = WindowStartupLocation.Manual; win.Position = new PixelPoint((int)f.Left, (int)f.Top); }
        else win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        bool done = false;
        void Finish(CoreWebView2? core)
        {
            if (done) return;
            done = true;
            try { if (core != null) e.NewWindow = core; else e.Handled = true; }
            catch (Exception ex) { Program.Log("[browser] popup " + ex.Message); e.Handled = true; }
            deferral.Complete();
        }
        win.Ready += core => Finish(core);
        win.Closed += (_, _) => Finish(null);   // 준비 전에 닫았으면 팝업을 버린다
        win.Show(this);
        System.Diagnostics.Trace.WriteLine($"[browser] popup allowed from {PopupAllowList.SiteOfUrl(_core?.Source)}");
    }

    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        // 알림 허용 요청은 보호가 켜져 있으면 묻지 않고 거절
        if (_s.BrowserShield && e.PermissionKind == CoreWebView2PermissionKind.Notifications)
            e.State = CoreWebView2PermissionState.Deny;
    }

    /// <summary>uBlock Origin Lite 가 없을 때 쓰는 기본 차단 목록.</summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!_basicFilterOn || _env == null) return;
        if (!BasicBlocklist.IsBlocked(e.Request.Uri)) return;
        e.Response = _env.CreateWebResourceResponse(null, 403, "Blocked", "");
        _blockedRequests++;
    }

    /// <summary>설정(켜짐/꺼짐, uBlock Origin Lite 유무)에 맞춰 차단을 적용한다.</summary>
    private async Task ApplyShieldAsync()
    {
        bool on = _s.BrowserShield;
        _ubolActive = false;
        if (_core != null)
        {
            try
            {
                if (_s.BrowserUBlockChoice == 1 && UBlockLite.IsInstalled)
                    _ubolActive = await RegisterUBlockAsync(on) && on;
                else
                    await RemoveUBlockAsync();
            }
            catch (Exception ex)
            {
                Program.Log(ex.ToString());
                ShowInfo("x", "uBlock Origin Lite 를 켜지 못해 기본 차단 목록을 씁니다.", seconds: 6);
            }

            bool basic = on && !_ubolActive;
            if (basic && !_basicFilterOn) _core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            else if (!basic && _basicFilterOn) _core.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            _basicFilterOn = basic;
            System.Diagnostics.Trace.WriteLine($"[browser] shield={on} ubol={_ubolActive} basic={basic} ver={UBlockLite.CurrentVersion}");
        }
        UpdateShieldUi();
    }

    /// <summary>브라우저 프로필에 uBlock Origin Lite 를 등록(버전이 바뀌었으면 다시 등록)하고 켜거나 끈다.</summary>
    private async Task<bool> RegisterUBlockAsync(bool enable)
    {
        var ver = UBlockLite.CurrentVersion;
        if (_core == null || ver == null) return false;
        // 이 프로필 전용 사본(브라우저 데이터 폴더 안)에서 불러온다 — UBlockLite.EnsureProfileCopy 참고
        var root = Path.Combine(UserDataDir, "ubol");
        var key = ver + "|profile-copy";   // 예전(공용 폴더에서 등록)과 구별해, 업데이트 뒤 한 번 다시 등록하게
        var profile = _core.Profile;
        var all = await profile.GetBrowserExtensionsAsync();
        System.Diagnostics.Trace.WriteLine($"[browser] extensions in profile: {all.Count} " +
            string.Join(" | ", all.Select(x => $"{x.Name} ({x.Id}) on={x.IsEnabled}")));
        // 프로필에는 웹 엔진 기본 확장(Microsoft Clipboard · PDF Viewer)도 있으므로 uBlock 만 골라 다룬다
        var mine = all.Where(IsUBlock).ToList();
        if (mine.Count == 0 || _s.BrowserUBlockRegistered != key)
        {
            foreach (var x in mine) await x.RemoveAsync();
            var folder = await Task.Run(() => UBlockLite.EnsureProfileCopy(root));
            if (folder == null) return false;
            CoreWebView2BrowserExtension added;
            try { added = await profile.AddBrowserExtensionAsync(folder); }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                // 사본이 망가졌으면(색인을 쓰다 끊김 등) 새로 복사해 한 번 더
                System.Diagnostics.Trace.WriteLine($"[browser] uBlock add failed ({ex.HResult:X8}) — fresh copy and retry");
                folder = await Task.Run(() => UBlockLite.EnsureProfileCopy(root, fresh: true));
                if (folder == null) return false;
                added = await profile.AddBrowserExtensionAsync(folder);
            }
            mine = new() { added };
            _s.BrowserUBlockRegistered = key;
            _save();
            UBlockLite.RemoveOldVersions(ver);
        }
        foreach (var x in mine.Where(x => x.IsEnabled != enable)) await x.EnableAsync(enable);
        return mine.Count > 0;
    }

    private async Task RemoveUBlockAsync()
    {
        if (_core == null) return;
        foreach (var x in (await _core.Profile.GetBrowserExtensionsAsync()).Where(IsUBlock)) await x.RemoveAsync();
        if (_s.BrowserUBlockRegistered.Length > 0) { _s.BrowserUBlockRegistered = ""; _save(); }
    }

    /// <summary>uBlock Origin Lite 인지 (이름이 현지화 전 '__MSG_extName__' 로 올 수도 있어 기본 확장이 아닌 것도 본다).</summary>
    private static bool IsUBlock(CoreWebView2BrowserExtension x) =>
        x.Name.Contains("uBlock", StringComparison.OrdinalIgnoreCase)
        || (!x.Name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) && x.Name.Contains("__MSG_", StringComparison.Ordinal));


    /// <summary>처음 열 때 한 번: uBlock Origin Lite 를 받을지 묻는다. 받기로 했으면 하루 한 번 새 버전 확인.</summary>
    private async Task AskUBlockOnceAsync()
    {
        if (_s.BrowserUBlockChoice == 0)
        {
            var ok = await MainWindow.ConfirmDialogAsync(this, "팝업 · 추적 차단 준비",
                "미니 브라우저는 팝업, 추적 스크립트, 알림 요청을 막습니다.\n\n" +
                "더 정확하게 막으려면 uBlock Origin Lite(무료 공개 프로그램, 약 9MB)를 함께 씁니다. " +
                "공식 배포처(github.com/uBlockOrigin)에서 받아 두고, 이후에는 하루 한 번 새 버전을 확인합니다.\n\n" +
                "지금 받을까요? (받지 않아도 기본 차단은 동작하고, 방패 메뉴에서 나중에 받을 수 있습니다)",
                "받기", "나중에");
            _s.BrowserUBlockChoice = ok ? 1 : 2;
            _save();
            if (!ok) return;
        }
        if (_s.BrowserUBlockChoice == 1)
            _ubolTask = PrepareUBlockAsync(force: false, quiet: UBlockLite.IsInstalled);
    }

    /// <summary>uBlock Origin Lite 를 받거나 새 버전으로 바꾸고 적용한다. quiet 면 바뀌었을 때만 알린다.</summary>
    private async Task PrepareUBlockAsync(bool force, bool quiet)
    {
        if (_ubolTask is { IsCompleted: false }) return;
        try
        {
            bool had = UBlockLite.IsInstalled;
            if (!quiet) ShowInfo("download-simple", "uBlock Origin Lite 확인 중…", seconds: 0);
            var progress = new Progress<double>(p => ShowInfo("download-simple", $"uBlock Origin Lite 받는 중… {p * 100:0}%", seconds: 0));
            bool changed = await Task.Run(() => UBlockLite.InstallOrUpdateAsync(force || !had, progress));
            if (changed || !had)
            {
                await ApplyShieldAsync();
                ShowInfo("shield-check", $"uBlock Origin Lite {UBlockLite.CurrentVersion} 준비 완료. 지금 페이지에 적용하려면 새로 고침하세요.",
                    ("새로 고침", () => { HideInfo(); _core?.Reload(); }), seconds: 8);
            }
            else if (!quiet) ShowInfo("shield-check", $"uBlock Origin Lite 가 최신입니다 ({UBlockLite.CurrentVersion}).", seconds: 4);
        }
        catch (Exception ex)
        {
            Program.Log(ex.ToString());
            if (!quiet || !UBlockLite.IsInstalled)
                ShowInfo("x", "uBlock Origin Lite 를 받지 못했습니다. 기본 차단 목록을 씁니다. (" + ex.Message + ")", seconds: 8);
        }
        finally { UpdateShieldUi(); }
    }

    /// <summary>
    /// 열려 있는 웹 엔진으로 보통 프로필의 기록(쿠키 · 방문 기록 · 캐시 · 사이트 저장 정보 · 자동 완성)을 지운다.
    /// 시크릿 모드이거나 웹 화면이 아직 없으면 false (그때는 폴더를 지운다).
    /// </summary>
    public async Task<bool> ClearBrowsingDataAsync()
    {
        if (_core == null || Web.InPrivate) return false;
        try
        {
            var t = _core.Profile.ClearBrowsingDataAsync();
            return await Task.WhenAny(t, Task.Delay(5000)) == t;
        }
        catch (Exception ex) { Program.Log("[browser] clear " + ex.Message); return false; }
    }

    // ---------- 시크릿 모드 ----------

    /// <summary>시크릿 모드를 켜거나 끈다. 웹 화면을 새 프로필로 다시 만들고, 보던 페이지를 그대로 연다.</summary>
    private void TogglePrivate()
    {
        bool on = !Web.InPrivate;
        _s.BrowserPrivate = on;
        _save();
        if (_core != null)
        {
            var src = _core.Source;
            _pendingUrl = BrowserAddress.IsWebUrl(src) && !IsVideoUrl(src) ? src : "about:blank";
            _core = null;               // 새 웹 화면이 준비되면 OnWebReady 가 다시 채운다
            _basicFilterOn = false;     // 차단 필터도 새 화면에 다시 건다
            SetLoading(false);
        }
        Web.SetInPrivate(on);
        UpdatePrivateUi();
        ShowInfo("detective", on
            ? "시크릿 모드 켜짐 — 여기서 본 방문 기록 · 쿠키 · 로그인은 끄거나 창을 닫으면 남지 않습니다."
            : "시크릿 모드 꺼짐 — 보통 모드로 돌아왔습니다.", seconds: 5);
    }

    private void UpdatePrivateUi()
    {
        bool on = Web.InPrivate;
        PrivateIcon.Kind = on ? "detective-fill" : "detective";
        PrivateIcon.Foreground = on && this.TryFindResource("AccentBrush", ActualThemeVariant, out var acc) && acc is IBrush ab ? ab : Brushes.Gray;
        ToolTip.SetTip(PrivateButton, on ? "시크릿 모드 켜짐 (누르면 끔)" : "시크릿 모드 켜기 (방문 기록 · 쿠키를 남기지 않음)");
        AddressBox.Watermark = on ? "시크릿 모드 — 주소를 입력하거나 검색하세요 (Ctrl+L)" : "주소를 입력하거나 검색하세요 (Ctrl+L)";
    }

    private void UpdateShieldUi()
    {
        bool on = _s.BrowserShield;
        ShieldIcon.Kind = on ? "shield-check-fill" : "shield-check";
        ShieldIcon.Foreground = on && this.TryFindResource("AccentBrush", ActualThemeVariant, out var acc) && acc is IBrush ab ? ab : Brushes.Gray;
        var engine = !on ? "" : _ubolActive ? $"uBlock Origin Lite {UBlockLite.CurrentVersion}" : "기본 차단 목록";
        var status = on
            ? $"팝업 · 추적 차단 켜짐 · {engine} · 막은 팝업 {_blockedPopups}개" + (_basicFilterOn ? $" · 막은 요청 {_blockedRequests}개" : "")
            : "팝업 · 추적 차단 꺼짐";
        ToolTip.SetTip(ShieldButton, status);
        ShieldInfoItem.Header = status;
        ShieldToggleItem.Header = on ? "팝업 · 추적 차단 끄기" : "팝업 · 추적 차단 켜기";
        var site = PopupAllowList.SiteOfUrl(_core?.Source);
        bool allowed = PopupAllowList.IsAllowed(_s.BrowserPopupSites, _core?.Source);
        PopupSiteItem.IsVisible = on && site != null;
        PopupSiteItem.Header = allowed ? $"{site} 팝업 허용 풀기" : $"{site} 팝업 허용";
        PopupClearItem.IsVisible = on && _s.BrowserPopupSites.Count > 0;
        PopupClearItem.Header = $"팝업 허용한 사이트 모두 지우기 ({_s.BrowserPopupSites.Count}곳)";
        UBlockInstallItem.IsVisible = !UBlockLite.IsInstalled || _s.BrowserUBlockChoice != 1;
        UBlockUpdateItem.IsVisible = UBlockLite.IsInstalled && _s.BrowserUBlockChoice == 1;
    }

    // ======================================================================
    // URL 리스트
    // ======================================================================

    /// <summary>주소들을 리스트 끝에 넣는다 (이미 있는 주소는 건너뜀).</summary>
    public void AddUrls(IEnumerable<string> urls) => AddUrls(urls.Select(u => new UrlEntry(u, "")));

    /// <summary>주소(와 제목)들을 리스트 끝에 넣는다 (이미 있는 주소는 건너뜀, 비어 있던 제목은 채움).</summary>
    public void AddUrls(IEnumerable<UrlEntry> entries, int goneSkipped = 0, int dupAlready = 0, int videosSkipped = 0, string extra = "")
    {
        int dup = dupAlready;
        var known = new HashSet<string>(_items.Select(i => i.Url.TrimEnd('/')), StringComparer.Ordinal);
        var add = new List<BrowserUrlItem>();
        foreach (var e in entries)
        {
            var url = e.Url;
            if (!known.Add(url.TrimEnd('/')))
            {
                dup++;
                if (!string.IsNullOrWhiteSpace(e.Title) && _items.FirstOrDefault(i => SameUrl(i.Url, url)) is { Title: "" } old) old.Title = e.Title;
                continue;
            }
            var title = !string.IsNullOrWhiteSpace(e.Title) ? e.Title : SameUrl(url, _core?.Source) ? _core?.DocumentTitle ?? "" : "";
            add.Add(new BrowserUrlItem(url, title) { IsCurrent = SameUrl(url, _core?.Source) });
        }
        int added = add.Count;
        if (added > 0)
        {
            // 한 번에 붙여 화면을 한 번만 다시 그린다 (고른 줄은 그대로)
            var sel = UrlList.SelectedItem;
            _items.AddRange(add);
            if (sel != null) UrlList.SelectedItem = sel;
            SaveList();
            if (UrlList.SelectedItem == null && _items.FirstOrDefault(i => i.IsCurrent) is { } cur) UrlList.SelectedItem = cur;
            UrlList.ScrollIntoView(_items[^1]);
            FetchMissingTitles();
        }
        var skipped = new List<string>();
        if (goneSkipped > 0) skipped.Add($"없는 웹페이지 {goneSkipped}개");
        if (dup > 0) skipped.Add($"이미 있는 {dup}개");
        if (videosSkipped > 0) skipped.Add($"동영상 링크 {videosSkipped}개");
        var tail = skipped.Count > 0 ? $" ({string.Join(", ", skipped)}는 넣지 않음)" : "";
        if (added > 0) ShowInfo("link", $"URL 리스트에 {added}개 추가" + tail + extra, seconds: goneSkipped > 0 || videosSkipped > 0 || extra.Length > 0 ? 8 : 3);
        else if (goneSkipped > 0 || videosSkipped > 0) ShowInfo("x", $"추가할 URL 이 없습니다{tail}.", seconds: 6);
        else if (dup > 0) ShowInfo("link", "이미 URL 리스트에 있습니다.", seconds: 3);
    }

    private static HttpClient CreateTitleHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 8,
        }) { Timeout = TimeSpan.FromSeconds(12) };
        // 일반 브라우저처럼 보여야 제목이 든 진짜 페이지를 주는 사이트가 많다
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0");
        return h;
    }

    /// <summary>제목이 아직 없는 항목의 페이지 제목을 뒤에서 받아 와 채운다 (항목마다 한 번만 시도).</summary>
    private void FetchMissingTitles()
    {
        foreach (var it in _items.Where(i => string.IsNullOrWhiteSpace(i.Title)).ToList())
        {
            if (!_titleTried.Add(it.Url)) continue;
            _ = FetchTitleAsync(it);
        }
    }

    private async Task FetchTitleAsync(BrowserUrlItem it)
    {
        await TitleGate.WaitAsync();
        PageTitle.Info info;
        try { info = await PageTitle.FetchInfoAsync(TitleHttp, it.Url); }
        finally { TitleGate.Release(); }
        var title = info.Title;
        if (info.IsGone) { await Dispatcher.UIThread.InvokeAsync(() => it.IsGone = true); return; }
        if (string.IsNullOrWhiteSpace(title)) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            // 그사이 페이지를 직접 열어 제목이 생겼으면 그대로 둔다
            if (!string.IsNullOrWhiteSpace(it.Title) || !_items.Contains(it)) return;
            it.Title = title!;
            SaveList();
        });
    }

    // ---------- 파일로 저장 · 파일에서 불러오기 ----------

    private async Task AddFromFilesAsync(IReadOnlyList<string> paths, string what)
    {
        // URL 리스트는 웹페이지용: 파일 속 동영상 링크(유튜브 등)는 넣지 않는다 (동영상은 플레이어의 플레이리스트로)
        int videos = 0;
        var found = await Task.Run(() => UrlListFile.Load(paths, 1000, webPagesOnly: true, out videos));
        System.Diagnostics.Trace.WriteLine($"[browser] file urls web={found.Count} videos={videos}");
        if (found.Count == 0)
            ShowInfo("x", videos > 0 ? $"{what}에 웹페이지 URL 이 없습니다 (동영상 링크 {videos}개는 넣지 않음)." : $"{what}에서 URL 을 찾지 못했습니다.", seconds: videos > 0 ? 6 : 4);
        else
        {
            string link = UrlFile.LinkLoaded(paths);   // 파일 하나에서 불러왔으면 그 파일과 연결 → 리스트를 바꾸면 자동 저장
            using (UrlFile.Suspend()) await AddCheckedAsync(found, videos, link);
        }
    }


    /// <summary>
    /// 주소마다 페이지를 한 번 열어 보고, 없어진 페이지(404 · 410)는 빼고 넣는다.
    /// 확인하면서 받은 제목도 함께 채운다. 연결이 안 되는 것(오프라인 · 시간 초과)은 없어졌다고 단정할 수 없어 그대로 넣는다.
    /// </summary>
    private async Task AddCheckedAsync(IReadOnlyList<UrlEntry> entries, int videosSkipped = 0, string extra = "")
    {
        // 이미 리스트에 있는 주소는 확인할 필요 없이 AddUrls 가 건너뛴다
        var known = new HashSet<string>(_items.Select(i => i.Url.TrimEnd('/')), StringComparer.Ordinal);
        var todo = entries.Where(e => !known.Contains(e.Url.TrimEnd('/'))).GroupBy(e => e.Url).Select(g => g.First()).ToList();
        int dupCount = entries.Count - todo.Count;
        if (todo.Count == 0) { AddUrls(entries, videosSkipped: videosSkipped, extra: extra); return; }

        var results = new PageTitle.Info[todo.Count];
        int done = 0;
        bool finished = false;
        var gate = new SemaphoreSlim(6);
        void Progress() { if (!finished) ShowInfo("link", $"URL {todo.Count}개 확인 중… {done}/{todo.Count} (없는 웹페이지는 빼고 넣습니다)", seconds: 120); }
        Progress();
        var tasks = todo.Select(async (e, i) =>
        {
            await gate.WaitAsync();
            try { results[i] = await PageTitle.FetchInfoAsync(TitleHttp, e.Url); }
            finally
            {
                gate.Release();
                var n = Interlocked.Increment(ref done);
                if (n % 10 == 0 || n == todo.Count) Dispatcher.UIThread.Post(Progress);
            }
        });
        await Task.WhenAll(tasks);
        finished = true;   // 늦게 도착한 진행 안내가 결과 안내를 덮지 않게

        var alive = new List<UrlEntry>();
        int gone = 0;
        // 도메인이 없다는 오류는 인터넷이 끊겨도 난다 → 다른 주소 하나라도 응답했을 때(연결돼 있을 때)만 '없는 사이트'로 뺀다
        bool online = results.Any(r => r.Responded);
        for (int i = 0; i < todo.Count; i++)
        {
            if (results[i].IsGone || (online && results[i].IsNoHost)) { gone++; continue; }
            var t = string.IsNullOrWhiteSpace(todo[i].Title) ? results[i].Title ?? "" : todo[i].Title;
            alive.Add(new UrlEntry(todo[i].Url, t));
            _titleTried.Add(todo[i].Url);   // 방금 확인했으니 제목을 다시 받으러 가지 않는다
        }
        AddUrls(alive, gone, dupCount, videosSkipped, extra);
    }

    private async Task SaveListToFileAsync()
    {
        if (_items.Count == 0) { ShowInfo("x", "저장할 URL 이 없습니다.", seconds: 3); return; }
        var path = await ListFilePicker.PickSaveAsync(StorageProvider, "URL 리스트 저장", "URL 리스트");
        if (path == null) return;
        var entries = _items.Select(i => new UrlEntry(i.Url, i.Title)).ToList();
        try
        {
            await Task.Run(() => UrlListFile.Save(path, entries));
            UrlFile.LinkSaved(path);   // 이제부터 바꾸면 이 파일에 자동 저장
            ShowInfo("floppy-disk", $"URL {entries.Count}개를 '{Path.GetFileName(path)}' 에 저장했습니다. 바꾸면 이 파일에 자동 저장합니다.", seconds: 5);
        }
        catch (Exception ex) { ShowInfo("x", "저장하지 못했습니다: " + ex.Message, seconds: 6); }
    }

    private async Task OpenListFromFileAsync()
    {
        var paths = await ListFilePicker.PickOpenAsync(StorageProvider, "URL 리스트 불러오기 (지금 리스트 뒤에 추가)");
        if (paths.Count > 0) await AddFromFilesAsync(paths, "고른 파일");
    }

    private void AddCurrentPage()
    {
        if (BrowserAddress.IsWebUrl(_core?.Source)) AddUrls(new[] { _core!.Source });
    }

    private async Task PasteUrlsAsync()
    {
        string? text = null;
        try { if (Clipboard != null) text = await Clipboard.TryGetTextAsync(); } catch { }
        await AddTextUrlsAsync(BrowserAddress.ExtractUrls(text), "복사한 내용");
    }

    /// <summary>
    /// 붙여 넣기 · 링크 글자 끌어놓기로 받은 주소를 넣는다. 파일에서 불러올 때와 같은 규칙:
    /// URL 리스트는 웹페이지용이라 동영상 링크(유튜브 · 다른 동영상 사이트 · 동영상 파일 주소)는 넣지 않는다.
    /// </summary>
    private async Task AddTextUrlsAsync(IReadOnlyList<string> urls, string what)
    {
        if (urls.Count == 0) { ShowInfo("x", $"{what}에 URL 이 없습니다.", seconds: 3); return; }
        var web = urls.Where(u => !IsVideoUrl(u)).Select(u => new UrlEntry(u, "")).ToList();
        int videos = urls.Count - web.Count;
        if (web.Count == 0)
            ShowInfo("x", $"{what}에 웹페이지 URL 이 없습니다 (동영상 링크 {videos}개는 넣지 않음).", seconds: 6);
        else await AddCheckedAsync(web, videos);
    }

    private ListReorder<BrowserUrlItem>? _urlReorder;

    private ListAutoSave? _urlFile;
    /// <summary>불러온 URL 리스트 파일에 자동 저장.</summary>
    private ListAutoSave UrlFile => _urlFile ??= CreateUrlAutoSave();

    private ListAutoSave CreateUrlAutoSave()
    {
        var a = new ListAutoSave(
            () => _items.Count,
            () => _items.Select(i => new UrlEntry(i.Url, i.Title)).ToList(),
            (path, data) => UrlListFile.Save(path, (List<UrlEntry>)data),
            (msg, error) => ShowInfo(error ? "x" : "link", msg, seconds: 6));
        _items.CollectionChanged += (_, _) => a.Changed();   // 추가 · 지우기 · 끌어 옮기기 · 비우기
        Closed += (_, _) => a.Flush();
        return a;
    }

    private void OnUrlTapped(object? sender, TappedEventArgs e)
    {
        if (_urlReorder?.JustDropped == true) return;   // 끌어서 옮긴 손 떼기는 '누르기(이동)'가 아니다
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) != null) return;   // x 버튼
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is BrowserUrlItem it)
            _core?.Navigate(it.Url);
    }

    private void OnUrlRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is BrowserUrlItem it) { _items.Remove(it); SaveList(); }
        e.Handled = true;
    }

    private void UpdateListHeader()
    {
        UrlTitle.Text = _items.Count == 0 ? "URL 리스트" : $"URL 리스트 ({_items.Count})";
        UrlStripCount.Text = _items.Count > 0 ? _items.Count.ToString() : "";
        UrlDropHint.IsVisible = _items.Count == 0;
        UrlClearButton.IsEnabled = _items.Count > 0;
    }

    private void SaveList()
    {
        _s.BrowserUrls = _items.Select(i => new BrowserUrl { Url = i.Url, Title = i.Title }).ToList();
        _save();
    }

    // ---------- 끌어놓기 ----------
#pragma warning disable CS0618   // Avalonia 11.3 의 '옛 API' 경고 (11.x 에서는 그대로 동작)
    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.GetDataFormats().Any() ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.None;
        SetDropHover(true);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        SetDropHover(false);
        try
        {
            // 파일 · 폴더를 끌어놓으면 그 안의 내용을 읽어 주소를 모두 꺼낸다
            var paths = (e.Data.GetFiles() ?? Enumerable.Empty<IStorageItem>())
                .Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            System.Diagnostics.Trace.WriteLine($"[browser] drop files={paths.Count}");
            if (paths.Count > 0)
            {
                ShowInfo("link", paths.Count == 1 ? $"'{Path.GetFileName(paths[0])}' 에서 URL 을 찾는 중…" : $"파일 {paths.Count}개에서 URL 을 찾는 중…", seconds: 120);
                await AddFromFilesAsync(paths, "끌어놓은 파일");
                return;
            }
            await AddTextUrlsAsync(BrowserAddress.ExtractUrls(MainWindow.DroppedText(e.Data)), "끌어놓은 것");
        }
        catch (Exception ex)
        {
            Program.Log(ex.ToString());
            ShowInfo("x", "끌어놓은 것을 읽지 못했습니다: " + ex.Message, seconds: 6);
        }
    }
#pragma warning restore CS0618

    private void SetDropHover(bool on)
    {
        var key = on ? "DropHoverBrush" : "SidebarBrush";
        if (this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush br) UrlPanel.Background = br;
    }

    // ---------- 단축키 ----------
    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if ((ctrl && e.Key == Key.L) || e.Key == Key.F6) { FocusAddress(); e.Handled = true; }
        else if (e.Key == Key.F5) { _core?.Reload(); e.Handled = true; }
        else if (alt && e.Key == Key.Left) { if (_core?.CanGoBack == true) _core.GoBack(); e.Handled = true; }
        else if (alt && e.Key == Key.Right) { if (_core?.CanGoForward == true) _core.GoForward(); e.Handled = true; }
        else if (ctrl && e.Key == Key.V && !AddressBox.IsFocused) { e.Handled = true; await PasteUrlsAsync(); }
        else if (ctrl && e.Key == Key.S) { e.Handled = true; await SaveListToFileAsync(); }
        else if (ctrl && e.Key == Key.O) { e.Handled = true; await OpenListFromFileAsync(); }
    }

    /// <summary>웹 화면에 키보드가 있을 때도 Ctrl+L · F6 으로 주소창에 갈 수 있게.</summary>
    private void OnAcceleratorKey(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown && e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown) return;
        bool ctrl = (GetKeyState(0x11) & 0x8000) != 0;
        if ((ctrl && e.VirtualKey == 0x4C) || e.VirtualKey == 0x75)   // Ctrl+L, F6
        {
            e.Handled = true;
            Dispatcher.UIThread.Post(FocusAddress);
        }
        else if (ctrl && e.VirtualKey is 0x53 or 0x4F)   // Ctrl+S, Ctrl+O → URL 리스트 저장 · 불러오기
        {
            e.Handled = true;
            bool save = e.VirtualKey == 0x53;
            Dispatcher.UIThread.Post(async () => { if (save) await SaveListToFileAsync(); else await OpenListFromFileAsync(); });
        }
    }

    private void FocusAddress()
    {
        Activate();
        // 웹 화면(WebView2)이 윈도우 키보드 포커스를 쥐고 있으면 주소창이 골라져 보여도 글자가 웹 페이지로 간다
        // → 윈도우 포커스를 이 창으로 먼저 되돌린다.
        if (TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero) SetFocus(hwnd);
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hWnd);

    // ======================================================================
    // 알림 줄
    // ======================================================================

    private void ShowInfo(string icon, string text, (string Label, Action Run)? a1 = null, (string Label, Action Run)? a2 = null,
        int seconds = 5, (string Label, Action Run)? a3 = null)
    {
        InfoIcon.Kind = icon;
        InfoText.Text = text;
        ToolTip.SetTip(InfoText, text);   // 좁은 창에서 글이 잘려도 마우스를 올리면 다 보이게
        SetAction(InfoAction1, a1);
        SetAction(InfoAction2, a2);
        SetAction(InfoAction3, a3);
        InfoBar.Tag = true;
        InfoBar.IsVisible = WindowState != WindowState.FullScreen;
        _infoTimer?.Stop();
        if (seconds > 0)
        {
            _infoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            _infoTimer.Tick += (_, _) => HideInfo();
            _infoTimer.Start();
        }
    }

    private static void SetAction(Button b, (string Label, Action Run)? a)
    {
        b.IsVisible = a != null;
        b.Content = a?.Label;
        b.Tag = a?.Run;
        b.Click -= OnInfoAction;
        if (a != null) b.Click += OnInfoAction;
    }

    private static void OnInfoAction(object? sender, RoutedEventArgs e) => ((sender as Button)?.Tag as Action)?.Invoke();

    private void HideInfo()
    {
        _infoTimer?.Stop();
        InfoBar.Tag = false;
        InfoBar.IsVisible = false;
    }

    // ======================================================================
    // 창 상태
    // ======================================================================

    private void UpdatePinUi()
    {
        PinIcon.Kind = Topmost ? "push-pin-fill" : "push-pin";
        ToolTip.SetTip(PinButton, Topmost ? "항상 위 켜짐 (누르면 끔)" : "항상 위에 두기");
    }

    private void UpdateListToggleUi()
    {
        var full = WindowState == WindowState.FullScreen;
        UrlPanel.IsVisible = !full && _s.BrowserShowList;
        UrlStrip.IsVisible = !full && !_s.BrowserShowList;
        UrlStripCount.Text = _items.Count > 0 ? _items.Count.ToString() : "";
        ToolTip.SetTip(UrlStripCount, $"URL {_items.Count}개");
    }

    private void RestoreBounds()
    {
        var b = _s.BrowserBounds;
        if (b.Length == 4 && b[2] >= MinWidth && b[3] >= MinHeight)
        {
            Width = b[2];
            Height = b[3];
            var p = new PixelPoint(b[0], b[1]);
            if (Screens.All.Any(s => s.WorkingArea.Contains(p + new PixelPoint(40, 20))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = p;
                return;
            }
        }
        // 처음: 화면 오른쪽 아래
        if (Screens.Primary is { } scr)
        {
            var wa = scr.WorkingArea;
            double sc = scr.Scaling;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(
                wa.Right - (int)((Width + 24) * sc),
                wa.Bottom - (int)((Height + 24) * sc));
        }
    }

    private void SaveState()
    {
        if (WindowState == WindowState.Normal)
            _s.BrowserBounds = new[] { Position.X, Position.Y, (int)Width, (int)Height };
        SaveList();
    }
}

/// <summary>URL 리스트의 한 줄.</summary>
public sealed class BrowserUrlItem : INotifyPropertyChanged
{
    public BrowserUrlItem(string url, string title) { Url = url; _title = title ?? ""; }

    public string Url { get; }

    private string _title;
    public string Title
    {
        get => _title;
        set { _title = value ?? ""; Raise(nameof(Title)); Raise(nameof(Display)); Raise(nameof(Sub)); }
    }

    private bool _isCurrent;
    public bool IsCurrent
    {
        get => _isCurrent;
        set { if (_isCurrent == value) return; _isCurrent = value; Raise(nameof(IsCurrent)); Raise(nameof(Icon)); Raise(nameof(TitleWeight)); }
    }

    public string Display => string.IsNullOrWhiteSpace(Title) ? BrowserAddress.PrettyUrl(Url) : Title;
    /// <summary>아랫줄: 페이지 주소 (길면 가운데를 … 로 줄임). 제목이 없으면 윗줄이 주소라 비움.</summary>
    public string Sub => IsGone ? BrowserAddress.PrettyUrl(Url, 24) + " · 없는 페이지 (404)" : string.IsNullOrWhiteSpace(Title) ? "" : BrowserAddress.PrettyUrl(Url);

    private bool _isGone;
    /// <summary>제목을 받으려다 404 · 410 이 왔다 (채널 · 페이지가 없어짐).</summary>
    public bool IsGone
    {
        get => _isGone;
        set { if (_isGone == value) return; _isGone = value; Raise(nameof(IsGone)); Raise(nameof(Sub)); Raise(nameof(Icon)); Raise(nameof(RowOpacity)); }
    }

    public double RowOpacity => IsGone ? 0.55 : 1.0;

    private static string SiteName(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
            ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host)
            : url;
    public string Icon => IsCurrent ? "cd:globe" : IsGone ? "cd:circle-slash" : "cd:link";
    public FontWeight TitleWeight => IsCurrent ? FontWeight.SemiBold : FontWeight.Normal;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
