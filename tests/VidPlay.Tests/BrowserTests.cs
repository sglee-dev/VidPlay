using VidPlay.Core.Browser;
using Xunit;

namespace VidPlay.Tests;

public class BrowserAddressTests
{
    [Theory]
    [InlineData("naver.com", "https://naver.com/")]
    [InlineData("  www.youtube.com/watch?v=abc  ", "https://www.youtube.com/watch?v=abc")]
    [InlineData("m.news.naver.com/article/1", "https://m.news.naver.com/article/1")]
    [InlineData("https://example.org/a b", "https://example.org/a%20b")]
    [InlineData("http://example.org", "http://example.org/")]
    [InlineData("localhost:5000/x", "http://localhost:5000/x")]
    [InlineData("192.168.0.1", "http://192.168.0.1/")]
    [InlineData("about:blank", "about:blank")]
    public void Resolve_Addresses(string input, string expected) =>
        Assert.Equal(expected, BrowserAddress.Resolve(input));

    [Theory]
    [InlineData("고양이 영상")]
    [InlineData("how to cook rice")]
    [InlineData("vidplay")]
    [InlineData("1.5")]
    public void Resolve_SearchWords(string input)
    {
        var r = BrowserAddress.Resolve(input);
        Assert.StartsWith(BrowserAddress.SearchUrl, r);
        Assert.Equal(input, Uri.UnescapeDataString(r![BrowserAddress.SearchUrl.Length..]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://example.org/")]
    [InlineData("data:text/html,hi")]
    public void Resolve_RejectsUnsafeOrEmpty(string? input) => Assert.Null(BrowserAddress.Resolve(input));

    [Fact]
    public void ExtractUrls_FromMixedText()
    {
        var text = "볼 것: https://www.youtube.com/watch?v=1, (https://example.org/page) 그리고\n" +
                   "www.naver.com 또 https://www.youtube.com/watch?v=1 javascript:x ftp://a.b/c";
        var urls = BrowserAddress.ExtractUrls(text);
        Assert.Equal(new[]
        {
            "https://www.youtube.com/watch?v=1",
            "https://example.org/page",
            "https://www.naver.com/",
        }, urls);
    }

    [Fact]
    public void ExtractUrls_FromInternetShortcutAndUriList()
    {
        var shortcut = "[InternetShortcut]\r\nURL=https://example.com/a?b=1\r\n";
        Assert.Equal(new[] { "https://example.com/a?b=1" }, BrowserAddress.ExtractUrls(shortcut));
        var uriList = "# comment\r\nhttps://a.example/\r\nhttps://b.example/x\r\n";
        Assert.Equal(2, BrowserAddress.ExtractUrls(uriList).Count);
        Assert.Empty(BrowserAddress.ExtractUrls("주소 없음"));
    }

    [Theory]
    [InlineData("https://www.youtube.com/", "youtube.com")]
    [InlineData("https://news.naver.com/main?x=1", "news.naver.com/main?x=1")]
    [InlineData("https://ko.wikipedia.org/wiki/%EB%B9%85_%EB%B2%85_%EB%B2%84%EB%8B%88", "ko.wikipedia.org/wiki/빅_벅_버니")]
    public void ShortName(string url, string expected) => Assert.Equal(expected, BrowserAddress.ShortName(url));

    [Theory]
    [InlineData("https://news.naver.com/a", "https://m.naver.com/", true)]
    [InlineData("https://www.bbc.co.uk/", "https://news.bbc.co.uk/", true)]
    [InlineData("https://shop.co.kr/", "https://other.co.kr/", false)]
    [InlineData("https://example.com/", "https://ads.example.net/", false)]
    public void SameSite(string a, string b, bool expected) => Assert.Equal(expected, BrowserAddress.SameSite(a, b));
}

public class BasicBlocklistTests
{
    [Theory]
    [InlineData("https://securepubads.g.doubleclick.net/tag/js/gpt.js")]
    [InlineData("https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js")]
    [InlineData("http://c1.popads.net/pop.js")]
    [InlineData("https://www.facebook.com/tr?id=1")]
    [InlineData("https://t1.kakaoadfit.com/x")]
    public void Blocks_KnownAdHosts(string url) => Assert.True(BasicBlocklist.IsBlocked(url));

    [Theory]
    [InlineData("https://www.google.com/search?q=a")]
    [InlineData("https://www.facebook.com/")]
    [InlineData("https://www.youtube.com/watch?v=1")]
    [InlineData("https://notdoubleclick.net/")]
    [InlineData("not a url")]
    public void Allows_NormalHosts(string url) => Assert.False(BasicBlocklist.IsBlocked(url));
}

public class UBlockLiteTests
{
    private const string Release = """
    {
      "tag_name": "2026.1127.1828", "draft": false, "prerelease": false,
      "assets": [
        { "name": "uBOLite_2026.1127.1828.chromium.zip", "size": 9198103,
          "browser_download_url": "https://github.com/uBlockOrigin/uBOL-home/releases/download/2026.1127.1828/uBOLite_2026.1127.1828.chromium.zip",
          "digest": "sha256:bb9a7ef1babbd981259ef59bd12015462edc32161e6caf05b3c35b42a33108ff" },
        { "name": "uBOLite_2026.1127.1828.edge.zip", "size": 9150952,
          "browser_download_url": "https://github.com/uBlockOrigin/uBOL-home/releases/download/2026.1127.1828/uBOLite_2026.1127.1828.edge.zip",
          "digest": "sha256:CD4330BFD4253A40BC7519384E00DA16815E1A24C0323FD18B6D1FEAA7ADC26B" }
      ]
    }
    """;

    [Fact]
    public void ParseRelease_PicksEdgeZip()
    {
        var r = UBlockLite.ParseRelease(Release);
        Assert.NotNull(r);
        Assert.Equal("2026.1127.1828", r!.Version);
        Assert.Equal("uBOLite_2026.1127.1828.edge.zip", r.AssetName);
        Assert.Equal(9150952, r.Size);
        Assert.Equal("cd4330bfd4253a40bc7519384e00da16815e1a24c0323fd18b6d1feaa7adc26b", r.Sha256);
    }

    [Fact]
    public void ParseRelease_RejectsForeignUrlsAndPrerelease()
    {
        var foreign = Release.Replace("github.com/uBlockOrigin/uBOL-home/releases/download/2026.1127.1828/uBOLite_2026.1127.1828.edge.zip",
                                      "evil.example/uBOLite_2026.1127.1828.edge.zip");
        Assert.Null(UBlockLite.ParseRelease(foreign));
        Assert.Null(UBlockLite.ParseRelease(Release.Replace("\"prerelease\": false", "\"prerelease\": true")));
        Assert.Null(UBlockLite.ParseRelease(Release.Replace("\"tag_name\": \"2026.1127.1828\"", "\"tag_name\": \"../../x\"")));
    }

    [Theory]
    [InlineData("https://github.com/uBlockOrigin/uBOL-home/releases/download/1.0/a.zip", true)]
    [InlineData("http://github.com/uBlockOrigin/uBOL-home/releases/download/1.0/a.zip", false)]
    [InlineData("https://github.com/someone/uBOL-home/releases/download/1.0/a.zip", false)]
    [InlineData("https://objects.githubusercontent.com/x", false)]
    public void TrustedDownloadUrl(string url, bool expected) => Assert.Equal(expected, UBlockLite.IsTrustedDownloadUrl(url));
}

public class UrlFileReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vidplay-urlfile-" + Guid.NewGuid().ToString("N"));
    public UrlFileReaderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Put(string name, string text, System.Text.Encoding? enc = null)
    {
        var p = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text, enc ?? new System.Text.UTF8Encoding(false));
        return p;
    }

    [Fact]
    public void TextFile_AllUrlsInOrder()
    {
        var p = Put("links.txt", "첫째 https://a.example/1\n둘째: www.b.example/x, 다시 https://a.example/1\n");
        Assert.Equal(new[] { "https://a.example/1", "https://www.b.example/x" }, UrlFileReader.ReadUrls(new[] { p }));
    }

    [Fact]
    public void Cp949AndUtf16Text()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var a = Put("ko.txt", "한국어 메모 https://ko.example/가 끝", System.Text.Encoding.GetEncoding(949));
        var b = Put("u16.txt", "메모 https://u16.example/p", System.Text.Encoding.Unicode);
        var urls = UrlFileReader.ReadUrls(new[] { a, b });
        Assert.Contains("https://u16.example/p", urls);
        Assert.Contains(urls, u => u.StartsWith("https://ko.example/"));
    }

