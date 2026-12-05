using System.Net.Http;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VidPlay.Core.Online;

namespace VidPlay.App;

/// <summary>
/// 유튜브 영상의 진행 막대 위 장면 미리보기. 유튜브가 영상마다 만들어 둔 storyboard 그림(여러 장면이 칸으로 든 그림)을
/// 받아 그 시각의 칸만 잘라 보여 준다.
/// 메모리를 가볍게: 받은 그림은 압축된 그대로(한 장 수십 KB) 기억하고, 그림으로 풀어 두는 것은 최근에 쓴 몇 장뿐이다
/// (960×540 한 장을 풀면 약 2MB — 40장을 다 풀어 두면 80MB 가 된다).
/// </summary>
public partial class MainWindow
{
    private static readonly HttpClient SheetHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly Dictionary<string, Task<byte[]?>> _sheets = new();      // 압축된 그림 (webp/jpg)
    private readonly LinkedList<string> _sheetOrder = new();
    private const int MaxSheets = 40;
    private readonly LinkedList<(string Url, Bitmap Bmp)> _decoded = new();   // 풀어 둔 그림 (최근 것부터)
    private const int MaxDecoded = 3;

    private LocalThumbnailer? _localThumbs;   // 내 PC 파일 미리보기 (처음 막대에 올릴 때 만든다)
    private string? _localThumbPath;         // 지금 미리보기 칸에 있는 그림이 어느 파일 것인지

    /// <summary>ms 위치의 장면 칸을 미리보기에 놓는다. 보여 줄 그림이 있으면(또는 받는 중이면) true.</summary>
    private bool ShowSeekThumb(long ms)
    {
        if (CurrentItem is { IsOnline: false } local) return ShowLocalThumb(local.Path, ms);
        if (CurrentItem is not { IsOnline: true } || CurrentYt?.Storyboard is not { } sb || sb.Locate(ms / 1000.0) is not { } at)
        {
            SeekThumbBox.IsVisible = false;
            return false;
        }
        SeekThumbBox.IsVisible = true;
        SizeThumbBox(sb.Width, sb.Height);
        var task = Sheet(at.Url);
        if (task.IsCompletedSuccessfully && task.Result is { } bytes)
        {
            if (Decoded(at.Url, bytes) is { } bmp
                && YtStoryboard.CellRect(sb, at.Col, at.Row, bmp.PixelSize.Width, bmp.PixelSize.Height) is { } c)
                SeekThumb.Source = new CroppedBitmap(bmp, new PixelRect(c.X, c.Y, c.W, c.H));
            else { SeekThumbBox.IsVisible = false; return false; }
        }
        else if (!task.IsCompleted)
        {
            // 받는 중: 받으면 마우스가 아직 막대 위에 있을 때 다시 그린다
            SeekThumb.Source = null;
            _ = task.ContinueWith(_ => Dispatcher.UIThread.Post(() =>
            {
                if (_hoverFrac is { } f && SeekTip.IsVisible) OnSeekHover(f, _hoverX);
            }), TaskScheduler.Default);
        }
        else { SeekThumbBox.IsVisible = false; return false; }   // 못 받음
        return true;
    }

    /// <summary>
    /// 내 PC 파일: 보이지 않는 작은 재생기(LocalThumbnailer)에 그 시각 그림을 부탁한다. 그림이 올 때까지는 앞 그림을 그대로 둔다.
    /// 막대를 끄는 동안에는 큰 화면이 그 자리를 따라오므로(OnSeekUser) 작은 그림은 그리지 않는다. 소리만 있는 파일도 없음.
    /// </summary>
    private bool ShowLocalThumb(string path, long ms)
    {
        long len = _mp.Length;
        if (!_hasMedia || _videoW <= 0 || _videoH <= 0 || len <= 0 || Seek.IsScrubbing)
        {
            SeekThumbBox.IsVisible = false;
            return false;
        }
        SeekThumbBox.IsVisible = true;
        SizeThumbBox(_videoW, _videoH);
        if (_localThumbPath != path) SeekThumb.Source = null;
        if (_localThumbs == null)
        {
            _localThumbs = new LocalThumbnailer(_libVLC, _settings.HardwareDecoding);
            _localThumbs.FrameReady += OnLocalThumb;
        }
        _localThumbs.Request(path, Math.Clamp(ms, 0, Math.Max(0, len - 500)));   // 맨 끝은 그림이 없을 수 있어 조금 앞
        return true;
    }

    private void OnLocalThumb(string path, long ms, Bitmap bmp)
    {
        if (CurrentItem is not { IsOnline: false } it || it.Path != path) return;
        _localThumbPath = path;
        if (_hoverFrac != null && SeekTip.IsVisible && SeekThumbBox.IsVisible) SeekThumb.Source = bmp;
    }

