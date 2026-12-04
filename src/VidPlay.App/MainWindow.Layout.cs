using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;

namespace VidPlay.App;

/// <summary>
/// 영상 방향에 맞춘 화면 배치.
/// 세로 영상(세로 드라마, 쇼츠 등)이면 창을 세로로 길게 바꾸고 대기열을 접는다.
/// 가로 영상이 오면 원래 창 크기로 돌아간다. 자막 크기·위치도 실제 영상 영역에 맞춘다.
/// </summary>
public partial class MainWindow
{
    private int _videoW, _videoH;
    private bool _portraitFit;          // 세로 영상에 맞춰 창을 바꿔 놓은 상태
    private bool _portraitQueue;        // 세로 배치에서 대기열을 펼쳤는지
    private (double W, double H, PixelPoint Pos, double MinW, bool Queue)? _beforePortrait;   // Queue: 그때 플레이리스트가 펼쳐져 있었는지

    private bool IsPortraitVideo => _videoW > 0 && _videoH > _videoW * 1.05;
    /// <summary>세로 영상에 맞춘 배치(세로 창 · 세로 최대화 · 세로 전체 화면)를 쓸지.</summary>
    private bool UsePortraitLayout => IsPortraitVideo && _settings.FitWindowToVideo;

    private bool _portraitFull;       // 세로 전체 화면 중 (테두리 없는 세로 창)
    private bool _switchingShape;     // 세로 ↔ 가로 전체 화면을 바꾸는 중 (창 이동 애니메이션 없이)
    private bool _portraitMaxed;      // 세로 최대화 중
    private bool _portraitMaxFromMaximized;
    private double _fitRatio;            // 창을 마지막으로 맞춘 영상 비율 (폭/높이). 0 = 아직   // 그 세로 최대화가 '가로 영상 때 최대화해 둔 창'에서 온 것인지
    private (double W, double H, PixelPoint Pos, double MinW, double MinH)? _beforePortraitFull, _beforePortraitMax;

    /// <summary>세로 영상 전체 화면: 테두리 없는 창을 화면 높이 가득, 영상 비율 폭으로 가운데에 둔다.</summary>
    private void EnterPortraitFullscreen()
    {
        if (Screens.ScreenFromWindow(this) is not { } scr) { WindowState = WindowState.FullScreen; return; }
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        _beforePortraitFull = (Width, Height, Position, MinWidth, MinHeight);
        _portraitFull = true;
        var b = scr.Bounds;
        double s = DesktopScaling;
        double h = b.Height / s;
        double w = Math.Round(h * _videoW / _videoH);
        SystemDecorations = SystemDecorations.None;
        Topmost = true;   // 작업 표시줄 위로
        MinWidth = 100; MinHeight = 100;
        MoveWindow(w, h, new PixelPoint(b.X + (int)((b.Width - w * s) / 2), b.Y));
    }

    // ---------- 창 크기 · 위치를 부드럽게 ----------
    private int _winAnimSerial;
    private static readonly TimeSpan WindowAnimTime = TimeSpan.FromMilliseconds(260);

    /// <summary>
    /// 창 크기 · 위치를 0.26초 동안 부드럽게 바꾼다(빨리 시작해 천천히 멈춤).
    /// 도중에 다른 이동이 오면 그쪽으로 이어서 간다. 움직이는 동안 채우기 · 제목 크기 계산은 미뤘다가 끝에 한 번.
    /// </summary>
    /// <summary>진행 중인 창 이동을 멈춘다 (전체 화면으로 바꾸기 직전 등).</summary>
    private void StopWindowAnimation() => _winAnimSerial++;

    private void MoveWindow(double w, double h, PixelPoint? pos, bool animate = true)
    {
        int serial = ++_winAnimSerial;
        if (!animate)
        {
            Width = w; Height = h;
            if (pos is { } pp) Position = pp;
            return;
        }
        double w0 = Width, h0 = Height;
        var p0 = Position;
        var p1 = pos ?? p0;
        if (Math.Abs(w - w0) < 1 && Math.Abs(h - h0) < 1 && p1 == p0) return;
        if (WindowState != WindowState.Normal) { Width = w; Height = h; if (pos != null) Position = p1; return; }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool fullAtStart = _portraitFull;
        _chromeAnimating++;
        var t = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        t.Tick += (_, _) =>
        {
            // 새 이동이 이어받았거나, 그사이 전체 화면 · 최대화 · 최소화로 바뀌었으면 멈춘다 (그 창을 건드리면 엉뚱한 크기 · 위치가 된다)
            if (serial != _winAnimSerial || WindowState != WindowState.Normal || _portraitFull != fullAtStart)
            {
                t.Stop();
                if (--_chromeAnimating == 0) { UpdateFill(); FitTitles(); ApplySubtitleStyle(); }
                return;
            }
            double k = Math.Min(1, sw.Elapsed.TotalMilliseconds / WindowAnimTime.TotalMilliseconds);
            double e = 1 - Math.Pow(1 - k, 3);
            Width = w0 + (w - w0) * e;
            Height = h0 + (h - h0) * e;
            Position = new PixelPoint((int)Math.Round(p0.X + (p1.X - p0.X) * e), (int)Math.Round(p0.Y + (p1.Y - p0.Y) * e));
            if (k < 1) return;
            t.Stop();
            if (--_chromeAnimating == 0) { UpdateFill(); FitTitles(); ApplySubtitleStyle(); }
        };
        t.Start();
    }

