using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace VidPlay.App;

/// <summary>
/// Avalonia 화면 안에 Edge WebView2 를 띄우는 자리.
/// NativeControlHost 가 만든 자식 창(HWND) 위에 WebView2 컨트롤러를 붙이고, 크기가 바뀌면 맞춘다.
/// (영상 VideoView 와 같은 방식이라 이 영역 위에는 Avalonia 컨트롤을 겹쳐 그릴 수 없다)
/// </summary>
public sealed class WebView2Host : NativeControlHost
{
    private IntPtr _hwnd;
    private CoreWebView2Controller? _controller;
    private CoreWebView2Environment? _env;
    private bool _destroyed;

    /// <summary>컨트롤러가 준비되면 한 번 불린다.</summary>
    public event Action<CoreWebView2Controller>? Ready;
    /// <summary>준비에 실패하면 (WebView2 런타임이 없을 때 등).</summary>
    public event Action<Exception>? Failed;

    /// <summary>미리 만들어 둔 환경. 비어 있으면 붙을 때까지 기다린다.</summary>
    public CoreWebView2Environment? Environment
    {
        get => _env;
        set { _env = value; TryCreateController(); }
    }

    public CoreWebView2Controller? Controller => _controller;

    /// <summary>시크릿 모드(InPrivate): 방문 기록 · 쿠키 · 캐시를 디스크에 남기지 않는 따로 된 프로필로 연다.</summary>
    public bool InPrivate { get; private set; }

    /// <summary>
    /// 시크릿 모드를 켜거나 끈다. 웹 화면의 프로필은 만들 때 정해지므로 지금 화면을 닫고 새로 만든다
    /// (준비되면 Ready 가 다시 불린다). 시크릿 화면을 닫으면 그 안의 기록은 웹 엔진이 모두 버린다.
    /// </summary>
    public void SetInPrivate(bool on)
    {
        if (InPrivate == on) return;
        InPrivate = on;
        if (_controller == null) return;   // 아직 만들기 전이면 만들 때 적용된다
        try { _controller.Close(); } catch { }
        _controller = null;
        TryCreateController();
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hwnd = CreateWindowExW(0, "Static", null, WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
            0, 0, 1, 1, parent.Handle, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return base.CreateNativeControlCore(parent);
        Dispatcher.UIThread.Post(TryCreateController);
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _destroyed = true;
        try { _controller?.Close(); } catch { }
        _controller = null;
        if (_hwnd != IntPtr.Zero) { DestroyWindow(_hwnd); _hwnd = IntPtr.Zero; }
    }

    private bool _creating;

    private async void TryCreateController()
    {
        if (_creating || _controller != null || _env == null || _hwnd == IntPtr.Zero || _destroyed) return;
        _creating = true;
        bool retry = false;
        try
        {
            bool priv = InPrivate;
            CoreWebView2Controller c;
            if (priv)
            {
                var o = _env.CreateCoreWebView2ControllerOptions();
                o.IsInPrivateModeEnabled = true;
                o.ProfileName = "Private";
                c = await _env.CreateCoreWebView2ControllerAsync(_hwnd, o);
            }
            else c = await _env.CreateCoreWebView2ControllerAsync(_hwnd);
            if (_destroyed) { c.Close(); return; }
            // 만드는 동안 또 눌렀으면 이것은 버리고 바뀐 모드로 다시 만든다
            if (priv != InPrivate) { c.Close(); retry = true; return; }
            _controller = c;
            Fit();
            Ready?.Invoke(c);
        }
        catch (Exception ex) { Failed?.Invoke(ex); }
        finally { _creating = false; }
        if (retry) TryCreateController();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // 자식 창 크기는 NativeControlHost 가 뒤이어 바꾼다 → 그 다음에 웹 화면을 맞춘다
        if (change.Property == BoundsProperty || change.Property == IsVisibleProperty)
            Dispatcher.UIThread.Post(Fit, DispatcherPriority.Render);
    }

    /// <summary>웹 화면을 이 컨트롤 크기(물리 픽셀)에 맞춘다.</summary>
    public void Fit()
    {
        if (_controller == null || _hwnd == IntPtr.Zero) return;
        // 자식 창은 아직 예전 크기일 수 있다(목록을 숨긴 직후 등) → 컨트롤의 배치 크기를 기준으로 한다
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int w = (int)Math.Round(Bounds.Width * scale), h = (int)Math.Round(Bounds.Height * scale);
        if (w <= 0 || h <= 0)
        {
            if (!GetClientRect(_hwnd, out var r)) return;
            w = r.Right - r.Left; h = r.Bottom - r.Top;
        }
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, Math.Max(1, w), Math.Max(1, h));
        try { _controller.IsVisible = IsEffectivelyVisible; } catch { }
    }

    /// <summary>키보드 입력을 웹 화면으로 보낸다.</summary>
    public void FocusWeb()
    {
        try { _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
    }

    // ---------- Win32 ----------
    private const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string? windowName, int style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
}
