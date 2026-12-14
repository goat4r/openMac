using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Dzmac.Core
{
    /// <summary>TMAC's active-MAC state (AdapterInfo property at vtable 0x60).</summary>
    internal enum ActiveMacState
    {
        Unknown = 0,
        Changed = 1,
        Original = 2,
    }

    /// <summary>
    ///     The Change Now! and Restore Original texts and address helpers, worded as in TMAC 6.0.7.
    ///     OpenMAC's own change sequence (MacRotationService) verifies the live address.
    /// </summary>
    internal static class TmacMacChange
    {
        public const string ChangeSuccessText = "MAC Address was changed successfully.";
        public const string ChangeSuccessTitle = "MAC Address Changed Successfully";
        public const string ChangeFailedText = "Failed to change MAC Address.";
        public const string ChangeFailedTitle = "MAC Address Change Failed";
        public const string RestoreSuccessText = "MAC Address was restored to original successfully.";
        public const string RestoreSuccessTitle = "MAC Address Restored Successfully";
        public const string RestoreFailedText = "Failed to restore original MAC Address.";
        public const string RestoreFailedTitle = "MAC Address Restore Failed";

        // Link Status cell texts in the adapter row.
        public const string ChangingCell = "Changing MAC Address...";
        public const string ChangedCell = "MAC Address Changed";
        public const string ChangeFailedCell = "Change Failed";
        public const string RestoredCell = "MAC Address Restored";
        public const string RestoreFailedCell = "Restore Failed";
        public const string ApplyingPresetCell = "Applying Preset...";

        /// <summary>Random MAC Address with "Use '02'": <c>"02" &amp; Mid(mac, 3)</c>, a literal 02.</summary>
        public static string ApplyFirstOctet02(string twelveHexDigits, bool use02)
            => use02 ? "02" + twelveHexDigits.Substring(2) : twelveHexDigits;

        /// <summary>
        ///     The address TMAC writes from its six boxes: each box left-padded with "0" to two digits, so an empty box is
        ///     "00" (VM, December 6: "00--C8-75-E3-FE" wrote 0000C875E3FE).
        /// </summary>
        public static string ComposeAddress(string? text)
        {
            var pieces = (text ?? string.Empty).Split('-', ':');
            var octets = new string[6];
            for (var i = 0; i < octets.Length; i++)
            {
                var piece = i < pieces.Length ? pieces[i].Trim() : string.Empty;
                octets[i] = piece.PadLeft(2, '0').ToUpperInvariant();
            }

            return string.Join("-", octets);
        }

        public static ActiveMacState Classify(MacAddress? live, MacAddress original)
            => live is null ? ActiveMacState.Unknown : live.Equals(original) ? ActiveMacState.Original : ActiveMacState.Changed;
    }

}
