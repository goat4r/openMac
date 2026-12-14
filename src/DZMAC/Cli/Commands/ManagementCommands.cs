using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;
using Dzmac.Core.Reporting;
using Dzmac.DTO;
using Dzmac.Forms;

namespace Dzmac.Cli.Commands
{
    internal static class ManagementCommands
    {
        internal static int Preview(CliContext c, string action)
        {
            c.Result(CliContext.Ok("dry_run", action), "Would " + action.ToLowerInvariant() + ".");
            return 0;
        }

        private static int Done(CliContext c, string message)
        {
            c.Result(CliContext.Ok("ok", message), message);
            return 0;
        }

        private static void Arity(CliContext c, int count)
        {
            if (c.Args.Positionals.Count != count) throw new UsageException("Wrong number of arguments.");
        }

        private static string Sub(CliContext c, string fallback = "show")
            => c.Args.OptionalPositional(0)?.ToLowerInvariant() ?? fallback;

        private static void NewFile(string path)
        {
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("Choose a new destination. The specified path already exists.");
        }

        public static int Network(CliContext c)
        {
            var name = c.Args.Positional(0, "connection");
            var ipv6 = c.Args.Has("ipv6");
            var value = c.Args.OptionalPositional(1);
            var flag = c.Args.Verb switch
            {
                "ip" => "-i", "dns" => "-d", "gateway" => "-g",
                "dhcp" => value?.ToLowerInvariant() switch
                {
                    "enable" => "-h", "disable" => "disable", "release" => "-rl", "renew" => "-rn", null => "",
                    _ => throw new UsageException("Choose enable, disable, release or renew.")
                },
                _ => throw new UsageException("Unknown network operation.")
            };
            Action<NetworkAdapter>? change = flag == "disable" ? a =>
            {
                if (ipv6) Ipv6PresetPlan.ReadAdapterAndPlanDhcpMode(a.ConfigId, false).ApplyAsync().GetAwaiter().GetResult();
                else if (!a.TryDhcpDisable()) throw new InvalidOperationException("Windows could not disable DHCPv4.");
            } : value == null ? null : CliHandler.ParseNetworkChange(flag + (ipv6 ? "6" : ""),
                c.Args.Verb == "dhcp" ? null : value);
            using var adapter = AdapterSelector.Resolve(name, c.Vendors);
            if (change != null)
            {
                var action = $"{c.Args.Verb} {adapter.Name} {value} (IPv{(ipv6 ? 6 : 4)})";
                if (c.DryRun) return Preview(c, action);
                c.RequireAdministrator("Changing the network configuration");
                change(adapter);
                return Done(c, "Applied " + action + ".");
            }
            var values = c.Args.Verb switch
            {
                "ip" => ipv6 ? adapter.GetIpv6Addresses().Select(a => a.Address + "/" + a.PrefixLength).ToArray()
                             : adapter.GetIpv4Addresses().Select(a => a.Address + "/" + a.SubnetMask).ToArray(),
                "gateway" => (ipv6 ? adapter.GetIpv6Gateways() : adapter.GetIpv4Gateways()).ToArray(),
                "dns" => (ipv6 ? adapter.GetIpv6DnsServers() : adapter.GetIpv4DnsServers()).ToArray(),
                _ => new[] { (ipv6 ? ReportNetworkSettings.ReadDhcpv6(adapter.ConfigId) : adapter.IsDhcpEnabled) ? "enabled" : "disabled" }
            };
            var json = CliContext.Ok();
            json["connection"] = adapter.Name;
            json["family"] = ipv6 ? "IPv6" : "IPv4";
            json[c.Args.Verb] = values;
            c.Result(json, values.Length == 0 ? "(none)" : string.Join(", ", values));
            return 0;
        }

