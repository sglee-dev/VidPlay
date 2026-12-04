using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VidPlay.Core.Browser;

/// <summary>uBOL-home 릴리스에서 찾은 Edge 용 파일 정보.</summary>
public sealed record UBlockRelease(string Version, string AssetName, string AssetUrl, long Size, string? Sha256);

/// <summary>
/// 미니 브라우저의 팝업 · 추적 차단에 쓰는 uBlock Origin Lite(공개 프로그램, GPL-3.0).
/// 설치 파일에는 넣지 않고, 사용자가 허락하면 공식 배포처(github.com/uBlockOrigin/uBOL-home)에서
/// Edge 용 zip 을 받아 %LOCALAPPDATA%\VidPlay\tools\ubol\&lt;버전&gt;\ 에 풀어 둔다. 하루 한 번 새 버전을 확인한다.
/// </summary>
public static class UBlockLite
{
    public const string Owner = "uBlockOrigin";
    public const string Repo = "uBOL-home";
    public const string LatestApi = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";
    public const string HomePage = $"https://github.com/{Owner}/{Repo}";

    private static readonly Regex AssetName = new(@"^uBOLite_[0-9][0-9.]*\.edge\.zip$", RegexOptions.IgnoreCase);
    private static readonly Regex SafeVersion = new(@"^[0-9][0-9.]{0,30}$");

    public static string BaseDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VidPlay", "tools", "ubol");

    private static string CurrentFile => Path.Combine(BaseDir, "current.txt");
    private static string CheckedFile => Path.Combine(BaseDir, "checked.txt");

    /// <summary>지금 쓰는 버전 (없으면 null).</summary>
    public static string? CurrentVersion
    {
        get
        {
            try
            {
                var v = File.Exists(CurrentFile) ? File.ReadAllText(CurrentFile).Trim() : null;
                return v != null && SafeVersion.IsMatch(v) && File.Exists(Path.Combine(BaseDir, v, "manifest.json")) ? v : null;
            }
            catch { return null; }
        }
    }

    /// <summary>지금 쓰는 확장 폴더 (없으면 null). WebView2 의 AddBrowserExtensionAsync 에 넘긴다.</summary>
    public static string? CurrentFolder => CurrentVersion is { } v ? Path.Combine(BaseDir, v) : null;

    public static bool IsInstalled => CurrentVersion != null;

