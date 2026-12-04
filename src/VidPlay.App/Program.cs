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
        // 끝낼 때 미니 브라우저 기록을 지우는 정리 작업 (화면 없이 실행됨, MainWindow.ClearBrowserDataOnExit 참고)
        if (args.Length == 2 && args[0] == ClearBrowserDataArg && int.TryParse(args[1], out var parentPid))
        {
            RunBrowserDataCleaner(parentPid);
            return;
        }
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
#if DEBUG
            Trace.WriteLine($"[exit] {DateTime.Now:HH:mm:ss.fff} Main: UI loop ended");
#endif
        }
        catch (Exception ex)
        {
            Log(ex.ToString());
            throw;
        }
    }

    public const string ClearBrowserDataArg = "--clear-browser-data";

    /// <summary>
    /// 웹 엔진(WebView2)은 앱 프로세스가 끝나야 기록 파일을 놓는다 → 앱 안에서는 지울 수 없어
    /// 앱이 끝나기를 기다렸다가 기록 폴더를 지운다. 지울 폴더는 앱과 같은 규칙(BrowserWindow.UserDataDir)으로만 정한다.
    /// 설정 파일은 건드리지 않는다 (다음 시작 때 폴더가 없으면 '지울 것 남음' 표시를 지운다).
    /// </summary>
    private static void RunBrowserDataCleaner(int parentPid)
    {
        try { using var p = Process.GetProcessById(parentPid); p.WaitForExit(15_000); }
        catch { /* 이미 끝났음 */ }
        VidPlay.Core.Browser.BrowserData.TryClear(BrowserWindow.UserDataDir, TimeSpan.FromSeconds(20));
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
