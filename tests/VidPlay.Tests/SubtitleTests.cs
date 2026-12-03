using System.Text;
using VidPlay.Core.Subtitles;
using Xunit;

namespace VidPlay.Tests;

public class SubtitleTests
{
    [Fact]
    public void Srt()
    {
        var cues = SubtitleParser.Parse("1\r\n00:00:01,500 --> 00:00:03,000\r\n안녕하세요\r\n<i>두 번째 줄</i>\r\n\r\n2\r\n00:01:00,000 --> 00:01:02,250\r\nBye\r\n", ".srt");
        Assert.Equal(2, cues.Count);
        Assert.Equal(1500, cues[0].Start);
        Assert.Equal(3000, cues[0].End);
        Assert.Equal("안녕하세요\n두 번째 줄", cues[0].Text);
        Assert.Equal(62250, cues[1].End);
    }

    [Fact]
    public void Vtt()
    {
        var cues = SubtitleParser.Parse("WEBVTT\n\n00:05.000 --> 00:06.500 align:start\nHello\n", ".vtt");
        Assert.Single(cues);
        Assert.Equal(5000, cues[0].Start);
        Assert.Equal("Hello", cues[0].Text);
    }

    [Fact]
    public void Sami_PrefersKorean_AndClearsOnNbsp()
    {
        var smi = """
        <SAMI><BODY>
        <SYNC Start=1000><P Class=ENCC>Hello<P Class=KRCC>안녕<br>하세요
        <SYNC Start=3000><P Class=KRCC>&nbsp;
        <SYNC Start=5000><P Class=KRCC>다음
        </BODY></SAMI>
        """;
        var cues = SubtitleParser.Parse(smi, ".smi");
        Assert.Equal(2, cues.Count);
        Assert.Equal("안녕\n하세요", cues[0].Text);
        Assert.Equal(3000, cues[0].End);
        Assert.Equal(5000, cues[1].Start);
    }

    [Fact]
    public void Ass()
    {
        var ass = "[Script Info]\nTitle: x\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:02.00,0:00:04.50,Default,,0,0,0,,{\\b1}굵게, 쉼표\\N둘째\n";
        var cues = SubtitleParser.Parse(ass, ".ass");
        Assert.Single(cues);
        Assert.Equal(2000, cues[0].Start);
        Assert.Equal(4500, cues[0].End);
        Assert.Equal("굵게, 쉼표\n둘째", cues[0].Text);
    }

    [Fact]
    public void TextAt_FindsActiveCue()
    {
        var t = new SubtitleTrack("x", new[] { new SubtitleCue(1000, 2000, "A"), new SubtitleCue(3000, 4000, "B") });
        Assert.Equal("", t.TextAt(500));
        Assert.Equal("A", t.TextAt(1500));
        Assert.Equal("", t.TextAt(2500));
        Assert.Equal("B", t.TextAt(3999));
    }

    [Fact]
    public void ReadText_DetectsCp949()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(949).GetBytes("한글 자막");
        Assert.Equal("한글 자막", SubtitleParser.ReadText(bytes));
        Assert.Equal("한글 자막", SubtitleParser.ReadText(Encoding.UTF8.GetBytes("한글 자막")));
    }

    [Fact]
    public void FindSidecars_MatchesSameName_KoreanFirst()
    {
        var dir = Directory.CreateTempSubdirectory("vidplay-test").FullName;
        try
        {
            foreach (var f in new[] { "movie.mkv", "movie.en.srt", "movie.ko.srt", "movie.smi", "other.srt" })
                File.WriteAllText(Path.Combine(dir, f), "");
            var found = SubtitleParser.FindSidecars(Path.Combine(dir, "movie.mkv")).Select(Path.GetFileName).ToList();
            Assert.Equal(3, found.Count);
            Assert.Equal("movie.ko.srt", found[0]);
            Assert.DoesNotContain("other.srt", found);
        }
        finally { Directory.Delete(dir, true); }
    }
}