    /// <summary>압축된 그림을 풀어 둔 것이 있으면 그것, 없으면 풀어서 최근 목록에 넣는다 (최대 MaxDecoded 장).</summary>
    private Bitmap? Decoded(string url, byte[] bytes)
    {
        for (var n = _decoded.First; n != null; n = n.Next)
            if (n.Value.Url == url)
            {
                if (n != _decoded.First) { _decoded.Remove(n); _decoded.AddFirst(n); }
                return n.Value.Bmp;
            }
        Bitmap bmp;
        try { using var ms = new MemoryStream(bytes); bmp = new Bitmap(ms); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[seekthumb] decode: {ex.Message}"); return null; }
        _decoded.AddFirst((url, bmp));
        // 밀려난 그림은 직접 Dispose 하지 않는다 — 화면에 그려지는 중일 수 있어, 참조만 놓고 .NET 이 거두게 한다
        while (_decoded.Count > MaxDecoded) _decoded.RemoveLast();
        return bmp;
    }

    /// <summary>미리보기 칸을 영상 모양에 맞춘다: 가로 영상은 너비 192, 세로 영상은 높이 144 (잘리지 않게).</summary>
    private void SizeThumbBox(int w, int h)
    {
        if (w <= 0 || h <= 0) { w = 16; h = 9; }
        double bw, bh;
        if (w >= h) { bw = 192; bh = Math.Clamp(192.0 * h / w, 60, 144); }
        else { bh = 144; bw = Math.Clamp(144.0 * w / h, 60, 192); }
        if (SeekThumbBox.Width != bw) SeekThumbBox.Width = bw;
        if (SeekThumbBox.Height != bh) SeekThumbBox.Height = bh;
    }

    private Task<byte[]?> Sheet(string url)
    {
        if (_sheets.TryGetValue(url, out var t)) return t;
        t = LoadSheetAsync(url);
        _sheets[url] = t;
        _sheetOrder.AddLast(url);
        while (_sheetOrder.Count > MaxSheets)   // 오래된 그림부터 놓아 준다
        {
            _sheets.Remove(_sheetOrder.First!.Value);
            _sheetOrder.RemoveFirst();
        }
        return t;
    }

    private static async Task<byte[]?> LoadSheetAsync(string url)
    {
        try { return await SheetHttp.GetByteArrayAsync(url).ConfigureAwait(false); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[seekthumb] {ex.Message}"); return null; }
    }

    /// <summary>다른 영상으로 바뀌면 받아 둔 미리보기 그림을 놓아 준다.</summary>
    private void ClearSeekThumbs()
    {
        SeekThumb.Source = null;
        _localThumbs?.Release();   // 내 PC 파일 미리보기 재생기도 정리 (다음에 올릴 때 새 파일로)
        _localThumbPath = null;
        _sheets.Clear();
        _sheetOrder.Clear();
        _decoded.Clear();
        _ = PrefetchSheetsAsync(++_sheetGen);
    }

    private int _sheetGen;

    /// <summary>
    /// 미리보기 그림을 미리 받아 둔다 — 처음 막대에 올렸을 때 빈 칸 없이 바로 보이게.
    /// 영상 시작을 방해하지 않도록 재생이 3초 넘게 흐른 뒤에, 한 장씩 사이를 두고 받는다
    /// (압축된 채로만 둔다: 한 장 수십 KB, 최대 MaxSheets 장). 다른 영상으로 바뀌면(세대 번호가 바뀌면) 멈춘다.
    /// </summary>
    private async Task PrefetchSheetsAsync(int gen)
    {
        try
        {
            // 재생이 자리 잡을 때까지 기다린다 (최대 약 1분)
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(1000);
                if (gen != _sheetGen) return;
                if (CurrentItem is { IsOnline: true } && CurrentYt?.Storyboard is { Images.Count: > 0 } && _mp.IsPlaying && _mp.Time >= 3000) break;
            }
            if (gen != _sheetGen || CurrentYt?.Storyboard is not { } sb) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int n = 0; long size = 0;
            foreach (var img in sb.Images.Take(MaxSheets))
            {
                if (gen != _sheetGen) return;
                bool had = _sheets.ContainsKey(img.Url);
                var b = await Sheet(img.Url);
                size += b?.Length ?? 0;
                if (!had) { n++; await Task.Delay(150); }   // 한 번에 몰아 받지 않는다 (가볍게)
            }
            System.Diagnostics.Trace.WriteLine($"[seekthumb] prefetched {n}/{sb.Images.Count} sheets, {size / 1024} KB in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[seekthumb] prefetch: {ex.Message}"); }
    }
}
