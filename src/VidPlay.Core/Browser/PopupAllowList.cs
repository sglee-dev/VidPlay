namespace VidPlay.Core.Browser;

/// <summary>
/// 팝업을 허용한 사이트 목록. 사이트 단위(news.naver.com → naver.com)로 기억한다.
/// 목록 자체는 설정 파일(AppSettings.BrowserPopupSites)에 들어 있고, 여기서는 고르기 · 넣기 · 빼기만 한다.
/// </summary>
public static class PopupAllowList
{
    /// <summary>주소의 사이트 이름 (웹 주소가 아니면 null).</summary>
    public static string? SiteOfUrl(string? url) =>
        BrowserAddress.IsWebUrl(url) && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Length > 0
            ? BrowserAddress.SiteOf(u.Host).ToLowerInvariant()
            : null;

    /// <summary>이 주소(팝업을 연 페이지)의 사이트가 허용 목록에 있나.</summary>
    public static bool IsAllowed(IEnumerable<string> sites, string? pageUrl) =>
        SiteOfUrl(pageUrl) is { } s && sites.Any(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase));

    /// <summary>페이지의 사이트를 허용 목록에 넣는다. 넣은(또는 이미 있던) 사이트 이름, 웹 주소가 아니면 null.</summary>
    public static string? Allow(List<string> sites, string? pageUrl)
    {
        if (SiteOfUrl(pageUrl) is not { } s) return null;
        if (!sites.Any(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase))) sites.Add(s);
        return s;
    }

    /// <summary>페이지의 사이트를 허용 목록에서 뺀다. 뺐으면 true.</summary>
    public static bool Disallow(List<string> sites, string? pageUrl) =>
        SiteOfUrl(pageUrl) is { } s && sites.RemoveAll(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase)) > 0;
}
