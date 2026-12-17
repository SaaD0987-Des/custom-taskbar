using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CustomTaskbar
{
    /// <summary>Result of a GitHub latest-release check.</summary>
    public sealed class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool UpdateAvailable { get; set; }
        public string LatestVersion { get; set; }
        public string ReleaseNotes { get; set; }
        public string DownloadUrl { get; set; }
        public string AssetName { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// Update check against the public GitHub releases API for
    /// SaaD0987-Des/custom-taskbar (no token; a User-Agent is required by
    /// GitHub). A 404 means no release has been published yet and is
    /// reported as Success with an explanatory Error and no update.
    /// Downloads go to %TEMP%\CustomTaskbarUpdate.
    /// </summary>
    public sealed class UpdateService
    {
        private const string LatestReleaseUrl =
            "https://api.github.com/repos/SaaD0987-Des/custom-taskbar/releases/latest";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "CustomTaskbar/" + Versioning.CurrentVersion);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public async Task<UpdateCheckResult> CheckAsync()
        {
            var result = new UpdateCheckResult();
            try
            {
                using (var response = await Http.GetAsync(LatestReleaseUrl)
                           .ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        result.Success = true;
                        result.UpdateAvailable = false;
                        result.Error = "No releases published yet.";
                        return result;
                    }
                    if (!response.IsSuccessStatusCode)
                    {
                        result.Success = false;
                        result.Error = "GitHub returned HTTP "
                            + (int)response.StatusCode + ".";
                        return result;
                    }

                    var json = await response.Content.ReadAsStringAsync()
                        .ConfigureAwait(false);
                    ParseRelease(json, result);
                    result.Success = true;
                    result.UpdateAvailable = Versioning.IsNewer(
                        Versioning.CurrentVersion, result.LatestVersion);
                    if (result.UpdateAvailable && string.IsNullOrEmpty(result.DownloadUrl))
                        result.Error = "A newer version exists but the release "
                            + "has no installer (.exe) asset.";
                    return result;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("UpdateService.CheckAsync failed", ex);
                result.Success = false;
                result.UpdateAvailable = false;
                result.Error = "Update check failed: " + ex.Message;
                return result;
            }
        }

        private static void ParseRelease(string json, UpdateCheckResult result)
        {
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                JsonElement el;
                if (root.TryGetProperty("tag_name", out el)
                    && el.ValueKind == JsonValueKind.String)
                    result.LatestVersion = el.GetString();
                if (root.TryGetProperty("body", out el)
                    && el.ValueKind == JsonValueKind.String)
                    result.ReleaseNotes = el.GetString();

                JsonElement assets;
                if (!root.TryGetProperty("assets", out assets)
                    || assets.ValueKind != JsonValueKind.Array)
                    return;

                string fallbackUrl = null, fallbackName = null;
                foreach (var asset in assets.EnumerateArray())
                {
                    JsonElement nameEl, urlEl;
                    if (!asset.TryGetProperty("name", out nameEl)
                        || nameEl.ValueKind != JsonValueKind.String)
                        continue;
                    if (!asset.TryGetProperty("browser_download_url", out urlEl)
                        || urlEl.ValueKind != JsonValueKind.String)
                        continue;
                    var name = nameEl.GetString();
                    var url = urlEl.GetString();
                    if (string.IsNullOrEmpty(name)
                        || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (fallbackUrl == null)
                    {
                        fallbackUrl = url;
                        fallbackName = name;
                    }
                    if (name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Installer", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.DownloadUrl = url;
                        result.AssetName = name;
                        return;
                    }
                }
                result.DownloadUrl = fallbackUrl;
                result.AssetName = fallbackName;
            }
        }

        /// <summary>
        /// Downloads the installer to a temp file, reporting 0..1 progress
        /// when the server sends a content length. Returns the file path,
        /// or null on failure (cancellation is rethrown).
        /// </summary>
        public async Task<string> DownloadAsync(string url,
            IProgress<double> progress, CancellationToken ct)
        {
            string destination = null;
            try
            {
                if (string.IsNullOrWhiteSpace(url)) return null;
                var dir = Path.Combine(Path.GetTempPath(), "CustomTaskbarUpdate");
                Directory.CreateDirectory(dir);
                var fileName = SafeFileName(url);
                destination = Path.Combine(dir, fileName);

                using (var response = await Http.GetAsync(url,
                           HttpCompletionOption.ResponseHeadersRead, ct)
                           .ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long? total = response.Content.Headers.ContentLength;
                    using (var source = await response.Content.ReadAsStreamAsync(ct)
                               .ConfigureAwait(false))
                    using (var target = new FileStream(destination, FileMode.Create,
                               FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        long received = 0;
                        int read;
                        while ((read = await source.ReadAsync(buffer, 0,
                                   buffer.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await target.WriteAsync(buffer, 0, read, ct)
                                .ConfigureAwait(false);
                            received += read;
                            if (progress != null && total.HasValue && total.Value > 0)
                                progress.Report(Math.Min(1.0,
                                    (double)received / total.Value));
                        }
                    }
                }
                if (progress != null) progress.Report(1.0);
                Logger.Info("UpdateService: downloaded installer to " + destination);
                return destination;
            }
            catch (OperationCanceledException)
            {
                TryDelete(destination);
                throw;
            }
            catch (Exception ex)
            {
                Logger.Error("UpdateService.DownloadAsync failed", ex);
                TryDelete(destination);
                return null;
            }
        }

        private static string SafeFileName(string url)
        {
            try
            {
                var name = Path.GetFileName(new Uri(url).AbsolutePath);
                name = Uri.UnescapeDataString(name ?? "");
                foreach (var c in Path.GetInvalidFileNameChars())
                    name = name.Replace(c, '_');
                if (string.IsNullOrWhiteSpace(name)
                    || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = "CustomTaskbar-Setup.exe";
                return name;
            }
            catch
            {
                return "CustomTaskbar-Setup.exe";
            }
        }

        private static void TryDelete(string path)
        {
            try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); }
            catch { /* best-effort */ }
        }
    }
}
