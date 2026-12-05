using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LibVLCSharp.Shared;
using VidPlay.Core;
using VidPlay.Core.Browser;
using VidPlay.Core.Online;
using VidPlay.Core.Subtitles;
using SubtitleTrack = VidPlay.Core.Subtitles.SubtitleTrack;

namespace VidPlay.App;

/// <summary>재생: 대기열, 컨트롤 막대, 단축키, 길게 눌러 배속, 자막, 화면 모드.</summary>
public partial class MainWindow
{
    private LibVLC _libVLC = null!;
    private MediaPlayer _mp = null!;
    private readonly BulkCollection<PlayItem> _queue = new();
    private int _index = -1;
    private bool _hasMedia, _ended;
    private long _length, _pendingSeekMs = -1;
    private bool _pendingSeekQuiet;   // 화질 바꾸기처럼 "이어서 재생" 알림이 필요 없는 이동
    private float _rate = 1f;
    private long[] _chapterStarts = Array.Empty<long>();
    private string[] _chapterNames = Array.Empty<string>();

    // 시간 보간 (libvlc 의 Time 은 약 0.25초 단위로만 바뀐다)
    private long _lastVlcTime = -1;
    private readonly Stopwatch _sinceTime = new();

    // 자막 (외부 파일은 직접 그린다)
    private readonly List<SubtitleTrack> _extSubs = new();
    private SubtitleTrack? _extSub;
    private long _subDelayMs;
    private int _lastEmbeddedSpu = -1;

    // 타이머
    private static readonly TimeSpan TickFast = TimeSpan.FromMilliseconds(80), TickSlow = TimeSpan.FromMilliseconds(500);
    private DateTime _lastResumeSave = DateTime.UtcNow;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly DispatcherTimer _clickTimer = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };   // 이만큼 누르고 있으면 배속 시작
    private DateTime _lastActivity = DateTime.UtcNow;
    private int _saveCounter;

    // 길게 눌러 배속
    private bool _pressing, _holdActive;
    private bool _longPress;   // 이번 누름이 '길게 누르기' 시간을 넘겼는지 (떼도 클릭으로 치지 않는다)
    private bool _revealPress; // 숨긴 정보를 다시 보이게 한 누름 (떼도 일시정지하지 않는다)

    // 화면 모드
    private bool _fullscreen, _theater, _mini, _controlsShown = true;
    private WindowState _stateBeforeFull = WindowState.Normal;
    private (double W, double H, PixelPoint Pos, WindowState State, double MinW, double MinH)? _beforeMini;

    private string? CurrentTitle => _index >= 0 && _index < _queue.Count ? _queue[_index].Title : null;

    private void InitPlayer(string[] startupFiles)
    {
        var opts = new List<string> { "--no-video-title-show", "--no-snapshot-preview", "--no-sub-autodetect-file",
            "--audio-time-stretch" };   // 배속 재생 때 소리도 빠르게 (음 높이는 그대로)
        if (!_settings.HardwareDecoding) opts.Add("--avcodec-hw=none");
#if DEBUG
        // 시험용: VIDPLAY_LIBVLCOPTS="--opt1;--opt2" 로 libvlc 전역 옵션을 더해 본다
        if (Environment.GetEnvironmentVariable("VIDPLAY_LIBVLCOPTS") is { Length: > 0 } extraGlobal)
            opts.AddRange(extraGlobal.Split(';', StringSplitOptions.RemoveEmptyEntries));
#endif
        _libVLC = new LibVLC(opts.ToArray());
        _libVLC.Log += (_, e) =>
        {
#if DEBUG
            if (e.Level < LogLevel.Warning && Environment.GetEnvironmentVariable("VIDPLAY_VLCLOGALL") != "1") return;
#else
            if (e.Level < LogLevel.Warning) return;
#endif
            // 소리 감시: 늦게 도착해 버려지는 소리 조각 수를 센다 (OnTick 에서 많으면 다시 맞춤)
            if (e.Message != null && e.Message.StartsWith("buffer too late", StringComparison.Ordinal))
                Interlocked.Increment(ref _audioDrops);
            // 소리 시각 보정(버림 · 빈 소리 · 늘이기/줄이기): 시작할 때 생기면 CheckStartSound 가 한 번 다시 맞춘다
            if (e.Message != null && (e.Message.StartsWith("buffer too late", StringComparison.Ordinal)
                || e.Message.StartsWith("playback too", StringComparison.Ordinal) || e.Message.StartsWith("playback way too", StringComparison.Ordinal)))
                Interlocked.Increment(ref _audioCorrections);
#if DEBUG
            // 개발용: libvlc 경고 · 오류를 trace.log 에 남긴다
            Trace.WriteLine($"[vlc {e.Level}] @{_ytClock.ElapsedMilliseconds} t={Volatile.Read(ref _lastVlcTime)} {e.Module}: {e.Message}");
#endif
        };
        _mp = new MediaPlayer(_libVLC)
        {
            EnableHardwareDecoding = _settings.HardwareDecoding,
            EnableKeyInput = false,
            EnableMouseInput = false,
        };
        Video.MediaPlayer = _mp;

        _mp.Playing += (_, _) => UI(OnPlaying);
        _mp.Paused += (_, _) => UI(UpdatePlayIcon);
        _mp.Stopped += (_, _) => UI(UpdatePlayIcon);
        _mp.EndReached += (_, _) => UI(OnEnded);
        _mp.EncounteredError += (_, _) => UI(() =>
        {
            if (RetryWithoutHlsIfInstantEnd() || RetryYouTubeAfterError()) return;
            BufferBox.IsVisible = false;
            ShowToast("x", CurrentItem?.IsOnline == true ? "영상을 재생할 수 없습니다" : "이 파일을 재생할 수 없습니다");
        });
        _mp.Vout += (_, _) => UI(OnVideoOut);
        // 트랙이 생길 때(소리만 있는 파일은 Vout 이 오지 않는다) 영상 정보 칸의 코덱 줄을 채운다
        _mp.ESAdded += (_, _) => UI(() => { if (CurrentItem is { IsOnline: false }) RefreshLocalInfoTracks(); });
        _mp.Buffering += (_, e) => { var c = e.Cache; UI(() => OnBuffering(c)); };
        _mp.LengthChanged += (_, e) => { var l = e.Length; UI(() => OnLength(l)); };

        SetVolume(_settings.Volume, toast: false);
        ApplyAudioState();
        UpdateVolumeIcon();

        QueueList.ItemsSource = _queue;
        _queueReorder = new ListReorder<PlayItem>(QueueList, _queue, OnQueueMoved);   // 끌어서 순서 바꾸기
        _queue.CollectionChanged += (_, _) => UpdateQueueHeader();
        UpdateQueueHeader();
        UpdateRepeatShuffleIcons();
        RefreshRecent();

        // --- 버튼 ---
        PlayButton.Click += (_, _) => TogglePlay();
        PrevButton.Click += (_, _) => PlayPrevious();
        NextButton.Click += (_, _) => PlayNext(userAction: true);
        MuteButton.Click += (_, _) => ToggleMute();
        SubButton.Click += (_, _) => ToggleSubtitles();
        SpeedButton.Click += (_, _) => OpenGear("speed");
        GearButton.Click += (_, _) => { if (GearPanel.IsVisible) CloseGear(); else OpenGear("main"); };
        QualityButton.Click += (_, _) => { if (GearPanel.IsVisible) CloseGear(); else OpenGear(CurrentYt != null ? "quality" : "main"); };
        ShotButton.Click += (_, _) => TakeScreenshot();
        MiniButton.Click += (_, _) => SetMini(!_mini);
        TheaterButton.Click += (_, _) => SetTheater(!_theater);
        FullButton.Click += (_, _) => SetFullscreen(!_fullscreen);
        TopFullButton.Click += (_, _) => SetFullscreen(!_fullscreen);
        ExitModeButton.Click += (_, _) => ExitToNormalView();
        ExitPageButton.Click += (_, _) => ExitToNormalView();
        TopShotButton.Click += (_, _) => TakeScreenshot();
        TitleFullButton.Click += (_, _) => SetFullscreen(!_fullscreen);
        QueueAddButton.Click += async (_, _) => await OpenFilesAsync(append: true);
        QueueClearButton.Click += (_, _) => ClearQueue();
        QueueCollapseButton.Click += (_, _) => ToggleQueuePanel();
        QueueExpandButton.Click += (_, _) => ToggleQueuePanel();
        QueueSaveItem.Click += async (_, _) => await SavePlaylistAsync();
        QueueOpenItem.Click += async (_, _) => await OpenPlaylistFileAsync();
        ShuffleButton.Click += (_, _) => { _settings.Shuffle = !_settings.Shuffle; UpdateRepeatShuffleIcons(); SaveSettings(); ShowToast("shuffle", _settings.Shuffle ? "셔플 켜짐" : "셔플 꺼짐"); };
        RepeatButton.Click += (_, _) => CycleRepeat();
        ClearRecentButton.Click += (_, _) => { _settings.Recent.Clear(); SaveSettings(); RefreshRecent(); };
        QueueList.Tapped += OnQueueTapped;   // 한 번 누르면 그 영상 재생

        // --- 탐색 · 볼륨 막대 ---
        Seek.UserValueChanged += OnSeekUser;
        Seek.Hover += OnSeekHover;
        InitInfoPane();
        VolBar.UserValueChanged += (v, _) => SetVolume((int)Math.Round(v * 100), toast: false);

        // --- 영상 클릭 / 길게 누르기 / 휠 ---
        ClickLayer.PointerPressed += OnVideoPressed;
        ClickLayer.PointerReleased += OnVideoReleased;
        // 누르는 순간 숨겼던 정보가 나타나며 배치가 바뀌면 캡처가 풀린다. 이때 누름을 끝내면
        // 첫 클릭이 무시되거나 길게 누르기가 안 되므로, 끝내는 판단은 실제 버튼 상태(OnTick)로 한다.
        ClickLayer.PointerCaptureLost += (_, _) => { if (_pressing && !LeftButtonDown()) { _pressing = false; EndHold(); } };
        _clickTimer.Tick += (_, _) => { _clickTimer.Stop(); TogglePlay(); };
        _holdTimer.Tick += (_, _) => { _holdTimer.Stop(); _longPress = _pressing; BeginHold(); };
        // 키보드 · 마우스 입력이 있으면 숨겼던 정보를 다시 보인다 (본창 어디서든, 영상 위에서도).
        Overlay.PointerMoved += OnAnyPointerMoved;
        AddHandler(PointerMovedEvent, OnAnyPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => Activity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, (_, _) => Activity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Overlay.AddHandler(PointerPressedEvent, (_, _) => Activity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Overlay.AddHandler(PointerWheelChangedEvent, (_, _) => Activity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Overlay.PointerWheelChanged += (_, e) =>
        {
            if (!_hasMedia || GearPanel.IsPointerOver) return;
            // 기준은 앱 설정 볼륨(방향키와 같음). libvlc 의 _mp.Volume 은 소리 출력이 아직 없으면 -1,
            // 시작 전 무음 · 페이드 중에는 줄어든 값이라 그걸 기준으로 하면 4% 로 떨어져 멈췄다.
            SetVolume(_settings.Volume + (e.Delta.Y > 0 ? 5 : -5), toast: true);
            e.Handled = true;
        };
        Overlay.SizeChanged += (_, _) => { UpdateFill(); ApplySubtitleStyle(); UpdateControlVisibility(); };
        HookTitleFit();
        HookResponsivePages();

        // --- 파일 끌어놓기: 창 어디든, 영상 위에도 ---
        foreach (var target in new Interactive[] { this, Overlay })
        {
            target.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            target.AddHandler(DragDrop.DropEvent, OnDrop);
        }

        // --- 단축키: 본창과 영상 위 덮개 창 모두에서 받는다 ---
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        Overlay.AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(Overlay) is { } tl && tl != this)
            {
                tl.RemoveHandler(KeyDownEvent, OnKey);
                tl.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
                tl.RemoveHandler(KeyUpEvent, OnKeyUp);
                tl.AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
            }
        };

        _tick.Tick += (_, _) => OnTick();
        _tick.Start();
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.IsVisible = false; };

        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty) return;
            if (_fullscreen && !_portraitFull && WindowState != WindowState.FullScreen)
            {
                // 바깥(윈도우 단축키 등)에서 전체 화면이 풀렸을 때: 제목 줄 · 버튼 모양도 기본 화면으로 되돌린다
                _fullscreen = false;
                TitleBar.IsVisible = true;
                FullIcon.Kind = TopFullIcon.Kind = TitleFullIcon.Kind = "corners-out";
                ToolTip.SetTip(TopFullButton, "전체 화면 (F)");
                UpdateChrome();
            }
            // 세로 영상에서 최대화(버튼 · 제목 줄 더블클릭) → 화면 높이에 맞춘 세로 창
            // (최대화 명령은 아래 창 메시지에서 먼저 가로챈다. 여기는 스냅 레이아웃 등 다른 길로 최대화된 경우의 대비)
            if (WindowState == WindowState.Maximized && !_fullscreen && !_mini && UsePortraitLayout)
                Dispatcher.UIThread.Post(TogglePortraitMaximize);
        };

        // 세로 영상일 때 최대화 버튼 · 제목 줄 더블클릭: 윈도우가 먼저 화면 전체로 키웠다가 앱이 세로 창으로 줄이면
        // 순간적으로 화면 가득 커졌다 작아진다(세로 최대화 뒤 다시 누를 때도 같음). → 최대화 명령을 윈도우보다 먼저 받아
        // 바로 세로 최대화 / 원래 크기로 바꾼다.
        Win32Properties.AddWndProcHookCallback(this, (IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            const uint WM_SYSCOMMAND = 0x0112, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONDBLCLK = 0x00A3;
            const int SC_MAXIMIZE = 0xF030, HTMAXBUTTON = 9;
            if (WindowState != WindowState.Normal || _fullscreen || _mini || !UsePortraitLayout) return IntPtr.Zero;
            // 제목 줄을 앱이 그리는 창(ExtendClientArea)에서는 최대화 버튼을 눌러도 WM_SYSCOMMAND 가 오지 않는다:
            // '최대화 버튼 위에서 누름'(WM_NCLBUTTONDOWN, HTMAXBUTTON)을 Avalonia 가 받아 바로 최대화한다.
            // → 그 누름 자체를 가로챈다 (세로 최대화 뒤 다시 누를 때도 창은 '보통' 상태라 같은 길).
            bool maxButton = msg is WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK && (int)wParam == HTMAXBUTTON;
            // 제목 줄 더블클릭 · Win+↑ · 창 메뉴의 '최대화'는 WM_SYSCOMMAND(SC_MAXIMIZE)로 온다.
            bool maxCommand = msg == WM_SYSCOMMAND && ((int)wParam & 0xFFF0) == SC_MAXIMIZE;
            if (maxButton || maxCommand)
            {
                handled = true;
                TogglePortraitMaximize();
            }
            return IntPtr.Zero;
        });
        Closing += (_, _) => ShutdownPlayer();

        // 시작 인수의 파일은 창(영상 영역)이 만들어진 뒤에 재생해야 별도 창이 뜨지 않는다.
        Opened += (_, _) =>
        {
            var paths = startupFiles
                .Select(p => VideoSites.IsOnlineUrl(p) ? p : File.Exists(p) || Directory.Exists(p) ? Path.GetFullPath(p) : null)
                .Where(p => p != null).Cast<string>().ToList();
            if (paths.Count > 0) OpenPaths(paths, append: false, explicitFiles: true);
            else RestorePlaylist();
            // 플레이어를 또 실행하면(여러 개 실행 꺼짐) 그 파일 · 링크를 이 창에서 연다
            Program.SecondInstanceArgs += a => Dispatcher.UIThread.Post(() => OnSecondInstance(a));
        };
        UpdateChrome();
    }

    /// <summary>
    /// 끄는 중(재생 엔진 정리 시작 뒤)이면 true. libvlc 이벤트는 다른 스레드에서 와서 UI 작업으로 미뤄지는데,
    /// 엔진을 해제한 뒤에 그 작업이 _mp 를 건드리면 해제된 메모리를 읽어 프로그램이 통째로 죽는다(AccessViolation).
    /// </summary>
    private static volatile bool s_playerClosed;

    private static void UI(Action a) => Dispatcher.UIThread.Post(() => { if (!s_playerClosed) a(); });

    // ======================================================================
    // 열기 · 대기열
    // ======================================================================
    private static readonly FilePickerFileType MediaFilter = new("동영상 · 음악 파일")
    {
        Patterns = MediaFormats.VideoExtensions.Concat(MediaFormats.AudioExtensions).Select(e => "*" + e).ToArray(),
    };

    private async Task OpenFilesAsync(bool append)
    {
        var res = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "재생할 파일 선택",
            AllowMultiple = true,
            FileTypeFilter = new[] { MediaFilter, new FilePickerFileType("모든 파일") { Patterns = new[] { "*" } } },
        });
        var paths = res.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        if (paths.Count > 0) OpenPaths(paths, append, explicitFiles: true);
    }

    // 파일뿐 아니라 브라우저에서 끌어온 링크(글)도 받는다.
    // Avalonia 11.3 에서 Data/DataFormats 가 '옛 API' 경고를 내지만 11.x 에서는 그대로 동작한다.
