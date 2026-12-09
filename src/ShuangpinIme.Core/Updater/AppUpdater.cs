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

    public static async Task<(bool Success, string? InstallerPath, string? Error)> DownloadInstallerAsync(
        string downloadUrl,
        string version,
        Action<int>? onProgress = null,
        CancellationToken ct = default)
    {
        string safeVer = version.TrimStart('v', 'V');
        string destPath = Path.Combine(Path.GetTempPath(), $"XiaoShuangIme_Setup_{safeVer}.exe");
        string tmpPath = destPath + ".tmp";

        string[] candidateUrls =
        [
            downloadUrl,
            $"https://ghfast.top/{downloadUrl}",
            $"https://gh-proxy.com/{downloadUrl}"
        ];

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangIme-Updater/1.7");

        string? lastErr = null;
        foreach (var url in candidateUrls)
        {
            try
            {
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    lastErr = $"HTTP {(int)resp.StatusCode}";
                    continue;
                }

                long total = resp.Content.Headers.ContentLength ?? -1;
                long downloaded = 0;
                int lastPct = -1;

                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = File.Create(tmpPath))
                {
                    byte[] buffer = new byte[65536];
                    int read;
                    while ((read = await src.ReadAsync(buffer, ct)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                        downloaded += read;
                        if (total > 0)
                        {
                            int pct = (int)Math.Clamp(downloaded * 100L / total, 0, 100);
                            if (pct != lastPct)
                            {
                                lastPct = pct;
                                onProgress?.Invoke(pct);
                            }
                        }
                    }
                }

                // Verify PE header ("MZ") and reasonable installer size (> 1MB)
                var fi = new FileInfo(tmpPath);
                if (fi.Length > 1024 * 1024)
                {
                    byte[] hdr = new byte[2];
                    using (var check = File.OpenRead(tmpPath))
                        _ = check.Read(hdr, 0, 2);

                    if (hdr[0] == (byte)'M' && hdr[1] == (byte)'Z')
                    {
                        File.Move(tmpPath, destPath, overwrite: true);
                        onProgress?.Invoke(100);
                        return (true, destPath, null);
                    }
                }

                lastErr = "下载的安装包校验失败";
            }
            catch (Exception ex)
            {
                lastErr = ex.Message;
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }
        }

        return (false, null, lastErr ?? "下载失败");
    }

    private static int CompareVersions(string a, string b)
    {
        var va = Version.TryParse(a.TrimStart('v', 'V'), out var pa) ? pa : new Version(0, 0, 0);
        var vb = Version.TryParse(b.TrimStart('v', 'V'), out var pb) ? pb : new Version(0, 0, 0);
        return va.CompareTo(vb);
    }
}
