using System;

namespace Dzmac.Core
{
    internal sealed class AdapterMenu
    {
        internal AdapterMenu(string configId, MacAddress? current, MacAddress? factory, bool inspectionOnly, bool enabled)
        {
            if (inspectionOnly) return;

            Factory = MacAddress.UnicastText(factory?.ToString());
            if (!enabled) return;

            Current = MacAddress.UnicastText(current?.ToString());
            if (Current != null && Guid.TryParse(configId, out var id) && id != Guid.Empty)
                Command = $"omac set \"{id.ToString("B").ToUpperInvariant()}\" {Current}";
        }

        internal string? Current { get; }
        internal string? Factory { get; }
        internal string? Command { get; }
        internal bool CanOpenAutomation => Command != null;
    }
}
