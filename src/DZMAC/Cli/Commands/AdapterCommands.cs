using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Cli.Commands
{
    /// <summary>list, show, set, random, restore, restore-all, enable, disable, restart.</summary>
    internal static class AdapterCommands
    {
        public static int List(CliContext context)
        {
            var physicalOnly = context.Args.Has("physical");
            if (physicalOnly && context.Args.Has("all")) throw new UsageException("Choose either --all or --physical.");
            var adapters = AdapterSelector.All(context.Vendors, includeIpOnly: context.Args.Has("all"));
            try
            {
                var rows = adapters
                    .Select((adapter, index) => (Index: index + 1, Adapter: adapter))
                    .Where(row => !physicalOnly || row.Adapter.IsPhysicalAdapter)
                    .ToList();
                var items = rows.Select(row => Describe(row.Adapter, row.Index, detailed: false)).ToList();
                if (context.Json)
                {
                    var json = CliContext.Ok();
                    json["adapters"] = items;
                    context.Result(json);
                    return ExitCodes.Success;
                }

                var lines = new List<string> { string.Format(CultureInfo.InvariantCulture, "{0,-3} {1,-28} {2,-17} {3,-17} {4,-7} {5}", "#", "Connection", "Current MAC", "Factory MAC", "Changed", "Status") };
                lines.AddRange(rows.Select(row => string.Format(CultureInfo.InvariantCulture, "{0,-3} {1,-28} {2,-17} {3,-17} {4,-7} {5}",
                    row.Index, Truncate(row.Adapter.Name, 28), CliContext.Dashed(row.Adapter.GetLiveLinkAddress()) ?? "-",
                    CliContext.Dashed(PermanentAddressReader.TryRead(row.Adapter.ConfigId)) ?? "-", row.Adapter.Changed ? "Yes" : "No", row.Adapter.LinkStatus)));
                context.Result(CliContext.Ok(), lines.ToArray());
                return ExitCodes.Success;
            }
            finally
            {
                foreach (var adapter in adapters)
                {
                    adapter.Dispose();
                }
            }
        }

        public static int Show(CliContext context)
        {
            using var adapter = AdapterSelector.Resolve(context.Args.Positional(0, "network connection"), context.Vendors, inspect: true, allowDisabled: true);
            var info = Describe(adapter, null, detailed: true);
            var json = CliContext.Ok();
            json["adapter"] = info;
            var live = adapter.GetLiveLinkAddress();
            var lines = new List<string>
            {
                $"Connection     {adapter.Name}",
                $"Device         {adapter.DeviceDescription}",
                $"Hardware ID    {adapter.HardwareId}",
                $"Config ID      {adapter.ConfigId}",
                $"Status         {adapter.LinkStatus}{(adapter.Enabled ? string.Empty : " (disabled)")}",
                $"Factory MAC    {CliContext.Dashed(PermanentAddressReader.TryRead(adapter.ConfigId)) ?? "(unavailable)"}",
                $"Original MAC   {info["originalMac"] ?? "(unavailable)"}  {info["vendor"]}",
                adapter.InspectionOnly ? "Configured MAC (IP-only interface)" :
                    $"Configured MAC {CliContext.Dashed(adapter.ActiveMacAddress) ?? "(none, uses the factory address)"}",
                $"Current MAC    {CliContext.Dashed(live) ?? "(not reported)"}{InactiveNote(adapter, live)}",
                $"IPv4           {string.Join(", ", adapter.GetIpv4Addresses().Select(a => a.Address + "/" + a.SubnetMask))}{(adapter.IsDhcpEnabled ? " (DHCP)" : string.Empty)}",
                $"IPv4 gateways  {string.Join(", ", adapter.GetIpv4Gateways())}",
                $"IPv4 DNS       {string.Join(", ", adapter.GetIpv4DnsServers())}",
                $"IPv6           {string.Join(", ", adapter.GetIpv6Addresses().Select(a => a.Address + "/" + a.PrefixLength))}",
                $"IPv6 gateways  {string.Join(", ", adapter.GetIpv6Gateways())}",
                $"IPv6 DNS       {string.Join(", ", adapter.GetIpv6DnsServers())}",
            };
            if (info.TryGetValue("capability", out var capability) && capability is IDictionary<string, object?> cap)
            {
                lines.Add($"MAC changes    {cap["summary"]}");
            }

            context.Result(json, lines.ToArray());
            return ExitCodes.Success;
        }

        public static int Set(CliContext context)
        {
            var name = context.Args.Positional(0, "network connection");
            var text = context.Args.Positional(1, "MAC address (for example 02-11-22-33-44-55)");
            var hex = text.Replace("-", string.Empty).Replace(":", string.Empty).Replace(".", string.Empty).ToUpperInvariant();
            if (!MacAddress.IsValidMac(hex))
            {
                throw new UsageException($"'{text}' is not a MAC address. Use six hex pairs such as 02-11-22-33-44-55.");
            }

            if ((Convert.ToByte(hex.Substring(0, 2), 16) & 0x01) != 0)
            {
                throw new UsageException("A multicast address (odd first octet) cannot be an adapter's address.");
            }

            return Change(context, name, new MacAddress(hex), "change");
        }

        public static int Random(CliContext context)
        {
            var name = context.Args.Positional(0, "network connection");
            var modeText = context.Args.Get("mode") ?? (context.Args.Get("brand") is { } brandName ? "brand:" + brandName : "laa");
            if (!MacGenerator.TryParseMode(modeText, out var mode, out var brand))
            {
                throw new UsageException($"Unknown --mode '{modeText}'. Use laa, vendor, keep-vendor or brand:<name> ({string.Join(", ", MacGenerator.Brands.Keys)}).");
            }

            MacAddress target;
            using (var probe = AdapterSelector.Resolve(name, context.Vendors))
            {
                target = MacGenerator.Create(mode, context.Vendors, probe.OriginalMacAddress, brand, context.Args.Has("02"));
            }

            return Change(context, name, target, "random");
        }

        public static int Restore(CliContext context)
        {
            var name = context.Args.Positional(0, "network connection (or use restore-all)");
            context.RequireAdministrator("Restoring a MAC address");
            using var adapter = AdapterSelector.Resolve(name, context.Vendors);
            var options = Options(context, "restore");
            if (context.DryRun)
            {
                return DryRun(context, adapter, "restore", adapter.OriginalMacAddress);
            }

            context.Say($"Restoring the original MAC address of {adapter.Name}...");
            return Report(context, adapter, MacOperations.Restore(adapter, options));
        }

        public static int RestoreAll(CliContext context)
        {
            context.RequireAdministrator("Restoring MAC addresses");
            var adapters = AdapterSelector.All(context.Vendors);
            var results = new List<IDictionary<string, object?>>();
            var exit = ExitCodes.Success;
            try
            {
                var changed = adapters.Where(a => a.Changed).ToList();
                if (changed.Count == 0)
                {
                    var none = CliContext.Ok(context.DryRun ? "dry_run" : "ok", "No network connection has a changed MAC address.");
                    none["results"] = results;
                    context.Result(none, "No network connection has a changed MAC address.");
                    return ExitCodes.Success;
                }

                foreach (var adapter in changed)
                {
                    if (context.DryRun)
                    {
                        context.Say($"Would restore {adapter.Name} to {CliContext.Dashed(adapter.OriginalMacAddress)}.");
                        results.Add(new Dictionary<string, object?> { ["connection"] = adapter.Name, ["code"] = "dry_run" });
                        continue;
                    }

                    context.Say($"Restoring {adapter.Name}...");
                    var result = MacOperations.Restore(adapter, Options(context, "restore"));
                    results.Add(ResultJson(adapter, result));
                    context.Say((result.Success ? "  " : "  Failed: ") + result.Message);
                    if (!result.Success)
                    {
                        exit = ExitCodes.FromResultCode(result.Code);
                    }
                }
            }
            finally
            {
                foreach (var adapter in adapters)
                {
                    adapter.Dispose();
                }
            }

            var json = exit == ExitCodes.Success ? CliContext.Ok(context.DryRun ? "dry_run" : "ok") : CliContext.Error("partial", "Some connections could not be restored.");
            json["results"] = results;
            context.Result(json);
            return exit;
        }

        public static int SetEnabled(CliContext context, bool enable)
        {
            var timeout = context.Args.GetInt("timeout", 30, 1, 300);
            var name = context.Args.Positional(0, "network connection");
            context.RequireAdministrator(enable ? "Enabling a network adapter" : "Disabling a network adapter");
            using var adapter = AdapterSelector.Resolve(name, context.Vendors, allowDisabled: enable);
            if (context.DryRun)
            {
                context.Result(CliContext.Ok("dry_run"), $"Would {(enable ? "enable" : "disable")} {adapter.Name}.");
                return ExitCodes.Success;
            }

            adapter.StateTimeoutOverrideMs = timeout * 1000;
            var ok = enable ? adapter.TryEnableAdapter() : adapter.TryDisableAdapter();
            if (adapter.StateTimedOut) throw new TimeoutException("Windows has not finished. Check the adapter state before retrying.");
            var verb = enable ? "enabled" : "disabled";
            if (!ok)
            {
                context.Result(CliContext.Error(MacResultCodes.StateChangeFailed, $"Windows did not {(enable ? "enable" : "disable")} {adapter.Name}."),
                    $"Windows did not {(enable ? "enable" : "disable")} {adapter.Name}.");
                return ExitCodes.Failed;
            }

            context.Result(CliContext.Ok("ok", $"{adapter.Name} was {verb}."), $"{adapter.Name} was {verb}.");
            return ExitCodes.Success;
        }

        public static int Restart(CliContext context)
        {
            var name = context.Args.Positional(0, "network connection");
            var timeout = context.Args.GetInt("timeout", 30, 1, 300);
            context.RequireAdministrator("Restarting a network connection");
            using var adapter = AdapterSelector.Resolve(name, context.Vendors);
            if (context.DryRun)
            {
                context.Result(CliContext.Ok("dry_run"), $"Would restart {adapter.Name}.");
                return ExitCodes.Success;
            }

            adapter.StateTimeoutOverrideMs = timeout * 1000;
            if (!adapter.TryDisableAdapter() || !adapter.TryEnableAdapter())
            {
                if (adapter.StateTimedOut) throw new TimeoutException("Windows has not finished. Check the adapter state before retrying.");
                context.Result(CliContext.Error(MacResultCodes.StateChangeFailed, $"Windows did not restart {adapter.Name}."), $"Windows did not restart {adapter.Name}.");
                return ExitCodes.Failed;
            }

            context.Result(CliContext.Ok("ok", $"{adapter.Name} was restarted."), $"{adapter.Name} was restarted.");
            return ExitCodes.Success;
        }

        private static int Change(CliContext context, string name, MacAddress target, string action)
        {
            var seconds = context.Args.GetInt("rollback", 0, 5, 300);
            if (seconds > 0 && context.Args.Has("no-restart")) throw new UsageException("Rollback needs a restart.");
            if (context.Args.Has("temporary") && context.Args.Has("no-restart")) throw new UsageException("Temporary changes need a restart.");
            context.RequireAdministrator("Changing a MAC address");
            using var adapter = AdapterSelector.Resolve(name, context.Vendors);
            if (context.DryRun)
            {
                return DryRun(context, adapter, action, target);
            }

            context.Say($"Changing {adapter.Name} to {CliContext.Dashed(target)}...");
            var options = Options(context, action);
            if (SupportInfo.HotspotWarning() is string warning) context.Warn(warning);
            var result = ConnectionRecovery.Apply(adapter, target, options, seconds);
            return Report(context, adapter, result);
        }

        internal static MacChangeOptions Options(CliContext context, string action) => new MacChangeOptions
        {
            Restart = !context.Args.Has("no-restart"),
            Persistent = !context.Args.Has("temporary"),
            AllowPrefixRetry = context.Args.Has("prefix-retry"),
            Source = context.Args.Get("source") ?? "cli",
            Action = action,
            Progress = context.Json || context.Args.Quiet ? null : new Progress<string>(_ => { }),
        };

        private static int DryRun(CliContext context, NetworkAdapter adapter, string action, MacAddress? target)
        {
            var json = CliContext.Ok("dry_run");
            json["connection"] = adapter.Name;
            json["action"] = action;
            json["requested"] = CliContext.Dashed(target);
            json["current"] = CliContext.Dashed(adapter.GetLiveLinkAddress());
            context.Result(json, $"Would {action} {adapter.Name}: {CliContext.Dashed(adapter.GetLiveLinkAddress()) ?? "?"} -> {CliContext.Dashed(target)}.");
            return ExitCodes.Success;
        }

        internal static int Report(CliContext context, NetworkAdapter adapter, MacOperationResult result)
        {
            var json = ResultJson(adapter, result);
            if (result.Success)
            {
                context.Result(json, result.Message);
            }
            else
            {
                context.Result(json);
                if (!context.Json)
                {
                    context.Err.WriteLine(result.Message);
                }
            }

            return ExitCodes.FromResultCode(result.Code);
        }

        internal static Dictionary<string, object?> ResultJson(NetworkAdapter adapter, MacOperationResult result)
        {
            var json = result.Success ? CliContext.Ok(result.Code, result.Message) : CliContext.Error(result.Code, result.Message);
            json["connection"] = adapter.Name;
            json["previous"] = CliContext.Dashed(result.Previous);
            json["requested"] = CliContext.Dashed(result.Requested);
            json["live"] = CliContext.Dashed(result.Live);
            if (result.Note is not null)
            {
                json["note"] = result.Note;
            }

            return json;
        }

        internal static Dictionary<string, object?> Describe(NetworkAdapter adapter, int? index, bool detailed)
        {
            var live = adapter.GetLiveLinkAddress();
            var ipOnly = adapter.InspectionOnly;
            var info = new Dictionary<string, object?>
            {
                ["inspectionOnly"] = ipOnly,
                ["name"] = adapter.Name,
                ["description"] = adapter.DeviceDescription,
                ["configId"] = adapter.ConfigId,
                ["factoryMac"] = CliContext.Dashed(PermanentAddressReader.TryRead(adapter.ConfigId)),
                ["originalMac"] = !adapter.HasPhysicalAddress ? null : CliContext.Dashed(adapter.OriginalMacAddress),
                ["configuredMac"] = CliContext.Dashed(adapter.ActiveMacAddress),
                ["currentMac"] = CliContext.Dashed(live),
                ["changed"] = adapter.Changed,
                ["overrideInactive"] = adapter.ActiveMacAddress is { } configured && live is not null && !configured.Equals(live),
                ["enabled"] = adapter.Enabled,
                ["linkStatus"] = adapter.LinkStatus,
                ["speedBps"] = adapter.Speed,
                ["physical"] = adapter.IsPhysicalAdapter,
                ["usb"] = adapter.HardwareId.StartsWith("USB", StringComparison.OrdinalIgnoreCase),
                ["vendor"] = !adapter.HasPhysicalAddress ? null : adapter.OriginalVendorRecord?.VendorName,
            };
            if (index is { } number)
            {
                info["index"] = number;
            }

            if (detailed)
            {
                info["hardwareId"] = adapter.HardwareId;
                info["dhcpEnabled"] = adapter.IsDhcpEnabled;
                info["ipv4"] = adapter.GetIpv4Addresses().Select(a => a.Address + "/" + a.SubnetMask).ToList();
                info["ipv4Gateways"] = adapter.GetIpv4Gateways().ToList();
                info["ipv4Dns"] = adapter.GetIpv4DnsServers().ToList();
                info["ipv6"] = adapter.GetIpv6Addresses().Select(a => a.Address + "/" + a.PrefixLength).ToList();
                info["ipv6Gateways"] = adapter.GetIpv6Gateways().ToList();
                info["ipv6Dns"] = adapter.GetIpv6DnsServers().ToList();
                if (AdapterCapabilities.Probe(adapter) is { } capability)
                {
                    info["capability"] = capability.ToDictionary();
                }
            }

            return info;
        }

        private static string InactiveNote(NetworkAdapter adapter, MacAddress? live)
            => adapter.ActiveMacAddress is { } configured && live is not null && !configured.Equals(live)
                ? $"  (the configured address is not in use: the driver ignored it or the connection has not restarted)"
                : string.Empty;

        private static string Truncate(string text, int width) => text.Length <= width ? text : text.Substring(0, width - 1) + "~";
    }
}