    /// <summary>창 바깥 테두리 두께(실제 픽셀). 위치 계산에 쓴다.</summary>
    private (int W, int H) FrameExtraPx()
    {
        double s = DesktopScaling;
        var f = FrameSize ?? ClientSize;
        return ((int)Math.Max(0, (f.Width - ClientSize.Width) * s), (int)Math.Max(0, (f.Height - ClientSize.Height) * s));
    }

    private void ExitPortraitFullscreen()
    {
        _portraitFull = false;
        SystemDecorations = SystemDecorations.Full;
        Topmost = false;
        if (_beforePortraitFull is { } p)
        {
            MinWidth = p.MinW; MinHeight = p.MinH;
            MoveWindow(p.W, p.H, p.Pos, animate: !_switchingShape);   // 영상 모양이 바뀌어 다시 전체 화면으로 갈 때는 바로
        }
        _beforePortraitFull = null;
        if (_stateBeforeFull == WindowState.Maximized && !UsePortraitLayout) WindowState = WindowState.Maximized;
    }

    /// <summary>세로 영상 최대화: 작업 영역 높이 가득 채우는 세로 창. 한 번 더 누르면 원래 크기.</summary>
    private void TogglePortraitMaximize()
    {
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        if (Screens.ScreenFromWindow(this)?.WorkingArea is not { } area) return;
        if (_portraitMaxed && _beforePortraitMax is { } p)
        {
            _portraitMaxed = false;
            _beforePortraitMax = null;
            _portraitMaxFromMaximized = false;
            // 기억해 둔 크기가 가로 모양이면(가로 영상 때 최대화했다가 세로 영상으로 넘어온 경우) 그대로 돌아가면
            // 세로 영상 양옆에 큰 검은 여백이 생긴다 → 지금 영상 모양에 맞춰 새로 맞춘다.
            if (UsePortraitLayout && p.W > p.H) FitPortrait(centerOnScreen: true);
            else MoveWindow(p.W, p.H, p.Pos);
            return;
        }
        _portraitMaxed = true;
        // 최대화 상태에서 '보통'으로 돌아가는 처리는 윈도우가 조금 뒤에 끝낸다. 그 전에 크기를 바꾸면 덮어써지므로 잠시 뒤에.
        int tries = 0;
        void Apply()
        {
            if (!_portraitMaxed) return;
            if (WindowState != WindowState.Normal)
            {
                // 아직 최대화에서 덜 돌아왔다 → 조금 뒤 다시 (최대 1초)
                if (++tries < 20) { WindowState = WindowState.Normal; DispatcherTimer.RunOnce(Apply, TimeSpan.FromMilliseconds(50)); }
                return;
            }
            _beforePortraitMax ??= (Width, Height, Position, MinWidth, MinHeight);
            FitPortrait(fraction: 1.0, centerOnScreen: true);
        }
        DispatcherTimer.RunOnce(Apply, TimeSpan.FromMilliseconds(80));
    }

    /// <summary>세로 ↔ 가로 영상이 바뀌면 전체 화면 · 최대화 방식도 바꾼다.</summary>
    private void ReapplyFullscreenForShape()
    {
        if (_fullscreen && _portraitFull)   // (예전 방식) 세로 전체 화면 창이 남아 있으면 진짜 전체 화면으로 바꾼다
        {
            // 세로 전체 화면(테두리 없는 창) ↔ 가로 전체 화면(윈도우 전체 화면) 바꾸기.
            // 같은 순간에 '나가기'와 '들어가기'를 하면 창 테두리 · 상태 변경이 겹쳐 윈도우가 전체 화면 요청을 무시한다
            // (창이 어중간한 크기로 남고 검은 화면이 됨). 나간 뒤 창이 자리 잡을 시간을 주고 다시 들어간다.
            _switchingShape = true;
            try { SetFullscreen(false); }
            finally { _switchingShape = false; }
            var item = CurrentItem;
            DispatcherTimer.RunOnce(() => { if (CurrentItem == item && !_fullscreen) SetFullscreen(true); }, TimeSpan.FromMilliseconds(220));
        }
        else if (_portraitMaxed && !UsePortraitLayout && _beforePortraitMax is { } p)
        {
            // 세로 최대화(화면 높이 세로 창) 중에 가로 영상으로 바뀜:
            // 가로 영상 때 최대화해 둔 창이었으면 다시 최대화, 아니면 보통 창으로 두고 가로 영상에 맞춘다
            // (예전에는 늘 최대화해서 창이 갑자기 화면 가득 커졌다).
            _portraitMaxed = false;
            _beforePortraitMax = null;
            if (_portraitMaxFromMaximized)
            {
                Width = p.W; Height = p.H; Position = p.Pos;
                WindowState = WindowState.Maximized;
            }
            else MinWidth = p.MinW;
            _portraitMaxFromMaximized = false;
        }
        else if (!_fullscreen && WindowState == WindowState.Maximized && UsePortraitLayout)
        {
            _portraitMaxFromMaximized = true;   // 가로 영상 때 최대화해 둔 창 → 가로 영상이 오면 다시 최대화
            TogglePortraitMaximize();
        }
    }

