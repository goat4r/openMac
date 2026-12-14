using System;

namespace Dzmac.Core
{
    /// <summary>
    ///     A vendor assignment and its optional postal address.
    /// </summary>
    internal readonly struct Vendor : IEquatable<Vendor>
    {
        public string Oui { get; }

        public string VendorName { get; }

        public string? PostalAddress { get; }

        // TMAC joins the name and address with two spaces: "XEROX CORPORATION  (Address: M/S 105-50C, ...)" (VM, December 6).
        public string Details => string.IsNullOrWhiteSpace(PostalAddress)
            ? VendorName
            : $"{VendorName}  (Address: {PostalAddress})";

        /// <summary>TMAC's vendor list entry: "[E0-43-DB] name  (Address: ...)".</summary>
        public string ComboText => $"[{DashedOui}] {Details}";

        private string DashedOui => Oui.Length == 6 ? $"{Oui.Substring(0, 2)}-{Oui.Substring(2, 2)}-{Oui.Substring(4, 2)}" : Oui;

        public Vendor(string oui, string vendorName, string? postalAddress = null)
        {
            Oui = oui;
            VendorName = vendorName;
            PostalAddress = postalAddress;
        }

        public readonly bool Equals(Vendor other) => Oui == other.Oui && VendorName == other.VendorName;

        public readonly override string ToString() => $"[{Oui}] {VendorName}";
    }
}