    [Fact]
    public void BookmarksHtml_DecodesEntities()
    {
        var p = Put("bookmarks.html",
            "<DL><DT><A HREF=\"https://www.youtube.com/watch?v=1&amp;t=30\">영상</A>\n<DT><A HREF=\"https://news.example/a\">뉴스</A></DL>");
        Assert.Equal(new[] { "https://www.youtube.com/watch?v=1&t=30", "https://news.example/a" }, UrlFileReader.ReadUrls(new[] { p }));
    }

    [Fact]
    public void JsonEscapedSlashes()
    {
        var p = Put("data.json", "{\"url\":\"https:\\/\\/json.example\\/page\"}");
        Assert.Equal(new[] { "https://json.example/page" }, UrlFileReader.ReadUrls(new[] { p }));
    }

    [Fact]
    public void InternetShortcut()
    {
        var p = Put("site.url", "[InternetShortcut]\r\nURL=https://short.example/\r\n");
        Assert.Equal(new[] { "https://short.example/" }, UrlFileReader.ReadUrls(new[] { p }));
    }

    [Fact]
    public void Docx_ReadsHyperlinksButSkipsSchemaUrls()
    {
        var p = Path.Combine(_dir, "doc.docx");
        using (var zip = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Create))
        {
            void Add(string name, string body)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(body);
            }
            Add("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:t>본문 https://body.example/x</w:t></w:document>");
            Add("word/_rels/document.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Target=\"https://link.example/y\" TargetMode=\"External\"/></Relationships>");
        }
        Assert.Equal(new[] { "https://body.example/x", "https://link.example/y" }, UrlFileReader.ReadUrls(new[] { p }));
    }

    [Fact]
    public void Folder_RecursesAndSkipsBinaryAndMedia()
    {
        Put("a.txt", "https://one.example/");
        Put("sub/b.md", "[링크](https://two.example/page)");
        File.WriteAllBytes(Path.Combine(_dir, "c.dat"), new byte[] { 0x68, 0x00, 0x74, 0x00, 0x01 });
        Put("movie.mp4", "https://never.example/");
        var urls = UrlFileReader.ReadUrls(new[] { _dir });
        Assert.Equal(new[] { "https://one.example/", "https://two.example/page" }, urls);
    }

    [Fact]
    public void MissingOrEmpty() => Assert.Empty(UrlFileReader.ReadUrls(new[] { Path.Combine(_dir, "nope.txt") }));
}

