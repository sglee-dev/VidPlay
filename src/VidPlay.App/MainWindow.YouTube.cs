using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using VidPlay.Core;
using VidPlay.Core.Browser;
using VidPlay.Core.Online;
using VidPlay.Core.Subtitles;
using SubtitleTrack = VidPlay.Core.Subtitles.SubtitleTrack;

namespace VidPlay.App;

/// <summary>
/// 유튜브 링크 재생. yt-dlp 로 영상·소리 스트림 주소를 얻어 libvlc 로 바로 재생한다.
/// 화질 · 오디오 트랙(원음/더빙) · 자막(자동 번역 포함)을 톱니바퀴 메뉴에서 고른다.
/// </summary>
public partial class MainWindow
{
    private YtChoice? _ytChoice;
    private YtCaption? _ytCaption;
    private CancellationTokenSource? _ytCts;
    private bool _ytRetried;
    private Task<bool>? _ytDlpReady;

    // 이번 실행 동안 사용자가 고른 값 (처음엔 설정의 기본값)
    private int _ytMaxHeight = -1;
    private string? _ytAudioLang;

    // 유튜브 스트림 중계기 (앱이 켜져 있는 동안 하나)
    private ChunkedRelay? _relay;
    private ChunkedRelay Relay => _relay ??= new ChunkedRelay();

    private PlayItem? CurrentItem => _index >= 0 && _index < _queue.Count ? _queue[_index] : null;
    private YtVideo? CurrentYt => CurrentItem is { IsOnline: true } it ? it.Yt : null;

    // ======================================================================
    // 링크 열기 (끌어놓기 · 붙여넣기)
    // ======================================================================

    /// <summary>글 안의 동영상 링크(유튜브 · 다른 동영상 사이트)를 모두 대기열에 넣고 재생한다. 링크가 없으면 false.</summary>
    private bool OpenLinks(string? text, bool append)
    {
        var urls = VideoSites.FindAll(text);
        if (urls.Count == 0) return false;
        OpenPaths(urls, append, explicitFiles: true);
        return true;
    }

    // 클립보드 · 끌어놓기의 옛 API 경고 (Avalonia 11.x 에서는 그대로 동작)
#pragma warning disable CS0618
    /// <summary>Ctrl+V: 클립보드의 동영상 링크 재생. Ctrl+Shift+V: 대기열 뒤에 추가.</summary>
    private async Task PasteLinksAsync(bool append)
    {
        var cb = Clipboard;
        if (cb == null) return;
        string? text = null;
        try { text = await cb.GetTextAsync(); } catch { }
        if (!OpenLinks(text, append && _queue.Count > 0)) ShowToast("x", "클립보드에 동영상 링크가 없습니다");
    }

    /// <summary>끌어놓은 데이터에서 글(링크)을 꺼낸다. 브라우저마다 담는 형식이 달라 여러 개를 본다.</summary>
    internal static string? DroppedText(IDataObject data)
    {
        var parts = new List<string>();
        try { if (data.GetText() is { Length: > 0 } t) parts.Add(t); } catch { }
        try
        {
            foreach (var f in data.GetDataFormats())
            {
                if (f == DataFormats.Files || f == DataFormats.Text) continue;
                var v = data.Get(f);
                if (v is string s) parts.Add(s);
                else if (v is byte[] b && b.Length < 64 * 1024)
                    parts.Add(f.EndsWith("W", StringComparison.Ordinal) || f.Contains("moz", StringComparison.OrdinalIgnoreCase)
                        ? System.Text.Encoding.Unicode.GetString(b) : System.Text.Encoding.UTF8.GetString(b));
            }
        }
        catch { }
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }
#pragma warning restore CS0618

    // ======================================================================
    // yt-dlp 준비
    // ======================================================================

    /// <summary>yt-dlp 가 없으면 사용자에게 물어보고 내려받는다. 있으면 하루 한 번 몰래 최신판으로 바꾼다.</summary>
    private Task<bool> EnsureYtDlpAsync()
    {
        if (YtDlp.IsInstalled)
        {
            _ = Task.Run(() => YtDlp.UpdateAsync(force: false));
            return Task.FromResult(true);
        }
        // 여러 링크를 한꺼번에 넣어도 한 번만 묻는다.
        return _ytDlpReady ??= DownloadYtDlpAsync();
    }

    private async Task<bool> DownloadYtDlpAsync()
    {
        try
        {
            var ok = await ConfirmAsync("유튜브 재생 준비",
                "유튜브 영상을 재생하려면 yt-dlp(무료 공개 프로그램, 약 20MB)가 필요합니다.\n" +
                "공식 배포처(github.com/yt-dlp)에서 한 번만 받아 두고, 이후에는 자동으로 최신판을 유지합니다.\n\n지금 받을까요?",
                "받기");
            if (!ok) return false;

            BufferBox.IsVisible = true;
            BufferText.Text = "yt-dlp 받는 중…";
            var progress = new Progress<double>(p => BufferText.Text = $"yt-dlp 받는 중… {p * 100:0}%");
            await YtDlp.DownloadAsync(progress);
            ShowToast("download-simple", "yt-dlp 준비 완료");
            return true;
        }
        catch (Exception ex)
        {
            ShowToast("x", "yt-dlp 를 받지 못했습니다: " + ex.Message);
            return false;
        }
        finally
        {
            BufferBox.IsVisible = false;
            if (!YtDlp.IsInstalled) _ytDlpReady = null;   // 다음에 다시 물어본다
        }
    }

    private Task<bool> ConfirmAsync(string title, string message, string okText) => ConfirmDialogAsync(this, title, message, okText);

    private bool _unsupportedOpen;

    /// <summary>
    /// 유튜브가 아닌 사이트 영상을 열지 못했을 때: '지원하지 않는 형식입니다' 창 (이유 한 줄과 함께).
    /// 그 영상은 플레이리스트에서 뺀다.
    /// </summary>
    private async void ShowUnsupportedSite(PlayItem item, string reason)
    {
        Program.Log($"[online] {item.Site} 재생 실패: {reason}");
        // 재생할 수 없는 영상은 플레이리스트에서 빼고, 재생 중이던 것이면 처음 화면으로
        int i = _queue.IndexOf(item);
        if (i >= 0)
        {
            bool current = i == _index;
            _queue.RemoveAt(i);
            if (current) { _mp.Stop(); ResetToIdle(); }
            else if (i < _index) _index--;
        }
        if (_unsupportedOpen) return;
        _unsupportedOpen = true;
        try
        {
            var why = reason == "지원하지 않는 형식입니다" ? "" : $"\n이유: {reason}";
            Window owner = _browser is { IsActive: true } b ? b : this;   // 미니 브라우저에서 눌렀으면 그 창 위에
            await ConfirmDialogAsync(owner, "지원하지 않는 형식",
                $"지원하지 않는 형식입니다.\n\n{item.Site} 영상을 영상플레이어에서 재생하지 못했습니다.{why}",
                "확인", cancelText: null);
        }
        catch (Exception ex) { Program.Log("[online] dialog " + ex.Message); }
        finally { _unsupportedOpen = false; }
    }