        public static int Proxy(CliContext c)
        {
            var action = Sub(c);
            if (action != "show" && action != "off" && action != "set") throw new UsageException("Unknown proxy action.");
            Arity(c, action == "set" ? 2 : Math.Min(1, c.Args.Positionals.Count));
            var current = WindowsProxySettings.Read();
            if (action != "show")
            {
                var enable = action == "set";
                var server = enable ? c.Args.Positional(1, "server:port") : "";
                try { _ = WindowsProxySettings.PrepareChange(current, enable, server); }
                catch (InvalidDataException ex) { throw new UsageException(ex.Message); }
                if (WindowsProxySettings.IsManaged()) throw new InvalidOperationException("Windows policy manages this proxy.");
                if (c.DryRun) return Preview(c, enable ? "Enable proxy " + server : "Disable manual proxy");
                if (!WindowsProxySettings.Save(current, enable, server)) c.Warn("Saved, but Windows could not notify all applications.");
                current = WindowsProxySettings.Read();
            }
            var json = CliContext.Ok();
            json["enabled"] = current.Enabled;
            json["server"] = current.Server;
            json["autoDetect"] = current.UsesAutoDetection;
            json["script"] = current.HasAutomaticScript;
            c.Result(json, current.Enabled ? current.Server : "Manual proxy disabled");
            return 0;
        }

        public static int Preset(CliContext c)
        {
            var action = Sub(c, "list");
            if (action == "associate")
            {
                Arity(c, 1);
                var gui = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "OpenMAC.exe");
                if (!File.Exists(gui)) throw new FileNotFoundException("OpenMAC.exe is missing.");
                if (c.DryRun) return Preview(c, "Associate .tpf files with " + gui);
                if (!c.Args.Yes) throw new UsageException("Use --yes to confirm the file association.");
                TpfFileAssociationService.AssociateWithCurrentUser(gui);
                return Done(c, TpfFileAssociationService.IsAssociatedWith(gui) ? "Preset files open with OpenMAC."
                    : "Registered OpenMAC. Select the default in Windows Settings.");
            }
            var path = c.Args.Get("file") ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Default.tpf");
            var file = action == "defaults" || (c.Args.Get("file") == null && !File.Exists(path)) ? TpfDefaults.CreateDefaultFile() : LegacyCpfImporter.LoadForImport(path, out _);
            if (action is "rename" or "remove" or "import")
            {
                Arity(c, action == "rename" ? 3 : 2);
                var destination = c.Args.Require("output", "a new .tpf file");
                NewFile(destination);
                if (file.ParseWarnings.Count != 0) throw new InvalidDataException("Review preset warnings before editing.");
                var name = c.Args.Positional(1, "preset name or import file");
                if (action == "import")
                {
                    var other = LegacyCpfImporter.LoadForImport(name, out _);
                    if (other.ParseWarnings.Count != 0 || other.Presets.Count == 0) throw new InvalidDataException("Invalid or empty import.");
                    file.Presets.AddRange(other.Presets);
                }
                else
                {
                    var selected = file.Presets.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (selected.Count != 1) throw new UsageException("The preset name must match one entry.");
                    if (action == "remove") file.Presets.Remove(selected[0]);
                    else selected[0].Name = c.Args.Positional(2, "new preset name");
                }
                if (file.Presets.Any(p => string.IsNullOrWhiteSpace(p.Name)) ||
                    file.Presets.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != file.Presets.Count)
                    throw new UsageException("Each preset needs a unique, nonempty name.");
                var rewritten = TpfSerializer.CreateNativeFile(file.Presets);
                if (c.DryRun) return Preview(c, "Write edited presets to " + destination);
                return WritePreset(c, destination, rewritten);
            }
            if (c.Args.Has("output")) throw new UsageException("--output is for import, remove and rename.");
            switch (action)
            {
                case "list":
                    Arity(c, Math.Min(1, c.Args.Positionals.Count));
                    var json = CliContext.Ok();
                    json["presets"] = file.Presets.Select(p => p.Name).ToArray();
                    json["warnings"] = file.ParseWarnings;
                    c.Result(json, file.Presets.Select(p => p.Name).ToArray());
                    return 0;
                case "show":
                case "apply":
                    Arity(c, action == "show" ? 2 : 3);
                    var name = c.Args.Positional(1, "preset name");
                    var matches = file.Presets.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (matches.Length != 1) throw new UsageException("The preset name must match one entry.");
                    var settings = NetworkPresetSettings.FromPreset(matches[0], matches[0].MacMode);
                    if (action == "show")
                    {
                        var details = CliContext.Ok();
                        details["name"] = name;
                        details["macMode"] = settings.MacMode.ToString();
                        details["ipv4"] = settings.Ipv4 != null;
                        details["ipv6"] = settings.Ipv6 != null;
                        details["proxy"] = settings.Proxy != null;
                        c.Result(details, name, $"MAC {settings.MacMode}, IPv4 {details["ipv4"]}, IPv6 {details["ipv6"]}, proxy {details["proxy"]}");
                        return 0;
                    }
                    if (file.ParseWarnings.Count != 0) throw new InvalidDataException("Review the preset file warnings before applying.");
                    using (var adapter = AdapterSelector.Resolve(c.Args.Positional(2, "connection"), c.Vendors))
                    {
                        if (c.DryRun) return Preview(c, "Apply " + name + " to " + adapter.Name);
                        c.RequireAdministrator("Applying a preset");
                        if (SupportInfo.PossibleHotspot()) c.Warn(SupportInfo.HotspotStatus());
                        if (!settings.Apply(adapter)) c.Warn("Windows could not notify other applications about the saved proxy.");
                        return Done(c, "Applied " + name + ". Stored address changes take effect after restart.");
                    }
                case "defaults":
                case "export":
                    Arity(c, 2);
                    var destination = c.Args.Positional(1, "output path");
                    NewFile(destination);
                    if (file.ParseWarnings.Count != 0 || TpfSerializer.WouldDiscardSourceData(file))
                        throw new InvalidDataException("Export could discard source data.");
                    if (c.DryRun) return Preview(c, "Write " + destination);
                    return WritePreset(c, destination, file);
                default: throw new UsageException("Unknown preset action.");
            }
        }

