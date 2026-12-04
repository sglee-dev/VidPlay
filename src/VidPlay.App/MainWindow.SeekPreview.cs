using System.Net.Http;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VidPlay.Core.Online;

namespace VidPlay.App;

/// <summary>
/// 유튜브 영상의 진행 막대 위 장면 미리보기. 유튜브가 영상마다 만들어 둔 storyboard 그림(여러 장면이 칸으로 든 그림)을
/// 받아 그 시각의 칸만 잘라 보여 준다. 그림은 한 장에 수십 KB 라 가볍고, 받은 그림은 기억해 두었다가 다시 쓴다.
/// </summary>
public partial class MainWindow
{
    private static readonly HttpClient SheetHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly Dictionary<string, Task<Bitmap?>> _sheets = new();
    private readonly LinkedList<string> _sheetOrder = new();
    private const int MaxSheets = 40;

    /// <summary>ms 위치의 장면 칸을 미리보기에 놓는다. 보여 줄 그림이 있으면(또는 받는 중이면) true.</summary>
    private bool ShowSeekThumb(long ms)
    {
        if (CurrentItem is not { IsOnline: true } || CurrentYt?.Storyboard is not { } sb || sb.Locate(ms / 1000.0) is not { } at)
        {
            SeekThumbBox.IsVisible = false;
            return false;
        }
        SeekThumbBox.IsVisible = true;
        SizeThumbBox(sb.Width, sb.Height);
        var task = Sheet(at.Url);
        if (task.IsCompletedSuccessfully && task.Result is { } bmp)
        {
            int cw = bmp.PixelSize.Width / sb.Columns, chh = bmp.PixelSize.Height / sb.Rows;
            if (cw > 0 && chh > 0)
                SeekThumb.Source = new CroppedBitmap(bmp, new PixelRect(at.Col * cw, at.Row * chh, cw, chh));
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

    private Task<Bitmap?> Sheet(string url)
    {
        if (_sheets.TryGetValue(url, out var t)) return t;
        t = LoadSheetAsync(url);
        _sheets[url] = t;
        _sheetOrder.AddLast(url);
        while (_sheetOrder.Count > MaxSheets)   // 오래된 그림부터 놓아 준다 (메모리 가볍게)
        {
            // 직접 Dispose 하지 않는다 — 화면에 그려지는 중인 그림일 수 있어, 참조만 놓고 .NET 이 거두게 한다
            _sheets.Remove(_sheetOrder.First!.Value);
            _sheetOrder.RemoveFirst();
        }
        return t;
    }

    private static async Task<Bitmap?> LoadSheetAsync(string url)
    {
        try
        {
            var bytes = await SheetHttp.GetByteArrayAsync(url).ConfigureAwait(false);
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[seekthumb] {ex.Message}"); return null; }
    }

    /// <summary>다른 영상으로 바뀌면 받아 둔 미리보기 그림을 놓아 준다.</summary>
    private void ClearSeekThumbs()
    {
        SeekThumb.Source = null;
        _sheets.Clear();
        _sheetOrder.Clear();
        _ = PrefetchSheetsAsync(++_sheetGen);
    }

    private int _sheetGen;

    /// <summary>
    /// 미리보기 그림을 미리 받아 둔다 — 처음 막대에 올렸을 때 빈 칸 없이 바로 보이게.
    /// 영상 시작을 방해하지 않도록 재생이 3초 넘게 흐른 뒤에, 한 장씩 사이를 두고 받는다 (한 장 수십 KB, 최대 MaxSheets 장).
    /// 다른 영상으로 바뀌면(세대 번호가 바뀌면) 멈춘다.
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
            int n = 0;
            foreach (var img in sb.Images.Take(MaxSheets))
            {
                if (gen != _sheetGen) return;
                bool had = _sheets.ContainsKey(img.Url);
                await Sheet(img.Url);
                if (!had) { n++; await Task.Delay(150); }   // 한 번에 몰아 받지 않는다 (가볍게)
            }
            System.Diagnostics.Trace.WriteLine($"[seekthumb] prefetched {n}/{sb.Images.Count} sheets in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[seekthumb] prefetch: {ex.Message}"); }
    }
}
