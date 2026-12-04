namespace VidPlay.Core.Browser;

/// <summary>
/// 미니 브라우저(WebView2)가 남기는 데이터 폴더 — 쿠키 · 방문 기록 · 캐시 · 사이트 저장 정보 · 로그인 상태 · 자동 완성.
/// 통째로 지우면 웹 엔진이 다음에 열 때 새로 만든다. (uBOL 확장 파일은 tools\ubol 에 따로 있어 지워지지 않고 다시 등록된다)
/// </summary>
public static class BrowserData
{
    /// <summary>폴더를 통째로 지운다. 없으면 성공. 웹 엔진이 아직 파일을 쥐고 있으면(실행 중) 실패 → false.</summary>
    public static bool TryClear(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return true;
            Directory.Delete(dir, recursive: true);
            return !Directory.Exists(dir);
        }
        catch { return false; }
    }

    /// <summary>지울 수 있을 때까지 잠깐씩 기다리며 다시 해 본다 (웹 엔진 프로세스가 끝나는 데 시간이 걸린다).</summary>
    public static bool TryClear(string dir, TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            if (TryClear(dir)) return true;
            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(150);
        }
    }

    /// <summary>폴더가 차지하는 크기(바이트). 읽을 수 없는 파일은 건너뛴다.</summary>
    public static long SizeOf(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long total = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                try { total += new FileInfo(f).Length; } catch { }
        }
        catch { }
        return total;
    }

    /// <summary>사람이 읽기 쉬운 크기 (예: 137MB, 512KB).</summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024 * 1024):0.0}GB",
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024):0}MB",
        >= 1024 => $"{bytes / 1024.0:0}KB",
        _ => $"{bytes}B",
    };
}
