using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using VidPlay.Core.Browser;

namespace VidPlay.Core.Online;

/// <summary>플레이리스트 파일에서 읽은 동영상 링크 (표준 유튜브 주소 + 제목 · 채널).</summary>
public sealed record VideoLink(string Url, string Title, string Author = "");

/// <summary>동영상이 살아 있는지 확인한 결과.</summary>
public enum VideoState { Alive, Gone, Unknown, /** 유튜브가 요청이 너무 많다(429)고 막음 → 더 묻지 말고 멈춘다 */ Throttled }

/// <summary>
/// 플레이리스트용: 파일 · 글에서 <b>유튜브 동영상 링크만</b> 꺼내고(채널 · 재생목록 · 일반 사이트 주소는 뺌),
/// 동영상이 아직 있는지 확인하고, 파일로 저장 · 불러온다.
/// </summary>
public static class VideoLinks
{
    /// <summary>글에서 동영상 링크만 (youtu.be · shorts · 주소창 형식 모두 표준 watch 주소로). 같은 영상은 한 번만.</summary>
    public static List<VideoLink> FromText(string? text) =>
        YouTubeLink.FindAll(text).Select(u => new VideoLink(u, "")).ToList();

    /// <summary>
    /// 파일 · 폴더에서 동영상 링크만 꺼낸다. 엑셀 · CSV · JSON · 즐겨찾기 HTML · 텍스트는 제목까지.
    /// 같은 영상(주소 모양이 달라도 영상 ID 가 같으면)은 한 번만.
    /// </summary>
    public static List<VideoLink> Load(IEnumerable<string> paths, int max = 2000)
    {
        var list = new List<VideoLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var files = UrlFileReader.ExpandFiles(paths).ToList();
        foreach (var e in UrlListFile.Load(files, max * 4))
        {
            if (!YouTubeLink.TryGetVideoId(e.Url, out var id) || !seen.Add(id)) continue;
            list.Add(new VideoLink(YouTubeLink.WatchUrl(id), e.Title));
            if (list.Count >= max) return list;
        }
        // https:// 없이 적힌 youtu.be/… · youtube.com/watch… 도 놓치지 않게 글 파일은 한 번 더 훑는다
        foreach (var f in files)
        {
            if (!IsPlainText(f)) continue;
            string text;
            try { text = Subtitles.SubtitleParser.ReadText(File.ReadAllBytes(f)); } catch { continue; }
            foreach (var u in YouTubeLink.FindAll(text))
            {
                if (!YouTubeLink.TryGetVideoId(u, out var id) || !seen.Add(id)) continue;
                list.Add(new VideoLink(u, ""));
                if (list.Count >= max) return list;
            }
        }
        return list;
    }

