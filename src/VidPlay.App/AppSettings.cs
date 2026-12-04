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
    /// <summary>보던 영상 이어보기: 켜면 30초 넘게 본 영상을 다음에 멈춘 곳부터 재생한다. 기본은 끔(늘 처음부터).</summary>
    public bool ResumePlayback { get; set; } = false;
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
    /// <summary>플레이리스트 패널 아래 '영상 정보' 칸의 높이(px). 가운데 막대를 끌어 바꾼다.</summary>
    public double InfoPaneHeight { get; set; } = 220;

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

    // --- 유튜브 ---
    /// <summary>기본 화질(최대 높이). 0 = 최고 화질.</summary>
    public int YouTubeMaxHeight { get; set; } = 0;
    /// <summary>H.264 화질 우선 (오래된 PC 에서 4K VP9/AV1 이 끊길 때).</summary>
    public bool YouTubePreferH264 { get; set; } = false;
    /// <summary>기본 음성 언어. 빈 값 = 원음.</summary>
    public string YouTubeAudioLang { get; set; } = "";
    /// <summary>기본 자막. 0=끔, 1=한국어(없으면 자동 번역), 2=영상 원래 언어</summary>
    public int YouTubeSubMode { get; set; } = 0;
    /// <summary>영상 속 협찬 · 홍보 구간(SponsorBlock 에 표시된 곳)을 자동으로 건너뛴다.</summary>
    public bool SkipSponsors { get; set; } = true;
    /// <summary>유튜브 주소 → 영상 제목 (최근 재생 목록에 보여 줄 이름)</summary>
    public Dictionary<string, string> OnlineTitles { get; set; } = new();

    // --- 화면 ---
    /// <summary>세로 영상이면 창을 세로로, 가로 영상이면 가로로 맞춘다.</summary>
    public bool FitWindowToVideo { get; set; } = true;

    /// <summary>최근 재생 기록을 남길지. 기본은 남기지 않음(설정에서 켤 수 있다).</summary>
    public bool SaveRecent { get; set; } = false;

    // --- 미니 브라우저 ---
    /// <summary>오른쪽 URL 리스트 (주소와 페이지 제목).</summary>
    public List<BrowserUrl> BrowserUrls { get; set; } = new();
    /// <summary>미니 브라우저 창을 다른 창보다 항상 위에 둔다.</summary>
    public bool BrowserTopmost { get; set; } = true;
    /// <summary>팝업 · 추적 차단.</summary>
    public bool BrowserShield { get; set; } = true;
    /// <summary>uBlock Origin Lite 받기: 0=아직 묻지 않음, 1=받기로 함, 2=받지 않기로 함</summary>
    public int BrowserUBlockChoice { get; set; } = 0;
    /// <summary>브라우저 프로필에 등록해 둔 uBlock Origin Lite 버전 (바뀌면 다시 등록).</summary>
    public string BrowserUBlockRegistered { get; set; } = "";
    /// <summary>팝업을 허용한 사이트 (예: naver.com). 이 사이트에서 여는 팝업은 막지 않고 팝업 창으로 연다.</summary>
    public List<string> BrowserPopupSites { get; set; } = new();
    /// <summary>시크릿 모드(방문 기록 · 쿠키를 남기지 않음). 기본은 꺼짐, 마지막에 고른 대로 다음에도 연다.</summary>
    public bool BrowserPrivate { get; set; } = false;
    public bool BrowserShowList { get; set; } = true;
    public string BrowserLastUrl { get; set; } = "";
    /// <summary>창 위치 · 크기 (X, Y, 폭, 높이). 비어 있으면 화면 오른쪽 아래.</summary>
    public int[] BrowserBounds { get; set; } = Array.Empty<int>();

    // --- 저장 ---
    public string ScreenshotFolder { get; set; } = "";
    public List<string> Recent { get; set; } = new();
    /// <summary>파일 경로 -> 마지막 재생 위치(ms)</summary>
    public Dictionary<string, long> ResumePositions { get; set; } = new();

    /// <summary>
    /// 이어보기로 기억하는 가장 이른 위치. 예전엔 5초였는데, 잠깐 틀어 봤다 넘긴 영상(7 · 9 · 13초 …)이
    /// 다음에 열 때 0:07 처럼 중간부터 시작해 '처음부터 안 나오는' 버그처럼 보였다 → 30초 넘게 본 것만.
    /// </summary>
    public const long MinResumeMs = 30_000;

    /// <summary>
    /// 프로그램(플레이어)을 여러 개 띄울 수 있게 한다. 기본은 끔: 이미 떠 있으면 새로 연 파일 · 링크를 그 플레이어에서 연다.
    /// </summary>
    public bool AllowMultipleInstances { get; set; } = false;

    // --- 종료 ---
    /// <summary>끝낼 때 플레이리스트를 저장해 다음 실행 때 그대로 보여 준다. 기본은 저장하지 않음.</summary>
    public bool KeepPlaylist { get; set; } = false;
    /// <summary>끝낼 때 미니 브라우저의 URL 리스트를 저장해 다음 실행 때 그대로 보여 준다. 기본은 저장하지 않음.</summary>
    public bool KeepUrlList { get; set; } = false;
    /// <summary>끝낼 때 미니 브라우저 기록(쿠키 · 방문 기록 · 캐시 · 사이트 저장 정보 · 로그인 상태)을 지운다. 기본은 지우지 않음(로그인 유지).</summary>
    public bool BrowserClearOnExit { get; set; } = false;
    /// <summary>끝낼 때 웹 엔진이 파일을 쥐고 있어 못 지웠으면 true → 다음 시작 때 브라우저를 열기 전에 지운다.</summary>
    public bool BrowserClearPending { get; set; } = false;
    public List<SavedPlayItem> SavedPlaylist { get; set; } = new();
    /// <summary>저장할 때 재생 중이던 줄 (없으면 -1).</summary>
    public int SavedPlaylistIndex { get; set; } = -1;

    // --- 업데이트 ---
    public bool AutoCheckUpdates { get; set; } = true;
    public string SkippedVersion { get; set; } = "";

    /// <summary>
    /// 개발 빌드(Debug 이거나 버전에 -dev 가 붙은 것)는 설치본과 설정을 나눠 쓴다 — 개발 중 시험이 설치본 설정을 바꾸지 않게.
    /// 설정 · 기록(trace.log · error.log)은 %APPDATA%\VidPlay-Dev, 미니 브라우저 프로필은 %LOCALAPPDATA%\VidPlay-Dev.
    /// </summary>
    public static bool IsDevBuild =>
