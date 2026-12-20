using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Dzmac.Core
{
    internal sealed class DriverVerdict
    {
        private DriverVerdict(string label, string explanation)
        {
            Label = label;
            Explanation = explanation;
        }

        internal string Label { get; }
        internal string Explanation { get; }

        internal static DriverVerdict? From(AdapterCapability? capability)
        {
            if (capability == null) return null;
            if (capability.Support == MacChangeSupport.Unsupported)
            {
                return new DriverVerdict("Unsupported", capability.Kind switch
                {
                    AdapterKind.Bridge => "Windows sets the bridge address from the first adapter in the bridge.",
                    AdapterKind.Cellular => "The modem sets this address. Windows cannot change it.",
                    AdapterKind.WiFiDirect => "Windows manages Wi-Fi Direct. Select the Wi-Fi adapter instead.",
                    AdapterKind.Debug => "This adapter is for debugging. Select a network connection instead.",
                    _ => "This adapter does not support address changes."
                });
            }

            if (capability.Support == MacChangeSupport.Unlikely)
            {
                if (capability.Kind == AdapterKind.WiFi)
                {
                    var intel = capability.Reasons.Any(r => r.StartsWith("Intel ", StringComparison.OrdinalIgnoreCase));
                    return new DriverVerdict("Often ignored", (intel
                        ? "This Intel Wi-Fi driver usually ignores address changes."
                        : "This Wi-Fi driver may ignore address changes.") + (capability.WindowsRandomAddresses
                        ? " Windows already uses random hardware addresses."
                        : " Try Random hardware addresses in Windows Wi-Fi settings."));
                }
                return new DriverVerdict("May be ignored", "An earlier address change on this adapter did not take effect.");
            }

            if (capability.Kind == AdapterKind.WiFi || capability.LocallyAdministeredOnly)
            {
                var note = capability.Support is MacChangeSupport.Supported or MacChangeSupport.Likely
                    ? "This adapter usually accepts address changes. " : string.Empty;
                return new DriverVerdict("Try 02, 06, 0A, 0E", note + "Try an address that starts with 02, 06, 0A or 0E."
                    + (capability.WindowsRandomAddresses ? " Windows may replace it with a random address." : string.Empty));
            }

            return capability.Support switch
            {
                MacChangeSupport.Supported => new DriverVerdict("Usually works", "This adapter usually accepts address changes."),
                MacChangeSupport.Likely => new DriverVerdict("Likely to work", "This adapter will probably accept an address change."),
                _ => new DriverVerdict("Support unknown", "The driver does not say whether it accepts address changes.")
            };
        }
    }

    internal sealed class DriverVerdictCache
    {
        private readonly Dictionary<string, Task<DriverVerdict?>> _probes = new(StringComparer.OrdinalIgnoreCase);

        internal Task<DriverVerdict?> GetAsync(string id, Func<AdapterCapability?> probe)
        {
            if (!_probes.TryGetValue(id, out var task))
            {
                task = Task.Run(() =>
                {
                    try { return DriverVerdict.From(probe()); }
                    catch (Exception) { return null; }
                });
                _probes.Add(id, task);
            }
            return task;
        }

        internal void Clear() => _probes.Clear();
    }
}
