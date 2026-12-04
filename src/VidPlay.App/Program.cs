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
        // 설치 프로그램이 파일을 깐 직후 화면 없이 실행한다 (installer\VidPlay.iss [Run]).
        if (args.Length == 1 && args[0] == WarmupArg)
        {
            Warmup();
            return;
        }
        // 플레이어 하나만 (설정 '프로그램 여러 개 실행' 이 꺼져 있으면 — 기본): 이미 떠 있으면 그쪽에 파일을 넘기고 끝낸다
        if (!StartAsSingleInstance(args)) return;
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

    /// <summary>첫 플레이어가 받은 인수를 MainWindow 가 뜬 뒤 넘겨준다 (그 전에 온 것은 모아 둠).</summary>
    public static event Action<string[]>? SecondInstanceArgs;

    /// <summary>
    /// 계속 실행해야 하면 true. 여러 개 실행이 꺼져 있고 이미 플레이어가 떠 있으면, 이 실행의 인수(파일 · 링크, 절대 경로로 바꿔서)를
    /// 그 플레이어에 넘기고 false. 앞 플레이어가 답하지 않으면(닫히는 중) 끝나기를 15초까지 기다렸다가 이 실행이 뜬다.
    /// </summary>
    private static bool StartAsSingleInstance(string[] args)
    {
        try
        {
            if (AppSettings.Load().AllowMultipleInstances) return true;
            if (SingleInstance.TryBecomePrimary()) { SingleInstance.StartServer(a => SecondInstanceArgs?.Invoke(a)); return true; }
            var full = args.Select(a => VidPlay.Core.Browser.VideoSites.IsOnlineUrl(a) ? a : (File.Exists(a) || Directory.Exists(a) ? Path.GetFullPath(a) : a)).ToArray();
            if (SingleInstance.SendToPrimary(full, TimeSpan.FromSeconds(3))) return false;
            if (SingleInstance.WaitBecomePrimary(TimeSpan.FromSeconds(15))) SingleInstance.StartServer(a => SecondInstanceArgs?.Invoke(a));
        }
        catch (Exception ex) { Log("[single] " + ex.Message); }
        return true;   // 무슨 일이 있어도 플레이어는 뜨게
    }

    public const string ClearBrowserDataArg = "--clear-browser-data";
    public const string WarmupArg = "--warmup";

    /// <summary>
    /// 새로 깐 뒤 첫 실행은 윈도우가 새 DLL · 코덱 플러그인(수백 개)을 처음 열 때마다 검사해서 창이 뜨기까지 10초 넘게 걸린다
    /// (그다음부터는 0.7초). 그동안 화면에 아무 창도 없어 업데이트가 멈춘 것처럼 보였다 → 설치 프로그램이 진행 창을
    /// 띄워 둔 채로 이 모드를 먼저 실행해, 파일을 한 번씩 읽고 libvlc 플러그인을 미리 불러 둔다. 실패해도 조용히 끝낸다.
    /// </summary>
    private static void Warmup()
    {
        try
        {
            var dir = AppContext.BaseDirectory;
            var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => new byte[1 << 20], (f, _, b) =>
            {
                try { using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16); while (fs.Read(b, 0, b.Length) > 0) { } }
                catch { /* 읽지 못한 파일은 건너뜀 */ }
                return b;
            }, _ => { });
            LibVLCSharp.Shared.Core.Initialize();
            using var lib = new LibVLCSharp.Shared.LibVLC("--quiet");   // 플러그인 목록을 한 번 훑는다
        }
        catch (Exception ex) { Log("[warmup] " + ex.Message); }
    }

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
