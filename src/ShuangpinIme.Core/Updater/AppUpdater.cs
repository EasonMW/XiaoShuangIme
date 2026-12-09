using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Core.Updater;

public sealed record AppUpdateCheckResult(
    bool Success,
    bool HasUpdate,
    string CurrentVersion,
    string LatestVersion,
    string Notes,
    string ReleasePageUrl,
    string DownloadUrl,
    string? ErrorMessage = null);

/// <summary>
/// Checks GitHub (EasonMW/XiaoShuangIme) for software updates.
/// Priority:
/// 1. GitHub Releases API (real-time, zero CDN cache delay)
/// 2. raw.githubusercontent.com version.json with cache-busting timestamp
/// 3. jsDelivr CDN fallback
/// </summary>
public static class AppUpdater
{
    public const string RepoOwner = "EasonMW";
    public const string RepoName = "XiaoShuangIme";
    public const string ReleasesUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    private const string ReleasesApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public static async Task<AppUpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangIme-Updater/1.6");
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

        string? lastErr = null;

        // 1. Real-time GitHub Releases API
        try
        {
            string json = await http.GetStringAsync(ReleasesApiUrl, ct);
            var rel = JsonSerializer.Deserialize(json, CoreJsonContext.Default.GitHubReleaseInfo);
            if (rel is not null && !string.IsNullOrWhiteSpace(rel.TagName))
            {
                string ver = rel.TagName.TrimStart('v', 'V');
                bool hasUpdate = CompareVersions(ver, currentVersion) > 0;
                string notes = string.IsNullOrWhiteSpace(rel.Body) ? $"GitHub Release {rel.TagName}" : rel.Body.Trim();
                if (notes.Length > 240) notes = notes[..240] + "...";
                string pageUrl = !string.IsNullOrWhiteSpace(rel.HtmlUrl) ? rel.HtmlUrl : ReleasesUrl;
                string dlUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/v{ver}/XiaoShuangIme_Setup_{ver}.exe";
                return new AppUpdateCheckResult(true, hasUpdate, currentVersion, ver, notes, pageUrl, dlUrl);
            }
        }
        catch (Exception ex)
        {
            lastErr = ex.Message;
        }

        // 2. Fallback: raw.githubusercontent.com (with cache-buster) -> jsDelivr
        long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string[] fallbackUrls =
        [
            $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/main/version.json?t={ts}",
            $"https://cdn.jsdelivr.net/gh/{RepoOwner}/{RepoName}@main/version.json"
        ];

        foreach (var url in fallbackUrls)
        {
            try
            {
                string json = await http.GetStringAsync(url, ct);
                var info = JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppVersionInfo);
                if (info is null || string.IsNullOrWhiteSpace(info.Version)) continue;

                string ver = info.Version.TrimStart('v', 'V');
                bool hasUpdate = CompareVersions(ver, currentVersion) > 0;
                string dlUrl = !string.IsNullOrWhiteSpace(info.DownloadUrl)
                    ? info.DownloadUrl
                    : $"https://github.com/{RepoOwner}/{RepoName}/releases/download/v{ver}/XiaoShuangIme_Setup_{ver}.exe";

                return new AppUpdateCheckResult(true, hasUpdate, currentVersion, ver, info.Notes, ReleasesUrl, dlUrl);
            }
            catch (Exception ex)
            {
                lastErr = ex.Message;
            }
        }

        return new AppUpdateCheckResult(false, false, currentVersion, currentVersion, "", ReleasesUrl, "", lastErr ?? "无法连接更新服务器");
    }

    private static int CompareVersions(string a, string b)
    {
        var va = Version.TryParse(a.TrimStart('v', 'V'), out var pa) ? pa : new Version(0, 0, 0);
        var vb = Version.TryParse(b.TrimStart('v', 'V'), out var pb) ? pb : new Version(0, 0, 0);
        return va.CompareTo(vb);
    }
}
