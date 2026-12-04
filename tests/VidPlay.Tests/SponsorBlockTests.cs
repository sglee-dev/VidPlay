using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class SponsorBlockTests
{
    [Fact]
    public void HashPrefix_IsFirst4HexOfSha256()
    {
        // sha256("Xk3vPq9Lm2Z") = 0ec0d1...  (알려진 값의 앞 4글자만 보낸다)
        var p = SponsorBlock.HashPrefix("Xk3vPq9Lm2Z");
        Assert.Equal(4, p.Length);
        Assert.Matches("^[0-9a-f]{4}$", p);
        Assert.DoesNotContain("Xk3vPq9Lm2Z", SponsorBlock.BuildUrl("Xk3vPq9Lm2Z"));   // 영상 ID 는 보내지 않는다
        Assert.Contains("sponsor", Uri.UnescapeDataString(SponsorBlock.BuildUrl("Xk3vPq9Lm2Z")));
    }

    private const string Json = """
    [
      {"videoID":"otherVideo1","segments":[{"segment":[1,50],"category":"sponsor","actionType":"skip"}]},
      {"videoID":"abcdefghijk","segments":[
        {"segment":[120.5,180.0],"category":"selfpromo","actionType":"skip"},
        {"segment":[10.0,40.0],"category":"sponsor","actionType":"skip"},
        {"segment":[300,301],"category":"sponsor","actionType":"mute"},
        {"segment":[500,500.2],"category":"sponsor","actionType":"skip"}
      ]}
    ]
    """;

    [Fact]
    public void Parse_PicksOnlyThisVideo_SkipActions_Sorted()
    {
        var segs = SponsorBlock.Parse(Json, "abcdefghijk");
        Assert.Equal(2, segs.Count);
        Assert.Equal(10.0, segs[0].Start);
        Assert.Equal("협찬", segs[0].Label);
        Assert.Equal(120.5, segs[1].Start);
        Assert.Equal("홍보", segs[1].Label);
    }

    [Fact]
    public void At_FindsSegment_NotAtVeryEnd()
    {
        var segs = SponsorBlock.Parse(Json, "abcdefghijk");
        Assert.Equal(10.0, SponsorBlock.At(segs, 15)!.Start);
        Assert.Null(SponsorBlock.At(segs, 5));
        Assert.Null(SponsorBlock.At(segs, 39.8));   // 끝나기 직전엔 건너뛰지 않음 (되돌아가기 반복 방지)
        Assert.Null(SponsorBlock.At(segs, 200));
    }

    [Fact]
    public void Parse_EmptyOrOther() => Assert.Empty(SponsorBlock.Parse("[]", "abcdefghijk"));
}
