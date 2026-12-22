using System;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private readonly LinkLabel _savedLink = new LinkLabel
        {
            Name = "SavedAddressesLink", Text = "Saved…", AccessibleName = "Saved addresses",
            AutoSize = false, TabStop = true, TabIndex = 5, Enabled = false
        };
        private readonly SavedAddresses _savedAddresses = new SavedAddresses();

        internal void UseSavedAddress(string address)
        {
            macTextBox!.Text = address;
            VendorComboBox!.SelectedItem = null;
            VendorComboBox.Text = string.Empty;
        }

        private void ShowSavedAddresses()
        {
            var row = _selected;
            if (row == null || !_savedLink.Enabled) return;
            try
            {
                if (_savedAddresses.Load())
                    AppMessageBox.Show(this, "Some saved addresses could not be read. Your next edit will keep a backup of the damaged file.",
                        "Saved addresses", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                using var dialog = new SavedAddressesDialog(_savedAddresses, macTextBox!.Text, row.ObservedMac);
                if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedAddress is { } address &&
                    row == _selected && _savedLink.Enabled)
                    UseSavedAddress(address);
            }
            catch (Exception ex) { AppError.Show(ex, this); }
        }
    }
}
