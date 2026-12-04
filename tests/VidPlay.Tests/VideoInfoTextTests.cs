using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class VideoInfoTextTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(5200, "5,200")]
    [InlineData(22_000, "2.2만")]
    [InlineData(10_000, "1만")]
    [InlineData(110_659, "11만")]
    [InlineData(1_260_000, "126만")]
    [InlineData(23_630_947, "2,363만")]
    [InlineData(123_456_789, "1.2억")]
    [InlineData(2_500_000_000, "25억")]
    public void Count_KoreanUnits(long n, string expected) => Assert.Equal(expected, VideoInfoText.Count(n));

    [Fact]
    public void Ago_Units()
    {
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("방금", VideoInfoText.Ago(now.AddSeconds(-20), now));
        Assert.Equal("5분 전", VideoInfoText.Ago(now.AddMinutes(-5), now));
        Assert.Equal("14시간 전", VideoInfoText.Ago(now.AddHours(-14), now));
        Assert.Equal("3일 전", VideoInfoText.Ago(now.AddDays(-3), now));
        Assert.Equal("2개월 전", VideoInfoText.Ago(now.AddMonths(-2), now));
        Assert.Equal("12년 전", VideoInfoText.Ago(new DateTimeOffset(2014, 11, 10, 0, 0, 0, TimeSpan.Zero), now));
    }

    [Fact]
    public void Build_AllFields_KeepsLinksAsText()
    {
        var d = new YtDetails(23_630_947, 110_659, 5200, 1_260_000,
            DateTimeOffset.FromUnixTimeSeconds(1415628355), true,
            "UHD version.\nMore info: https://studio.blender.org/projects/big-buck-bunny/");
        var kst = TimeZoneInfo.CreateCustomTimeZone("KST", TimeSpan.FromHours(9), "KST", "KST");
        var text = VideoInfoText.Build(d, new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero), kst);
        var lines = text.Split(Environment.NewLine);
        Assert.Equal("조회수 2,363만회 · 2014. 11. 10. (12년 전)", lines[0]);
        Assert.Equal("좋아요 11만 · 댓글 5,200 · 구독자 126만", lines[1]);
        Assert.Equal("", lines[2]);
        Assert.Equal("UHD version.", lines[3]);
        Assert.Equal("More info: https://studio.blender.org/projects/big-buck-bunny/", lines[4]);
    }

    [Fact]
    public void Build_MissingFields_SkipsThem()
    {
        Assert.Equal("", VideoInfoText.Build(YtDetails.Empty, DateTimeOffset.UtcNow));
        var onlyDesc = new YtDetails(null, null, null, null, null, false, "hello");
        Assert.Equal("hello", VideoInfoText.Build(onlyDesc, DateTimeOffset.UtcNow));
        var viewsOnly = new YtDetails(1234, null, null, null, null, false, null);
        Assert.Equal("조회수 1,234회", VideoInfoText.Build(viewsOnly, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Parser_ReadsDetails()
    {
        const string json = """
        {"id":"aqz-KE-bpKQ","title":"t","duration":634,"view_count":23630947,"like_count":110659,"comment_count":5200,
         "channel_follower_count":1260000,"timestamp":1415628355,"upload_date":"20141110","description":"desc",
         "formats":[{"format_id":"18","url":"https://x/v","protocol":"https","vcodec":"avc1","acodec":"mp4a","width":640,"height":360}]}
        """;
        var v = YtParser.Parse(json)!;
        Assert.Equal(23_630_947, v.Details.ViewCount);
        Assert.Equal(1_260_000, v.Details.FollowerCount);
        Assert.True(v.Details.UploadedHasTime);
        Assert.Equal(1415628355, v.Details.Uploaded!.Value.ToUnixTimeSeconds());
        Assert.Equal("desc", v.Details.Description);
    }
}