public class PageTitleTests
{
    [Theory]
    [InlineData("<html><head><title>NAVER</title></head><body></body></html>", "NAVER")]
    [InlineData("<head><TITLE lang=ko>\n  빅 벅 버니 &amp; 친구들 -  위키백과\n</TITLE></head>", "빅 벅 버니 & 친구들 - 위키백과")]
    [InlineData("<head><meta property=\"og:title\" content=\"오픈그래프 제목\"></head><body><svg><title>아이콘</title></svg></body>", "오픈그래프 제목")]
    [InlineData("<head><title> </title><meta name='twitter:title' content='트위터 제목'></head>", "트위터 제목")]
    public void Parse(string html, string expected) => Assert.Equal(expected, PageTitle.Parse(html));

    [Fact]
    public void Parse_NoTitle() => Assert.Null(PageTitle.Parse("<html><body>본문</body></html>"));

    [Fact]
    public void Decode_UsesMetaCharsetForCp949()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var html = "<head><meta charset=\"euc-kr\"><title>한글 제목</title></head>";
        var bytes = System.Text.Encoding.GetEncoding(949).GetBytes(html);
        Assert.Equal("한글 제목", PageTitle.Parse(PageTitle.Decode(bytes, null)));
        Assert.Equal("한글 제목", PageTitle.Parse(PageTitle.Decode(bytes, "ks_c_5601-1987")));
    }
}

