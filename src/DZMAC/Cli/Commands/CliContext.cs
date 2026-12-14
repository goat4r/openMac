using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Web.Script.Serialization;
using Dzmac.Core;

namespace Dzmac.Cli.Commands
{
    /// <summary>Thrown when a command that changes Windows settings runs without administrator rights.</summary>
    internal sealed class NeedsAdministratorException : Exception
    {
        public NeedsAdministratorException(string message) : base(message)
        {
        }
    }

    /// <summary>What a verb command needs: its arguments, text or JSON output, and the administrator check.</summary>
    internal sealed class CliContext : IDisposable
    {
        private VendorList? _vendors;

        public CliContext(CommandArgs args, TextWriter output, TextWriter error)
        {
            Args = args;
            Out = output;
            Err = error;
        }

        public CommandArgs Args { get; }

        public TextWriter Out { get; }

        public TextWriter Err { get; }

        public bool Json => Args.Json;

        public bool DryRun => Args.DryRun;

        public VendorList Vendors => _vendors ??= new VendorList();

        /// <summary>Test seam for the administrator check.</summary>
        internal static Func<bool> IsElevatedCheck { get; set; } = () =>
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        };

        public static bool IsElevated => IsElevatedCheck();

        public void RequireAdministrator(string what)
        {
            if (!DryRun && !IsElevated)
            {
                throw new NeedsAdministratorException(
                    $"{what} needs administrator rights. Run the command from an elevated prompt, or add --elevate to approve it in a UAC prompt.");
            }
        }

        /// <summary>Writes a human sentence, or nothing in JSON mode.</summary>
        public void Say(string text)
        {
            if (!Json && !Args.Quiet)
            {
                Out.WriteLine(text);
            }
        }

        /// <summary>Writes a warning to standard error (both modes; JSON stays clean on standard output).</summary>
        public void Warn(string text) => Err.WriteLine(text);

        /// <summary>Writes the command's result: the JSON object, or the text lines.</summary>
        public void Result(IDictionary<string, object?> json, params string[] text)
        {
            if (Json)
            {
                Out.WriteLine(Serialize(json));
                return;
            }

            if (!Args.Quiet)
            {
                foreach (var line in text.Where(line => line is not null))
                {
                    Out.WriteLine(line);
                }
            }
        }

        public static string Serialize(object value) => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(value);

        public static Dictionary<string, object?> Ok(string code = "ok", string? message = null)
        {
            var result = new Dictionary<string, object?> { ["ok"] = true, ["code"] = code };
            if (message is not null)
            {
                result["message"] = message;
            }

            return result;
        }

        public static Dictionary<string, object?> Error(string code, string message)
            => new Dictionary<string, object?> { ["ok"] = false, ["code"] = code, ["message"] = message };

        public static string? Dashed(MacAddress? address) => address?.ToString(MacAddress.MacDelimiter.Dash);

        public void Dispose() => _vendors?.Dispose();
    }
}
