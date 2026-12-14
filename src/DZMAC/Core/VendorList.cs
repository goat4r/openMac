using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dzmac.Core
{
    /// <summary>
    ///     A persistent key-value store for vendor data downloaded from the IEEE OUI list.
    ///     Handles native and CSV storage, OUI lookups, and async refresh coordination.
    /// </summary>
    internal class VendorList : IDisposable, IReadOnlyList<Vendor>
    {
        private const string DatabaseFileName = "oui.db";

        private static readonly Regex OuiPattern = new Regex("^[0-9A-F]{6}$");
        private static readonly Lazy<List<Vendor>> BundledDisplayVendors = new Lazy<List<Vendor>>(
            () => LoadNativeRecords(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DatabaseFileName), out _));

        private readonly string _cachePath;
        private readonly string? _tmacDatabasePath;
        private readonly string? _bundledDatabasePath;
        private readonly object _sync = new object();
        private readonly object _refreshSync = new object();
        private readonly Random _random = new Random();
        private CancellationTokenSource? _refreshCancellation;
        private List<Vendor>? _records;
        private DateTimeOffset? _nativeCacheLastModified;
        private bool _disposedValue;

        public VendorList(string? csvPath = null, string? tmacDatabasePath = null)
            : this(csvPath, tmacDatabasePath,
                csvPath is null && tmacDatabasePath is null ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DatabaseFileName) : null)
        {
        }

        internal VendorList(string? csvPath, string? tmacDatabasePath, string? bundledDatabasePath)
        {
            _cachePath = csvPath is null ? ResolveDatabasePath() : Path.GetFullPath(csvPath);
            _tmacDatabasePath = tmacDatabasePath ?? (csvPath is null ? TmacOuiDatabase.InstalledPath : null);
            _bundledDatabasePath = bundledDatabasePath;
            Diagnostics.Info("vendor_list_initialized", ("cachePath", _cachePath), ("isEmpty", IsEmpty));
        }

        private bool UsesNativeCache => string.Equals(Path.GetExtension(_cachePath), ".db", StringComparison.OrdinalIgnoreCase);

        // ── IReadOnlyList<Vendor> ────────────────────────────────────────────────

        public int Count => Records.Count;

        Vendor IReadOnlyList<Vendor>.this[int index] => GetByIndex(index) ?? default;

        public IEnumerator<Vendor> GetEnumerator() => Records.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => Records.GetEnumerator();

        // ── Public API ──────────────────────────────────────────────────────────

        public bool IsEmpty => Records.Count == 0;

        /// <summary>The vendor database OpenMAC reads first: the downloaded cache, else the oui.db beside OpenMAC.exe.</summary>
        public static bool AnyDatabaseExists()
            => File.Exists(ResolveDatabasePath()) || File.Exists(Path.ChangeExtension(ResolveDatabasePath(), ".csv"))
               || File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DatabaseFileName));

        /// <summary>
        ///     The vendor box entries in TMAC's style: read from the oui.db that supplied <see cref="Records"/> in file
        ///     order. A CSV cache has no raw form, so its normalized records are used.
        /// </summary>
        public List<Vendor> GetDisplayList()
        {
            var records = Records;
            string? source = null;
            if (UsesNativeCache && File.Exists(_cachePath))
            {
                source = _cachePath;
            }
            else if (!File.Exists(UsesNativeCache ? Path.ChangeExtension(_cachePath, ".csv") : _cachePath))
            {
                source = _tmacDatabasePath is not null && File.Exists(_tmacDatabasePath) && LoadNativeRecords(_tmacDatabasePath, out _).Count > 0
                    ? _tmacDatabasePath
                    : _bundledDatabasePath;
            }

            if (source is not null && File.Exists(source))
            {
                try
                {
                    return TmacOuiDatabase.ReadDisplayList(source);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
                {
                    Diagnostics.Warning("vendor_display_list_unreadable", ex.Message, ("path", source));
                }
            }

            return records.ToList();
        }

        public Vendor? this[int index] => GetByIndex(index);

        public Vendor? this[string oui] => Get(oui);

        public Vendor Get(string oui, bool useWildcard = false)
        {
            var normalized = NormalizeOui(oui);
            Debug.WriteLine($"Querying vendor list (OUI: {normalized})...");
            var records = Records;
            return useWildcard
                ? records.FirstOrDefault(v => MatchesIgnoringSecondNibble(v.Oui, normalized))
                : records.FirstOrDefault(v => v.Oui == normalized);
        }

        public bool TryGetValue(string oui, out Vendor vendor, bool useWildcard = false)
        {
            vendor = Get(oui, useWildcard);
            return !vendor.Equals(default);
        }

        public Vendor? FindByMac(string macAddress, bool useWildcard = false)
            => Get(macAddress.Substring(0, 6), useWildcard);

        public Vendor? FindByMac(MacAddress macAddress, bool useWildcard = false)
            => FindByMac(macAddress.ToString(), useWildcard);

        internal Vendor? FindAdapterDisplayVendor(MacAddress address, bool allowWildcard)
        {
            var prefix = address.ToString().Substring(0, 6);
            if (TryGetValue(prefix, out var cached))
                return cached;

            var bundled = BundledDisplayVendors.Value;
            var exact = bundled.FirstOrDefault(vendor => vendor.Oui == prefix);
            if (exact.Oui != null)
                return exact;
            if (!allowWildcard)
                return null;

            if (TryGetValue(prefix, out cached, useWildcard: true))
                return cached;
            var matched = bundled.FirstOrDefault(vendor => MatchesIgnoringSecondNibble(vendor.Oui, prefix));
            return matched.Oui != null ? matched : (Vendor?)null;
        }

        public Vendor GetRandom()
        {
            var records = Records;
            if (records.Count == 0)
            {
                throw new DzmacException("Vendor list is empty. Update the OUI list from the About menu.");
            }

            return records[_random.Next(records.Count)];
        }

        // This wrapper intentionally uses Task.Run() to avoid SynchronizationContext deadlocks on UI threads.
        public void Refresh() => Task.Run(() => RefreshAsync(CancellationToken.None)).GetAwaiter().GetResult();

        public Task<bool> RefreshAsync(CancellationToken cancellationToken, HttpClient? client = null)
        {
            lock (_refreshSync)
            {
                _refreshCancellation?.Cancel();
                _refreshCancellation?.Dispose();
                _refreshCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var token = _refreshCancellation.Token;
                return RefreshCoreAsync(token, client);
            }
        }

        /// <summary>
        ///     Adds normalized vendors to the persistent cache.
        ///     Normalization (sanitization) is applied here, making it safe to call after download.
        /// </summary>
        public void AddRange(IEnumerable<Vendor> vendors)
        {
            if (vendors is null)
            {
                throw new ArgumentNullException(nameof(vendors));
            }

            Debug.WriteLine("Adding to vendor list...");
            lock (_sync)
            {
                var records = new List<Vendor>(_records ??= LoadRecords());
                var seenOui = new HashSet<string>(records.Select(v => v.Oui), StringComparer.OrdinalIgnoreCase);
                NormalizeInto(vendors, records, seenOui, "AddRange");
                Save(records);
                _records = records;
            }
        }

        /// <summary>
        ///     Replaces all cached records with the normalized input.
        /// </summary>
        public void ReplaceAll(IEnumerable<Vendor> vendors)
            => ReplaceAll(vendors, null, CancellationToken.None);

        private void ReplaceAll(IEnumerable<Vendor> vendors, DateTimeOffset? lastModified, CancellationToken cancellationToken)
        {
            if (vendors is null)
            {
                throw new ArgumentNullException(nameof(vendors));
            }

            Debug.WriteLine("Replacing vendor list content...");
            var newList = new List<Vendor>();
            var seenOui = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            NormalizeInto(vendors, newList, seenOui, "ReplaceAll");

            lock (_sync)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Save(newList, lastModified);
                _records = newList;
            }

            Diagnostics.Info("vendor_list_replaced", ("recordCount", newList.Count));
        }

        public void Clear()
        {
            Debug.WriteLine("Clearing vendor list...");
            lock (_sync)
            {
                var records = new List<Vendor>();
                Save(records);
                _records = records;
            }
        }

        // ── Private implementation ───────────────────────────────────────────────

        private async Task<bool> RefreshCoreAsync(CancellationToken cancellationToken, HttpClient? client)
        {
            Diagnostics.Info("vendor_refresh_started", ("wasEmpty", IsEmpty));
            try
            {
                DateTimeOffset? lastModified;
                lock (_sync)
                {
                    lastModified = (_records ??= LoadRecords()).Count == 0 ? null : _nativeCacheLastModified;
                }

                var downloaded = await Downloader.GetAllAsync(cancellationToken, lastModified, client).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (downloaded.Records is null)
                {
                    Diagnostics.Info("vendor_refresh_unchanged", ("recordCount", Count));
                    return false;
                }

                ReplaceAll(downloaded.Records, downloaded.LastModified, cancellationToken);
                Diagnostics.Info("vendor_refresh_succeeded", ("recordCount", Count));
                return true;
            }
            catch (OperationCanceledException)
            {
                Diagnostics.Warning("vendor_refresh_cancelled", "Vendor refresh was cancelled.");
                throw;
            }
            catch (Exception ex)
            {
                Diagnostics.Error("vendor_refresh_failed", ex, "Failed to refresh vendor list from IEEE.");
                throw;
            }
        }

        private Vendor? GetByIndex(int index)
        {
            var records = Records;
            if (index < 0 || index >= records.Count)
            {
                throw new IndexOutOfRangeException();
            }

            return records[index];
        }

        private List<Vendor> Records
        {
            get
            {
                lock (_sync)
                {
                    return _records ??= LoadRecords();
                }
            }
        }

        private static bool MatchesIgnoringSecondNibble(string candidate, string pattern) => candidate.Length == 6
                   && pattern.Length == 6
                   && candidate[0] == pattern[0]
                   && string.Equals(candidate.Substring(2), pattern.Substring(2), StringComparison.Ordinal);

        private static void NormalizeInto(IEnumerable<Vendor> vendors, List<Vendor> target, HashSet<string> seenOui, string context)
        {
            foreach (var input in vendors)
            {
                var normalized = new Vendor(NormalizeOui(input.Oui), NormalizeVendorName(input.VendorName), NormalizePostalAddress(input.PostalAddress));

                if (string.IsNullOrWhiteSpace(normalized.VendorName))
                {
                    Debug.WriteLine($"Skipping vendor with empty name for OUI '{normalized.Oui}' during {context}.");
                    continue;
                }

                if (!seenOui.Add(normalized.Oui))
                {
                    Debug.WriteLine($"Skipping duplicate vendor with OUI '{normalized.Oui}' during {context}.");
                    continue;
                }

                target.Add(normalized);
            }
        }


        private static string NormalizeOui(string oui)
        {
            if (oui is null)
            {
                throw new ArgumentNullException(nameof(oui));
            }

            var normalized = oui.Trim().TrimStart('\uFEFF').ToUpperInvariant();
            if (!OuiPattern.IsMatch(normalized))
            {
                throw new ArgumentException($"Value '{oui}' is not a valid 6-character hex OUI.", nameof(oui));
            }

            return normalized;
        }

        internal static string NormalizeVendorName(string vendor)
        {
            if (vendor is null)
            {
                return string.Empty;
            }

            var sanitized = vendor.Replace("\r", string.Empty).Replace("\n", " ").Trim();
            sanitized = new string(sanitized
                .Where(c => !char.IsControl(c) || c == '\t')
                .Where(c => c != '\uFFFD')
                .ToArray());
            return sanitized;
        }

        internal static string? NormalizePostalAddress(string? address)
        {
            var value = NormalizeVendorName(address ?? string.Empty).Replace('\t', ' ');
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        // ── Cache persistence ────────────────────────────────────────────────────

        private void Save(IReadOnlyList<Vendor> records, DateTimeOffset? lastModified = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var stagedPath = _cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (UsesNativeCache)
                {
                    TmacOuiDatabase.Write(stagedPath, records, lastModified);
                }
                else
                {
                    SaveCsv(stagedPath, records);
                }

                if (File.Exists(_cachePath))
                {
                    File.Replace(stagedPath, _cachePath, null);
                }
                else
                {
                    File.Move(stagedPath, _cachePath);
                }
            }
            finally
            {
                File.Delete(stagedPath);
            }

            _nativeCacheLastModified = UsesNativeCache ? lastModified : null;
        }

        private static void SaveCsv(string path, IReadOnlyList<Vendor> records)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream, Encoding.UTF8);
            var includePostalAddress = records.Any(record => record.PostalAddress is not null);
            if (includePostalAddress)
            {
                writer.WriteLine("Registry,Assignment,Organization Name,Organization Address");
            }

            foreach (var record in records)
            {
                if (includePostalAddress)
                {
                    writer.Write("MA-L,");
                }
                writer.Write(Escape(record.Oui));
                writer.Write(',');
                writer.Write(Escape(record.VendorName));
                if (includePostalAddress)
                {
                    writer.Write(',');
                    writer.Write(Escape(record.PostalAddress ?? string.Empty));
                }
                writer.WriteLine();
            }
        }

        private List<Vendor> LoadRecords()
        {
            if (UsesNativeCache && File.Exists(_cachePath))
            {
                return LoadNativeRecords(_cachePath, out _nativeCacheLastModified);
            }

            var csvPath = UsesNativeCache ? Path.ChangeExtension(_cachePath, ".csv") : _cachePath;
            if (File.Exists(csvPath))
            {
                var records = LoadCsv(csvPath);
                if (records.Count > 0 && records.All(record => record.PostalAddress is null))
                {
                    EnrichLegacyCache(records);
                }
                return records;
            }

            var installed = LoadNativeRecords(_tmacDatabasePath, out _);
            // Like TMAC, fall back to the oui.db shipped beside the executable when no cache or installed copy exists.
            return installed.Count == 0 && _bundledDatabasePath is not null
                ? LoadNativeRecords(_bundledDatabasePath, out _)
                : installed;
        }

        private void EnrichLegacyCache(List<Vendor> records)
        {
            var available = LoadNativeRecords(_tmacDatabasePath, out _).Where(vendor => vendor.PostalAddress is not null)
                .ToDictionary(vendor => vendor.Oui, StringComparer.Ordinal);
            for (var index = 0; index < records.Count; index++)
            {
                var cached = records[index];
                if (available.TryGetValue(cached.Oui, out var native)
                    && string.Equals(cached.VendorName, native.VendorName, StringComparison.OrdinalIgnoreCase))
                {
                    records[index] = new Vendor(cached.Oui, cached.VendorName, native.PostalAddress);
                }
            }
        }

        private static List<Vendor> LoadNativeRecords(string? path, out DateTimeOffset? lastModified)
        {
            lastModified = null;
            if (path is null || !File.Exists(path))
            {
                return new List<Vendor>();
            }

            try
            {
                return TmacOuiDatabase.Read(path, out lastModified);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
            {
                Diagnostics.Warning("vendor_tmac_database_unreadable", "Could not read the TMAC vendor database.",
                    ("path", path), ("error", ex.Message));
                return new List<Vendor>();
            }
        }

        private static List<Vendor> LoadCsv(string csvPath)
        {

            var records = new List<Vendor>();
            var seenOui = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in ReadLinesWithEncodingFallback(csvPath))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var fields = ParseRow(line);
                if (fields.Count < 2)
                {
                    Debug.WriteLine($"Skipping vendor row with too few columns: '{line}'");
                    continue;
                }

                if (!TryParseVendorRow(fields, out var vendor, out var reason))
                {
                    Debug.WriteLine($"Skipping vendor row: {reason}. Raw: '{line}'");
                    continue;
                }

                if (!seenOui.Add(vendor.Oui))
                {
                    Debug.WriteLine($"Skipping duplicate vendor row for OUI '{vendor.Oui}'. Raw: '{line}'");
                    continue;
                }

                records.Add(vendor);
            }

            return records;
        }

        private static bool TryParseVendorRow(IReadOnlyList<string> fields, out Vendor vendor, out string reason)
        {
            vendor = default;
            reason = string.Empty;

            if (fields is null || fields.Count < 2)
            {
                reason = "too few columns";
                return false;
            }

            if (TryExtractOui(fields[0], out var oui))
            {
                var vendorName = fields.Count == 2 ? fields[1] : string.Join(",", fields.Skip(1));
                vendorName = NormalizeVendorName(vendorName);

                if (string.IsNullOrWhiteSpace(vendorName))
                {
                    reason = $"empty vendor name for OUI '{oui}'";
                    return false;
                }

                vendor = new Vendor(oui, vendorName);
                return true;
            }

            if (fields.Count >= 3 && TryExtractOui(fields[1], out oui))
            {
                var vendorName = NormalizeVendorName(fields[2]);

                if (string.IsNullOrWhiteSpace(vendorName))
                {
                    reason = $"empty vendor name for OUI '{oui}'";
                    return false;
                }

                var postalAddress = fields.Count > 3 ? NormalizePostalAddress(string.Join(",", fields.Skip(3))) : null;
                vendor = new Vendor(oui, vendorName, postalAddress);
                return true;
            }

            reason = "no valid OUI found";
            return false;
        }

        private static bool TryExtractOui(string raw, out string oui)
        {
            oui = string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            var compact = new string(raw.Trim().TrimStart('﻿').Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
            if (compact.Length != 6 || !OuiPattern.IsMatch(compact))
            {
                return false;
            }

            oui = compact;
            return true;
        }

        private static IEnumerable<string> ReadLinesWithEncodingFallback(string csvPath)
        {
            try
            {
                var lines = new List<string>();
                using var reader = new StreamReader(csvPath, new UTF8Encoding(false, true));
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    lines.Add(line);
                }

                return lines;
            }
            catch (DecoderFallbackException)
            {
                return File.ReadAllLines(csvPath, Encoding.Default);
            }
        }

        private static string Escape(string value)
        {
            value ??= string.Empty;
            return $"\"{value.Replace("\"", "\"\"").Replace("\r", string.Empty)}\"";
        }

        private static List<string> ParseRow(string line)
        {
            var values = new List<string>();
            var current = new StringBuilder();
            var inQuotes = false;

            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (c == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                    continue;
                }

                if (c == ',' && !inQuotes)
                {
                    values.Add(current.ToString());
                    current.Clear();
                    continue;
                }

                current.Append(c);
            }

            values.Add(current.ToString());
            return values;
        }

        // ── Path resolution ──────────────────────────────────────────────────────

        private static string ResolveDatabasePath()
        {
            var envPath = Environment.GetEnvironmentVariable("Dzmac.Core_OUI_CACHE_PATH");
            var configuredPath = ConfigReader.Current.GetString(AppSettingKeys.OuiCachePath);
            var path = FirstNonEmpty(envPath, configuredPath);

            if (string.IsNullOrWhiteSpace(path))
            {
                var basePath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Dzmac.Core");
                path = Path.Combine(basePath, DatabaseFileName);
            }

            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);

            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new DzmacException("Resolved OUI cache path has no parent directory.");
            }

            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception ex)
            {
                throw new DzmacException($"Failed to prepare OUI cache directory: {directory}", ex);
            }

            return fullPath;
        }

        private static string? FirstNonEmpty(params string?[] values)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            return null;
        }

        // ── Dispose ──────────────────────────────────────────────────────────────

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposedValue)
            {
                if (disposing)
                {
                    lock (_refreshSync)
                    {
                        _refreshCancellation?.Cancel();
                        _refreshCancellation?.Dispose();
                        _refreshCancellation = null;
                    }
                }
                _disposedValue = true;
            }
        }
    }
}
