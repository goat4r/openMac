using System;

namespace Dzmac.Core
{
    internal static class DesktopChangeTarget
    {
        internal static bool Matches(string expectedId, string? selectedId, string displayedAddress, MacAddress? live,
            bool enabled, bool canConfigure, bool disabledDevice)
            => enabled && canConfigure && !disabledDevice && !string.IsNullOrWhiteSpace(expectedId)
                && string.Equals(expectedId, selectedId, StringComparison.OrdinalIgnoreCase)
                && live is not null && !live.Equals(NetworkAdapter.UnknownMacAddress)
                && NetworkAdapter.ParseStoredAddress(displayedAddress) is { } shown && live.Equals(shown);
    }
}
