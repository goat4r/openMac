using System;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private string _randomStyle = DesktopPreferences.DefaultRandomStyle;

        private MenuItem RandomStyleMenu()
        {
            var menu = new MenuItem("Random address &style");
            foreach (var style in DesktopPreferences.RandomStyles)
            {
                var label = style switch
                {
                    "vendor" => "&Any vendor",
                    "keep-vendor" => "&Same vendor as this adapter",
                    "laa" => "&Private address",
                    _ => AutomationEditor.Style(style)
                };
                var item = new MenuItem(label) { RadioCheck = true, Checked = style == _randomStyle };
                void UpdateTip() => _connectionDetailsTooltip.SetToolTip(RandomMacButton!, label.Replace("&", "") + " (Ctrl+R)");
                if (item.Checked) UpdateTip();
                item.Click += (_, _) =>
                {
                    if (item.Checked) return;
                    foreach (MenuItem entry in menu.MenuItems) entry.Checked = entry == item;
                    _randomStyle = style;
                    UpdateTip();
                    SaveDesktopPreferences();
                };
                menu.MenuItems.Add(item);
            }
            return menu;
        }

        internal void FillRandomAddress(NetworkConnection selected, VendorList vendors, IUserPrompt prompt)
        {
            try
            {
                var (random, vendorText) = DrawRandomAddress(selected, vendors);
                // TMAC's cmdRandomMAC (VA 0x475D39-0x475EB4) shows the vendor drawn before "Use '02'" replaces the first octet.
                var address = new MacAddress(TmacMacChange.ApplyFirstOctet02(random.ToString(), ZeroTwoCheckBox!.Checked));
                VendorComboBox!.SelectedItem = null;
                VendorComboBox.Text = vendorText;
                macTextBox!.Text = address.ToString(MacAddress.MacDelimiter.Colon);
                ChangeMacButton!.Enabled = true;
            }
            catch (Exception ex) { AppError.Show(prompt, ex); }
        }

        private (MacAddress Address, string VendorText) DrawRandomAddress(NetworkConnection selected, VendorList vendors)
        {
            MacGenerator.TryParseMode(_randomStyle, out var mode, out var brand);
            if (mode == RandomMacMode.Vendor)
            {
                var vendor = vendors.GetRandom();
                return (selected.GetRandom(vendor.Oui), vendor.ComboText);
            }

            MacAddress? factory = null;
            if (mode == RandomMacMode.KeepVendor)
            {
                // OriginalMacAddress can fall back to the live address, which may already have been changed.
                factory = PermanentAddressReader.TryRead(selected.ConfigId);
                if (MacAddress.UnicastText(factory?.ToString()) == null)
                    throw new AppException("OpenMAC couldn't read this adapter's factory address. Choose another random address style.");
            }

            MacAddress address;
            try { address = MacGenerator.Create(mode, vendors, factory, brand); }
            catch (DzmacException ex) when (mode == RandomMacMode.Brand)
            {
                throw new AppException($"The vendor list has no match for \"{AutomationEditor.Style(_randomStyle)}\". " +
                    "Choose another style or update the vendor list from the Help menu.", ex);
            }
            var text = mode == RandomMacMode.LocallyAdministered ? string.Empty
                : vendors.FindAdapterDisplayVendor(address, allowWildcard: false)?.ComboText ?? string.Empty;
            return (address, text);
        }
    }
}
