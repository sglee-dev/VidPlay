using Avalonia.Controls;
using Avalonia.Styling;
using Microsoft.Web.WebView2.Core;

namespace VidPlay.App;

/// <summary>
/// 미니 브라우저에서 팝업을 허용한 사이트가 연 팝업 창 (로그인 · 결제 · 본인 확인 창 등).
/// 미니 브라우저와 같은 웹 엔진 · 같은 프로필을 써서 원래 페이지와 이어진다. 페이지가 window.close() 하면 닫힌다.
/// </summary>
public sealed class BrowserPopupWindow : Window
{
    private readonly WebView2Host _web = new();

    /// <summary>웹 화면이 준비되면 (이것을 팝업 요청의 NewWindow 로 넘긴다).</summary>
    public event Action<CoreWebView2>? Ready;

    public BrowserPopupWindow() : this(null!, false, ThemeVariant.Default) { }   // 디자이너용

    public BrowserPopupWindow(CoreWebView2Environment env, bool inPrivate, ThemeVariant theme)
    {
        Title = "팝업";
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://VidPlay/assets/app.ico")));
        RequestedThemeVariant = theme;
        MinWidth = 240; MinHeight = 200;
        ShowInTaskbar = true;
        Content = _web;
        _web.SetInPrivate(inPrivate);   // 원래 창과 같은 프로필이어야 팝업으로 이어 줄 수 있다
        _web.Ready += OnReady;
        _web.Failed += ex => { Program.Log("[popup] " + ex); Close(); };
        if (env != null) _web.Environment = env;
    }

    private void OnReady(CoreWebView2Controller controller)
    {
        var core = controller.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.DocumentTitleChanged += (_, _) => Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "팝업" : core.DocumentTitle;
        core.WindowCloseRequested += (_, _) => Close();
        // 팝업 안에서 또 여는 창은 이 창 안에서 연다 (창이 끝없이 늘지 않게)
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (VidPlay.Core.Browser.BrowserAddress.IsWebUrl(e.Uri)) core.Navigate(e.Uri);
        };
        core.NavigationStarting += (_, e) =>
        {
            // 웹 주소가 아닌 것(파일, 프로그램 연결 등)은 열지 않는다
            if (!VidPlay.Core.Browser.BrowserAddress.IsWebUrl(e.Uri) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                && !e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        Ready?.Invoke(core);
    }
}