public class UrlListFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vidplay-urllist-" + Guid.NewGuid().ToString("N"));
    public UrlListFileTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly UrlEntry[] Sample =
    {
        new("https://www.youtube.com/watch?v=1&t=30", "영상, \"따옴표\" 제목"),
        new("https://ko.wikipedia.org/wiki/%EB%B9%85", "빅 <벅> & 버니"),
        new("https://example.com/", ""),
        new("https://example.org/=x", "=SUM(1)"),
    };

    [Theory]
    [InlineData("404 Not Found", true)]
    [InlineData("Page Not Found | Example", true)]
    [InlineData("Error 404 - 없는 문서", true)]
    [InlineData("페이지를 찾을 수 없습니다", true)]
    [InlineData("요청하신 페이지를 찾을 수 없습니다 : 네이버", true)]
    [InlineData("Not Found", true)]
    [InlineData("존재하지 않는 페이지입니다", true)]
    [InlineData("위키백과, 우리 모두의 백과사전", false)]
    [InlineData("Not Found (2024 film) - Wikipedia", false)]
    [InlineData("How I fixed a 404 page", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void LooksNotFound_Titles(string? title, bool expected) => Assert.Equal(expected, PageTitle.LooksNotFound(title));

    [Fact]
    public void Info_GoneAndNoHost()
    {
        Assert.True(new PageTitle.Info(null, 404).IsGone);
        Assert.True(new PageTitle.Info(null, 410).IsGone);
        Assert.True(new PageTitle.Info("404 Not Found", 200).IsGone);
        Assert.False(new PageTitle.Info("404 Not Found", 500).IsGone);   // 서버 오류는 잠시일 수 있다
        Assert.False(new PageTitle.Info("홈", 200).IsGone);
        Assert.False(new PageTitle.Info(null, 0).IsGone);                // 연결 실패는 단정하지 않는다
        Assert.True(new PageTitle.Info(null, PageTitle.NoHost).IsNoHost);
        Assert.False(new PageTitle.Info(null, PageTitle.NoHost).Responded);
        Assert.True(new PageTitle.Info(null, 403).Responded);
    }

    [Fact]
    public async Task FetchInfo_UnknownDomain_IsNoHost()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var info = await PageTitle.FetchInfoAsync(http, "https://this-domain-does-not-exist-vidplay-test.invalid/");
        Assert.True(info.IsNoHost);
    }

    [Fact]
    public void Load_WebPagesOnly_SkipsVideoLinks()
    {
        var p = Path.Combine(_dir, "mixed.txt");
        File.WriteAllText(p, string.Join("\n",
            "https://www.youtube.com/watch?v=Xk3vPq9Lm2Z",
            "https://youtu.be/Xk3vPq9Lm2Z",
            "https://www.youtube.com/shorts/abcdefghijk",
            "https://ko.wikipedia.org/wiki/Main",
            "https://vimeo.com/123456",
            "https://example.com/movie.mp4",
            "https://www.youtube.com/@channel/videos",
            "https://news.example.org/a?b=1"));
        var web = UrlListFile.Load(new[] { p }, 1000, webPagesOnly: true, out int videos);
        Assert.Equal(new[] { "https://ko.wikipedia.org/wiki/Main", "https://www.youtube.com/@channel/videos", "https://news.example.org/a?b=1" },
            web.Select(e => e.Url));
        Assert.Equal(5, videos);
        // 기본(플레이리스트 등)은 그대로 모두
        Assert.Equal(8, UrlListFile.Load(new[] { p }).Count);
    }

    [Fact]
    public void Load_WebPagesOnly_ReachesWebPagesBehindManyVideos()
    {
        var p = Path.Combine(_dir, "manyvideos.txt");
        var lines = Enumerable.Range(0, 1500).Select(i => $"https://www.youtube.com/watch?v=v{i:D9}x").ToList();
        lines.Add("https://example.com/last-page");
        File.WriteAllText(p, string.Join("\n", lines));
        var web = UrlListFile.Load(new[] { p }, 1000, webPagesOnly: true, out int videos);
        Assert.Equal("https://example.com/last-page", Assert.Single(web).Url);
        Assert.Equal(1500, videos);
    }

    [Theory]
    [InlineData("list.txt")]
    [InlineData("list.html")]
    [InlineData("list.csv")]
    [InlineData("list.json")]
    [InlineData("list.xlsx")]
    public void SaveThenLoad_KeepsUrlsTitlesAndOrder(string name)
    {
        var p = Path.Combine(_dir, name);
        UrlListFile.Save(p, Sample);
        var back = UrlListFile.Load(new[] { p });
        Assert.Equal(Sample.Select(s => s.Url), back.Select(b => b.Url));
        // html 은 제목이 없으면 주소를 제목으로 쓰지만 불러올 때 다시 비운다. csv 는 = 로 시작하는 제목 앞에 ' 를 붙였다가 뗀다.
        Assert.Equal(Sample.Select(s => s.Title), back.Select(b => b.Title));
    }

    [Fact]
    public void Csv_QuotesAndFormulaGuard()
    {
        var csv = UrlListFile.ToCsv(Sample);
        Assert.Contains("\"영상, \"\"따옴표\"\" 제목\"", csv);
        Assert.Contains("'=SUM(1)", csv);
    }

    [Fact]
    public void Text_HasOneUrlPerLineWithTitleComment()
    {
        var t = UrlListFile.ToText(new[] { new UrlEntry("https://a.example/", "에이"), new UrlEntry("https://b.example/", "") });
        Assert.Equal("# 에이\r\nhttps://a.example/\r\nhttps://b.example/\r\n", t);
    }

    [Fact]
    public void Csv_ForeignShapes()
    {
        var list = UrlListFile.FromCsv("이름;주소;메모\r\n번개;https://a.example/x;좋음\r\n\"줄\n바꿈\";https://b.example/;\r\n");
        Assert.Equal(new[] { ("https://a.example/x", "번개"), ("https://b.example/", "줄 바꿈") },
                     list.Select(e => (e.Url, e.Title)));
    }

    [Fact]
    public void Json_AnyShape()
    {
        var list = UrlListFile.FromJson("{\"items\":[{\"name\":\"가\",\"link\":\"https://a.example/\"},{\"note\":\"see https://b.example/p\"}]}");
        Assert.Equal(new[] { ("https://a.example/", "가"), ("https://b.example/p", "") }, list.Select(e => (e.Url, e.Title)));
    }

    [Fact]
    public void Xlsx_SharedStringsAndCellHyperlinks()
    {
        // 엑셀이 실제로 만드는 모양: 글자는 sharedStrings, 링크는 시트 rels
        var p = Path.Combine(_dir, "excel.xlsx");
        using (var zip = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Create))
        {
            void Add(string name, string body) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(body); }
            const string M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            Add("xl/sharedStrings.xml", $"<sst xmlns=\"{M}\"><si><t>채널</t></si><si><t>주소</t></si><si><t>번개 드라마</t></si><si><t>https://a.example/@x</t></si><si><t>링크 글자</t></si></sst>");
            Add("xl/worksheets/sheet1.xml",
                $"<worksheet xmlns=\"{M}\" xmlns:r=\"{R}\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>2</v></c><c r=\"B2\" t=\"s\"><v>3</v></c></row>" +
                "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>4</v></c></row>" +
                "<row r=\"4\"><c r=\"A4\"><f>HYPERLINK(\"https://c.example/\",\"수식\")</f><v>수식</v></c></row>" +
                "</sheetData><hyperlinks><hyperlink ref=\"A3\" r:id=\"rId1\"/></hyperlinks></worksheet>");
            Add("xl/worksheets/_rels/sheet1.xml.rels",
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"https://b.example/\" TargetMode=\"External\"/></Relationships>");
        }
        var list = UrlListFile.Load(new[] { p });
        Assert.Equal(new[] { ("https://a.example/@x", "번개 드라마"), ("https://b.example/", "링크 글자"), ("https://c.example/", "수식") },
                     list.Select(e => (e.Url, e.Title)));
    }
}

