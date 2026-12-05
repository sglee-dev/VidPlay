using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace VidPlay.Core.Online;

/// <summary>
/// 이 PC 안(127.0.0.1)에서만 도는 작은 HTTP 중계기.
/// 유튜브는 '처음부터 끝까지 한 번에' 받는 요청을 재생 속도 정도로 느리게 보내고(초당 수십 KB),
/// 몇 MB 단위 구간 요청은 빠르게(초당 수 MB) 보낸다. libvlc 는 한 번에 받으려 하므로,
/// 중간에서 4MB 구간으로 나눠 받아 이어 준다. → 고화질 · 배속 재생에서도 데이터가 모자라지 않는다.
/// </summary>
public sealed class ChunkedRelay : IDisposable
{
    public const long ChunkSize = 2 * 1024 * 1024;
    /// <summary>보내는 블록 뒤로 미리 받아 둘 블록 수.</summary>
    public const int Prefetch = 6;   // 4K(초당 약 2MB)도 몇 초 앞까지 받아 두어 소리 스트림이 밀리지 않게

    private readonly TcpListener _listener;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, Source> _sources = new();
    private readonly CancellationTokenSource _cts = new();

    private sealed class Source
    {
        public required string Url { get; init; }
        public string? UserAgent { get; init; }
        public long? Length { get; set; }
        public string ContentType { get; set; } = "application/octet-stream";
    }

    public int Port { get; }