        private static int WritePreset(CliContext c, string destination, TpfFile file)
        {
            var bytes = TpfSerializer.Save(file);
            using (var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                stream.Write(bytes, 0, bytes.Length);
            return Done(c, "Saved " + destination);
        }

        public static int Settings(CliContext c)
        {
            var action = Sub(c);
            var local = TmacSettings.LocalPath;
            var path = action == "import" ? c.Args.Positional(1, "source") : local;
            var prefs = action == "import" || File.Exists(path) ? TmacSettings.Load(path) : new TmacSettings(true, true, true, true, true);
            var fields = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["updates"] = prefs.AutomaticUpdatesEnabled, ["tray"] = prefs.ShowTrayIcon,
                ["animation"] = prefs.AnimateTrayIcon, ["association"] = prefs.CheckFileAssociation,
                ["kilobytes"] = prefs.ShowSpeedInKBytes
            };
            switch (action)
            {
                case "show":
                    Arity(c, Math.Min(1, c.Args.Positionals.Count));
                    var json = CliContext.Ok();
                    json["settings"] = fields;
                    c.Result(json, fields.Select(p => p.Key + " = " + p.Value).ToArray());
                    return 0;
                case "set":
                    Arity(c, 3);
                    var key = c.Args.Positional(1, "setting");
                    if (!fields.ContainsKey(key) || !bool.TryParse(c.Args.Positional(2, "boolean"), out var enabled))
                        throw new UsageException("Choose " + string.Join(", ", fields.Keys) + " and true or false.");
                    fields[key] = enabled;
                    prefs = prefs.WithPreferences(fields["updates"], fields["tray"], fields["animation"], fields["association"], fields["kilobytes"]);
                    break;
                case "export":
                    Arity(c, 2);
                    local = c.Args.Positional(1, "destination");
                    NewFile(local);
                    break;
                case "import": Arity(c, 2); break;
                default: throw new UsageException("Unknown settings action.");
            }
            if (c.DryRun) return Preview(c, "Save settings to " + local);
            prefs.Save(local);
            return Done(c, "Saved settings to " + local);
        }

