using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace VidPlay.Core.Subtitles;

/// <summary>자막 한 줄(구간). 시간은 밀리초.</summary>
public sealed record SubtitleCue(long Start, long End, string Text);

/// <summary>읽어 들인 외부 자막 파일. 시간순으로 정렬된 구간 목록.</summary>
public sealed class SubtitleTrack
{
    public SubtitleTrack(string name, IReadOnlyList<SubtitleCue> cues)
    {
        Name = name;
        Cues = cues.OrderBy(c => c.Start).ToList();
    }

    public string Name { get; }
    public IReadOnlyList<SubtitleCue> Cues { get; }

    /// <summary>주어진 시각에 보여야 할 문장. 여러 구간이 겹치면 줄바꿈으로 잇는다. 없으면 빈 문자열.</summary>
    public string TextAt(long ms)
    {
        // 시작 시각 기준 이진 탐색 후, 앞쪽으로 겹치는 구간을 모은다.
        int lo = 0, hi = Cues.Count - 1, idx = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Cues[mid].Start <= ms) { idx = mid; lo = mid + 1; } else hi = mid - 1;
        }
        if (idx < 0) return "";
        var parts = new List<string>();
        for (int i = idx; i >= 0 && i > idx - 8; i--)
            if (Cues[i].End > ms && Cues[i].Text.Length > 0) parts.Insert(0, Cues[i].Text);
        return string.Join("\n", parts);
    }
}

/// <summary>srt · smi(sami) · vtt · ass/ssa 텍스트 자막을 읽는다.</summary>
public static class SubtitleParser
{
    public static readonly string[] TextExtensions = { ".srt", ".smi", ".sami", ".vtt", ".ass", ".ssa" };