    public ChunkedRelay()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, MaxConnectionsPerServer = 8 })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        _ = Task.Run(AcceptLoop);
    }

    /// <summary>원래 주소를 등록하고 libvlc 에 줄 주소(http://127.0.0.1:포트/s/…)를 돌려준다.</summary>
    public string Register(string upstreamUrl, string? userAgent)
    {
        var id = Guid.NewGuid().ToString("N");
        _sources[id] = new Source { Url = upstreamUrl, UserAgent = userAgent, Length = ClenOf(upstreamUrl) };
        return $"http://127.0.0.1:{Port}/s/{id}";
    }

    /// <summary>
    /// 이전 영상의 주소들과 캐시를 지운다. keep 에 든 주소(Register 가 돌려준 것)는 캐시와 함께 남긴다
    /// — 앞 영상을 보는 동안 미리 준비한 다음 영상의 소리 주소 등.
    /// </summary>
    public void Clear(IEnumerable<string>? keep = null)
    {
        var keepIds = new HashSet<string>(keep?.Select(IdOf).OfType<string>() ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        foreach (var id in _sources.Keys) if (!keepIds.Contains(id)) _sources.TryRemove(id, out _);
        Interlocked.Exchange(ref _refused, 0);
        lock (_lruLock)
        {
            foreach (var key in _blocks.Keys)
            {
                if (keepIds.Contains(key.Id)) continue;
                if (_blocks.TryRemove(key, out var gone) && gone.IsValueCreated && gone.Value.IsCompletedSuccessfully && gone.Value.Result is { } b)
                    _cachedBytes -= b.Length;
            }
            for (var n = _lru.First; n != null;) { var next = n.Next; if (!keepIds.Contains(n.Value.Id)) _lru.Remove(n); n = next; }
            if (keepIds.Count == 0) _cachedBytes = 0;
        }
    }

    /// <summary>Register 가 돌려준 주소가 아직 등록되어 있는지 (Clear 로 지워졌으면 false).</summary>
    public bool Has(string localUrl) => IdOf(localUrl) is { } id && _sources.ContainsKey(id);

    /// <summary>Register 가 돌려준 주소에서 id 를 꺼낸다 (다른 주소면 null).</summary>
    private string? IdOf(string localUrl)
    {
        var prefix = $"http://127.0.0.1:{Port}/s/";
        return localUrl.StartsWith(prefix, StringComparison.Ordinal) ? localUrl[prefix.Length..] : null;
    }

    /// <summary>앞부분 블록(0번)을 미리 받아 둔다 — 재생 시작 때 libvlc 가 기다리지 않게. 실패해도 조용히.</summary>
    public async Task<byte[]?> WarmAsync(string localUrl)
    {
        if (IdOf(localUrl) is not { } id || !_sources.TryGetValue(id, out var src)) return null;
        try
        {
            long total = src.Length ?? await ProbeLength(src).ConfigureAwait(false);
            if (total <= 0) return null;
            return await GetBlock(id, src, 0, total).ConfigureAwait(false);
        }
        catch { return null; }
    }

    /// <summary>googlevideo 주소의 clen(전체 크기) 값. 없으면 null.</summary>
    public static long? ClenOf(string url)
    {
        var q = url.IndexOf('?');
        if (q < 0) return null;
        foreach (var part in url[(q + 1)..].Split('&'))
            if (part.StartsWith("clen=", StringComparison.Ordinal) && long.TryParse(part[5..], out var n) && n > 0) return n;
        return null;
    }

    /// <summary>
    /// "Range: bytes=100-" / "bytes=100-199" 를 읽는다. 전체 크기를 넘으면 잘라 준다. 형식이 틀리거나 범위 밖이면 false.
    /// </summary>
    public static bool TryParseRange(string? header, long total, out long start, out long end)
    {
        start = 0; end = total - 1;
        if (string.IsNullOrWhiteSpace(header)) return true;
        var h = header.Trim();
        if (!h.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
        var spec = h[6..].Split(',')[0].Trim();
        int dash = spec.IndexOf('-');
        if (dash < 0) return false;
        var a = spec[..dash].Trim();
        var b = spec[(dash + 1)..].Trim();
        if (a.Length == 0)
        {
            // 끝에서 n 바이트
            if (!long.TryParse(b, out var n) || n <= 0) return false;
            start = Math.Max(0, total - n);
            end = total - 1;
            return true;
        }
        if (!long.TryParse(a, out start) || start < 0 || start >= total) return false;
        end = b.Length == 0 ? total - 1 : (long.TryParse(b, out var e) ? Math.Min(e, total - 1) : -1);
        return end >= start;
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { break; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            client.NoDelay = true;
            var net = client.GetStream();
            try
            {
                var (method, path, headers) = await ReadRequest(net);
                if (method == null) return;
                var id = path.StartsWith("/s/", StringComparison.Ordinal) ? path[3..] : "";
                if (!_sources.TryGetValue(id, out var src)) { await WriteHead(net, "404 Not Found", 0, null, null); return; }

                long total = src.Length ?? await ProbeLength(src);
                if (total <= 0) { await WriteHead(net, "502 Bad Gateway", 0, null, null); return; }

                headers.TryGetValue("range", out var rangeHeader);
                if (!TryParseRange(rangeHeader, total, out var start, out var end))
                {
                    await WriteHead(net, "416 Range Not Satisfiable", 0, $"bytes */{total}", src.ContentType);
                    return;
                }
                bool partial = rangeHeader != null;
                await WriteHead(net, partial ? "206 Partial Content" : "200 OK", end - start + 1,
                    partial ? $"bytes {start}-{end}/{total}" : null, src.ContentType);
                if (method == "HEAD") return;

                // 고정된 블록(ChunkSize) 단위로 받아 넘긴다. 받은 블록은 메모리에 남겨 두어
                // 뒤로 탐색(되감기 등)할 때 인터넷에서 다시 받지 않고 바로 보낸다.
                // 받는 쪽(libvlc)이 연결을 끊으면(탐색 등) 멈춘다.
                for (long pos = start; pos <= end && !_cts.IsCancellationRequested;)
                {
                    long idx = pos / ChunkSize;
                    // 다음 블록 몇 개를 미리 받아 둔다 → 블록 경계에서 기다리지 않아 끊기지 않는다
                    for (long a = 1; a <= Prefetch; a++)
                        if ((idx + a) * ChunkSize < total) _ = GetBlock(id, src, idx + a, total);
                    var block = await GetBlock(id, src, idx, total);
                    if (block == null) return;   // 위쪽 오류 → 연결을 끊어 libvlc 가 다시 요청하게
                    int offset = (int)(pos - idx * ChunkSize);
                    int count = (int)Math.Min(block.Length - offset, end - pos + 1);
                    if (count <= 0) return;
                    await net.WriteAsync(block.AsMemory(offset, count), _cts.Token);
                    pos += count;
                }
            }
            catch (IOException) { /* 받는 쪽이 끊음 */ }
            catch (OperationCanceledException) { }
            catch (HttpRequestException) { }
            catch (SocketException) { }
        }
    }

    // ---------- 블록 캐시 (최근 받은 데이터를 메모리에) ----------
    public const long CacheLimit = 256L * 1024 * 1024;
    private readonly ConcurrentDictionary<(string Id, long Idx), Lazy<Task<byte[]?>>> _blocks = new();
    private readonly LinkedList<(string Id, long Idx)> _lru = new();
    private readonly object _lruLock = new();
    private long _cachedBytes;

    private int _refused;
    /// <summary>위쪽(유튜브)이 블록 요청을 거절한(401 · 403 · 410) 횟수. Clear() 로 0.</summary>
    public int RefusedCount => Volatile.Read(ref _refused);

    /// <summary>캐시에 들어 있는 바이트 수 (시험용).</summary>
    public long CachedBytes => Interlocked.Read(ref _cachedBytes);

    /// <summary>블록 하나(idx × ChunkSize 부터)를 캐시에서 주거나, 없으면 받아서 캐시에 넣는다. 같은 블록을 동시에 두 번 받지 않는다.</summary>
    private async Task<byte[]?> GetBlock(string id, Source src, long idx, long total)
    {
        var key = (id, idx);
        var lazy = _blocks.GetOrAdd(key, _ => new Lazy<Task<byte[]?>>(() => FetchBlock(src, idx, total)));
        var data = await lazy.Value;
        if (data == null) { _blocks.TryRemove(key, out _); return null; }
        lock (_lruLock)
        {
            // 받는 사이 Clear() 로 비워졌으면 세지 않는다 (세면 빠지지 않는 크기가 쌓여 캐시가 점점 작아진다)
            if (!_blocks.ContainsKey(key)) return data;
            var node = _lru.Find(key);
            if (node != null) _lru.Remove(node);
            else
            {
                _cachedBytes += data.Length;
                // 한도를 넘으면 오래 안 쓴 블록부터 버린다
                while (_cachedBytes > CacheLimit && _lru.Last is { } old)
                {
                    _lru.RemoveLast();
                    if (_blocks.TryRemove(old.Value, out var gone) && gone.IsValueCreated && gone.Value.IsCompletedSuccessfully && gone.Value.Result is { } b)
                        _cachedBytes -= b.Length;
                }
            }
            _lru.AddFirst(key);
        }
        return data;
    }

    /// <summary>
    /// 블록 하나를 받는다. 잠깐의 오류(시간 초과 · 5xx · 덜 받음)는 한 번 더 받아 본다.
    /// 그대로 실패하면 libvlc 쪽 연결이 끊겨 탐색이 실패하고 화면이 멈추기 때문이다. 거절(403 등)은 다시 해도 같으니 바로 포기.
    /// </summary>
    private async Task<byte[]?> FetchBlock(Source src, long idx, long total)
    {
        for (int attempt = 0; ; attempt++)
        {
            int before = RefusedCount;
            var data = await FetchBlockOnce(src, idx, total);
            if (data != null || attempt >= 1 || _cts.IsCancellationRequested || RefusedCount != before) return data;
            try { await Task.Delay(400, _cts.Token); } catch (OperationCanceledException) { return null; }
        }
    }

    private async Task<byte[]?> FetchBlockOnce(Source src, long idx, long total)
    {
        long from = idx * ChunkSize, to = Math.Min(from + ChunkSize, total) - 1;
        if (from > to) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, src.Url);
            req.Headers.Range = new RangeHeaderValue(from, to);
            if (!string.IsNullOrEmpty(src.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", src.UserAgent);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, _cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                System.Diagnostics.Trace.WriteLine($"[relay] block {idx} HTTP {(int)resp.StatusCode}");
                // 401 · 403 · 410: 이 주소로는 더 받을 수 없다(만료 · 거절). 화질을 낮춰도 소용없으니 앱이 주소를 새로 받게 알린다.
                if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.Gone)
                    Interlocked.Increment(ref _refused);
                return null;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(_cts.Token);
            if (bytes.Length != to - from + 1) { System.Diagnostics.Trace.WriteLine($"[relay] block {idx} short {bytes.Length}/{to - from + 1}"); return null; }
            return bytes;
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[relay] block {idx} {ex.GetType().Name}: {ex.Message}"); return null; }
    }

    /// <summary>clen 이 없으면 첫 1바이트를 요청해 Content-Range 의 전체 크기를 알아낸다.</summary>
    private async Task<long> ProbeLength(Source src)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, src.Url);
            req.Headers.Range = new RangeHeaderValue(0, 0);
            if (!string.IsNullOrEmpty(src.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", src.UserAgent);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, _cts.Token);
            if (resp.Content.Headers.ContentType?.MediaType is { } mt) src.ContentType = mt;
            var len = resp.Content.Headers.ContentRange?.Length ?? resp.Content.Headers.ContentLength;
            if (len is > 0) src.Length = len;
            return src.Length ?? 0;
        }
        catch { return 0; }
    }

    private static async Task<(string? Method, string Path, Dictionary<string, string> Headers)> ReadRequest(NetworkStream net)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        // 헤더 끝(빈 줄)까지 읽는다. 16KB 넘으면 버린다.
        while (sb.Length < 16384)
        {
            int n = await net.ReadAsync(one);
            if (n == 0) break;
            sb.Append((char)one[0]);
            if (sb.Length >= 4 && sb[^1] == '\n' && sb[^2] == '\r' && sb[^3] == '\n' && sb[^4] == '\r') break;
        }
        var lines = sb.ToString().Split("\r\n");
        var first = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1))
        {
            int c = l.IndexOf(':');
            if (c > 0) headers[l[..c].Trim().ToLowerInvariant()] = l[(c + 1)..].Trim();
        }
        if (first.Length < 2 || (first[0] != "GET" && first[0] != "HEAD")) return (null, "", headers);
        return (first[0], first[1], headers);
    }

    private static Task WriteHead(NetworkStream net, string status, long length, string? contentRange, string? type)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(status).Append("\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        sb.Append("Content-Length: ").Append(length).Append("\r\n");
        if (contentRange != null) sb.Append("Content-Range: ").Append(contentRange).Append("\r\n");
        if (type != null) sb.Append("Content-Type: ").Append(type).Append("\r\n");
        sb.Append("Connection: close\r\n\r\n");
        var bytes = Encoding.ASCII.GetBytes(sb.ToString());
        return net.WriteAsync(bytes, 0, bytes.Length);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        _http.Dispose();
    }
}
