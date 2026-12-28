using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamDream
{
    /// <summary>
    /// Self-updater. Checks the latest GitHub release of the (public) StreamDream repo for a newer
    /// StreamDream.exe, downloads it, and swaps it in place of the running exe. Windows lets a
    /// running exe be renamed (not deleted), so the running copy moves to StreamDream.exe.old and
    /// the new one takes its name. The next launch runs the new version and deletes the .old file.
    /// </summary>
    internal static class UpdateService
    {
        // Releases live on the app's own repo, which must be public: the check and download are
        // anonymous. Anonymous API calls are limited to 60 an hour per IP address.
        private const string ReleasesOwner = "ConorWHart";
        private const string ReleasesRepo = "StreamDream";
        private const string AssetName = "StreamDream.exe";

        public sealed record UpdateInfo(Version Version, string DownloadUrl, long Size, string? Sha256, string ReleasePageUrl);

        private static readonly HttpClient Http = CreateHttpClient();

        public static Version CurrentVersion { get; } = Normalize(
            Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

        public static string CurrentVersionText => CurrentVersion.ToString(3);

        public static string ReleasesPageUrl => $"https://github.com/{ReleasesOwner}/{ReleasesRepo}/releases/latest";

        private static string? ExePath => Environment.ProcessPath;

        /// <summary>
        /// False in Debug builds (so testing in Visual Studio never swaps the exe in bin\Debug)
        /// and when the app isn't running as StreamDream.exe.
        /// </summary>
        public static bool IsEnabled
        {
            get
            {
#if DEBUG
                return false;
#else
                return ExePath != null
                    && string.Equals(Path.GetFileName(ExePath), AssetName, StringComparison.OrdinalIgnoreCase);
#endif
            }
        }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            // GitHub's API rejects requests without a User-Agent
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("StreamDream-Updater", "1.0"));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            return client;
        }

        /// <summary>Compares on major.minor.build only, so "1.2.0" and "1.2.0.0" are equal.</summary>
        private static Version Normalize(Version v) => new Version(v.Major, v.Minor, Math.Max(v.Build, 0));

        private static Version? ParseVersion(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            text = text.Trim().TrimStart('v', 'V');
            int suffix = text.IndexOfAny(new[] { '-', '+', ' ' });
            if (suffix >= 0)
                text = text[..suffix];

            return Version.TryParse(text, out var v) ? Normalize(v) : null;
        }

        /// <summary>Version stamped in an exe's file version resource, or null.</summary>
        private static Version? GetFileVersion(string path)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                return ParseVersion(info.FileVersion) ?? ParseVersion(info.ProductVersion);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Returns the latest release if it is newer than this copy and has a StreamDream.exe
        /// asset, otherwise null. Drafts and pre-releases are never returned by /releases/latest.
        /// </summary>
        public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
        {
            string url = $"https://api.github.com/repos/{ReleasesOwner}/{ReleasesRepo}/releases/latest";
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);

            // 404: no releases yet (or the repo doesn't exist)
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;

            var version = ParseVersion(root.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null);
            if (version == null || version <= CurrentVersion)
                return null;

            string pageUrl = root.TryGetProperty("html_url", out var html) ? html.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

            if (!root.TryGetProperty("assets", out var assets))
                return null;

            foreach (var asset in assets.EnumerateArray())
            {
                if (!string.Equals(asset.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string? downloadUrl = asset.GetProperty("browser_download_url").GetString();
                long size = asset.TryGetProperty("size", out var s) ? s.GetInt64() : -1;

                // GitHub records a SHA-256 for every uploaded asset as "sha256:<hex>"
                string? sha256 = null;
                if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String)
                {
                    string d = digest.GetString() ?? "";
                    if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        sha256 = d["sha256:".Length..];
                }

                return downloadUrl == null ? null : new UpdateInfo(version, downloadUrl, size, sha256, pageUrl);
            }

            return null;
        }

        /// <summary>
        /// True when the exe on disk is already this version or newer: another running copy
        /// installed it, or this copy did earlier and hasn't restarted.
        /// </summary>
        public static bool IsAlreadyInstalled(UpdateInfo update)
        {
            if (ExePath == null || !File.Exists(ExePath))
                return false;
            var onDisk = GetFileVersion(ExePath);
            return onDisk != null && onDisk >= update.Version;
        }

        /// <summary>
        /// Downloads the update next to the running exe, checks it, and swaps it in.
        /// Throws if anything fails; the running exe is left in place in that case.
        /// </summary>
        public static async Task InstallAsync(UpdateInfo update, CancellationToken ct = default)
        {
            string exePath = ExePath ?? throw new InvalidOperationException("Unknown exe path.");
            string downloadPath = exePath + ".download";
            string oldPath = exePath + ".old";

            try
            {
                using (var response = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    await using var target = new FileStream(downloadPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    await source.CopyToAsync(target, ct).ConfigureAwait(false);
                }

                VerifyDownload(update, downloadPath);

                // A leftover .old from an earlier update; harmless if it can't be removed yet
                TryDelete(oldPath);

                File.Move(exePath, oldPath, overwrite: true);
                try
                {
                    File.Move(downloadPath, exePath);
                }
                catch
                {
                    // Put the running exe back so the app still starts next time
                    File.Move(oldPath, exePath, overwrite: true);
                    throw;
                }
            }
            finally
            {
                TryDelete(downloadPath);
            }
        }

        private static void VerifyDownload(UpdateInfo update, string path)
        {
            var file = new FileInfo(path);
            if (update.Size > 0 && file.Length != update.Size)
                throw new InvalidDataException($"Download size {file.Length} doesn't match the release ({update.Size}).");

            if (update.Sha256 != null)
            {
                using var stream = File.OpenRead(path);
                string actual = Convert.ToHexString(SHA256.HashData(stream));
                if (!string.Equals(actual, update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Download checksum doesn't match the release.");
            }

            // The exe must carry the version its release is tagged with. Otherwise a release
            // built without bumping <Version> would be downloaded again on every launch.
            var fileVersion = GetFileVersion(path);
            if (fileVersion == null || fileVersion < update.Version)
                throw new InvalidDataException($"Downloaded exe reports version {fileVersion?.ToString() ?? "unknown"}, expected {update.Version}.");
        }

        /// <summary>
        /// Removes StreamDream.exe.old and any partial download left by an earlier update.
        /// Retries for a while, because the old copy may still be closing when this one starts.
        /// </summary>
        public static async Task CleanupAsync()
        {
            if (ExePath == null)
                return;

            string oldPath = ExePath + ".old";
            TryDelete(ExePath + ".download");

            for (int attempt = 0; attempt < 10 && File.Exists(oldPath); attempt++)
            {
                if (TryDelete(oldPath))
                    return;
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
        }

        /// <summary>Starts the updated exe. The caller then shuts this copy down.</summary>
        public static void StartUpdatedApp()
        {
            string exePath = ExePath ?? throw new InvalidOperationException("Unknown exe path.");
            Process.Start(new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? ""
            });
        }

        private static bool TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Update cleanup: couldn't delete {path}: {ex.Message}");
                return false;
            }
        }
    }
}