public class PageTitleLateTagTests
{
    [Fact]
    public void Parse_TitleAfterBody_PrefersOgTitle()
    {
        var html = "<html><head><script>var a=1;</script></head><body><div>x</div>" +
                   "<title>채널 - YouTube</title><meta property=\"og:title\" content=\"채널\"></body></html>";
        Assert.Equal("채널", PageTitle.Parse(html));
        Assert.Equal("채널 - YouTube", PageTitle.Parse("<head></head><body><title>채널 - YouTube</title></body>"));
    }
}

public class PrettyUrlTests
{
    [Theory]
    [InlineData("https://www.youtube.com/@%EC%88%9C%EC%82%AD%EC%8A%A4%ED%86%A0%EB%A6%AC-Drama", "youtube.com/@순삭스토리-Drama")]
    [InlineData("https://www.naver.com/", "naver.com")]
    [InlineData("https://example.com/a/", "example.com/a")]
    public void Short_Unchanged(string url, string expected) => Assert.Equal(expected, BrowserAddress.PrettyUrl(url));

    [Fact]
    public void Long_KeepsHostAndEnd()
    {
        var p = BrowserAddress.PrettyUrl("https://news.naver.com/main/read.naver?mode=LSD&mid=shm&sid1=105&oid=001&aid=0001234567", 44);
        Assert.Equal(44, BrowserAddress.Width(p));
        Assert.StartsWith("news.naver.com/", p);
        Assert.EndsWith("0001234567", p);
        Assert.Contains("…", p);
    }

