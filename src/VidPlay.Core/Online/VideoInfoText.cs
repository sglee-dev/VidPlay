using System.Globalization;

namespace VidPlay.Core.Online;

/// <summary>
/// 플레이리스트 아래 '영상 정보' 칸에 넣을 글. 사람이 읽기 쉬운 한국어 숫자(2.2만, 2,363만, 1.2억)와
/// 올린 날짜(2014. 11. 10. · 11년 전)를 만든다. 링크는 글자 그대로 둔다.
/// </summary>
public static class VideoInfoText
{
    /// <summary>"조회수 … · 날짜 (… 전)" / "좋아요 … · 댓글 … · 구독자 …" / 빈 줄 / 설명.</summary>
    public static string Build(YtDetails d, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var lines = new List<string>();
        var first = new List<string>();
        if (d.ViewCount is { } v) first.Add($"조회수 {Count(v)}회");
        if (d.Uploaded is { } up) first.Add($"{Date(up, d.UploadedHasTime, zone)} ({Ago(up, now)})");
        if (first.Count > 0) lines.Add(string.Join(" · ", first));

        var second = new List<string>();
        if (d.LikeCount is { } l) second.Add($"좋아요 {Count(l)}");
        if (d.CommentCount is { } c) second.Add($"댓글 {Count(c)}");
        if (d.FollowerCount is { } f) second.Add($"구독자 {Count(f)}");
        if (second.Count > 0) lines.Add(string.Join(" · ", second));

        var desc = d.Description?.Replace("\r\n", "\n").Trim();
        if (!string.IsNullOrEmpty(desc))
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add(desc);
        }
        return string.Join("\n", lines).Replace("\n", Environment.NewLine);
    }

    /// <summary>1,234 · 2.2만 · 2,363만 · 1.2억 (1만 아래는 그대로, 10만 아래는 소수 한 자리).</summary>
    public static string Count(long n)
    {
        var ci = CultureInfo.InvariantCulture;
        if (n < 0) n = 0;
        if (n < 10_000) return n.ToString("#,0", ci);
        if (n < 100_000_000)
        {
            double man = n / 10_000.0;
            return man < 10 ? Trim(Math.Floor(man * 10) / 10) + "만" : Math.Floor(man).ToString("#,0", ci) + "만";
        }
        double eok = n / 100_000_000.0;
        return (eok < 10 ? Trim(Math.Floor(eok * 10) / 10) : Math.Floor(eok).ToString("#,0", ci)) + "억";

        static string Trim(double x) => x.ToString("0.#", CultureInfo.InvariantCulture);
    }

    /// <summary>2014. 11. 10. (시각이 있으면 그 지역 시간 기준 날짜)</summary>
    public static string Date(DateTimeOffset up, bool hasTime, TimeZoneInfo? zone = null)
    {
        var t = hasTime ? TimeZoneInfo.ConvertTime(up, zone ?? TimeZoneInfo.Local) : up;
        return $"{t.Year}. {t.Month}. {t.Day}.";
    }

    /// <summary>방금 · N분 전 · N시간 전 · N일 전 · N개월 전 · N년 전</summary>
    public static string Ago(DateTimeOffset up, DateTimeOffset now)
    {
        var s = now - up;
        if (s.TotalMinutes < 1) return "방금";
        if (s.TotalHours < 1) return $"{(int)s.TotalMinutes}분 전";
        if (s.TotalDays < 1) return $"{(int)s.TotalHours}시간 전";
        if (s.TotalDays < 30) return $"{(int)s.TotalDays}일 전";
        int months = (now.Year - up.Year) * 12 + now.Month - up.Month - (now.Day < up.Day ? 1 : 0);
        if (months < 12) return $"{Math.Max(1, months)}개월 전";
        return $"{months / 12}년 전";
    }
}
