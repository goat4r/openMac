using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private readonly MenuItem _protectConnection = new MenuItem("Check connection after chan&ge") { Checked = true };

        private MenuItem ManagementMenu()
        {
            _protectConnection.Click += (_, _) =>
            {
                _protectConnection.Checked = !_protectConnection.Checked;
                SaveDesktopPreferences();
            };
            return new MenuItem("&Tools", new[]
            {
                new MenuItem("&Automation...", (_, _) => ShowAutomation()),
                new MenuItem("-"),
                new MenuItem("Adapter &details...", (_, _) => AdapterDetails()),
                new MenuItem("Copy &inspection command", (_, _) => CopyInspection()),
                new MenuItem("&Change history...", (_, _) => ShowHistory()),
                new MenuItem("&Restore all...", async (_, _) => await RestoreAllAsync()),
                new MenuItem("-"), _protectConnection,
                new MenuItem("Mobile &Hotspot and IPv6 privacy...", (_, _) => ShowNetworkStatus()),
                new MenuItem("Copy &support info", (_, _) => CopySupport()),
                new MenuItem("Save support info to &file...", (_, _) => CopySupport(save: true))
            });
        }

        private void SaveDesktopPreferences()
        {
            try
            {
                new DesktopPreferences
                {
                    AllAdapters = ShowAllAdaptersItem!.Checked,
                    CheckConnection = _protectConnection.Checked,
                    DarkMode = DesktopTheme.PreferDark
                }.Save(_preferencesPath);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                AppError.Show(ex, this);
            }
        }

        private void AdapterDetails()
        {
            if (_selected == null) return;
            try
            {
                var a = _selected.Adapter;
                var cap = AdapterCapabilities.Probe(a);
                var factory = PermanentAddressReader.TryRead(a.ConfigId);
                using var window = new Form { Text = "OpenMAC | " + a.Name, Icon = Icon,
                    ClientSize = new Size(435, 287), FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent };
                var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12),
                    ColumnCount = 2, RowCount = 8 };
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                void Field(string label, string value)
                {
                    var row = table.RowStyles.Count;
                    table.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
                    table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                    table.Controls.Add(new TextBox { Text = value, ReadOnly = true, Dock = DockStyle.Fill,
                        BorderStyle = BorderStyle.FixedSingle }, 1, row);
                }
                Field("Device", a.DeviceDescription);
                Field("Adapter type", (cap?.Kind.ToString() ?? "Unknown") +
                    (a.HardwareId.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ? " (USB)" : ""));
                Field("Factory address", factory?.ToString(MacAddress.MacDelimiter.Dash) ?? "Unavailable");
                Field("Configured", a.ActiveMacAddress?.ToString(MacAddress.MacDelimiter.Dash) ?? "No override");
                Field("Live address", a.GetLiveLinkAddress()?.ToString(MacAddress.MacDelimiter.Dash) ?? "Unavailable");
                Field("Driver support", cap?.Support.ToString() ?? "Unknown");
                table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var note = new TextBox { ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None,
                    ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = "Estimate based on driver settings and past results. " +
                    (cap == null ? "" : string.Join(" ", cap.Reasons.Select(s => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s))) };
                table.Controls.Add(note, 0, 6);
                table.SetColumnSpan(note, 2);
                var close = new Button { Text = "Close", DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right };
                table.Controls.Add(close, 1, 7);
                window.AcceptButton = window.CancelButton = close;
                window.Controls.Add(table);
                DesktopTheme.Apply(window);
                window.ShowDialog(this);
            }
            catch (Exception ex) { AppError.Show(ex, this); }
        }

        private void CopyInspection()
        {
            if (_selected == null) return;
            CopyText("omac show \"" + _selected.ConfigId + "\" --json", "Adapter command copied.");
        }

        private void CopyText(string text, string note)
        {
            try { Clipboard.SetText(text); _notificationArea.Notify(note); }
            catch (System.Runtime.InteropServices.ExternalException ex) { AppError.Show(ex, this); }
        }

        private async void CopySupport(bool save = false)
        {
            try
            {
                var path = save ? TmacFileDialog.Save(this, "Save Support Information", "Text File (*.txt)|*.txt", "txt") : null;
                if (save && path == null) return;
                var text = await Task.Run(() =>
                {
                    var adapters = NetworkAdapterFactory.GetNetworkAdapters(_vm).ToList();
                    try { return SupportInfo.Create(adapters); }
                    finally { foreach (var adapter in adapters) adapter.Dispose(); }
                });
                if (IsDisposed) return;
                if (path == null) CopyText(text, "Support information copied. Review before sharing.");
                else
                {
                    Dzmac.Core.Reporting.TextNetworkReportBuilder.WriteFile(path, text);
                    _notificationArea.Notify("Support information saved. Review before sharing.");
                }
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
        }

        private async void ShowNetworkStatus()
        {
            try
            {
                var message = await Task.Run(() => SupportInfo.HotspotStatus() + "\r\n\r\n" + SupportInfo.PrivacyStatus());
                if (!IsDisposed) MessageBox.Show(this, message, "Network status");
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
        }

        private void ShowHistory()
        {
            using var window = new Form { Icon = Icon, Text = "OpenMAC | Change history", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(820, 350), MinimizeBox = false, MinimumSize = new Size(540, 230) };
            var rows = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
                GridLines = true, MultiSelect = false, HideSelection = false };
            var detail = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Bottom,
                Height = 64, ScrollBars = ScrollBars.Vertical };
            foreach (var col in new[] { ("Time", 137), ("Connection", 125), ("Action", 85), ("Previous", 128),
                ("Live", 128), ("Result", 124), ("Source", 75) }) rows.Columns.Add(col.Item1, col.Item2);
            foreach (var r in ChangeHistory.Read(500))
                rows.Items.Add(new ListViewItem(new[] { r.Time.ToString("yyyy-MM-dd HH:mm:ss"), r.Connection,
                    r.Action, r.Previous ?? "—", r.Live ?? "—", r.Code, r.Source }) { Tag = r.Message });
            rows.SelectedIndexChanged += (_, _) => detail.Text = rows.SelectedItems.Count > 0 ? rows.SelectedItems[0].Tag as string : "";
            detail.Text = rows.Items.Count == 0 ? "No changes have been recorded." : "Select a row to read its result.";
            window.Controls.Add(rows);
            window.Controls.Add(detail);
            DesktopTheme.Apply(window);
            window.ShowDialog(this);
        }

        private async Task RestoreAllAsync()
        {
            if (_changingMac || _isRefreshing || _changingAdapterState || _changingIpSettings || _applyingPreset) return;
            if (MessageBox.Show(this, "Remove all adapter overrides and restart affected connections? This may interrupt network access.",
                "Restore all", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _changingMac = true;
            UpdateSelectionState();
            try
            {
                var summary = await Task.Run(() =>
                {
                    var adapters = NetworkAdapterFactory.GetNetworkAdapters(_vm).ToList();
                    try
                    {
                        var lines = adapters.Where(a => a.Changed).Select(a =>
                            MacOperations.Restore(a, new MacChangeOptions { Source = "gui" }).Message).ToArray();
                        return lines.Length == 0 ? "No overrides found." : string.Join(Environment.NewLine, lines);
                    }
                    finally { foreach (var a in adapters) a.Dispose(); }
                });
                _notificationArea.Notify(summary);
                MessageBox.Show(this, summary, "Restore all");
            }
            catch (Exception ex) { AppError.Show(ex, this); }
            finally { _changingMac = false; await RefreshConnectionsBackground(); }
        }

        private bool? ConfirmChange(int seconds)
        {
            if (InvokeRequired) return (bool?)Invoke(new Func<int, bool?>(ConfirmChange), seconds);
            using var prompt = new Form { Icon = Icon, Text = "Keep this address?", ClientSize = new Size(410, 130),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false };
            var info = new Label { Bounds = new Rectangle(14, 14, 380, 65) };
            var keep = new Button { Text = "&Keep", DialogResult = DialogResult.Yes, Bounds = new Rectangle(204, 90, 90, 26) };
            var undo = new Button { Text = "&Undo", DialogResult = DialogResult.No, Bounds = new Rectangle(304, 90, 90, 26) };
            prompt.Controls.AddRange(new Control[] { info, keep, undo });
            prompt.CancelButton = undo;
            DesktopTheme.Apply(prompt);
            using var timer = new Timer { Interval = 1000 };
            void UpdateText() => info.Text = $"Check your connection. In {seconds} seconds OpenMAC will undo the change if the previously working connection is still down.";
            timer.Tick += (_, _) => { if (--seconds <= 0) prompt.DialogResult = DialogResult.Retry; else UpdateText(); };
            UpdateText();
            timer.Start();
            return prompt.ShowDialog(this) switch { DialogResult.Yes => true, DialogResult.Retry => null, _ => false };
        }
    }
}
