using System.Net.Http;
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
/// Checks GitHub (EasonMW/XiaoShuangIme) for software updates via jsDelivr CDN + raw GitHub fallback.
/// </summary>
public static class AppUpdater
{
    public const string RepoOwner = "EasonMW";
    public const string RepoName = "XiaoShuangIme";
    public const string ReleasesUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly string[] VersionUrls =
    [
        $"https://cdn.jsdelivr.net/gh/{RepoOwner}/{RepoName}@main/version.json",
        $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/main/version.json"
    ];

    public static async Task<AppUpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangIme-Updater/1.0");

        string? lastErr = null;
        foreach (var url in VersionUrls)
        {
            try
            {
                string json = await http.GetStringAsync(url, ct);
                var info = JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppVersionInfo);
                if (info is null || string.IsNullOrWhiteSpace(info.Version)) continue;

                bool hasUpdate = CompareVersions(info.Version, currentVersion) > 0;
                string dlUrl = !string.IsNullOrWhiteSpace(info.DownloadUrl)
                    ? info.DownloadUrl
                    : $"https://github.com/{RepoOwner}/{RepoName}/releases/download/v{info.Version}/XiaoShuangIme_Setup_{info.Version}.exe";

                return new AppUpdateCheckResult(true, hasUpdate, currentVersion, info.Version, info.Notes, ReleasesUrl, dlUrl);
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
