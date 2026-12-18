using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dzmac.Core
{
    /// <summary>
    ///     Downloads a release's OpenMAC.Setup.exe and the SHA256SUMS.txt published beside it, and runs the setup only
    ///     when the file matches its published SHA-256. Every download is HTTPS from GitHub's release hosts.
    /// </summary>
    internal static class OpenMacUpdater
    {
        internal const string ChecksumsAssetName = "SHA256SUMS.txt";
        private const long MaximumSetupBytes = 100L * 1024 * 1024;
        private const int MaximumChecksumBytes = 64 * 1024;
        private const int MaximumRedirects = 5;
        private static readonly string[] TrustedHosts =
        {
            "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
        };

        /// <summary>The SHA256SUMS.txt URL in the same release download folder as <paramref name="setup"/>.</summary>
        public static Uri ChecksumsUrlFor(Uri setup)
        {
            var path = setup.AbsolutePath;
            var folder = path.Substring(0, path.LastIndexOf('/') + 1);
            return new UriBuilder(setup) { Path = folder + ChecksumsAssetName, Query = string.Empty, Fragment = string.Empty }.Uri;
        }

        /// <summary>The expected SHA-256 (lower-case hex) of <paramref name="fileName"/> in a sha256sum-style listing.</summary>
        public static string? FindChecksum(string checksums, string fileName)
        {
            string? expected = null;
            foreach (var raw in checksums.TrimStart('\uFEFF').Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length < 66 || !char.IsWhiteSpace(line[64])) continue;
                var name = line.Substring(64).TrimStart();
                if (name.StartsWith("*", StringComparison.Ordinal)) name = name.Substring(1);
                if (!string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) continue;

                var hash = line.Substring(0, 64).ToLowerInvariant();
                if (!hash.All(Uri.IsHexDigit) || (expected != null && expected != hash))
                    throw new InvalidDataException($"Invalid or conflicting SHA-256 entries for {fileName}.");
                expected = hash;
            }
            return expected;
        }

        /// <summary>Downloads the setup and its checksum listing; returns the path of the verified setup.</summary>
        public static async Task<string> DownloadVerifiedSetupAsync(Uri setup, Version version, IProgress<int>? progress = null,
            CancellationToken cancellationToken = default)
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"OpenMAC/{AppIdentity.VersionText}");

            return await DownloadVerifiedSetupAsync(client, setup, version, progress, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<string> DownloadVerifiedSetupAsync(HttpClient client, Uri setup, Version version,
            IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            var checksumText = Encoding.UTF8.GetString(await DownloadAsync(client, ChecksumsUrlFor(setup), MaximumChecksumBytes, null, cancellationToken).ConfigureAwait(false));
            var expected = FindChecksum(checksumText, OpenMacReleaseCheck.SetupAssetName)
                ?? throw new InvalidDataException($"The release has no SHA-256 for {OpenMacReleaseCheck.SetupAssetName}, so OpenMAC will not run it.");

            var bytes = await DownloadAsync(client, setup, MaximumSetupBytes, progress, cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0) throw new InvalidDataException("The downloaded setup is empty.");
            var actual = Sha256Hex(bytes);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The downloaded setup does not match the SHA-256 published with the release. It was not run.");
            }

            var folder = Path.Combine(Path.GetTempPath(), "OpenMAC-update");
            Directory.CreateDirectory(folder);
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, $"OpenMAC.Setup-{version}-{Guid.NewGuid():N}.exe");
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
            Verified[Path.GetFullPath(path)] = actual;
            Diagnostics.Info("update_download_verified", ("version", version.ToString()), ("sha256", actual));
            return path;
        }

        /// <summary>Setups this process downloaded and verified, with their SHA-256.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Verified =
            new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        ///     Starts a setup that <see cref="DownloadVerifiedSetupAsync(Uri, Version, IProgress{int}?, CancellationToken)"/>
        ///     verified. The file sits in the user's temp folder, which other programs of the same user can change, and the
        ///     desktop app runs elevated. So the file is held open without write or delete sharing, its SHA-256 is checked
        ///     again through that handle, and it is started while it cannot be replaced. The caller should exit so the
        ///     setup can replace OpenMAC's files.
        /// </summary>
        public static void RunSetup(string path)
        {
            var full = Path.GetFullPath(path);
            if (!Verified.TryGetValue(full, out var expected))
            {
                throw new InvalidDataException("OpenMAC only runs a setup it downloaded and verified itself.");
            }

            using var locked = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            string actual;
            using (var sha = SHA256.Create())
            {
                actual = string.Concat(sha.ComputeHash(locked).Select(b => b.ToString("x2")));
            }

            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The setup file changed after it was verified. It was not run.");
            }

            StartProcess(full);
        }

        /// <summary>Test seam: starts the setup.</summary>
        internal static Action<string> StartProcess { get; set; } = path =>
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        };

        internal static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
        }

        internal static bool IsTrusted(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
            && TrustedHosts.Any(host => string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase));

        private static async Task<byte[]> DownloadAsync(HttpClient client, Uri uri, long limit, IProgress<int>? progress, CancellationToken cancellationToken)
        {
            for (var redirect = 0; redirect <= MaximumRedirects; redirect++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsTrusted(uri))
                {
                    throw new InvalidDataException($"OpenMAC only downloads updates over HTTPS from GitHub ({uri.Host}).");
                }

                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 && response.Headers.Location is { } location)
                {
                    uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                var length = response.Content.Headers.ContentLength;
                if (length > limit)
                {
                    throw new InvalidDataException("The update download is larger than expected.");
                }

                using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > limit)
                    {
                        throw new InvalidDataException("The update download is larger than expected.");
                    }

                    if (length is > 0)
                    {
                        progress?.Report((int)(buffer.Length * 100 / length.Value));
                    }
                }

                if (length.HasValue && length.Value != buffer.Length)
                    throw new InvalidDataException("The downloaded size differs from the advertised size.");
                return buffer.ToArray();
            }

            throw new InvalidDataException("The update download was redirected too many times.");
        }
    }
}
