using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VidPlay.Core.Update;

/// <summary>GitHub 릴리스에서 찾은 새 버전 정보.</summary>
public sealed record ReleaseInfo(
    Version Version, string Tag, string Notes, string PageUrl,
    string? AssetName, string? AssetUrl, long AssetSize, string? Sha256);

/// <summary>GitHub Releases 를 조회해 새 버전을 찾고, 설치 파일을 내려받는다.</summary>
public static class UpdateChecker
{
    public const string Owner = "sglee-dev";
    public const string Repo = "VidPlay";
    public const string LatestReleaseApi = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";

    /// <summary>"v0.2.3", "0.2.3+abc123", "1.0" 같은 문자열에서 버전을 읽는다.</summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Regex.Match(text.Trim(), @"^[vV]?(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return false;
        version = new Version(
            int.Parse(m.Groups[1].Value),
            int.Parse(m.Groups[2].Value),
            m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        return true;
    }

    public static bool IsNewer(Version latest, Version current) => latest > current;

    /// <summary>
    /// 개발 빌드(<paramref name="currentIsDev"/>, 예: 0.1.1-dev.20)는 같은 번호의 정식 버전(0.1.1)보다 앞이다
    /// → 정식 0.1.1 이 나오면 업데이트로 받는다.
    /// </summary>
    public static bool IsNewer(Version latest, Version current, bool currentIsDev) =>
        latest > current || (currentIsDev && latest == current);

    /// <summary>내려받기 주소는 이 저장소의 릴리스 파일(https://github.com/...)만 허용한다.</summary>
    public static bool IsTrustedDownloadUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps
        && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.StartsWith($"/{Owner}/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>GitHub "latest release" API 응답(JSON)을 해석한다. 읽을 수 없으면 null.</summary>
    public static ReleaseInfo? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;

        var tag = Str(root, "tag_name");
        if (!TryParseVersion(tag, out var version)) return null;

        string? name = null, url = null, sha = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var n = Str(a, "name");
                var u = Str(a, "browser_download_url");
                if (!Regex.IsMatch(n, @"^VidPlay-Setup-.+\.exe$", RegexOptions.IgnoreCase)) continue;
                if (!IsTrustedDownloadUrl(u)) continue;
                name = n; url = u;
                size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var sv) ? sv : 0;
                var digest = Str(a, "digest");
                sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
                break;
            }
        }
        return new ReleaseInfo(version, tag, Str(root, "body"), Str(root, "html_url"), name, url, size, sha);
    }

    private static string Str(JsonElement e, string prop) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    public static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VidPlay-Updater", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>최신 정식 릴리스를 조회한다. 릴리스가 없으면 null.</summary>
    public static async Task<ReleaseInfo?> FetchLatestAsync(HttpClient http, CancellationToken ct = default)
    {
        using var res = await http.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return ParseRelease(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    /// <summary>설치 파일을 내려받는다. 크기와 SHA-256(GitHub 제공 시)을 확인하고, 실패하면 파일을 남기지 않는다.</summary>
    public static async Task DownloadAsync(HttpClient http, ReleaseInfo release, string destPath,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (release.AssetUrl is null || !IsTrustedDownloadUrl(release.AssetUrl))
            throw new InvalidOperationException("내려받을 설치 파일이 없습니다.");

        var tmp = destPath + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        try
        {
            using (var res = await http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                res.EnsureSuccessStatusCode();
                var total = res.Content.Headers.ContentLength ?? release.AssetSize;
                await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(tmp);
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

            var len = new FileInfo(tmp).Length;
            if (release.AssetSize > 0 && len != release.AssetSize)
                throw new InvalidDataException($"파일 크기가 맞지 않습니다. (받은 {len} / 예상 {release.AssetSize})");
            if (release.Sha256 is not null)
            {
                string actual;
                await using (var fs = File.OpenRead(tmp))
                    actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (actual != release.Sha256)
                    throw new InvalidDataException("파일 무결성 검사(SHA-256)에 실패했습니다. 다시 시도해 주세요.");
            }

            File.Move(tmp, destPath, overwrite: true);
            progress?.Report(1.0);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 임시 파일 정리 실패는 무시 */ }
        }
    }
}
