using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dzmac.Core
{
    /// <summary>
    ///     Checks the latest GitHub release of the configured repository
    ///     (GET https://api.github.com/repos/{owner}/{name}/releases/latest).
    /// </summary>
    internal sealed class OpenMacReleaseCheck
    {
        internal const string ApiHost = "api.github.com";
        internal const string SetupAssetName = "OpenMAC.Setup.exe";
        internal const string GitHubMediaType = "application/vnd.github+json";
        internal static Version InstalledVersion => typeof(OpenMacReleaseCheck).Assembly.GetName().Version;
        private const int MaximumReleaseBytes = 1024 * 1024;
        private const int MaximumCacheBytes = 16 * 1024;
        private static readonly Regex LatestReleasePath = new Regex(@"^/repos/[^/]+/[^/]+/releases/latest$", RegexOptions.CultureInvariant);
        private static readonly string[] DownloadHosts = { "github.com", "objects.githubusercontent.com" };
        // GitHub varies on request headers that OpenMAC sends identically (or never sends), so the stored
        // representation still answers the next automatic request.
        private static readonly HashSet<string> ConstantRequestHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Accept", "Accept-Encoding", "Authorization", "Cookie", "Origin", "X-Requested-With", "X-GitHub-Api-Version" };
        private readonly string? _cachePath;
        private bool _storedCacheRead;
        private CachedRelease? _cache;

        public OpenMacReleaseCheck(string? cachePath = null)
        {
            _cachePath = cachePath;
        }

        internal readonly struct CheckResult
        {
            internal CheckResult((Version Version, Uri Page, Uri? Setup) release, Version installed)
            {
                ReleaseAvailable = true;
                Update = release.Version > installed ? release : null;
            }

            internal bool ReleaseAvailable { get; }
            internal (Version Version, Uri Page, Uri? Setup)? Update { get; }
        }

        public async Task<CheckResult> CheckAsync(Uri latestRelease, Version installed, bool revalidate = true)
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10),
                MaxResponseContentBufferSize = MaximumReleaseBytes,
            };
            return await CheckAsync(client, latestRelease, installed, revalidate).ConfigureAwait(false);
        }

        /// <param name="revalidate">
        ///     True for automatic checks: send the stored ETag/Last-Modified validators and reuse the stored release on 304.
        ///     False for manual checks: request a fresh response with Cache-Control: no-cache and no validators.
        /// </param>
        /// <returns>Whether the feed has an accessible release, and whether that release is newer than the installed version.</returns>
        internal async Task<CheckResult> CheckAsync(HttpClient client, Uri latestRelease, Version installed, bool revalidate = true)
        {
            if (!IsLatestReleaseApi(latestRelease))
            {
                throw new InvalidDataException("The OpenMAC release source must be https://api.github.com/repos/{owner}/{repository}/releases/latest.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, latestRelease);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(GitHubMediaType));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("OpenMAC", InstalledVersion.ToString()));
            if (!revalidate)
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            if (!_storedCacheRead)
            {
                _storedCacheRead = true;
                _cache = ReadStoredCache(latestRelease);
            }
            var cached = _cache;
            if (revalidate && cached != null && string.Equals(cached.Source.AbsoluteUri, latestRelease.AbsoluteUri, StringComparison.Ordinal))
            {
                if (cached.Tag != null)
                    request.Headers.IfNoneMatch.Add(cached.Tag);
                else
                    request.Headers.IfModifiedSince = cached.Modified;
            }
            else
            {
                cached = null;
            }

            using var response = await client.SendAsync(request).ConfigureAwait(false);
            bool mayStore = response.Headers.CacheControl?.NoStore != true
                && response.Headers.Vary.All(header => ConstantRequestHeaders.Contains(header));
            if (response.StatusCode == HttpStatusCode.NotModified && cached != null)
            {
                if ((cached.Tag != null && response.Headers.ETag is { } tag && cached.Tag.Tag != tag.Tag)
                    || (cached.Tag == null && response.Content?.Headers.LastModified > cached.Modified))
                {
                    SetCache(null);
                    throw new InvalidDataException("The update server returned a different release validator.");
                }
                if (!mayStore) SetCache(null);
                return new CheckResult(cached.Release, installed);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // GitHub also returns 404 for repositories the caller cannot access.
                SetCache(null);
                return default;
            }

            response.EnsureSuccessStatusCode();
            try
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var release = ReadRelease(body);
                var entityTag = response.Headers.ETag;
                var modified = response.Content.Headers.LastModified;
                if (entityTag?.Tag == "*")
                {
                    entityTag = null;
                }
                SetCache(mayStore && response.StatusCode == HttpStatusCode.OK && (entityTag != null || modified.HasValue)
                    ? new CachedRelease(latestRelease, release, entityTag, modified)
                    : null);
                return new CheckResult(release, installed);
            }
            catch (InvalidOperationException ex)
            {
                SetCache(null);
                throw new InvalidDataException("The release response could not be decoded.", ex);
            }
            catch
            {
                SetCache(null);
                throw;
            }
        }

        internal static (Version Version, Uri Page, Uri? Setup) ReadRelease(string json)
        {
            if (Encoding.UTF8.GetByteCount(json) > MaximumReleaseBytes)
            {
                throw new InvalidDataException("The OpenMAC release response is too large.");
            }

            IDictionary<string, object>? release;
            try
            {
                release = new JavaScriptSerializer { MaxJsonLength = MaximumReleaseBytes, RecursionLimit = 16 }
                    .DeserializeObject(json) as IDictionary<string, object>;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                throw new InvalidDataException("The OpenMAC release response is invalid.", ex);
            }

            if (release is null || !TryParseTag(release.TryGetValue("tag_name", out var tag) ? tag as string : null, out var version))
            {
                throw new InvalidDataException("The OpenMAC release tag must be a version such as v1.3.0.");
            }

            if (!(release.TryGetValue("html_url", out var pageValue) && pageValue is string pageText
                && Uri.TryCreate(pageText, UriKind.Absolute, out var page) && IsSecureHost(page, "github.com")))
            {
                throw new InvalidDataException("The OpenMAC release page must be an HTTPS github.com URL.");
            }

            Uri? setup = null;
            if (release.TryGetValue("assets", out var assetsValue) && assetsValue is IEnumerable assets && !(assetsValue is string))
            {
                foreach (var asset in assets.OfType<IDictionary<string, object>>())
                {
                    if (!(asset.TryGetValue("name", out var name) && string.Equals(name as string, SetupAssetName, StringComparison.Ordinal)))
                        continue;
                    if (!(asset.TryGetValue("browser_download_url", out var urlValue) && urlValue is string urlText
                        && Uri.TryCreate(urlText, UriKind.Absolute, out setup) && IsSetupDownload(setup)))
                    {
                        throw new InvalidDataException("The OpenMAC.Setup.exe release asset must download over HTTPS from github.com.");
                    }
                    break;
                }
            }

            return (version, page, setup);
        }

        /// <summary>Accepts "1.3", "1.3.0", "1.3.0.0" and the same with a leading "v". Missing parts become 0.</summary>
        internal static bool TryParseTag(string? tag, out Version version)
        {
            version = new Version();
            if (tag is null) return false;
            var text = tag.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            if (!Regex.IsMatch(text, @"^\d+(\.\d+){1,3}$", RegexOptions.CultureInvariant) || !Version.TryParse(text, out var parsed))
                return false;
            version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
            return true;
        }

        internal static bool IsLatestReleaseApi(Uri uri) =>
            IsSecureHost(uri, ApiHost) && uri.Query.Length == 0 && LatestReleasePath.IsMatch(uri.AbsolutePath);

        private static bool IsSetupDownload(Uri uri) =>
            DownloadHosts.Any(host => IsSecureHost(uri, host))
            && uri.AbsolutePath.EndsWith("/" + SetupAssetName, StringComparison.OrdinalIgnoreCase);

        private static bool IsSecureHost(Uri uri, string host) => uri.IsAbsoluteUri
            && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
            && string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase);

        private CachedRelease? ReadStoredCache(Uri source)
        {
            if (_cachePath == null)
                return null;

            try
            {
                var path = Path.GetFullPath(_cachePath);
                if (HasReparsePoint(path))
                    return null;
                using var file = File.OpenRead(path);
                if (file.Length > MaximumCacheBytes)
                    return null;
                using var reader = new StreamReader(file, Encoding.UTF8);
                var entries = new JavaScriptSerializer { MaxJsonLength = MaximumCacheBytes, RecursionLimit = 4 }
                    .Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
                if (entries == null || !entries.TryGetValue("source", out var savedSource)
                    || !string.Equals(savedSource, source.AbsoluteUri, StringComparison.Ordinal)
                    || !entries.TryGetValue("version", out var versionText) || !TryParseTag(versionText, out var version)
                    || !entries.TryGetValue("page", out var pageText) || !Uri.TryCreate(pageText, UriKind.Absolute, out var page)
                    || !IsSecureHost(page, "github.com"))
                    return null;

                Uri? setup = null;
                if (entries.TryGetValue("setup", out var setupText) && setupText != null
                    && (!Uri.TryCreate(setupText, UriKind.Absolute, out setup) || !IsSetupDownload(setup)))
                    return null;

                entries.TryGetValue("etag", out var etag);
                entries.TryGetValue("modified", out var lastModified);
                var tag = EntityTagHeaderValue.TryParse(etag, out var parsedTag) && parsedTag.Tag != "*" ? parsedTag : null;
                DateTimeOffset? modified = DateTimeOffset.TryParseExact(lastModified, "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsedDate) ? parsedDate : (DateTimeOffset?)null;
                return tag == null && !modified.HasValue ? null : new CachedRelease(source, (version, page, setup), tag, modified);
            }
            catch (Exception ex) when (IsCacheFileError(ex))
            {
                return null;
            }
        }

        private void SetCache(CachedRelease? cached)
        {
            _cache = cached;
            if (_cachePath == null)
                return;

            try
            {
                var destination = Path.GetFullPath(_cachePath);
                if (HasReparsePoint(destination))
                    return;

                if (cached == null)
                {
                    if (File.Exists(destination))
                        File.Delete(destination);
                    return;
                }

                var entries = new Dictionary<string, string?>
                {
                    ["source"] = cached.Source.AbsoluteUri,
                    ["etag"] = cached.Tag?.ToString(),
                    ["modified"] = cached.Modified?.ToString("O", CultureInfo.InvariantCulture),
                    ["version"] = cached.Release.Version.ToString(),
                    ["page"] = cached.Release.Page.AbsoluteUri,
                    ["setup"] = cached.Release.Setup?.AbsoluteUri,
                };
                var json = new JavaScriptSerializer { MaxJsonLength = MaximumCacheBytes, RecursionLimit = 4 }.Serialize(entries);
                if (Encoding.UTF8.GetByteCount(json) > MaximumCacheBytes)
                    return;

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if (HasReparsePoint(destination))
                    return;
                var staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(staging, json, new UTF8Encoding(false));
                    if (File.Exists(destination))
                        File.Replace(staging, destination, null);
                    else
                        File.Move(staging, destination);
                }
                finally
                {
                    File.Delete(staging);
                }
            }
            catch (Exception ex) when (IsCacheFileError(ex))
            {
                // A cache that cannot be written must not block checking for releases.
            }
        }

        private static bool IsCacheFileError(Exception ex) =>
            ex is IOException || ex is InvalidDataException || ex is SecurityException || ex is UnauthorizedAccessException
            || ex is ArgumentException || ex is InvalidOperationException;

        private static bool HasReparsePoint(string path)
        {
            for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        return true;
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return false;
        }

        private sealed class CachedRelease
        {
            public CachedRelease(Uri source, (Version Version, Uri Page, Uri? Setup) release,
                EntityTagHeaderValue? tag, DateTimeOffset? modified)
            {
                Source = source;
                Release = release;
                Tag = tag;
                Modified = modified;
            }

            public Uri Source { get; }
            public (Version Version, Uri Page, Uri? Setup) Release { get; }
            public EntityTagHeaderValue? Tag { get; }
            public DateTimeOffset? Modified { get; }
        }
    }
}