    [Fact]
    public void VeryLongHost() =>
        Assert.Equal(20, BrowserAddress.Width(BrowserAddress.PrettyUrl("https://a-very-very-long-subdomain.example-company.co.kr/x/y", 20)));

    [Fact]
    public void Korean_CountsDoubleWidth()
    {
        var p = BrowserAddress.PrettyUrl("https://www.youtube.com/@" + Uri.EscapeDataString("아주아주긴한국어채널이름입니다정말로길어요") + "-Drama", 30);
        Assert.True(BrowserAddress.Width(p) <= 30);
        Assert.StartsWith("youtube.com/@", p);
        Assert.EndsWith("-Drama", p);
    }
}

public class VideoLinksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vidplay-vlinks-" + Guid.NewGuid().ToString("N"));
    public VideoLinksTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Load_OnlyVideoLinks_DedupedById()
    {
        var p = Path.Combine(_dir, "mix.txt");
        File.WriteAllText(p,
            "채널 https://www.youtube.com/@SomeChannel\n" +
            "영상 https://www.youtube.com/watch?v=aaaaaaaaaaa&t=30\n" +
            "짧은 https://youtu.be/aaaaaaaaaaa\n" +
            "쇼츠 youtube.com/shorts/bbbbbbbbbbb\n" +
            "재생목록 https://www.youtube.com/playlist?list=PL123\n" +
            "사이트 https://www.naver.com/\n");
        var list = VidPlay.Core.Online.VideoLinks.Load(new[] { p });
        Assert.Equal(new[] { "https://www.youtube.com/watch?v=aaaaaaaaaaa", "https://www.youtube.com/watch?v=bbbbbbbbbbb" }, list.Select(v => v.Url));
    }

    [Fact]
    public void SaveThenLoad_KeepsTitles_DropsNonVideo()
    {
        var p = Path.Combine(_dir, "pl.xlsx");
        VidPlay.Core.Online.VideoLinks.Save(p, new[]
        {
            new VidPlay.Core.Online.VideoLink("https://www.youtube.com/watch?v=ccccccccccc", "첫 영상"),
            new VidPlay.Core.Online.VideoLink("https://www.naver.com/", "사이트"),
        });
        var back = VidPlay.Core.Online.VideoLinks.Load(new[] { p });
        Assert.Single(back);
        Assert.Equal(("https://www.youtube.com/watch?v=ccccccccccc", "첫 영상"), (back[0].Url, back[0].Title));
    }

    [Fact]
    public void ParseOEmbed() =>
        Assert.Equal(("제목", "채널"), VidPlay.Core.Online.VideoLinks.ParseOEmbed("{\"title\":\"제목\",\"author_name\":\"채널\",\"type\":\"video\"}"));

    [Theory]
    [InlineData("...\"playabilityStatus\":{\"status\":\"OK\",\"playableInEmbed\":false}...", VidPlay.Core.Online.VideoState.Alive)]
    [InlineData("...\"playabilityStatus\":{\"status\":\"ERROR\",\"reason\":\"Video unavailable\"}...", VidPlay.Core.Online.VideoState.Gone)]
    [InlineData("...\"playabilityStatus\":{\"status\":\"LOGIN_REQUIRED\",\"reason\":\"Private video\"}...", VidPlay.Core.Online.VideoState.Gone)]
    [InlineData("...\"playabilityStatus\":{\"status\":\"LOGIN_REQUIRED\",\"reason\":\"Sign in to confirm your age\"}...", VidPlay.Core.Online.VideoState.Alive)]
    [InlineData("x='{\\\"playabilityStatus\\\":{\\\"status\\\":\\\"UNPLAYABLE\\\"}}'", VidPlay.Core.Online.VideoState.Gone)]
    [InlineData("<html>nothing</html>", VidPlay.Core.Online.VideoState.Unknown)]
    public void ParsePlayability(string html, VidPlay.Core.Online.VideoState expected) =>
        Assert.Equal(expected, VidPlay.Core.Online.VideoLinks.ParsePlayability(html));

    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("b.XLSX", true)]
    [InlineData("c.mp4", false)]
    [InlineData("d.srt", false)]
    public void IsListFile(string name, bool expected) => Assert.Equal(expected, VidPlay.Core.Online.VideoLinks.IsListFile(name));
}

