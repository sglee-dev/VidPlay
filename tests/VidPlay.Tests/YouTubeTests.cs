using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class YouTubeLinkTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/watch?feature=share&v=aqz-KE-bpKQ&t=30s", "aqz-KE-bpKQ")]
    [InlineData("https://youtube.com/watch?v=aqz-KE-bpKQ&list=PL123", "aqz-KE-bpKQ")]
    [InlineData("https://m.youtube.com/watch?v=aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://music.youtube.com/watch?v=aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://youtu.be/aqz-KE-bpKQ?si=abc", "aqz-KE-bpKQ")]
    [InlineData("youtu.be/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/shorts/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube.com/live/aqz-KE-bpKQ?feature=shared", "aqz-KE-bpKQ")]
    [InlineData("https://www.youtube-nocookie.com/embed/aqz-KE-bpKQ", "aqz-KE-bpKQ")]
    public void TryGetVideoId_Recognizes(string url, string expected)
    {
        Assert.True(YouTubeLink.TryGetVideoId(url, out var id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/@channel")]
    [InlineData("https://www.youtube.com/playlist?list=PL123")]
    [InlineData("https://www.youtube.com/watch?v=short")]
    [InlineData("https://notyoutube.com/watch?v=aqz-KE-bpKQ")]
    [InlineData("ftp://youtu.be/aqz-KE-bpKQ")]
    [InlineData(@"C:\videos\movie.mp4")]
    [InlineData("")]
    [InlineData(null)]
    public void TryGetVideoId_Rejects(string? url) => Assert.False(YouTubeLink.TryGetVideoId(url, out _));

    [Fact]
    public void FindAll_PicksLinksFromText_AndDropsDuplicates()
    {
        var text = "이거 봐 https://youtu.be/aqz-KE-bpKQ\r\n그리고 <https://www.youtube.com/watch?v=Xk3vPq9Lm2Z&t=1>\n"
                   + "또 https://www.youtube.com/watch?v=aqz-KE-bpKQ 끝";
        Assert.Equal(new[]
        {
            "https://www.youtube.com/watch?v=aqz-KE-bpKQ",
            "https://www.youtube.com/watch?v=Xk3vPq9Lm2Z",
        }, YouTubeLink.FindAll(text));
    }

    [Fact]
    public void FindAll_NoLinks() => Assert.Empty(YouTubeLink.FindAll("그냥 글입니다 https://example.com"));

    [Fact]
    public void IsYouTubeUrl()
    {
        Assert.True(YouTubeLink.IsYouTubeUrl("https://www.youtube.com/watch?v=aqz-KE-bpKQ"));
        Assert.False(YouTubeLink.IsYouTubeUrl(@"D:\a\youtube.com\watch.mp4"));
    }
}

public class YtPickTests
{
    // 실제 yt-dlp 출력을 줄인 것: 4K 는 VP9/AV1 만, 1080p 는 H.264/VP9/AV1, 원음 영어 + 한국어 더빙.
    private const string Json = """
    {"id":"abcdefghijk","title":"테스트 영상","duration":635,"is_live":false,"language":"en","uploader":"채널",
     "formats":[
      {"format_id":"sb0","protocol":"mhtml","url":"https://sb","vcodec":"none","acodec":"none"},
      {"format_id":"140-0","protocol":"https","url":"https://a/ko-aac","vcodec":"none","acodec":"mp4a.40.2","abr":129.4,"language":"ko","language_preference":-1,"format_note":"Korean, medium"},
      {"format_id":"251-0","protocol":"https","url":"https://a/ko-opus","vcodec":"none","acodec":"opus","abr":131.6,"language":"ko","language_preference":-1,"format_note":"Korean, medium"},
      {"format_id":"140-1","protocol":"https","url":"https://a/en-aac","vcodec":"none","acodec":"mp4a.40.2","abr":129.4,"language":"en","language_preference":10,"format_note":"English original (default), medium"},
      {"format_id":"251-1","protocol":"https","url":"https://a/en-opus","vcodec":"none","acodec":"opus","abr":129.3,"language":"en","language_preference":10,"format_note":"English original (default), medium"},
      {"format_id":"251-drc","protocol":"https","url":"https://a/en-drc","vcodec":"none","acodec":"opus","abr":140,"language":"en","language_preference":10,"format_note":"English original (default), medium, DRC"},
      {"format_id":"233-1","protocol":"m3u8_native","url":"https://hls/audio","vcodec":"none","language":"en","format_note":"English - original"},
      {"format_id":"136","protocol":"https","url":"https://v/720-h264","vcodec":"avc1.4D401F","acodec":"none","width":1280,"height":720,"fps":30,"tbr":1200},
      {"format_id":"299","protocol":"https","url":"https://v/1080-h264","vcodec":"avc1.64002A","acodec":"none","width":1920,"height":1080,"fps":60,"tbr":3247},
      {"format_id":"303","protocol":"https","url":"https://v/1080-vp9","vcodec":"vp9","acodec":"none","width":1920,"height":1080,"fps":60,"tbr":2127},
      {"format_id":"312","protocol":"m3u8_native","url":"https://hls/1080","vcodec":"avc1.64002A","acodec":"none","width":1920,"height":1080,"fps":60,"tbr":7417},
      {"format_id":"315","protocol":"https","url":"https://v/2160-vp9","vcodec":"vp9","acodec":"none","width":3840,"height":2160,"fps":60,"tbr":17174,
       "http_headers":{"User-Agent":"UA/1"}},
      {"format_id":"401","protocol":"https","url":"https://v/2160-av1","vcodec":"av01.0.13M.08","acodec":"none","width":3840,"height":2160,"fps":60,"tbr":8981}
     ],
     "subtitles":{"en":[{"ext":"json3","url":"https://c/en.json3","name":"English"},{"ext":"srv1","url":"https://c/en.srv1","name":"English"}],
                  "live_chat":[{"ext":"json","url":"https://chat"}]},
     "automatic_captions":{"en-orig":[{"ext":"srv1","url":"https://c/auto-en","name":"English (Original)"}],
                           "ko":[{"ext":"vtt","url":"https://c/tr-ko.vtt","name":"Korean"},{"ext":"srv1","url":"https://c/tr-ko","name":"Korean"}],
                           "ja":[{"ext":"srv1","url":"https://c/tr-ja","name":"Japanese"}]}}
    """;

    private static YtVideo V => YtParser.Parse(Json)!;

    [Fact]
    public void Parse_ReadsBasics()
    {
        var v = V;
        Assert.Equal("테스트 영상", v.Title);
        Assert.Equal(635, v.DurationSec);
        Assert.Equal("en", v.Language);
        Assert.Equal("UA/1", v.UserAgent);
        Assert.DoesNotContain(v.Formats, f => f.Id == "sb0");   // 미리보기 그림은 뺀다
    }

    [Fact]
    public void Qualities_HighestFirst_OneFormatEach_PrefersH264AtSameHeight()
    {
        var qs = YtPick.Qualities(V);
        Assert.Equal(new[] { "2160p60 4K", "1080p60 HD", "720p HD" }, qs.Select(q => q.Label));
        Assert.Equal("https://v/2160-vp9", qs[0].Format.Url);    // 4K: AV1 보다 VP9
        Assert.Equal("https://v/1080-h264", qs[1].Format.Url);   // 1080p: H.264 (HLS 는 빼고)
    }

    [Fact]
    public void PickVideo_Best_And_Limited()
    {
        Assert.Equal("https://v/2160-vp9", YtPick.PickVideo(V, 0)!.Url);
        Assert.Equal("https://v/1080-h264", YtPick.PickVideo(V, 1440)!.Url);
        Assert.Equal("https://v/720-h264", YtPick.PickVideo(V, 720)!.Url);
        Assert.Equal("https://v/720-h264", YtPick.PickVideo(V, 360)!.Url);   // 더 낮은 게 없으면 가장 낮은 것
        Assert.Equal("https://v/1080-h264", YtPick.PickVideo(V, 0, preferH264: true)!.Url);
    }

    [Fact]
    public void AudioTracks_OriginalFirst_BestPerLanguage_NoDrcNoHls()
    {
        var tracks = YtPick.AudioTracks(V);
        Assert.Equal(2, tracks.Count);
        Assert.Equal("영어 (원음)", tracks[0].Label);
        Assert.Equal("https://a/en-aac", tracks[0].Format.Url);   // DRC(140kbps)는 원음이 아니라 제외
        Assert.Equal("한국어 (더빙)", tracks[1].Label);
        Assert.Equal("https://a/ko-opus", tracks[1].Format.Url);  // 더 높은 음질
    }

    [Fact]
    public void PickAudio_OriginalByDefault_OrPreferredDub()
    {
        Assert.Equal("https://a/en-aac", YtPick.PickAudio(V, null)!.Format.Url);
        Assert.Equal("https://a/ko-opus", YtPick.PickAudio(V, "ko")!.Format.Url);
        Assert.Equal("https://a/en-aac", YtPick.PickAudio(V, "fr")!.Format.Url);   // 없는 언어면 원음
    }

    [Fact]
    public void Choose_BestVideoPlusOriginalAudio()
    {
        var c = YtPick.Choose(V, 0, false, null)!;
        Assert.Equal("https://v/2160-vp9", c.Video.Url);
        Assert.Equal("https://a/en-aac", c.Audio!.Url);
    }

    [Fact]
    public void Captions_SplitIntoMainAndTranslated()
    {
        var main = YtPick.MainCaptions(V);
        Assert.Equal(new[] { "영어", "영어 (자동 생성)" }, main.Select(c => c.Label));
        Assert.Equal("https://c/en.srv1", main[0].Url);   // srv1 을 고른다
        var tr = YtPick.TranslatedCaptions(V);
        Assert.Equal(new[] { "한국어 (자동 번역)", "일본어 (자동 번역)" }, tr.Select(c => c.Label));
        Assert.Equal("https://c/tr-ko", tr[0].Url);
    }

    [Fact]
    public void PickCaption_Modes()
    {
        Assert.Null(YtPick.PickCaption(V, 0, "ko"));
        Assert.Equal("https://c/tr-ko", YtPick.PickCaption(V, 1, "ko")!.Url);    // 한국어 자막 없음 → 자동 번역
        Assert.Equal("https://c/en.srv1", YtPick.PickCaption(V, 1, "en")!.Url);  // 사람이 올린 자막 먼저
        Assert.Equal("https://c/en.srv1", YtPick.PickCaption(V, 2, "ko")!.Url);  // 원래 언어
    }

    [Fact]
    public void VerticalVideo_QualityUsesShortSide()
    {
        var v = YtParser.Parse("""
        {"title":"세로","formats":[
          {"format_id":"a","protocol":"https","url":"https://v/v1080","vcodec":"avc1.64","acodec":"none","width":1080,"height":1920,"fps":30},
          {"format_id":"b","protocol":"https","url":"https://a","vcodec":"none","acodec":"mp4a.40.2","abr":128}]}
        """)!;
        Assert.Equal("1080p HD", YtPick.Qualities(v)[0].Label);
        Assert.Equal("https://v/v1080", YtPick.PickVideo(v, 1080)!.Url);
        Assert.Equal("기본", YtPick.AudioTracks(v)[0].Label);
    }

    [Fact]
    public void Live_UsesCombinedStream()
    {
        var v = YtParser.Parse("""
        {"title":"live","is_live":true,"formats":[
          {"format_id":"95","protocol":"m3u8_native","url":"https://hls/720","vcodec":"avc1","acodec":"mp4a","width":1280,"height":720},
          {"format_id":"96","protocol":"m3u8_native","url":"https://hls/1080","vcodec":"avc1","acodec":"mp4a","width":1920,"height":1080}]}
        """)!;
        var c = YtPick.Choose(v, 0, false, null)!;
        Assert.Equal("https://hls/1080", c.Video.Url);
        Assert.Null(c.Audio);
    }
}

public class YtCaptionParserTests
{
    [Fact]
    public void Srv1_DecodesDoubleEscapedEntities()
    {
        const string xml = "<?xml version=\"1.0\" encoding=\"utf-8\" ?><transcript><text start=\"18.64\" dur=\"3.24\">We&amp;#39;re no strangers</text>"
                           + "<text start=\"22.64\" dur=\"4.32\">You know\nthe rules</text></transcript>";
        var cues = YtCaptionParser.Parse(xml, "srv1");
        Assert.Equal(2, cues.Count);
        Assert.Equal("We're no strangers", cues[0].Text);
        Assert.Equal(18640, cues[0].Start);
        Assert.Equal(21880, cues[0].End);
        Assert.Contains("the rules", cues[1].Text);
    }

    [Fact]
    public void OverlappingCues_AreTrimmed()
    {
        const string xml = """<transcript><text start="1" dur="5">하나</text><text start="3" dur="4">둘</text></transcript>""";
        var cues = YtCaptionParser.Parse(xml, "srv1");
        Assert.Equal(3000, cues[0].End);
    }
}

public class YtDlpTests
{
    [Theory]
    [InlineData("WARNING: x\nERROR: [youtube] aqz-KE-bpKQ: Private video. Sign in if you've been granted access", "비공개 영상입니다")]
    [InlineData("ERROR: [youtube] aqz-KE-bpKQ: Video unavailable", "볼 수 없는 영상입니다")]
    [InlineData("ERROR: [youtube] aqz-KE-bpKQ: Something odd", "Something odd")]
    [InlineData("", "영상 정보를 가져오지 못했습니다")]
    [InlineData("ERROR: Unsupported URL: https://example.com/x", "지원하지 않는 형식입니다")]
    [InlineData("ERROR: [vimeo] 123: The web client only works when logged-in. Use --cookies", "로그인이 필요한 영상이라 재생할 수 없습니다")]
    public void ErrorMessage(string stderr, string expected) => Assert.Equal(expected, YtDlp.ErrorMessage(stderr));

    [Theory]
    [InlineData("ko", null, "한국어")]
    [InlineData("pt-BR", null, "포르투갈어 (BR)")]
    [InlineData("xx", "Klingon", "Klingon")]
    public void LanguageNames(string code, string? fallback, string expected) => Assert.Equal(expected, Languages.Name(code, fallback));
}