#if DEBUG
        true;
#else
        AppVersion.IsDev;
#endif
    public static string FolderName => IsDevBuild ? "VidPlay-Dev" : "VidPlay";
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);
    public static string LocalDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    public static string FilePath => Path.Combine(Dir, "settings.json");
    private static string InstalledFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VidPlay", "settings.json");

    public string EffectiveScreenshotFolder =>
        string.IsNullOrWhiteSpace(ScreenshotFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "VidPlay")
            : ScreenshotFolder;

    public static AppSettings Load()
    {
        try
        {
            // 개발 빌드를 처음 켤 때: 설치본 설정을 한 번 복사해 와 같은 설정으로 시작한다 (그 뒤로는 따로)
            if (IsDevBuild && !File.Exists(FilePath) && File.Exists(InstalledFilePath))
            {
                try { Directory.CreateDirectory(Dir); File.Copy(InstalledFilePath, FilePath); } catch { }
            }
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
                // 기록 안 함이면 예전 파일에 남은 목록도 쓰지 않는다.
                if (!s.SaveRecent) { s.Recent.Clear(); s.OnlineTitles.Clear(); }
                // 종료 시 저장하지 않기로 했으면 예전 파일에 남은 리스트도 쓰지 않는다.
                if (!s.KeepUrlList) { s.BrowserUrls.Clear(); s.BrowserLastUrl = ""; }
                if (!s.KeepPlaylist) { s.SavedPlaylist.Clear(); s.SavedPlaylistIndex = -1; }
                // 예전 규칙(5초)으로 남은 짧은 이어보기 위치는 지운다 (0:07 부터 시작하던 원인)
                foreach (var k in s.ResumePositions.Where(p => p.Value < MinResumeMs).Select(p => p.Key).ToList()) s.ResumePositions.Remove(k);
                return s;
            }
        }
        catch { /* 손상된 설정은 기본값으로 */ }
        return new();
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // 임시 파일에 다 쓴 뒤 한 번에 바꿔 끼운다 — 쓰는 도중 꺼져도 설정 파일이 반쯤 쓰인 채로 남지 않는다.
            // 임시 파일 이름은 프로그램마다 달리 해(여러 개 실행 · 개발판과 설치판) 동시에 저장해도 서로 막지 않게 하고,
            // 다른 프로그램이 마침 바꿔 끼우는 중이면 잠깐 뒤 한 번 더 해 본다.
            var json = JsonSerializer.Serialize(this, JsonOpts);
            var tmp = $"{FilePath}.{Environment.ProcessId}.tmp";
            try
            {
                File.WriteAllText(tmp, json);
                for (int i = 0; ; i++)
                {
                    try { File.Move(tmp, FilePath, overwrite: true); break; }
                    catch (IOException) when (i < 3) { Thread.Sleep(50); }
                }
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
        catch { /* 저장 실패는 무시 */ }
    }

    public void AddRecent(string path)
    {
        if (!SaveRecent) return;
        Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > 12) Recent.RemoveRange(12, Recent.Count - 12);
        foreach (var k in OnlineTitles.Keys.Where(k => !Recent.Contains(k)).ToList()) OnlineTitles.Remove(k);
    }

    public void SetResume(string path, long ms)
    {
        ResumePositions[path] = ms;
        if (ResumePositions.Count > 300)
            foreach (var k in ResumePositions.Keys.Take(ResumePositions.Count - 300).ToList()) ResumePositions.Remove(k);
    }
}

/// <summary>미니 브라우저 URL 리스트의 한 항목.</summary>
/// <summary>저장해 둔 플레이리스트의 한 줄 (파일 경로 또는 유튜브 주소).</summary>
public sealed class SavedPlayItem
{
    public string Path { get; set; } = "";
    public string? Title { get; set; }
    public string? Author { get; set; }
}

public sealed class BrowserUrl
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
}