    static SubtitleParser() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>영상 파일과 이름이 같은 자막 파일을 찾는다. (movie.srt, movie.ko.smi, movie.kor.srt 등) 한국어 표시가 있는 파일을 우선.</summary>
    public static List<string> FindSidecars(string videoPath)
    {
        var result = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(videoPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return result;
            var stem = Path.GetFileNameWithoutExtension(videoPath);
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(f);
                if (!TextExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileNameWithoutExtension(f);
                if (name.Equals(stem, StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith(stem + "_", StringComparison.OrdinalIgnoreCase))
                    result.Add(f);
            }
        }
        catch { /* 폴더 접근 실패 시 없음 */ }
        return result
            .OrderByDescending(f => Regex.IsMatch(Path.GetFileName(f), @"[._](ko|kor|korean|kr)\b", RegexOptions.IgnoreCase))
            .ThenByDescending(f => Path.GetFileNameWithoutExtension(f).Equals(Path.GetFileNameWithoutExtension(videoPath), StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static SubtitleTrack Load(string path, string? forcedEncoding = null)
    {
        var text = ReadText(File.ReadAllBytes(path), forcedEncoding);
        return new SubtitleTrack(Path.GetFileName(path), Parse(text, Path.GetExtension(path)));
    }

    /// <summary>BOM → UTF-8 검사 → CP949(한국어) 순서로 문자 인코딩을 판별한다.</summary>
    public static string ReadText(byte[] bytes, string? forcedEncoding = null)
    {
        if (!string.IsNullOrEmpty(forcedEncoding))
        {
            try { return StripBom(Encoding.GetEncoding(forcedEncoding).GetString(bytes)); } catch { /* 아래 자동 판별로 */ }
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(949).GetString(bytes); }
    }

    private static string StripBom(string s) => s.Length > 0 && s[0] == '﻿' ? s[1..] : s;

    public static List<SubtitleCue> Parse(string text, string extension)
    {
        text = StripBom(text).Replace("\r\n", "\n").Replace('\r', '\n');
        return extension.ToLowerInvariant() switch
        {
            ".smi" or ".sami" => ParseSami(text),
            ".ass" or ".ssa" => ParseAss(text),
            _ => ParseSrtLike(text),   // .srt, .vtt
        };
    }

    // ---------- SRT / WebVTT ----------
    private static readonly Regex TimeLine = new(
        @"(?<a>(?:\d+:)?\d{1,2}:\d{1,2}[,.]\d{1,3})\s*-->\s*(?<b>(?:\d+:)?\d{1,2}:\d{1,2}[,.]\d{1,3})", RegexOptions.Compiled);

    private static List<SubtitleCue> ParseSrtLike(string text)
    {
        var cues = new List<SubtitleCue>();
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var m = TimeLine.Match(lines[i]);
            if (!m.Success) continue;
            long a = ParseClock(m.Groups["a"].Value), b = ParseClock(m.Groups["b"].Value);
            var sb = new List<string>();
            int j = i + 1;
            for (; j < lines.Length && lines[j].Trim().Length > 0; j++)
            {
                if (TimeLine.IsMatch(lines[j])) break;
                sb.Add(lines[j]);
            }
            cues.Add(new SubtitleCue(a, b, CleanMarkup(string.Join("\n", sb))));
            i = j - 1;
        }
        return cues;
    }

    private static long ParseClock(string s)
    {
        var parts = s.Replace(',', '.').Split(':');
        double sec = double.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture);
        int min = int.Parse(parts[^2]);
        int hr = parts.Length >= 3 ? int.Parse(parts[^3]) : 0;
        return (long)Math.Round(((hr * 60 + min) * 60 + sec) * 1000);
    }

    // ---------- SAMI (.smi) ----------
    private static readonly Regex SyncTag = new(@"<sync\s+start\s*=\s*""?(?<t>-?\d+)""?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PClass = new(@"<p\s+class\s*=\s*""?(?<c>[\w-]+)""?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static List<SubtitleCue> ParseSami(string text)
    {
        // SYNC 마다 (시각, 클래스별 문장) 을 모은다. 한국어(KR*) 클래스를 우선 사용.
        var syncs = SyncTag.Matches(text);
        var raw = new List<(long T, Dictionary<string, string> ByClass)>();
        for (int i = 0; i < syncs.Count; i++)
        {
            int start = syncs[i].Index + syncs[i].Length;
            int end = i + 1 < syncs.Count ? syncs[i + 1].Index : text.Length;
            var body = text[start..end];
            int bodyEnd = body.IndexOf("</body", StringComparison.OrdinalIgnoreCase);
            if (bodyEnd >= 0) body = body[..bodyEnd];
            var byClass = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ps = PClass.Matches(body);
            if (ps.Count == 0) byClass[""] = body;
            for (int k = 0; k < ps.Count; k++)
            {
                int s = ps[k].Index + ps[k].Length;
                int e = k + 1 < ps.Count ? ps[k + 1].Index : body.Length;
                byClass[ps[k].Groups["c"].Value] = body[s..e];
            }
            raw.Add((long.Parse(syncs[i].Groups["t"].Value), byClass));
        }

        var classes = raw.SelectMany(r => r.ByClass.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var pick = classes.FirstOrDefault(c => c.StartsWith("KR", StringComparison.OrdinalIgnoreCase))
                   ?? classes.FirstOrDefault() ?? "";

        var cues = new List<SubtitleCue>();
        for (int i = 0; i < raw.Count; i++)
        {
            if (!raw[i].ByClass.TryGetValue(pick, out var html) && !raw[i].ByClass.TryGetValue("", out html)) continue;
            var t = CleanMarkup(Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase));
            if (t.Length == 0) continue;   // &nbsp; 만 있는 SYNC 는 '지우기' 신호
            long endT = i + 1 < raw.Count ? raw[i + 1].T : raw[i].T + 5000;
            cues.Add(new SubtitleCue(raw[i].T, endT, t));
        }
        return cues;
    }

    // ---------- ASS / SSA ----------
    private static List<SubtitleCue> ParseAss(string text)
    {
        var cues = new List<SubtitleCue>();
        int textIdx = 9, startIdx = 1, endIdx = 2, fieldCount = 10;
        bool inEvents = false;
        foreach (var line in text.Split('\n'))
        {
            var l = line.Trim();
            if (l.StartsWith('[')) { inEvents = l.Equals("[Events]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inEvents) continue;
            if (l.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                var f = l[7..].Split(',').Select(s => s.Trim().ToLowerInvariant()).ToList();
                fieldCount = f.Count;
                startIdx = f.IndexOf("start"); endIdx = f.IndexOf("end"); textIdx = f.IndexOf("text");
                continue;
            }
            if (!l.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = l[9..].Split(',', fieldCount);
            if (parts.Length < fieldCount || startIdx < 0 || endIdx < 0 || textIdx < 0) continue;
            var body = Regex.Replace(parts[textIdx], @"\{[^}]*\}", "");
            body = body.Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ");
            cues.Add(new SubtitleCue(ParseClock(parts[startIdx].Trim()), ParseClock(parts[endIdx].Trim()), body.Trim()));
        }
        return cues;
    }

    /// <summary>HTML/서식 태그를 걷어내고 공백을 정리한다.</summary>
    private static string CleanMarkup(string s)
    {
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = Regex.Replace(s, @"\{\\[^}]*\}", "");
        s = WebUtility.HtmlDecode(s).Replace(' ', ' ');
        var lines = s.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0);
        return string.Join("\n", lines);
    }
}
