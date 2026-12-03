namespace VidPlay.Core;

/// <summary>재생 대상 파일 확장자 판별과 시간 표시 보조 함수.</summary>
public static class MediaFormats
{
    public static readonly string[] VideoExtensions =
    {
        ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".asf", ".flv", ".f4v",
        ".mpg", ".mpeg", ".mpe", ".m2v", ".ts", ".m2ts", ".mts", ".vob", ".ogv", ".ogm",
        ".3gp", ".3g2", ".divx", ".xvid", ".rm", ".rmvb", ".mxf", ".dv", ".amv", ".nsv", ".y4m", ".iso",
    };

    public static readonly string[] AudioExtensions =
    {
        ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg", ".oga", ".opus", ".wma", ".ape", ".alac",
        ".aiff", ".aif", ".mka", ".ac3", ".dts", ".mid", ".midi",
    };

    public static readonly string[] SubtitleExtensions = { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".smi", ".idx", ".sup" };

    private static readonly HashSet<string> Playable =
        new(VideoExtensions.Concat(AudioExtensions), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Subs = new(SubtitleExtensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsPlayable(string? path) =>
        !string.IsNullOrEmpty(path) && Playable.Contains(Path.GetExtension(path));

    public static bool IsSubtitle(string? path) =>
        !string.IsNullOrEmpty(path) && Subs.Contains(Path.GetExtension(path));

    /// <summary>밀리초를 "m:ss" 또는 "h:mm:ss" 로. 음수·알 수 없는 값은 0 으로 본다.</summary>
    public static string FormatTime(long ms)
    {
        if (ms < 0) ms = 0;
        var t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>재생 속도를 "1x", "1.25x" 처럼 표시한다.</summary>
    public static string FormatSpeed(float rate) =>
        Math.Abs(rate - 1f) < 0.001f ? "보통" : rate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";

    /// <summary>폴더 안의 재생 가능한 파일을 이름순(숫자 인식)으로 정렬해 돌려준다.</summary>
    public static IEnumerable<string> EnumeratePlayableInFolder(string folder, bool recursive = false)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*",
                recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).ToList();
        }
        catch { yield break; }
        foreach (var f in files.Where(IsPlayable).OrderBy(p => p, NaturalComparer.Instance))
            yield return f;
    }
}

/// <summary>"ep2" &lt; "ep10" 처럼 숫자를 값으로 비교하는 파일명 정렬기.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0'); var b = y[sj..j].TrimStart('0');
                int c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (c != 0) return c;
            }
            else
            {
                int c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
