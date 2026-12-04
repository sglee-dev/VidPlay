using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using VidPlay.Core.Subtitles;

namespace VidPlay.Core.Browser;

/// <summary>URL 리스트에 보여 줄 페이지 제목(&lt;title&gt;)을 받아 온다.</summary>
public static class PageTitle
{
    /// <summary>제목을 찾으려고 읽는 최대 크기 (보통 앞부분에 있지만 유튜브 채널은 1MB 가까이 뒤에 있다).</summary>
    public const int MaxBytes = 3 * 1024 * 1024;

    private static readonly Regex TitleTag = new(@"<title\b[^>]*>(.*?)</title\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex MetaTag = new(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Attr = new(@"([a-z:_-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Charset = new(@"charset\s*=\s*[""']?([a-z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// HTML 에서 제목을 꺼낸다: &lt;title&gt; 이 먼저, 없으면 og:title / twitter:title.
    /// &amp;amp; 같은 표기를 풀고 줄바꿈 · 여러 칸 공백은 한 칸으로. 없으면 null.
    /// </summary>
    public static string? Parse(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        // <svg><title> 처럼 본문 속 제목을 잡지 않도록 <body> 앞부분을 먼저 본다
        var bodyAt = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        var head = bodyAt > 0 ? html[..bodyAt] : html;
        var t = FromTitleOrMeta(head);
        // 일부 사이트(예: 유튜브 채널)는 제목 태그를 <body> 뒤에 둔다 → 문서 전체에서 meta 를 먼저, 그다음 <title>
        if (string.IsNullOrEmpty(t) && bodyAt > 0)
            t = FromMeta(html) ?? (TitleTag.Match(html) is { Success: true } m2 ? Clean(m2.Groups[1].Value) : null);
        return string.IsNullOrEmpty(t) ? null : t;
    }

    private static string? FromTitleOrMeta(string head)
    {
        var m = TitleTag.Match(head);
        var t = m.Success ? Clean(m.Groups[1].Value) : null;
        return !string.IsNullOrEmpty(t) ? t : FromMeta(head);
    }

    private static string? FromMeta(string head)
    {
        foreach (Match meta in MetaTag.Matches(head))
        {
            string? key = null, content = null;
            foreach (Match a in Attr.Matches(meta.Value))
            {
                var name = a.Groups[1].Value.ToLowerInvariant();
                var val = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value;
                if (name is "property" or "name") key = val.ToLowerInvariant();
                else if (name == "content") content = val;
            }
            if (key is "og:title" or "twitter:title" && Clean(content) is { Length: > 0 } c) return c;
        }
        return null;
    }

    private static string? Clean(string? s)
    {
        if (s == null) return null;
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 300 ? s[..300] : s;
    }

    /// <summary>받아 온 바이트를 글로 바꾼다: 응답 머리글의 charset → &lt;meta charset&gt; → UTF-8 / CP949 판별.</summary>
    public static string Decode(byte[] bytes, string? headerCharset)
    {
        var enc = TryEncoding(headerCharset);
        if (enc == null)
        {
            var probe = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
            var m = Charset.Match(probe);
            if (m.Success) enc = TryEncoding(m.Groups[1].Value);
        }
        return enc != null ? enc.GetString(bytes) : SubtitleParser.ReadText(bytes);
    }

    private static Encoding? TryEncoding(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        _ = typeof(SubtitleParser).TypeHandle;   // CP949 등록(정적 생성자)
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(name.Trim().Trim('"', '\'')); }
        catch { return null; }
    }

    /// <summary>받아 온 결과: 제목(없으면 null)과 HTTP 상태 코드(연결 실패는 0, 도메인이 없으면 <see cref="NoHost"/>).</summary>
    public sealed record Info(string? Title, int Status)
    {
        /// <summary>
        /// 페이지가 없다: 404 · 410, 또는 응답은 정상인데 제목이 '404 · Page Not Found · 페이지를 찾을 수 없습니다' 같은 안내 페이지.
        /// (도메인이 없는 경우는 인터넷이 끊겨도 같은 오류가 나므로 따로 <see cref="IsNoHost"/> — 다른 주소가 연결될 때만 없는 것으로 본다)
        /// </summary>
        public bool IsGone => Status is 404 or 410 || (Status is >= 200 and < 300 && LooksNotFound(Title));

        /// <summary>도메인(사이트 주소)을 찾을 수 없다.</summary>
        public bool IsNoHost => Status == NoHost;

        /// <summary>서버에서 응답을 받았다 (상태 코드가 무엇이든). 인터넷이 연결돼 있다는 뜻.</summary>
        public bool Responded => Status > 0;
    }

    /// <summary>도메인을 찾을 수 없을 때의 상태 값.</summary>
    public const int NoHost = -1;

    private static readonly Regex NotFoundTitle = new(
        @"^\s*(404\b|error\s*404|http\s*404|page\s+not\s+found|not\s+found\s*$|file\s+not\s+found|페이지를\s*찾을\s*수\s*없|요청하신\s*페이지를\s*찾을\s*수\s*없|존재하지\s*않는\s*페이지|없는\s*페이지)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>제목이 '페이지 없음' 안내인지 (404 · Page Not Found · 페이지를 찾을 수 없습니다 …).</summary>
    public static bool LooksNotFound(string? title) => !string.IsNullOrWhiteSpace(title) && NotFoundTitle.IsMatch(title);

    public static async Task<string?> FetchAsync(HttpClient http, string url, CancellationToken ct = default) =>
        (await FetchInfoAsync(http, url, ct).ConfigureAwait(false)).Title;

    /// <summary>페이지를 받아 제목과 상태 코드를 돌려준다.</summary>

    public static async Task<Info> FetchInfoAsync(HttpClient http, string url, CancellationToken ct = default)
    {
        if (!BrowserAddress.IsWebUrl(url)) return new(null, 0);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml;q=0.9,*/*;q=0.5");
            req.Headers.TryAddWithoutValidation("Accept-Language", "ko-KR,ko;q=0.9,en;q=0.7");
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            int status = (int)res.StatusCode;
            if (!res.IsSuccessStatusCode) return new(null, status);
            var type = res.Content.Headers.ContentType?.MediaType;
            if (type != null && !type.Contains("html", StringComparison.OrdinalIgnoreCase)) return new(null, status);

            await using var s = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[16384];
            int n;
            while (ms.Length < MaxBytes && (n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                // 제목 닫는 태그가 들어왔으면 더 받지 않는다 (방금 받은 조각 + 앞 조각 끝 16바이트만 살핀다)
                int from = (int)Math.Max(0, ms.Length - 16);
                ms.Write(buf, 0, n);
                if (Encoding.ASCII.GetString(ms.GetBuffer(), from, (int)ms.Length - from).Contains("</title", StringComparison.OrdinalIgnoreCase)) break;
            }
            var title = Parse(Decode(ms.ToArray(), res.Content.Headers.ContentType?.CharSet));
            // 유튜브는 og:title(채널 · 영상 이름)이 없을 때 "이름 - YouTube" 가 온다 → 이름만
            if (title != null && title.EndsWith(" - YouTube", StringComparison.Ordinal) && title.Length > 10
                && new Uri(url).Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) title = title[..^10];
            return new(title, status);
        }
        catch (Exception ex) when (IsHostNotFound(ex)) { return new(null, NoHost); }
        catch { return new(null, 0); }
    }

    private static bool IsHostNotFound(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.HostNotFound or System.Net.Sockets.SocketError.NoData })
                return true;
        return false;
    }
}
