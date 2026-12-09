using System.Net.Http;

namespace ShuangpinIme.Core.Lexicon;

public sealed record DictUpdateResult(bool Success, int UpdatedFiles, string Message);

/// <summary>
/// Downloads & updates open-source rime-ice (雾凇拼音) dictionaries in the background with CDN fallback.
/// </summary>
public static class LexiconUpdater
{
    private static readonly (string FileName, string[] Urls)[] Sources =
    [
        (
            "8105.dict.yaml",
            [
                "https://cdn.jsdelivr.net/gh/iDvel/rime-ice@main/cn_dicts/8105.dict.yaml",
                "https://raw.githubusercontent.com/iDvel/rime-ice/main/cn_dicts/8105.dict.yaml"
            ]
        ),
        (
            "base.dict.yaml",
            [
                "https://cdn.jsdelivr.net/gh/iDvel/rime-ice@main/cn_dicts/base.dict.yaml",
                "https://raw.githubusercontent.com/iDvel/rime-ice/main/cn_dicts/base.dict.yaml"
            ]
        ),
        (
            "ext.dict.yaml",
            [
                "https://cdn.jsdelivr.net/gh/iDvel/rime-ice@main/cn_dicts/ext.dict.yaml",
                "https://raw.githubusercontent.com/iDvel/rime-ice/main/cn_dicts/ext.dict.yaml"
            ]
        )
    ];

    public static async Task<DictUpdateResult> UpdateRimeIceAsync(string dictsDirectory, CancellationToken ct = default)
    {
        Directory.CreateDirectory(dictsDirectory);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ShuangpinIme/1.0");

        int updated = 0;
        var errors = new List<string>();

        foreach (var (fileName, urls) in Sources)
        {
            ct.ThrowIfCancellationRequested();
            string destPath = Path.Combine(dictsDirectory, fileName);
            string tmpPath = $"{destPath}.{Guid.NewGuid():N}.tmp";
            bool downloaded = false;
            string? lastError = null;

            foreach (var url in urls)
            {
                try
                {
                    using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!resp.IsSuccessStatusCode)
                    {
                        lastError = $"HTTP {(int)resp.StatusCode}";
                        continue;
                    }

                    await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                    await using (var dst = File.Create(tmpPath))
                    {
                        await src.CopyToAsync(dst, ct);
                    }

                    // Basic sanity validation
                    var fi = new FileInfo(tmpPath);
                    if (fi.Length > 1024)
                    {
                        ct.ThrowIfCancellationRequested();
                        File.Move(tmpPath, destPath, overwrite: true);
                        updated++;
                        downloaded = true;
                        break;
                    }
                    lastError = "文件内容为空或不完整";
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex.Message;
                }
                finally
                {
                    if (File.Exists(tmpPath))
                    {
                        try { File.Delete(tmpPath); } catch { }
                    }
                }
            }

            if (!downloaded)
                errors.Add($"{fileName}: {lastError ?? "下载失败"}");
        }

        string summary = $"已更新 {updated}/{Sources.Length} 个雾凇拼音词库文件。";
        if (errors.Count > 0)
            summary += $"\n{string.Join("\n", errors)}";
        return new DictUpdateResult(errors.Count == 0, updated, summary);
    }
}
