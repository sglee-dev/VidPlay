using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using VidPlay.Core.Subtitles;

namespace VidPlay.Core.Online;

/// <summary>유튜브 주소를 알아보고 영상 ID 를 뽑는다.</summary>
public static class YouTubeLink
{
    // 영상 ID 는 영문·숫자·-·_ 11자
    private static readonly Regex IdRx = new(@"^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);
    private static readonly Regex UrlRx = new(@"(?:https?://)?(?:[a-z0-9-]+\.)?(?:youtube\.com|youtu\.be|youtube-nocookie\.com)/[^\s""'<>]*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>주소 하나에서 영상 ID 를 찾는다. watch?v=, youtu.be/, shorts/, live/, embed/ 형식을 알아본다.</summary>
    public static bool TryGetVideoId(string? url, out string id)
    {
        id = "";
        if (string.IsNullOrWhiteSpace(url)) return false;
        var s = url.Trim();
        if (!s.Contains("://")) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;

        var host = u.Host.ToLowerInvariant();
        var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? candidate = null;

        if (host == "youtu.be")
            candidate = parts.FirstOrDefault();
        else if (host == "youtube.com" || host.EndsWith(".youtube.com") || host == "youtube-nocookie.com" || host.EndsWith(".youtube-nocookie.com"))
        {
            if (parts.Length >= 1 && parts[0].Equals("watch", StringComparison.OrdinalIgnoreCase))
                candidate = QueryValue(u.Query, "v");
            else if (parts.Length >= 2 && parts[0].ToLowerInvariant() is "shorts" or "live" or "embed" or "v" or "e")
                candidate = parts[1];
        }

        if (candidate == null || !IdRx.IsMatch(candidate)) return false;
        id = candidate;
        return true;
    }

    /// <summary>
    /// 글(끌어놓은 텍스트, 붙여넣은 글) 안의 유튜브 영상 주소를 모두 찾아 표준 주소로 돌려준다. 같은 영상은 한 번만.
    /// </summary>
    public static IReadOnlyList<string> FindAll(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in UrlRx.Matches(text))
            if (TryGetVideoId(m.Value, out var id) && seen.Add(id))
                result.Add(WatchUrl(id));
        return result;
    }

    public static string WatchUrl(string id) => "https://www.youtube.com/watch?v=" + id;

    /// <summary>대기열·최근 재생에 저장된 경로가 유튜브 주소인지.</summary>
    public static bool IsYouTubeUrl(string? path) =>
        path != null && path.StartsWith("http", StringComparison.OrdinalIgnoreCase) && TryGetVideoId(path, out _);

    private static string? QueryValue(string query, string key)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0 && pair[..eq] == key) return Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }
}

// ============================================================================
// yt-dlp 가 알려 준 영상 정보
// ============================================================================

/// <summary>yt-dlp 의 formats 한 줄 (영상만 / 소리만 / 둘 다).</summary>
public sealed record YtFormat(
    string Id, string Url, string Protocol, string? VCodec, string? ACodec,
    int Width, int Height, double Fps, double Tbr, double Abr,
    string? Language, int LanguagePreference, string? Note)
{
    public bool HasVideo => VCodec is { Length: > 0 } v && v != "none";
    public bool HasAudio => ACodec is { Length: > 0 } a && a != "none";
    public bool IsHls => Protocol.StartsWith("m3u8", StringComparison.Ordinal);
    /// <summary>음량을 압축한(DRC) 소리. 원음이 아니므로 고르지 않는다.</summary>
    public bool IsDrc => Id.Contains("drc", StringComparison.OrdinalIgnoreCase) || (Note?.Contains("DRC", StringComparison.Ordinal) ?? false);
    /// <summary>영상의 원래 음성(더빙이 아닌 것).</summary>
    public bool IsOriginal => LanguagePreference >= 10 || (Note?.Contains("original", StringComparison.OrdinalIgnoreCase) ?? false);
    public bool IsDubbed => Note?.Contains("dubbed", StringComparison.OrdinalIgnoreCase) ?? false;

    /// <summary>화질 이름에 쓰는 높이. 세로 영상(1080×1920)도 유튜브처럼 짧은 변(1080p)으로 부른다.</summary>
    public int QualityHeight => Width > 0 && Height > 0 ? Math.Min(Width, Height) : Height;

    /// <summary>"H.264" · "VP9" · "AV1" 처럼 사람이 읽는 코덱 이름.</summary>
    public string CodecName => VCodec switch
    {
        null => "",
        var v when v.StartsWith("avc1", StringComparison.OrdinalIgnoreCase) => "H.264",
        var v when v.StartsWith("vp09", StringComparison.OrdinalIgnoreCase) || v.StartsWith("vp9", StringComparison.OrdinalIgnoreCase) => "VP9",
        var v when v.StartsWith("av01", StringComparison.OrdinalIgnoreCase) => "AV1",
        var v => v.Split('.')[0],
    };
}

