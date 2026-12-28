// SPDX-License-Identifier: MIT
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using SnapdragonFedoraPrep.Models;

namespace SnapdragonFedoraPrep.Services;

public sealed record DownloadProgress(long BytesReceived, long TotalBytes, double SpeedMBps);

public static class DownloadService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("SnapdragonFedoraPrep/2.0");
        return c;
    }

    public static async Task<IsoMetadata> FetchFedora45MetadataAsync(
        FedoraEdition edition = FedoraEdition.Silverblue45,
        CancellationToken ct = default)
    {
        string targetVariant = edition == FedoraEdition.Workstation45 ? "Workstation" : "Silverblue";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://fedoraproject.org/releases.json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token).ConfigureAwait(false);
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                var version = elem.TryGetProperty("version", out var v) ? v.GetString() : null;
                var arch = elem.TryGetProperty("arch", out var a) ? a.GetString() : null;
                var variant = elem.TryGetProperty("variant", out var varEl) ? varEl.GetString() : null;
                var link = elem.TryGetProperty("link", out var l) ? l.GetString() : null;
                if (version == "45" && arch == "aarch64" && variant == targetVariant &&
                    link != null && link.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
                {
                    var sha = elem.TryGetProperty("sha256", out var s) ? s.GetString()?.ToLowerInvariant() ?? "" : "";
                    long size = edition == FedoraEdition.Silverblue45 ? AppConstants.FallbackSilverblueIsoSize : 0;
                    if (elem.TryGetProperty("size", out var szEl))
                    {
                        if (szEl.ValueKind == JsonValueKind.Number) size = szEl.GetInt64();
                        else if (szEl.ValueKind == JsonValueKind.String && long.TryParse(szEl.GetString(), out var parsed)) size = parsed;
                    }
                    return new IsoMetadata
                    {
                        Edition = edition,
                        FileName = Path.GetFileName(new Uri(link).LocalPath),
                        Url = link,
                        Sha256 = sha,
                        SizeBytes = size,
                        FromLiveFeed = true
                    };
                }
            }
        }
        catch { }

        return edition == FedoraEdition.Workstation45
            ? new IsoMetadata
            {
                Edition = FedoraEdition.Workstation45,
                FileName = AppConstants.FallbackWorkstationIsoName,
                Url = AppConstants.FallbackWorkstationIsoUrl,
                Sha256 = "",
                SizeBytes = 0,
                FromLiveFeed = false
            }
            : new IsoMetadata();
    }

    public static async Task DownloadWithResumeAsync(
        string url,
        string destinationPath,
        long expectedTotalBytes,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        long existing = File.Exists(destinationPath) ? new FileInfo(destinationPath).Length : 0;

        if (expectedTotalBytes > 0 && existing == expectedTotalBytes)
        {
            progress?.Report(new DownloadProgress(existing, expectedTotalBytes, 0));
            return;
        }

        if (expectedTotalBytes > 0 && existing > expectedTotalBytes)
        {
            File.Delete(destinationPath);
            existing = 0;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0)
            req.Headers.Range = new RangeHeaderValue(existing, null);

        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (existing > 0 && resp.StatusCode == System.Net.HttpStatusCode.OK)
        {
            existing = 0;
        }
        else
        {
            resp.EnsureSuccessStatusCode();
        }

        long total = resp.Content.Headers.ContentLength.HasValue
            ? existing + resp.Content.Headers.ContentLength.Value
            : expectedTotalBytes;

        var mode = existing > 0 ? FileMode.Append : FileMode.Create;
        await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fileStream = new FileStream(destinationPath, mode, FileAccess.Write, FileShare.None, 81920, true);

        var buffer = new byte[81920];
        long received = existing;
        var startedAt = DateTime.UtcNow;
        var lastReport = startedAt;
        long bytesSinceStart = 0;

        while (true)
        {
            int read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            bytesSinceStart += read;

            var now = DateTime.UtcNow;
            if ((now - lastReport).TotalMilliseconds >= 150)
            {
                var elapsed = Math.Max(0.1, (now - startedAt).TotalSeconds);
                var speed = bytesSinceStart / (1024.0 * 1024.0) / elapsed;
                progress?.Report(new DownloadProgress(received, total, speed));
                lastReport = now;
            }
        }

        progress?.Report(new DownloadProgress(received, total > 0 ? total : received, 0));
    }

    public static async Task<string> ComputeSha256Async(string filePath, IProgress<double>? progress, CancellationToken ct)
    {
        var fi = new FileInfo(filePath);
        long total = Math.Max(1, fi.Length);
        using var sha = SHA256.Create();
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true);

        var buffer = new byte[1024 * 1024];
        long processed = 0;
        var lastReport = DateTime.UtcNow;
        while (true)
        {
            int read = await fs.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            sha.TransformBlock(buffer, 0, read, null, 0);
            processed += read;
            var now = DateTime.UtcNow;
            if ((now - lastReport).TotalMilliseconds >= 100)
            {
                progress?.Report(processed * 100.0 / total);
                lastReport = now;
            }
        }
        sha.TransformFinalBlock([], 0, 0);
        progress?.Report(100);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }
}
