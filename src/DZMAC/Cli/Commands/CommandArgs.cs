using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Dzmac.Cli.Commands
{
    /// <summary>Exit codes of the verb commands, listed in CLIHelp.txt.</summary>
    internal static class ExitCodes
    {
        public const int Success = 0;
        public const int Failed = 1;
        public const int Usage = 2;
        public const int NotFound = 3;
        public const int Refused = 4;
        public const int NeedsAdministrator = 5;
        public const int Timeout = 6;
        public const int NetworkError = 7;

        public static int FromResultCode(string code) => code switch
        {
            Core.Automation.MacResultCodes.Ok => Success,
            Core.Automation.MacResultCodes.PendingRestart => Success,
            Core.Automation.MacResultCodes.Unconfirmed => Success,
            Core.Automation.MacResultCodes.NotFound => NotFound,
            Core.Automation.MacResultCodes.InvalidInput => Usage,
            Core.Automation.MacResultCodes.HardwareLocked => Refused,
            Core.Automation.MacResultCodes.NotApplied => Refused,
            Core.Automation.MacResultCodes.StillChanged => Refused,
            Core.Automation.MacResultCodes.AccessDenied => NeedsAdministrator,
            Core.Automation.MacResultCodes.Timeout => Timeout,
            _ => Failed,
        };
    }

    /// <summary>Thrown for a command line the user should correct; reported with exit code 2.</summary>
    internal sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message)
        {
        }
    }

    /// <summary>
    ///     A parsed verb command: <c>omac &lt;verb&gt; [sub] [positionals] [--option value | --option=value | --flag]</c>.
    ///     Option names are case-insensitive; "-x" short flags are not used by the verb commands.
    /// </summary>
    internal sealed class CommandArgs
    {
        private static readonly HashSet<string> GlobalFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "json", "quiet", "yes", "dry-run", "elevate", "help",
        };

        private readonly Dictionary<string, string?> _options = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public CommandArgs(IReadOnlyList<string> args)
        {
            var positionals = new List<string>();
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                if (arg == "--")
                {
                    positionals.AddRange(args.Skip(i + 1));
                    break;
                }

                if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2)
                {
                    var body = arg.Substring(2);
                    var equals = body.IndexOf('=');
                    if (equals >= 0)
                    {
                        _options[body.Substring(0, equals)] = body.Substring(equals + 1);
                    }
                    else if (!GlobalFlags.Contains(body) && i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                             && ValueOptions.Contains(body))
                    {
                        _options[body] = args[++i];
                    }
                    else
                    {
                        _options[body] = null;
                    }

                    continue;
                }

                positionals.Add(arg);
            }

            Verb = positionals.Count > 0 ? positionals[0].ToLowerInvariant() : string.Empty;
            Positionals = positionals.Skip(1).ToList();
        }

        /// <summary>Options that take a value as the next argument (others are flags unless written --name=value).</summary>
        internal static readonly HashSet<string> ValueOptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mode", "brand", "count", "file", "preset", "name", "mac", "address", "addresses", "gateway", "gateways", "dns",
            "metric", "rollback", "timeout", "interval", "at", "ssid", "gateway-mac", "action", "id", "key", "value", "output",
            "result-file", "source", "match", "adapter", "prefix", "hostname", "days", "delay",
        };

        public string Verb { get; }

        public IReadOnlyList<string> Positionals { get; }

        public bool Json => Has("json");

        public bool Quiet => Has("quiet");

        public bool Yes => Has("yes");

        public bool DryRun => Has("dry-run");

        public bool Has(string name)
        {
            _used.Add(name);
            return _options.ContainsKey(name);
        }

        public string? Get(string name)
        {
            _used.Add(name);
            return _options.TryGetValue(name, out var value) ? value : null;
        }

        public string Require(string name, string description)
            => Get(name) is { Length: > 0 } value ? value : throw new UsageException($"--{name} is required: {description}.");

        public int GetInt(string name, int fallback, int min = int.MinValue, int max = int.MaxValue)
        {
            var text = Get(name);
            if (text is null)
            {
                return fallback;
            }

            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
            {
                throw new UsageException($"--{name} must be a whole number from {min} to {max}.");
            }

            return value;
        }

        public string Positional(int index, string description)
            => index < Positionals.Count ? Positionals[index] : throw new UsageException($"Missing {description}.");

        public string? OptionalPositional(int index) => index < Positionals.Count ? Positionals[index] : null;

        /// <summary>Options that were given but never read by the command, to report typos.</summary>
        public IEnumerable<string> UnknownOptions => _options.Keys.Where(k => !_used.Contains(k) && !GlobalFlags.Contains(k) && k != "result-file");
    }
}