    private static bool IsPlainText(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".txt" or ".md" or ".csv" or ".tsv" or ".json" or ".html" or ".htm" or ".url" or ".log" or "")) return false;
        try { return new FileInfo(path).Length <= UrlFileReader.MaxBytes; } catch { return false; }
    }

    /// <summary>플레이리스트 파일로 읽을 만한 파일인지 (영상 · 음악 · 자막 파일이 아닌 목록 파일).</summary>
    public static bool IsListFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md" or ".csv" or ".tsv" or ".json" or ".html" or ".htm"
            or ".url" or ".xlsx" or ".xls" or ".docx" or ".doc" or ".pptx" or ".ppt" or ".pdf" or ".log" or ".webloc";

    /// <summary>저장: 텍스트 · 엑셀 · 즐겨찾기 HTML · CSV · JSON (URL 리스트와 같은 형식, 동영상 링크만).</summary>
    public static void Save(string path, IEnumerable<VideoLink> items)
    {
        var entries = items.Where(i => YouTubeLink.IsYouTubeUrl(i.Url))
            .Select(i => new UrlEntry(i.Url, i.Title)).ToList();
        UrlListFile.Save(path, entries);
    }

    // ------------------------------------------------------------------ 살아 있는지 확인

    /// <summary>
    /// 동영상이 아직 볼 수 있는지 확인한다.
    /// 1) 유튜브 oEmbed: 200 이면 있음(제목 · 채널도 얻음), 404 · 400 이면 없음.
    /// 2) 401 · 403(퍼가기 금지 · 비공개 등)은 영상 페이지의 재생 가능 상태(playabilityStatus)로 판단한다.
    /// 연결 실패는 Unknown (없어졌다고 단정하지 않는다).
    /// </summary>
    public static async Task<(VideoState State, string? Title, string? Author)> CheckAsync(HttpClient http, string url, CancellationToken ct = default)
    {
        if (!YouTubeLink.TryGetVideoId(url, out var id)) return (VideoState.Gone, null, null);
        var watch = YouTubeLink.WatchUrl(id);
        try
        {
            using var res = await http.GetAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(watch), ct).ConfigureAwait(false);
            int code = (int)res.StatusCode;
            if (res.IsSuccessStatusCode)
            {
                var (t, a) = ParseOEmbed(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                return (VideoState.Alive, t, a);
            }
            if (code == 429) return (VideoState.Throttled, null, null);
            if (code is 404 or 400 or 410) return (VideoState.Gone, null, null);
            if (code is not (401 or 403)) return (VideoState.Unknown, null, null);
        }
        catch { return (VideoState.Unknown, null, null); }

        // 퍼가기 금지 · 비공개 · 연령 제한 등: 영상 페이지를 보고 판단
        try { await PageGate.WaitAsync(ct).ConfigureAwait(false); }
        catch { return (VideoState.Unknown, null, null); }
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, watch);
            req.Headers.TryAddWithoutValidation("Accept-Language", "ko-KR,ko;q=0.9,en;q=0.7");
            using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return ((int)res.StatusCode switch { 404 or 410 => VideoState.Gone, 429 => VideoState.Throttled, _ => VideoState.Unknown }, null, null);
            var html = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var st = ParsePlayability(html);
            var title = PageTitle.Parse(html);
            if (title != null && title.EndsWith(" - YouTube", StringComparison.Ordinal)) title = title[..^10];
            return (st, st == VideoState.Alive ? title : null, null);
        }
        catch { return (VideoState.Unknown, null, null); }
        finally { PageGate.Release(); }
    }

    /// <summary>oEmbed JSON 에서 제목 · 채널 이름.</summary>
    public static (string? Title, string? Author) ParseOEmbed(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? Get(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return (Get("title"), Get("author_name"));
        }
        catch { return (null, null); }
    }

    // 페이지 안 JSON 이 따옴표를 \" 로 감싼 경우도 잡는다
    private static readonly Regex PlayStatus = new(@"\\?""playabilityStatus\\?""\s*:\s*\{\s*\\?""status\\?""\s*:\s*\\?""([A-Z_]+)", RegexOptions.CultureInvariant);

    // 영상 페이지는 무거워 유튜브가 429 로 막기 쉽다 → 동시에 2개까지만
    private static readonly SemaphoreSlim PageGate = new(2);

    /// <summary>
    /// 영상 페이지의 playabilityStatus: OK(또는 연령 확인 · 로그인 없이 볼 수 없는 연령 제한)는 있음,
    /// ERROR · UNPLAYABLE(삭제 · 계정 해지 · 비공개 · 저작권 차단)은 없음. 못 찾으면 Unknown.
    /// </summary>
    public static VideoState ParsePlayability(string html)
    {
        var m = PlayStatus.Match(html);
        if (!m.Success) return VideoState.Unknown;
        return m.Groups[1].Value switch
        {
            "OK" or "LIVE_STREAM_OFFLINE" or "CONTENT_CHECK_REQUIRED" => VideoState.Alive,
            "LOGIN_REQUIRED" => html.Contains("\"reason\":\"Private video\"") || html.Contains("비공개 동영상") ? VideoState.Gone : VideoState.Alive,
            "ERROR" or "UNPLAYABLE" => VideoState.Gone,
            _ => VideoState.Unknown,
        };
    }
}
