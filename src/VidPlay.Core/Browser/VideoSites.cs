using System.Text.Json;
using System.Text.RegularExpressions;
using VidPlay.Core.Online;

namespace VidPlay.Core.Browser;

/// <summary>링크가 어떤 동영상인지.</summary>
public enum VideoLinkKind
{
    /// <summary>동영상 링크가 아니다 (브라우저가 그대로 연다).</summary>
    NotVideo,
    /// <summary>유튜브 동영상 (협찬 구간 · 더빙 · 자막 등 유튜브 기능까지).</summary>
    YouTube,
    /// <summary>다른 동영상 사이트나 동영상 파일 주소 (yt-dlp 로 기본 재생. 사이트가 막으면 '지원하지 않는 형식').</summary>
    OtherSite,
}

/// <summary>
/// 링크 주소로 동영상인지, 어느 사이트인지 가른다.
/// 같은 규칙(<see cref="Rules"/>)을 미니 브라우저의 페이지 스크립트에도 넘겨 쓴다 — 정규식은 .NET 과 자바스크립트 양쪽에서 같은 뜻인 것만 쓴다.
/// </summary>
public static class VideoSites
{
    /// <summary>(사이트 이름, 호스트 정규식, 경로+쿼리 정규식). 대소문자는 가리지 않는다.</summary>
    public static readonly IReadOnlyList<(string Site, string Host, string Path)> Rules = new[]
    {
        ("비메오", @"^(www\.)?vimeo\.com$", @"^/\d+"),
        ("비메오", @"^player\.vimeo\.com$", @"^/video/\d+"),
        ("네이버TV", @"^(m\.)?tv\.naver\.com$", @"^/(v|l)/\d+"),
        ("치지직", @"^chzzk\.naver\.com$", @"^/(video/\d+|live/[^/?]+)"),
        ("카카오TV", @"^(m\.)?tv\.kakao\.com$", @"/(v|cliplink|livelink)/\d+"),
        ("틱톡", @"(^|\.)tiktok\.com$", @"^/@[^/]+/video/\d+"),
        ("틱톡", @"^vm\.tiktok\.com$", @"^/[A-Za-z0-9]+"),
        ("인스타그램", @"(^|\.)instagram\.com$", @"^/(reel|reels|tv)/[A-Za-z0-9_-]+"),
        ("페이스북", @"(^|\.)facebook\.com$", @"^/(reel/\d+|watch/?\?(.*&)?v=\d+|[^/?]+/videos/\d+)"),
        ("페이스북", @"^fb\.watch$", @"^/[A-Za-z0-9_-]+"),
        ("트위치", @"(^|\.)twitch\.tv$", @"^/(videos/\d+|[^/?]+/clip/[^/?]+)"),
        ("트위치", @"^clips\.twitch\.tv$", @"^/[^/?]+"),
        ("데일리모션", @"(^|\.)dailymotion\.com$", @"^/video/[A-Za-z0-9]+"),
        ("데일리모션", @"^dai\.ly$", @"^/[A-Za-z0-9]+"),
        ("빌리빌리", @"(^|\.)bilibili\.com$", @"^/video/[A-Za-z0-9]+"),
        ("SOOP(아프리카TV)", @"^vod\.(sooplive\.co\.kr|afreecatv\.com)$", @"^/player/\d+"),
        ("SOOP(아프리카TV)", @"^play\.(sooplive\.co\.kr|afreecatv\.com)$", @"^/[^/?]+/\d+"),
        ("동영상 파일", @".", @"^/[^?]*\.(mp4|m4v|webm|mkv|mov|avi|wmv|flv|m3u8)(\?|$)"),
    };