    /// <summary>재생이 시작되어 영상 크기를 알게 되면 부른다.</summary>
    private void OnVideoOut()
    {
        uint w = 0, h = 0;
        try { if (!_mp.Size(0, ref w, ref h)) return; } catch { return; }
        if (w <= 0 || h <= 0) return;
        ApplyVideoShape((int)w, (int)h);
    }


    private void ApplyVideoShape(int w, int h)
    {
        _videoW = w; _videoH = h;
        RefreshLocalInfoTracks();   // 내 PC 파일: 영상 정보 칸에 해상도 · 트랙 넣기
        UpdateFill();
        ApplySubtitleStyle();
        UpdateQualityBadge();
        // 창은 영상 '모양(가로세로 비율)'이 바뀔 때만 다시 맞춘다. 유튜브(HLS)는 재생을 시작하며 해상도를 단계적으로
        // 올리는데(예: 406x720 → 1080x1920) 해상도마다 비율이 아주 조금 달라, 해상도가 바뀔 때마다 창을 다시 맞추면
        // 창이 몇 픽셀씩 커졌다 작아졌다 하며 떨렸다. → 3% 넘게 달라질 때만(세로 ↔ 가로 포함).
        double ratio = (double)w / h;
        bool changed = _fitRatio <= 0 || Math.Abs(ratio - _fitRatio) / _fitRatio > 0.03;
        if (!changed) return;
        _fitRatio = ratio;

        if (_mini) { SizeMini(); return; }
        ReapplyFullscreenForShape();
        if (!_settings.FitWindowToVideo || _fullscreen || _portraitMaxed || WindowState != WindowState.Normal) return;
        // 영상 모양(비율)이 바뀌면 창을 새 모양으로 맞추고 화면 가운데로 옮긴다.
        if (IsPortraitVideo) FitPortrait(centerOnScreen: true);
        else
        {
            if (_portraitFit) RestoreLandscape();
            // 창 크기가 바뀐 뒤의 영상 영역으로 계산해야 하므로 배치(와 창 이동)가 끝난 다음에 맞춘다.
            DispatcherTimer.RunOnce(FitLandscape, TimeSpan.FromMilliseconds(150));
        }
    }

    /// <summary>
    /// 가로 영상: 창 폭은 두고 높이를 영상 비율에 맞춰 위아래 검은 여백을 없앤다.
    /// 화면보다 커지면 높이를 화면에 맞추고 폭을 줄인다.
    /// </summary>
    private void FitLandscape()
    {
        if (IsPortraitVideo || _videoW <= 0 || _fullscreen || _mini || WindowState != WindowState.Normal || !_settings.FitWindowToVideo)
        { System.Diagnostics.Trace.WriteLine($"[fit] skip: portrait={IsPortraitVideo} v={_videoW} full={_fullscreen} mini={_mini} state={WindowState} fit={_settings.FitWindowToVideo}"); return; }
        // 창 이동 · 막대 애니메이션 중이면 크기가 아직 바뀌는 중이다 → 끝난 뒤 다시
        if (_chromeAnimating > 0) { DispatcherTimer.RunOnce(FitLandscape, TimeSpan.FromMilliseconds(80)); return; }
        if (Screens.ScreenFromWindow(this)?.WorkingArea is not { } area) return;
        double s = DesktopScaling;
        double areaW = Overlay.Bounds.Width, areaH = Overlay.Bounds.Height;
        if (areaW <= 0 || areaH <= 0) return;
        double chromeH = ClientSize.Height - areaH;
        double chromeW = ClientSize.Width - areaW;
        double workW = area.Width / s, workH = area.Height / s;

        // 영상이 잘 보이게: 창 높이를 화면의 약 3/4 로 하고, 폭은 영상 비율(+사이드바 · 대기열)에 맞춘다.
        // 화면 폭을 넘으면 폭을 화면의 95% 로 줄이고 높이를 다시 맞춘다.
        double newH = Math.Floor(workH * 0.75);
        double newW = chromeW + Math.Round((newH - chromeH) * _videoW / _videoH);
        if (newW > workW * 0.95)
        {
            newW = Math.Floor(workW * 0.95);
            newH = chromeH + Math.Round((newW - chromeW) * _videoH / _videoW);
        }
        if (newH < MinHeight) return;   // 너무 납작한 영상은 창을 줄이지 않는다 (채우기로 처리)
        MinWidth = Math.Min(MinWidth, newW);
        // 화면 가운데로 (영상 모양이 바뀌었을 때 불린다)
        var (ex, ey) = FrameExtraPx();
        int fw = (int)(newW * s) + ex, fh = (int)(newH * s) + ey;
        int x = Math.Clamp(area.X + (area.Width - fw) / 2, area.X, Math.Max(area.X, area.Right - fw));
        int y = Math.Clamp(area.Y + (area.Height - fh) / 2, area.Y, Math.Max(area.Y, area.Bottom - fh));
        System.Diagnostics.Trace.WriteLine($"[fit] landscape {_videoW}x{_videoH}: chrome {chromeW:0}x{chromeH:0} -> window {newW:0}x{newH:0}");
        MoveWindow(newW, newH, new PixelPoint(x, y));
    }

