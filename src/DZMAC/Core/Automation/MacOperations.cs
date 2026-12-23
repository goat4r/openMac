using System;
using System.Text.RegularExpressions;

namespace Dzmac.Core.Automation
{
    /// <summary>How a MAC change or restore should run. The GUI, the command line and the agent all use these.</summary>
    internal sealed class MacChangeOptions
    {
        /// <summary>Restart the connection so the change takes effect now (else only the stored override changes).</summary>
        public bool Restart { get; set; } = true;

        /// <summary>Keep the override after the restart. A non-persistent change ends at the next restart.</summary>
        public bool Persistent { get; set; } = true;

        /// <summary>When the adapter refuses the address, retry with the locally administered first octets 02/06/0A/0E.</summary>
        public bool AllowPrefixRetry { get; set; }

        /// <summary>Who asked: gui, cli, preset, rule, schedule, agent or tray. Recorded in the history.</summary>
        public string Source { get; set; } = "gui";

        /// <summary>Action name for the history (change, random, restore, preset).</summary>
        public string Action { get; set; } = "change";

        public IProgress<string>? Progress { get; set; }
    }

    /// <summary>Machine-readable outcome codes, shared by the GUI messages, the CLI exit codes and --json.</summary>
    internal static class MacResultCodes
    {
        public const string Ok = "ok";
        public const string PendingRestart = "pending_restart";
        public const string NotApplied = "not_applied";
        public const string HardwareLocked = "hw_locked";
        public const string Timeout = "timeout";
        public const string AccessDenied = "access_denied";
        public const string StateChangeFailed = "state_change_failed";
        public const string StillChanged = "still_changed";
        public const string Unconfirmed = "unconfirmed";
        public const string Failed = "failed";
        public const string NotFound = "not_found";
        public const string InvalidInput = "invalid_input";
        public const string Busy = "busy";
    }

    /// <summary>The result of a MAC change or restore.</summary>
    internal sealed class MacOperationResult
    {
        public bool Success { get; set; }
        public string Code { get; set; } = MacResultCodes.Ok;
        public string Message { get; set; } = string.Empty;
        public MacAddress? Previous { get; set; }
        public MacAddress? Requested { get; set; }
        public MacAddress? Live { get; set; }
        internal AdapterKind? RefusalKind { get; set; }

        /// <summary>The adapter ignored an 02-style address before, so offering one again would not help.</summary>
        internal bool IgnoredLocalAddress { get; set; }

        /// <summary>Success with a note the user should read (prefix retry, takes effect on restart, unconfirmed).</summary>
        public string? Note { get; set; }
    }

    /// <summary>
    ///     Changes and restores MAC addresses with verification of the live address, records each attempt in the change
    ///     history and marks the change as in progress so an interrupted change is reported at the next start.
    /// </summary>
    internal static class MacOperations
    {
        private static readonly Regex ErrorCode = new Regex(@"\((ERR_[A-Z_]+)\)\s*$", RegexOptions.CultureInvariant);

        public static MacOperationResult Change(NetworkAdapter adapter, MacAddress target, MacChangeOptions options)
        {
            if (adapter is null)
            {
                throw new ArgumentNullException(nameof(adapter));
            }

            using var gate = OperationLock.Acquire(TimeSpan.FromSeconds(90));
            if (gate is null)
            {
                return Busy();
            }

            var previous = adapter.GetLiveLinkAddress();
            var record = NewRecord(adapter, options, previous, target);
            MacOperationResult result;
            using (ChangeHistory.BeginPending(record))
            {
                result = ChangeCore(adapter, target, options);
            }

            result.Previous = previous;
            result.Requested = target;
            Finish(record, result);
            return result;
        }

