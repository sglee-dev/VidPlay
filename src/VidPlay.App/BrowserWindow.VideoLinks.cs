using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using VidPlay.Core.Browser;
using VidPlay.Core.Online;

namespace VidPlay.App;

/// <summary>
/// 미니 브라우저에서 동영상 링크를 누르면 브라우저에서 틀지 않고 영상플레이어의 플레이리스트에 넣어 바로 재생한다.
/// - 페이지 안 링크 클릭: 문서가 만들어질 때 넣는 스크립트가 클릭을 먼저 받아 막고 주소만 알려 준다
///   (유튜브 등 페이지를 새로 읽지 않고 주소만 바꾸는 사이트도 잡힌다).
/// - 주소창 · URL 리스트 · 다른 사이트에서 넘어오는 이동: NavigationStarting 에서 막는다.
/// - 그래도 페이지가 동영상 주소로 바뀌면(키보드 등): 영상을 멈추고 뒤로 간 다음 플레이어로 보낸다.
/// - 다른 동영상 사이트 · 동영상 파일 주소도 영상플레이어로 보낸다 (사이트가 막아 못 열면 영상플레이어가 '지원하지 않는 형식입니다' 창).
/// </summary>
public partial class BrowserWindow
{
    private Action<string>? _playVideo;
    // 페이지의 다른 스크립트가 흉내 내 보낸 메시지는 받지 않는다 (우리 스크립트만 아는 값)
    private readonly string _msgToken = Guid.NewGuid().ToString("N");
    private string _lastSentId = "";
    private DateTime _lastSentAt;

    /// <summary>동영상 링크를 영상플레이어로 보낼 곳 (본창이 정한다).</summary>
    public void SetVideoHandler(Action<string> playVideo) => _playVideo = playVideo;

    /// <summary>동영상 링크인지 (재생할 수 있든 없든). 브라우저에서 열지 않는다.</summary>
    private static bool IsVideoUrl(string? url) => VideoSites.Classify(url, out _) != VideoLinkKind.NotVideo;

    private string VideoClickScript() => """
        (() => {
          const token = "__TOKEN__";
          // 페이지 안 작은 창(iframe)의 메시지는 받지 않으므로 맨 바깥 페이지에서만 가로챈다
          // (iframe 속 동영상 링크는 보통 새 창으로 열려 NewWindowRequested 에서 잡힌다)
          if (window !== window.top) return;
          const wv = window.chrome && window.chrome.webview;
          if (!wv) return;
          const ytId = /^[A-Za-z0-9_-]{11}$/;
          const post = wv.postMessage.bind(wv);
          const rules = (__RULES__).map(r => [new RegExp(r[1], 'i'), new RegExp(r[2], 'i')]);
          const isVideo = (u) => {
            try {
              const x = new URL(u, location.href);
              if (x.protocol !== 'http:' && x.protocol !== 'https:') return false;
              const h = x.hostname.toLowerCase();
              const p = x.pathname.split('/').filter(Boolean);
              // 유튜브는 영상 ID(11자)까지 맞아야 동영상 (앱 쪽 YouTubeLink 와 같은 기준)
              if (h === 'youtu.be') return ytId.test(p[0] || '');
              if (h === 'youtube.com' || h.endsWith('.youtube.com')) {
                if (p[0] === 'watch') return ytId.test(x.searchParams.get('v') || '');
                return p.length >= 2 && ['shorts', 'live'].includes(p[0]) && ytId.test(p[1]);
              }
              const pq = x.pathname + x.search;
              return rules.some(r => r[0].test(h) && r[1].test(pq));
            } catch (e) { }
            return false;
          };
          const onClick = (e) => {
            if (!e.isTrusted || e.defaultPrevented) return;
            if (e.type === 'click' && e.button !== 0) return;
            if (e.type === 'auxclick' && e.button !== 1) return;
            const a = e.composedPath ? e.composedPath().find(n => n && n.tagName === 'A' && n.href) : e.target.closest && e.target.closest('a[href]');
            if (!a || !isVideo(a.href)) return;
            e.preventDefault();
            e.stopImmediatePropagation();
            post({ t: token, kind: 'video', url: new URL(a.href, location.href).href });
          };
          window.addEventListener('click', onClick, true);
          window.addEventListener('auxclick', onClick, true);
        })();
        """.Replace("__TOKEN__", _msgToken).Replace("__RULES__", VideoSites.RulesJson());

