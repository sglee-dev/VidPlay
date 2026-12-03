using System.Diagnostics;
using Avalonia;
using Avalonia.Logging;

namespace VidPlay.App;

internal static class Program
{
    /// <summary>예기치 못한 오류 기록: %APPDATA%\VidPlay\error.log</summary>
    public static string LogPath => Path.Combine(AppSettings.Dir, "error.log");

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject?.ToString());
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception.ToString()); e.SetObserved(); };
#if DEBUG
        Directory.CreateDirectory(AppSettings.Dir);
        Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(AppSettings.Dir, "trace.log")));
        Trace.AutoFlush = true;
#endif
        try
        {
            // libvlc 는 앱 폴더의 libvlc\win-x64 에 함께 들어 있다. (외부 코덱·VLC 설치 불필요)
            LibVLCSharp.Shared.Core.Initialize();
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log(ex.ToString());
            throw;
        }
    }

    public static void Log(string? text)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Dir);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
        }
        catch { /* 기록 실패는 무시 */ }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect()
#if DEBUG
            .LogToTrace(LogEventLevel.Warning);
#else
            .LogToTrace();
#endif
}
