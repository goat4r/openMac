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

        public string Details => string.IsNullOrWhiteSpace(PostalAddress)
            ? VendorName
            : $"{VendorName} (Address: {PostalAddress})";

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
