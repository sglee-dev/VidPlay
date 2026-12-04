using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace VidPlay.App;

public class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // 모든 창의 글자를 또렷하게: 회색 안티앨리어싱 대신 서브픽셀 안티앨리어싱 (특히 다크 모드의 작은 한글)
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) =>
            RenderOptions.SetTextRenderingMode(w, TextRenderingMode.SubpixelAntialias), RoutingStrategies.Direct);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(desktop.Args ?? Array.Empty<string>());
        base.OnFrameworkInitializationCompleted();
    }
}
