using System.IO.Compression;
using System.Net;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VidPlay.Core.Browser;

/// <summary>URL 리스트의 한 줄 (주소 + 페이지 제목).</summary>
public sealed record UrlEntry(string Url, string Title);

/// <summary>저장 형식.</summary>
public enum UrlListFormat { Text, Html, Csv, Json, Xlsx }

/// <summary>
/// URL 리스트를 파일로 저장하고 불러온다.
/// 저장: 텍스트(한 줄에 주소 하나), 즐겨찾기 HTML(브라우저로 가져오기 가능), CSV, JSON, 엑셀(xlsx).
/// 불러오기: 위 형식은 제목까지, 그 밖의 파일은 <see cref="UrlFileReader"/> 로 주소만.
/// </summary>
public static class UrlListFile
{
    public static UrlListFormat FormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => UrlListFormat.Html,
        ".csv" => UrlListFormat.Csv,
        ".json" => UrlListFormat.Json,
        ".xlsx" => UrlListFormat.Xlsx,
        _ => UrlListFormat.Text,
    };

    // ------------------------------------------------------------------ 저장

    public static void Save(string path, IReadOnlyList<UrlEntry> items, UrlListFormat? format = null)
    {
        var f = format ?? FormatOf(path);
        var tmp = path + ".tmp";
        if (f == UrlListFormat.Xlsx) File.WriteAllBytes(tmp, ToXlsx(items));
        else
        {
            var text = f switch
            {
                UrlListFormat.Html => ToHtml(items),
                UrlListFormat.Csv => ToCsv(items),
                UrlListFormat.Json => ToJson(items),
                _ => ToText(items),
            };
            // CSV 는 엑셀이 한글을 바로 읽도록 BOM 을 붙인다
            File.WriteAllText(tmp, text, new UTF8Encoding(f == UrlListFormat.Csv));
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>한 줄에 주소 하나. 제목은 바로 위 '# ' 줄에 (다시 불러올 때 제목도 살아난다).</summary>
    public static string ToText(IEnumerable<UrlEntry> items)
    {
        var sb = new StringBuilder();
        foreach (var it in items)
        {
            if (!string.IsNullOrWhiteSpace(it.Title)) sb.Append("# ").Append(OneLine(it.Title)).Append("\r\n");
            sb.Append(it.Url).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>브라우저 즐겨찾기 내보내기 형식 (Netscape Bookmark). Edge · Chrome · Firefox 로 가져올 수 있다.</summary>
    public static string ToHtml(IEnumerable<UrlEntry> items)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\r\n");
        sb.Append("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\r\n");
        sb.Append("<TITLE>VidPlay URL 리스트</TITLE>\r\n<H1>VidPlay URL 리스트</H1>\r\n<DL><p>\r\n");
        foreach (var it in items)
        {
            var title = string.IsNullOrWhiteSpace(it.Title) ? it.Url : OneLine(it.Title);
            sb.Append("    <DT><A HREF=\"").Append(WebUtility.HtmlEncode(it.Url)).Append("\">")
              .Append(WebUtility.HtmlEncode(title)).Append("</A>\r\n");
        }
        sb.Append("</DL><p>\r\n");
        return sb.ToString();
    }

    public static string ToCsv(IEnumerable<UrlEntry> items)
    {
        var sb = new StringBuilder("title,url\r\n");
        foreach (var it in items) sb.Append(CsvField(OneLine(it.Title))).Append(',').Append(CsvField(it.Url)).Append("\r\n");
        return sb.ToString();
    }

    private static string CsvField(string s)
    {
        // 엑셀이 =, +, -, @ 로 시작하는 칸을 수식으로 실행하지 않도록 앞에 ' 를 붙인다
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static string ToJson(IEnumerable<UrlEntry> items) =>
        JsonSerializer.Serialize(items.Select(i => new { title = i.Title, url = i.Url }),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>엑셀 파일(xlsx): A 열 제목, B 열 주소(누르면 열리는 링크).</summary>
    public static byte[] ToXlsx(IReadOnlyList<UrlEntry> items)
    {
        static string X(string s) => SecurityElement.Escape(s) ?? "";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Put(string name, string body)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(body);
            }
            Put("[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                "</Types>");
            Put("_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>");
            Put("xl/workbook.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                "<sheets><sheet name=\"URL 리스트\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Put("xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
                "</Relationships>");
            // 0: 기본, 1: 굵게(머리글), 2: 파란 밑줄(링크)
            Put("xl/styles.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<fonts count=\"3\"><font><sz val=\"11\"/><name val=\"맑은 고딕\"/></font>" +
                "<font><b/><sz val=\"11\"/><name val=\"맑은 고딕\"/></font>" +
                "<font><u/><sz val=\"11\"/><color rgb=\"FF0563C1\"/><name val=\"맑은 고딕\"/></font></fonts>" +
                "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs>" +
                "</styleSheet>");

            var sheet = new StringBuilder();
            var rels = new StringBuilder();
            sheet.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
                 .Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">")
                 .Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>")
                 .Append("<cols><col min=\"1\" max=\"1\" width=\"50\" customWidth=\"1\"/><col min=\"2\" max=\"2\" width=\"70\" customWidth=\"1\"/></cols>")
                 .Append("<sheetData>")
                 .Append("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\" s=\"1\"><is><t>제목</t></is></c><c r=\"B1\" t=\"inlineStr\" s=\"1\"><is><t>URL</t></is></c></row>");
            var links = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                int r = i + 2;
                sheet.Append("<row r=\"").Append(r).Append("\">")
                     .Append("<c r=\"A").Append(r).Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(X(OneLine(items[i].Title))).Append("</t></is></c>")
                     .Append("<c r=\"B").Append(r).Append("\" t=\"inlineStr\" s=\"2\"><is><t>").Append(X(items[i].Url)).Append("</t></is></c></row>");
                // 엑셀 링크 주소는 2,079자까지
                if (items[i].Url.Length <= 2079)
                {
                    links.Append("<hyperlink ref=\"B").Append(r).Append("\" r:id=\"rId").Append(r).Append("\"/>");
                    rels.Append("<Relationship Id=\"rId").Append(r).Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"")
                        .Append(X(items[i].Url)).Append("\" TargetMode=\"External\"/>");
                }
            }
            sheet.Append("</sheetData>");
            if (links.Length > 0) sheet.Append("<hyperlinks>").Append(links).Append("</hyperlinks>");
            sheet.Append("</worksheet>");
            Put("xl/worksheets/sheet1.xml", sheet.ToString());
            if (rels.Length > 0)
                Put("xl/worksheets/_rels/sheet1.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + rels + "</Relationships>");
        }
        return ms.ToArray();
    }

    private static string OneLine(string? s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();

    // ------------------------------------------------------------------ 불러오기

    /// <summary>
    /// 파일 · 폴더에서 주소(와 알 수 있으면 제목)를 꺼낸다. 순서를 지키고 같은 주소는 한 번만.
    /// 텍스트(# 제목 줄) · 즐겨찾기 HTML · CSV · JSON · 엑셀은 제목까지 읽고, 그 밖은 주소만.
    /// </summary>
    public static List<UrlEntry> Load(IEnumerable<string> paths, int max = 1000) => Load(paths, max, webPagesOnly: false, out _);

    /// <summary>
    /// 파일들에서 주소를 읽는다. <paramref name="webPagesOnly"/> 면 동영상 링크(유튜브 · 다른 동영상 사이트 · 동영상 파일 주소,
    /// <see cref="VideoSites.Classify"/>)는 빼고 웹페이지만 — 미니 브라우저 URL 리스트용. 뺀 수는 <paramref name="videosSkipped"/>.
    /// </summary>
    public static List<UrlEntry> Load(IEnumerable<string> paths, int max, bool webPagesOnly, out int videosSkipped)
    {
        var result = new List<UrlEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        videosSkipped = 0;
        foreach (var file in UrlFileReader.ExpandFiles(paths))
        {
            IEnumerable<UrlEntry> got;
            // 동영상 링크를 뺄 때는 파일에서 더 많이 읽어 둔다 (동영상이 많은 파일에서도 웹페이지를 max 개까지)
            try { got = LoadFile(file, webPagesOnly ? max * 10 : max); }
            catch { continue; }
            foreach (var e in got)
            {
                if (!seen.Add(e.Url)) continue;
                if (webPagesOnly && VideoSites.Classify(e.Url, out _) != VideoLinkKind.NotVideo) { videosSkipped++; continue; }
                result.Add(e);
                if (result.Count >= max) return result;
            }
        }
        return result;
    }

    public static List<UrlEntry> LoadFile(string path, int max = 1000)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        List<UrlEntry>? withTitles = null;
        try
        {
            withTitles = ext switch
            {
                ".xlsx" => FromXlsx(path),
                ".json" => FromJson(File.ReadAllText(path)),
                ".csv" or ".tsv" => FromCsv(ReadText(path)),
                ".html" or ".htm" => FromHtml(ReadText(path)),
                ".txt" => FromText(ReadText(path)),
                _ => null,
            };
        }
        catch { withTitles = null; }   // 모양이 다르면 아래에서 주소만이라도
        if (withTitles is { Count: > 0 }) return withTitles.Take(max).ToList();
        return UrlFileReader.ReadFile(path, max).Select(u => new UrlEntry(u, "")).ToList();
    }

    private static string ReadText(string path)
    {
        var fi = new FileInfo(path);
        if (fi.Length > UrlFileReader.MaxBytes) throw new IOException("too big");
        return Subtitles.SubtitleParser.ReadText(File.ReadAllBytes(path));
    }

    /// <summary>텍스트: 주소가 있는 줄마다 주소, 바로 위 '# 제목' 줄이 있으면 제목.</summary>
    public static List<UrlEntry> FromText(string text)
    {
        var list = new List<UrlEntry>();
        string pending = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("# ") && BrowserAddress.ExtractUrls(line).Count == 0) { pending = line[2..].Trim(); continue; }
            var urls = BrowserAddress.ExtractUrls(line);
            foreach (var u in urls) { list.Add(new UrlEntry(u, pending)); pending = ""; }
            if (line.Length > 0 && urls.Count == 0) pending = "";
        }
        return list;
    }

    private static readonly Regex Anchor = new(@"<a\b[^>]*?\bhref\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))[^>]*>(.*?)</a\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>HTML: &lt;a href&gt; 링크 (즐겨찾기 내보내기 포함). 링크 글자가 제목. 링크가 없으면 본문의 주소.</summary>
    public static List<UrlEntry> FromHtml(string html)
    {
        var list = new List<UrlEntry>();
        foreach (Match m in Anchor.Matches(html))
        {
            var href = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
            if (!BrowserAddress.IsWebUrl(href)) continue;
            var title = OneLine(WebUtility.HtmlDecode(Regex.Replace(m.Groups[4].Value, "<[^>]+>", " ")));
            var url = new Uri(href).AbsoluteUri;
            list.Add(new UrlEntry(url, title == href || title == url ? "" : title));
        }
        if (list.Count > 0)
        {
            // 링크 밖 본문에 적힌 주소도 놓치지 않게 뒤에 붙인다
            var known = new HashSet<string>(list.Select(e => e.Url));
            list.AddRange(UrlFileReader.FromText(html).Where(known.Add).Select(u => new UrlEntry(u, "")));
        }
        return list;
    }

    /// <summary>JSON: 어떤 모양이든 url/href/link 와 title/name 이 함께 있는 객체를 찾고, 그 밖의 주소 글자도 모은다.</summary>
    public static List<UrlEntry> FromJson(string json)
    {
        var list = new List<UrlEntry>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        void Walk(JsonElement e, int depth)
        {
            if (depth > 64) return;
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    string? url = null, title = null;
                    foreach (var p in e.EnumerateObject())
                    {
                        var k = p.Name.ToLowerInvariant();
                        if (p.Value.ValueKind == JsonValueKind.String)
                        {
                            if (url == null && k is "url" or "href" or "link" or "uri" && BrowserAddress.IsWebUrl(p.Value.GetString())) url = p.Value.GetString();
                            else if (title == null && k is "title" or "name" or "label" or "text") title = p.Value.GetString();
                        }
                    }
                    if (url != null) list.Add(new UrlEntry(new Uri(url.Trim()).AbsoluteUri, OneLine(title)));
                    foreach (var p in e.EnumerateObject())
                        if (p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Walk(p.Value, depth + 1);
                        else if (p.Value.ValueKind == JsonValueKind.String && !(url != null && p.Value.GetString() == url))
                            list.AddRange(BrowserAddress.ExtractUrls(p.Value.GetString()).Select(u => new UrlEntry(u, "")));
                    break;
                case JsonValueKind.Array:
                    foreach (var x in e.EnumerateArray()) Walk(x, depth + 1);
                    break;
                case JsonValueKind.String:
                    list.AddRange(BrowserAddress.ExtractUrls(e.GetString()).Select(u => new UrlEntry(u, "")));
                    break;
            }
        }
        Walk(doc.RootElement, 0);
        return list;
    }

    /// <summary>CSV · TSV: 줄마다 주소가 든 칸을 찾고, 주소가 아닌 첫 글자 칸을 제목으로. 첫 줄 머리글은 주소가 없으니 저절로 빠진다.</summary>
    public static List<UrlEntry> FromCsv(string text)
    {
        var list = new List<UrlEntry>();
        var first = text.Split('\n', 2)[0];
        char sep = first.Count(c => c == '\t') > first.Count(c => c == ',') ? '\t' : first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
        foreach (var row in ParseCsv(text, sep)) AddRow(list, row);
        return list;
    }

    private static void AddRow(List<UrlEntry> list, IReadOnlyList<string> cells)
    {
        string? title = null;
        var urls = new List<string>();
        foreach (var raw in cells)
        {
            var c = raw.Trim().TrimStart('\'');
            var found = BrowserAddress.ExtractUrls(c);
            if (found.Count > 0) urls.AddRange(found);
            else if (title == null && c.Length > 0) title = c;
        }
        foreach (var u in urls) list.Add(new UrlEntry(u, urls.Count == 1 ? OneLine(title) : ""));
    }

    /// <summary>RFC 4180 CSV (따옴표 · 칸 안 줄바꿈 지원).</summary>
    public static IEnumerable<List<string>> ParseCsv(string text, char sep = ',')
    {
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(ch);
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                yield return row;
                row = new List<string>();
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); yield return row; }
    }

    /// <summary>엑셀(xlsx): 모든 시트의 줄마다 주소 칸(글자 또는 링크)과 제목 칸.</summary>
    public static List<UrlEntry> FromXlsx(string path)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace pns = "http://schemas.openxmlformats.org/package/2006/relationships";
        var list = new List<UrlEntry>();
        using var zip = ZipFile.OpenRead(path);

        XDocument? Load(string name)
        {
            var e = zip.GetEntry(name);
            if (e == null || e.Length > UrlFileReader.MaxBytes * 2L) return null;
            using var s = e.Open();
            return XDocument.Load(s);
        }

        var shared = Load("xl/sharedStrings.xml")?.Root?.Elements(ns + "si")
            .Select(si => string.Concat(si.Descendants(ns + "t").Select(t => t.Value))).ToList() ?? new List<string>();

        foreach (var entry in zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^xl/worksheets/sheet\d+\.xml$", RegexOptions.IgnoreCase))
                                         .OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName, StringComparer.Ordinal))
        {
            var sheet = Load(entry.FullName);
            if (sheet?.Root == null) continue;

            // 칸에 걸린 링크 (ref → 주소)
            var relDoc = Load($"xl/worksheets/_rels/{Path.GetFileName(entry.FullName)}.rels");
            var relTargets = relDoc?.Root?.Elements(pns + "Relationship")
                .Where(r => (string?)r.Attribute("TargetMode") == "External")
                .ToDictionary(r => (string?)r.Attribute("Id") ?? "", r => (string?)r.Attribute("Target") ?? "") ?? new();
            var cellLinks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in sheet.Root.Descendants(ns + "hyperlink"))
            {
                var id = (string?)h.Attribute(rns + "id");
                if (id != null && relTargets.TryGetValue(id, out var target) && BrowserAddress.IsWebUrl(target))
                    cellLinks[(string?)h.Attribute("ref") ?? ""] = target;
            }

            foreach (var row in sheet.Root.Descendants(ns + "row"))
            {
                var cells = new List<string>();
                foreach (var c in row.Elements(ns + "c"))
                {
                    var t = (string?)c.Attribute("t");
                    string v = t switch
                    {
                        "s" => int.TryParse(c.Element(ns + "v")?.Value, out var idx) && idx >= 0 && idx < shared.Count ? shared[idx] : "",
                        "inlineStr" => string.Concat(c.Descendants(ns + "t").Select(x => x.Value)),
                        _ => c.Element(ns + "v")?.Value ?? "",
                    };
                    // =HYPERLINK("주소","글자") 수식의 주소도
                    var f = c.Element(ns + "f")?.Value;
                    if (f != null && Regex.Match(f, @"HYPERLINK\(\s*""([^""]+)""", RegexOptions.IgnoreCase) is { Success: true } hm) v = hm.Groups[1].Value + "\t" + v;
                    var cref = (string?)c.Attribute("r");
                    if (cref != null && cellLinks.TryGetValue(cref, out var link) && !v.Contains(link)) v = BrowserAddress.IsWebUrl(v) ? v : link + "\t" + v;
                    cells.Add(v);
                }
                // 링크 칸은 "주소\t글자" 로 만들었다 → 글자를 제목 후보로 나눠 넣는다
                var split = cells.SelectMany(x => x.Split('\t')).ToList();
                AddRow(list, split);
            }
        }
        return list;
    }
}