        public static MacOperationResult Restore(NetworkAdapter adapter, MacChangeOptions options, AdapterAdminService? admin = null)
        {
            if (adapter is null)
            {
                throw new ArgumentNullException(nameof(adapter));
            }

            if (options.Action != "rollback") options.Action = "restore";
            using var gate = OperationLock.Acquire(TimeSpan.FromSeconds(90));
            if (gate is null)
            {
                return Busy();
            }

            var previous = adapter.GetLiveLinkAddress();
            var record = NewRecord(adapter, options, previous, adapter.OriginalMacAddress);
            MacOperationResult result;
            using (ChangeHistory.BeginPending(record))
            {
                result = RestoreCore(adapter, options, admin ?? new AdapterAdminService());
            }

            result.Previous = previous;
            result.Requested = adapter.OriginalMacAddress;
            Finish(record, result);
            return result;
        }

        private static MacOperationResult ChangeCore(NetworkAdapter adapter, MacAddress target, MacChangeOptions options)
        {
            try
            {
                if (!options.Restart)
                {
                    adapter.TryUpdateRegistryMacValue(target, persistOriginalRecord: true);
                    return new MacOperationResult
                    {
                        Success = true,
                        Code = MacResultCodes.PendingRestart,
                        Message = $"{target.ToString(MacAddress.MacDelimiter.Dash)} is stored for {adapter.Name}. It takes effect when the network connection restarts.",
                        Note = "The new address takes effect when the network connection restarts.",
                    };
                }

                var (success, message) = MacRotationService.TryRotateMac(adapter, target, options.Persistent,
                    options.Progress ?? new Progress<string>(), options.AllowPrefixRetry);
                var live = adapter.GetLiveLinkAddress();
                if (success)
                {
                    return new MacOperationResult
                    {
                        Success = true,
                        Code = MacResultCodes.Ok,
                        Message = message == "OK" ? $"{adapter.Name} now uses {live?.ToString(MacAddress.MacDelimiter.Dash) ?? target.ToString(MacAddress.MacDelimiter.Dash)}." : message,
                        Note = message == "OK" ? null : message,
                        Live = live,
                    };
                }

                var code = MapErrorCode(message);
                AdapterKind? refusalKind = null;
                if (code == MacResultCodes.NotFound) message = ErrorCode.Replace(message, string.Empty).TrimEnd();
                if (code == MacResultCodes.NotApplied || code == MacResultCodes.HardwareLocked)
                {
                    var probe = AdapterCapabilities.Probe(adapter);
                    refusalKind = probe?.Kind;
                    if (probe?.WindowsRandomAddresses == true)
                        message += " Windows random hardware addresses are enabled on this interface.";
                    else if (probe?.Support is MacChangeSupport.Unlikely or MacChangeSupport.Unsupported)
                        message += " Driver assessment: " + probe.Summary;
                }
                return new MacOperationResult { Success = false, Code = code, Message = message, Live = live, RefusalKind = refusalKind,
                    IgnoredLocalAddress = refusalKind is not null && AdapterCapabilities.IgnoredLocalAddress(adapter.ConfigId) };
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                return new MacOperationResult { Success = false, Code = MacResultCodes.AccessDenied, Message = "Windows denied access. Run OpenMAC as an administrator." };
            }
            catch (Exception ex) when (ex is DzmacException || ex is InvalidOperationException || ex is System.IO.IOException)
            {
                return new MacOperationResult { Success = false, Code = MacResultCodes.Failed, Message = ex.Message };
            }
        }

