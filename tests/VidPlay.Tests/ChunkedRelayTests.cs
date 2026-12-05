using System.Net;
using System.Net.Sockets;
using System.Text;
using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class ChunkedRelayTests
{
    [Theory]
    [InlineData(null, 1000, 0, 999)]
    [InlineData("bytes=0-", 1000, 0, 999)]
    [InlineData("bytes=100-", 1000, 100, 999)]
    [InlineData("bytes=100-199", 1000, 100, 199)]
    [InlineData("bytes=900-5000", 1000, 900, 999)]
    [InlineData("bytes=-50", 1000, 950, 999)]
    public void TryParseRange_Valid(string? header, long total, long start, long end)
    {
        Assert.True(ChunkedRelay.TryParseRange(header, total, out var s, out var e));
        Assert.Equal(start, s);
        Assert.Equal(end, e);
    }

    [Theory]
    [InlineData("bytes=1000-")]
    [InlineData("bytes=200-100")]
    [InlineData("items=0-1")]
    [InlineData("bytes=abc")]
    public void TryParseRange_Invalid(string header) => Assert.False(ChunkedRelay.TryParseRange(header, 1000, out _, out _));

    [Fact]
    public void Has_FalseAfterClear_UnlessKept()
    {
        // 다른 영상을 재생하면 Clear 로 앞 영상의 중계 주소가 지워진다 — 다시 돌아온 영상은 Has 로 확인해 목록을 새로 만든다
        using var relay = new ChunkedRelay();
        var a = relay.Register("https://example.invalid/a?clen=100", null);
        var b = relay.Register("https://example.invalid/b?clen=100", null);
        Assert.True(relay.Has(a)); Assert.True(relay.Has(b));
        relay.Clear(new[] { b });
        Assert.False(relay.Has(a));
        Assert.True(relay.Has(b));
        relay.Clear();
        Assert.False(relay.Has(b));
        Assert.False(relay.Has("https://example.invalid/not-relay"));
    }

    [Fact]
    public void ClenOf_ReadsGooglevideoLength()
    {
        Assert.Equal(12345, ChunkedRelay.ClenOf("https://x.googlevideo.com/videoplayback?itag=140&clen=12345&dur=10"));
        Assert.Null(ChunkedRelay.ClenOf("https://x/videoplayback?itag=140"));
    }

    /// <summary>가짜 원본 서버(구간 요청만 받음)를 두고, 중계기가 4MB 넘는 범위를 여러 구간으로 나눠 이어 주는지 본다.</summary>
    [Fact]
    public async Task Relay_SplitsIntoChunks_AndHonorsClientRange()
    {
        var data = new byte[ChunkedRelay.ChunkSize * 2 + 12345];
        new Random(1).NextBytes(data);
        var upstreamRanges = new List<string>();

        var listener = new HttpListener();
        int port = FreePort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var serve = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); } catch { break; }
                var range = ctx.Request.Headers["Range"] ?? "";
                lock (upstreamRanges) upstreamRanges.Add(range);
                Assert.True(ChunkedRelay.TryParseRange(range, data.Length, out var s, out var e));
                ctx.Response.StatusCode = 206;
                ctx.Response.AddHeader("Content-Range", $"bytes {s}-{e}/{data.Length}");
                ctx.Response.ContentLength64 = e - s + 1;
                await ctx.Response.OutputStream.WriteAsync(data.AsMemory((int)s, (int)(e - s + 1)));
                ctx.Response.Close();
            }
        });

        using var relay = new ChunkedRelay();
        var url = relay.Register($"http://127.0.0.1:{port}/file?clen={data.Length}", "UA/1");
        using var http = new HttpClient();

        // 전체 받기 → 3구간(4MB, 4MB, 나머지)
        var all = await http.GetByteArrayAsync(url);
        Assert.Equal(data, all);
        Assert.Equal(3, upstreamRanges.Count);
        Assert.All(upstreamRanges, r => Assert.StartsWith("bytes=", r));

        // 중간부터 (뒤로 탐색 · 되감기) → 이미 받은 블록이라 인터넷(원본)에 다시 요청하지 않는다
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(ChunkedRelay.ChunkSize + 1000, null);
        using var resp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.PartialContent, resp.StatusCode);
        var tail = await resp.Content.ReadAsByteArrayAsync();
        Assert.Equal(data.AsSpan((int)ChunkedRelay.ChunkSize + 1000).ToArray(), tail);
        Assert.Equal(3, upstreamRanges.Count);
        Assert.Equal(data.Length, relay.CachedBytes);

        // 다음 영상용으로 남길 주소: Clear(keep) 뒤에도 그 주소와 캐시는 살아 있다
        var url2 = relay.Register($"http://127.0.0.1:{port}/file2?clen={data.Length}", "UA/1");
        var warm = await relay.WarmAsync(url2);                 // 앞 블록 미리 받기
        Assert.NotNull(warm);
        Assert.Equal(4, upstreamRanges.Count);
        relay.Clear(new[] { url2 });
        Assert.Equal(ChunkedRelay.ChunkSize, relay.CachedBytes);   // url 의 캐시는 지워지고 url2 의 앞 블록만
        using (var r2 = new HttpRequestMessage(HttpMethod.Get, url2))
        {
            r2.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 999);
            using var resp2 = await http.SendAsync(r2);
            Assert.Equal(HttpStatusCode.PartialContent, resp2.StatusCode);
            Assert.Equal(data.AsSpan(0, 1000).ToArray(), await resp2.Content.ReadAsByteArrayAsync());
        }
        lock (upstreamRanges)   // 앞 블록은 캐시에서 줌 — 다시 받지 않는다 (뒤 블록 미리 받기 요청만 생길 수 있다)
            Assert.DoesNotContain(upstreamRanges.Skip(4), r => r.StartsWith("bytes=0-", StringComparison.Ordinal));
        relay.Clear();
        Assert.Equal(0, relay.CachedBytes);
        var gone = await http.GetAsync(url);
        Assert.False(gone.IsSuccessStatusCode);                   // 지운 주소는 더 이상 없음

        listener.Stop();
    }

    /// <summary>원본이 첫 요청마다 status 로 실패하고 다음부터 정상으로 주는 가짜 서버. 받은 요청 수를 센다.</summary>
    private static (HttpListener L, int Port, Func<int> Count) FlakyUpstream(byte[] data, int status, bool always)
    {
        var listener = new HttpListener();
        int port = FreePort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        int n = 0;
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); } catch { break; }
                int k = Interlocked.Increment(ref n);
                if (always || k == 1) { ctx.Response.StatusCode = status; ctx.Response.Close(); continue; }
                ChunkedRelay.TryParseRange(ctx.Request.Headers["Range"], data.Length, out var s, out var e);
                ctx.Response.StatusCode = 206;
                ctx.Response.ContentLength64 = e - s + 1;
                await ctx.Response.OutputStream.WriteAsync(data.AsMemory((int)s, (int)(e - s + 1)));
                ctx.Response.Close();
            }
        });
        return (listener, port, () => Volatile.Read(ref n));
    }

    /// <summary>잠깐의 오류(503)는 한 번 더 받아 보아 끊기지 않고 이어 준다.</summary>
    [Fact]
    public async Task Relay_RetriesTransientError_Once()
    {
        var data = new byte[1000];
        new Random(2).NextBytes(data);
        var (l, port, _) = FlakyUpstream(data, 503, always: false);
        using var relay = new ChunkedRelay();
        var url = relay.Register($"http://127.0.0.1:{port}/f?clen={data.Length}", null);
        using var http = new HttpClient();
        Assert.Equal(data, await http.GetByteArrayAsync(url));
        Assert.Equal(0, relay.RefusedCount);
        l.Stop();
    }

    /// <summary>거절(403)은 다시 해도 같으니 바로 포기하고 RefusedCount 로 앱에 알린다. Clear() 로 0.</summary>
    [Fact]
    public async Task Relay_CountsRefusal_WithoutRetry()
    {
        var data = new byte[1000];
        var (l, port, count) = FlakyUpstream(data, 403, always: true);
        using var relay = new ChunkedRelay();
        var url = relay.Register($"http://127.0.0.1:{port}/f?clen={data.Length}", null);
        using var http = new HttpClient();
        await Assert.ThrowsAnyAsync<Exception>(() => http.GetByteArrayAsync(url));
        Assert.Equal(1, relay.RefusedCount);
        Assert.Equal(1, count());
        relay.Clear();
        Assert.Equal(0, relay.RefusedCount);
        l.Stop();
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }
}
