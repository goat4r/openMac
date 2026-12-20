using System;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal sealed class SavedAddressesDialog : TmacDialogForm
    {
        private readonly SavedAddresses _store;
        private readonly ListView _list = new ListView
        {
            AccessibleName = "Saved addresses", View = View.Details, MultiSelect = false, FullRowSelect = true,
            HideSelection = false, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
            Bounds = new Rectangle(12, 48, 480, 178)
        };
        private readonly Button _save = TmacDialog.Button("&Save current address...", 310, 11, 182);
        private readonly Label _preview = TmacDialog.Label("", 12, 17, 290, 21);
        private readonly string? _address;
        private readonly string _previewText;
        private readonly Button _use = TmacDialog.Button("&Use", 12, 238, 86);
        private readonly Button _rename = TmacDialog.Button("&Rename...", 106, 238, 86);
        private readonly Button _delete = TmacDialog.Button("&Delete", 200, 238, 86);

        protected override bool OwnedByApplicationWindow => false;
        internal string? SelectedAddress { get; private set; }
        private int Selected => _list.SelectedIndices.Count == 0 ? -1 : _list.SelectedIndices[0];

        internal SavedAddressesDialog(SavedAddresses store, string boxes, MacAddress? live)
            : base("Saved addresses", 504, 275)
        {
            _store = store;
            var fromBoxes = boxes != "-----" && boxes.Length > 0;
            _address = MacAddress.UnicastText(fromBoxes ? boxes : live?.ToString());
            _previewText = _address == null ? "Enter a valid address in the six MAC boxes."
                : (fromBoxes ? "In the MAC boxes     " : "On the adapter     ") + _address;
            _save.Click += (_, _) => EditName(-1, _address!);
            var close = TmacDialog.Button("Close", 406, 238, 86);
            close.DialogResult = DialogResult.Cancel;

            _list.Columns.Add("Name", 294);
            _list.Columns.Add("MAC address", 155);
            _list.SizeChanged += (_, _) =>
            {
                // Removing the scrollbar can resize the list after Dispose has cleared its columns.
                if (_list.Columns.Count < 2) return;
                var width = Math.Max(0, _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
                _list.Columns[0].Width = width * 2 / 3;
                _list.Columns[1].Width = width / 3;
            };
            _list.SelectedIndexChanged += (_, _) => UpdateButtons();
            _list.ItemActivate += (_, _) => UseSelected();
            _use.Click += (_, _) => UseSelected();
            _rename.Click += (_, _) => EditName(Selected, _store.Entries[Selected].Address);
            _delete.Click += (_, _) => DeleteSelected();
            Controls.AddRange(new Control[] { _list, _use, _rename, _delete, _save, close, _preview });
            AcceptButton = _use;
            CancelButton = close;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Fill(0);
        }

        private void Fill(int index)
        {
            var full = _store.Entries.Count >= SavedAddresses.Limit;
            _save.Enabled = !full && _address != null;
            _preview.Text = full ? "50 saved addresses. Delete one to save another." : _previewText;
            _list.Items.Clear();
            foreach (var entry in _store.Entries)
                _list.Items.Add(new ListViewItem(new[] { entry.Name, entry.Address }) { ToolTipText = entry.Name });
            if (_list.Items.Count > 0)
            {
                var item = _list.Items[Math.Min(index, _list.Items.Count - 1)];
                item.Selected = item.Focused = true;
                item.EnsureVisible();
            }
            UpdateButtons();
        }

        private void UpdateButtons() => _use.Enabled = _rename.Enabled = _delete.Enabled = Selected >= 0;

        private void UseSelected()
        {
            if (Selected < 0) return;
            SelectedAddress = _store.Entries[Selected].Address;
            DialogResult = DialogResult.OK;
        }

        private void EditName(int index, string address)
        {
            using var prompt = new SavedAddressNameDialog(address, index < 0 ? null : _store.Entries[index].Name);
            while (prompt.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    if (index < 0) _store.Add(prompt.EntryName, address);
                    else _store.Rename(index, prompt.EntryName);
                    Fill(index < 0 ? _store.Entries.Count - 1 : index);
                    return;
                }
                catch (FormatException ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
                catch (Exception ex) { AppError.Show(ex, this); return; }
            }
        }

        private void DeleteSelected()
        {
            var index = Selected;
            if (index < 0 || MessageBox.Show(this, $"Delete “{_store.Entries[index].Name}” from saved addresses?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                _store.Delete(index);
                Fill(index);
            }
            catch (Exception ex) { AppError.Show(ex, this); }
        }
    }

    internal sealed class SavedAddressNameDialog : TmacDialogForm
    {
        private readonly TextBox _name = new TextBox
        {
            AccessibleName = "Name", Bounds = new Rectangle(12, 36, 352, 22), MaxLength = SavedAddresses.NameLimit
        };
        protected override bool OwnedByApplicationWindow => false;
        internal string EntryName => _name.Text;

        internal SavedAddressNameDialog(string address, string? name)
            : base(name == null ? "Save current address" : "Rename saved address", 376, 107)
        {
            _name.Text = name ?? string.Empty;
            _name.SelectAll();
            var save = TmacDialog.Button("&Save", 186, 70, 85);
            save.DialogResult = DialogResult.OK;
            var cancel = TmacDialog.Button("Cancel", 279, 70, 85);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { _name, save, cancel, TmacDialog.Label("Name for " + address, 12, 12, 352, 20) });
            AcceptButton = save;
            CancelButton = cancel;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
        }
    }
}
