using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal sealed class HistoryWindow : Form
    {
        private readonly ComboBox _adapter = Choice("Adapter");
        private readonly ComboBox _source = new SourceChoice();
        private readonly CheckBox _problems = new CheckBox { Text = "Only &problems", AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly TextBox _search = new TextBox { Name = "Search", AccessibleName = "Search change history", Dock = DockStyle.Fill };
        private readonly ListView _rows = new ListView
        {
            AccessibleName = "Change history", View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, GridLines = true,
            MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        private readonly TextBox _detail = new TextBox
        {
            Name = "Message", AccessibleName = "Change details", Multiline = true, ReadOnly = true,
            Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical
        };
        private readonly Button _reuse = Command("&Use this address again");
        private readonly Button _export = Command("&Export CSV...");
        private IReadOnlyList<ChangeRecord> _history = Array.Empty<ChangeRecord>();
        private IReadOnlyList<DesktopAdapter> _adapters = Array.Empty<DesktopAdapter>();
        private ChangeRecord[] _visible = Array.Empty<ChangeRecord>();
        private bool _loading;
        private bool _applying;

        internal Func<AddressPlan, Task>? Reuse { get; set; }

        internal HistoryWindow(IReadOnlyList<ChangeRecord> history, IReadOnlyList<DesktopAdapter> adapters,
            ChangeRecord? selected = null)
        {
            SuspendLayout();
            Text = "OpenMAC | Change history";
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            MinimumSize = new Size(780, 380);
            ClientSize = new Size(1060, 510);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(9), ColumnCount = 1, RowCount = 4 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var filters = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 7, RowCount = 1, Margin = Padding.Empty };
            foreach (var width in new[] { 0, 55, 0, 0, 0, 0, 45 })
                filters.ColumnStyles.Add(new ColumnStyle(width == 0 ? SizeType.AutoSize : SizeType.Percent, width));
            filters.Controls.Add(Caption("&Adapter"));
            filters.Controls.Add(_adapter);
            filters.Controls.Add(Caption("&Source"));
            filters.Controls.Add(_source);
            filters.Controls.Add(_problems);
            filters.Controls.Add(Caption("Sea&rch"));
            filters.Controls.Add(_search);
            _source.Items.AddRange(HistoryFilter.Sources);
            _source.SelectedIndex = 0;

            foreach (var (label, width) in new[] { ("Time", 140), ("Connection", 135), ("Action", 75), ("Previous", 130),
                ("Requested", 130), ("Live", 130), ("Result", 125), ("Source", 112) }) _rows.Columns.Add(label, width);
            _rows.FontChanged += (_, _) => FitColumns();

            var close = Command("Close");
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.Controls.Add(_reuse, 0, 0);
            actions.Controls.Add(_export, 1, 0);
            actions.Controls.Add(close, 3, 0);
            table.Controls.Add(filters, 0, 0);
            table.Controls.Add(_rows, 0, 1);
            table.Controls.Add(_detail, 0, 2);
            table.Controls.Add(actions, 0, 3);
            Controls.Add(table);
            DesktopTheme.Apply(this);
            ResumeLayout(true);
            FitColumns();

            _adapter.SelectedIndexChanged += (_, _) => Filter();
            _source.SelectedIndexChanged += (_, _) => Filter();
            _problems.CheckedChanged += (_, _) => Filter();
            _search.TextChanged += (_, _) => Filter();
            _rows.SelectedIndexChanged += (_, _) => UpdateDetail();
            _export.Click += (_, _) => Export();
            _reuse.Click += async (_, _) => await ReuseSelectedAsync();
            FormClosing += (_, e) => { if (_applying && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            _ = _rows.Handle;
            Reload(history, adapters, selected);
        }

        private void FitColumns()
        {
            var samples = new[] { "2000-12-31 23:59:59", "Connection", "rollback", "02-AB-CD-EF-EF-AB",
                "02-AB-CD-EF-EF-AB", "02-AB-CD-EF-EF-AB", "Undo unconfirmed", "Command line" };
            for (var index = 0; index < samples.Length && index < _rows.Columns.Count; index++)
            {
                var column = _rows.Columns[index];
                var width = Math.Max(TextRenderer.MeasureText(column.Text, _rows.Font).Width,
                    TextRenderer.MeasureText(samples[index], _rows.Font).Width);
                column.Width = Math.Max(column.Width, width + 12);
            }
        }

        // On a small display Windows can cap the form width while the font continues to scale.
        // Reserve enough room for every source name before splitting the remaining space.
        private sealed class SourceChoice : ComboBox
        {
            public SourceChoice()
            {
                Name = AccessibleName = "Source";
                DropDownStyle = ComboBoxStyle.DropDownList;
                Dock = DockStyle.Fill;
            }

            public override Size GetPreferredSize(Size proposedSize)
            {
                var size = base.GetPreferredSize(proposedSize);
                size.Width = HistoryFilter.Sources.Max(text => TextRenderer.MeasureText(text, Font).Width)
                    + SystemInformation.VerticalScrollBarWidth + 8;
                return size;
            }
        }

        private static ComboBox Choice(string name) => new ComboBox
        {
            Name = name, AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill
        };

        private static Label Caption(string text) => new Label { Text = text, Anchor = AnchorStyles.Left, AutoSize = true };

        private static Button Command(string text) => new Button
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(80, 27), Padding = new Padding(6, 1, 6, 1)
        };

        internal void Reload(IReadOnlyList<ChangeRecord> history, IReadOnlyList<DesktopAdapter> adapters, ChangeRecord? selected = null)
        {
            _loading = true;
            _history = history;
            _adapters = adapters;
            var filter = _adapter.SelectedIndex > 0 ? _adapter.Text : null;
            _adapter.Items.Clear();
            _adapter.Items.Add("All");
            _adapter.Items.AddRange(HistoryFilter.Adapters(history));
            _adapter.SelectedIndex = selected == null && filter != null ? Math.Max(0, _adapter.Items.IndexOf(filter)) : 0;
            if (selected != null)
            {
                _search.Clear();
                _source.SelectedIndex = 0;
                _problems.Checked = false;
            }
            _loading = false;
            Filter(selected);
        }

        private ChangeRecord? Selected => _rows.SelectedItems.Count == 0 ? null : _rows.SelectedItems[0].Tag as ChangeRecord;

        private void Filter(ChangeRecord? selected = null)
        {
            if (_loading) return;
            selected ??= Selected;
            _visible = HistoryFilter.Apply(_history, _adapter.SelectedIndex > 0 ? _adapter.Text : null,
                _source.Text, _problems.Checked, _search.Text);
            _rows.BeginUpdate();
            ListViewItem? match = null;
            try
            {
                _rows.Items.Clear();
                foreach (var row in _visible)
                {
                    var item = new ListViewItem(HistoryFilter.Columns(row)) { Tag = row };
                    _rows.Items.Add(item);
                    if (selected != null && HistoryFilter.Same(row, selected)) match = item;
                }
            }
            finally { _rows.EndUpdate(); }
            if (_rows.Items.Count != 0)
            {
                match ??= _rows.Items[0];
                match.Selected = match.Focused = true;
                match.EnsureVisible();
            }
            UpdateDetail();
        }

        private void UpdateDetail()
        {
            var row = Selected;
            _detail.Text = row?.Message ?? (_history.Count == 0 ? "No changes have been recorded." :
                _visible.Length == 0 ? "No changes match these filters." : "Select a change to read its result.");
            _reuse.Enabled = !_applying && row != null && UndoPlanner.Reuse(row, _adapters) != null;
        }

        internal async Task ReuseSelectedAsync()
        {
            if (_applying || Reuse == null || Selected is not { } row || UndoPlanner.Reuse(row, _adapters) is not { } plan) return;
            _applying = true;
            _reuse.Enabled = false;
            try { await Reuse(plan); }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
            finally
            {
                _applying = false;
                if (!IsDisposed) UpdateDetail();
            }
        }

        private void Export()
        {
            try
            {
                var rows = _visible;
                var path = TmacFileDialog.Save(this, "Export change history", "CSV files (*.csv)|*.csv", "csv");
                if (path == null) return;
                using var file = File.Create(path);
                HistoryCsv.Write(file, rows);
            }
            catch (Exception ex) { AppError.Show(ex, this); }
        }
    }
}