    /// <summary>WebView2 준비 때 부른다: 클릭 가로채기 스크립트와 메시지 받기.</summary>
    private async Task HookVideoLinksAsync(CoreWebView2 core)
    {
        core.Settings.IsWebMessageEnabled = true;
        core.WebMessageReceived += OnWebMessage;
        await core.AddScriptToExecuteOnDocumentCreatedAsync(VideoClickScript());
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object
                || !r.TryGetProperty("t", out var t) || t.GetString() != _msgToken
                || !r.TryGetProperty("kind", out var k) || k.GetString() != "video"
                || !r.TryGetProperty("url", out var u)) return;
            var url = u.GetString();
            // 페이지 스크립트는 막았는데 앱 기준으로는 동영상이 아니면: 원래대로 그 주소를 연다 (클릭이 사라지지 않게)
            if (!IsVideoUrl(url)) { if (BrowserAddress.IsWebUrl(url)) _core?.Navigate(url); return; }
            HandleVideoLink(url);
        }
        catch { /* 모르는 메시지는 무시 */ }
    }

    /// <summary>이동하려는 주소가 동영상이면 막고 플레이어로 보낸다(재생하지 못하는 것이면 안내 창). 막았으면 true.</summary>
    private bool DivertVideoNavigation(string? uri)
    {
        if (!IsVideoUrl(uri)) return false;
        HandleVideoLink(uri);
        return true;
    }

    /// <summary>
    /// 동영상 링크(유튜브 · 다른 동영상 사이트 · 동영상 파일 주소): 영상플레이어로 보내 재생한다.
    /// 사이트가 막아 재생하지 못하면 영상플레이어가 '지원하지 않는 형식입니다' 창을 띄운다.
    /// </summary>
    private void HandleVideoLink(string? url)
    {
        // 주소창에 친 동영상 주소는 열지 않았으므로 주소창은 지금 페이지 주소로 되돌린다
        AddressBox.Text = DisplayAddress(_core?.Source);
        if (IsVideoUrl(url)) SendToPlayer(url);
    }

    /// <summary>페이지가 (스크립트로) 동영상 주소로 바뀐 경우: 페이지 속 영상을 멈추고 이전 페이지로 돌아간 뒤 플레이어로 보낸다.</summary>
    private async void DivertIfVideoPage()
    {
        try
        {
            var src = _core?.Source;
            if (_core == null || !IsVideoUrl(src)) return;
            try { await _core.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(m=>{try{m.pause();m.muted=true}catch(e){}})"); } catch { }
            if (_core == null) return;   // 기다리는 사이 창이 닫혔으면 그만
            if (_core.CanGoBack) _core.GoBack();
            else _core.Navigate(BrowserAddress.HomeUrl);
            HandleVideoLink(src);
        }
        catch (Exception ex) { Program.Log("[browser] divert " + ex.Message); }
    }

    private void SendToPlayer(string? url)
    {
        if (_playVideo == null || string.IsNullOrWhiteSpace(url) || !IsVideoUrl(url)) return;
        var key = VideoSites.Key(url);
        // 같은 링크가 한 번 누름에 여러 번 들어오는 것(클릭 + 주소 바뀜)은 한 번만
        if (key == _lastSentId && DateTime.UtcNow - _lastSentAt < TimeSpan.FromSeconds(2)) return;
        _lastSentId = key;
        _lastSentAt = DateTime.UtcNow;
        System.Diagnostics.Trace.WriteLine("[browser] video link -> player: " + VideoSites.SiteName(url));
        // 유튜브는 표준 주소로, 다른 사이트는 누른 주소 그대로 (재생 주소로 바꾸는 것은 영상플레이어가 한다)
        _playVideo(YouTubeLink.TryGetVideoId(url, out var id) ? YouTubeLink.WatchUrl(id) : url!.Trim());
        ShowInfo("play-circle", "영상플레이어의 플레이리스트에 넣고 재생합니다.", seconds: 3);
    }
}
