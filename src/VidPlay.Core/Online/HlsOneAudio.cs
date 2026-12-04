using System.Text;
using System.Text.RegularExpressions;

namespace VidPlay.Core.Online;

/// <summary>
/// 음성(더빙)이 여러 개인 유튜브 HLS 목록(master)을 음성 하나짜리로 고쳐 쓴다.
/// libvlc 3 은 음성이 여러 개인 HLS 를 열지 못해(곧바로 끝남) 영상 · 소리를 따로 받는 방식으로 틀어야 했는데,
/// 그 방식은 이어보기 · 이동 때 멈추거나(buffer deadlock) 화질을 낮추며 버퍼링이 길었다.
/// 음성을 하나만 남기면 보통 HLS 처럼 열리고 이동도 잘 된다.
/// </summary>
public static partial class HlsOneAudio
{
    [GeneratedRegex(@"LANGUAGE=""([^""]*)""")] private static partial Regex LangRx();
    [GeneratedRegex(@"URI=""([^""]*)""")] private static partial Regex UriRx();

    /// <summary>목록에 든 음성 언어들 (나온 차례대로, 겹침 없이).</summary>
    public static List<string> AudioLanguages(string master) =>
        AudioLines(master).Select(l => LangRx().Match(l).Groups[1].Value).Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>음성 언어가 둘 이상인지 (= libvlc 가 그대로 못 여는 목록).</summary>
    public static bool HasManyAudio(string master) => AudioLanguages(master).Count > 1;

    /// <summary>
    /// 음성 하나만 남긴 목록을 만든다. lang 이 있으면 그 언어, 없으면 원래 음성(이름에 'original'),
    /// 그것도 없으면 DEFAULT=YES, 그것도 없으면 처음 것. 상대 주소는 baseUrl 기준 절대 주소로 바꾼다(파일로 열기 때문).
    /// 고를 음성이 없으면 null.
    /// </summary>
    public static string? Rewrite(string master, string? lang, string baseUrl) =>
        AudioLanguages(master).Count == 0 ? null : Clean(master, lang, baseUrl);

    /// <summary>
    /// libvlc 3 이 유튜브 HLS 를 끊김 없이 열도록 목록을 고친다.
    /// 1) 자막 트랙(TYPE=SUBTITLES)을 뺀다 — 자막 트랙이 든 목록은 libvlc 가 열자마자 끝내 버린다(자막은 앱이 따로 받는다).
    /// 2) 음성 언어가 여럿이면 하나만(lang → 원래 음성 → DEFAULT → 처음 것) 남긴다.
    /// 3) 같은 해상도에 H.264(avc1)와 VP9 · AV1 이 함께 있으면 H.264 만 남긴다 — libvlc 는 대역폭이 가장 큰 것을 고르는데
    ///    VP9 고비트레이트판은 시작이 느리고(버퍼링 → 화질 낮춤) 하드웨어 디코딩도 덜 된다. 더 높은 해상도(1440p · 4K)는 VP9 만 있으니 그대로.
    /// 상대 주소는 baseUrl 기준 절대 주소로 바꾼다(파일로 열기 때문).
    /// </summary>
    public static string Clean(string master, string? lang, string baseUrl)
    {
        var langs = AudioLanguages(master);
        var audio = AudioLines(master).ToList();
        string? pick = langs.Count == 0 ? null :
            (string.IsNullOrEmpty(lang) ? null : langs.FirstOrDefault(l => l.Equals(lang, StringComparison.OrdinalIgnoreCase))
                                                 ?? langs.FirstOrDefault(l => Languages.Same(l, lang)))
            ?? LangOf(audio.FirstOrDefault(l => l.Contains("original", StringComparison.OrdinalIgnoreCase)))
            ?? LangOf(audio.FirstOrDefault(l => l.Contains("DEFAULT=YES", StringComparison.Ordinal)))
            ?? langs[0];

        var src = master.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        // H.264 가 있는 해상도들
        var avcRes = new HashSet<string>(src.Where(l => l.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal) && IsAvc(l))
                                            .Select(Res).Where(r => r != null)!);

        var b = new Uri(baseUrl);
        var sb = new StringBuilder();
        for (int i = 0; i < src.Count; i++)
        {
            var line = src[i];
            if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal) && line.Contains("TYPE=SUBTITLES", StringComparison.Ordinal)) continue;
            if (IsAudio(line) && pick != null)
            {
                if (!string.Equals(LangOf(line), pick, StringComparison.OrdinalIgnoreCase)) continue;
                line = line.Replace("DEFAULT=NO", "DEFAULT=YES").Replace("AUTOSELECT=NO", "AUTOSELECT=YES");
            }
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                if (!IsAvc(line) && Res(line) is { } r && avcRes.Contains(r))
                {
                    if (i + 1 < src.Count && !src[i + 1].StartsWith('#')) i++;   // 이 변형의 주소 줄도 뺀다
                    continue;
                }
                line = SubAttrRx().Replace(line, "");
            }
            if (line.StartsWith('#'))
                line = UriRx().Replace(line, m => $"URI=\"{Abs(b, m.Groups[1].Value)}\"");
            else if (line.Length > 0)
                line = Abs(b, line);
            sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    [GeneratedRegex(@",SUBTITLES=""[^""]*""")] private static partial Regex SubAttrRx();
    [GeneratedRegex(@"RESOLUTION=(\d+x\d+)")] private static partial Regex ResRx();
    private static bool IsAvc(string l) => l.Contains("CODECS=\"avc1", StringComparison.Ordinal);
    private static string? Res(string l) => ResRx().Match(l) is { Success: true } m ? m.Groups[1].Value : null;

    private static string Abs(Uri b, string u) => Uri.TryCreate(b, u, out var r) ? r.AbsoluteUri : u;
    private static bool IsAudio(string l) => l.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal) && l.Contains("TYPE=AUDIO", StringComparison.Ordinal);
    private static IEnumerable<string> AudioLines(string master) => master.Split('\n').Select(l => l.TrimEnd('\r')).Where(IsAudio);
    private static string? LangOf(string? l) => l == null ? null : LangRx().Match(l) is { Success: true } m ? m.Groups[1].Value : null;
}