        private static MacOperationResult RestoreCore(NetworkAdapter adapter, MacChangeOptions options, AdapterAdminService admin)
        {
            var removedOverride = adapter.ActiveMacAddress;
            var reset = admin.ResetRegistryMac(adapter);
            if (!reset.IsSuccess)
            {
                return new MacOperationResult { Success = false, Code = MacResultCodes.Failed, Message = reset.Message };
            }

            if (!options.Restart)
            {
                return new MacOperationResult
                {
                    Success = true,
                    Code = MacResultCodes.PendingRestart,
                    Message = $"The MAC address override was removed from {adapter.Name}. The original address takes effect when the network connection restarts.",
                    Note = "The original address takes effect when the network connection restarts.",
                };
            }

            if (!admin.SetAdapterEnabled(adapter, false).IsSuccess || !admin.SetAdapterEnabled(adapter, true).IsSuccess)
            {
                return new MacOperationResult
                {
                    Success = false,
                    Code = MacResultCodes.StateChangeFailed,
                    Message = $"The override was removed, but Windows did not restart {adapter.Name}. Restart the connection to use the original address.",
                };
            }

            var (outcome, live) = LinkAddressVerification.WaitForRestore(removedOverride, adapter.GetLiveLinkAddress);
            return outcome switch
            {
                RestoreOutcome.Restored => new MacOperationResult
                {
                    Success = true,
                    Code = MacResultCodes.Ok,
                    Message = $"{adapter.Name} uses its original address {(live ?? adapter.OriginalMacAddress).ToString(MacAddress.MacDelimiter.Dash)} again.",
                    Live = live,
                },
                RestoreOutcome.StillChanged => new MacOperationResult
                {
                    Success = false,
                    Code = MacResultCodes.StillChanged,
                    Message = $"The MAC address override was removed, but {adapter.Name} is still using {live!.ToString(MacAddress.MacDelimiter.Dash)}.",
                    Live = live,
                },
                _ => new MacOperationResult
                {
                    Success = true,
                    Code = MacResultCodes.Unconfirmed,
                    Message = $"The MAC address override was removed from {adapter.Name}, but the connection reported no address, so the restore could not be confirmed.",
                    Note = "The connection reported no address, so the restore could not be confirmed.",
                },
            };
        }

        private static MacOperationResult Busy() => new MacOperationResult
        {
            Success = false,
            Code = MacResultCodes.Busy,
            Message = "Another OpenMAC change is still running on this computer. Try again in a minute.",
        };

        internal static string MapErrorCode(string message)
        {
            var match = ErrorCode.Match(message ?? string.Empty);
            return match.Success
                ? match.Groups[1].Value switch
                {
                    "ERR_HW_LOCKED" => MacResultCodes.HardwareLocked,
                    "ERR_TIMEOUT" => MacResultCodes.Timeout,
                    "ERR_REG_DENIED" => MacResultCodes.AccessDenied,
                    "ERR_WMI_FAIL" => MacResultCodes.StateChangeFailed,
                    "ERR_REMOVED" => MacResultCodes.NotFound,
                    _ => MacResultCodes.Failed,
                }
                : message?.IndexOf("Verification failed", StringComparison.OrdinalIgnoreCase) >= 0 ? MacResultCodes.NotApplied : MacResultCodes.Failed;
        }

        private static ChangeRecord NewRecord(NetworkAdapter adapter, MacChangeOptions options, MacAddress? previous, MacAddress? requested)
            => new ChangeRecord
            {
                Source = options.Source,
                Action = options.Action,
                Connection = adapter.Name,
                ConfigId = adapter.ConfigId,
                Previous = previous?.ToString(MacAddress.MacDelimiter.Dash),
                Requested = requested?.ToString(MacAddress.MacDelimiter.Dash),
            };

        private static void Finish(ChangeRecord record, MacOperationResult result)
        {
            record.Time = DateTime.Now;
            record.Live = result.Live?.ToString(MacAddress.MacDelimiter.Dash);
            record.Success = result.Success;
            record.Code = result.Code;
            record.Message = result.Message;
            ChangeHistory.Append(record);
            if (result.Success)
            {
                Diagnostics.Info("mac_operation_succeeded", ("adapter", record.Connection), ("action", record.Action), ("code", result.Code));
            }
            else
            {
                Diagnostics.Warning("mac_operation_failed", result.Message, ("adapter", record.Connection), ("action", record.Action), ("code", result.Code));
            }
        }
    }
}