public class VideoSitesTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=Xk3vPq9Lm2Z", VideoLinkKind.YouTube)]
    [InlineData("https://youtu.be/Xk3vPq9Lm2Z", VideoLinkKind.YouTube)]
    [InlineData("https://m.youtube.com/shorts/Xk3vPq9Lm2Z", VideoLinkKind.YouTube)]
    [InlineData("https://vimeo.com/76979871", VideoLinkKind.OtherSite)]
    [InlineData("https://player.vimeo.com/video/76979871", VideoLinkKind.OtherSite)]
    [InlineData("https://tv.naver.com/v/12345678", VideoLinkKind.OtherSite)]
    [InlineData("https://chzzk.naver.com/video/123456", VideoLinkKind.OtherSite)]
    [InlineData("https://tv.kakao.com/channel/123/cliplink/456789", VideoLinkKind.OtherSite)]
    [InlineData("https://www.tiktok.com/@someone/video/7234567890123456789", VideoLinkKind.OtherSite)]
    [InlineData("https://www.instagram.com/reel/AbC_d-12/", VideoLinkKind.OtherSite)]
    [InlineData("https://www.facebook.com/watch/?v=1234567890", VideoLinkKind.OtherSite)]
    [InlineData("https://www.facebook.com/somepage/videos/1234567890/", VideoLinkKind.OtherSite)]
    [InlineData("https://www.twitch.tv/videos/1234567890", VideoLinkKind.OtherSite)]
    [InlineData("https://www.dailymotion.com/video/x8abcd1", VideoLinkKind.OtherSite)]
    [InlineData("https://www.bilibili.com/video/BV1xx411c7mD", VideoLinkKind.OtherSite)]
    [InlineData("https://vod.sooplive.co.kr/player/123456789", VideoLinkKind.OtherSite)]
    [InlineData("https://example.com/media/clip.MP4", VideoLinkKind.OtherSite)]
    [InlineData("https://cdn.example.com/live/index.m3u8?token=1", VideoLinkKind.OtherSite)]
    [InlineData("https://www.youtube.com/@somechannel", VideoLinkKind.NotVideo)]
    [InlineData("https://www.youtube.com/watch", VideoLinkKind.NotVideo)]
    [InlineData("https://vimeo.com/channels", VideoLinkKind.NotVideo)]
    [InlineData("https://www.instagram.com/reels/", VideoLinkKind.NotVideo)]
    [InlineData("https://www.facebook.com/watch/", VideoLinkKind.NotVideo)]
    [InlineData("https://www.twitch.tv/somestreamer", VideoLinkKind.NotVideo)]
    [InlineData("https://news.naver.com/article/001/123", VideoLinkKind.NotVideo)]
    [InlineData("https://example.com/mp4-guide.html", VideoLinkKind.NotVideo)]
    [InlineData("https://github.com/someone/app/blob/main/src/index.ts", VideoLinkKind.NotVideo)]
    [InlineData("https://youtu.be/short", VideoLinkKind.NotVideo)]
    [InlineData("ftp://example.com/a.mp4", VideoLinkKind.NotVideo)]
    [InlineData("", VideoLinkKind.NotVideo)]
    [InlineData(null, VideoLinkKind.NotVideo)]
    public void Classify(string? url, VideoLinkKind expected) =>
        Assert.Equal(expected, VideoSites.Classify(url, out _));

    [Fact]
    public void Classify_GivesSiteName()
    {
        VideoSites.Classify("https://vimeo.com/76979871", out var site);
        Assert.Equal("비메오", site);
    }

    [Fact]
    public void RulesJson_RoundTrips()
    {
        var rules = System.Text.Json.JsonSerializer.Deserialize<string[][]>(VideoSites.RulesJson())!;
        Assert.Equal(VideoSites.Rules.Count, rules.Length);
        Assert.Equal(VideoSites.Rules[0].Path, rules[0][2]);
    }
}

public class OnlineLinkTests
{
    [Theory]
    [InlineData("https://vimeo.com/76979871", "https://player.vimeo.com/video/76979871")]
    [InlineData("https://vimeo.com/76979871/abc123ef", "https://player.vimeo.com/video/76979871?h=abc123ef")]
    [InlineData("https://youtu.be/Xk3vPq9Lm2Z?t=5", "https://www.youtube.com/watch?v=Xk3vPq9Lm2Z")]
    [InlineData("https://www.dailymotion.com/video/x8abcd1", "https://www.dailymotion.com/video/x8abcd1")]
    public void PlayUrl(string url, string expected) => Assert.Equal(expected, VideoSites.PlayUrl(url));

