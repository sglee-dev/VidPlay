using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class HlsOneAudioTests
{
    // 유튜브 HLS 목록 모양(더빙 음성 2개, 음성 묶음 2개)을 줄인 것
    private const string Master =
        "#EXTM3U\n" +
        "#EXT-X-INDEPENDENT-SEGMENTS\n" +
        "#EXT-X-MEDIA:URI=\"https://m.example/a/en1\",TYPE=AUDIO,GROUP-ID=\"233\",LANGUAGE=\"en-US\",NAME=\"English - dubbed-auto\",DEFAULT=YES,AUTOSELECT=YES\n" +
        "#EXT-X-MEDIA:URI=\"https://m.example/a/ko1\",TYPE=AUDIO,GROUP-ID=\"233\",LANGUAGE=\"ko\",NAME=\"Korean - original\",DEFAULT=NO,AUTOSELECT=NO\n" +
        "#EXT-X-MEDIA:URI=\"a/en2\",TYPE=AUDIO,GROUP-ID=\"234\",LANGUAGE=\"en-US\",NAME=\"English - dubbed-auto\",DEFAULT=YES,AUTOSELECT=YES\n" +
        "#EXT-X-MEDIA:URI=\"a/ko2\",TYPE=AUDIO,GROUP-ID=\"234\",LANGUAGE=\"ko\",NAME=\"Korean - original\",DEFAULT=NO,AUTOSELECT=NO\n" +
        "#EXT-X-STREAM-INF:BANDWIDTH=252473,RESOLUTION=240x320,AUDIO=\"233\"\n" +
        "https://m.example/v/240\n" +
        "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=720x960,AUDIO=\"234\"\n" +
        "v/720\n";

    [Fact]
    public void Languages_AndMany()
    {
        Assert.Equal(new[] { "en-US", "ko" }, HlsOneAudio.AudioLanguages(Master));
        Assert.True(HlsOneAudio.HasManyAudio(Master));
        Assert.False(HlsOneAudio.HasManyAudio("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1\nv\n"));
    }

    /// <summary>언어를 정하지 않으면 원래 음성(original)만 남기고 기본으로, 상대 주소는 절대 주소로.</summary>
    [Fact]
    public void Rewrite_KeepsOriginal_ByDefault()
    {
        var r = HlsOneAudio.Rewrite(Master, null, "https://m.example/api/master.m3u8")!;
        Assert.DoesNotContain("LANGUAGE=\"en-US\"", r);
        Assert.Equal(2, r.Split('\n').Count(l => l.Contains("LANGUAGE=\"ko\"")));
        Assert.DoesNotContain("DEFAULT=NO", r);
        Assert.Contains("URI=\"https://m.example/api/a/ko2\"", r);
        Assert.Contains("\nhttps://m.example/api/v/720\n", r);
        Assert.Contains("\nhttps://m.example/v/240\n", r);
        Assert.Equal(new[] { "ko" }, HlsOneAudio.AudioLanguages(r));
    }

    [Fact]
    public void Rewrite_PicksChosenDub()
    {
        var r = HlsOneAudio.Rewrite(Master, "en", "https://m.example/api/master.m3u8")!;
        Assert.Equal(new[] { "en-US" }, HlsOneAudio.AudioLanguages(r));
    }

    /// <summary>자막 트랙을 빼고(SUBTITLES 속성도), 같은 해상도의 VP9 는 빼되 VP9 만 있는 더 높은 해상도는 남긴다.</summary>
    [Fact]
    public void Clean_DropsSubtitles_AndDuplicateVp9()
    {
        const string m =
            "#EXTM3U\n" +
            "#EXT-X-MEDIA:URI=\"https://m/a1\",TYPE=AUDIO,GROUP-ID=\"234\",NAME=\"Default\",DEFAULT=YES,AUTOSELECT=YES\n" +
            "#EXT-X-MEDIA:URI=\"https://m/s/ko\",TYPE=SUBTITLES,GROUP-ID=\"vtt\",LANGUAGE=\"ko\",NAME=\"Korean\",DEFAULT=NO,AUTOSELECT=YES\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=4484613,CODECS=\"avc1.640028,mp4a.40.2\",RESOLUTION=1080x1920,AUDIO=\"234\",SUBTITLES=\"vtt\",CLOSED-CAPTIONS=NONE\n" +
            "https://m/v/270\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=5730000,CODECS=\"vp09.00.40.08,mp4a.40.2\",RESOLUTION=1080x1920,AUDIO=\"234\",SUBTITLES=\"vtt\"\n" +
            "https://m/v/616\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=18599000,CODECS=\"vp09.00.50.08,mp4a.40.2\",RESOLUTION=2160x3840,AUDIO=\"234\",SUBTITLES=\"vtt\"\n" +
            "https://m/v/625\n";
        var r = HlsOneAudio.Clean(m, null, "https://m/master.m3u8");
        Assert.DoesNotContain("SUBTITLES", r);
        Assert.Contains("https://m/v/270", r);
        Assert.DoesNotContain("https://m/v/616", r);
        Assert.Contains("https://m/v/625", r);
        Assert.Contains("TYPE=AUDIO", r);
        Assert.Equal(2, r.Split('\n').Count(l => l.StartsWith("#EXT-X-STREAM-INF")));
    }

    [Fact]
    public void Rewrite_NoAudio_ReturnsNull() =>
        Assert.Null(HlsOneAudio.Rewrite("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1\nv\n", null, "https://x/m.m3u8"));
}