    /// <summary>확인 / 취소 두 버튼이 있는 작은 창 (<paramref name="cancelText"/> 가 null 이면 확인 버튼만). 다른 창(미니 브라우저)에서도 쓴다.</summary>
    internal static async Task<bool> ConfirmDialogAsync(Window owner, string title, string message, string okText, string? cancelText = "취소")
    {
        var dlg = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            FontFamily = owner.FontFamily, Icon = owner.Icon,
            CanMinimize = false, CanMaximize = false,   // 작은 안내 창: 닫기 버튼만
        };
        dlg.Bind(BackgroundProperty, dlg.GetResourceObservable("BgBrush"));
        bool result = false;
        var ok = new Button { Content = okText, MinWidth = 90 };
        ok.Classes.Add("primary");
        var cancel = new Button { Content = cancelText, MinWidth = 90, IsVisible = cancelText != null };
        cancel.Classes.Add("ghost");
        ok.Click += (_, _) => { result = true; dlg.Close(); };
        cancel.Click += (_, _) => dlg.Close();
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
        text.Bind(TextBlock.ForegroundProperty, dlg.GetResourceObservable("TextBrush"));
        dlg.Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 20,
            Children =
            {
                text,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } },
            },
        };
        dlg.KeyDown += (_, e) => { if (e.Key == Key.Escape) dlg.Close(); else if (e.Key == Key.Enter) { result = true; dlg.Close(); } };
        await dlg.ShowDialog(owner);
        return result;
    }

    // ======================================================================
    // 재생
    // ======================================================================

    /// <summary>
    /// 대기열의 온라인 영상(유튜브 · 다른 동영상 사이트)을 재생한다. 정보가 없거나 오래됐으면 yt-dlp 로 새로 얻는다.
    /// 유튜브만의 기능(협찬 · 홍보 구간 건너뛰기)은 유튜브에서만.
    /// </summary>
    private async void PlayYouTube(PlayItem item, long seekMs)
    {
        _ytCts?.Cancel();
        var cts = _ytCts = new CancellationTokenSource();
        YtMark(null);   // 시작 시간 재기 (개발 빌드 trace.log)
        _prefetchChecked = false;   // 이 영상이 흐르기 시작하면 다음 영상을 미리 준비
        _ytChoice = null;
        _ytCaption = null;
        _mp.Stop();
        // 이전 영상의 중계 주소는 지운다 (이 영상 소리를 미리 준비해 둔 주소와 캐시는 남김)
        _relay?.Clear(item.AudioRelayUrl is { } keepAudio ? new[] { keepAudio } : null);

        if (_ytMaxHeight < 0) { _ytMaxHeight = _settings.YouTubeMaxHeight; _ytAudioLang = _settings.YouTubeAudioLang; }

        bool Stale() => cts.IsCancellationRequested || CurrentItem != item;

        if (!await EnsureYtDlpAsync()) { if (!Stale()) ShowToast("x", "yt-dlp 가 없어 온라인 영상을 재생할 수 없습니다"); return; }
        if (Stale()) return;

        // 앞 영상을 보는 동안 이 영상 정보를 미리 받고 있었으면 그것을 기다린다 (같은 요청을 두 번 하지 않게)
        Trace.WriteLine($"[yt] open row {_queue.IndexOf(item)}: fresh={item.YtFresh} prefetching={item.Prefetch != null}");
        if (!item.YtFresh && item.Prefetch is { } pending)
        {
            BufferBox.IsVisible = true;
            BufferText.Text = $"{item.Site} 영상 정보를 가져오는 중…";
            try { await pending; } catch { }
            if (Stale()) return;
            if (item.YtFresh) YtMark("resolved (prefetched, waited)");
        }
        else if (item.YtFresh) YtMark("resolved (prefetched)");

        if (!item.YtFresh)
        {
            BufferBox.IsVisible = true;
            BufferText.Text = $"{item.Site} 영상 정보를 가져오는 중…";
            try
            {
                var yt = await Task.Run(() => YtDlp.ResolveAsync(VideoSites.PlayUrl(item.Path), cts.Token));
                item.Yt = yt;
                item.ResolvedAt = DateTime.UtcNow;
                item.OneAudioKey = null;   // 새 주소 → 음성 하나짜리 목록도 새로
                YtMark("resolved (yt-dlp)");
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (Stale()) return;
                BufferBox.IsVisible = false;
                if (item.IsYouTube) ShowToast("x", ex.Message);
                else ShowUnsupportedSite(item, ex.Message);   // 다른 사이트: yt-dlp 가 못 여는 영상이면 안내 창
                return;
            }
            if (Stale()) return;
        }

        var v = item.Yt!;
        item.Title = v.Title;
        item.NotifyInfoChanged();
        if (_settings.SaveRecent) _settings.OnlineTitles[item.Path] = v.Title;
        SaveSettings();
        OverlayTitle.Text = v.Title;
        SetWindowTitle(v.Title);
        if (PagePlayer.IsVisible) PageTitle.Text = v.Title;
        SetInfoTitle(v.Title);
        RefreshRecent();
        ShowOnlineInfo(item, v);   // 플레이리스트 아래 '영상 정보' 칸

        var choice = YtPick.Choose(v, AutoHeight(_ytMaxHeight), _settings.YouTubePreferH264, _ytAudioLang);
        if (choice == null)
        {
            BufferBox.IsVisible = false;
            if (item.IsYouTube) ShowToast("x", "재생할 수 있는 형식이 없습니다");
            else ShowUnsupportedSite(item, "재생할 수 있는 형식이 없습니다");
            return;
        }

        // 영상 크기를 미리 알고 있으니 창 모양을 먼저 맞춘다.
        if (choice.Video.Width > 0 && choice.Video.Height > 0) ApplyVideoShape(choice.Video.Width, choice.Video.Height);

        StartStream(v, choice, seekMs, quietSeek: false);

        if (_settings.SkipSponsors && item.IsYouTube) _ = LoadSkipSegmentsAsync(item, v.Id);   // 협찬 구간 정보는 유튜브만

        var cap = YtPick.PickCaption(v, _settings.YouTubeSubMode, "ko");
        if (cap != null) await LoadYtCaptionAsync(cap, quiet: true);
    }

    /// <summary>
    /// '자동'은 모니터에 맞춘 가장 높은 화질(AutoCap). 사용자가 고르면 4K 도 그대로.
    /// PC 가 따라가지 못해 8초 동안 재생이 안 되면 WatchStart 가 한 단계씩 낮춘다.
    /// </summary>
    private int AutoHeight(int chosen) => chosen <= 0 ? AutoCap() : chosen;

    /// <summary>
    /// '자동' 화질의 상한 = 이 모니터가 실제로 보여 줄 수 있는 화질(짧은 변 픽셀 기준: FHD 1080p · QHD 1440p · 4K 2160p).
    /// 시험 결과 HLS 시작까지 1080p 약 3.5초 · 1440p 약 6.5초 · 4K 약 15초 → FHD 모니터에서 4K 는 더 선명하지도 않으면서 버퍼링만 길었다.
    /// 사용자가 화질을 직접 고르면(4K 포함) 그대로 따른다.
    /// </summary>
    private int AutoCap()
    {
        int shortSide = 1080;
        try
        {
            var s = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (s != null) shortSide = Math.Min(s.Bounds.Width, s.Bounds.Height);
        }
        catch { }
        foreach (var q in new[] { 2160, 1440, 1080 })
            if (shortSide >= q * 0.95) return q;
        return 1080;
    }

    private DispatcherTimer? _ytWatch;

    // ---------- 다음 영상 미리 준비 ----------
    private bool _prefetchChecked = true;

    /// <summary>
    /// 지금 온라인 영상이 4초 넘게 잘 흐르면, 플레이리스트의 다음 온라인 영상 정보(yt-dlp)와 HLS 목록을 뒤에서 미리 받아 둔다.
    /// 다음 영상으로 넘어갈 때 '정보 가져오는 중'(약 3초)을 건너뛰고 바로 버퍼링부터 한다. 셔플이면 다음을 몰라 하지 않는다.
    /// 영상마다 한 번, 한 개만 (유튜브에 요청을 몰아 보내지 않게). OnTick 에서 부른다.
    /// </summary>
    private void PrefetchNextIfReady()
    {
        if (_prefetchChecked || CurrentItem is not { IsOnline: true } || _mp.State != VLCState.Playing || BufferBox.IsVisible) return;
        if (_mp.Time < Math.Max(0, _lastStartSeekMs) + 4000) return;
        _prefetchChecked = true;
        if (_settings.Shuffle || _settings.RepeatMode == 2 || _queue.Count < 2 || !YtDlp.IsInstalled) return;
        int n = _index + 1;
        if (n >= _queue.Count) { if (_settings.RepeatMode == 1) n = 0; else return; }
        var next = _queue[n];
        if (!next.IsOnline || next.YtFresh || next.Prefetch != null || next == CurrentItem) return;
        Trace.WriteLine($"[yt] prefetch start: row {n}");
        next.Prefetch = PrefetchAsync(next);
    }

    private async Task PrefetchAsync(PlayItem item)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var yt = await Task.Run(() => YtDlp.ResolveAsync(VideoSites.PlayUrl(item.Path)));
            if (item.YtFresh) return;   // 그사이 재생하며 따로 받았음
            item.Yt = yt;
            item.ResolvedAt = DateTime.UtcNow;
            item.OneAudioKey = null;
            item.Title = yt.Title;
            item.NotifyInfoChanged();
            if (item.IsYouTube && !string.IsNullOrEmpty(yt.HlsManifest))
            {
                var lang = _ytAudioLang;
                var hls = await MakeOneAudioHlsAsync(yt, lang, item);
                if (hls != null) { item.OneAudioHls = hls; item.OneAudioKey = yt.Id + "|" + (lang ?? ""); }
            }
            Trace.WriteLine($"[yt] prefetched next in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { Trace.WriteLine($"[yt] prefetch failed: {ex.Message}"); }   // 재생할 때 다시 받는다
        finally { item.Prefetch = null; }
    }

    /// <summary>
    /// HLS 목록의 소리를 원본 소리 파일(m4a)의 fMP4 조각 목록으로 바꾼다 (FragmentedAudioHls 참고).
    /// 유튜브 HLS 소리(packed AAC)는 libvlc 3 에서 첫 조각 → 둘째 조각으로 넘어갈 때(재생 3~9초) 0.12~0.14초가 끊기거나
    /// 시작할 때 소리를 늘이고 줄여 잡음이 났다. m4a 앞부분(색인)을 받아 바이트 구간 목록을 만들고, 못 하면 원래 목록 그대로.
    /// </summary>
    /// <summary>
    /// 소리 파일(m4a)을 중계기에 올리고 앞 블록(2MB, 약 2분 분량 · 색인 포함)을 미리 받아 색인을 읽는다.
    /// libvlc 는 이 중계기 주소로 소리를 읽으므로 첫 조각을 메모리에서 바로 받는다 — 영상보다 소리가 늦게 와
    /// 시작 0.3~0.4초가 버려지던 것을 막는다. 돌려주는 Url 은 중계기 주소. 실패하면 null (예전 HLS 소리로).
    /// </summary>
    private async Task<(string Url, Mp4Index Index)?> FetchAudioIndexAsync(HttpClient http, YtVideo v, string? lang, PlayItem item)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("VIDPLAY_PACKEDAUDIO") == "1") return null;   // 시험용: 예전 방식
