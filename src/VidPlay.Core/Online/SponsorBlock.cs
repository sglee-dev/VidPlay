using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VidPlay.Core.Online;

/// <summary>건너뛸 구간 하나 (초).</summary>
public sealed record SkipSegment(double Start, double End, string Category)
{
    public string Label => Category switch
    {
        "sponsor" => "협찬",
        "selfpromo" => "홍보",
        "interaction" => "구독 · 좋아요 부탁",
        _ => "협찬 · 홍보",
    };
}

/// <summary>
/// SponsorBlock(sponsor.ajay.app): 사람들이 표시한 '영상 속 협찬 · 홍보 구간' 공개 데이터베이스.
/// 개인 정보 보호를 위해 영상 ID 대신 SHA-256 해시의 앞 4글자만 보내고, 받은 목록에서 우리 영상을 고른다.
/// </summary>
public static class SponsorBlock
{
    public const string Api = "https://sponsor.ajay.app/api/skipSegments/";

    /// <summary>자동으로 건너뛸 종류: 협찬, 자기 홍보, 구독 · 좋아요 부탁.</summary>
    public static readonly string[] Categories = { "sponsor", "selfpromo", "interaction" };

    public static string HashPrefix(string videoId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(videoId));
        return Convert.ToHexString(hash).ToLowerInvariant()[..4];
    }

    public static string BuildUrl(string videoId)
    {
        var cats = Uri.EscapeDataString(JsonSerializer.Serialize(Categories));
        return $"{Api}{HashPrefix(videoId)}?categories={cats}";
    }

    /// <summary>해시 앞자리 응답(여러 영상)에서 이 영상의 '건너뛰기' 구간만 골라 시간순으로.</summary>
    public static List<SkipSegment> Parse(string json, string videoId)
    {
        var list = new List<SkipSegment>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var v in doc.RootElement.EnumerateArray())
        {
            if (!v.TryGetProperty("videoID", out var id) || id.GetString() != videoId) continue;
            if (!v.TryGetProperty("segments", out var segs) || segs.ValueKind != JsonValueKind.Array) continue;
            foreach (var s in segs.EnumerateArray())
            {
                var action = s.TryGetProperty("actionType", out var a) ? a.GetString() : "skip";
                if (action != "skip") continue;
                if (!s.TryGetProperty("segment", out var seg) || seg.GetArrayLength() < 2) continue;
                double start = seg[0].GetDouble(), end = seg[1].GetDouble();
                if (end - start < 0.5) continue;
                var cat = s.TryGetProperty("category", out var c) ? c.GetString() ?? "sponsor" : "sponsor";
                list.Add(new SkipSegment(start, end, cat));
            }
        }
        return list.OrderBy(x => x.Start).ToList();
    }

    /// <summary>지금 시각(초)이 어떤 구간 안이면 그 구간. 끝나기 0.5초 전부터는 건너뛰지 않는다.</summary>
    public static SkipSegment? At(IReadOnlyList<SkipSegment> segs, double t) =>
        segs.FirstOrDefault(s => t >= s.Start && t < s.End - 0.5);

    /// <summary>구간 목록을 받아 온다. 없거나(404) 실패하면 빈 목록.</summary>
    public static async Task<List<SkipSegment>> FetchAsync(string videoId, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("VidPlay/1.0");
            using var resp = await http.GetAsync(BuildUrl(videoId), ct);
            if (!resp.IsSuccessStatusCode) return new();
            return Parse(await resp.Content.ReadAsStringAsync(ct), videoId);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return new(); }
    }
}