public enum YtCaptionKind { Manual, AutoOriginal, AutoTranslated }

/// <summary>유튜브 자막 하나. 사람이 올린 자막, 자동 생성 자막, 자동 번역 자막.</summary>
public sealed record YtCaption(string Lang, string Name, string Url, string Ext, YtCaptionKind Kind)
{
    public string Label => Kind switch
    {
        YtCaptionKind.AutoOriginal => $"{Name} (자동 생성)",
        YtCaptionKind.AutoTranslated => $"{Name} (자동 번역)",
        _ => Name,
    };
}

/// <summary>오디오 트랙 하나(언어별로 가장 좋은 음질 한 개).</summary>
public sealed record YtAudioTrack(string Key, string Label, YtFormat Format, bool IsOriginal);

/// <summary>화질 하나 (예: 1080p60). Format 은 그 화질에서 고른 실제 영상 형식.</summary>
public sealed record YtQuality(int Height, double Fps, YtFormat Format)
{
    public string Label => $"{Height}p" + (Fps > 32 ? ((int)Math.Round(Fps)).ToString() : "") + (Height >= 2160 ? " 4K" : Height >= 1440 ? " HD" : Height >= 720 ? " HD" : "");
}

public sealed record YtVideo(
    string Id, string Title, double DurationSec, bool IsLive, string? Language, string? Uploader,
    string? UserAgent, IReadOnlyList<YtFormat> Formats, IReadOnlyList<YtCaption> Captions)
{
    /// <summary>유튜브 HLS 목록 주소(영상 · 소리를 한 묶음으로, 짧은 조각으로 보냄). 있으면 이걸로 재생한다.</summary>
    public string? HlsManifest { get; init; }
    /// <summary>스트림을 받을 때 보내야 하는 Referer (유튜브 말고 일부 사이트).</summary>
    public string? Referer { get; init; }
    /// <summary>장면 미리보기 그림 (진행 막대 위 미리보기용). 없으면 null.</summary>
    public YtStoryboard? Storyboard { get; init; }
    /// <summary>조회수 · 올린 때 · 좋아요 · 설명 등 (영상 정보 칸용). 사이트가 주지 않은 값은 null.</summary>
    public YtDetails Details { get; init; } = YtDetails.Empty;
}

/// <summary>yt-dlp 가 알려 준 영상의 부가 정보. 없는 값은 null.</summary>
public sealed record YtDetails(
    long? ViewCount, long? LikeCount, long? CommentCount, long? FollowerCount,
    DateTimeOffset? Uploaded, bool UploadedHasTime, string? Description)
{
    public static readonly YtDetails Empty = new(null, null, null, null, null, false, null);
}

/// <summary>실제로 재생할 영상 + (따로 오는) 소리.</summary>
public sealed record YtChoice(YtFormat Video, YtFormat? Audio);