    [Fact]
    public void Key_SameVideo()
    {
        Assert.Equal(VideoSites.Key("https://youtu.be/Xk3vPq9Lm2Z"), VideoSites.Key("https://www.youtube.com/watch?v=Xk3vPq9Lm2Z&t=3"));
        Assert.Equal(VideoSites.Key("https://vimeo.com/76979871"), VideoSites.Key("https://player.vimeo.com/video/76979871#t=1"));
        Assert.NotEqual(VideoSites.Key("https://vimeo.com/1"), VideoSites.Key("https://vimeo.com/2"));
    }

    [Fact]
    public void FindAll_InOrder_NoDuplicates()
    {
        var text = "보세요 https://vimeo.com/76979871, 그리고 youtu.be/Xk3vPq9Lm2Z 또 https://www.youtube.com/watch?v=Xk3vPq9Lm2Z\n"
                 + "뉴스 https://news.naver.com/article/1 영상 www.dailymotion.com/video/x8abcd1.";
        Assert.Equal(new[]
        {
            "https://vimeo.com/76979871",
            "https://www.youtube.com/watch?v=Xk3vPq9Lm2Z",
            "https://www.dailymotion.com/video/x8abcd1",
        }, VideoSites.FindAll(text));
    }

    [Theory]
    [InlineData("https://vimeo.com/76979871", true)]
    [InlineData("https://www.youtube.com/watch?v=Xk3vPq9Lm2Z", true)]
    [InlineData("https://news.naver.com/article/1", false)]
    [InlineData(@"C:\videos\a.mp4", false)]
    public void IsOnlineUrl(string path, bool expected) => Assert.Equal(expected, VideoSites.IsOnlineUrl(path));
}

public class BrowserDataTests
{
    [Fact]
    public void SizeOf_And_TryClear_RemoveWholeFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vidplay-bd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "EBWebView", "Default", "Network"));
        File.WriteAllBytes(Path.Combine(dir, "EBWebView", "Default", "History"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(dir, "EBWebView", "Default", "Network", "Cookies"), new byte[24]);
        Assert.Equal(1024, BrowserData.SizeOf(dir));
        Assert.True(BrowserData.TryClear(dir));
        Assert.False(Directory.Exists(dir));
        Assert.Equal(0, BrowserData.SizeOf(dir));
        Assert.True(BrowserData.TryClear(dir));   // 없으면 성공
    }

    [Fact]
    public void TryClear_LockedFile_FailsWithinWait()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vidplay-bd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, "Cookies");
        using (var held = new FileStream(f, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            Assert.False(BrowserData.TryClear(dir, TimeSpan.FromMilliseconds(300)));
        Assert.True(BrowserData.TryClear(dir, TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(0, "0B")]
    [InlineData(2048, "2KB")]
    [InlineData(137L * 1024 * 1024, "137MB")]
    [InlineData(3L * 1024 * 1024 * 1024 / 2, "1.5GB")]
    public void FormatSize(long bytes, string expected) => Assert.Equal(expected, BrowserData.FormatSize(bytes));
}

public class PopupAllowListTests
{
    [Theory]
    [InlineData("https://news.naver.com/article/1", "naver.com")]
    [InlineData("https://www.bbc.co.uk/news", "bbc.co.uk")]
    [InlineData("https://Example.COM/", "example.com")]
    [InlineData("about:blank", null)]
    [InlineData(null, null)]
    public void SiteOfUrl(string? url, string? expected) => Assert.Equal(expected, PopupAllowList.SiteOfUrl(url));

    [Fact]
    public void Allow_Disallow_BySite()
    {
        var sites = new List<string>();
        Assert.Equal("naver.com", PopupAllowList.Allow(sites, "https://news.naver.com/a"));
        Assert.Equal("naver.com", PopupAllowList.Allow(sites, "https://m.naver.com/"));   // 같은 사이트는 한 번만
        Assert.Single(sites);
        Assert.True(PopupAllowList.IsAllowed(sites, "https://blog.naver.com/x"));
        Assert.False(PopupAllowList.IsAllowed(sites, "https://daum.net/"));
        Assert.False(PopupAllowList.IsAllowed(sites, "about:blank"));
        Assert.Null(PopupAllowList.Allow(sites, "about:blank"));
        Assert.True(PopupAllowList.Disallow(sites, "https://www.naver.com/"));
        Assert.Empty(sites);
        Assert.False(PopupAllowList.Disallow(sites, "https://www.naver.com/"));
    }
}
