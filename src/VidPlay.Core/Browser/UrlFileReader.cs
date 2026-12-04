using System.IO.Compression;
using System.Net;
using System.Text;
using VidPlay.Core.Subtitles;

namespace VidPlay.Core.Browser;

/// <summary>
/// 끌어놓은 파일 · 폴더 안의 내용을 읽어 웹 주소를 모두 꺼낸다.
/// 글 파일(txt · csv · md · json · html · 즐겨찾기 내보내기 등), 인터넷 바로가기(.url · .webloc),
/// 오피스 문서(docx · xlsx · pptx), PDF 의 링크를 읽는다. 그 밖의 파일은 글처럼 보일 때만 읽는다.
/// </summary>
public static class UrlFileReader
{
    /// <summary>한 파일에서 읽을 최대 크기. 이보다 큰 파일은 앞부분만 본다.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;
    /// <summary>폴더를 끌어놓았을 때 살펴볼 최대 파일 수.</summary>
    public const int MaxFiles = 300;

    private static readonly HashSet<string> OfficeExt = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp" };

    // 열어 볼 필요가 없는 파일 (영상 · 그림 · 실행 파일 · 압축 등)
    private static readonly HashSet<string> SkipExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".msi", ".bin", ".iso", ".img", ".zip", ".7z", ".rar", ".gz", ".tar",
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".ico", ".heic", ".psd",
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".ts", ".m2ts", ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus",
        ".lnk",
    };

    /// <summary>파일 · 폴더 경로들에서 주소를 꺼낸다. 순서를 지키고 같은 주소는 한 번만.</summary>
    public static List<string> ReadUrls(IEnumerable<string> paths, int max = 500)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in ExpandFiles(paths))
        {
            List<string> urls;
            try { urls = ReadFile(file, max); }
            catch { continue; }   // 잠긴 파일 · 깨진 문서는 건너뜀
            foreach (var u in urls)
            {
                if (seen.Add(u)) result.Add(u);
                if (result.Count >= max) return result;
            }
        }
        return result;
    }

    /// <summary>폴더는 안의 파일(하위 폴더 포함, 최대 <see cref="MaxFiles"/>개)로 펼친다.</summary>
    public static IEnumerable<string> ExpandFiles(IEnumerable<string> paths)
    {
        int n = 0;
        foreach (var p in paths)
        {
            if (File.Exists(p)) { if (n++ >= MaxFiles) yield break; yield return p; }
            else if (Directory.Exists(p))
            {
                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(p, "*", new EnumerationOptions
                    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System });
                }
                catch { continue; }
                foreach (var f in files.Where(f => !SkipExt.Contains(Path.GetExtension(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    if (n++ >= MaxFiles) yield break;
                    yield return f;
                }
            }
        }
    }

    /// <summary>파일 하나에서 주소를 꺼낸다.</summary>
    public static List<string> ReadFile(string path, int max = 500)
    {
        var ext = Path.GetExtension(path);
        if (SkipExt.Contains(ext)) return new();
        if (OfficeExt.Contains(ext)) return ReadZipXml(path, max);

        var bytes = ReadHead(path);
        // 옛 오피스 형식(xls · doc · ppt)은 글자가 UTF-16 또는 1바이트로 들어 있다 → 두 방식으로 모두 훑는다
        if (ext.ToLowerInvariant() is ".xls" or ".doc" or ".ppt")
        {
            var u16 = BrowserAddress.ExtractUrls(Encoding.Unicode.GetString(bytes), max);
            var lat = BrowserAddress.ExtractUrls(Encoding.Latin1.GetString(bytes), max).Where(u => u.All(c => c < 0x7F));
            return u16.Concat(lat).Distinct().Take(max).ToList();
        }
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return BrowserAddress.ExtractUrls(Encoding.Latin1.GetString(bytes).Replace("\\/", "/"), max);
        if (LooksBinary(bytes)) return new();
        return FromText(SubtitleParser.ReadText(bytes), max);
    }

    /// <summary>글에서 주소를 꺼낸다. HTML 의 &amp;amp; 같은 표기는 먼저 푼다.</summary>
    public static List<string> FromText(string text, int max = 500)
    {
        if (text.Contains('&') && (text.Contains("&amp;") || text.Contains("&#"))) text = WebUtility.HtmlDecode(text);
        // JSON 의 "https:\/\/..." 표기
        if (text.Contains("\\/")) text = text.Replace("\\/", "/");
        return BrowserAddress.ExtractUrls(text, max);
    }

    // 오피스 문서는 zip 안의 xml (본문 + 하이퍼링크 연결 정보 *.rels)
    private static List<string> ReadZipXml(string path, int max)
    {
        var sb = new StringBuilder();
        using var zip = ZipFile.OpenRead(path);
        long total = 0;
        foreach (var e in zip.Entries)
        {
            if (!(e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))) continue;
            if (e.Length > MaxBytes || (total += e.Length) > 4L * MaxBytes) break;
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            sb.Append(r.ReadToEnd()).Append('\n');
        }
        // 스키마 주소(schemas.openxmlformats.org 등)는 문서 형식용이라 뺀다
        return FromText(sb.ToString(), max * 4).Where(u => !IsSchemaUrl(u)).Take(max).ToList();
    }

    private static bool IsSchemaUrl(string u)
    {
        var host = new Uri(u).Host;
        return host.EndsWith("openxmlformats.org", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("schemas.microsoft.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("purl.org", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("w3.org", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("oasis-open.org", StringComparison.OrdinalIgnoreCase)
            || host.Equals("ns.adobe.com", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] ReadHead(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = (int)Math.Min(fs.Length, MaxBytes);
        var buf = new byte[len];
        int read = 0;
        while (read < len) { int k = fs.Read(buf, read, len - read); if (k <= 0) break; read += k; }
        return read == len ? buf : buf[..read];
    }

    /// <summary>앞 8KB 에 0 바이트가 있으면 글 파일이 아니라고 본다 (UTF-16 BOM 은 예외).</summary>
    public static bool LooksBinary(byte[] b)
    {
        if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))) return false;
        int n = Math.Min(b.Length, 8192);
        for (int i = 0; i < n; i++) if (b[i] == 0) return true;
        return false;
    }
}
