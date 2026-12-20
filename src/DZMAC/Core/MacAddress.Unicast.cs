using System;

namespace Dzmac.Core
{
    internal partial class MacAddress
    {
        internal static string? UnicastText(string? text)
        {
            var value = (text ?? string.Empty).Trim().ToUpperInvariant();
            var hex = value.Replace("-", string.Empty).Replace(":", string.Empty);
            if (hex.Length != 12 || !IsValidMac(hex) || hex == "000000000000" || (Convert.ToByte(hex.Substring(0, 2), 16) & 1) != 0)
                return null;

            var address = new MacAddress(hex);
            var dashed = address.ToString(MacDelimiter.Dash);
            return value == hex || value == dashed || value == address.ToString(MacDelimiter.Colon) ? dashed : null;
        }
    }
}
