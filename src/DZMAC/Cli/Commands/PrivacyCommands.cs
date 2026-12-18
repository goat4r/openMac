using System;
using System.Collections.Generic;
using System.Linq;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Cli.Commands
{
    /// <summary>privacy and hotspot: the identifiers a MAC change does not cover, and the Mobile Hotspot's virtual adapter.</summary>
    internal static class PrivacyCommands
    {
        public static int Privacy(CliContext c)
        {
            var sub = c.Args.OptionalPositional(0)?.ToLowerInvariant() ?? "status";
            switch (sub)
            {
                case "status":
                    return PrivacyStatus(c);
                case "hostname":
                    return HostName(c);
                case "duid":
                    return Duid(c);
                case "ipv6":
                    return Ipv6(c);
                default:
                    throw new UsageException("Use status, hostname, duid or ipv6.");
            }
        }

        private static int PrivacyStatus(CliContext c)
        {
            var host = PrivacyTools.CurrentHostName();
            var pending = PrivacyTools.PendingHostName();
            var duid = SafeDuid();
            var ipv6 = SupportInfo.PrivacyStatus();
            var json = CliContext.Ok();
            json["status"] = ipv6;
            json["hostName"] = host;
            json["pendingHostName"] = pending;
            json["savedHostName"] = PrivacyTools.SavedHostName();
            json["domainJoined"] = PrivacyTools.IsDomainJoined();
            json["dhcpv6Duid"] = duid;
            json["dhcpv6DuidMeaning"] = duid is null ? null : PrivacyTools.DescribeDuid(duid);
            c.Result(json,
                "Computer name:      " + host + (pending is null ? string.Empty : "  (changes to " + pending + " after a restart)"),
                "DHCPv6 identifier:  " + (duid is null ? "none yet (Windows makes one when DHCPv6 first runs)" : PrivacyTools.DescribeDuid(duid)),
                "DHCPv4 client ID:   follows the adapter's current MAC address, so a changed address changes it too",
                ipv6,
                "Computer name and DHCPv6 identifier still identify this computer after a MAC change. See: omac privacy hostname, omac privacy duid");
            return ExitCodes.Success;
        }

        private static int HostName(CliContext c)
        {
            var action = c.Args.OptionalPositional(1)?.ToLowerInvariant() ?? "show";
            switch (action)
            {
                case "show":
                    return PrivacyStatus(c);
                case "random":
                case "set":
                    return SetHostName(c, action);
                case "restore":
                    return RestoreHostName(c);
                default:
                    throw new UsageException("Use show, random, set <name> or restore.");
            }
        }

        private static int SetHostName(CliContext c, string action)
        {
            string name;
            try
            {
                name = action == "random"
                    ? PrivacyTools.RandomHostName(c.Args.Get("style"))
                    : PrivacyTools.ValidateHostName(c.Args.Positional(2, "computer name"));
            }
            catch (FormatException ex)
            {
                throw new UsageException(ex.Message);
            }

            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, $"rename this computer from {PrivacyTools.CurrentHostName()} to {name}");
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("Renaming the computer takes effect after a restart and can affect file sharing, remote access and licensing tied to the old name. Add --yes to confirm.");
            }

            c.RequireAdministrator("Renaming the computer");
            PrivacyTools.SetHostName(name);
            var message = $"The computer will be named {name} after Windows restarts. Restore the old name with: omac privacy hostname restore --yes";
            var json = CliContext.Ok("ok", message);
            json["newName"] = name;
            json["restartRequired"] = true;
            c.Result(json, message);
            return ExitCodes.Success;
        }

        private static int RestoreHostName(CliContext c)
        {
            var saved = PrivacyTools.SavedHostName();
            if (saved is null)
            {
                throw new UsageException("OpenMAC has not renamed this computer, so there is no earlier name to restore.");
            }

            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "rename this computer back to " + saved);
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("Add --yes to rename the computer back to " + saved + " after the next restart.");
            }

            c.RequireAdministrator("Renaming the computer");
            PrivacyTools.SetHostName(saved);
            PrivacyTools.ForgetSavedHostName();
            var message = $"The computer will be named {saved} again after Windows restarts.";
            var json = CliContext.Ok("ok", message);
            json["newName"] = saved;
            json["restartRequired"] = true;
            c.Result(json, message);
            return ExitCodes.Success;
        }

        private static int Duid(CliContext c)
        {
            var action = c.Args.OptionalPositional(1)?.ToLowerInvariant() ?? "show";
            switch (action)
            {
                case "show":
                {
                    var duid = SafeDuid();
                    var json = CliContext.Ok();
                    json["dhcpv6Duid"] = duid;
                    json["meaning"] = duid is null ? null : PrivacyTools.DescribeDuid(duid);
                    c.Result(json, duid is null ? "No DHCPv6 identifier is stored yet." : duid, duid is null ? string.Empty : PrivacyTools.DescribeDuid(duid));
                    return ExitCodes.Success;
                }

                case "reset":
                    if (c.DryRun)
                    {
                        return ManagementCommands.Preview(c, "remove the stored DHCPv6 identifier so Windows makes a new one");
                    }

                    if (!c.Args.Yes)
                    {
                        throw new UsageException("Windows makes a new identifier after a restart; your IPv6 router may hand out a different address and leases tied to the old one end. Add --yes to confirm.");
                    }

                    c.RequireAdministrator("Resetting the DHCPv6 identifier");
                    var removed = PrivacyTools.ResetDuid();
                    var message = removed
                        ? "The DHCPv6 identifier was removed. Windows makes a new one after the next restart. Put the old one back with: omac privacy duid restore --yes"
                        : "There was no stored DHCPv6 identifier to remove.";
                    c.Result(CliContext.Ok(removed ? "ok" : "nothing_to_do", message), message);
                    return ExitCodes.Success;
                case "restore":
                    if (c.DryRun)
                    {
                        return ManagementCommands.Preview(c, "write back the DHCPv6 identifier saved before the last reset");
                    }

                    if (!c.Args.Yes)
                    {
                        throw new UsageException("Add --yes to write back the saved DHCPv6 identifier.");
                    }

                    c.RequireAdministrator("Restoring the DHCPv6 identifier");
                    var restored = PrivacyTools.RestoreDuid();
                    var restoreMessage = restored ? "The saved DHCPv6 identifier was written back. It applies after the next restart." : "No saved DHCPv6 identifier was found.";
                    c.Result(CliContext.Ok(restored ? "ok" : "nothing_to_do", restoreMessage), restoreMessage);
                    return ExitCodes.Success;
                default:
                    throw new UsageException("Use show, reset or restore.");
            }
        }

        private static int Ipv6(CliContext c)
        {
            var action = c.Args.OptionalPositional(1)?.ToLowerInvariant() ?? "show";
            if (action == "show")
            {
                var text = SupportInfo.PrivacyStatus();
                var json = CliContext.Ok();
                json["status"] = text;
                c.Result(json, text);
                return ExitCodes.Success;
            }

            if (action != "harden")
            {
                throw new UsageException("Use show or harden.");
            }

            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "run: " + string.Join("; ", PrivacyTools.Ipv6HardeningCommands.Select(x => "netsh " + x)));
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("This turns on random IPv6 interface identifiers and temporary addresses. Add --yes to confirm.");
            }

            c.RequireAdministrator("Changing IPv6 privacy settings");
            var ran = PrivacyTools.HardenIpv6();
            var json2 = CliContext.Ok("ok", "IPv6 privacy settings turned on.");
            json2["commands"] = ran.ToList();
            json2["status"] = SupportInfo.PrivacyStatus();
            c.Result(json2, ran.Select(line => "ran: " + line).Concat(new[] { SupportInfo.PrivacyStatus() }).ToArray());
            return ExitCodes.Success;
        }

        // --------------------------------------------------------------- hotspot

        public static int Hotspot(CliContext c)
        {
            var sub = c.Args.OptionalPositional(0)?.ToLowerInvariant() ?? "status";
            switch (sub)
            {
                case "status":
                    return ManagementCommands.Status(c);
                case "sync":
                    return HotspotSync(c);
                case "unsync":
                    return HotspotUnsync(c);
                default:
                    throw new UsageException("Use status, sync <connection> or unsync.");
            }
        }

        private static int HotspotSync(CliContext c)
        {
            using var wifi = AdapterSelector.Resolve(c.Args.Positional(1, "Wi-Fi connection"), c.Vendors, inspect: true, allowDisabled: false);
            var live = wifi.GetLiveLinkAddress() ?? throw new AppException($"{wifi.Name} reports no address to copy.");
            var store = new RegistryClassKeyStore();
            var virtualAdapters = Core.Automation.HotspotSync.Find(store);
            if (virtualAdapters.Count == 0)
            {
                throw new AppException("No Wi-Fi Direct virtual adapter was found. Turn Mobile Hotspot on once so Windows creates it, then run this again.");
            }

            var status = SupportInfo.ReadHotspot();
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, $"give {virtualAdapters.Count} hotspot virtual adapter(s) the address {CliContext.Dashed(live)}");
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("This is experimental: it writes the address of " + wifi.Name + " to the hotspot's virtual adapters. Turn the hotspot off and on afterwards. Add --yes to confirm.");
            }

            c.RequireAdministrator("Changing the hotspot adapter");
            if (status.Warn && !c.Args.Has("force"))
            {
                throw new AppException(status.Message + " Turn it off first, or add --force to write the address anyway.");
            }

            var changed = Core.Automation.HotspotSync.Sync(store, live);
            Diagnostics.Info("privacy_change", ("what", "hotspot virtual adapter address"));
            var message = $"{changed.Count} hotspot virtual adapter(s) now have the address {CliContext.Dashed(live)}. Turn Mobile Hotspot off and on to use it. Undo with: omac hotspot unsync --yes";
            var json = CliContext.Ok("ok", message);
            json["address"] = CliContext.Dashed(live);
            json["adapters"] = changed.Select(f => f.Description).ToList();
            c.Result(json, message);
            return ExitCodes.Success;
        }

        private static int HotspotUnsync(CliContext c)
        {
            var store = new RegistryClassKeyStore();
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "remove the address overrides from the hotspot virtual adapters");
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("Add --yes to remove the address overrides from the hotspot's virtual adapters.");
            }

            c.RequireAdministrator("Changing the hotspot adapter");
            var removed = Core.Automation.HotspotSync.Unsync(store);
            var message = removed.Count == 0 ? "The hotspot virtual adapters had no address override." : $"Removed the override from {removed.Count} hotspot virtual adapter(s). Turn Mobile Hotspot off and on to apply it.";
            c.Result(CliContext.Ok(removed.Count == 0 ? "nothing_to_do" : "ok", message), message);
            return ExitCodes.Success;
        }

        private static string? SafeDuid()
        {
            try
            {
                return PrivacyTools.ReadDuidHex();
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                return null;
            }
        }
    }
}
