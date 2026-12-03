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
using VidPlay.Core.Subtitles;
using SubtitleTrack = VidPlay.Core.Subtitles.SubtitleTrack;

namespace VidPlay.App;

/// <summary>재생: 대기열, 컨트롤 막대, 단축키, 길게 눌러 배속, 자막, 화면 모드.</summary>
public partial class MainWindow
{
    private LibVLC _libVLC = null!;
    private MediaPlayer _mp = null!;
    private readonly ObservableCollection<PlayItem> _queue = new();
    private int _index = -1;
    private bool _hasMedia, _ended;
    private long _length, _pendingSeekMs = -1;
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
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly DispatcherTimer _clickTimer = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    private DateTime _lastActivity = DateTime.UtcNow;
    private int _saveCounter;

    // 길게 눌러 배속
    private bool _pressing, _holdActive;

    // 화면 모드
    private bool _fullscreen, _theater, _mini, _controlsShown = true;
    private WindowState _stateBeforeFull = WindowState.Normal;
    private (double W, double H, PixelPoint Pos, WindowState State, double MinW, double MinH)? _beforeMini;

    private string? CurrentTitle => _index >= 0 && _index < _queue.Count ? _queue[_index].Title : null;

    private void InitPlayer(string[] startupFiles)
    {
        var opts = new List<string> { "--no-video-title-show", "--no-snapshot-preview", "--no-sub-autodetect-file" };
        if (!_settings.HardwareDecoding) opts.Add("--avcodec-hw=none");
        _libVLC = new LibVLC(opts.ToArray());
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
        _mp.EncounteredError += (_, _) => UI(() => ShowToast("x", "이 파일을 재생할 수 없습니다"));
        _mp.Buffering += (_, e) => { var c = e.Cache; UI(() => OnBuffering(c)); };
        _mp.LengthChanged += (_, e) => { var l = e.Length; UI(() => OnLength(l)); };

        SetVolume(_settings.Volume, toast: false);
        _mp.Mute = _settings.Muted;
        UpdateVolumeIcon();

        QueueList.ItemsSource = _queue;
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
        ShotButton.Click += (_, _) => TakeScreenshot();
        QueueButton.Click += (_, _) => { _settings.ShowQueue = !_settings.ShowQueue; ShowQueueCheck.IsChecked = _settings.ShowQueue; UpdateChrome(); };
        MiniButton.Click += (_, _) => SetMini(!_mini);
        TheaterButton.Click += (_, _) => SetTheater(!_theater);
        FullButton.Click += (_, _) => SetFullscreen(!_fullscreen);
        OpenFileButton.Click += async (_, _) => await OpenFilesAsync(append: false);
        OpenFolderButton.Click += async (_, _) => await OpenFolderAsync();
        QueueAddButton.Click += async (_, _) => await OpenFilesAsync(append: true);
        QueueClearButton.Click += (_, _) => ClearQueue();
        ShuffleButton.Click += (_, _) => { _settings.Shuffle = !_settings.Shuffle; UpdateRepeatShuffleIcons(); SaveSettings(); ShowToast("shuffle", _settings.Shuffle ? "셔플 켜짐" : "셔플 꺼짐"); };
        RepeatButton.Click += (_, _) => CycleRepeat();
        ClearRecentButton.Click += (_, _) => { _settings.Recent.Clear(); SaveSettings(); RefreshRecent(); };
        QueueList.DoubleTapped += (_, _) => { if (QueueList.SelectedIndex >= 0) PlayIndex(QueueList.SelectedIndex); };

        // --- 탐색 · 볼륨 막대 ---
        Seek.UserValueChanged += OnSeekUser;
        Seek.Hover += OnSeekHover;
        VolBar.UserValueChanged += (v, _) => SetVolume((int)Math.Round(v * 100), toast: false);

        // --- 영상 클릭 / 길게 누르기 / 휠 ---
        ClickLayer.PointerPressed += OnVideoPressed;
        ClickLayer.PointerReleased += OnVideoReleased;
        ClickLayer.PointerCaptureLost += (_, _) => EndHold();
        _clickTimer.Tick += (_, _) => { _clickTimer.Stop(); TogglePlay(); };
        _holdTimer.Tick += (_, _) => { _holdTimer.Stop(); BeginHold(); };
        Overlay.PointerMoved += (_, _) => Activity();
        Overlay.PointerWheelChanged += (_, e) =>
        {
            if (!_hasMedia || GearPanel.IsPointerOver) return;
            SetVolume(_mp.Volume + (e.Delta.Y > 0 ? 5 : -5), toast: true);
            e.Handled = true;
        };
        Overlay.SizeChanged += (_, _) => ApplySubtitleStyle();

        // --- 파일 끌어놓기: 창 어디든, 영상 위에도 ---
        foreach (var target in new Interactive[] { this, Overlay })
        {
            target.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            target.AddHandler(DragDrop.DropEvent, OnDrop);
        }

        // --- 단축키: 본창과 영상 위 덮개 창 모두에서 받는다 ---
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Overlay.AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(Overlay) is { } tl && tl != this)
            {
                tl.RemoveHandler(KeyDownEvent, OnKey);
                tl.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            }
        };

        _tick.Tick += (_, _) => OnTick();
        _tick.Start();
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.IsVisible = false; };

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && _fullscreen && WindowState != WindowState.FullScreen)
            { _fullscreen = false; UpdateChrome(); }
        };
        Closing += (_, _) => ShutdownPlayer();

        // 시작 인수의 파일은 창(영상 영역)이 만들어진 뒤에 재생해야 별도 창이 뜨지 않는다.
        Opened += (_, _) =>
        {
            var paths = startupFiles.Where(p => File.Exists(p) || Directory.Exists(p)).Select(Path.GetFullPath).ToList();
            if (paths.Count > 0) OpenPaths(paths, append: false, explicitFiles: true);
        };
        UpdateChrome();
    }

    private static void UI(Action a) => Dispatcher.UIThread.Post(a);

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

    private async Task OpenFolderAsync()
    {
        var res = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "재생할 폴더 선택" });
        var path = res.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) OpenPaths(new[] { path }, append: false, explicitFiles: false);
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var items = e.Data.GetFiles();
        if (items == null) return;
        e.Handled = true;
        var paths = items.Select(i => i.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        // Ctrl 을 누른 채 놓으면 대기열 뒤에 추가
        bool append = e.KeyModifiers.HasFlag(KeyModifiers.Control) && _queue.Count > 0;
        OpenPaths(paths, append, explicitFiles: true);
        Activate();
    }

    /// <summary>파일·폴더 경로를 열어 재생한다. 자막 파일이면 현재 영상에 자막으로 붙인다.</summary>
    private void OpenPaths(IReadOnlyList<string> paths, bool append, bool explicitFiles)
    {
        var media = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p)) media.AddRange(MediaFormats.EnumeratePlayableInFolder(p));
            else if (SubtitleParser.TextExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            {
                if (_hasMedia) LoadExternalSubtitle(p, select: true);
            }
            else if (MediaFormats.IsSubtitle(p)) { if (_hasMedia) _mp.AddSlave(MediaSlaveType.Subtitle, new Uri(p).AbsoluteUri, true); }
            else if (File.Exists(p) && (explicitFiles || MediaFormats.IsPlayable(p))) media.Add(p);
        }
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
            foreach (var m in media) _queue.Add(new PlayItem(m));
            ShowToast("queue", $"대기열에 {media.Count}개 추가");
            if (idle) PlayIndex(first);
            return;
        }

        SaveResume();
        _queue.Clear();
        foreach (var m in media) _queue.Add(new PlayItem(m));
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
        _pendingSeekMs = -1;
        if (allowResume && _settings.ResumePlayback && _settings.ResumePositions.TryGetValue(item.Path, out var ms) && ms > 5000)
            _pendingSeekMs = ms;

        if (!PagePlayer.IsVisible) Navigate(NavPlayer);
        var path = item.Path;
        WhenVideoReady(() =>
        {
            if (_index < 0 || _index >= _queue.Count || _queue[_index].Path != path) return;   // 그사이 다른 영상으로 바뀜
            using (var media = new Media(_libVLC, path, FromType.FromPath))
                _mp.Play(media);
            if (Math.Abs(_rate - 1f) > 0.001f) _mp.SetRate(_rate);
        });

        // 같은 이름의 자막 파일 자동 표시
        _extSubs.Clear();
        _extSub = null;
        SubText.Text = "";
        if (_settings.AutoLoadSubtitles)
            foreach (var s in SubtitleParser.FindSidecars(item.Path)) LoadExternalSubtitle(s, select: _extSub == null, quiet: true);

        _hasMedia = true;
        IdlePanel.IsVisible = false;
        OverlayTitle.Text = item.Title;
        Title = item.Title + " - VidPlay";
        if (PagePlayer.IsVisible) PageTitle.Text = item.Title;
        _settings.AddRecent(item.Path);
        SaveSettings();
        CloseGear();
        ShowControls();
        UpdateChrome();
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
        else if (userAction) ShowToast("skip-forward-fill", "대기열의 마지막 영상입니다");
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
        _index = -1;
        _hasMedia = false;
        _extSubs.Clear(); _extSub = null; SubText.Text = "";
        IdlePanel.IsVisible = true;
        Title = "VidPlay";
        if (PagePlayer.IsVisible) PageTitle.Text = "재생";
        RefreshRecent();
        UpdateChrome();
        ShowControls();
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
        QueueTitle.Text = _queue.Count == 0 ? "대기열" : $"대기열 ({_queue.Count})";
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
        var list = _settings.Recent.Where(File.Exists).Take(6).ToList();
        RecentBox.IsVisible = list.Count > 0;
        foreach (var p in list)
        {
            var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8) };
            b.Classes.Add("ghost");
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            sp.Children.Add(new PhIcon { Kind = "film-strip", Width = 20, Height = 20, Foreground = (IBrush?)this.FindResource("AccentBrush") });
            var label = Path.GetFileName(p);
            if (_settings.ResumePositions.TryGetValue(p, out var ms)) label += $"   ·   {MediaFormats.FormatTime(ms)}부터";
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
        BufferBox.IsVisible = false;
        UpdatePlayIcon();
    }

    private void OnLength(long len)
    {
        _length = len;
        if (len <= 0) return;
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
            ShowToast("arrow-counter-clockwise", $"{MediaFormats.FormatTime(_pendingSeekMs)}부터 이어서 재생");
        }
        _pendingSeekMs = -1;
    }

    private void OnBuffering(float cache)
    {
        bool show = cache < 100f && _hasMedia;
        BufferBox.IsVisible = show;
        if (show) BufferText.Text = $"버퍼링 중… {cache:0}%";
    }

    private void OnEnded()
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
        bool playing = _mp.IsPlaying;
        PlayIcon.Kind = _ended ? "arrow-counter-clockwise" : playing ? "pause-fill" : "play-fill";
        ToolTip.SetTip(PlayButton, _ended ? "다시 보기" : playing ? "일시정지 (K)" : "재생 (K)");
    }

    private void TogglePlay()
    {
        if (!_hasMedia) { _ = OpenFilesAsync(append: false); return; }
        if (_ended) { PlayIndex(_index, allowResume: false); return; }
        if (_mp.IsPlaying) { _mp.SetPause(true); ShowToast("pause-fill", ""); }
        else { _mp.Play(); ShowToast("play-fill", ""); }
        ShowControls();
    }

    /// <summary>libvlc 시간을 기준으로 마지막 갱신 이후 흐른 시간을 더해 부드러운 현재 시각을 구한다.</summary>
    private long CurrentTime()
    {
        long t = _mp.Time;
        if (t != _lastVlcTime) { _lastVlcTime = t; _sinceTime.Restart(); return t; }
        if (!_mp.IsPlaying) return t;
        float rate = _holdActive ? _settings.HoldSpeed : _rate;
        return t + (long)Math.Min(400, _sinceTime.ElapsedMilliseconds * rate);
    }

    private void OnTick()
    {
        // 컨트롤 자동 숨김 (재생 중 2.5초 동안 움직임 없을 때)
        if (_hasMedia && _controlsShown && _mp.IsPlaying && !GearPanel.IsVisible && !Seek.IsScrubbing
            && !BottomBar.IsPointerOver && (DateTime.UtcNow - _lastActivity).TotalSeconds > 2.5)
            HideControls();

        if (!_hasMedia) return;
        long len = _length > 0 ? _length : _mp.Length;
        long t = CurrentTime();
        if (!Seek.IsScrubbing)
        {
            Seek.Value = _ended ? 1 : len > 0 ? (double)t / len : 0;
            TimeText.Text = $"{MediaFormats.FormatTime(t)} / {MediaFormats.FormatTime(len)}";
        }
        ChapterText.Text = ChapterAt(t) is { Length: > 0 } c ? "·  " + c : "";

        // 외부 자막
        var s = _extSub?.TextAt(t - _subDelayMs) ?? "";
        if (SubText.Text != s) SubText.Text = s;

        if (++_saveCounter >= 120) { _saveCounter = 0; SaveResume(); }   // 약 10초마다 이어보기 위치 저장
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
        var path = _queue[_index].Path;
        long len = _mp.Length, t = _mp.Time;
        if (len < 60_000) return;                                   // 1분 미만 영상은 기억하지 않는다
        if (t > 5000 && t < len - 10_000) _settings.SetResume(path, t);
        else _settings.ResumePositions.Remove(path);
        SaveSettings();
    }

    private void ShutdownPlayer()
    {
        SaveResume();
        _settings.Save();
        _tick.Stop();
        var mp = _mp; var lib = _libVLC;
        // libvlc 정리는 UI 스레드를 막을 수 있어 백그라운드에서 한다.
        Task.Run(() => { try { mp.Stop(); mp.Dispose(); lib.Dispose(); } catch { } }).Wait(1500);
    }

    // ======================================================================
    // 탐색 · 볼륨 · 속도
    // ======================================================================
    private void SeekTo(long ms)
    {
        if (!_hasMedia) return;
        long len = _mp.Length;
        if (len > 0) ms = Math.Clamp(ms, 0, Math.Max(0, len - 500));
        if (_ended) { _pendingSeekMs = ms; PlayIndex(_index, allowResume: false); _pendingSeekMs = ms; return; }
        _mp.Time = Math.Max(0, ms);
        _lastVlcTime = -1;
    }

    private void SeekBy(long deltaMs)
    {
        if (!_hasMedia) return;
        SeekTo(_mp.Time + deltaMs);
        ShowToast(deltaMs < 0 ? "rewind-fill" : "fast-forward-fill", $"{Math.Abs(deltaMs) / 1000}초");
        ShowControls();
    }

    private void OnSeekUser(double v, bool final)
    {
        long len = _mp.Length;
        if (len <= 0) return;
        long ms = (long)(v * len);
        TimeText.Text = $"{MediaFormats.FormatTime(ms)} / {MediaFormats.FormatTime(len)}";
        if (final) SeekTo(ms);
        Activity();
    }

    private void OnSeekHover(double? frac, double x)
    {
        long len = _mp.Length;
        if (frac == null || len <= 0) { SeekTip.IsVisible = false; return; }
        long ms = (long)(frac.Value * len);
        var ch = ChapterAt(ms);
        SeekTipText.Text = ch.Length > 0 ? $"{MediaFormats.FormatTime(ms)}  ·  {ch}" : MediaFormats.FormatTime(ms);
        SeekTip.IsVisible = true;
        double w = SeekTip.Bounds.Width > 0 ? SeekTip.Bounds.Width : 60;
        Canvas.SetLeft(SeekTip, Math.Clamp(x - w / 2, 0, Math.Max(0, Seek.Bounds.Width - w)));
    }

    private void SetVolume(int v, bool toast)
    {
        v = Math.Clamp(v, 0, 100);
        _mp.Volume = v;
        if (v > 0 && _mp.Mute) _mp.Mute = false;
        VolBar.Value = v / 100.0;
        _settings.Volume = v;
        _settings.Muted = _mp.Mute;
        UpdateVolumeIcon();
        if (toast) ShowToast(v == 0 ? "speaker-x" : v < 40 ? "speaker-low" : "speaker-high", $"{v}%");
        SaveSettings();
    }

    private void ToggleMute()
    {
        _mp.Mute = !_mp.Mute;
        _settings.Muted = _mp.Mute;
        UpdateVolumeIcon();
        ShowToast(_mp.Mute ? "speaker-x" : "speaker-high", _mp.Mute ? "음소거" : $"{_settings.Volume}%");
        SaveSettings();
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
        if (!_holdActive) _mp.SetRate(r);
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
        Activity();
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
        _pressing = true;
        e.Pointer.Capture(ClickLayer);
        _holdTimer.Stop();
        _holdTimer.Start();
        e.Handled = true;
    }

    private void OnVideoReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_pressing) return;
        _pressing = false;
        _holdTimer.Stop();
        e.Pointer.Capture(null);
        if (_holdActive) { EndHold(); return; }
        _clickTimer.Stop();
        _clickTimer.Start();   // 더블클릭이 아니면 잠시 뒤 재생/일시정지
    }

    private void BeginHold()
    {
        if (!_pressing || !_hasMedia || !_mp.IsPlaying) return;
        _holdActive = true;
        _mp.SetRate(_settings.HoldSpeed);
        HoldText.Text = $"{_settings.HoldSpeed:0.#}배속";
        HoldPill.IsVisible = true;
    }

    private void EndHold()
    {
        _pressing = false;
        _holdTimer.Stop();
        if (!_holdActive) return;
        _holdActive = false;
        _mp.SetRate(_rate);
        HoldPill.IsVisible = false;
    }

    // ======================================================================
    // 컨트롤 표시 · 알림
    // ======================================================================
    private void Activity()
    {
        _lastActivity = DateTime.UtcNow;
        if (!_controlsShown) ShowControls();
    }

    private void ShowControls()
    {
        _lastActivity = DateTime.UtcNow;
        _controlsShown = true;
        BottomBar.IsVisible = _hasMedia;
        TopOverlay.IsVisible = _hasMedia && (_fullscreen || _theater || _mini);
        Overlay.Cursor = Cursor.Default;
        ApplySubtitleStyle();
    }

    private void HideControls()
    {
        _controlsShown = false;
        BottomBar.IsVisible = false;
        TopOverlay.IsVisible = false;
        SeekTip.IsVisible = false;
        Overlay.Cursor = new Cursor(StandardCursorType.None);
        ApplySubtitleStyle();
    }

    private void ShowToast(string icon, string text)
    {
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
        SubText.FontSize = Math.Max(12, h * 0.05 * scale);
        double bottom = h * _settings.SubtitleBottom / 100.0;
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
            if (_mp.TakeSnapshot(0, path, 0, 0)) ShowToast("camera", "스크린샷 저장: " + name);
            else ShowToast("camera", "스크린샷을 저장하지 못했습니다");
        }
        catch (Exception ex) { ShowToast("camera", "스크린샷 오류: " + ex.Message); }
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
        if (!PagePlayer.IsVisible) return;
        if (e.Source is TextBox) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        long step = _settings.SeekSeconds * 1000L;
        bool handled = true;

        switch (e.Key)
        {
            case Key.O when ctrl: _ = OpenFilesAsync(append: false); break;
            case Key.Space or Key.K: TogglePlay(); break;
            case Key.J: SeekBy(-10_000); break;
            case Key.L: SeekBy(10_000); break;
            case Key.Left: SeekBy(-step); break;
            case Key.Right: SeekBy(step); break;
            case Key.Up: SetVolume(_settings.Volume + 5, toast: true); break;
            case Key.Down: SetVolume(_settings.Volume - 5, toast: true); break;
            case Key.M: ToggleMute(); break;
            case Key.F: SetFullscreen(!_fullscreen); break;
            case Key.T: SetTheater(!_theater); break;
            case Key.I: SetMini(!_mini); break;
            case Key.C: ToggleSubtitles(); break;
            case Key.Q: QueueButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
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
            WindowState = WindowState.FullScreen;
        }
        else
        {
            _fullscreen = false;
            WindowState = _stateBeforeFull;
        }
        FullIcon.Kind = _fullscreen ? "corners-in" : "corners-out";
        UpdateChrome();
        ShowControls();
    }

    private void SetTheater(bool on)
    {
        _theater = on;
        TheaterButton.Classes.Set("on", on);
        UpdateChrome();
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
            MinWidth = 320; MinHeight = 200;
            Width = 480; Height = 270;
            Topmost = true;
            _mini = true;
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
        foreach (var c in new Control[] { SubButton, SpeedButton, GearButton, ShotButton, QueueButton, TheaterButton, FullButton, VolBar, ChapterText })
            c.IsVisible = !_mini;
        UpdateChrome();
        ShowControls();
    }

    /// <summary>현재 화면 모드에 맞게 사이드바·상단 바·대기열을 보이거나 숨긴다.</summary>
    private void UpdateChrome()
    {
        if (Rail == null) return;
        bool onPlayer = PagePlayer.IsVisible;
        bool immersive = _fullscreen || _mini || (_theater && onPlayer);
        Rail.IsVisible = !immersive;
        TopBar.IsVisible = !immersive;
        QueuePanel.IsVisible = onPlayer && !immersive && _settings.ShowQueue;
        QueueButton.Classes.Set("on", _settings.ShowQueue);
        UpdateSubButton();
    }
}
