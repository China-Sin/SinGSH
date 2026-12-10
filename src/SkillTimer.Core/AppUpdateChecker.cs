using System.Net;
using System.Text.Json;

namespace SkillTimer.Core;

public sealed record AppUpdateCheckResult(
    bool Ok,
    bool HasUpdate,
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    string? ReleaseNotes,
    string? Error,
    string? DownloadUrl = null,
    string? AssetName = null);

/// <summary>
/// 轻量软件版本更新检测：查询 GitHub Releases（China-Sin/SinGSH）最新版并与当前版本对比。
/// </summary>
public static class AppUpdateChecker
{
    public const string RepoSlug = "China-Sin/SinGSH";
    public const string ReleasesPageUrl = "https://github.com/China-Sin/SinGSH/releases";
    private const string LatestApiUrl = "https://api.github.com/repos/China-Sin/SinGSH/releases/latest";

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = DecompressionMethods.All,
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10),
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "SinGSH-Updater");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return client;
    }

    public static async Task<AppUpdateCheckResult> CheckLatestAsync(string currentVersion, CancellationToken ct = default)
    {
        var cur = NormalizeVersionText(currentVersion);
        try
        {
            using var resp = await Client.GetAsync(LatestApiUrl, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = resp.StatusCode == HttpStatusCode.Forbidden
                    ? "GitHub 请求受限，请稍后再试"
                    : $"请求失败（HTTP {(int)resp.StatusCode}）";
                return new AppUpdateCheckResult(false, false, cur, null, ReleasesPageUrl, null, err);
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var htmlUrl = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            var body = root.TryGetProperty("body", out var b) ? b.GetString() : null;
            var (downloadUrl, assetName) = PickZipAsset(root);
            var latest = NormalizeVersionText(tag);
            if (latest.Length == 0)
            {
                return new AppUpdateCheckResult(false, false, cur, null, ReleasesPageUrl, null, "未能解析最新版本号");
            }

            var hasUpdate = IsNewer(latest, cur);
            return new AppUpdateCheckResult(
                true,
                hasUpdate,
                cur,
                latest,
                string.IsNullOrWhiteSpace(htmlUrl) ? ReleasesPageUrl : htmlUrl,
                body,
                null,
                downloadUrl,
                assetName);
        }
        catch (OperationCanceledException)
        {
            return new AppUpdateCheckResult(false, false, cur, null, ReleasesPageUrl, null, "已取消检查");
        }
        catch (Exception e)
        {
            return new AppUpdateCheckResult(false, false, cur, null, ReleasesPageUrl, null, "网络异常：" + e.Message);
        }
    }

    public static string NormalizeVersionText(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            s = s[1..];
        }

        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        var dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        return s.Trim();
    }

    public static bool IsNewer(string candidate, string current)
    {
        var c1 = NormalizeVersionText(candidate);
        var c2 = NormalizeVersionText(current);
        if (Version.TryParse(c1, out var v1) && Version.TryParse(c2, out var v2))
        {
            return v1 > v2;
        }

        return false;
    }

    public static (string? DownloadUrl, string? AssetName) PickZipAsset(JsonElement releaseRoot)
    {
        if (!releaseRoot.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        string? fallbackUrl = null;
        string? fallbackName = null;

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.StartsWith("SinGSH", StringComparison.OrdinalIgnoreCase))
            {
                return (url, name);
            }

            fallbackUrl ??= url;
            fallbackName ??= name;
        }

        return (fallbackUrl, fallbackName);
    }

    public static async Task DownloadFileAsync(
        string url,
        string destPath,
        IProgress<(long Downloaded, long? Total)>? progress = null,
        CancellationToken ct = default)
    {
        using var handler = new HttpClientHandler
        {
            UseProxy = true,
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
        };
        using var dlClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
        dlClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "SinGSH-Updater");

        using var resp = await dlClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength;
        var dir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long downloaded = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            downloaded += read;
            progress?.Report((downloaded, total));
        }
    }
}
