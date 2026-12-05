using System.Net.Http;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using VidPlay.Core.Browser;
using VidPlay.Core.Update;

namespace VidPlay.App;

/// <summary>창 껍데기: 사이드바 이동, 테마, 설정 화면, 업데이트. 재생 로직은 MainWindow.Player.cs.</summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly Dictionary<Button, (Control Page, string Title)> _nav = new();
    private bool _loading = true;
    private static readonly HttpClient Http = UpdateChecker.CreateClient();
    private readonly Version _currentVersion = new(0, 0, 0);
    private ReleaseInfo? _update;
    private bool _updateBusy;

    public MainWindow() : this(Array.Empty<string>()) { }

    /// <param name="startupFiles">명령줄 인수로 받은 경로 (exe 위에 파일을 끌어놓거나 "연결 프로그램"으로 연 경우)</param>
    public MainWindow(string[] startupFiles)
    {
        InitializeComponent();
        ClearPendingBrowserData();

        _nav[NavPlayer] = (PagePlayer, "재생");
        _nav[NavSettings] = (PageSettings, "설정");
        _nav[NavAbout] = (PageAbout, "정보");
        foreach (var b in _nav.Keys) b.Click += (s, _) => Navigate((Button)s!);
        NavBrowser.Click += (_, _) => OpenBrowser();
        Closed += (_, _) => ExitLog("main window closed");
        Closing += (_, _) =>
        {
            ExitLog("closing");
            // 화면부터 바로 감춘다 (정리 작업 — 브라우저 웹 엔진 · libvlc — 은 그 뒤에. ShutdownPlayer 참고).
            // Avalonia 의 Hide()/IsVisible 을 쓰면 닫는 과정이 꼬여 프로세스가 몇십 초 남으므로 윈도우 API 로 화면에서만 감춘다.
            HideNative(TopLevel.GetTopLevel(Overlay));   // 영상 위 컨트롤 창 (따로 뜬 투명 창)
            HideNative(_browser);
            HideNative(this);
            _browser?.Close();
        };

        ThemeButton.Click += (_, _) => ToggleTheme();
        ActualThemeVariantChanged += (_, _) => UpdateThemeIcon();
        BuildShortcutTable();
        LoadSettingsToUi();
        HookSettings();
        ApplyTheme();
        UpdateThemeIcon();

        var ver = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        SetWindowTitle(null);
        VersionBadgeText.Text = AppVersion.Label;
        VersionText.Text = AppVersion.Label;
        CurrentVersionText.Text = AppVersion.Label;
        UpdateChecker.TryParseVersion(ver, out _currentVersion);
        UpdateBadge.Click += (_, _) => Navigate(NavSettings);
        CheckUpdateButton.Click += async (_, _) => await CheckForUpdateAsync(silent: false);
        InstallUpdateButton.Click += async (_, _) => { if (_update != null) await ShowUpdateWindowAsync(_update, offerSkip: false); };

        InitPlayer(startupFiles);
        _loading = false;

        // 창이 화면에 뜬 뒤에 확인해야 업데이트 창을 이 창 위에 띄울 수 있다.
        if (_settings.AutoCheckUpdates) Opened += (_, _) => _ = CheckForUpdateAsync(silent: true);

        // 지난 업데이트 때 받은 설치 파일(약 57MB)은 설치가 끝나면 필요 없다 → 시작할 때 지운다
        _ = Task.Run(() =>
        {
            try
            {
                var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "VidPlay-update");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, recursive: true);
            }
            catch { /* 아직 쓰는 중이면 다음에 지운다 */ }
        });
    }

    // ---------- 미니 브라우저 ----------
    private BrowserWindow? _browser;

    /// <summary>미니 브라우저 창을 연다. 이미 열려 있으면 앞으로 가져온다.</summary>
    private void OpenBrowser()
    {
        if (_browser is { } b)
        {
            if (b.WindowState == WindowState.Minimized) b.WindowState = WindowState.Normal;
            b.Activate();
            return;
        }
        _browser = new BrowserWindow(_settings, SaveSettings);
        _browser.SetVideoHandler(PlayFromBrowser);   // 브라우저에서 누른 동영상 링크는 여기서 재생
        _browser.Closed += (_, _) => _browser = null;
        _browser.Show();
    }

    // ---------- 네비게이션 ----------
    private void Navigate(Button target)
    {
        foreach (var (btn, (page, title)) in _nav)
        {
            bool active = btn == target;
            btn.Classes.Set("active", active);
            // 설정 · 정보 화면은 부드럽게 나타나게 (재생 화면은 영상 창이라 그대로)
            if (page == PagePlayer) page.IsVisible = active;
            else if (active != page.IsVisible) SetShown(page, active, fade: active);
            if (active) PageTitle.Text = page == PagePlayer ? (CurrentTitle ?? title) : title;
        }
        // 영상 위 컨트롤은 별도 창(덮개)이라 부모 페이지를 숨겨도 남는다. 영상 영역 자체를 숨겨야 같이 사라진다.
        // (재생은 계속되고 소리도 나온다. 돌아오면 다시 보인다)
        Video.IsVisible = PagePlayer.IsVisible;
        if (Video.IsVisible && _hasMedia && _mp.Hwnd == IntPtr.Zero)
            Dispatcher.UIThread.Post(() => { Video.MediaPlayer = null; Video.MediaPlayer = _mp; }, DispatcherPriority.Background);
        WidenForPage();
        UpdateChrome();
        if (target == NavSettings) RefreshBrowserDataSize();
    }

    // ---------- 미니 브라우저 기록 (설정 > 종료) ----------

    /// <summary>설정 화면의 '지금 지우기' 옆 글에 브라우저 기록이 차지하는 크기를 보인다 (파일이 많아 백그라운드에서 센다).</summary>
    private async void RefreshBrowserDataSize()
    {
        long bytes = await Task.Run(() => BrowserData.SizeOf(BrowserWindow.UserDataDir));
        BrowserDataText.Text = (bytes > 0 ? $"지금 쌓인 기록 {BrowserData.FormatSize(bytes)}. " : "지금 쌓인 기록이 없습니다. ")
            + "켜면 프로그램을 끌 때마다 지워 사이트 로그인도 풀립니다.";
        BrowserClearNowButton.IsEnabled = bytes > 0;
    }

    /// <summary>
    /// '지금 지우기': 미니 브라우저가 열려 있으면 웹 엔진에게 기록을 지우게 하고(창은 그대로),
    /// 아니면 기록 폴더를 통째로 지운다. 웹 엔진이 아직 파일을 쥐고 있으면 프로그램을 끌 때 마저 지운다.
    /// </summary>
    private async Task ClearBrowserDataNowAsync()
    {
        if (!await ConfirmDialogAsync(this, "미니 브라우저 기록 지우기",
                "쿠키 · 방문 기록 · 캐시 · 사이트 저장 정보를 지웁니다.\n사이트 로그인도 풀립니다.", "지우기"))
            return;
        BrowserClearNowButton.IsEnabled = false;
        bool viaEngine = _browser != null && await _browser.ClearBrowsingDataAsync();
        bool ok = viaEngine || await Task.Run(() => BrowserData.TryClear(BrowserWindow.UserDataDir, TimeSpan.FromSeconds(1)));
        if (!ok) { _settings.BrowserClearPending = true; SaveSettings(); }   // 끌 때(ClearBrowserDataOnExit) 마저 지운다
        ShowToast(ok ? "trash" : "x", ok ? "미니 브라우저 기록을 지웠습니다" : "웹 엔진이 쓰고 있는 파일은 프로그램을 끌 때 지웁니다");
        RefreshBrowserDataSize();
    }

    /// <summary>시작할 때: 지난번 끝낼 때 못 지운 브라우저 기록이 있으면 브라우저를 열기 전에 지운다.</summary>
    private void ClearPendingBrowserData()
    {
        if (!_settings.BrowserClearPending) return;
        if (BrowserData.TryClear(BrowserWindow.UserDataDir, TimeSpan.FromSeconds(1)))
        {
            _settings.BrowserClearPending = false;
            _settings.Save();
        }
    }

    /// <summary>끝낼 때: 설정이 켜져 있으면 브라우저 기록을 지운다. 웹 엔진이 아직 파일을 쥐고 있어 못 지우면 다음 시작 때.</summary>
    private void ClearBrowserDataOnExit()
    {
        if (!_settings.BrowserClearOnExit && !_settings.BrowserClearPending) return;
        // 이번에 브라우저를 열지 않았으면 바로 지워진다. 열었으면 웹 엔진이 앱이 끝날 때까지 파일을 쥐고 있어
        // (몇 초를 기다려도 안 놓음) 앱이 끝난 뒤 정리 작업(Program.RunBrowserDataCleaner)이 지운다.
        bool ok = BrowserData.TryClear(BrowserWindow.UserDataDir);
        if (!ok)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!,
                    $"{Program.ClearBrowserDataArg} {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception ex) { Program.Log("[browser] clear helper " + ex.Message); }
        }
        ExitLog($"browser data cleared={ok}" + (ok ? "" : " → after exit"));
        // 혹시 정리 작업도 못 지우면 다음 시작 때 브라우저를 열기 전에 지운다
        if (_settings.BrowserClearPending != !ok) { _settings.BrowserClearPending = !ok; _settings.Save(); }
    }

    // ---------- 테마 ----------
    private void ApplyTheme()
    {
        Application.Current!.RequestedThemeVariant = _settings.Theme switch
        {
            1 => ThemeVariant.Light,
            2 => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    /// <summary>다크일 때는 해(라이트로 전환), 라이트일 때는 달(다크로 전환) 아이콘.</summary>
    private void UpdateThemeIcon() =>
        ThemeIcon.Kind = ActualThemeVariant == ThemeVariant.Dark ? "sun" : "moon";

    private void ToggleTheme()
    {
        bool isDark = ActualThemeVariant == ThemeVariant.Dark;
        _settings.Theme = isDark ? 1 : 2;
        ThemeCombo.SelectedIndex = _settings.Theme;   // 선택 변경 핸들러가 적용·저장
    }

    // ---------- 설정 ----------
    private static readonly int[] SeekChoices = { 5, 10, 15, 30 };
    private static readonly string[] EncChoices = { "", "UTF-8", "CP949", "SHIFT_JIS", "GBK", "BIG5" };
    private static readonly float[] HoldChoices = { 1.5f, 2f, 3f };
    private static readonly int[] YtHeights = { 0, 2160, 1440, 1080, 720, 480, 360 };
    private static readonly (string Hex, string Name)[] SubColors =
    {
        ("#FFFFFF", "흰색"), ("#FFE14D", "노랑"), ("#7CE8FF", "하늘"), ("#9BF27A", "연두"), ("#FFB3D9", "분홍"), ("#FF9A3C", "주황"),
    };

    /// <summary>자막 글자색 견본 버튼들.</summary>
    private void BuildColorSwatches()
    {
        SubColorPanel.Children.Clear();
        foreach (var (hex, name) in SubColors)
        {
            bool sel = string.Equals(hex, _settings.SubtitleColor, StringComparison.OrdinalIgnoreCase);
            var b = new Button
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(0),
                Background = new SolidColorBrush(Color.Parse(hex)),
                BorderBrush = sel ? (IBrush)this.FindResource("AccentBrush")! : new SolidColorBrush(Color.FromArgb(80, 128, 128, 128)),
                BorderThickness = new Thickness(sel ? 3 : 1),
            };
            ToolTip.SetTip(b, name);
            b.Click += (_, _) =>
            {
                _settings.SubtitleColor = hex;
                BuildColorSwatches();
                ApplySubtitleStyle();
                SaveSettings();
            };
            SubColorPanel.Children.Add(b);
        }
    }

    private void LoadSettingsToUi()
    {
        ThemeCombo.SelectedIndex = Math.Clamp(_settings.Theme, 0, 2);
        ResumeCheck.IsChecked = _settings.ResumePlayback;
        SaveRecentCheck.IsChecked = _settings.SaveRecent;
        KeepPlaylistCheck.IsChecked = _settings.KeepPlaylist;
        MultiInstanceCheck.IsChecked = _settings.AllowMultipleInstances;
        KeepUrlListCheck.IsChecked = _settings.KeepUrlList;
        BrowserClearCheck.IsChecked = _settings.BrowserClearOnExit;
        AutoNextCheck.IsChecked = _settings.AutoPlayNext;
        AutoFolderCheck.IsChecked = _settings.AutoQueueFolder;
        SeekCombo.SelectedIndex = Math.Max(0, Array.IndexOf(SeekChoices, _settings.SeekSeconds));
        HwCheck.IsChecked = _settings.HardwareDecoding;
        SubEncCombo.SelectedIndex = Math.Max(0, Array.IndexOf(EncChoices, _settings.SubtitleEncoding));
        AutoSubCheck.IsChecked = _settings.AutoLoadSubtitles;
        SubSizeSlider.Value = Math.Clamp(_settings.SubtitleScale, 50, 250);
        SubPosSlider.Value = Math.Clamp(_settings.SubtitleBottom, 0, 40);
        SubOutlineCheck.IsChecked = _settings.SubtitleOutline;
        SubBoxCheck.IsChecked = _settings.SubtitleBox;
        HoldSpeedCombo.SelectedIndex = Math.Max(0, Array.IndexOf(HoldChoices, _settings.HoldSpeed));
        YtQualityCombo.SelectedIndex = Math.Max(0, Array.IndexOf(YtHeights, _settings.YouTubeMaxHeight));
        YtAudioCombo.SelectedIndex = string.IsNullOrEmpty(_settings.YouTubeAudioLang) ? 0 : 1;
        YtSubCombo.SelectedIndex = Math.Clamp(_settings.YouTubeSubMode, 0, 2);
        YtH264Check.IsChecked = _settings.YouTubePreferH264;
        SkipSponsorCheck.IsChecked = _settings.SkipSponsors;
        FitWindowCheck.IsChecked = _settings.FitWindowToVideo;
        BuildColorSwatches();
        ApplySubtitleStyle();
        ShotFolderBox.Text = _settings.EffectiveScreenshotFolder;
        AutoUpdateCheck.IsChecked = _settings.AutoCheckUpdates;
        SettingsPathText.Text = "설정 파일: " + AppSettings.FilePath;
    }

    private void HookSettings()
    {
        ThemeCombo.SelectionChanged += (_, _) =>
        {
            _settings.Theme = ThemeCombo.SelectedIndex;
            ApplyTheme();
            SaveSettings();
        };
        KeepPlaylistCheck.IsCheckedChanged += (_, _) => { _settings.KeepPlaylist = KeepPlaylistCheck.IsChecked == true; SaveSettings(); };
        MultiInstanceCheck.IsCheckedChanged += (_, _) => { _settings.AllowMultipleInstances = MultiInstanceCheck.IsChecked == true; SaveSettings(); };
        KeepUrlListCheck.IsCheckedChanged += (_, _) => { _settings.KeepUrlList = KeepUrlListCheck.IsChecked == true; SaveSettings(); };
        BrowserClearCheck.IsCheckedChanged += (_, _) => { _settings.BrowserClearOnExit = BrowserClearCheck.IsChecked == true; SaveSettings(); };
        BrowserClearNowButton.Click += async (_, _) => await ClearBrowserDataNowAsync();
        ResumeCheck.IsCheckedChanged +=(_, _) => { _settings.ResumePlayback = ResumeCheck.IsChecked == true; SaveSettings(); };
        SaveRecentCheck.IsCheckedChanged += (_, _) =>
        {
            _settings.SaveRecent = SaveRecentCheck.IsChecked == true;
            if (!_settings.SaveRecent)
            {
                // 안 함: 지금까지 남은 최근 재생 목록과 유튜브 제목 기록도 지운다.
                _settings.Recent.Clear();
                _settings.OnlineTitles.Clear();
                RefreshRecent();
            }
            SaveSettings();
        };
        AutoNextCheck.IsCheckedChanged += (_, _) => { _settings.AutoPlayNext = AutoNextCheck.IsChecked == true; SaveSettings(); };
        AutoFolderCheck.IsCheckedChanged += (_, _) => { _settings.AutoQueueFolder = AutoFolderCheck.IsChecked == true; SaveSettings(); };
        SeekCombo.SelectionChanged += (_, _) =>
        {
            if (SeekCombo.SelectedIndex >= 0) _settings.SeekSeconds = SeekChoices[SeekCombo.SelectedIndex];
            SaveSettings();
        };
        HwCheck.IsCheckedChanged += (_, _) => { _settings.HardwareDecoding = HwCheck.IsChecked == true; SaveSettings(); };
        SubEncCombo.SelectionChanged += (_, _) =>
        {
            if (SubEncCombo.SelectedIndex >= 0) _settings.SubtitleEncoding = EncChoices[SubEncCombo.SelectedIndex];
            SaveSettings();
        };
        AutoSubCheck.IsCheckedChanged += (_, _) => { _settings.AutoLoadSubtitles = AutoSubCheck.IsChecked == true; SaveSettings(); };
        SubSizeSlider.ValueChanged += (_, _) => { _settings.SubtitleScale = (int)SubSizeSlider.Value; ApplySubtitleStyle(); SaveSettings(); };
        SubPosSlider.ValueChanged += (_, _) => { _settings.SubtitleBottom = (int)SubPosSlider.Value; ApplySubtitleStyle(); SaveSettings(); };
        SubOutlineCheck.IsCheckedChanged += (_, _) => { _settings.SubtitleOutline = SubOutlineCheck.IsChecked == true; ApplySubtitleStyle(); SaveSettings(); };
        SubBoxCheck.IsCheckedChanged += (_, _) => { _settings.SubtitleBox = SubBoxCheck.IsChecked == true; ApplySubtitleStyle(); SaveSettings(); };
        HoldSpeedCombo.SelectionChanged += (_, _) =>
        {
            if (HoldSpeedCombo.SelectedIndex >= 0) _settings.HoldSpeed = HoldChoices[HoldSpeedCombo.SelectedIndex];
            SaveSettings();
        };
        // 유튜브 기본값: 다음 영상부터 적용 (지금 보는 영상은 톱니바퀴 메뉴로)
        YtQualityCombo.SelectionChanged += (_, _) =>
        {
            if (YtQualityCombo.SelectedIndex < 0) return;
            _settings.YouTubeMaxHeight = YtHeights[YtQualityCombo.SelectedIndex];
            if (!_loading) _ytMaxHeight = _settings.YouTubeMaxHeight;
            SaveSettings();
        };
        YtAudioCombo.SelectionChanged += (_, _) =>
        {
            _settings.YouTubeAudioLang = YtAudioCombo.SelectedIndex == 1 ? "ko" : "";
            if (!_loading) _ytAudioLang = _settings.YouTubeAudioLang;
            SaveSettings();
        };
        YtSubCombo.SelectionChanged += (_, _) => { if (YtSubCombo.SelectedIndex >= 0) _settings.YouTubeSubMode = YtSubCombo.SelectedIndex; SaveSettings(); };
        YtH264Check.IsCheckedChanged += (_, _) => { _settings.YouTubePreferH264 = YtH264Check.IsChecked == true; SaveSettings(); };
        SkipSponsorCheck.IsCheckedChanged += (_, _) => { _settings.SkipSponsors = SkipSponsorCheck.IsChecked == true; SaveSettings(); };
        FitWindowCheck.IsCheckedChanged += (_, _) =>
        {
            _settings.FitWindowToVideo = FitWindowCheck.IsChecked == true;
            if (!_settings.FitWindowToVideo && _portraitFit) RestoreLandscape();
            _fitRatio = 0;   // 다음 영상에서 창을 다시 맞추도록
            SaveSettings();
        };
        AutoUpdateCheck.IsCheckedChanged += (_, _) => { _settings.AutoCheckUpdates = AutoUpdateCheck.IsChecked == true; SaveSettings(); };
        BrowseShotButton.Click += async (_, _) => await BrowseShotFolderAsync();
    }

    // 설정 저장은 1초 모아서 한 번에 (휠로 볼륨을 여러 번 바꿔도 파일은 한 번만 씀). 끌 때는 ShutdownPlayer 가 바로 저장한다.
    private DispatcherTimer? _saveTimer;
    private void SaveSettings()
    {
        if (_loading) return;
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => { _saveTimer!.Stop(); _settings.Save(); });
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private async Task BrowseShotFolderAsync()
    {
        var res = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "스크린샷을 저장할 폴더 선택" });
        var path = res.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;
        _settings.ScreenshotFolder = path;
        ShotFolderBox.Text = path;
        SaveSettings();
    }

    // ---------- 단축키 표 (정보 화면) ----------
    private void BuildShortcutTable()
    {
        var rows = new (string Key, string What)[]
        {
            ("Space / K", "재생 · 일시정지"),
            ("← / →", "설정한 간격만큼 뒤로 · 앞으로"),
            ("J / L", "10초 뒤로 · 앞으로"),
            ("↑ / ↓  ·  마우스 휠", "볼륨 올리기 · 내리기"),
            ("M", "음소거"),
            ("F  ·  더블클릭", "전체 화면 (Esc 로 나가기)"),
            ("T  ·  I", "극장 모드  ·  미니 플레이어"),
            ("C", "자막 켜기 · 끄기"),
            ("0 ~ 9  ·  Home / End", "영상의 0%~90% 위치로 · 처음 · 끝"),
            (", / .", "한 프레임 뒤로 · 앞으로 (일시정지 중)"),
            ("Shift+< / Shift+>", "재생 속도 느리게 · 빠르게"),
            ("Shift+N / Shift+P", "다음 · 이전 영상"),
            ("P  ·  Q  ·  Ctrl+O", "스크린샷  ·  플레이리스트 보이기  ·  파일 열기"),
            ("Ctrl+V / Ctrl+Shift+V", "동영상 링크 재생 · 플레이리스트에 추가"),
        };
        while (KeyGrid.RowDefinitions.Count < rows.Length) KeyGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < rows.Length; i++)
        {
            var k = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3), Margin = new Thickness(0, 3, 10, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = rows[i].Key, FontWeight = FontWeight.SemiBold, FontSize = 13 },
            };
            k.Bind(Border.BackgroundProperty, this.GetResourceObservable("SurfaceAltBrush"));   // 테마 전환을 따라간다
            var w = new TextBlock { Text = rows[i].What, VerticalAlignment = VerticalAlignment.Center };
            w.Classes.Add("muted");
            Grid.SetRow(k, i); Grid.SetColumn(k, 0);
            Grid.SetRow(w, i); Grid.SetColumn(w, 1);
            KeyGrid.Children.Add(k);
            KeyGrid.Children.Add(w);
        }
    }

    // ---------- 업데이트 ----------
    /// <param name="silent">true 면 시작 시 자동 확인: 새 버전이 있을 때만 창을 띄우고, 오류는 조용히 무시한다.</param>
    private async Task CheckForUpdateAsync(bool silent)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        if (!silent) UpdateStatus.Text = "확인하는 중…";
        ReleaseInfo? found = null;
        try
        {
            var rel = await UpdateChecker.FetchLatestAsync(Http);
            if (rel != null && UpdateChecker.IsNewer(rel.Version, _currentVersion, AppVersion.IsDev))
            {
                found = rel;
                _update = rel;
                ToolTip.SetTip(UpdateBadge, $"새 버전 {rel.Tag} — 누르면 설정에서 업데이트");
                UpdateBadge.IsVisible = true;
                UpdateStatus.Text = $"새 버전 {rel.Tag} 이(가) 있습니다. (현재 {AppVersion.Label})";
                InstallUpdateButton.Content = "업데이트 창 열기";
                InstallUpdateButton.IsVisible = true;
            }
            else if (!silent)
            {
                UpdateStatus.Text = "최신 버전을 사용 중입니다.";
            }
        }
        catch (Exception ex)
        {
            if (!silent) UpdateStatus.Text = "업데이트를 확인하지 못했습니다. 인터넷 연결을 확인해 주세요. (" + ex.Message + ")";
        }
        finally
        {
            _updateBusy = false;
            CheckUpdateButton.IsEnabled = true;
        }

        // 자동 확인에서는 '건너뛴 버전'이면 창을 띄우지 않는다. (상단의 '새 버전' 버튼은 계속 보인다)
        if (found != null && !(silent && found.Tag == _settings.SkippedVersion))
            await ShowUpdateWindowAsync(found, offerSkip: silent);
    }

    private async Task ShowUpdateWindowAsync(ReleaseInfo rel, bool offerSkip)
    {
        var w = new UpdateWindow(rel, _currentVersion, Http, offerSkip);
        await w.ShowDialog(this);
        if (w.Skipped) { _settings.SkippedVersion = rel.Tag; SaveSettings(); }
    }
}

public partial class MainWindow
{
    private const string AppName = "영상플레이어";

    /// <summary>
    /// 창 제목. 작업 표시줄에는 "영상 제목 - 영상플레이어 Ver 0.1.1 (Build 20)",
    /// 창 맨 위 제목 줄에는 "영상플레이어 [Ver 0.1.1 · Build 20] 영상 제목" 순서 (제목은 버전 표 오른쪽).
    /// </summary>
    private void SetWindowTitle(string? videoTitle)
    {
        bool none = string.IsNullOrWhiteSpace(videoTitle);
        Title = (none ? AppName : $"{videoTitle} - {AppName}") + " " + AppVersion.Short;
        TitleText.Text = none ? "" : videoTitle;
    }
}