    private static readonly (string Site, Regex Host, Regex Path)[] Compiled = Rules
        .Select(r => (r.Site,
            new Regex(r.Host, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new Regex(r.Path, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
        .ToArray();

    /// <summary>주소를 가른다. 동영상이면 <paramref name="site"/> 에 사이트 이름(유튜브 · 비메오 …)을 준다.</summary>
    public static VideoLinkKind Classify(string? url, out string site)
    {
        site = "";
        if (string.IsNullOrWhiteSpace(url)) return VideoLinkKind.NotVideo;
        if (YouTubeLink.TryGetVideoId(url, out _)) { site = "유튜브"; return VideoLinkKind.YouTube; }
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)
            || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return VideoLinkKind.NotVideo;
        var host = u.Host.ToLowerInvariant();
        var pathQuery = u.AbsolutePath + u.Query;
        foreach (var (s, h, p) in Compiled)
            if (h.IsMatch(host) && p.IsMatch(pathQuery)) { site = s; return VideoLinkKind.OtherSite; }
        return VideoLinkKind.NotVideo;
    }

    /// <summary>플레이리스트 · 최근 재생에 저장된 경로가 온라인 동영상 주소인지 (유튜브 + 다른 동영상 사이트).</summary>
    public static bool IsOnlineUrl(string? path) =>
        path != null && path.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Classify(path, out _) != VideoLinkKind.NotVideo;

    /// <summary>사이트 이름 (동영상이 아니면 빈 글).</summary>
    public static string SiteName(string? url) { Classify(url, out var s); return s; }

    private static readonly Regex VimeoPage = new(@"^https?://(?:www\.)?vimeo\.com/(\d+)(?:/([0-9a-f]+))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// yt-dlp 에 넘길 주소. 유튜브는 표준 주소로, 비메오 페이지 주소는 로그인 없이 열리는 재생기 주소
    /// (player.vimeo.com/video/번호)로 바꾼다. 나머지는 그대로.
    /// </summary>
    public static string PlayUrl(string url)
    {
        var s = url.Trim();
        if (YouTubeLink.TryGetVideoId(s, out var id)) return YouTubeLink.WatchUrl(id);
        var m = VimeoPage.Match(s);
        if (m.Success)
            return "https://player.vimeo.com/video/" + m.Groups[1].Value + (m.Groups[2].Success ? "?h=" + m.Groups[2].Value : "");
        return s;
    }

    /// <summary>같은 영상인지 비교할 때 쓰는 값 (유튜브는 영상 ID, 나머지는 재생 주소에서 # 뒤를 뺀 것).</summary>
    public static string Key(string url)
    {
        if (YouTubeLink.TryGetVideoId(url, out var id)) return "yt:" + id;
        var p = PlayUrl(url);
        int hash = p.IndexOf('#');
        return (hash >= 0 ? p[..hash] : p).TrimEnd('/').ToLowerInvariant();
    }

    // 글 안의 주소 후보: http(s)://… 또는 www.… 또는 스킴 없는 유튜브 주소
    private static readonly Regex UrlInText = new(@"(?:https?://|www\.|(?:m\.)?youtube\.com/|youtu\.be/)[^\s""'<>]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// 글(붙여넣은 글, 끌어놓은 글) 안의 동영상 주소를 나온 순서대로 모두 찾는다. 같은 영상은 한 번만.
    /// 유튜브는 표준 주소로 돌려준다.
    /// </summary>
    public static IReadOnlyList<string> FindAll(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in UrlInText.Matches(text))
        {
            var u = m.Value.TrimEnd('.', ',', ')', ']', ';');
            if (!u.Contains("://")) u = "https://" + u;
            var kind = Classify(u, out _);
            if (kind == VideoLinkKind.NotVideo || !seen.Add(Key(u))) continue;
            result.Add(kind == VideoLinkKind.YouTube ? PlayUrl(u) : u);
        }
        return result;
    }

    /// <summary>페이지 스크립트에 넣을 규칙 (JSON 배열: [사이트, 호스트, 경로] …).</summary>
    public static string RulesJson() =>
        JsonSerializer.Serialize(Rules.Select(r => new[] { r.Site, r.Host, r.Path }));
}
