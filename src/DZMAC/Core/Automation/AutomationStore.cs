using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Dzmac.Core.Automation
{
    /// <summary>
    ///     Reads and writes the agent's files in %ProgramData%\OpenMAC: automation.json (rules and schedules),
    ///     agent-state.json (what the agent last did) and secret.key (the key behind stable per-network addresses).
    /// </summary>
    internal static class AutomationStore
    {
        /// <summary>Test seam: the folder that holds the files.</summary>
        internal static string Folder
        {
            get => ChangeHistory.Folder;
            set => ChangeHistory.Folder = value;
        }

        public static string ConfigPath => Path.Combine(Folder, "automation.json");

        public static string StatePath => Path.Combine(Folder, "agent-state.json");

        public static string SecretPath => Path.Combine(Folder, "secret.key");

        private static readonly object Sync = new object();

        /// <summary>The stored configuration, or an empty one when none was saved yet. Throws <see cref="InvalidDataException"/> when the file is damaged.</summary>
        public static AutomationConfig Load()
        {
            lock (Sync)
            {
                try
                {
                    return AutomationConfig.FromJson(ReadText(ConfigPath, AutomationConfig.MaximumBytes));
                }
                catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
                {
                    return new AutomationConfig();
                }
            }
        }

        public static DateTime ConfigWriteTimeUtc => File.Exists(ConfigPath) ? File.GetLastWriteTimeUtc(ConfigPath) : DateTime.MinValue;

        /// <summary>Validates and saves the configuration atomically, keeping the previous file as automation.json.bak.</summary>
        public static void Save(AutomationConfig config)
        {
            WithWriteLock(() => SaveConfig(config));
        }

        /// <summary>Read the current version and apply one edit while other desktop and CLI writers wait.</summary>
        public static AutomationConfig Update(Action<AutomationConfig> edit)
            => WithWriteLock(() =>
            {
                var config = Load();
                edit(config);
                return SaveConfig(config);
            });

        private static AutomationConfig SaveConfig(AutomationConfig config)
        {
            config.Validate();
            var text = config.ToJson();
            if (Encoding.UTF8.GetByteCount(text) > AutomationConfig.MaximumBytes)
                throw new InvalidDataException("The automation file is too large.");
            WriteAtomic(ConfigPath, text, ConfigPath + ".bak");
            return config;
        }

        internal static T WithWriteLock<T>(Func<T> change)
        {
            lock (Sync)
            {
                SecureDirectory.Ensure(Folder);
                // The file handle is automatically released if a writer crashes.
                using var exclusive = OpenWriteLock();
                return change();
            }
        }

        private static FileStream OpenWriteLock()
        {
            var path = Path.Combine(Folder, "automation.lock");
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) == 32 && attempt < 80)
                {
                    Thread.Sleep(25);
                }
            }
        }

        internal static string ReadText(string path, int limit)
        {
            // Allow atomic replacement while a reader still holds the previous version.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > limit)
                throw new InvalidDataException($"The file {Path.GetFileName(path)} is too large.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        internal static void WriteAtomic(string path, string value, string? backup = null)
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(value);

                if (File.Exists(path))
                    File.Replace(temporary, path, backup, true);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        /// <summary>The 32-byte key for stable addresses. It is created on first use and readable only by administrators.</summary>
        public static byte[] GetOrCreateSecret()
        {
            lock (Sync)
            {
                SecureDirectory.Ensure(Folder);
                if (File.Exists(SecretPath))
                {
                    var existing = File.ReadAllBytes(SecretPath);
                    if (existing.Length != 32)
                    {
                        throw new InvalidDataException("The OpenMAC secret key file is damaged. Delete secret.key to make a new one (stable addresses will change).");
                    }

                    return existing;
                }

                var secret = new byte[32];
                SecureRandom.Fill(secret);
                var security = SecureDirectory.Applies(Folder) ? SecureDirectory.PrivateFileSecurity() : null;
                using (var stream = security is null
                    ? new FileStream(SecretPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    : new FileStream(SecretPath, FileMode.CreateNew, FileSystemRights.WriteData, FileShare.None, 4096, FileOptions.None, security))
                {
                    stream.Write(secret, 0, secret.Length);
                }

                return secret;
            }
        }

        /// <summary>The secret when it exists and this process may read it; null otherwise (for read-only previews).</summary>
        public static byte[]? TryReadSecret()
        {
            try
            {
                return File.Exists(SecretPath) ? File.ReadAllBytes(SecretPath) : null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                return null;
            }
        }

        public static AgentStateFile LoadState()
        {
            lock (Sync)
            {
                try
                {
                    return File.Exists(StatePath) ? AgentStateFile.FromJson(ReadText(StatePath, AutomationConfig.MaximumBytes)) : new AgentStateFile();
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    Diagnostics.Warning("agent_state_unreadable", ex.Message, ("path", StatePath));
                    return new AgentStateFile();
                }
            }
        }

        public static void SaveState(AgentStateFile state)
        {
            lock (Sync)
            {
                try
                {
                    SecureDirectory.Ensure(Folder);
                    WriteAtomic(StatePath, state.ToJson());
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    Diagnostics.Warning("agent_state_write_failed", ex.Message, ("path", StatePath));
                }
            }
        }
    }

    /// <summary>What the agent remembers between runs: when each schedule last ran, the boot it handled and refusals to retry.</summary>
    internal sealed class AgentStateFile
    {
        public string? LastBootId { get; set; }

        public DateTime? LastTickUtc { get; set; }

        public string? LastMessage { get; set; }

        public Dictionary<string, DateTime> ScheduleLastRunUtc { get; } = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Per adapter: consecutive failures and the time to wait until trying again.</summary>
        public Dictionary<string, AdapterBackoff> Backoff { get; } = new Dictionary<string, AdapterBackoff>(StringComparer.OrdinalIgnoreCase);

        public string ToJson()
        {
            var root = new Dictionary<string, object?>
            {
                ["lastBootId"] = LastBootId,
                ["lastTickUtc"] = LastTickUtc?.ToString("o", CultureInfo.InvariantCulture),
                ["lastMessage"] = LastMessage,
                ["scheduleLastRun"] = ScheduleLastRunUtc.ToDictionary(p => p.Key, p => (object?)p.Value.ToString("o", CultureInfo.InvariantCulture)),
                ["backoff"] = Backoff.ToDictionary(p => p.Key, p => (object?)new Dictionary<string, object?>
                {
                    ["failures"] = p.Value.Failures,
                    ["until"] = p.Value.UntilUtc?.ToString("o", CultureInfo.InvariantCulture),
                    ["refused"] = p.Value.RefusedKey,
                }),
            };
            return new JavaScriptSerializer().Serialize(root);
        }

        public static AgentStateFile FromJson(string json)
        {
            if (json.Length > 256 * 1024)
            {
                throw new InvalidDataException("The agent state file is too large.");
            }

            try
            {
                var root = new JavaScriptSerializer { MaxJsonLength = 256 * 1024, RecursionLimit = 6 }.DeserializeObject(json) as IDictionary<string, object>
                    ?? throw new InvalidDataException("The agent state file is not a JSON object.");
                var state = new AgentStateFile
                {
                    LastBootId = root.TryGetValue("lastBootId", out var boot) ? boot as string : null,
                    LastMessage = root.TryGetValue("lastMessage", out var message) ? message as string : null,
                    LastTickUtc = ParseDate(root, "lastTickUtc"),
                };
                if (root.TryGetValue("scheduleLastRun", out var runs) && runs is IDictionary<string, object> runMap)
                {
                    foreach (var pair in runMap.Take(200))
                    {
                        if (pair.Value is string text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
                        {
                            state.ScheduleLastRunUtc[pair.Key] = date;
                        }
                    }
                }

                if (root.TryGetValue("backoff", out var backoff) && backoff is IDictionary<string, object> backoffMap)
                {
                    foreach (var pair in backoffMap.Take(200))
                    {
                        if (pair.Value is IDictionary<string, object> entry)
                        {
                            state.Backoff[pair.Key] = new AdapterBackoff
                            {
                                Failures = entry.TryGetValue("failures", out var failures) && failures is int count ? count : 0,
                                UntilUtc = ParseDate(entry, "until"),
                                RefusedKey = entry.TryGetValue("refused", out var refused) ? refused as string : null,
                            };
                        }
                    }
                }

                return state;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                throw new InvalidDataException("The agent state file is not valid.", ex);
            }
        }

        private static DateTime? ParseDate(IDictionary<string, object> source, string key)
            => source.TryGetValue(key, out var value) && value is string text
               && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : (DateTime?)null;
    }

    internal sealed class AdapterBackoff
    {
        public int Failures { get; set; }

        public DateTime? UntilUtc { get; set; }

        /// <summary>The (rule, network, address) combination the adapter refused three times; not retried until it changes.</summary>
        public string? RefusedKey { get; set; }
    }
}
