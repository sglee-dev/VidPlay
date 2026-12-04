using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class YtStoryboardTests
{
    // 유튜브 sb0 와 같은 모양: 3×3 칸, 약 4.96초마다 한 칸 (9칸 = 44.65초), 마지막 그림은 덜 참
    private static YtStoryboard Board() => new(320, 180, 3, 3, 0.2015748031496063,
        new[] { new YtStoryboardImage("a", 44.6484375), new YtStoryboardImage("b", 44.6484375), new YtStoryboardImage("c", 10.0) });

    [Theory]
    [InlineData(0.0, "a", 0, 0)]
    [InlineData(4.0, "a", 0, 0)]
    [InlineData(5.0, "a", 1, 0)]     // 두 번째 칸
    [InlineData(10.0, "a", 2, 0)]    // 셋째 칸 = 첫 줄 끝
    [InlineData(15.0, "a", 0, 1)]    // 둘째 줄 처음
    [InlineData(44.0, "a", 2, 2)]    // 마지막 칸
    [InlineData(45.0, "b", 0, 0)]    // 다음 그림
    [InlineData(95.0, "c", 1, 0)]    // 마지막 그림의 둘째 칸
    [InlineData(999.0, "c", 2, 0)]   // 끝을 넘으면 마지막 칸 (10초 = 4.96초 칸 3개 — 셋째는 조금만 참)
    [InlineData(-3.0, "a", 0, 0)]
    public void Locate_FindsImageAndCell(double sec, string url, int col, int row)
    {
        var r = Board().Locate(sec);
        Assert.NotNull(r);
        Assert.Equal((url, col, row), r!.Value);
    }

    [Fact]
    public void PickBest_PrefersLargestUpTo320()
    {
        var img = new[] { new YtStoryboardImage("x", 10) };
        var boards = new[]
        {
            new YtStoryboard(48, 27, 10, 10, 0.2, img),
            new YtStoryboard(160, 90, 5, 5, 0.2, img),
            new YtStoryboard(320, 180, 3, 3, 0.2, img),
            new YtStoryboard(640, 360, 2, 2, 0.2, img),
        };
        Assert.Equal(320, YtStoryboard.PickBest(boards)!.Width);
        Assert.Null(YtStoryboard.PickBest(Array.Empty<YtStoryboard>()));
    }

    [Fact]
    public void CellRect_LastSheetIsSmaller_UsesCellSize()
    {
        // 실제 Big Buck Bunny sb0: 320×180 칸, 3×3. 보통 그림 960×540, 마지막 그림은 640×180(2칸)
        var sb = new YtStoryboard(320, 180, 3, 3, 0.2, new[] { new YtStoryboardImage("x", 10) });
        Assert.Equal((320, 0, 320, 180), YtStoryboard.CellRect(sb, 1, 0, 640, 180));
        Assert.Equal((640, 360, 320, 180), YtStoryboard.CellRect(sb, 2, 2, 960, 540));
        Assert.Null(YtStoryboard.CellRect(sb, 2, 0, 640, 180));          // 그림 밖
        Assert.Equal((100, 60, 100, 60), YtStoryboard.CellRect(sb, 1, 1, 300, 180));   // 다른 배율이면 나눠서
    }

    [Fact]
    public void PickBest_VerticalVideo_PicksLargestCellNotWidest()
    {
        // 실제 세로 영상(2158×3840)의 목록: sb1 25×45, sb2 48×27, sb0 50×90
        var img = new[] { new YtStoryboardImage("x", 10) };
        var boards = new[]
        {
            new YtStoryboard(25, 45, 10, 10, 0.2, img),
            new YtStoryboard(48, 27, 10, 10, 0.2, img),
            new YtStoryboard(50, 90, 5, 5, 0.2, img),
        };
        var best = YtStoryboard.PickBest(boards)!;
        Assert.Equal((50, 90), (best.Width, best.Height));
    }

    [Fact]
    public void Parser_ReadsStoryboardFromYtDlpJson()
    {
        const string json = """
        {"id":"x","title":"t","duration":20,"formats":[
          {"format_id":"sb0","protocol":"mhtml","url":"https://i.ytimg.com/sb/x/M$M.jpg","width":320,"height":180,"rows":3,"columns":3,"fps":0.5,
           "fragments":[{"url":"https://i.ytimg.com/sb/x/M0.jpg","duration":18},{"url":"https://i.ytimg.com/sb/x/M1.jpg","duration":2}]},
          {"format_id":"18","protocol":"https","url":"https://v/18","vcodec":"avc1","acodec":"mp4a","width":640,"height":360}
        ]}
        """;
        var v = YtParser.Parse(json)!;
        Assert.NotNull(v.Storyboard);
        Assert.Equal(320, v.Storyboard!.Width);
        Assert.Equal(2, v.Storyboard.Images.Count);
        Assert.DoesNotContain(v.Formats, f => f.Id == "sb0");   // 재생 형식 목록에는 넣지 않는다
        Assert.Equal(("https://i.ytimg.com/sb/x/M1.jpg", 0, 0), v.Storyboard.Locate(19)!.Value);
    }
}