#pragma warning disable CS0618
    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.Data.Contains(DataFormats.Files) || e.Data.Contains(DataFormats.Text) || e.Data.GetDataFormats().Any()
            ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.None;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        // Ctrl 을 누른 채 놓으면 대기열 뒤에 추가
        bool append = e.KeyModifiers.HasFlag(KeyModifiers.Control) && _queue.Count > 0;
        var items = e.Data.GetFiles();
        var paths = items?.Select(i => i.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList() ?? new List<string>();
        if (paths.Count > 0) OpenPaths(paths, append, explicitFiles: true);
        else if (!OpenLinks(DroppedText(e.Data), append)) ShowToast("x", "재생할 수 있는 파일이나 유튜브 링크가 아닙니다");
        Activate();
    }
#pragma warning restore CS0618

    /// <summary>
    /// 플레이어를 또 실행했을 때(바탕화면 아이콘 · 탐색기 '연결 프로그램' · 파일을 exe 에 끌어놓기): 이 창을 앞으로 가져오고
    /// 넘겨받은 파일 · 링크가 있으면 연다.
    /// </summary>
    private void OnSecondInstance(string[] args)
    {
        if (s_playerClosed) return;
        if (_mini) { } else if (WindowState == Avalonia.Controls.WindowState.Minimized) WindowState = Avalonia.Controls.WindowState.Normal;
        Show();
        Activate();
        // 다른 창 뒤에 있으면 Activate 만으로는 앞으로 안 오는 경우가 있어 잠깐 맨 위로
        if (!Topmost) { Topmost = true; Topmost = false; }
        var paths = args
            .Select(p => VideoSites.IsOnlineUrl(p) ? p : File.Exists(p) || Directory.Exists(p) ? Path.GetFullPath(p) : null)
            .Where(p => p != null).Cast<string>().ToList();
        Program.Log($"[single] second instance: {paths.Count} path(s)");
        if (paths.Count > 0) OpenPaths(paths, append: false, explicitFiles: true);
    }

    /// <summary>파일·폴더 경로를 열어 재생한다. 자막 파일이면 현재 영상에 자막으로 붙인다.</summary>
    private void OpenPaths(IReadOnlyList<string> paths, bool append, bool explicitFiles)
    {
        var media = new List<string>();
        var lists = new List<string>();
        foreach (var p in paths)
        {
            if (VideoSites.IsOnlineUrl(p)) media.Add(p);
            else if (Directory.Exists(p)) media.AddRange(MediaFormats.EnumeratePlayableInFolder(p));
            else if (SubtitleParser.TextExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            {
                if (_hasMedia) LoadExternalSubtitle(p, select: true);
            }
            else if (MediaFormats.IsSubtitle(p)) { if (_hasMedia) _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(p).AbsoluteUri, true); }
            else if (IsPlaylistFile(p)) lists.Add(p);   // txt · 엑셀 등: 동영상 링크만 꺼내 플레이리스트에 추가
            else if (File.Exists(p) && (explicitFiles || MediaFormats.IsPlayable(p))) media.Add(p);
        }
        if (lists.Count > 0) _ = ImportVideoLinksAsync(lists);
        if (media.Count == 0) return;

        int start = 0;
        if (!append && media.Count == 1 && _settings.AutoQueueFolder && MediaFormats.IsPlayable(media[0]))
        {
            var siblings = MediaFormats.EnumeratePlayableInFolder(Path.GetDirectoryName(media[0])!).ToList();
            int at = siblings.FindIndex(s => string.Equals(s, media[0], StringComparison.OrdinalIgnoreCase));
            if (at >= 0) { media = siblings; start = at; }
        }

        if (append)
        {
            bool idle = !_hasMedia;
            int first = _queue.Count;
            AddToQueue(media.Select(m => new PlayItem(m, _settings.OnlineTitles.GetValueOrDefault(m))).ToList());
            ShowToast("queue", $"플레이리스트에 {media.Count}개 추가");
            if (idle) PlayIndex(first);
            return;
        }

        SaveResume();
        _queue.Clear();
        _queue.AddRange(media.Select(m => new PlayItem(m, _settings.OnlineTitles.GetValueOrDefault(m))));
        PlayIndex(start);
    }

    private void PlayIndex(int i, bool allowResume = true)
    {
        if (i < 0 || i >= _queue.Count) return;
        if (_hasMedia) SaveResume();

        _index = i;
        for (int k = 0; k < _queue.Count; k++) _queue[k].IsCurrent = k == i;
        QueueList.SelectedIndex = i;
        QueueList.ScrollIntoView(i);
        var item = _queue[i];

        _ended = false;
        _length = 0;
        _chapterStarts = Array.Empty<long>();
        _chapterNames = Array.Empty<string>();
        Seek.Markers = Array.Empty<double>();
        Seek.Value = 0;
        _lastVlcTime = -1;
        _subDelayMs = 0;
        _lastEmbeddedSpu = -1;
        CancelOnlineSeek();
        _pendingSeekMs = -1;
        if (allowResume && _settings.ResumePlayback && _settings.ResumePositions.TryGetValue(item.Path, out var ms) && ms >= AppSettings.MinResumeMs)
            _pendingSeekMs = ms;

        if (!PagePlayer.IsVisible) Navigate(NavPlayer);
        var path = item.Path;

        // 같은 이름의 자막 파일 자동 표시
        _extSubs.Clear();
        _extSub = null;
        SubText.Text = "";
        _videoW = _videoH = 0;

        UpdateFill();   // 새 영상: 확대(채우기)를 풀고 크기를 알게 되면 다시 계산
        _ytRetried = false;
        ApplyAudioState();   // 소리 장치가 새로 만들어지면 볼륨 · 음소거를 잊으므로 재생 시작마다 다시 적용
        _skipSegs = Array.Empty<SkipSegment>();
        ClearSeekThumbs();      // 앞 영상의 장면 미리보기 그림은 놓아 준다
        _scrubbing = false;
        ShowItemInfo(item);     // 영상 정보 칸: 내 PC 파일은 파일 정보, 온라인은 정보를 받은 뒤 채움
        if (_settings.AutoLoadSubtitles && !item.IsOnline)
            foreach (var s in SubtitleParser.FindSidecars(item.Path)) LoadExternalSubtitle(s, select: _extSub == null, quiet: true);

        _hasMedia = true;
        IdlePanel.IsVisible = false;
        UpdateExitButtons();
        OverlayTitle.Text = item.Title;
        SetWindowTitle(item.Title);
        if (PagePlayer.IsVisible) PageTitle.Text = item.Title;
        SetInfoTitle(item.Title);   // 영상 정보 칸 맨 위 제목
        _settings.AddRecent(item.Path);
        SaveSettings();
        CloseGear();
        // 전체 화면 · 극장 · 미니에서 정보를 숨겨 둔 채 다음 영상(또는 반복)으로 넘어가면 제목 · 컨트롤을 다시 띄우지 않는다
        // (매번 파일 이름이 떴다 사라져 영상을 가렸다). 보려면 맨 위로 마우스를 가져가거나 영상을 클릭.
        if (!(_fullscreen || _theater || _mini) || _controlsShown) ShowControls();
        UpdateChrome();

        if (item.IsOnline) { PlayYouTube(item, _pendingSeekMs); return; }   // 유튜브 · 다른 동영상 사이트 (yt-dlp)
        _relay?.Clear();   // 내 PC 파일: 유튜브 블록 캐시(최대 256MB)를 놓아 준다
        _ytCts?.Cancel();
        _ytChoice = null;
        _ytCaption = null;
        _pendingSeekQuiet = false;
        WhenVideoReady(() =>
        {
            if (_index < 0 || _index >= _queue.Count || _queue[_index].Path != path) return;   // 그사이 다른 영상으로 바뀜
            using (var media = new Media(_libVLC, path, FromType.FromPath))
            {
                // 재생 지연을 짧게: 속도를 바꿀 때 소리 끊김이 지연 길이에 비례한다 (MainWindow.RateFade.cs)
                // (네트워크 공유 폴더 \\서버\... 는 읽기가 느릴 수 있어 기본값 그대로)
                if (!path.StartsWith(@"\\", StringComparison.Ordinal)) media.AddOption($":file-caching={LocalFileCachingMs}");
                BeginStartHold();
                _mp.Play(media);
            }
            if (Math.Abs(_rate - 1f) > 0.001f) _mp.SetRate(_rate);
        });
    }

    /// <summary>
    /// 영상 영역(VideoView)의 창 핸들이 libvlc 에 연결된 뒤에 실행한다.
    /// 연결 전에 재생하면 libvlc 가 따로 "VLC (Direct3D11 output)" 창을 띄운다.
    /// </summary>
    private void WhenVideoReady(Action action)
    {
        if (_mp.Hwnd == IntPtr.Zero && Video.GetVisualRoot() != null)
        {
            // 영상 영역이 이미 만들어졌는데 핸들이 안 넘어갔으면 연결을 다시 건다.
            Video.MediaPlayer = null;
            Video.MediaPlayer = _mp;
        }
        if (_mp.Hwnd != IntPtr.Zero) { action(); return; }
        var started = DateTime.UtcNow;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        t.Tick += (_, _) =>
        {
            if (_mp.Hwnd == IntPtr.Zero && (DateTime.UtcNow - started).TotalSeconds < 5) return;
            t.Stop();
            if (_mp.Hwnd != IntPtr.Zero) action();
            else ShowToast("x", "영상 화면을 준비하지 못했습니다");
        };
        t.Start();
    }

    private void PlayNext(bool userAction)
    {
        int n = NextIndex(wrap: userAction || _settings.RepeatMode == 1);
        if (n >= 0) PlayIndex(n);
        else if (userAction) ShowToast("skip-forward-fill", "플레이리스트의 마지막 영상입니다");
    }

    private void PlayPrevious()
    {
        if (!_hasMedia) return;
        // 3초 넘게 봤으면 처음으로, 아니면 이전 영상 (유튜브와 같다)
        if (_mp.Time > 3000 || _index <= 0) { SeekTo(0); return; }
        PlayIndex(_index - 1, allowResume: false);
    }

    private int NextIndex(bool wrap)
    {
        if (_queue.Count == 0) return -1;
        if (_settings.Shuffle && _queue.Count > 1)
        {
            int r;
            do r = Random.Shared.Next(_queue.Count); while (r == _index);
            return r;
        }
        if (_index + 1 < _queue.Count) return _index + 1;
        return wrap ? 0 : -1;
    }

    private void ClearQueue()
    {
        SaveResume();
        _mp.Stop();
        _queue.Clear();
        ResetToIdle();
    }

    /// <summary>재생하던 것 없이 처음 화면(끌어다 놓으세요)으로. 플레이리스트는 그대로 둔다.</summary>
    private void ResetToIdle()
    {
        _relay?.Clear();   // 재생을 멈추면 유튜브 블록 캐시도 놓아 준다
        _ytCts?.Cancel();  // 받고 있던 온라인 영상 정보 받기도 그만둔다
        _ytChoice = null;
        BufferBox.IsVisible = false;   // '정보를 가져오는 중…' · '버퍼링 중…' 이 빈 화면에 남지 않게
        _index = -1;
        _hasMedia = false;
        _extSubs.Clear(); _extSub = null; SubText.Text = "";
        InfoText.Text = "";
        IdlePanel.IsVisible = true;
        UpdateQualityBadge();
        UpdateExitButtons();
        SetWindowTitle(null);
        if (PagePlayer.IsVisible) PageTitle.Text = "재생";
        SetInfoTitle(null);
        RefreshRecent();
        UpdateChrome();
        ShowControls();
    }

    /// <summary>플레이리스트의 줄을 한 번 누르면 그 영상을 재생한다 (x 버튼은 제외, 지금 재생 중인 줄은 처음부터 다시 틀지 않음).</summary>
    private ListReorder<PlayItem>? _queueReorder;

    /// <summary>플레이리스트 줄을 끌어 옮긴 뒤: 지금 재생 중인 줄 번호(_index)가 같은 영상을 가리키게 고친다.</summary>
    private void OnQueueMoved(int from, int to)
    {
        if (_index == from) _index = to;
        else if (from < _index && to >= _index) _index--;
        else if (from > _index && to <= _index) _index++;
    }

    private void OnQueueTapped(object? sender, TappedEventArgs e)
    {
        if (_queueReorder?.JustDropped == true) return;   // 끌어서 옮긴 손 떼기는 '누르기(재생)'가 아니다
        var v = e.Source as Visual;
        if (v?.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if (v?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not PlayItem item) return;
        int i = _queue.IndexOf(item);
        if (i < 0 || (i == _index && _hasMedia)) return;
        PlayIndex(i);
    }

    private void OnQueueRemoveClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not PlayItem item) return;
        int i = _queue.IndexOf(item);
        if (i < 0) return;
        if (i == _index)
        {
            _queue.RemoveAt(i);
            if (_queue.Count == 0) { ClearQueue(); return; }
            _index = -1;
            PlayIndex(Math.Min(i, _queue.Count - 1));
        }
        else
        {
            _queue.RemoveAt(i);
            if (i < _index) _index--;
        }
    }

    private void UpdateQueueHeader()
    {
        QueueTitle.Text = _queue.Count == 0 ? "플레이리스트" : $"플레이리스트 ({_queue.Count})";
        QueueStripCount.Text = _queue.Count == 0 ? "" : _queue.Count.ToString();
        QueueEmpty.IsVisible = _queue.Count == 0;
    }

    private void CycleRepeat()
    {
        _settings.RepeatMode = (_settings.RepeatMode + 1) % 3;
        UpdateRepeatShuffleIcons();
        SaveSettings();
        ShowToast(_settings.RepeatMode == 2 ? "repeat-once" : "repeat",
            _settings.RepeatMode switch { 1 => "전체 반복", 2 => "한 영상 반복", _ => "반복 안 함" });
    }

    private void UpdateRepeatShuffleIcons()
    {
        var accent = (IBrush?)this.FindResource("AccentBrush");
        RepeatIcon.Kind = _settings.RepeatMode == 2 ? "repeat-once" : "repeat";
        // 꺼져 있으면 스타일(테마별 MutedBrush)을 따르게 지역 값을 지운다.
        if (_settings.RepeatMode == 0) RepeatIcon.ClearValue(PhIcon.ForegroundProperty); else RepeatIcon.Foreground = accent;
        if (_settings.Shuffle) ShuffleIcon.Foreground = accent; else ShuffleIcon.ClearValue(PhIcon.ForegroundProperty);
        ToolTip.SetTip(RepeatButton, _settings.RepeatMode switch { 1 => "전체 반복 중", 2 => "한 영상 반복 중", _ => "반복 안 함" });
    }

    private void RefreshRecent()
    {
        RecentList.Children.Clear();
        var list = _settings.Recent.Where(p => VideoSites.IsOnlineUrl(p) || File.Exists(p)).Take(6).ToList();
        RecentBox.IsVisible = list.Count > 0;
        foreach (var p in list)
        {
            bool yt = VideoSites.IsOnlineUrl(p);
            var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8) };
            b.Classes.Add("ghost");
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            sp.Children.Add(new PhIcon { Kind = yt ? "monitor-play" : "film-strip", Width = 20, Height = 20, Foreground = (IBrush?)this.FindResource("AccentBrush") });
            var label = yt ? (YouTubeLink.IsYouTubeUrl(p) ? "유튜브" : VideoSites.SiteName(p)) + " · " + (_settings.OnlineTitles.GetValueOrDefault(p) ?? p) : Path.GetFileName(p);
            if (_settings.ResumePlayback && _settings.ResumePositions.TryGetValue(p, out var ms)) label += $"   ·   {MediaFormats.FormatTime(ms)}부터";
            sp.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            b.Content = sp;
            ToolTip.SetTip(b, p);
            b.Click += (_, _) => OpenPaths(new[] { p }, append: false, explicitFiles: true);
            RecentList.Children.Add(b);
        }
    }

    // ======================================================================
    // 재생 상태
    // ======================================================================
    private void OnPlaying()
    {
        _ytRetried = false;
        ApplyAudioState();   // 소리 장치가 새로 만들어지면 볼륨 · 음소거를 잊으므로 재생 시작마다 다시 적용
        BufferBox.IsVisible = false;
        UpdatePlayIcon();
    }

    private void OnLength(long len)
    {
        _length = len;
        if (len <= 0) return;
        RefreshLocalInfoTracks();   // 내 PC 파일: 영상 정보 칸에 길이 · 트랙 넣기
        try
        {
            var ch = _mp.FullChapterDescriptions(-1);
            _chapterStarts = ch.Select(c => c.TimeOffset).ToArray();
            _chapterNames = ch.Select(c => c.Name ?? "").ToArray();
            Seek.Markers = _chapterStarts.Select(s => (double)s / len).ToArray();
        }
        catch { /* 챕터 정보 없음 */ }

        if (_pendingSeekMs > 0 && _pendingSeekMs < len - 5000)
        {
            _mp.Time = _pendingSeekMs;
            if (!_pendingSeekQuiet) ShowToast("arrow-counter-clockwise", $"{MediaFormats.FormatTime(_pendingSeekMs)}부터 이어서 재생");
        }
        _pendingSeekMs = -1;
        _pendingSeekQuiet = false;
    }

    private void OnBuffering(float cache)
    {
        bool show = cache < 100f && _hasMedia;
#if DEBUG
        // 재생이 흐르기 시작한 뒤의 버퍼링(= 영상 · 소리 멈춤)만 남긴다
        if (show && !BufferBox.IsVisible && _ytFirstProgress && CurrentItem?.IsOnline == true)
            Trace.WriteLine($"[stall] @{_ytClock.ElapsedMilliseconds} t={_mp.Time} cache={cache:0}");
#endif
        BufferBox.IsVisible = show;
        if (show) BufferText.Text = $"버퍼링 중… {cache:0}%";
    }

    private void OnEnded()
    {
        if (RetryWithoutHlsIfInstantEnd()) return;   // HLS 를 못 열어 바로 끝난 경우
        OnEndedCore();
    }

    private void OnEndedCore()
    {
        if (_index >= 0 && _index < _queue.Count) _settings.ResumePositions.Remove(_queue[_index].Path);
        if (_settings.RepeatMode == 2) { PlayIndex(_index, allowResume: false); return; }
        int n = _settings.AutoPlayNext || _settings.RepeatMode == 1 ? NextIndex(wrap: _settings.RepeatMode == 1) : -1;
        if (n >= 0) { PlayIndex(n, allowResume: false); return; }
        _ended = true;
        Seek.Value = 1;
        UpdatePlayIcon();
        ShowControls();
    }

    private void UpdatePlayIcon()
    {
        if (s_playerClosed) return;
        bool playing = _mp.IsPlaying;
        PlayIcon.Kind = _ended ? "arrow-counter-clockwise" : playing ? "pause-fill" : "play-fill";
        ToolTip.SetTip(PlayButton, _ended ? "다시 보기" : playing ? "일시정지 (K)" : "재생 (K)");
    }

    private void TogglePlay()
    {
        if (!_hasMedia)
        {
            // 저장해 둔 플레이리스트만 있고 아직 재생 전이면 고른 줄(없으면 첫 줄)부터 재생
            if (_queue.Count > 0) PlayIndex(Math.Max(0, QueueList.SelectedIndex));
            else _ = OpenFilesAsync(append: false);
            return;
        }
        if (_ended) { PlayIndex(_index, allowResume: false); return; }
        if (_mp.IsPlaying) { _mp.SetPause(true); ShowToast("pause-fill", ""); }
        else { _mp.Play(); ShowToast("play-fill", ""); }
        ShowControls();
    }

    /// <summary>libvlc 시간을 기준으로 마지막 갱신 이후 흐른 시간을 더해 부드러운 현재 시각을 구한다.</summary>
    private long CurrentTime()
    {
        if (_seekTimer?.IsEnabled == true && OnlineSeekShown() is >= 0 and var shown) return shown;   // 온라인 이동을 걸어 둔 중
        long t = _mp.Time;
        if (t != _lastVlcTime) { _lastVlcTime = t; _sinceTime.Restart(); return t; }
        if (!_mp.IsPlaying) return t;
        float rate = _holdActive ? _settings.HoldSpeed : _rate;
        return t + (long)Math.Min(400, _sinceTime.ElapsedMilliseconds * rate);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
    private static bool LeftButtonDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

    /// <summary>지금 마우스가 영상 맨 위 · 맨 아래 띠에 있는지 (마우스를 다른 화면으로 옮겼어도 정확하게 — 실제 커서 위치로 본다).</summary>
    private bool CursorInTopZone() => GetCursorPos(out var p) && InRevealZone(new PixelPoint(p.X, p.Y));

    private void OnTick()
    {
        // 재생 중이 아니거나 창을 내려 두었으면 덜 자주 깨운다 (CPU 절약)
        var want = _hasMedia && WindowState != WindowState.Minimized ? TickFast : TickSlow;
        if (_tick.Interval != want) _tick.Interval = want;

        // 창 밖에서 손을 떼 '뗌' 신호를 못 받았어도 배속이 계속되지 않게 한다 (클릭으로는 치지 않음).
        if (_pressing && !LeftButtonDown() && (_holdActive || _longPress)) { _pressing = false; EndHold(); }

        // 전체 화면 · 미니 · 극장 모드에서만, 재생 중 3초 동안 입력이 없으면 컨트롤을 숨긴다.
        // 보통 창에서는 사이드바 · 제목 줄 · 플레이리스트 · 컨트롤 막대를 자동으로 숨기지 않는다.
        if ((_fullscreen || _mini || _theater) && _hasMedia && _controlsShown && _mp.IsPlaying && PagePlayer.IsVisible && !GearPanel.IsVisible && !Seek.IsScrubbing && !_holdActive
            && !BottomBar.IsPointerOver && !Rail.IsPointerOver && !TopBar.IsPointerOver && !QueuePanel.IsPointerOver
            && !(_pointerInTopZone && CursorInTopZone())   // 맨 위 · 맨 아래 띠에 마우스를 두는 동안은 계속 보인다
            && (DateTime.UtcNow - _lastActivity).TotalSeconds >= 3)
            HideControls();
        // 정보가 숨겨진 동안 마우스를 움직여 보인 커서도 3초 뒤 다시 숨긴다.
        else if (!_controlsShown && _cursorVisible && (DateTime.UtcNow - _lastActivity).TotalSeconds >= 3)
        {
            Overlay.Cursor = new Cursor(StandardCursorType.None);
            _cursorVisible = false;
        }

        UpdateQualityBadge();   // 자동 화질이 바뀌거나 영상 크기를 늦게 알게 되어도 따라간다 (바뀔 때만 다시 그림)
        UpdateAudioOnly();
        if (!_hasMedia) return;
        long len = _length > 0 ? _length : _mp.Length;
        long t = CurrentTime();
        SkipSponsorIfNeeded(t);   // 영상 속 협찬 · 홍보 구간이면 건너뜀
        CheckAudioDrops();        // 소리가 계속 버려지면 다시 맞춤
        CheckRelayRefusal();      // 재생 중 유튜브가 데이터를 거절하면 HLS · 새 주소로
        CheckArrowReleased();
        if (!Seek.IsScrubbing)
        {
            Seek.Value = _ended ? 1 : len > 0 ? (double)t / len : 0;
            TimeText.Text = $"{MediaFormats.FormatTime(t)} / {MediaFormats.FormatTime(len)}";
        }
        ChapterText.Text = ChapterAt(t) is { Length: > 0 } c ? "·  " + c : "";

        // 외부 자막
        var s = _extSub?.TextAt(t - _subDelayMs) ?? "";
        if (SubText.Text != s) SubText.Text = s;

        // 약 10초마다 이어보기 위치 저장 (타이머 간격이 바뀌어도 시간 기준으로)
        if (DateTime.UtcNow - _lastResumeSave >= TimeSpan.FromSeconds(10)) { _lastResumeSave = DateTime.UtcNow; SaveResume(); }
        _saveCounter++;
        CheckStartSound();   // 시작할 때: 재생이 흐르기 시작하면 붙잡아 둔 소리를 원래 볼륨으로
        YtMarkProgress();
        PrefetchNextIfReady();   // 온라인 영상이 잘 흐르면 다음 영상 정보를 미리
#if DEBUG
        // 개발용: 2초마다 재생 시각 · 버퍼링 여부를 남긴다 (끊김 측정)
        if (_saveCounter % 25 == 0) Trace.WriteLine($"[play] t={_mp.Time} state={_mp.State} buffering={BufferBox.IsVisible} rate={_mp.Rate:0.##} vol={_mp.Volume}");
#endif
    }

    private string ChapterAt(long t)
    {
        for (int i = _chapterStarts.Length - 1; i >= 0; i--)
            if (t >= _chapterStarts[i]) return _chapterNames[i];
        return "";
    }

    private void SaveResume()
    {
        if (_index < 0 || _index >= _queue.Count || !_hasMedia) return;
        if (!_settings.ResumePlayback) return;   // 이어보기를 끄면 위치도 남기지 않는다
        var item = _queue[_index];
        var path = item.Path;
        // 온라인 영상은 새 영상의 정보를 받는 중 · 버퍼링 중이면 기억하지 않는다
        // (그동안 플레이어에 남은 이전 영상의 시간이 새 영상 위치로 잘못 저장될 수 있다)
        if (item.IsOnline && (_ytChoice == null || BufferBox.IsVisible || _mp.State is not (VLCState.Playing or VLCState.Paused))) return;
        long len = _mp.Length, t = _mp.Time;
        if (len < 60_000) return;                                   // 1분 미만 영상은 기억하지 않는다
        if (t >= AppSettings.MinResumeMs && t < len - 10_000) _settings.SetResume(path, t);
        else _settings.ResumePositions.Remove(path);
        SaveSettings();
    }

    /// <summary>
    /// 소리만 있는 파일(음악 등)이면 검은 화면 대신 가운데에 음표 아이콘과 '소리만 있는 파일' 을 보인다.
    /// 재생이 0.5초 넘게 흘렀는데도 영상 트랙이 없을 때만 (HLS 등 영상 트랙이 늦게 잡히는 경우 깜빡이지 않게).
    /// </summary>
    private void UpdateAudioOnly()
    {
        bool show = false;
        if (_hasMedia && !IdlePanel.IsVisible && (_mp.State == VLCState.Playing || _mp.State == VLCState.Paused) && _mp.Time > 500)
        {
            try { show = _mp.VideoTrackCount == 0; } catch { }
        }
        if (AudioOnlyPanel.IsVisible != show) AudioOnlyPanel.IsVisible = show;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>창을 화면에서만 감춘다 (Avalonia 상태는 그대로). 끌 때 정리하는 동안 창이 남아 보이지 않게.</summary>
    private static void HideNative(TopLevel? t)
    {
        try { if (t?.TryGetPlatformHandle()?.Handle is { } h && h != IntPtr.Zero) ShowWindow(h, 0); } catch { }
    }

    private void ShutdownPlayer()
    {
        // 화면은 Closing 첫 처리기에서 이미 숨겼다. 유튜브를 여는 중이면 아래 libvlc 정리가 1.5초까지 걸려
        // 예전엔 그동안 창이 그대로 남아 '늦게 꺼지는' 것처럼 보였다.
        ExitLog("ShutdownPlayer start");
        _ytCts?.Cancel();   // 받고 있던 영상 정보(yt-dlp)도 그만둔다
        SaveResume();
        SaveListsOnExit();
        _settings.Save();
        _saveTimer?.Stop();
        _tick.Stop();
        s_playerClosed = true;   // 이제부터 libvlc 이벤트로 미뤄 둔 UI 작업은 실행하지 않는다 (해제된 엔진을 건드려 죽던 문제)
        ExitLog("saved");
        _localThumbs?.Shutdown();   // 미리보기용 작은 재생기도 멈춘다
        var mp = _mp;
        // libvlc 는 멈추기만 하고 해제(Dispose)하지 않는다. 해제하면, 끄는 동안 아직 남아 있는 타이머 · 미뤄 둔 작업 ·
        // 유튜브 받기 뒤 이어지는 작업이 _mp 를 건드릴 때 해제된 메모리를 읽어 프로그램이 통째로 죽는다(AccessViolation,
        // 2026-12-04 UpdatePlayIcon 에서 실제로 남). 프로세스가 끝나면 윈도우가 메모리 · 스레드를 모두 거둔다.
        // 멈추기는 UI 스레드를 막을 수 있어 백그라운드에서 한다.
        bool done = Task.Run(() =>
        {
            try { mp.Stop(); ExitLog("vlc stopped"); } catch (Exception ex) { ExitLog("vlc error " + ex.Message); }
        }).Wait(1500);
        ExitLog($"vlc cleanup finished={done}");
        _relay?.Dispose();
        ClearBrowserDataOnExit();   // 창은 이미 숨겨 있어 기다려도 늦게 꺼지는 것처럼 보이지 않는다
        ExitLog("ShutdownPlayer end");
    }

    [Conditional("DEBUG")]
    private static void ExitLog(string s) => Trace.WriteLine($"[exit] {DateTime.Now:HH:mm:ss.fff} {s}");

    // ======================================================================
    // 탐색 · 볼륨 · 속도
    // ======================================================================
    private void SeekTo(long ms)
    {
        if (!_hasMedia) return;
        long len = _mp.Length;
        if (len > 0) ms = Math.Clamp(ms, 0, Math.Max(0, len - 500));
        if (_ended) { _pendingSeekMs = ms; PlayIndex(_index, allowResume: false); _pendingSeekMs = ms; return; }
        if (CurrentItem?.IsOnline == true) { QueueOnlineSeek(Math.Max(0, ms)); return; }
        _mp.Time = Math.Max(0, ms);
        _lastVlcTime = -1;
    }

    // ---------- 온라인 영상 이동 (연달아 누른 이동을 하나로) ----------
    // libvlc 의 HLS(유튜브 기본 재생 방식)는 앞 이동이 끝나기 전에 다시 이동하면 'not seekable' 로 거절하고
    // 원래 자리로 돌아가 버린다(→ 키를 여러 번 누르면 버퍼링만 보이고 제자리). 그래서 온라인 영상은
    // 잠깐(0.3초) 모았다가 마지막 위치로 한 번만 보내고, 앞 이동이 자리 잡을 때까지 다음 이동을 기다리게 한다.
    // 그래도 원래 자리로 돌아가면 한 번 더 보낸다.
    private long _seekTarget = -1, _seekSent = -1, _seekFrom;
    private DateTime _seekQueuedAt, _seekSentAt;
    private bool _seekRetried;
    private DispatcherTimer? _seekTimer;

    /// <summary>이동을 걸어 둔 동안 화면에 보일 시각(걸어 둔 목표 또는 막 보낸 목표). 없으면 -1.</summary>
    private long OnlineSeekShown() =>
        _seekTarget >= 0 ? _seekTarget : _seekSent >= 0 && DateTime.UtcNow - _seekSentAt < TimeSpan.FromSeconds(1.5) ? _seekSent : -1;

    private void QueueOnlineSeek(long ms)
    {
        _seekTarget = ms;
        _seekQueuedAt = DateTime.UtcNow;
        _seekTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) => PumpOnlineSeek());
        _seekTimer.Start();
        _lastVlcTime = -1;
    }

    private void CancelOnlineSeek()
    {
        _seekTarget = _seekSent = -1;
        _seekTimer?.Stop();
    }

    private void PumpOnlineSeek()
    {
        var now = DateTime.UtcNow;
        if (!_hasMedia || CurrentItem?.IsOnline != true) { CancelOnlineSeek(); return; }
        long t = _mp.Time;
        // libvlc 는 이동을 받자마자 시각을 목표로 바꿔 보이므로(실제로 갔는지와 상관없이),
        // 목표를 지나 흐르기 시작해야 '자리 잡음', 목표에서 멀리 떨어진 곳에서 흐르면 '거절당해 돌아감'.
        // HLS 는 조각(약 7초) 경계에 자리 잡으므로 목표보다 몇 초 앞일 수 있다. 원래 자리(+흐른 시간)에 더 가까우면 '돌아감'.
        bool paused = _mp.State == VLCState.Paused;
        long oldPos = _seekFrom + (long)(now - _seekSentAt).TotalMilliseconds;
        bool nearOld = Math.Abs(t - oldPos) < Math.Abs(t - _seekSent);
        bool landed = _seekSent >= 0 && now - _seekSentAt > TimeSpan.FromMilliseconds(500) && t != _seekSent && !nearOld
                      && t >= _seekSent - 10000 && t <= _seekSent + 15000
                      || _seekSent >= 0 && paused && now - _seekSentAt > TimeSpan.FromSeconds(1.5);
        bool bounced = _seekSent >= 0 && !landed && now - _seekSentAt > TimeSpan.FromSeconds(1) && t != _seekSent && nearOld;
        if (_seekTarget >= 0)
        {
            if (now - _seekQueuedAt < TimeSpan.FromMilliseconds(300)) return;   // 아직 연달아 누르는 중
            if (_seekSent >= 0 && !landed && !bounced && now - _seekSentAt < TimeSpan.FromSeconds(4)) return;   // 앞 이동이 자리 잡는 중
            Send(_seekTarget);
            _seekTarget = -1;
            return;
        }
        if (_seekSent < 0 || landed) { _seekSent = -1; _seekTimer?.Stop(); return; }
        if (bounced && !_seekRetried)
        {
            Trace.WriteLine($"[seek] bounced to {t}, resend {_seekSent}");
            Send(_seekSent);
            _seekRetried = true;   // 다시 보내기는 한 번만
            return;
        }
        if (now - _seekSentAt > TimeSpan.FromSeconds(10)) { _seekSent = -1; _seekTimer?.Stop(); }

        void Send(long ms)
        {
            _seekRetried = false;
            _seekFrom = _mp.Time == _seekSent && _seekSent >= 0 ? _seekFrom : _mp.Time;   // 이동 전 실제 자리
            _seekSent = ms;
            _seekSentAt = now;
            _mp.Time = ms;
            _lastVlcTime = -1;
        }
    }

    private void SeekBy(long deltaMs)
    {
        if (!_hasMedia) return;
        // 키보드(←/→, J/L)로 이동할 때는 재생하던 그대로 위치만 옮기고, 이동한 시간만 잠깐 작게 보인다 (재생 정보는 안 띄움).
        long from = CurrentItem?.IsOnline == true && OnlineSeekShown() is >= 0 and var shown ? shown : _mp.Time;
        SeekTo(from + deltaMs);
        ShowToast(deltaMs < 0 ? "rewind-fill" : "fast-forward-fill", $"{Math.Abs(deltaMs) / 1000}초", small: true);
    }

    // ---------- 진행 막대 끌기 ----------
    private bool _scrubbing;          // 내 PC 파일을 끄는 중 (화면이 따라오고 소리는 잠깐 끔)
    private DateTime _lastScrubSeek;
    private DispatcherTimer? _scrubTrail;
    private long _scrubPendingMs;
    private const double ScrubGapMs = 150;

    private void ScrubSeek(long ms)
    {
        _lastScrubSeek = DateTime.UtcNow;
        _mp.Time = ms;
        _lastVlcTime = -1;
    }

    private void OnScrubTrail(object? sender, EventArgs e)
    {
        _scrubTrail?.Stop();
        if (_scrubbing && Seek.IsScrubbing) ScrubSeek(_scrubPendingMs);
    }

    private void OnSeekUser(double v, bool final)
    {
        long len = _mp.Length;
        if (len <= 0) return;
        long ms = (long)(v * len);
        TimeText.Text = $"{MediaFormats.FormatTime(ms)} / {MediaFormats.FormatTime(len)}";
        if (final)
        {
            _scrubTrail?.Stop();
            SeekTo(ms);   // 놓은 자리로 정확히
            if (_scrubbing) { _scrubbing = false; ApplyAudioState(); }
        }
        else if (CurrentItem is { IsOnline: false } && _hasMedia && !_ended)
        {
            // 내 PC 파일: 끄는 동안 화면이 그 자리를 바로 보여 준다 (0.15초에 한 번까지 — 가볍게).
            // 유튜브 등 온라인 영상은 자리를 옮길 때마다 인터넷에서 새로 받아야 해 버벅이므로 미리보기 그림으로 대신한다(OnSeekHover).
            if (!_scrubbing) { _scrubbing = true; ApplyAudioState(); }   // 끄는 동안 소리 끔
            var now = DateTime.UtcNow;
            double since = (now - _lastScrubSeek).TotalMilliseconds;
            if (since >= ScrubGapMs)
            {
                _scrubTrail?.Stop();
                ScrubSeek(ms);
            }
            else
            {
                // 너무 잦아 건너뛴 자리: 마우스를 멈추고 누르고만 있어도 마지막 자리가 화면에 나오도록 잠시 뒤 한 번 더
                _scrubPendingMs = ms;
                _scrubTrail ??= new DispatcherTimer();
                _scrubTrail.Stop();
                _scrubTrail.Interval = TimeSpan.FromMilliseconds(ScrubGapMs - since);
                _scrubTrail.Tick -= OnScrubTrail;
                _scrubTrail.Tick += OnScrubTrail;
                _scrubTrail.Start();
            }
        }
        Activity();
    }

    private double? _hoverFrac;
    private double _hoverX;

    private void OnSeekHover(double? frac, double x)
    {
        _hoverFrac = frac; _hoverX = x;
        long len = _mp.Length;
        if (frac == null || len <= 0) { SeekTip.IsVisible = false; return; }
        long ms = (long)(frac.Value * len);
        var ch = ChapterAt(ms);
        SeekTipText.Text = ch.Length > 0 ? $"{MediaFormats.FormatTime(ms)}  ·  {ch}" : MediaFormats.FormatTime(ms);
        bool thumb = ShowSeekThumb(ms);
        Canvas.SetTop(SeekTip, thumb ? -34 - SeekThumbBox.Height - 4 : -34);
        SeekTip.IsVisible = true;
        double w = SeekTip.Bounds.Width > 0 ? SeekTip.Bounds.Width : thumb ? 212 : 60;
        Canvas.SetLeft(SeekTip, Math.Clamp(x - w / 2, 0, Math.Max(0, Seek.Bounds.Width - w)));
    }

    private void SetVolume(int v, bool toast)
    {
        v = Math.Clamp(v, 0, 100);
        VolBar.Value = v / 100.0;
        _settings.Volume = v;
        if (v > 0) _settings.Muted = false;   // 소리를 올리면 음소거 풀기
        ApplyAudioState();
        UpdateVolumeIcon();
        if (toast) ShowToast(v == 0 ? "speaker-x" : v < 40 ? "speaker-low" : "speaker-high", $"{v}%");
        SaveSettings();
    }

    private void ToggleMute()
    {
        // 기준은 앱 설정(_settings.Muted). libvlc 의 Mute 값은 소리 장치가 새로 만들어질 때(새 영상 등) 잊혀서
        // 그 값을 뒤집으면 아이콘과 실제 소리가 거꾸로 될 수 있다.
        _settings.Muted = !_settings.Muted;
        ApplyAudioState();
        UpdateVolumeIcon();
        ShowToast(_settings.Muted ? "speaker-x" : "speaker-high", _settings.Muted ? "음소거" : $"{_settings.Volume}%");
        SaveSettings();
    }

    /// <summary>앱 설정의 볼륨 · 음소거를 libvlc 에 다시 적용한다 (재생이 시작될 때마다 · 되감기 끝날 때).</summary>
    private void ApplyAudioState()
    {
        try
        {
            _mp.Volume = (int)Math.Round(_settings.Volume * _rateGain);   // _rateGain: 속도 바꿀 때 잠깐 줄임
            _mp.Mute = _settings.Muted || _rewindMuting || _scrubbing;   // _scrubbing: 진행 막대를 끄는 동안
#if DEBUG
            if (_fadeTimer == null) Trace.WriteLine($"[audio] apply volume={_settings.Volume} mute={_settings.Muted || _rewindMuting}");
#endif
        }
        catch { }
    }

    private void UpdateVolumeIcon()
    {
        int v = _settings.Volume;
        bool muted = _settings.Muted || v == 0;
        VolIcon.Kind = muted ? "speaker-x" : v < 40 ? "speaker-low" : "speaker-high";
        VolBar.Opacity = muted ? 0.45 : 1;
    }

    private static readonly float[] Speeds = { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f, 4f };

    private void SetRate(float r)
    {
        _rate = r;
        if (!_holdActive && !_keyHoldActive) ChangeRate(r);
        SpeedText.Text = Math.Abs(r - 1f) < 0.001f ? "1x" : r.ToString("0.##") + "x";
        ShowToast("fast-forward-fill", r.ToString("0.##") + "x");
    }

    private void StepRate(int dir)
    {
        int i = Array.FindIndex(Speeds, s => s >= _rate - 0.001f);
        if (i < 0) i = Speeds.Length - 1;
        if (dir > 0 && Math.Abs(Speeds[i] - _rate) < 0.001f) i++;
        else if (dir < 0) i--;
        SetRate(Speeds[Math.Clamp(i, 0, Speeds.Length - 1)]);
    }

    // ======================================================================
    // 영상 클릭: 한 번=재생/정지, 두 번=전체 화면, 길게 누르기=배속
    // ======================================================================
    private void OnVideoPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(ClickLayer).Properties;
        if (!props.IsLeftButtonPressed) return;
        // 정보가 숨겨져 있으면: 길게 누르면 바로 배속, 짧게 클릭하면 '정보 보이기'만 (일시정지하지 않음).
        // 누르는 순간 정보를 띄우면 배치가 바뀌어 누름이 흔들리므로, 떼는 순간에 정한다.
        _revealPress = !_controlsShown && _hasMedia;
        if (!_revealPress) Activity();
        if (GearPanel.IsVisible) { CloseGear(); e.Handled = true; return; }
        if (!_hasMedia) return;
        if (e.ClickCount >= 2)
        {
            _clickTimer.Stop();
            _holdTimer.Stop();
            _pressing = false;
            SetFullscreen(!_fullscreen);
            e.Handled = true;
            return;
        }
        // 전체 화면 · 극장 · 미니: 맨 위 · 맨 아래 띠(정보 · 컨트롤 자리)는 길게 눌러 배속하지 않고 정보만 보인다.
        // 배속은 그 사이 가운데 영역에서 (위 · 아래 띠는 마우스만 가져가도 정보가 뜨는 자리라 누름이 겹치지 않게).
        if ((_fullscreen || _theater || _mini) && CursorInTopZone())
        {
            _revealPress = false;
            ShowControls();
            e.Handled = true;
            return;
        }
        _pressing = true;
        _longPress = false;
        e.Pointer.Capture(ClickLayer);
        _holdTimer.Stop();
        _holdTimer.Start();
        e.Handled = true;
    }

    private void OnVideoReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_pressing) return;
        // 길게 누른 것인지 먼저 기억한다. 아래 Capture(null) 이 PointerCaptureLost → EndHold 를 불러
        // _holdActive 를 지우기 때문에, 순서가 바뀌면 손을 뗄 때 '클릭'으로 보고 일시정지해 버린다.
        bool wasLong = _holdActive || _longPress;
        _pressing = false;
        _holdTimer.Stop();
        e.Pointer.Capture(null);
        EndHold();
        if (wasLong) return;   // 길게 누른 뒤 떼는 것은 클릭이 아니다 (일시정지하지 않음)
        if (_revealPress) { _revealPress = false; ShowControls(); return; }   // 숨긴 정보를 보이게 하는 클릭
        _clickTimer.Stop();
        _clickTimer.Start();   // 더블클릭이 아니면 잠시 뒤 재생/일시정지
    }

    private void BeginHold()
    {
        if (!_pressing || !_hasMedia || !_mp.IsPlaying) return;
        _holdActive = true;
        ChangeRate(_settings.HoldSpeed);
        HoldText.Text = $"{_settings.HoldSpeed:0.#}배속";
        HoldPill.IsVisible = true;
        // 마우스로 길게 눌러 빨리 보는 동안에는 위 · 아래 정보(제목 줄 · 컨트롤 막대)를 숨겨 영상만 보이게 한다.
        // (보통 창에서는 원래 숨기지 않는 화면이라 그대로 둔다)
        if ((_fullscreen || _theater || _mini) && _controlsShown) HideControls();
        Overlay.Cursor = Cursor.Default;   // 누르고 있는 동안 커서는 보이게
        _cursorVisible = true;
    }

    private void EndHold()
    {
        _pressing = false;
        _holdTimer.Stop();
        if (!_holdActive) return;
        _holdActive = false;
        if (s_playerClosed) return;   // 창을 닫으며 마우스 잡기가 풀린 경우: 엔진을 정리하는 중이라 속도를 되돌리지 않는다
        if (!_keyHoldActive) ChangeRate(_rate);
        HoldPill.IsVisible = false;
    }

    // ======================================================================
    // 컨트롤 표시 · 알림
    // ======================================================================
    /// <summary>
    /// 마우스 · 키보드 입력이 있었다. 정보가 보이는 중이면 숨김 시계를 다시 맞춘다.
    /// 정보가 숨겨진 뒤에는 영상을 클릭하거나(OnVideoPressed) 마우스를 맨 위 띠로 가져가야 다시 보인다(OnAnyPointerMoved).
    /// 다른 곳에서 마우스를 움직이면 커서만 보인다.
    /// </summary>
    private void Activity(bool pointer = true)
    {
        _lastActivity = DateTime.UtcNow;
        if (!_controlsShown && pointer && !_cursorVisible)
        {
            Overlay.Cursor = Cursor.Default;
            _cursorVisible = true;
        }
    }

    private bool _cursorVisible = true;

    // 마지막 마우스 위치(화면 좌표). 화면 배치가 바뀔 때 생기는 가짜 '움직임'은 무시한다.
    private PixelPoint? _lastPointerScreen;

    private void OnAnyPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Visual v || TopLevel.GetTopLevel(v) is not { } tl) { Activity(); return; }
        var p = tl.PointToScreen(e.GetPosition(tl));
        if (_lastPointerScreen is { } last && Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) < 3) return;
        _lastPointerScreen = p;
        Activity();
        // 전체 화면 · 극장 · 미니에서 정보가 숨은 뒤 마우스를 영상 맨 위 띠(제목 · 캡처 버튼 자리)나
        // 맨 아래 띠(재생 막대 · 컨트롤 · 설정 자리)로 가져가면 정보를 다시 보인다
        _pointerInTopZone = InRevealZone(p);
        if (_pointerInTopZone && !_controlsShown && _hasMedia && (_fullscreen || _theater || _mini) && PagePlayer.IsVisible)
            ShowControls();
    }

    /// <summary>마우스가 영상 영역 맨 위 띠(높이 80)나 맨 아래 띠(높이 130, 컨트롤 막대 자리)에 있으면 정보를 숨기지 않는다.</summary>
    private const double TopZoneHeight = 80, BottomZoneHeight = 130;
    private bool _pointerInTopZone;   // 위 또는 아래 띠

    private bool InRevealZone(PixelPoint screen)
    {
        try
        {
            if (TopLevel.GetTopLevel(Overlay) is not { } tl) return false;
            var origin = Overlay.PointToScreen(new Point(0, 0));
            double s = tl.RenderScaling;
            double x = (screen.X - origin.X) / s, y = (screen.Y - origin.Y) / s;
            double w = Overlay.Bounds.Width, h = Overlay.Bounds.Height;
            if (x < 0 || x > w || y < 0 || y > h) return false;
            double top = Math.Max(TopZoneHeight, TopOverlay.Bounds.Height);
            double bottom = Math.Max(BottomZoneHeight, BottomBar.Bounds.Height + 20);
            return y < top || y > h - bottom;
        }
        catch { return false; }
    }

    private void ShowControls()
    {
        _lastActivity = DateTime.UtcNow;
        _controlsShown = true;
        SetShown(BottomBar, _hasMedia, fade: true);
        SetShown(TopOverlay, _hasMedia && (_fullscreen || _theater || _mini), fade: true);
        SetShown(TopFullButton, _hasMedia && _fullscreen, fade: true);   // 창 모드에서는 제목 줄의 버튼을 쓴다
        UpdateExitButtons();
        SetShown(TopShotButton, _hasMedia && _fullscreen, fade: true);   // 전체 화면 오른쪽 위 캡처 버튼
        Overlay.Cursor = Cursor.Default;
        _cursorVisible = true;
        ApplySubtitleStyle();
    }

    private void HideControls()
    {
        _controlsShown = false;
        SetShown(BottomBar, false, fade: true);
        SetShown(TopOverlay, false, fade: true);
        SetShown(TopFullButton, false, fade: true);
        UpdateExitButtons();
        SetShown(TopShotButton, false, fade: true);
        SeekTip.IsVisible = false;
        Overlay.Cursor = new Cursor(StandardCursorType.None);
        _cursorVisible = false;
        ApplySubtitleStyle();
    }

    private void ShowToast(string icon, string text, bool small = false, bool corner = false)
    {
        // corner: 영상 가운데를 가리지 않게 오른쪽 아래 구석에 작게 (화면 캡처 알림)
        if (corner) small = true;
        Toast.HorizontalAlignment = corner ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Toast.VerticalAlignment = corner ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        Toast.Margin = corner ? new Thickness(16, 16, 20, BottomBar.IsVisible ? BottomBar.Bounds.Height + 12 : 20) : new Thickness(16);
        // small: 키보드 이동처럼 잠깐 작게 (아이콘 16 · 글자 13)
        // 좁은 창(세로 영상 · 미니)에서는 보통 알림도 조금 작게 → 잘리거나 여러 줄로 깨지지 않게
        bool tight = small || _narrowToast;
        ToastIcon.Width = ToastIcon.Height = small ? 16 : _narrowToast ? 22 : 30;
        ToastText.FontSize = small ? 13 : _narrowToast ? 14 : 18;
        Toast.Padding = tight ? new Thickness(14, 8) : new Thickness(22, 14);
        Toast.CornerRadius = new CornerRadius(small ? 12 : 18);
        // 아이콘과 글자 사이 (글자가 없으면 아이콘만 가운데)
        ToastIcon.Margin = new Thickness(0, 0, text.Length > 0 ? (small ? 6 : 12) : 0, 0);
        ToastIcon.Kind = icon;
        ToastText.Text = text;
        ToastText.IsVisible = text.Length > 0;
        Toast.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    // ======================================================================
    // 자막
    // ======================================================================
    private void LoadExternalSubtitle(string path, bool select, bool quiet = false)
    {
        try
        {
            var enc = string.IsNullOrEmpty(_settings.SubtitleEncoding) ? null : _settings.SubtitleEncoding;
            var track = SubtitleParser.Load(path, enc);
            if (track.Cues.Count == 0) { if (!quiet) ShowToast("closed-captioning", "자막을 읽지 못했습니다"); return; }
            _extSubs.RemoveAll(t => t.Name == track.Name);
            _extSubs.Add(track);
            if (select)
            {
                _extSub = track;
                _mp.SetSpu(-1);   // 내장 자막과 겹치지 않게
                if (!quiet) ShowToast("closed-captioning", "자막: " + track.Name);
            }
        }
        catch (Exception ex)
        {
            if (!quiet) ShowToast("closed-captioning", "자막 오류: " + ex.Message);
        }
    }

    private async Task PickSubtitleFileAsync()
    {
        var res = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "자막 파일 선택",
            FileTypeFilter = new[] { new FilePickerFileType("자막") { Patterns = MediaFormats.SubtitleExtensions.Concat(new[] { ".sami" }).Select(e => "*" + e).ToArray() } },
        });
        var p = res.FirstOrDefault()?.TryGetLocalPath();
        if (p == null) return;
        if (SubtitleParser.TextExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)) LoadExternalSubtitle(p, select: true);
        else { _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(p).AbsoluteUri, true); ShowToast("closed-captioning", "자막: " + Path.GetFileName(p)); }
    }

    private bool SubtitlesOn => _extSub != null || _mp.Spu >= 0;

    private void ToggleSubtitles()
    {
        if (!_hasMedia) return;
        if (SubtitlesOn)
        {
            if (_mp.Spu >= 0) _lastEmbeddedSpu = _mp.Spu;
            _extSub = null;
            SubText.Text = "";
            _mp.SetSpu(-1);
            ShowToast("closed-captioning", "자막 끔");
        }
        else if (_extSubs.Count == 0 && CurrentYt is { } yv
                 && (YtPick.PickCaption(yv, 1, "ko") ?? YtPick.PickCaption(yv, 2, "ko")) is { } cap)
        {
            _ = LoadYtCaptionAsync(cap, quiet: false);
            return;
        }
        else if (_extSubs.Count > 0)
        {
            _extSub = _extSubs[0];
            ShowToast("closed-captioning", "자막: " + _extSub.Name);
        }
        else
        {
            var spu = _lastEmbeddedSpu >= 0 ? _lastEmbeddedSpu
                : _mp.SpuDescription.Where(d => d.Id >= 0).Select(d => d.Id).DefaultIfEmpty(-1).First();
            if (spu >= 0) { _mp.SetSpu(spu); ShowToast("closed-captioning", "자막 켬"); }
            else ShowToast("closed-captioning", "자막이 없습니다");
        }
        UpdateSubButton();
    }

    private void UpdateSubButton() => SubButton.Classes.Set("on", SubtitlesOn);

    // ---------- 화질 표 (자막 버튼 왼쪽) ----------
    private string? _qualityShown, _qualityTip;

    /// <summary>
    /// 지금 영상의 화질을 아래 막대에 보인다. 온라인 영상은 자동이면 AUTO, 고른 화질이면 1080p · 4K,
    /// 내 PC 파일은 영상 크기. 재생 중 화질이 바뀌면(자동 화질 · 화질 메뉴 · 다음 영상) 다시 바꾼다.
    /// </summary>
    private void UpdateQualityBadge()
    {
        string? text = null, tip = null;
        if (_hasMedia && !_mini)
        {
            uint w = 0, h = 0;
            try { if (!_mp.Size(0, ref w, ref h)) { w = 0; h = 0; } } catch { w = 0; h = 0; }
            if ((w == 0 || h == 0) && _videoW > 0 && _videoH > 0) { w = (uint)_videoW; h = (uint)_videoH; }
            int actual = w > 0 && h > 0 ? (int)Math.Min(w, h) : 0;   // 세로 영상도 짧은 변으로 (1080×1920 → 1080p)

            if (CurrentItem is { IsOnline: true })
            {
                if (_ytMaxHeight <= 0)
                {
                    text = "AUTO";
                    tip = actual > 0 ? $"화질: 자동 · 지금 {HeightLabel(actual)}" : "화질: 자동";
                }
                else
                {
                    text = HeightLabel(_ytChoice?.Video.QualityHeight is > 0 and var q ? q : _ytMaxHeight);
                    tip = "화질: " + text;
                }
            }
            else if (actual > 0)
            {
                text = HeightLabel(actual);
                tip = $"영상 크기: {w}×{h}";
            }
        }
        // 세로 영상은 영상 영역이 좁지만(440 미만) 화질 표는 작아(약 30) 넘치지 않으므로 늘 보인다 (미니 플레이어만 빼고 — 위에서 text = null)
        QualityButton.IsVisible = text != null;
        // 바뀐 것이 있을 때만 다시 그린다 (매 틱마다 같은 값을 넣지 않게)
        if (text != _qualityShown) { _qualityShown = text; QualityText.Text = text ?? ""; }
        if (tip != _qualityTip) { _qualityTip = tip; ToolTip.SetTip(QualityButton, tip); }
    }

    /// <summary>영상 높이(짧은 변)를 흔히 쓰는 이름으로: 2160 → 4K, 1072 → 1080p 처럼 가까운 단계로 맞춘다.</summary>
    private static string HeightLabel(int h)
    {
        foreach (var (step, name) in new[] { (4320, "8K"), (2160, "4K"), (1440, "1440p"), (1080, "1080p"), (720, "720p"),
                                             (480, "480p"), (360, "360p"), (240, "240p"), (144, "144p") })
            if (h >= step * 0.9) return name;
        return h + "p";
    }

    private void AdjustSubDelay(long deltaMs)
    {
        _subDelayMs = deltaMs == 0 ? 0 : _subDelayMs + deltaMs;
        _mp.SetSpuDelay(_subDelayMs * 1000);   // 내장 자막도 같이 (마이크로초)
        ShowToast("closed-captioning", "자막 싱크 " + FormatDelay(_subDelayMs));
    }

    private static string FormatDelay(long ms) =>
        ms == 0 ? "0초" : (ms > 0 ? "+" : "−") + (Math.Abs(ms) / 1000.0).ToString("0.0") + "초" + (ms > 0 ? " (늦게)" : " (빠르게)");

    /// <summary>자막 색·크기·위치를 화면과 설정 미리보기에 적용한다.</summary>
    private void ApplySubtitleStyle()
    {
        IBrush fill;
        try { fill = new SolidColorBrush(Color.Parse(_settings.SubtitleColor)); } catch { fill = Brushes.White; }
        double scale = _settings.SubtitleScale / 100.0;
        if (SubSizeText != null) SubSizeText.Text = $"{_settings.SubtitleScale}%";
        if (SubPosText != null) SubPosText.Text = $"{_settings.SubtitleBottom}%";

        foreach (var t in new[] { SubText, SubPreview })
        {
            if (t == null) continue;
            t.Fill = fill;
            t.Outline = _settings.SubtitleOutline;
            t.Box = _settings.SubtitleBox;
        }
        if (SubPreview != null) SubPreview.FontSize = 22 * scale;
        if (SubText == null || Overlay == null) return;

        double h = Overlay.Bounds.Height > 0 ? Overlay.Bounds.Height : 600;
        double w = Overlay.Bounds.Width > 0 ? Overlay.Bounds.Width : 1000;
        // 실제 영상 영역 기준: 가로 영상은 높이, 세로 영상은 폭에 맞춰 글자 크기를 정하고 영상 폭 안에서 줄을 바꾼다.
        var (vw, vh) = DisplayedVideoSize(w, h);
        SubText.FontSize = Math.Max(12, Math.Min(vw, vh) * 0.05 * scale);
        SubText.MaxWidth = Math.Max(120, vw * 0.92);
        double bottom = (h - vh) / 2 + vh * _settings.SubtitleBottom / 100.0;
        if (_controlsShown && _hasMedia) bottom = Math.Max(bottom, 88);   // 컨트롤 막대에 가리지 않게
        SubText.Margin = new Thickness(0, 0, 0, bottom);
    }

    // ======================================================================
    // 스크린샷 · 프레임
    // ======================================================================
    private void TakeScreenshot()
    {
        if (!_hasMedia) return;
        try
        {
            var dir = _settings.EffectiveScreenshotFolder;
            Directory.CreateDirectory(dir);
            var name = $"{SafeName(CurrentTitle ?? "VidPlay")}_{MediaFormats.FormatTime(_mp.Time).Replace(':', '.')}_{DateTime.Now:yyyyMMdd-HHmmss}.png";
            var path = Path.Combine(dir, name);
            // 파일에는 영상 프레임만 들어간다 (libvlc 가 원본 해상도 그대로 저장 — 컨트롤 · 알림 · 앱이 그린 자막은 들어가지 않음).
            // 알림은 보고 있는 영상을 가리지 않게 구석에 작게, 파일 이름 없이.
            if (_mp.TakeSnapshot(0, path, 0, 0)) ShowToast("camera", "캡처 저장", corner: true);
            else ShowToast("camera", "화면을 캡처하지 못했습니다", corner: true);
        }
        catch (Exception ex) { ShowToast("camera", "화면 캡처 오류: " + ex.Message, corner: true); }
    }

    private static string SafeName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Length > 60 ? s[..60] : s;
    }

    private void FrameStep(int dir)
    {
        if (!_hasMedia) return;
        if (_mp.IsPlaying) _mp.SetPause(true);
        if (dir > 0) _mp.NextFrame();
        else { _mp.Time = Math.Max(0, _mp.Time - 42); _lastVlcTime = -1; }
        ShowControls();
    }

    // ======================================================================
    // 단축키 (유튜브와 같은 배치)
    // ======================================================================
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (!PagePlayer.IsVisible)
        {
            // 설정 · 정보 화면: 전체 화면 · 미니 · 극장이면 Esc 로 기본 화면으로 ('기본 화면으로' 버튼 툴팁의 Esc)
            if (e.Key == Key.Escape && (_fullscreen || _mini || _theater)) { ExitToNormalView(); e.Handled = true; }
            return;
        }
        // 글 상자에서는 글자 입력에 키를 쓴다. 단, 읽기 전용 '영상 정보' 칸은 복사 · 선택 키만 쓰고 나머지는 플레이어로
        if (e.Source is TextBox tb && (tb != InfoText || IsInfoSelectKey(e))) return;
        Activity(pointer: false);   // 정보가 보이는 중이면 계속 보이게 (숨겨졌으면 그대로 둔다)
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        long step = _settings.SeekSeconds * 1000L;
        bool handled = true;

        switch (e.Key)
        {
            case Key.O when ctrl: _ = OpenFilesAsync(append: false); break;
            case Key.V when ctrl: _ = PasteLinksAsync(append: shift); break;
            case Key.Space or Key.K: TogglePlay(); break;
            case Key.J: SeekBy(-10_000); break;
            case Key.L: SeekBy(10_000); break;
            case Key.Left: OnArrowDown(Key.Left, step); break;    // 짧게: 5초 뒤로, 2초 넘게: 되감기
            case Key.Right: OnArrowDown(Key.Right, step); break;  // 짧게: 5초 앞으로, 2초 넘게: 배속 재생
            case Key.Up: SetVolume(_settings.Volume + 5, toast: true); break;
            case Key.Down: SetVolume(_settings.Volume - 5, toast: true); break;
            case Key.M: ToggleMute(); break;
            case Key.F: SetFullscreen(!_fullscreen); break;
            case Key.T: SetTheater(!_theater); break;
            case Key.I: SetMini(!_mini); break;
            case Key.C: ToggleSubtitles(); break;
            case Key.Q: ToggleQueuePanel(); break;
            case Key.N when shift: PlayNext(userAction: true); break;
            case Key.P when shift: PlayPrevious(); break;
            case Key.P: TakeScreenshot(); break;
            case Key.OemPeriod when shift: StepRate(+1); break;
            case Key.OemComma when shift: StepRate(-1); break;
            case Key.OemPeriod: FrameStep(+1); break;
            case Key.OemComma: FrameStep(-1); break;
            case Key.OemOpenBrackets: AdjustSubDelay(-100); break;
            case Key.OemCloseBrackets: AdjustSubDelay(+100); break;
            case Key.OemPipe or Key.OemBackslash: AdjustSubDelay(0); break;
            case Key.Home: SeekTo(0); break;
            case Key.End: if (_hasMedia) SeekTo(_mp.Length); break;
            case Key.Escape:
                if (GearPanel.IsVisible) CloseGear();
                else if (_fullscreen) SetFullscreen(false);
                else if (_mini) SetMini(false);
                else if (_theater) SetTheater(false);
                else handled = false;
                break;
            case >= Key.D0 and <= Key.D9 when !ctrl:
                if (_hasMedia) SeekTo(_mp.Length * (e.Key - Key.D0) / 10);
                break;
            case >= Key.NumPad0 and <= Key.NumPad9:
                if (_hasMedia) SeekTo(_mp.Length * (e.Key - Key.NumPad0) / 10);
                break;
            default: handled = false; break;
        }
        if (handled) e.Handled = true;
    }

    // ======================================================================
    // 화면 모드: 전체 화면 · 극장 · 미니 플레이어
    // ======================================================================
    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        if (on)
        {
            if (_mini) SetMini(false);
            _stateBeforeFull = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState;
            _fullscreen = true;
            // 전체 화면은 세로 · 가로 영상 모두 모니터 전체를 덮는다 (뒤 바탕화면 · 다른 창이 보이지 않게). 세로 영상은 양옆이 검게 된다.
            StopWindowAnimation();   // 움직이던 창 크기 조절이 전체 화면 창을 건드리지 않게
            WindowState = WindowState.FullScreen;
        }
        else
        {
            _fullscreen = false;
            if (_portraitFull) ExitPortraitFullscreen();
            else WindowState = _stateBeforeFull;
        }
        FullIcon.Kind = TopFullIcon.Kind = TitleFullIcon.Kind = _fullscreen ? "corners-in" : "corners-out";
        ToolTip.SetTip(TopFullButton, _fullscreen ? "전체 화면 나가기 (Esc)" : "전체 화면 (F)");
        TitleBar.IsVisible = !_fullscreen;   // 전체 화면에서는 창 제목 줄이 없다
        UpdateChrome();
        ShowControls();
    }

    private void SetTheater(bool on)
    {
        _theater = on;
        TheaterButton.Classes.Set("on", on);
        UpdateControlVisibility();   // 좁은 화면에서도 극장 모드면 끄는 버튼을 보인다
        UpdateChrome(fade: true);   // 사이드바 · 위 막대가 부드럽게 접히고 펴진다 (창 크기는 그대로라 끊김 없음)
        ShowControls();
    }

    private void SetMini(bool on)
    {
        if (on == _mini) return;
        if (on)
        {
            if (_fullscreen)
            {
                // 전체 화면에서 바로 가면 창 복원이 비동기로 일어나 크기·위치가 덮어써진다. 복원 후 다시 시도.
                SetFullscreen(false);
                DispatcherTimer.RunOnce(() => SetMini(true), TimeSpan.FromMilliseconds(250));
                return;
            }
            _beforeMini = (Width, Height, Position, WindowState, MinWidth, MinHeight);
            WindowState = WindowState.Normal;
            MinWidth = 200; MinHeight = 200;
            Topmost = true;
            _mini = true;
            SizeMini();
            // 배치는 새 크기가 반영된 뒤 실제 창 테두리 크기(FrameSize)로 계산한다.
            DispatcherTimer.RunOnce(() =>
            {
                if (!_mini || Screens.ScreenFromWindow(this)?.WorkingArea is not { } a) return;
                double s = DesktopScaling;
                var frame = FrameSize ?? new Size(Width, Height + 32);
                Position = new PixelPoint(a.Right - (int)(frame.Width * s) - 20, a.Bottom - (int)(frame.Height * s) - 20);
            }, TimeSpan.FromMilliseconds(120));
        }
        else
        {
            _mini = false;
            Topmost = false;
            if (_beforeMini is { } b)
            {
                MinWidth = b.MinW; MinHeight = b.MinH;
                Width = b.W; Height = b.H; Position = b.Pos;
                WindowState = b.State;
            }
        }
        MiniIcon.Kind = "picture-in-picture";
        MiniButton.Classes.Set("on", _mini);
        UpdateControlVisibility();
        UpdateChrome();
        ShowControls();
    }

    /// <summary>현재 화면 모드에 맞게 사이드바·상단 바·대기열을 보이거나 숨긴다.</summary>
    /// <summary>fade: 입력이 없어 숨기거나 다시 보일 때만 부드럽게. 화면 모드 전환은 바로 바꾼다.</summary>
    private void UpdateChrome(bool fade = false)
    {
        if (Rail == null) return;
        bool onPlayer = PagePlayer.IsVisible;
        bool immersive = _fullscreen || _mini || (_theater && onPlayer);
        SetShown(Rail, !immersive, fade);
        // 위쪽 제목 줄은 쓰지 않는다 (2026-12-05) — 영상 제목은 영상 정보 칸 맨 위, 페이지 이름은 각 페이지 첫 줄. 그만큼 영상 칸이 커진다.
        TopBar.IsVisible = false;
        SetShown(QueuePanel, onPlayer && !immersive && QueueWanted, fade);
        // 접어 둔 플레이리스트는 오른쪽에 좁은 띠로 남겨 다시 펼 수 있게 한다
        QueueStrip.IsVisible = onPlayer && !immersive && !QueueWanted;
        UpdateSubButton();
        UpdateExitButtons();
    }

    // ---------- 오른쪽 위 '기본 화면으로' 버튼 ----------
    // 전체 화면 · 극장 · 미니에서는 사이드바 · 위 막대 · 창 제목 줄이 숨는다. 영상이 없거나(시작 화면) 설정 · 정보 화면이면
    // 아래 컨트롤 막대도 없어 Esc 말고는 돌아올 방법이 없었다 → 그때만 오른쪽 위(원래 전체 화면 버튼 자리)에 이 버튼을 둔다.
    // 영상이 있으면 원래 버튼들(오른쪽 위 전체 화면 · 아래 막대의 극장 · 미니)이 그대로 그 일을 한다.
    private void UpdateExitButtons()
    {
        if (ExitModeButton == null || PagePlayer == null) return;
        bool onPlayer = PagePlayer.IsVisible;
        bool special = _fullscreen || _theater || _mini;
        SetShown(ExitModeButton, onPlayer && special && !_hasMedia, fade: false);
        // 설정 · 정보 화면: 극장 모드는 사이드바가 다시 보이므로 전체 화면 · 미니일 때만
        SetShown(ExitPageButton, !onPlayer && (_fullscreen || _mini), fade: false);
        ToolTip.SetTip(ExitModeButton, _fullscreen ? "기본 화면으로 · 전체 화면 나가기 (Esc)"
            : _mini ? "기본 화면으로 · 미니 플레이어 끄기 (Esc)" : "기본 화면으로 · 극장 모드 끄기 (Esc)");
    }

    /// <summary>전체 화면 · 미니 · 극장을 모두 끄고 기본 화면으로.</summary>
    private void ExitToNormalView()
    {
        if (_fullscreen) SetFullscreen(false);
        if (_mini) SetMini(false);
        if (_theater) SetTheater(false);
        UpdateExitButtons();
    }
}
