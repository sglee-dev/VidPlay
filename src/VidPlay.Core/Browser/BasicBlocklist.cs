namespace VidPlay.Core.Browser;

/// <summary>
/// uBlock Origin Lite 를 쓰지 않을 때(받기를 거절했거나 받기 전)의 최소한의 차단 목록.
/// 원치 않는 새 창 · 추적 용도로 널리 알려진 도메인만 담는다. (하위 도메인 포함)
/// </summary>
public static class BasicBlocklist
{
    private static readonly HashSet<string> Domains = new(StringComparer.OrdinalIgnoreCase)
    {
        // 원치 않는 새 창을 띄우는 네트워크 · 서버
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com",
        "amazon-adsystem.com", "adnxs.com", "adsrvr.org", "criteo.com", "criteo.net", "rubiconproject.com",
        "pubmatic.com", "openx.net", "casalemedia.com", "taboola.com", "outbrain.com", "smartadserver.com",
        "yieldmo.com", "media.net", "33across.com", "sharethrough.com", "teads.tv", "adform.net",
        "advertising.com", "zedo.com", "revcontent.com", "mgid.com", "adsterra.com", "adcash.com",
        "exoclick.com", "juicyads.com", "trafficjunky.net", "trafficstars.com", "admaven.com", "hilltopads.net",
        "realsrv.com", "a-ads.com", "bidvertiser.com", "infolinks.com", "kakaoadfit.com", "adfit.kakao.com",
        "dable.io", "mobon.net", "widerplanet.com", "tenping.kr", "acrosspf.com", "targetpush.co.kr",
        // 팝업 · 팝언더 · 리디렉트
        "popads.net", "popcash.net", "propellerads.com", "onclickads.net", "onclkds.com", "clickadu.com",
        "popmyads.com", "adskeeper.com", "richpush.co", "pushame.com", "pushnami.com", "evadav.com",
        "galaksion.com", "monetag.com", "ad-maven.com", "clickaine.com",
        // 추적 · 분석
        "google-analytics.com", "googletagmanager.com", "googletagservices.com", "scorecardresearch.com",
        "quantserve.com", "hotjar.com", "mixpanel.com", "segment.io", "connect.facebook.net",
        "facebook.com/tr", "analytics.tiktok.com", "bat.bing.com", "clarity.ms", "moatads.com",
        "doubleverify.com", "adsafeprotected.com", "branch.io", "appsflyer.com", "adjust.com",
    };

    /// <summary>요청 주소가 차단 목록의 도메인(또는 그 하위 도메인)인지.</summary>
    public static bool IsBlocked(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        var host = u.Host.TrimEnd('.');
        var path = u.AbsolutePath.TrimEnd('/');
        // ads.example.doubleclick.net → example.doubleclick.net → doubleclick.net → net
        // ("facebook.com/tr" 처럼 경로까지 정한 항목도 같은 방식으로)
        for (var h = host; h.Length > 0; )
        {
            if (Domains.Contains(h) || (path.Length > 0 && Domains.Contains(h + path))) return true;
            int dot = h.IndexOf('.');
            if (dot < 0) break;
            h = h[(dot + 1)..];
        }
        return false;
    }

    public static int Count => Domains.Count;
}