    // ---------- 설정 · 정보 화면은 넓게 ----------
    private (double W, double H, PixelPoint Pos)? _beforeWidePage;
    private const double PageWidth = 980;

    /// <summary>
    /// 세로 영상에 맞춰 좁아진 창에서 설정 · 정보 화면을 열면 잠시 넓혀서 잘 보이게 하고,
    /// 재생 화면으로 돌아오면 세로 창 크기로 되돌린다.
    /// </summary>
    private void WidenForPage()
    {
        bool onPlayer = PagePlayer.IsVisible;
        if (!onPlayer && _beforeWidePage == null && WindowState == WindowState.Normal && !_fullscreen && !_mini && Width < PageWidth - 20)
        {
            if (Screens.ScreenFromWindow(this)?.WorkingArea is not { } area) return;
            double s = DesktopScaling;
            _beforeWidePage = (Width, Height, Position);
            double w = Math.Min(PageWidth, area.Width / s - 20);
            int centerX = Position.X + (int)(Width * s / 2);
            int x = Math.Clamp(centerX - (int)(w * s / 2), area.X, Math.Max(area.X, area.Right - (int)(w * s)));
            MoveWindow(w, Height, new PixelPoint(x, Position.Y));
        }
        else if (onPlayer && _beforeWidePage is { } b)
        {
            _beforeWidePage = null;
            MoveWindow(b.W, b.H, b.Pos);
        }
    }

    // ---------- 설정 · 정보 화면: 폭에 따라 배치 바꾸기 ----------
    private readonly Dictionary<Grid, (GridLength[] Cols, Thickness SecondMargin)> _wideGrids = new();
    private bool? _pagesNarrow;

    private void HookResponsivePages()
    {
        PageSettings.SizeChanged += (_, e) => AdaptPage(PageSettings, e.NewSize.Width);
        PageAbout.SizeChanged += (_, e) => AdaptPage(PageAbout, e.NewSize.Width);
    }