#endif
        if (v.IsLive) return null;   // 실시간 방송은 이어진 소리 파일이 없다
        try
        {
            var m4a = PickM4a(v, lang);
            if (m4a == null) { Trace.WriteLine("[yt] continuous audio: no m4a"); return null; }
            var local = Relay.Register(m4a.Url, v.UserAgent);
            var head = await Relay.WarmAsync(local);
            if (head == null)   // 일시적인 실패(연결 끊김 등)는 한 번 더
            {
                Trace.WriteLine("[yt] continuous audio: relay head fetch failed, retry");
                await Task.Delay(300);
                head = await Relay.WarmAsync(local);
            }
            if (head != null && Mp4Index.Parse(head) is { } index)
            {
                item.AudioRelayUrl = local;
                Trace.WriteLine($"[yt] continuous audio: {m4a.Id} {m4a.ACodec} {m4a.Abr:0}k, {index.Segments.Count} segments (relay, head {head.Length / 1024} KB)");
                return (local, index);
            }
            // 중계기로 못 받으면 유튜브에서 색인만 바로 받아, 중계기 없이 이어진 소리로 (예전 HLS 소리는 끊김이 있어 마지막 수단)
            using var req = new HttpRequestMessage(HttpMethod.Get, m4a.Url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 262_143);
            using var resp = await http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var direct = Mp4Index.Parse(await resp.Content.ReadAsByteArrayAsync());
            if (direct == null) { Trace.WriteLine("[yt] continuous audio: no sidx"); return null; }
            Trace.WriteLine($"[yt] continuous audio: {m4a.Id} direct (relay failed), {direct.Segments.Count} segments");
            return (m4a.Url, direct);
        }
        catch (Exception ex) { Trace.WriteLine($"[yt] continuous audio failed: {ex.Message}"); return null; }   // 예전 방식(HLS 소리)으로
    }

    /// <summary>m4a(AAC) 소리 파일: 고른 언어(없으면 원래 음성), 음량 압축(DRC) 아닌 것, 비트레이트 높은 것.</summary>
    private static YtFormat? PickM4a(YtVideo v, string? lang)
    {
        var m4a = v.Formats.Where(f => f.HasAudio && !f.HasVideo && !f.IsHls && !f.IsDrc && f.ACodec?.StartsWith("mp4a", StringComparison.Ordinal) == true).ToList();
        if (m4a.Count == 0) return null;
        IEnumerable<YtFormat> pick = !string.IsNullOrEmpty(lang) ? m4a.Where(f => Languages.Same(f.Language, lang)) : m4a.Where(f => f.IsOriginal);
        if (!pick.Any()) pick = m4a.Where(f => !f.IsDubbed);
        if (!pick.Any()) pick = m4a;
        return pick.OrderByDescending(f => f.Abr).First();
    }

    /// <summary>온라인 스트림 버퍼(ms). 개발 빌드는 VIDPLAY_NETCACHE 로 바꿔 시험할 수 있다.</summary>
    private static int NetCachingMs =>