/// <summary>yt-dlp -j 출력(JSON)을 읽는다.</summary>
public static class YtParser
{
    public static YtVideo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        string? ua = null, hls = null, referer = null;
        var formats = new List<YtFormat>();
        var boards = new List<YtStoryboard>();
        if (root.TryGetProperty("formats", out var fs) && fs.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in fs.EnumerateArray())
            {
                var url = Str(f, "url");
                var proto = Str(f, "protocol") ?? "https";
                if (proto is "mhtml" && ReadStoryboard(f) is { } sb) boards.Add(sb);   // 장면 미리보기 그림
                if (url == null || proto is "mhtml") continue;   // 미리보기 그림(storyboard) 등은 뺀다
                if (hls == null && proto.StartsWith("m3u8", StringComparison.Ordinal) && Str(f, "manifest_url") is { } mu) hls = mu;
                formats.Add(new YtFormat(
                    Str(f, "format_id") ?? "", url, proto, Str(f, "vcodec"), Str(f, "acodec"),
                    Int(f, "width"), Int(f, "height"), Num(f, "fps"), Num(f, "tbr"), Num(f, "abr"),
                    Str(f, "language"), Int(f, "language_preference"), Str(f, "format_note")));
                if (f.TryGetProperty("http_headers", out var hh) && hh.ValueKind == JsonValueKind.Object)
                {
                    ua ??= Str(hh, "User-Agent");
                    referer ??= Str(hh, "Referer");   // 유튜브 말고 일부 사이트는 Referer 가 있어야 스트림을 준다
                }
            }
        }
        // formats 가 없고 주소 하나만 있는 경우
        if (formats.Count == 0 && Str(root, "url") is { } single)
            formats.Add(new YtFormat("0", single, Str(root, "protocol") ?? "https", Str(root, "vcodec") ?? "unknown", Str(root, "acodec") ?? "unknown",
                Int(root, "width"), Int(root, "height"), Num(root, "fps"), 0, 0, null, 0, null));
        if (formats.Count == 0) return null;

        var captions = new List<YtCaption>();
        ReadCaptions(root, "subtitles", auto: false, captions);
        ReadCaptions(root, "automatic_captions", auto: true, captions);

        return new YtVideo(
            Str(root, "id") ?? "", Str(root, "title") ?? "YouTube", Num(root, "duration"),
            root.TryGetProperty("is_live", out var l) && l.ValueKind == JsonValueKind.True,
            Str(root, "language"), Str(root, "uploader") ?? Str(root, "channel"), ua, formats, captions)
        { HlsManifest = hls, Referer = referer, Storyboard = YtStoryboard.PickBest(boards), Details = ReadDetails(root) };
    }

    /// <summary>조회수 · 좋아요 · 댓글 · 구독자 · 올린 때 · 설명.</summary>
    private static YtDetails ReadDetails(JsonElement root)
    {
        DateTimeOffset? up = null; bool hasTime = false;
        if (Long(root, "timestamp") is { } ts && ts > 0) { up = DateTimeOffset.FromUnixTimeSeconds(ts); hasTime = true; }
        else if (Str(root, "upload_date") is { Length: 8 } d && DateTime.TryParseExact(d, "yyyyMMdd",
                     System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
            up = new DateTimeOffset(day, TimeSpan.Zero);
        return new YtDetails(Long(root, "view_count"), Long(root, "like_count"), Long(root, "comment_count"),
            Long(root, "channel_follower_count"), up, hasTime, Str(root, "description"));
    }

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (long)d : null;

    /// <summary>yt-dlp 의 storyboard 형식(sb0 …): 칸 크기 · 행 · 열 · fps · 그림 조각(주소, 길이).</summary>
    private static YtStoryboard? ReadStoryboard(JsonElement f)
    {
        if (!f.TryGetProperty("fragments", out var frs) || frs.ValueKind != JsonValueKind.Array) return null;
        var imgs = new List<YtStoryboardImage>();
        foreach (var fr in frs.EnumerateArray())
            if (Str(fr, "url") is { } u) imgs.Add(new YtStoryboardImage(u, Num(fr, "duration")));
        int w = Int(f, "width"), h = Int(f, "height"), rows = Int(f, "rows"), cols = Int(f, "columns");
        double fps = Num(f, "fps");
        if (imgs.Count == 0 || w <= 0 || h <= 0 || rows <= 0 || cols <= 0 || fps <= 0) return null;
        return new YtStoryboard(w, h, rows, cols, fps, imgs);
    }

    private static void ReadCaptions(JsonElement root, string prop, bool auto, List<YtCaption> list)
    {
        if (!root.TryGetProperty(prop, out var subs) || subs.ValueKind != JsonValueKind.Object) return;
        foreach (var lang in subs.EnumerateObject())
        {
            if (lang.Name == "live_chat" || lang.Value.ValueKind != JsonValueKind.Array) continue;
            // 읽기 쉬운 형식 순서: srv1(단순 XML) → vtt
            JsonElement? pick = null;
            string? name = null;
            foreach (var ext in new[] { "srv1", "vtt" })
            {
                foreach (var e in lang.Value.EnumerateArray())
                {
                    name ??= Str(e, "name");
                    if (pick == null && Str(e, "ext") == ext && Str(e, "url") != null) pick = e;
                }
                if (pick != null) break;
            }
            if (pick is not { } p) continue;

            var code = lang.Name;
            var kind = !auto ? YtCaptionKind.Manual
                : code.EndsWith("-orig", StringComparison.Ordinal) ? YtCaptionKind.AutoOriginal
                : YtCaptionKind.AutoTranslated;
            var baseCode = kind == YtCaptionKind.AutoOriginal ? code[..^5] : code;
            list.Add(new YtCaption(baseCode, Languages.Name(baseCode, name), Str(p, "url")!, Str(p, "ext")!, kind));
        }
    }

    internal static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (int)d : 0;

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}

// ============================================================================
// 화질 · 오디오 · 자막 고르기
// ============================================================================

public static class YtPick
{
    /// <summary>
    /// 같은 화질이면 어떤 코덱을 먼저 고를지. H.264 → VP9 → AV1 순서:
    /// 하드웨어 디코딩이 잘 되는 순서다(4K 는 H.264 가 없어서 자연히 VP9).
    /// </summary>
    private static int CodecRank(YtFormat f) => f.CodecName switch { "H.264" => 3, "VP9" => 2, "AV1" => 1, _ => 0 };

    private static IEnumerable<YtFormat> VideoCandidates(YtVideo v)
    {
        // 생방송은 영상+소리가 합쳐진 HLS 만 있다.
        if (v.IsLive) return v.Formats.Where(f => f.HasVideo && f.HasAudio);
        var separate = v.Formats.Where(f => f.HasVideo && !f.HasAudio && !f.IsHls).ToList();
        if (separate.Count > 0) return separate;
        return v.Formats.Where(f => f.HasVideo);
    }

    /// <summary>고를 수 있는 화질 목록 (높은 화질부터). 화질마다 가장 알맞은 형식 하나.</summary>
    public static IReadOnlyList<YtQuality> Qualities(YtVideo v) =>
        VideoCandidates(v)
            .Where(f => f.QualityHeight > 0)
            .GroupBy(f => (f.QualityHeight, Fps: Math.Round(f.Fps)))
            .Select(g => new YtQuality(g.Key.QualityHeight, g.Key.Fps,
                g.OrderByDescending(CodecRank).ThenByDescending(f => f.Tbr).First()))
            .OrderByDescending(q => q.Height).ThenByDescending(q => q.Fps)
            .ToList();

    /// <summary>
    /// 영상 형식을 고른다. maxHeight=0 이면 최고 화질. 그 높이 이하가 없으면 가장 낮은 화질.
    /// preferH264 면 H.264 가 있는 화질 중에서 고른다(오래된 PC 용).
    /// </summary>
    public static YtFormat? PickVideo(YtVideo v, int maxHeight, bool preferH264 = false)
    {
        var qs = Qualities(v);
        if (qs.Count == 0) return VideoCandidates(v).FirstOrDefault() ?? v.Formats.FirstOrDefault();
        IEnumerable<YtQuality> pool = qs;
        if (preferH264 && qs.Any(q => q.Format.CodecName == "H.264")) pool = qs.Where(q => q.Format.CodecName == "H.264");
        var list = pool.ToList();
        var fit = maxHeight > 0 ? list.FirstOrDefault(q => q.Height <= maxHeight) : list.FirstOrDefault();
        return (fit ?? list.Last()).Format;
    }

    /// <summary>오디오 트랙 목록. 언어마다(원음/더빙 구분) 가장 좋은 음질 하나. 원음이 맨 앞.</summary>
    public static IReadOnlyList<YtAudioTrack> AudioTracks(YtVideo v)
    {
        if (v.IsLive) return Array.Empty<YtAudioTrack>();
        var audio = v.Formats.Where(f => f.HasAudio && !f.HasVideo && !f.IsDrc && !f.IsHls).ToList();
        if (audio.Count == 0) audio = v.Formats.Where(f => f.HasAudio && !f.HasVideo && !f.IsHls).ToList();   // DRC 만 있는 경우
        bool multi = audio.Select(f => f.Language ?? "").Distinct().Count() > 1;
        return audio
            .GroupBy(f => (Lang: f.Language ?? "", f.IsOriginal))
            .Select(g =>
            {
                var best = g.OrderByDescending(f => f.Abr).ThenBy(f => f.ACodec == "opus" ? 0 : 1).First();
                var lang = g.Key.Lang;
                string label = !multi ? "기본"
                    : (lang.Length == 0 ? "기본" : Languages.Name(lang, null)) + (g.Key.IsOriginal ? " (원음)" : " (더빙)");
                return new YtAudioTrack(lang + (g.Key.IsOriginal ? "*" : ""), label, best, g.Key.IsOriginal || !multi);
            })
            .OrderByDescending(t => t.IsOriginal).ThenBy(t => t.Label, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// 오디오를 고른다. preferredLang 이 비었으면 원음. 그 언어 더빙이 없으면 원음 → 기본 표시 트랙 순.
    /// </summary>
    public static YtAudioTrack? PickAudio(YtVideo v, string? preferredLang)
    {
        var tracks = AudioTracks(v);
        if (tracks.Count == 0) return null;
        if (!string.IsNullOrEmpty(preferredLang))
        {
            var byLang = tracks.FirstOrDefault(t => Languages.Same(t.Format.Language, preferredLang));
            if (byLang != null) return byLang;
        }
        return tracks.FirstOrDefault(t => t.IsOriginal)
            ?? tracks.FirstOrDefault(t => t.Format.Note?.Contains("default", StringComparison.OrdinalIgnoreCase) ?? false)
            ?? tracks[0];
    }

    public static YtChoice? Choose(YtVideo v, int maxHeight, bool preferH264, string? audioLang)
    {
        var video = PickVideo(v, maxHeight, preferH264);
        if (video == null) return null;
        var audio = video.HasAudio ? null : PickAudio(v, audioLang)?.Format;
        return new YtChoice(video, audio);
    }

    /// <summary>사람이 올린 자막 + 자동 생성 자막 (자동 번역 제외). 자막 메뉴 첫 화면에 보이는 것.</summary>
    public static IReadOnlyList<YtCaption> MainCaptions(YtVideo v) =>
        v.Captions.Where(c => c.Kind != YtCaptionKind.AutoTranslated).ToList();

    /// <summary>자동 번역할 수 있는 언어들. 한국어·영어를 맨 위에.</summary>
    public static IReadOnlyList<YtCaption> TranslatedCaptions(YtVideo v) =>
        v.Captions.Where(c => c.Kind == YtCaptionKind.AutoTranslated)
            .OrderBy(c => Languages.Same(c.Lang, "ko") ? 0 : Languages.Same(c.Lang, "en") ? 1 : 2)
            .ThenBy(c => c.Name, StringComparer.CurrentCulture)
            .ToList();

    /// <summary>
    /// 처음 재생할 때 켤 자막. mode 0=끔, 1=내 언어(lang) — 사람이 올린 자막, 없으면 자동 번역,
    /// 2=영상 원래 언어 — 사람이 올린 자막, 없으면 자동 생성.
    /// </summary>
    public static YtCaption? PickCaption(YtVideo v, int mode, string lang)
    {
        if (mode == 1)
            return v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.Manual && Languages.Same(c.Lang, lang))
                ?? v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.AutoOriginal && Languages.Same(c.Lang, lang))
                ?? v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.AutoTranslated && Languages.Same(c.Lang, lang));
        if (mode == 2)
        {
            var orig = v.Language ?? v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.AutoOriginal)?.Lang;
            return v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.Manual && orig != null && Languages.Same(c.Lang, orig))
                ?? v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.AutoOriginal)
                ?? v.Captions.FirstOrDefault(c => c.Kind == YtCaptionKind.Manual);
        }
        return null;
    }
}

