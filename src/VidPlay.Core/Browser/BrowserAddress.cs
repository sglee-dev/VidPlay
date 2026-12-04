using System.Text.RegularExpressions;

namespace VidPlay.Core.Browser;

/// <summary>미니 브라우저의 주소창 입력과 끌어놓기 · 붙여넣기 글에서 주소를 읽는다.</summary>
public static class BrowserAddress
{
    public const string HomeUrl = "https://www.google.com/";
    public const string SearchUrl = "https://www.google.com/search?q=";

    // 공백 없는 "이름.최상위도메인[:포트][/경로]" (예: naver.com, m.youtube.com/watch?v=1)
    private static readonly Regex BareHost = new(
        @"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}(?::\d{1,5})?(?:[/?#]\S*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex LocalHost = new(
        @"^(?:localhost|127\.0\.0\.1|\[::1\]|(?:\d{1,3}\.){3}\d{1,3})(?::\d{1,5})?(?:[/?#]\S*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// 주소창 입력을 열 주소로 바꾼다. 주소처럼 보이면 https:// 를 붙이고, 아니면 검색어로 본다.
    /// 빈 입력이나 열면 안 되는 주소(javascript:, file: 등)는 null.
    /// </summary>
    public static string? Resolve(string? input)
    {
        var s = input?.Trim();
        if (string.IsNullOrEmpty(s)) return null;

        if (s.Contains("://"))
            return IsWebUrl(s) ? new Uri(s).AbsoluteUri : null;
        if (s.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return "about:blank";
        if (s.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;

        if (!s.Contains(' '))
        {
            if (LocalHost.IsMatch(s)) return new Uri("http://" + s).AbsoluteUri;
            if (BareHost.IsMatch(s) && Uri.TryCreate("https://" + s, UriKind.Absolute, out var u)) return u.AbsoluteUri;
        }
        return SearchUrl + Uri.EscapeDataString(s);
    }

    /// <summary>http/https 절대 주소인지.</summary>
    public static bool IsWebUrl(string? s) =>
        Uri.TryCreate(s?.Trim(), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrEmpty(u.Host);

    private static readonly Regex UrlInText = new(
        @"(?:https?://|www\.)[^\s<>""'`　]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// 끌어놓은 글 · 붙여 넣은 글 · 인터넷 바로가기(.url 내용)에서 웹 주소를 모두 꺼낸다.
    /// 순서를 지키고 같은 주소는 한 번만. www. 로 시작하면 https:// 를 붙인다.
    /// </summary>
    public static List<string> ExtractUrls(string? text, int max = 500)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in UrlInText.Matches(text))
        {
            var s = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '>', '"', '\'');
            // 괄호 안에 들어간 주소의 짝 없는 닫는 괄호만 떼고, 위키 주소처럼 짝이 맞는 괄호는 둔다
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
            if (!IsWebUrl(s)) continue;
            var abs = new Uri(s).AbsoluteUri;
            if (seen.Add(abs)) result.Add(abs);
            if (result.Count >= max) break;
        }
        return result;
    }

    /// <summary>목록에 보여 줄 짧은 이름: 제목이 없으면 "호스트/경로" (www. 는 뗌).</summary>
    public static string ShortName(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
        var path = u.PathAndQuery == "/" ? "" : u.PathAndQuery;
        // 한글 주소(%EB%B9%85…)는 읽을 수 있게 풀어서 보여 준다
        try { path = Uri.UnescapeDataString(path); } catch { }
        return host + path;
    }

    /// <summary>
    /// 리스트 아랫줄에 보여 줄 주소: https:// · www. · 끝의 / 를 떼고, 길면 사이트 이름과 주소 끝을 남기고 가운데를 … 로 줄인다.
    /// 예: youtube.com/@순삭스토리-Drama, news.naver.com/main/rea…/0001234567
    /// </summary>
    public static string PrettyUrl(string url, int max = 31)
    {
        var s = ShortName(url).TrimEnd('/');
        if (Width(s) <= max || max < 8) return s;
        var cut = s.IndexOfAny(new[] { '/', '?', '#' });
        var host = cut < 0 ? s : s[..cut];
        var rest = cut < 0 ? "" : s[cut..];
        if (Width(host) >= max - 6 || rest.Length == 0) return Head(s, max - 1) + "…";
        int budget = max - Width(host) - 1;          // … 한 칸
        int endBudget = (int)Math.Ceiling(budget * 0.55);
        var tail = Tail(rest, endBudget);
        var head = Head(rest, budget - Width(tail));
        return host + head + "…" + tail;
    }

    /// <summary>화면에서 차지하는 칸 수: 한글 · 한자 · 가나 · 전각 문자는 2칸, 나머지는 1칸.</summary>
    public static int Width(string s)
    {
        int w = 0;
        foreach (var c in s) w += CharWidth(c);
        return w;
    }

    private static int CharWidth(char c) =>
        char.IsLowSurrogate(c) ? 0 :
        char.IsHighSurrogate(c) ? 2 :
        (c >= 0x1100 && c <= 0x115F) || (c >= 0x2E80 && c <= 0xA4CF) || (c >= 0xAC00 && c <= 0xD7A3)
        || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFE30 && c <= 0xFE4F) || (c >= 0xFF00 && c <= 0xFF60) || (c >= 0xFFE0 && c <= 0xFFE6) ? 2 : 1;

    // 앞에서 max 칸까지 (서로게이트 쌍은 자르지 않음)
    private static string Head(string s, int max)
    {
        int w = 0, i = 0;
        while (i < s.Length)
        {
            int len = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? 2 : 1;
            int cw = CharWidth(s[i]);
            if (w + cw > max) break;
            w += cw; i += len;
        }
        return s[..i];
    }

    // 뒤에서 max 칸까지
    private static string Tail(string s, int max)
    {
        int w = 0, i = s.Length;
        while (i > 0)
        {
            int len = char.IsLowSurrogate(s[i - 1]) && i - 2 >= 0 ? 2 : 1;
            int cw = len == 2 ? 2 : CharWidth(s[i - 1]);
            if (w + cw > max) break;
            w += cw; i -= len;
        }
        return s[i..];
    }

    /// <summary>두 주소가 같은 사이트인지 (마지막 두 마디가 같은지, 예: m.naver.com 과 news.naver.com).</summary>
    public static bool SameSite(string? a, string? b)
    {
        if (!Uri.TryCreate(a, UriKind.Absolute, out var ua) || !Uri.TryCreate(b, UriKind.Absolute, out var ub)) return false;
        return string.Equals(SiteOf(ua.Host), SiteOf(ub.Host), StringComparison.OrdinalIgnoreCase);
    }

    private static readonly HashSet<string> TwoPartSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "co.kr", "or.kr", "go.kr", "ac.kr", "ne.kr", "re.kr", "pe.kr",
        "co.uk", "org.uk", "ac.uk", "co.jp", "ne.jp", "or.jp", "com.au", "com.cn", "com.tw", "com.br",
    };

    /// <summary>호스트의 사이트 부분 (예: news.naver.com → naver.com, www.bbc.co.uk → bbc.co.uk).</summary>
    public static string SiteOf(string host)
    {
        var parts = host.TrimEnd('.').Split('.');
        if (parts.Length <= 2) return host;
        var last2 = parts[^2] + "." + parts[^1];
        return TwoPartSuffixes.Contains(last2) && parts.Length >= 3 ? parts[^3] + "." + last2 : last2;
    }
}
