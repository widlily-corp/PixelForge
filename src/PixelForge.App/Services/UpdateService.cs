using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace PixelForge.App.Services;

/// <summary>
/// Implements update checking against GitHub Releases latest.json manifest.
/// </summary>
public class UpdateService : IUpdateService, IDisposable
{
    public const string DefaultManifestUrl = "https://raw.githubusercontent.com/widlily-corp/PixelForge/main/latest.json";

    private static readonly TimeSpan ManifestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "raw.githubusercontent.com",
        "release-assets.githubusercontent.com"
    };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _manifestUrl;
    private readonly string? _customCurrentVersion;
    private readonly ConcurrentDictionary<string, string> _expectedSha256ByUrl = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public string CurrentVersion => _customCurrentVersion ?? PixelForge.Core.AppVersionInfo.CurrentVersion;

    public UpdateService(HttpClient? httpClient = null, string? manifestUrl = null, string? currentVersion = null)
    {
        _ownsHttpClient = httpClient == null;
        _httpClient = httpClient ?? new HttpClient();
        _manifestUrl = manifestUrl ?? DefaultManifestUrl;
        _customCurrentVersion = currentVersion;
    }

    /// <summary>
    /// Validates that a URL uses HTTPS and points to an allowlisted GitHub host.
    /// </summary>
    public static bool IsAllowedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (uri.IsUnc || !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)
        {
            return false;
        }

        return AllowedHosts.Contains(uri.Host);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool silent = true, CancellationToken cancellationToken = default)
    {
        try
        {
            var manifest = await FetchManifestAsync(cancellationToken).ConfigureAwait(false);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = CurrentVersion,
                    ErrorMessage = "Invalid update manifest received."
                };
            }

            string normalizedUrl = manifest.DownloadUrl?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(normalizedUrl) && !IsAllowedDownloadUrl(normalizedUrl))
            {
                AppLogger.LogWarn("UpdateService", $"Rejected untrusted update download URL: {normalizedUrl}");
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = CurrentVersion,
                    ErrorMessage = "Update download URL is not from an allowed HTTPS GitHub host."
                };
            }

            if (!string.IsNullOrEmpty(normalizedUrl))
            {
                if (TryParseSha256(manifest.Sha256, out _))
                {
                    _expectedSha256ByUrl[normalizedUrl] = manifest.Sha256.Trim();
                }
                else
                {
                    _expectedSha256ByUrl.TryRemove(normalizedUrl, out _);
                }
            }

            bool isNewer = IsRemoteVersionNewer(manifest.Version, CurrentVersion);

            return new UpdateCheckResult
            {
                Success = true,
                IsUpdateAvailable = isNewer,
                CurrentVersion = CurrentVersion,
                LatestVersion = manifest.Version,
                ReleaseNotes = manifest.GetEffectiveReleaseNotes(),
                DownloadUrl = normalizedUrl,
                Sha256 = string.IsNullOrWhiteSpace(manifest.Sha256) ? null : manifest.Sha256.Trim()
            };
        }
        catch (Exception ex)
        {
            AppLogger.LogWarn("UpdateService", $"Update check failed: {ex.Message}");
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = CurrentVersion,
                ErrorMessage = silent ? null : $"Failed to check for updates: {ex.Message}"
            };
        }
    }

    public void OpenDownloadPage(string url)
    {
        if (!IsAllowedDownloadUrl(url))
        {
            AppLogger.LogWarn("UpdateService", $"Blocked opening untrusted download URL: {url}");
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = url.Trim(),
                UseShellExecute = true
            };
            using var process = Process.Start(psi);
        }
        catch (Exception ex)
        {
            AppLogger.LogWarn("UpdateService", $"Failed to open download page: {ex.Message}");
        }
    }

    /// <summary>
    /// Downloads the latest installer executable with progress reporting, verifies its SHA-256 hash against the manifest,
    /// and initiates the automated silent upgrade.
    /// </summary>
    public async Task<bool> DownloadAndInstallUpdateAsync(string downloadUrl, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!IsAllowedDownloadUrl(downloadUrl))
        {
            AppLogger.LogWarn("UpdateService", $"Rejected update download URL: {downloadUrl}");
            return false;
        }

        string normalizedUrl = downloadUrl.Trim();
        if (!_expectedSha256ByUrl.TryGetValue(normalizedUrl, out var expectedSha256))
        {
            try
            {
                var manifest = await FetchManifestAsync(cancellationToken).ConfigureAwait(false);
                if (manifest != null &&
                    string.Equals(manifest.DownloadUrl?.Trim(), normalizedUrl, StringComparison.OrdinalIgnoreCase))
                {
                    expectedSha256 = manifest.Sha256?.Trim() ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                AppLogger.LogWarn("UpdateService", $"Failed to fetch manifest for SHA-256 verification: {ex.Message}");
                return false;
            }
        }

        return await DownloadAndInstallUpdateAsync(normalizedUrl, expectedSha256 ?? string.Empty, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads the installer from an allowlisted HTTPS GitHub URL, verifies its SHA-256 digest,
    /// launches the installer directly without shell script generation, and shuts down the application cleanly.
    /// </summary>
    public async Task<bool> DownloadAndInstallUpdateAsync(
        string downloadUrl,
        string expectedSha256,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAllowedDownloadUrl(downloadUrl))
        {
            AppLogger.LogWarn("UpdateService", $"Rejected update download URL: {downloadUrl}");
            return false;
        }

        if (!TryParseSha256(expectedSha256, out var expectedHashBytes))
        {
            AppLogger.LogError("UpdateService", "Missing or invalid expected SHA-256 checksum for update installer. Aborting installation.");
            return false;
        }

        string tempDir = Path.GetTempPath();
        CleanupStaleTempFiles(tempDir);

        string installerPath = Path.Combine(tempDir, $"PixelForge_Update_{Guid.NewGuid():N}.exe");
        bool launched = false;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(DownloadTimeout);

            using var request = CreateRequest(HttpMethod.Get, downloadUrl.Trim());
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            if (response.RequestMessage?.RequestUri is { } finalUri && !IsAllowedDownloadUrl(finalUri.AbsoluteUri))
            {
                AppLogger.LogError("UpdateService", $"Blocked redirect to untrusted host during update download: {finalUri}");
                return false;
            }

            long? totalBytes = response.Content.Headers.ContentLength;

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var contentStream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false))
            await using (var fileStream = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long totalBytesRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length), timeoutCts.Token).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, bytesRead);
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), timeoutCts.Token).ConfigureAwait(false);
                    totalBytesRead += bytesRead;

                    if (totalBytes.HasValue && totalBytes.Value > 0)
                    {
                        double percentage = (double)totalBytesRead / totalBytes.Value;
                        progress?.Report(Math.Clamp(percentage, 0.0, 1.0));
                    }
                }
            }

            byte[] actualHashBytes = hasher.GetHashAndReset();
            if (!CryptographicOperations.FixedTimeEquals(actualHashBytes, expectedHashBytes))
            {
                AppLogger.LogError(
                    "UpdateService",
                    $"Installer SHA-256 verification failed! Expected={Convert.ToHexString(expectedHashBytes)}, Actual={Convert.ToHexString(actualHashBytes)}");
                return false;
            }

            progress?.Report(1.0);

            if (!LaunchInstaller(installerPath))
            {
                return false;
            }

            launched = true;
            ShutdownApplication();
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("UpdateService", "Failed to download or install update.", ex);
            return false;
        }
        finally
        {
            if (!launched)
            {
                TryDeleteFile(installerPath);
            }
        }
    }

    protected virtual bool LaunchInstaller(string installerPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = false,
            CreateNoWindow = false
        };

        using var process = Process.Start(psi);
        return process != null;
    }

    protected virtual void ShutdownApplication()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.Post(() => desktop.Shutdown(0));
        }
    }

    private async Task<UpdateManifest?> FetchManifestAsync(CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ManifestTimeout);

        using var request = CreateRequest(HttpMethod.Get, _manifestUrl);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<UpdateManifest>(cancellationToken: timeoutCts.Token).ConfigureAwait(false);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        if (!request.Headers.UserAgent.TryParseAdd($"PixelForge/{CurrentVersion}"))
        {
            request.Headers.UserAgent.TryParseAdd("PixelForge/1.0");
        }
        return request;
    }

    private static bool TryParseSha256(string? hex, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string trimmed = hex.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(trimmed);
            return bytes.Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void CleanupStaleTempFiles(string tempDir)
    {
        try
        {
            DateTime cutoffUtc = DateTime.UtcNow.AddHours(-1);
            foreach (string pattern in new[] { "PixelForge_Update_*.exe", "PixelForge_Updater_*.cmd" })
            {
                foreach (string file in Directory.EnumerateFiles(tempDir, pattern))
                {
                    try
                    {
                        if (File.GetCreationTimeUtc(file) < cutoffUtc)
                        {
                            File.Delete(file);
                        }
                    }
                    catch
                    {
                        // Ignore files locked by running processes
                    }
                }
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    /// <summary>
    /// Compares two semantic version strings according to SemVer 2.0.0 rules (including pre-release precedence).
    /// </summary>
    public static bool IsRemoteVersionNewer(string remoteVersion, string localVersion)
    {
        if (!TryParseSemVer(remoteVersion, out var remote) || !TryParseSemVer(localVersion, out var local))
        {
            return false;
        }

        int coreCompare = CompareCoreVersions(remote.CoreParts, local.CoreParts);
        if (coreCompare != 0)
        {
            return coreCompare > 0;
        }

        // No pre-release has higher precedence than any pre-release (1.2.0 > 1.2.0-beta.1)
        if (remote.PreRelease == null && local.PreRelease == null)
        {
            return false;
        }
        if (remote.PreRelease == null)
        {
            return true;
        }
        if (local.PreRelease == null)
        {
            return false;
        }

        return ComparePreRelease(remote.PreRelease, local.PreRelease) > 0;
    }

    private static bool TryParseSemVer(string? versionString, out (int[] CoreParts, string[]? PreRelease) parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(versionString))
        {
            return false;
        }

        string cleaned = versionString.Trim().TrimStart('v', 'V');

        // Strip build metadata (+...)
        int plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        string corePart;
        string[]? preRelease = null;
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            corePart = cleaned[..dashIdx];
            string prePart = cleaned[(dashIdx + 1)..];
            if (string.IsNullOrWhiteSpace(prePart))
            {
                return false;
            }
            preRelease = prePart.Split('.');
        }
        else
        {
            corePart = cleaned;
        }

        string[] rawCore = corePart.Split('.');
        if (rawCore.Length == 0 || rawCore.Length > 4)
        {
            return false;
        }

        int[] coreNumbers = new int[4];
        for (int i = 0; i < rawCore.Length; i++)
        {
            if (!int.TryParse(rawCore[i], out int num) || num < 0)
            {
                return false;
            }
            coreNumbers[i] = num;
        }

        parsed = (coreNumbers, preRelease);
        return true;
    }

    private static int CompareCoreVersions(int[] left, int[] right)
    {
        int len = Math.Max(left.Length, right.Length);
        for (int i = 0; i < len; i++)
        {
            int l = i < left.Length ? left[i] : 0;
            int r = i < right.Length ? right[i] : 0;
            if (l != r)
            {
                return l.CompareTo(r);
            }
        }
        return 0;
    }

    private static int ComparePreRelease(string[] left, string[] right)
    {
        int minLen = Math.Min(left.Length, right.Length);
        for (int i = 0; i < minLen; i++)
        {
            string l = left[i];
            string r = right[i];

            bool lIsNum = int.TryParse(l, out int lNum);
            bool rIsNum = int.TryParse(r, out int rNum);

            if (lIsNum && rIsNum)
            {
                int cmp = lNum.CompareTo(rNum);
                if (cmp != 0) return cmp;
            }
            else if (lIsNum != rIsNum)
            {
                // Numeric identifiers always have lower precedence than non-numeric identifiers
                return lIsNum ? -1 : 1;
            }
            else
            {
                int cmp = string.Compare(l, r, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}