    /// <summary>내려받기 주소는 uBOL-home 저장소의 릴리스 파일만 허용한다.</summary>
    public static bool IsTrustedDownloadUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps
        && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.StartsWith($"/{Owner}/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>GitHub "latest release" 응답에서 Edge 용 zip 을 찾는다. 없거나 믿을 수 없으면 null.</summary>
    public static UBlockRelease? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        var tag = Str(root, "tag_name").TrimStart('v', 'V');
        if (!SafeVersion.IsMatch(tag)) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            var name = Str(a, "name");
            var url = Str(a, "browser_download_url");
            if (!AssetName.IsMatch(name) || !IsTrustedDownloadUrl(url)) continue;
            long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sv) ? sv : 0;
            var digest = Str(a, "digest");
            var sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
            return new UBlockRelease(tag, name, url, size, sha);
        }
        return null;
    }

    private static string Str(JsonElement e, string prop) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VidPlay", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>최신 릴리스 정보를 얻는다.</summary>
    public static async Task<UBlockRelease?> FetchLatestAsync(CancellationToken ct = default)
    {
        using var http = CreateClient();
        var json = await http.GetStringAsync(LatestApi, ct).ConfigureAwait(false);
        return ParseRelease(json);
    }

    /// <summary>
    /// 없으면 받아서 설치한다. 있으면 force 이거나 마지막 확인 뒤 하루가 지났을 때만 새 버전을 확인한다.
    /// 새 버전을 설치했으면 true. (네트워크 오류는 예외로 알린다)
    /// </summary>
    public static async Task<bool> InstallOrUpdateAsync(bool force, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (IsInstalled && !force && !IsCheckDue()) return false;
        var rel = await FetchLatestAsync(ct).ConfigureAwait(false)
                  ?? throw new InvalidDataException("uBlock Origin Lite 배포 파일을 찾지 못했습니다.");
        Directory.CreateDirectory(BaseDir);
        File.WriteAllText(CheckedFile, DateTime.UtcNow.ToString("o"));
        if (rel.Version == CurrentVersion) return false;
        await InstallAsync(rel, progress, ct).ConfigureAwait(false);
        return true;
    }

    private static bool IsCheckDue()
    {
        try
        {
            return !File.Exists(CheckedFile)
                   || !DateTime.TryParse(File.ReadAllText(CheckedFile), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t)
                   || DateTime.UtcNow - t > TimeSpan.FromDays(1);
        }
        catch { return true; }
    }

    /// <summary>zip 을 받아 크기 · SHA-256 을 확인하고 버전 폴더에 푼 뒤 current.txt 를 바꾼다.</summary>
    public static async Task InstallAsync(UBlockRelease rel, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!IsTrustedDownloadUrl(rel.AssetUrl) || !SafeVersion.IsMatch(rel.Version))
            throw new InvalidOperationException("믿을 수 없는 내려받기 주소입니다.");

        Directory.CreateDirectory(BaseDir);
        var zip = Path.Combine(BaseDir, rel.AssetName + ".part");
        var staging = Path.Combine(BaseDir, rel.Version + ".tmp");
        var target = Path.Combine(BaseDir, rel.Version);
        try
        {
            using (var http = CreateClient())
            using (var res = await http.GetAsync(rel.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? rel.Size;
                await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(zip);
                var buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                }
            }

            var len = new FileInfo(zip).Length;
            if (rel.Size > 0 && len != rel.Size)
                throw new InvalidDataException($"파일 크기가 맞지 않습니다. (받은 {len} / 예상 {rel.Size})");
            if (rel.Sha256 is not null)
            {
                string actual;
                await using (var fs = File.OpenRead(zip))
                    actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (actual != rel.Sha256) throw new InvalidDataException("파일 무결성 검사(SHA-256)에 실패했습니다.");
            }

            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            ZipFile.ExtractToDirectory(zip, staging);   // 폴더 밖으로 나가는 경로는 .NET 이 거부한다
            if (!File.Exists(Path.Combine(staging, "manifest.json")))
                throw new InvalidDataException("확장 파일(manifest.json)이 없습니다.");
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(staging, target);
            File.WriteAllText(CurrentFile, rel.Version);
            progress?.Report(1.0);
        }
        finally
        {
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
        }
        RemoveOldVersions(rel.Version);
    }

    /// <summary>
    /// 브라우저 프로필 하나가 쓸 확장 사본을 profileRoot\&lt;버전&gt; 에 만든다 (이미 있으면 그대로, fresh 면 지우고 새로).
    /// 웹 엔진은 확장을 불러올 때 그 폴더 안에 _metadata(규칙 색인)를 써 넣는다 — 폴더 하나를 여러 프로필(설치판 · 개발판)이
    /// 같이 쓰면 한쪽이 지운 색인 때문에 다른 쪽이 불러오지 못한다(E_FAIL). 그래서 프로필마다 자기 사본을 쓴다.
    /// 다른 버전의 사본은 지운다. 사본 폴더 경로를 돌려준다 (원본이 없으면 null).
    /// </summary>
    public static string? EnsureProfileCopy(string profileRoot, bool fresh = false)
    {
        var src = CurrentFolder; var ver = CurrentVersion;
        if (src == null || ver == null) return null;
        var dst = Path.Combine(profileRoot, ver);
        if (fresh && Directory.Exists(dst)) Directory.Delete(dst, true);
        if (!File.Exists(Path.Combine(dst, "manifest.json")))
        {
            var tmp = dst + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            CopyDir(src, tmp, skip: "_metadata");   // 원본의 색인은 가져오지 않는다 (엔진이 새로 만든다)
            if (Directory.Exists(dst)) Directory.Delete(dst, true);
            Directory.Move(tmp, dst);
        }
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(profileRoot))
                if (!string.Equals(Path.GetFileName(dir), ver, StringComparison.OrdinalIgnoreCase))
                    try { Directory.Delete(dir, true); } catch { /* 사용 중이면 다음에 */ }
        }
        catch { }
        return dst;
    }

    private static void CopyDir(string src, string dst, string skip)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), overwrite: true);
        foreach (var d in Directory.GetDirectories(src))
        {
            var name = Path.GetFileName(d);
            if (string.Equals(name, skip, StringComparison.OrdinalIgnoreCase)) continue;
            CopyDir(d, Path.Combine(dst, name), skip);
        }
    }

    /// <summary>지금 버전이 아닌 폴더를 지운다. 브라우저가 쓰고 있어 못 지우면 다음에 다시.</summary>
    public static void RemoveOldVersions(string keep)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(BaseDir))
            {
                var name = Path.GetFileName(dir);
                if (name == keep || !SafeVersion.IsMatch(name.Replace(".tmp", ""))) continue;
                try { Directory.Delete(dir, true); } catch { /* 사용 중 */ }
            }
        }
        catch { }
    }
}