/// <summary>언어 코드 → 한국어 이름.</summary>
public static class Languages
{
    private static readonly Dictionary<string, string> Ko = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = "한국어", ["en"] = "영어", ["ja"] = "일본어", ["zh"] = "중국어", ["zh-Hans"] = "중국어(간체)",
        ["zh-Hant"] = "중국어(번체)", ["zh-CN"] = "중국어(간체)", ["zh-TW"] = "중국어(번체)", ["es"] = "스페인어",
        ["fr"] = "프랑스어", ["de"] = "독일어", ["it"] = "이탈리아어", ["pt"] = "포르투갈어", ["ru"] = "러시아어",
        ["ar"] = "아랍어", ["hi"] = "힌디어", ["id"] = "인도네시아어", ["th"] = "태국어", ["vi"] = "베트남어",
        ["tr"] = "터키어", ["pl"] = "폴란드어", ["nl"] = "네덜란드어", ["uk"] = "우크라이나어", ["bn"] = "벵골어",
        ["ta"] = "타밀어", ["te"] = "텔루구어", ["ml"] = "말라얄람어", ["uz"] = "우즈베크어", ["ms"] = "말레이어",
        ["fil"] = "필리핀어", ["sv"] = "스웨덴어", ["fi"] = "핀란드어", ["no"] = "노르웨이어", ["da"] = "덴마크어",
        ["el"] = "그리스어", ["he"] = "히브리어", ["iw"] = "히브리어", ["cs"] = "체코어", ["hu"] = "헝가리어", ["ro"] = "루마니아어",
    };

    /// <summary>"ko" → "한국어", "pt-BR" → "포르투갈어 (BR)". 모르면 yt-dlp 가 준 이름이나 코드 그대로.</summary>
    public static string Name(string code, string? fallback)
    {
        if (Ko.TryGetValue(code, out var n)) return n;
        int dash = code.IndexOf('-');
        if (dash > 0 && Ko.TryGetValue(code[..dash], out var b)) return $"{b} ({code[(dash + 1)..]})";
        return string.IsNullOrWhiteSpace(fallback) ? code : fallback!;
    }

    /// <summary>"ko" 와 "ko-KR" 처럼 같은 언어인지.</summary>
    public static bool Same(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
        static string Base(string s) { int i = s.IndexOf('-'); return i > 0 ? s[..i] : s; }
        // zh-Hans / zh-Hant 는 서로 다르게 본다.
        if (a.StartsWith("zh", StringComparison.OrdinalIgnoreCase) && b.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return false;
        return Base(a).Equals(Base(b), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>유튜브 자막 파일(srv1 XML, vtt)을 읽는다.</summary>
public static class YtCaptionParser
{
    public static List<SubtitleCue> Parse(string text, string ext)
    {
        var cues = ext == "srv1" ? ParseSrv1(text) : SubtitleParser.Parse(text, ".vtt");
        // 자동 자막은 앞 문장이 다음 문장과 겹쳐서 두 줄씩 쌓인다 → 다음 문장이 나오면 앞 문장을 끝낸다.
        var sorted = cues.OrderBy(c => c.Start).ToList();
        for (int i = 0; i + 1 < sorted.Count; i++)
            if (sorted[i].End > sorted[i + 1].Start && sorted[i + 1].Start > sorted[i].Start)
                sorted[i] = sorted[i] with { End = sorted[i + 1].Start };
        return sorted;
    }

    private static List<SubtitleCue> ParseSrv1(string xml)
    {
        var list = new List<SubtitleCue>();
        var doc = XDocument.Parse(xml);
        foreach (var t in doc.Descendants("text"))
        {
            if (!double.TryParse((string?)t.Attribute("start"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var start)) continue;
            double.TryParse((string?)t.Attribute("dur"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dur);
            if (dur <= 0) dur = 2;
            // 유튜브는 &amp;#39; 처럼 두 번 감싸서 보낸다 → XML 해석 뒤 HTML 한 번 더 푼다.
            var s = WebUtility.HtmlDecode(t.Value).Replace("\r\n", "\n").Trim();
            s = Regex.Replace(s, "<[^>]+>", "");
            if (s.Length == 0) continue;
            list.Add(new SubtitleCue((long)(start * 1000), (long)((start + dur) * 1000), s));
        }
        return list;
    }
}

// ============================================================================
// yt-dlp 실행 · 내려받기
// ============================================================================

/// <summary>
/// yt-dlp(공개 프로그램)로 유튜브 영상의 실제 스트림 주소를 얻는다.
/// yt-dlp.exe 는 처음 쓸 때 공식 GitHub 릴리스에서 받아 %LOCALAPPDATA%\VidPlay\tools 에 둔다.
/// </summary>
public static class YtDlp
{
    public const string DownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";

    public static string ToolsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VidPlay", "tools");

    public static string ExePath => Path.Combine(ToolsDir, "yt-dlp.exe");
    private static string UpdateStampPath => Path.Combine(ToolsDir, "yt-dlp.updated");

    public static bool IsInstalled => File.Exists(ExePath);

    /// <summary>yt-dlp.exe 를 공식 GitHub 릴리스에서 내려받는다. progress 는 0~1.</summary>
    public static async Task DownloadAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ToolsDir);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VidPlay/1.0");
        using var resp = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? 0;

        var tmp = ExePath + ".part";
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(tmp))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        if (new FileInfo(tmp).Length < 1_000_000) { File.Delete(tmp); throw new IOException("yt-dlp 파일이 올바르지 않습니다"); }
        File.Move(tmp, ExePath, overwrite: true);
        File.WriteAllText(UpdateStampPath, DateTime.UtcNow.ToString("o"));
    }

    /// <summary>
    /// 영상 정보를 얻는다. 실패하면 yt-dlp 를 최신으로 바꾼 뒤 한 번 더 해 본다
    /// (유튜브가 바뀌어 옛 yt-dlp 가 막히는 경우가 가장 흔하다).
    /// </summary>
    public static async Task<YtVideo> ResolveAsync(string url, CancellationToken ct = default)
    {
        var first = await RunAsync(ResolveArgs(url), TimeSpan.FromSeconds(90), ct);
        if (first.Code == 0 && TryParseLast(first.Out) is { } ok) return ok;

        if (await UpdateAsync(force: true, ct))
        {
            var second = await RunAsync(ResolveArgs(url), TimeSpan.FromSeconds(90), ct);
            if (second.Code == 0 && TryParseLast(second.Out) is { } ok2) return ok2;
            first = second;
        }
        throw new InvalidOperationException(ErrorMessage(first.Err));
    }

    /// <summary>하루에 한 번만 yt-dlp -U 로 최신판을 받는다. force 면 바로 한다. 실제로 실행했으면 true.</summary>
    public static async Task<bool> UpdateAsync(bool force, CancellationToken ct = default)
    {
        if (!IsInstalled) return false;
        try
        {
            if (!force && File.Exists(UpdateStampPath)
                && DateTime.TryParse(File.ReadAllText(UpdateStampPath), null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
                && DateTime.UtcNow - last < TimeSpan.FromDays(1))
                return false;
            File.WriteAllText(UpdateStampPath, DateTime.UtcNow.ToString("o"));
            var r = await RunAsync(new[] { "-U" }, TimeSpan.FromMinutes(3), ct);
            return r.Code == 0;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }

    /// <summary>자막 파일을 내려받아 읽는다. yt-dlp 가 준 주소를 그대로 쓴다.</summary>
    public static async Task<List<SubtitleCue>> FetchCaptionAsync(YtCaption c, string? userAgent, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        if (!string.IsNullOrEmpty(userAgent)) http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        using var resp = await http.GetAsync(c.Url, ct);
        if ((int)resp.StatusCode == 429)
            throw new InvalidOperationException("유튜브가 자막 요청을 잠시 막았습니다. 조금 뒤 다시 해 보세요");
        resp.EnsureSuccessStatusCode();
        var text = Encoding.UTF8.GetString(await resp.Content.ReadAsByteArrayAsync(ct));
        return YtCaptionParser.Parse(text, c.Ext);
    }

    /// <summary>yt-dlp 오류 출력에서 사용자에게 보여 줄 한 줄을 고른다.</summary>
    public static string ErrorMessage(string stderr)
    {
        var line = stderr.Split('\n').Select(s => s.Trim()).LastOrDefault(s => s.StartsWith("ERROR:", StringComparison.Ordinal));
        if (line == null) return "영상 정보를 가져오지 못했습니다";
        line = Regex.Replace(line, @"^ERROR:\s*(\[[^\]]+\]\s*)?([A-Za-z0-9_-]{11}:\s*)?", "");
        // 유튜브 말고 다른 사이트에서 흔한 것
        if (line.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase)) return "지원하지 않는 형식입니다";
        if (line.Contains("logged-in", StringComparison.OrdinalIgnoreCase) || line.Contains("login required", StringComparison.OrdinalIgnoreCase)
            || line.Contains("--cookies", StringComparison.Ordinal))
            return "로그인이 필요한 영상이라 재생할 수 없습니다";
        if (line.Contains("DRM", StringComparison.Ordinal)) return "복제 방지(DRM)가 걸린 영상이라 재생할 수 없습니다";
        if (line.Contains("Private video", StringComparison.OrdinalIgnoreCase)) return "비공개 영상입니다";
        if (line.Contains("Sign in to confirm your age", StringComparison.OrdinalIgnoreCase)) return "나이 확인이 필요한 영상이라 재생할 수 없습니다";
        if (line.Contains("members-only", StringComparison.OrdinalIgnoreCase)) return "회원 전용 영상입니다";
        if (line.Contains("Video unavailable", StringComparison.OrdinalIgnoreCase)) return "볼 수 없는 영상입니다";
        if (line.Contains("not a bot", StringComparison.OrdinalIgnoreCase)) return "유튜브가 잠시 요청을 막았습니다. 조금 뒤 다시 해 보세요";
        return line.Length > 120 ? line[..120] + "…" : line;
    }

    private static string[] ResolveArgs(string url) => new[]
    {
        "--no-playlist", "--no-warnings", "--no-progress", "--ignore-config", "-j", url,
    };

    private static YtVideo? TryParseLast(string stdout)
    {
        var line = stdout.Split('\n').Select(s => s.Trim()).LastOrDefault(s => s.StartsWith('{'));
        if (line == null) return null;
        try { return YtParser.Parse(line); } catch (JsonException) { return null; }
    }

    private static async Task<(int Code, string Out, string Err)> RunAsync(IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = ToolsDir,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("yt-dlp 를 실행하지 못했습니다");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw;
            return (-1, "", "ERROR: 시간이 너무 오래 걸려 멈췄습니다");
        }
        return (p.ExitCode, await outTask, await errTask);
    }
}
