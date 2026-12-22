using System;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    internal sealed class PresetPreviewDialog : Form
    {
        internal PresetPreviewDialog(string preset, string connection, PresetPreview preview)
        {
            SuspendLayout();
            Text = "What will change";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(664, 398);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = ShowInTaskbar = ShowIcon = false;
            MinimumSize = SizeFromClientSize(new Size(500, 260));

            var summary = new Label
            {
                Bounds = new Rectangle(12, 12, 640, 40),
                Text = $"{preview.Summary}\r\n{preset} on {connection}",
                AutoEllipsis = true, UseMnemonic = false
            };
            var table = new DataGridView
            {
                Bounds = new Rectangle(12, 56, 640, 288),
                AccessibleName = "Preset settings",
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                ReadOnly = true, RowHeadersVisible = false, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                BackgroundColor = DesktopTheme.Field, GridColor = DesktopTheme.Edge,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = DesktopTheme.Raised, ForeColor = DesktopTheme.Text, Padding = new Padding(4)
                },
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = DesktopTheme.Field, ForeColor = DesktopTheme.Text,
                    WrapMode = DataGridViewTriState.True, Padding = new Padding(4)
                }
            };
            foreach (var name in new[] { "Setting", "Now", "After" })
                table.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = name, FillWeight = name == "Setting" ? 75 : 110,
                    SortMode = DataGridViewColumnSortMode.NotSortable
                });
            foreach (var row in preview.Rows)
            {
                var index = table.Rows.Add(row.Setting, row.Now, row.After);
                var style = table.Rows[index].DefaultCellStyle;
                style.BackColor = style.SelectionBackColor = row.Changed ? DesktopTheme.Selection : DesktopTheme.Field;
                style.ForeColor = style.SelectionForeColor = row.Changed ? DesktopTheme.SelectionText : DesktopTheme.Text;
            }

            var apply = TmacDialog.Button("&Apply", 444, 356, 100, 30);
            var cancel = TmacDialog.Button("&Cancel", 552, 356, 100, 30);
            apply.DialogResult = DialogResult.OK;
            apply.Enabled = preview.HasChanges;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { summary, table, apply, cancel });
            CancelButton = cancel;
            AcceptButton = apply;
            ActiveControl = cancel;
            // Windows can cap the scaled form size before WinForms establishes its anchor distances.
            // Use the actual client area so that the buttons stay reachable on smaller displays.
            Layout += (_, _) =>
            {
                int Units(int n) => (int)Math.Round(n * cancel.Height / 30d);
                var margin = Units(12);
                summary.SetBounds(margin, margin, Math.Max(1, ClientSize.Width - 2 * margin), summary.Height);
                cancel.Location = new Point(ClientSize.Width - margin - cancel.Width, ClientSize.Height - margin - cancel.Height);
                apply.Location = new Point(cancel.Left - Units(8) - apply.Width, cancel.Top);
                var top = summary.Bottom + Units(4);
                table.SetBounds(margin, top, summary.Width, Math.Max(1, apply.Top - margin - top));
            };
            Load += (_, _) =>
            {
                var area = Screen.FromControl(Owner ?? this).WorkingArea;
                if (Width > area.Width || Height > area.Height)
                {
                    Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                    CenterToScreen();
                }
            };
            DesktopTheme.Apply(this);
            ResumeLayout(true);
        }
    }
}
