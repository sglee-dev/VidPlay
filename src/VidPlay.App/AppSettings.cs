using System.Text.Json;

namespace VidPlay.App;

/// <summary>%APPDATA%\VidPlay\settings.json 에 저장되는 사용자 설정.</summary>
public sealed class AppSettings
{
    /// <summary>0=시스템, 1=라이트, 2=다크</summary>
    public int Theme { get; set; } = 0;

    // --- 재생 ---
    public int Volume { get; set; } = 80;
    public bool Muted { get; set; } = false;
    /// <summary>이전에 보던 위치부터 이어서 재생한다.</summary>
    public bool ResumePlayback { get; set; } = true;
    /// <summary>끝나면 대기열의 다음 영상을 자동 재생한다.</summary>
    public bool AutoPlayNext { get; set; } = true;
    /// <summary>파일 하나를 열면 같은 폴더의 다른 영상도 대기열에 넣는다.</summary>
    public bool AutoQueueFolder { get; set; } = true;
    /// <summary>방향키(←/→)로 이동하는 초.</summary>
    public int SeekSeconds { get; set; } = 5;
    /// <summary>0=반복 안 함, 1=전체 반복, 2=한 곡 반복</summary>
    public int RepeatMode { get; set; } = 0;
    public bool Shuffle { get; set; } = false;
    public bool ShowQueue { get; set; } = true;

    // --- 엔진 (다음 실행부터 적용) ---
    public bool HardwareDecoding { get; set; } = true;
    /// <summary>자막 기본 인코딩. 빈 값이면 자동 판별.</summary>
    public string SubtitleEncoding { get; set; } = "";
    /// <summary>자막 글자 크기(%). 영상 높이에 맞춰 커지고 작아진다.</summary>
    public int SubtitleScale { get; set; } = 100;
    /// <summary>자막 글자색 (#RRGGBB)</summary>
    public string SubtitleColor { get; set; } = "#FFFFFF";
    public bool SubtitleOutline { get; set; } = true;
    public bool SubtitleBox { get; set; } = false;
    /// <summary>화면 아래에서 띄우는 간격(영상 높이의 %)</summary>
    public int SubtitleBottom { get; set; } = 7;
    /// <summary>같은 이름의 자막 파일(movie.srt, movie.smi …)을 자동으로 표시한다.</summary>
    public bool AutoLoadSubtitles { get; set; } = true;
    /// <summary>영상을 길게 누르고 있을 때의 재생 속도</summary>
    public float HoldSpeed { get; set; } = 2f;

    // --- 저장 ---
    public string ScreenshotFolder { get; set; } = "";
    public List<string> Recent { get; set; } = new();
    /// <summary>파일 경로 -> 마지막 재생 위치(ms)</summary>
    public Dictionary<string, long> ResumePositions { get; set; } = new();

    // --- 업데이트 ---
    public bool AutoCheckUpdates { get; set; } = true;
    public string SkippedVersion { get; set; } = "";

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VidPlay");
    public static string FilePath => Path.Combine(Dir, "settings.json");

    public string EffectiveScreenshotFolder =>
        string.IsNullOrWhiteSpace(ScreenshotFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "VidPlay")
            : ScreenshotFolder;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* 손상된 설정은 기본값으로 */ }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* 저장 실패는 무시 */ }
    }

    public void AddRecent(string path)
    {
        Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > 12) Recent.RemoveRange(12, Recent.Count - 12);
    }

    public void SetResume(string path, long ms)
    {
        ResumePositions[path] = ms;
        if (ResumePositions.Count > 300)
            foreach (var k in ResumePositions.Keys.Take(ResumePositions.Count - 300).ToList()) ResumePositions.Remove(k);
    }
}
