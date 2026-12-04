using VidPlay.Core;
using VidPlay.Core.Update;
using Xunit;

namespace VidPlay.Tests;

public class MediaFormatsTests
{
    [Theory]
    [InlineData("a.MKV", true)]
    [InlineData(@"C:\x\movie.mp4", true)]
    [InlineData("song.flac", true)]
    [InlineData("notes.txt", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPlayable(string? path, bool expected) => Assert.Equal(expected, MediaFormats.IsPlayable(path));

    [Theory]
    [InlineData("a.srt", true)]
    [InlineData("a.ASS", true)]
    [InlineData("a.mp4", false)]
    public void IsSubtitle(string path, bool expected) => Assert.Equal(expected, MediaFormats.IsSubtitle(path));

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(-5, "0:00")]
    [InlineData(65_000, "1:05")]
    [InlineData(3_600_000, "1:00:00")]
    [InlineData(3_725_000, "1:02:05")]
    public void FormatTime(long ms, string expected) => Assert.Equal(expected, MediaFormats.FormatTime(ms));

    [Theory]
    [InlineData(1f, "보통")]
    [InlineData(1.5f, "1.5x")]
    [InlineData(0.25f, "0.25x")]
    public void FormatSpeed(float r, string expected) => Assert.Equal(expected, MediaFormats.FormatSpeed(r));

    [Fact]
    public void NaturalOrder()
    {
        var list = new[] { "ep10.mp4", "ep2.mp4", "ep1.mp4", "Ep3.mp4" };
        var sorted = list.OrderBy(s => s, NaturalComparer.Instance).ToArray();
        Assert.Equal(new[] { "ep1.mp4", "ep2.mp4", "Ep3.mp4", "ep10.mp4" }, sorted);
    }
}

public class UpdateCheckerTests
{
    [Theory]
    [InlineData("v0.2.3", true, 0, 2, 3)]
    [InlineData("1.0", true, 1, 0, 0)]
    [InlineData("0.2.3+abc", true, 0, 2, 3)]
    [InlineData("latest", false, 0, 0, 0)]
    public void TryParseVersion(string text, bool ok, int a, int b, int c)
    {
        Assert.Equal(ok, UpdateChecker.TryParseVersion(text, out var v));
        if (ok) Assert.Equal(new Version(a, b, c), v);
    }

    [Theory]
    [InlineData("0.1.1", "0.1.1-dev.20", true)]    // 개발 빌드는 같은 번호의 정식 버전을 받는다
    [InlineData("0.1.0", "0.1.1-dev.20", false)]   // 예전 정식 버전은 받지 않는다
    [InlineData("0.2.0", "0.1.1-dev.20", true)]
    [InlineData("0.1.1", "0.1.1", false)]          // 정식끼리 같은 번호면 받지 않는다
    [InlineData("0.1.2", "0.1.1", true)]
    public void IsNewer_DevBuilds(string latest, string current, bool expected)
    {
        UpdateChecker.TryParseVersion(latest, out var l);
        UpdateChecker.TryParseVersion(current, out var c);
        Assert.Equal(expected, UpdateChecker.IsNewer(l, c, current.Contains('-')));
    }

    [Fact]
    public void ParseRelease_PicksInstallerAsset()
    {
        var json = """
        { "tag_name":"v0.3.0","body":"notes","html_url":"https://github.com/sglee-dev/VidPlay/releases/tag/v0.3.0",
          "assets":[
            {"name":"source.zip","browser_download_url":"https://github.com/sglee-dev/VidPlay/releases/download/v0.3.0/source.zip","size":1},
            {"name":"VidPlay-Setup-0.3.0.exe","browser_download_url":"https://github.com/sglee-dev/VidPlay/releases/download/v0.3.0/VidPlay-Setup-0.3.0.exe","size":123,"digest":"sha256:ABCD"}]}
        """;
        var r = UpdateChecker.ParseRelease(json);
        Assert.NotNull(r);
        Assert.Equal(new Version(0, 3, 0), r!.Version);
        Assert.Equal("VidPlay-Setup-0.3.0.exe", r.AssetName);
        Assert.Equal("abcd", r.Sha256);
    }

    [Fact]
    public void ParseRelease_RejectsForeignDownloadHost()
    {
        var json = """
        { "tag_name":"v0.3.0","assets":[{"name":"VidPlay-Setup-0.3.0.exe","browser_download_url":"https://evil.example/VidPlay-Setup-0.3.0.exe","size":1}]}
        """;
        Assert.Null(UpdateChecker.ParseRelease(json)!.AssetUrl);
    }

    [Fact]
    public void ParseRelease_IgnoresPrerelease() =>
        Assert.Null(UpdateChecker.ParseRelease("""{"tag_name":"v9.0.0","prerelease":true}"""));
}