#if DEBUG
        int.TryParse(Environment.GetEnvironmentVariable("VIDPLAY_NETCACHE"), out var n) && n > 0 ? n :
#endif
        3000;

    // ---- 시작 시간 재기 (개발 빌드만 trace.log 에 [ytt] 로 남김): 정보 받기 → HLS 목록 → 재생 시작 → 첫 화면이 흐르기까지 ----
    private readonly Stopwatch _ytClock = new();
    private bool _ytFirstProgress = true;

    [Conditional("DEBUG")]
    private void YtMark(string? what)
    {
        if (what == null) { _ytClock.Restart(); _ytFirstProgress = false; return; }
        Trace.WriteLine($"[ytt] {_ytClock.ElapsedMilliseconds,6} ms  {what}");
    }

    /// <summary>재생이 실제로 흐르기 시작한 때를 한 번 남긴다 (OnTick).</summary>
    [Conditional("DEBUG")]
    private void YtMarkProgress()
    {
        if (_ytFirstProgress || CurrentItem?.IsOnline != true) return;
        if (_mp.State != VLCState.Playing || _mp.Time <= Math.Max(0, _lastStartSeekMs) + 200) return;
        _ytFirstProgress = true;
        YtMark($"first progress (t={_mp.Time})");
    }

    /// <summary>
    /// 재생을 시작했는데 시간이 흐르지 않으면(검은 화면 · 버퍼링) 원인에 맞게 고친다.
    /// - 유튜브가 '따로 받는' 주소를 거절(403)했으면 → 곧바로(1초 단위로 확인) HLS 로 바꾸거나 주소를 새로 받는다.
    ///   거절은 화질을 낮춰도 그대로라 예전처럼 144p 까지 내려가며 버퍼링만 길어지지 않게 한다.
    /// - 거절 없이 8초 동안 안 흐르면(PC · 인터넷이 따라가지 못함) → 한 단계 낮은 화질로.
    /// </summary>
    private void WatchStart(YtVideo v, YtChoice c, long seekMs)
    {
        _ytWatch?.Stop();
        var item = CurrentItem;
        long startAt = Math.Max(0, seekMs);
        int refusedAtStart = _relay?.RefusedCount ?? 0;
        var startedAt = DateTime.UtcNow;
        var timer = _ytWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        long firstSeen = -1;
        timer.Tick += (_, _) =>
        {
            // 잘 흐르는지는 '재생 위치가 움직이는지'로 본다. 이어보기는 키프레임(저장한 자리보다 몇 초 앞)에서 시작하므로
            // '시작 위치를 넘었는지'로 보면 흐르는데도 멈춘 줄 알고 화질을 낮춰 다시 열었다(뭉개짐 · 소리 튐이 한 번 더).
            long now = _mp.State == VLCState.Playing ? _mp.Time : -1;
            if (now >= 0 && firstSeen < 0) firstSeen = now;
            bool flowing = now >= 0 && firstSeen >= 0 && now > firstSeen + 300;
            if (CurrentItem != item || _ytChoice != c || _ended || _mp.State == VLCState.Paused   // 다른 영상 · 사용자가 멈춤
                || flowing || _mp.Time > startAt + 300)                                          // 잘 흐르고 있음
            { timer.Stop(); return; }
            bool refused = (_relay?.RefusedCount ?? 0) > refusedAtStart;
            if (!refused && DateTime.UtcNow - startedAt < TimeSpan.FromSeconds(8)) return;
            timer.Stop();
            // HLS 인데 거절이 났다면 중계기로 넘기는 소리 파일(m4a) 쪽 → 이 영상은 예전 HLS 소리로 다시
            if (refused && _lastStartHls && item?.AudioRelayUrl != null)
            {
                Trace.WriteLine("[yt] continuous audio refused -> HLS audio");
                item.ContinuousAudioFailed = true; item.AudioRelayUrl = null; item.OneAudioKey = null;
                StartStream(v, c, startAt, quietSeek: true);
                return;
            }
            if (refused && item != null) { RecoverFromRefusal(item, v); return; }
            var lower = YtPick.Qualities(v).FirstOrDefault(q => q.Height < c.Video.QualityHeight);
            if (lower == null) return;
            ShowToast("gear", $"재생이 원활하지 않아 {lower.Label} 로 낮춥니다");
            _ytMaxHeight = lower.Height;
            SwitchYtStream(new YtChoice(lower.Format, c.Audio));
        };
        timer.Start();
    }

    private int _refusedHandled;

    /// <summary>
    /// 재생 도중(탐색 뒤 등) 중계기가 거절을 받았고 화면이 멈춰 있으면 RecoverFromRefusal.
    /// 시작 직후는 WatchStart 가 맡는다.
    /// </summary>
    private void CheckRelayRefusal()
    {
        if (_relay == null || _ytWatch?.IsEnabled == true || _lastStartHls) return;
        int n = _relay.RefusedCount;
        if (n < _refusedHandled) _refusedHandled = 0;   // Clear() 로 0 이 됨
        if (n == _refusedHandled) return;
        if (CurrentItem is not { IsOnline: true, Yt: { } v } item || _ended || _mp.State == VLCState.Paused) { _refusedHandled = n; return; }
        if (_mp.State != VLCState.Buffering && _mp.State != VLCState.Opening && !BufferBox.IsVisible) return;   // 아직 받아 둔 것으로 잘 흐르는 중
        _refusedHandled = n;
        _lastStartSeekMs = Math.Max(0, CurrentTime());
        RecoverFromRefusal(item, v);
    }

    /// <summary>
    /// 유튜브가 영상 · 소리를 따로 받는 주소를 거절했다(403). 이 영상은 HLS 가 있으면 HLS 로(화질 · 음성 선택보다 끊김 없는 재생이 먼저),
    /// 없으면 주소를 한 번 새로 받는다. 그래도 안 되면 알린다.
    /// </summary>
    private void RecoverFromRefusal(PlayItem item, YtVideo v)
    {
        long at = Math.Max(0, _lastStartSeekMs);
        if (!item.SeparateRefused && !item.HlsFailed && !string.IsNullOrEmpty(v.HlsManifest))
        {
            item.SeparateRefused = true;
            Trace.WriteLine($"[yt] separate streams refused (403) -> HLS at {at}");
            var c = YtPick.Choose(v, AutoHeight(_ytMaxHeight), _settings.YouTubePreferH264, _ytAudioLang);
            if (c != null) { StartStream(v, c, at, quietSeek: true); return; }
        }
        if (!_ytRetried)
        {
            Trace.WriteLine($"[yt] separate streams refused (403) -> resolve again at {at}");
            _ytRetried = true;
            item.Yt = null;
            PlayYouTube(item, at);
            return;
        }
        Trace.WriteLine("[yt] separate streams refused again -> give up");
        BufferBox.IsVisible = false;
        ShowToast("x", "유튜브가 지금 영상 데이터를 보내 주지 않습니다. 조금 뒤 다시 해 보세요");
    }

    /// <summary>HLS 에 들어 있는 음성 언어들 (yt-dlp 형식 목록 기준).</summary>
    private static List<string> HlsAudioLangs(YtVideo v) =>
        v.Formats.Where(f => f.IsHls && !f.HasVideo && !string.IsNullOrEmpty(f.Language)).Select(f => f.Language!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// 유튜브 HLS 목록을 받아 HlsOneAudio.Clean 으로 고친 목록 파일을 만든다(음성 하나 · 자막 트랙 없음 · 같은 해상도는 H.264). 실패하면 null.
    /// </summary>
    private async Task<string?> MakeOneAudioHlsAsync(YtVideo v, string? lang, PlayItem item)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            if (!string.IsNullOrEmpty(v.UserAgent)) http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", v.UserAgent);
            var audioTask = item.ContinuousAudioFailed ? Task.FromResult<(string Url, Mp4Index Index)?>(null)
                : FetchAudioIndexAsync(http, v, lang, item);   // 소리 파일 색인은 목록과 동시에 받는다 (시작이 늦어지지 않게)
            var master = await http.GetStringAsync(v.HlsManifest);
            var one = HlsOneAudio.Clean(master, lang, v.HlsManifest!);
            var dir = Path.Combine(Path.GetTempPath(), "VidPlay");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.EnumerateFiles(dir, "hls-*.m3u8"))
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-6)) File.Delete(old); } catch { }
            var id = Guid.NewGuid().ToString("N");
            if (await audioTask is { } audio)
            {
                var audioPath = Path.Combine(dir, $"hls-{id}-audio.m3u8");
                await File.WriteAllTextAsync(audioPath, FragmentedAudioHls.BuildPlaylist(audio.Url, audio.Index));
                one = FragmentedAudioHls.PointAudioTo(one, new Uri(audioPath).AbsoluteUri);
            }
            var path = Path.Combine(dir, $"hls-{id}.m3u8");
            await File.WriteAllTextAsync(path, one);
            return path;
        }
        catch (Exception ex) { Trace.WriteLine($"[yt] one-audio HLS failed: {ex.Message}"); return null; }
    }

    private async void StartStream(YtVideo v, YtChoice c, long seekMs, bool quietSeek)
    {
        CancelOnlineSeek();   // 새 스트림은 seekMs 에서 시작
        _ytChoice = c;
        WatchStart(v, c, seekMs);
        _pendingSeekMs = seekMs;
        _lastStartSeekMs = seekMs;
        _pendingSeekQuiet = quietSeek;
        BufferBox.IsVisible = true;
        BufferText.Text = "버퍼링 중…";
        var item = CurrentItem;

        // 유튜브 HLS 는 libvlc 가 끊김 없이 열도록 고친 목록 파일을 먼저 만든다 (영상 · 음성마다 한 번):
        // 자막 트랙 빼기(있으면 바로 끝남) · 음성 하나만(더빙 여러 개) · 같은 해상도는 H.264 만(VP9 고비트레이트는 시작이 느림)
        string? oneAudio = null;
        if (item is { IsYouTube: true } && UseHls(v))
        {
            string key = v.Id + "|" + (_ytAudioLang ?? "");
            // 미리 만들어 둔 목록은 소리를 앱 안 중계 주소로 받는다. 다른 영상을 재생하면 중계가 그 주소를 지우므로
            // (Relay.Clear) 앞서 준비했거나 봤던 영상으로 돌아오면 목록이 사라진 주소를 가리켜 소리가 안 났다 → 다시 만든다.
            bool relayGone = item.AudioRelayUrl is { } ru && !Relay.Has(ru);
            if (relayGone)
            {
                Trace.WriteLine("[yt] audio relay for this item was cleared — rebuilding audio list");
                item.AudioRelayUrl = null; item.OneAudioKey = null;
            }
            if (item.OneAudioKey == key && File.Exists(item.OneAudioHls)) oneAudio = item.OneAudioHls;
            else
            {
                oneAudio = await MakeOneAudioHlsAsync(v, _ytAudioLang, item);
                if (CurrentItem != item || _ytChoice != c) return;
                if (oneAudio == null) item.HlsFailed = true;   // 못 만들면 예전처럼 따로 받는 방식으로
                else { item.OneAudioHls = oneAudio; item.OneAudioKey = key; }
                YtMark("hls list ready");
            }
        }

        WhenVideoReady(() =>
        {
            if (CurrentItem != item || _ytChoice != c) return;
            var opts = new List<string> { ":network-caching=" + NetCachingMs, ":http-reconnect" };
            bool youTube = item?.IsYouTube == true;
            if (!youTube)
            {
                // 다른 사이트: yt-dlp 가 알려 준 머리말(User-Agent · Referer)을 그대로 보내야 스트림을 주는 곳이 있다
                if (!string.IsNullOrEmpty(v.UserAgent)) opts.Add(":http-user-agent=" + v.UserAgent);
                if (!string.IsNullOrEmpty(v.Referer)) opts.Add(":http-referrer=" + v.Referer);
            }
            Uri src;
            if (UseHls(v))
            {
                // HLS: 영상 · 소리가 한 묶음(짧은 조각)으로 온다 → libvlc 가 영상 · 소리를 스스로 맞추고 속도 제한도 없다.
                // 화질은 '가장 높은 것'을 고르게 하고, 사용자가 화질을 정했으면 그 높이까지만.
                src = oneAudio != null ? new Uri(oneAudio) : new Uri(v.HlsManifest!);
#if DEBUG
                if (Environment.GetEnvironmentVariable("VIDPLAY_RAWHLS") == "1") src = new Uri(v.HlsManifest!);   // 시험용: 고치지 않은 원래 목록
#endif
                opts.Add(":adaptive-logic=highest");
                int maxH = HlsHeightLimit(v, AutoHeight(_ytMaxHeight));
                if (maxH > 0) opts.Add(":adaptive-maxheight=" + maxH);
                // 중간부터 열 때(이어보기 · 화질 바꾸기 · 다시 시도)는 처음부터 그 자리에서 시작하게 한다.
                // 예전엔 0:00 부터 열었다가 길이를 안 뒤 옮겨서, 옮기기 전 잠깐 다른 곳(0:00)의 소리가 섞여 들렸다.
                if (seekMs > 1000)
                {
                    opts.Add(":start-time=" + (seekMs / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                    // 키프레임(온전한 화면)에서 시작: 조각 중간부터 디코딩하면 다음 키프레임까지 화면이 뭉개져 보였다.
                    // 이어보기 · 화질 바꾸기는 저장한 자리보다 1~2초 앞에서 시작해도 괜찮다.
#if DEBUG
                    if (Environment.GetEnvironmentVariable("VIDPLAY_NOFASTSEEK") != "1")
#endif
                    opts.Add(":input-fast-seek");
                    _pendingSeekMs = -1;
                    if (!quietSeek) ShowToast("arrow-counter-clockwise", $"{MediaFormats.FormatTime(seekMs)}부터 이어서 재생");
                }
            }
            else
            {
                // HLS 가 없으면: 영상 · 소리를 따로 받아(input-slave) 맞춘다. 유튜브는 한 번에 받는 요청을 느리게 보내므로
                // 이 PC 안의 중계기가 2MB 구간으로 나눠 미리 받아 넘긴다.
                // (중계기는 유튜브의 느린 전송 때문에 둔 것이라 다른 사이트는 주소를 바로 연다)
                string Via(YtFormat f) => f.IsHls || !youTube ? f.Url : Relay.Register(f.Url, v.UserAgent);
                if (c.Audio != null) opts.Add(":input-slave=" + Via(c.Audio));
                src = new Uri(Via(c.Video));
            }
            _lastStartHls = UseHls(v); _streamStartedAt = DateTime.UtcNow;
            UpdateQualityBadge();
            Trace.WriteLine($"[yt] play {(UseHls(v) ? oneAudio != null ? "HLS(clean)" : "HLS" : "separate")} maxH={_ytMaxHeight} audio={_ytAudioLang} opts={string.Join(" ", opts.Where(o => !o.Contains("http")))}");
#if DEBUG
            // 시험용: VIDPLAY_VLCOPTS="opt1;opt2" 로 미디어 옵션을 더해 본다
            if (Environment.GetEnvironmentVariable("VIDPLAY_VLCOPTS") is { Length: > 0 } extra)
                opts.AddRange(extra.Split(';', StringSplitOptions.RemoveEmptyEntries));
#endif
            YtMark("play called");
            BeginStartHold();
            using (var media = new Media(_libVLC, src, opts.ToArray()))
                _mp.Play(media);
            if (Math.Abs(_rate - 1f) > 0.001f) _mp.SetRate(_rate);
        });
    }

    /// <summary>
    /// HLS 로 재생할지. HLS 목록이 있고, 사용자가 HLS 에 없는 화질(예: 4K)을 고르지 않았으면.
    /// 더빙 음성을 고른 경우는 따로 받는 방식이 필요하다(HLS 는 기본 음성).
    /// </summary>
    private bool UseHls(YtVideo v)
    {
        if (string.IsNullOrEmpty(v.HlsManifest)) return false;
        if (CurrentItem?.HlsFailed == true) return false;   // 이 영상은 HLS 로 열리지 않았다
        if (CurrentItem?.SeparateRefused == true) return true;   // 따로 받기가 거절됨 → 화질 · 음성 선택과 상관없이 HLS
        // 더빙 음성을 골랐는데 HLS 에 그 언어가 없으면 따로 받는 방식으로
        if (!string.IsNullOrEmpty(_ytAudioLang) && !HlsAudioLangs(v).Any(l => Languages.Same(l, _ytAudioLang)))
            return false;
        // 더빙 음성이 여러 개인 HLS 는 libvlc 3 이 그대로는 열지 못하지만, 음성 하나짜리 목록으로 고쳐 연다(StartStream)
        if (_ytMaxHeight > 0 && !v.Formats.Any(f => f.IsHls && f.HasVideo && f.QualityHeight == _ytMaxHeight))
            return false;
        return true;
    }

    /// <summary>
    /// 화질 이름(짧은 변, 예: 1080p)을 HLS '최대 높이' 값으로 바꾼다. 세로 영상은 높이가 긴 변(1920)이다.
    /// </summary>
    /// 그 화질 이하인 HLS 중 가장 큰 높이를 쓴다 — 세로 720p(720x1280)에 '1080' 을 그대로 주면 1280 이 걸려 480p 로 내려가기 때문.
    private static int HlsHeightLimit(YtVideo v, int qualityHeight) =>
        v.Formats.Where(f => f.IsHls && f.HasVideo && f.QualityHeight <= qualityHeight).Select(f => f.Height).DefaultIfEmpty(qualityHeight).Max();

    private bool _lastStartHls;
    private DateTime _streamStartedAt;
    private long _lastStartSeekMs;

    /// <summary>
    /// HLS 로 시작했는데 곧바로(15초 안, 0:00 근처에서) 끝나 버리면 HLS 를 못 연 것이다.
    /// 이 영상은 영상 · 소리를 따로 받는 방식으로 다시 재생한다. 다시 했으면 true.
    /// </summary>
    private bool RetryWithoutHlsIfInstantEnd()
    {
        var item = CurrentItem;
        if (item is not { IsOnline: true } || item.Yt == null || !_lastStartHls || item.HlsFailed) return false;
        if (DateTime.UtcNow - _streamStartedAt > TimeSpan.FromSeconds(15) || _mp.Time > 2000) return false;
        item.HlsFailed = true;
        Trace.WriteLine("[yt] HLS ended immediately -> retry with separate streams");
        var c = YtPick.Choose(item.Yt, AutoHeight(_ytMaxHeight), _settings.YouTubePreferH264, _ytAudioLang);
        if (c == null) return false;
        _ended = false;
        StartStream(item.Yt, c, Math.Max(0, _lastStartSeekMs), quietSeek: true);
        return true;
    }

    /// <summary>화질이나 오디오 트랙을 바꾼다. 보던 위치에서 이어서 재생한다.</summary>
    private void SwitchYtStream(YtChoice c)
    {
        var v = CurrentYt;
        if (v == null) return;
        long t = CurrentTime();
        if (!CurrentItem!.YtFresh)
        {
            // 주소가 만료됐을 수 있으니 정보를 새로 받는다.
            CurrentItem.Yt = null;
            PlayYouTube(CurrentItem, t);
            return;
        }
        var cap = _ytCaption;
        StartStream(v, c, t, quietSeek: true);
        _ytCaption = cap;   // 자막은 그대로
    }

    /// <summary>재생 중 오류가 나면(대개 스트림 주소 만료) 정보를 새로 받아 한 번 더 시도한다.</summary>
    private bool RetryYouTubeAfterError()
    {
        var item = CurrentItem;
        if (item is not { IsOnline: true } || _ytRetried) return false;
        Trace.WriteLine($"[yt] 재생 오류 → 정보를 다시 받아 재시도 (t={CurrentTime()})");
        _ytRetried = true;
        item.Yt = null;
        PlayYouTube(item, Math.Max(0, CurrentTime()));
        return true;
    }

    // ---------- 소리 감시 ----------
    private int _audioDrops;                 // libvlc 로그 "buffer too late ... dropped" 수 (Log 이벤트에서 셈)
    private int _audioDropsSeen;
    private DateTime _audioCheckAt, _lastAudioResync;

    /// <summary>
    /// 2초마다 '늦어서 버려진 소리 조각' 수를 본다. 20개가 넘으면(소리가 거의 안 나오는 상태)
    /// 지금 자리로 다시 이동해 영상 · 소리를 맞춘다. 같은 영상에서 6초에 한 번까지만.
    /// 영상과 소리가 따로 오는 유튜브에서, 영상(4K 등) 데이터가 많아 소리가 밀릴 때를 막는다.
    /// </summary>
    private void CheckAudioDrops()
    {
        var now = DateTime.UtcNow;
        if (now - _audioCheckAt < TimeSpan.FromSeconds(2)) return;
        _audioCheckAt = now;
        int total = Volatile.Read(ref _audioDrops);
        int recent = total - _audioDropsSeen;
        _audioDropsSeen = total;
        if (recent < 20 || !_mp.IsPlaying || _keyHoldActive && _rewindTimer != null || RecentlyChangedRate) return;
        if (now - _lastAudioResync < TimeSpan.FromSeconds(6)) return;
        _lastAudioResync = now;
        Trace.WriteLine($"[audio] {recent} late audio blocks dropped in 2s -> resync at {_mp.Time}");
        _mp.Time = _mp.Time;   // 같은 자리로 이동: 버퍼를 비우고 영상 · 소리를 다시 맞춘다
        _lastVlcTime = -1;
    }

    // ---------- 영상 속 협찬 · 홍보 구간 건너뛰기 (SponsorBlock) ----------
    private IReadOnlyList<SkipSegment> _skipSegs = Array.Empty<SkipSegment>();
    private DateTime _lastSkipAt;

    private async Task LoadSkipSegmentsAsync(PlayItem item, string videoId)
    {
        if (string.IsNullOrEmpty(videoId) && !YouTubeLink.TryGetVideoId(item.Path, out videoId)) return;
        var segs = await Task.Run(() => SponsorBlock.FetchAsync(videoId));
        if (CurrentItem != item) return;
        _skipSegs = segs;
        if (segs.Count > 0) ShowToast("skip-forward-fill", $"협찬 · 홍보 구간 {segs.Count}곳은 자동으로 건너뜁니다");
    }

    /// <summary>재생 위치가 협찬 · 홍보 구간에 들어오면 구간 끝으로 넘긴다 (OnTick 에서 부른다).</summary>
    private void SkipSponsorIfNeeded(long nowMs)
    {
        if (_skipSegs.Count == 0 || !_settings.SkipSponsors || !_mp.IsPlaying) return;
        if ((DateTime.UtcNow - _lastSkipAt).TotalSeconds < 1) return;   // 방금 넘겼으면 잠시 기다림
        var seg = SponsorBlock.At(_skipSegs, nowMs / 1000.0);
        if (seg == null) return;
        _lastSkipAt = DateTime.UtcNow;
        SeekTo((long)(seg.End * 1000));
        ShowToast("skip-forward-fill", $"{seg.Label} 구간 건너뜀");
    }

    private async Task LoadYtCaptionAsync(YtCaption c, bool quiet)
    {
        var item = CurrentItem;
        var v = CurrentYt;
        if (item == null || v == null) return;
        if (!quiet) ShowToast("closed-captioning", "자막 불러오는 중…");
        try
        {
            var cues = await Task.Run(() => YtDlp.FetchCaptionAsync(c, v.UserAgent));
            if (CurrentItem != item) return;
            if (cues.Count == 0) { if (!quiet) ShowToast("closed-captioning", "자막 내용이 없습니다"); return; }
            var track = new SubtitleTrack(c.Label, cues);
            _extSubs.RemoveAll(t => t.Name == track.Name);
            _extSubs.Add(track);
            _extSub = track;
            _ytCaption = c;
            _mp.SetSpu(-1);
            UpdateSubButton();
            if (!quiet) ShowToast("closed-captioning", "자막: " + c.Label);
        }
        catch (Exception ex)
        {
            if (CurrentItem != item) return;
            // 자동 번역은 유튜브가 자주 막는다 → 영상 원래 언어 자막(사람이 올린 것 → 자동 생성)으로 대신 보여 준다
            if (c.Kind == YtCaptionKind.AutoTranslated
                && (v.Captions.FirstOrDefault(x => x.Kind == YtCaptionKind.Manual && (v.Language == null || Languages.Same(x.Lang, v.Language)))
                    ?? v.Captions.FirstOrDefault(x => x.Kind == YtCaptionKind.AutoOriginal)
                    ?? v.Captions.FirstOrDefault(x => x.Kind == YtCaptionKind.Manual)) is { } orig)
            {
                ShowToast("closed-captioning", "자동 번역이 막혀 원래 언어 자막으로 보여 줍니다");
                await LoadYtCaptionAsync(orig, quiet: true);
                if (_ytCaption == orig) ShowToast("closed-captioning", "자막: " + orig.Label);
                return;
            }
            ShowToast("closed-captioning", ex is InvalidOperationException ? ex.Message : "자막을 불러오지 못했습니다");
        }
    }

    // ======================================================================
    // 톱니바퀴 메뉴 (유튜브)
    // ======================================================================

    private string YtQualityLabel()
    {
        if (_ytChoice == null) return "";
        var q = new YtQuality(_ytChoice.Video.QualityHeight, Math.Round(_ytChoice.Video.Fps), _ytChoice.Video).Label;
        return _ytMaxHeight <= 0 ? $"자동 ({q})" : q;
    }

    private string YtAudioLabel()
    {
        var v = CurrentYt;
        if (v == null || _ytChoice?.Audio == null) return "기본";
        return YtPick.AudioTracks(v).FirstOrDefault(t => t.Format.Id == _ytChoice.Audio.Id)?.Label
            ?? YtPick.AudioTracks(v).FirstOrDefault(t => Languages.Same(t.Format.Language, _ytChoice.Audio.Language) && t.IsOriginal == _ytChoice.Audio.IsOriginal)?.Label
            ?? "기본";
    }

    private string YtSubLabel() => _extSub == null ? "사용 안함" : _extSub.Name;

    private void BuildYtQualityPage()
    {
        Header("화질");
        var v = CurrentYt;
        if (v == null) return;
        var best = YtPick.PickVideo(v, AutoHeight(0), _settings.YouTubePreferH264);
        GearContent.Children.Add(Row("", "자동 (화면에 맞춘 최고 화질" + (best != null ? $" · {best.QualityHeight}p" : "") + ")", null, () =>
        {
            _ytMaxHeight = 0;
            ApplyYtQuality();
        }, false, _ytMaxHeight <= 0));
        foreach (var q in YtPick.Qualities(v))
        {
            var qq = q;
            bool on = _ytMaxHeight > 0 && _ytChoice?.Video.Id == q.Format.Id;
            GearContent.Children.Add(Row("", q.Label, q.Format.CodecName, () =>
            {
                _ytMaxHeight = qq.Height;
                if (CurrentYt is { } cv && _ytChoice != null)
                {
                    SwitchYtStream(new YtChoice(qq.Format, _ytChoice.Audio));
                    ShowToast("gear", "화질: " + qq.Label);
                }
                CloseGear();
            }, false, on));
        }
    }

    private void ApplyYtQuality()
    {
        var v = CurrentYt;
        if (v != null && _ytChoice != null)
        {
            var video = YtPick.PickVideo(v, AutoHeight(_ytMaxHeight), _settings.YouTubePreferH264);
            if (video != null && video.Id != _ytChoice.Video.Id) SwitchYtStream(new YtChoice(video, _ytChoice.Audio));
            ShowToast("gear", "화질: " + YtQualityLabel());
        }
        CloseGear();
    }

    private void BuildYtAudioPage()
    {
        Header("오디오 트랙");
        var v = CurrentYt;
        if (v == null) return;
        var tracks = YtPick.AudioTracks(v);
        if (tracks.Count == 0) { GearContent.Children.Add(Row("", "영상과 함께 나오는 소리", null, () => { }, false, true)); return; }
        foreach (var t in tracks)
        {
            var tt = t;
            bool on = _ytChoice?.Audio?.Id == t.Format.Id;
            GearContent.Children.Add(Row("", t.Label, null, () =>
            {
                _ytAudioLang = tt.IsOriginal ? "" : tt.Format.Language;
                if (_ytChoice != null && _ytChoice.Audio?.Id != tt.Format.Id)
                {
                    SwitchYtStream(new YtChoice(_ytChoice.Video, tt.Format));
                    ShowToast("music-notes", "오디오: " + tt.Label);
                }
                CloseGear();
            }, false, on));
        }
    }

    private void BuildYtSubPage()
    {
        Header("자막");
        var v = CurrentYt;
        if (v == null) return;
        GearContent.Children.Add(Row("", "사용 안함", null, () =>
        {
            _extSub = null; SubText.Text = ""; _mp.SetSpu(-1); UpdateSubButton(); CloseGear();
        }, false, _extSub == null));

        var main = YtPick.MainCaptions(v);
        foreach (var c in main)
        {
            var cc = c;
            GearContent.Children.Add(Row("", c.Label, null, () => { CloseGear(); _ = LoadYtCaptionAsync(cc, quiet: false); },
                false, _extSub != null && _ytCaption == c));
        }
        var tr = YtPick.TranslatedCaptions(v);
        if (tr.Count > 0)
        {
            var current = _ytCaption?.Kind == YtCaptionKind.AutoTranslated && _extSub != null ? _ytCaption.Name : null;
            GearContent.Children.Add(Row("translate", "자동 번역", current ?? "", () => OpenGear("yttr")));
        }
        if (main.Count == 0 && tr.Count == 0)
            GearContent.Children.Add(Row("", "이 영상에는 자막이 없습니다", null, () => { }, false));
        GearContent.Children.Add(Row("folder-open", "자막 파일 불러오기…", null, () => { CloseGear(); _ = PickSubtitleFileAsync(); }, chevron: false));
        GearContent.Children.Add(Row("sliders-horizontal", "글자색 · 크기 설정", null, () => { CloseGear(); if (_fullscreen) SetFullscreen(false); Navigate(NavSettings); }, chevron: true));
    }

    private void BuildYtTranslatePage()
    {
        var b = Row("", "‹  자동 번역", null, () => OpenGear("ytsub"), chevron: false);
        ((TextBlock)((Grid)b.Content!).Children[1]).FontWeight = FontWeight.SemiBold;
        GearContent.Children.Add(b);
        GearContent.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), Margin = new Thickness(0, 4) });
        var v = CurrentYt;
        if (v == null) return;
        foreach (var c in YtPick.TranslatedCaptions(v))
        {
            var cc = c;
            GearContent.Children.Add(Row("", c.Name, null, () => { CloseGear(); _ = LoadYtCaptionAsync(cc, quiet: false); },
                false, _extSub != null && _ytCaption == c));
        }
    }

    private void AddYtInfoLines(List<string> lines)
    {
        var item = CurrentItem;
        var v = CurrentYt;
        if (item == null || v == null) return;
        lines.Add(v.Title);
        if (!string.IsNullOrEmpty(v.Uploader)) lines.Add("채널  " + v.Uploader);
        lines.Add(item.Path);
        if (_ytChoice != null)
        {
            var f = _ytChoice.Video;
            lines.Add($"화질  {f.Width} × {f.Height} · {Math.Round(f.Fps)}fps · {f.CodecName}" + (f.Tbr > 0 ? $" · {f.Tbr / 1000:0.0} Mbps" : ""));
            if (_ytChoice.Audio is { } a) lines.Add($"오디오  {YtAudioLabel()} · {a.ACodec} · {a.Abr:0} kbps");
        }
        lines.Add("yt-dlp 스트림 직접 재생");
    }
}