        public static int Vendor(CliContext c)
        {
            var action = Sub(c, "status");
            var limit = c.Args.GetInt("count", 25, 1, 50000);
            Arity(c, action is "lookup" or "search" ? 2 : Math.Min(1, c.Args.Positionals.Count));
            var json = CliContext.Ok();
            if (action is "update" or "status")
            {
                if (action == "update")
                {
                    if (c.DryRun) return Preview(c, "Refresh the vendor list from IEEE");
                    c.Vendors.Refresh();
                }
                json["count"] = c.Vendors.Count;
                c.Result(json, c.Vendors.Count + " vendor assignments");
                return 0;
            }
            var query = c.Args.Positional(1, "search term");
            var prefix = query.Replace("-", "").Replace(":", "").ToUpperInvariant();
            if (action == "lookup" && ((prefix.Length != 6 && prefix.Length != 12) || !prefix.All(Uri.IsHexDigit)))
                throw new UsageException("Expected a three-byte prefix or six-byte address.");
            var rows = action switch
            {
                "lookup" => c.Vendors.Where(v => v.Oui == prefix.Substring(0, 6)),
                "search" => c.Vendors.Where(v => v.VendorName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0),
                _ => throw new UsageException("Unknown vendor action.")
            };
            var matches = rows.Take(limit).ToList();
            json["vendors"] = matches;
            c.Result(json, matches.Select(v => v.ComboText).ToArray());
            return 0;
        }

        public static int Update(CliContext c)
        {
            var action = Sub(c, "check");
            if (action != "check" && action != "download" && action != "install") throw new UsageException("Unknown update action.");
            if (action == "install" && !c.DryRun && !c.Args.Yes) throw new UsageException("Use --yes to run verified setup.");
            if (c.DryRun) return Preview(c, "Run update " + action);
            var check = new OpenMacReleaseCheck().CheckAsync(OpenMacProject.LatestReleaseApi(OpenMacProject.Repository),
                OpenMacReleaseCheck.InstalledVersion, false).GetAwaiter().GetResult();
            if (!check.ReleaseAvailable) throw new InvalidOperationException("No published release was available.");
            var json = CliContext.Ok();
            json["available"] = check.Update.HasValue;
            var message = "No newer release.";
            if (check.Update is { } update)
            {
                json["version"] = update.Version.ToString();
                json["url"] = update.Page.AbsoluteUri;
                message = "Available " + update.Version + " " + update.Page;
                if (action != "check")
                {
                    var setup = update.Setup ?? throw new InvalidDataException("Release has no setup file.");
                    var file = OpenMacUpdater.DownloadVerifiedSetupAsync(setup, update.Version).GetAwaiter().GetResult();
                    json["file"] = file;
                    message = "Verified " + file;
                    if (action == "install") OpenMacUpdater.RunSetup(file);
                }
            }
            c.Result(json, message);
            return 0;
        }

        public static int Report(CliContext c)
        {
            var file = c.Args.Get("output");
            if (file != null)
            {
                NewFile(file);
                if (c.DryRun) return Preview(c, "Write " + file);
            }
            var adapters = AdapterSelector.All(c.Vendors);
            try
            {
                var text = c.Args.Verb == "support-info" ? SupportInfo.Create(adapters)
                    : new TextNetworkReportBuilder().BuildReport(MainForm.CreateReportEntries(
                        adapters.Select(a => new NetworkConnection(a, new AdapterAdminService()))), DateTime.Now, AppIdentity.VersionText);
                if (file != null)
                {
                    using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                    writer.Write(text);
                    return Done(c, "Saved " + file);
                }
                var json = CliContext.Ok();
                json["text"] = text;
                c.Result(json, text);
                return 0;
            }
            finally { foreach (var a in adapters) a.Dispose(); }
        }

        public static int Status(CliContext c)
        {
            if (Sub(c, "status") != "status") throw new UsageException("Use status.");
            var text = c.Args.Verb == "hotspot" ? SupportInfo.HotspotStatus() : SupportInfo.PrivacyStatus();
            var json = CliContext.Ok();
            json["status"] = text;
            c.Result(json, text);
            return 0;
        }
    }
}