    /// <summary>
    /// 좁으면(세로 창 등) '이름 | 값' 두 칸 줄을 '이름 위, 값 아래' 로 바꾸고 바깥 여백을 줄인다.
    /// 넓어지면 원래대로. 창 모양이 어떻든 설정 화면이 잘리지 않게 한다.
    /// </summary>
    private void AdaptPage(ScrollViewer page, double width)
    {
        if (width <= 0) return;
        bool narrow = width < 620;
        if (_pagesNarrow == narrow && page.Tag is true) return;
        _pagesNarrow = narrow;
        page.Tag = true;
        foreach (var p in new[] { PageSettings, PageAbout })
        {
            if (p != page) p.Tag = null;   // 다른 페이지는 보일 때 다시 맞춘다
        }

        if (page.Content is StackPanel root) root.Margin = narrow ? new Thickness(14, 14) : new Thickness(28, 24);
        foreach (var g in page.GetLogicalDescendants().OfType<Grid>())
        {
            // 바꾸는 대상: '이름 | 값' 한 줄짜리 두 칸 줄만 (줄이 여러 개인 표는 건드리지 않는다)
            bool known = _wideGrids.ContainsKey(g);
            if (!known)
            {
                bool simple = g.ColumnDefinitions.Count == 2 && g.ColumnDefinitions[0].Width is { IsAbsolute: true, Value: >= 150 }
                              && g.RowDefinitions.Count == 0 && g.Children.Count == 2
                              && g.Children.Count(c => Grid.GetColumn(c) == 1) == 1
                              && g.Children.All(c => Grid.GetRow(c) == 0 && Grid.GetColumnSpan(c) == 1);
                if (!simple) continue;
                var sec = g.Children.First(c => Grid.GetColumn(c) == 1);
                _wideGrids[g] = (g.ColumnDefinitions.Select(c => c.Width).ToArray(), sec.Margin);
            }
            var (cols, m) = _wideGrids[g];
            var second = g.Children.First(c => c != g.Children.First(x => Grid.GetColumn(x) == 0 && Grid.GetRow(x) == 0));
            // 정의 목록을 새로 만들지 않고 안에서 고친다 (Grid 내부 캐시와 어긋나 레이아웃이 깨지는 것을 막는다)
            if (narrow)
            {
                g.ColumnDefinitions[0].Width = GridLength.Star;
                g.ColumnDefinitions[1].Width = new GridLength(0);
                if (g.RowDefinitions.Count == 0) { g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); }
                Grid.SetColumn(second, 0); Grid.SetRow(second, 1);
                second.Margin = new Thickness(0, 6, 0, 0);
            }
            else
            {
                Grid.SetColumn(second, 1); Grid.SetRow(second, 0);
                second.Margin = m;
                g.RowDefinitions.Clear();
                g.ColumnDefinitions[0].Width = cols[0];
                g.ColumnDefinitions[1].Width = cols[1];
            }
            g.InvalidateMeasure();
        }
    }

    // ---------- 부드럽게 보이기 · 숨기기 ----------
    // 영상 위 컨트롤: 0.5초 동안 서서히 흐려지며 살짝 아래로(아래 막대) / 다시 떠오르며 나타남.
    // 사이드바 · 대기열(폭), 제목 줄(높이): 흐려지면서 크기도 서서히 줄어 영상이 천천히 커진다.
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(450);   // 숨길 때 (천천히)
    private static readonly TimeSpan ShowTime = TimeSpan.FromMilliseconds(260);   // 보일 때 (빠르게 시작해 부드럽게 멈춤)
    private static readonly Easing Smooth = new SineEaseInOut();   // 시작과 끝이 가장 완만한 곡선
    private static readonly Easing SmoothOut = new CubicEaseOut();   // 나타날 때: 빨리 나와 천천히 자리 잡음
    private const double TopBarMinHeight = 64;   // MainWindow.axaml 의 TopBar MinHeight
    private readonly Dictionary<Control, int> _fadeSerial = new();
    private readonly Dictionary<Control, double> _naturalSize = new();
    private readonly Dictionary<Control, bool> _wantShown = new();
    private int _chromeAnimating;   // 크기가 움직이는 중인 막대 수 (그동안 채우기 · 제목 크기 계산을 미룬다)

    private enum Axis { None, Width, Height }
    private Axis AxisOf(Control c) => c == Rail || c == QueuePanel ? Axis.Width : c == TopBar ? Axis.Height : Axis.None;

    /// <summary>
    /// 컨트롤을 보이거나 숨긴다. fade 면 부드럽게(위 설명), 아니면 바로 바꾼다 — 창 크기 계산처럼 즉시 반영돼야 할 때.
    /// </summary>
    private void SetShown(Control c, bool show, bool fade)
    {
        int serial = _fadeSerial.TryGetValue(c, out var n) ? n + 1 : 1;
        _fadeSerial[c] = serial;   // 이전 예약을 무효로
        var axis = AxisOf(c);
        if (axis == Axis.Width) _naturalSize.TryAdd(c, c.Width);   // 사이드바 68, 대기열 330 (XAML 값)

        if (!fade)
        {
            _wantShown[c] = show;
            c.Transitions = null;
            c.Opacity = 1;
            RestoreNaturalSize(c, axis);
            if (c.RenderTransform is TranslateTransform tt0) { tt0.Transitions = null; tt0.Y = 0; }
            c.IsVisible = show;
            return;
        }
        if (_wantShown.TryGetValue(c, out var want) && want == show && (show ? c.IsVisible : true)) return;
        _wantShown[c] = show;
        if (!show && !c.IsVisible) return;

        // 시작 상태를 바로(전환 없이) 맞춘다.
        c.Transitions = null;
        // 아래 막대와 설정 · 정보 화면은 살짝 아래에서 올라오며 나타난다
        bool page = c == PageSettings || c == PageAbout;
        var slide = c == BottomBar || page ? EnsureSlide(c) : null;
        double slideFrom = page ? 14 : 20;
        if (show && !c.IsVisible)
        {
            c.Opacity = 0;
            SetAxisSize(c, axis, 0);
            if (slide != null) { slide.Transitions = null; slide.Y = slideFrom; }
            c.IsVisible = true;
        }
        else if (!show && axis != Axis.None)
        {
            double cur = axis == Axis.Width ? c.Bounds.Width : c.Bounds.Height;
            if (axis == Axis.Height && cur > 0) _naturalSize[c] = cur;   // 제목 줄 높이는 제목에 따라 다르다
            SetAxisSize(c, axis, cur);
        }

        c.Transitions = MakeTransitions(axis, show ? ShowTime : FadeTime, show ? SmoothOut : Smooth);
        var dur = show ? ShowTime : FadeTime;
        if (slide != null) slide.Transitions = new Transitions { new DoubleTransition { Property = TranslateTransform.YProperty, Duration = dur, Easing = show ? SmoothOut : Smooth } };
        if (axis != Axis.None) _chromeAnimating++;

        // 다음 프레임에 목표 값으로 → 전환이 일어난다.
        Dispatcher.UIThread.Post(() =>
        {
            if (_fadeSerial[c] != serial) return;
            c.Opacity = show ? 1 : 0;
            if (axis != Axis.None) SetAxisSize(c, axis, show ? (_naturalSize.TryGetValue(c, out var s) ? s : 64) : 0);
            if (slide != null) slide.Y = show ? 0 : slideFrom;
        }, DispatcherPriority.Render);

        DispatcherTimer.RunOnce(() =>
        {
            if (axis != Axis.None && --_chromeAnimating == 0)
            {
                // 다 움직인 뒤 한 번에 다시 계산한다.
                UpdateFill(); FitTitles(); ApplySubtitleStyle();
            }
            if (_fadeSerial[c] != serial) return;
            c.Transitions = null;
            if (!show) c.IsVisible = false;
            RestoreNaturalSize(c, axis);
        }, dur + TimeSpan.FromMilliseconds(30));
    }

    private static Transitions MakeTransitions(Axis axis, TimeSpan dur, Easing ease)
    {
        var t = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = dur, Easing = ease } };
        if (axis == Axis.Width) t.Add(new DoubleTransition { Property = Layoutable.WidthProperty, Duration = dur, Easing = ease });
        if (axis == Axis.Height) t.Add(new DoubleTransition { Property = Layoutable.HeightProperty, Duration = dur, Easing = ease });
        return t;
    }

    private void SetAxisSize(Control c, Axis axis, double v)
    {
        if (axis == Axis.Width) c.Width = v;
        else if (axis == Axis.Height) { c.MinHeight = 0; c.Height = v; }
    }

    /// <summary>애니메이션이 끝나면 원래 크기 규칙으로 (사이드바 · 대기열은 고정 폭, 제목 줄은 내용에 맞춤).</summary>
    private void RestoreNaturalSize(Control c, Axis axis)
    {
        if (axis == Axis.Width && _naturalSize.TryGetValue(c, out var w)) c.Width = w;
        else if (axis == Axis.Height) { c.Height = double.NaN; c.MinHeight = TopBarMinHeight; }
    }

    private static TranslateTransform EnsureSlide(Control c)
    {
        if (c.RenderTransform is TranslateTransform tt) return tt;
        tt = new TranslateTransform();
        c.RenderTransform = tt;
        return tt;
    }

    /// <summary>자르기 비율("가로:세로")이 지금 영상 비율과 15% 안쪽 차이인지 (아니면 너무 확대된다).</summary>
    private bool CropFitsVideo(string crop)
    {
        if (_videoW <= 0 || _videoH <= 0) return false;
        // "가로:세로"(비율) 또는 "가로x세로+X+Y"(구워진 띠 자르기) 두 형식
        var p = crop.Split('+')[0].Split(':', 'x');
        if (p.Length != 2 || !double.TryParse(p[0], out var cw) || !double.TryParse(p[1], out var ch) || cw <= 0 || ch <= 0) return false;
        double va = (double)_videoW / _videoH, ca = cw / ch;
        return 1 - Math.Min(va, ca) / Math.Max(va, ca) <= 0.15;
    }

    private string AspectLabel() => _aspect switch { "" => "자동", "keep" => "원본", var a => a };

    // ---------- 검은 여백 없이 채우기 ----------
    private bool _fillActive;
    private string? _cropApplied;

    /// <summary>
    /// 영상 영역과 영상 비율이 조금 다르면(가장자리 15% 이하만 잘림) 살짝 확대해 검은 여백을 없앤다.
    /// 많이 다르면(가로 화면의 세로 영상 등) 그림이 너무 잘리므로 여백을 둔다.
    /// 화면 비율 메뉴에서 '원본 비율'을 고르면 하지 않는다.
    /// </summary>
    private void UpdateFill()
    {
        if (_chromeAnimating > 0)
        {
            // 막대 · 창이 움직이는 동안 매 프레임 다시 자르면 끊겨 보이므로 새로 자르지는 않는다 (끝나고 한 번).
            // 다만 지금 영상과 맞지 않는 자르기(이전 영상 것 등)는 바로 푼다 — 남아 있으면 영상이 크게 확대되어
            // 영상 속 자막이 화면 가득 커 보인다.
            if (_cropApplied != null && !CropFitsVideo(_cropApplied)) { _cropApplied = null; _fillActive = false; try { _mp.CropGeometry = null; } catch { } }
            return;
        }
        string? crop = null;
        double aw = Overlay.Bounds.Width, ah = Overlay.Bounds.Height;
        if (_hasMedia && _videoW > 0 && _videoH > 0 && aw > 0 && ah > 0 && _aspect.Length == 0)
        {
            double va = (double)_videoW / _videoH, aa = aw / ah;
            double lost = 1 - Math.Min(va, aa) / Math.Max(va, aa);   // 잘려 나가는 비율
            // 영상 자체에 들어 있는 검은 띠(원본)는 그대로 둔다. 플레이어가 만드는 여백만 15% 안에서 채운다.
            if (lost > 0.004 && lost <= 0.15) crop = $"{(int)Math.Round(aw)}:{(int)Math.Round(ah)}";
        }
        _fillActive = crop != null;
        if (crop == _cropApplied) return;
        _cropApplied = crop;
        try { _mp.CropGeometry = crop; } catch { }
    }

    private void FitPortrait(double fraction = 0.9, bool centerOnScreen = false)
    {
        if (Screens.ScreenFromWindow(this)?.WorkingArea is not { } area) return;
        double s = DesktopScaling;
        if (!_portraitFit)
        {
            _beforePortrait = (Width, Height, Position, MinWidth, _settings.ShowQueue);
            _portraitQueue = _settings.ShowQueue;   // 세로 영상도 마지막에 둔 접기 · 펴기 상태로
        }
        _portraitFit = true;
        UpdateChrome();

        double workH = area.Height / s;
        double railW = Rail.IsVisible ? Rail.Bounds.Width : 0;
        double queueW = QueuePanel.IsVisible ? QueuePanel.Width : QueueStrip.IsVisible ? QueueStrip.Width : 0;
        // 영상 위·아래의 막대(제목 줄 등) 높이 = 창 높이 − 영상 영역 높이
        double chromeH = Overlay.Bounds.Height > 0 ? Math.Max(0, ClientSize.Height - Overlay.Bounds.Height) : 60;

        double targetH = Math.Floor(workH * fraction);
        double videoH = targetH - chromeH;
        double videoW = Math.Round(videoH * _videoW / _videoH);
        double targetW = railW + videoW + queueW;

        // 새 크기가 반영된 뒤 화면 세로 가운데로 옮긴다 (가로는 화면 가운데 또는 지금 창 가운데).
        var oldCenterX = centerOnScreen ? area.X + area.Width / 2 : Position.X + (int)(Width * s / 2);
        MinWidth = Math.Min(MinWidth, 360);
        var (ex, ey) = FrameExtraPx();
        int fw = (int)(targetW * s) + ex, fh = (int)(targetH * s) + ey;
        int x = Math.Clamp(oldCenterX - fw / 2, area.X, Math.Max(area.X, area.Right - fw));
        int y = Math.Clamp(area.Y + (area.Height - fh) / 2, area.Y, Math.Max(area.Y, area.Bottom - fh));
        MoveWindow(targetW, targetH, new PixelPoint(x, y));
    }

    private void RestoreLandscape()
    {
        _portraitFit = false;
        if (_beforePortrait is { } b)
        {
            MinWidth = b.MinW;
            // 세로 영상을 보는 동안 플레이리스트를 접거나 폈으면(설정을 함께 씀) 창 폭도 그만큼 맞춰 영상 칸 크기를 지킨다
            double w = b.W;
            if (b.Queue != _settings.ShowQueue)
            {
                double qw = (_naturalSize.TryGetValue(QueuePanel, out var nq) && nq > 0 ? nq : 330) - QueueStrip.Width;
                w = Math.Max(b.MinW, w + (_settings.ShowQueue ? qw : -qw));
            }
            MoveWindow(w, b.H, b.Pos);
        }
        _beforePortrait = null;
        UpdateChrome();
    }

    /// <summary>대기열 버튼(Q). 세로 배치에서는 창 폭을 늘리거나 줄여 영상 크기를 지킨다.</summary>
    private void ToggleQueuePanel()
    {
        if (_portraitFit && !_fullscreen && !_mini)
        {
            _portraitQueue = !_portraitQueue;
            _settings.ShowQueue = _portraitQueue;   // 접기 · 펴기 상태는 다음 실행에도 (세로 영상 포함)
            SaveSettings();
            // 대기열 폭은 고정값(330)으로: 접히는 애니메이션 중에 읽으면 중간 값이 나와 창 폭이 틀어진다.
            double qw = (_naturalSize.TryGetValue(QueuePanel, out var nq) && nq > 0 ? nq : 330) - QueueStrip.Width;   // 접으면 좁은 띠가 남는다
            MoveWindow(Width + (_portraitQueue ? qw : -qw), Height, null);
        }
        else
        {
            _settings.ShowQueue = !_settings.ShowQueue;
            if (_portraitFit) _portraitQueue = _settings.ShowQueue;   // 세로 영상의 전체 화면 · 미니에서 눌러도 둘이 어긋나지 않게
            SaveSettings();   // 종료 때 따로 저장하지 않는 경우가 있어(이어보기 끔) 바꾸는 즉시 저장
            // 가로 영상: 대기열(폭 330)을 접거나 펴면 영상 영역 비율이 바뀌어 좌우에 검은 여백이 생긴다 → 창을 다시 맞춘다
            if (_videoW > 0 && !IsPortraitVideo && !_fullscreen && !_mini && WindowState == WindowState.Normal)
                DispatcherTimer.RunOnce(FitLandscape, TimeSpan.FromMilliseconds(80));
        }
        UpdateChrome();
    }

    private bool QueueWanted => _portraitFit ? _portraitQueue : _settings.ShowQueue;

    /// <summary>미니 플레이어 크기: 세로 영상이면 세로로.</summary>
    private void SizeMini()
    {
        if (!_mini) return;
        if (IsPortraitVideo) { Width = 288; Height = Math.Round(288.0 * _videoH / _videoW); }
        else { Width = 480; Height = 270; }
    }

    /// <summary>영상 영역이 좁으면(세로 배치 등) 덜 쓰는 버튼을 숨겨 컨트롤 막대가 넘치지 않게 한다.</summary>
    // 제목 줄의 전체 화면 버튼(TitleFullButton)은 재생 여부 · 창 크기와 상관없이 늘 보인다.
    private void UpdateControlVisibility()
    {
        double w = Overlay.Bounds.Width;
        bool narrow = w > 0 && w < 700;        // 세로 영상 배치 등
        bool veryNarrow = w > 0 && w < 440;
        foreach (var c in new Control[] { SubButton, SpeedButton, GearButton })
            c.IsVisible = !_mini;
        // 좁을 때: 스크린샷 · 극장 · 챕터 · 볼륨 막대 · 아래 전체 화면 버튼(오른쪽 위에 같은 버튼이 있음)을 숨긴다.
        ShotButton.IsVisible = !_mini && !narrow;
        TheaterButton.IsVisible = !_mini && (!narrow || _theater);   // 극장 모드에서는 끄는 버튼이 있어야 마우스로 돌아온다
        ChapterText.IsVisible = !_mini && !narrow;
        VolBar.IsVisible = !_mini && !narrow;
        FullButton.IsVisible = !_mini && !narrow;
        RightSep1.IsVisible = !_mini;
        UpdateQualityBadge();
        RightSep2.IsVisible = !_mini && !veryNarrow;
        LeftSep.IsVisible = !veryNarrow;
        MiniButton.IsVisible = !veryNarrow || _mini;
        PrevButton.IsVisible = !veryNarrow;
        NextButton.IsVisible = !veryNarrow;
        // 가운데 '불러오는 중 · 버퍼링' 표시: 좁은 창(세로 영상 · 미니)에서는 막대를 글 위로 올리고 글자를 조금 줄여
        // 한 줄에 들어가게 한다 (그래도 길면 다음 줄로 넘기되 잘리지 않음).
        bool slim = w > 0 && w < 520;
        DockPanel.SetDock(BufferBar, slim ? Dock.Top : Dock.Left);
        BufferBar.Width = slim ? double.NaN : 80;
        BufferBar.Margin = slim ? new Thickness(0, 0, 0, 10) : new Thickness(0, 0, 12, 0);
        BufferText.FontSize = slim ? 13 : 14;
        BufferText.TextAlignment = slim ? TextAlignment.Center : TextAlignment.Left;
        BufferBox.Padding = slim ? new Thickness(16, 12) : new Thickness(22, 12);
        _narrowToast = slim;
    }

    /// <summary>좁은 창이면 가운데 알림 글자 · 아이콘을 줄인다 (ShowToast 에서 씀).</summary>
    private bool _narrowToast;

    /// <summary>제목이 바뀌거나 폭이 바뀌면 제목 글자 크기를 다시 맞춘다.</summary>
    private void HookTitleFit()
    {
        PageTitle.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) FitTitles(); };
        OverlayTitle.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) FitTitles(); };
        TopBar.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) FitTitles(); };
        Overlay.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) FitTitles(); };
    }

    private void FitTitles()
    {
        if (_chromeAnimating > 0) return;
        // 상단 바: 12pt (아주 길면 10pt까지), 최대 3줄 / 영상 위 제목: 15 → 12pt, 최대 2줄
        double barW = TopBar.Bounds.Width - 28 - 16 - (UpdateBadge.IsVisible ? UpdateBadge.Bounds.Width + 8 : 0);
        FitText(PageTitle, barW, 12, 10, 3);
        // 영상 위 제목은 영상을 가리지 않게 작게 (14 → 12pt, 2줄). 폭은 TopOverlay 의 왼쪽 22 · 오른쪽 112 여백을 뺀 값.
        FitText(OverlayTitle, Overlay.Bounds.Width - 22 - 112, 14, 12, 2);
        OverlayTitle.MaxLines = 2;   // 가장 작은 크기로도 넘치면 줄을 늘리지 말고 … 으로 줄인다
    }

    /// <summary>
    /// 글이 maxLines 줄 안에 다 들어가는 가장 큰 글자 크기를 고른다.
    /// 가장 작은 크기로도 넘치면 그 크기에서 필요한 만큼 줄을 늘린다(최대 5줄) — 제목이 잘리지 않게.
    /// </summary>
    private static void FitText(TextBlock tb, double width, double maxSize, double minSize, int maxLines)
    {
        var text = tb.Text ?? "";
        if (width < 40 || text.Length == 0) { tb.FontSize = maxSize; tb.MaxLines = maxLines; return; }
        var face = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight);
        int Lines(double size)
        {
            var one = new FormattedText("가", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, null);
            var all = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, null)
                { MaxTextWidth = width };
            return (int)Math.Round(all.Height / Math.Max(1, one.Height));
        }
        for (double s = maxSize; s >= minSize; s -= 1)
        {
            int n = Lines(s);
            if (n <= maxLines) { tb.FontSize = s; tb.MaxLines = maxLines; return; }
        }
        tb.FontSize = minSize;
        tb.MaxLines = Math.Min(5, Math.Max(maxLines, Lines(minSize)));
    }

    /// <summary>화면에 실제로 그려지는 영상 영역(검은 여백 제외)의 크기.</summary>
    private (double W, double H) DisplayedVideoSize(double areaW, double areaH)
    {
        if (_fillActive || _videoW <= 0 || _videoH <= 0 || areaW <= 0 || areaH <= 0) return (areaW, areaH);
        double k = Math.Min(areaW / _videoW, areaH / _videoH);
        return (_videoW * k, _videoH * k);
    }
}
