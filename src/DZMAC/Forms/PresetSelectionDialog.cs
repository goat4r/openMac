using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's frmImportExportPresets (form data at file offset 0x217E4; VM geometry, December 7): a 607 x 287 client
    ///     area; the frame "Select Presets From List Below" (8,8,593,241) holding the checked preset list (16,24,217,217,
    ///     one 180 px "Presets" column) and the property list (240,24,353,217; Property 133, Value 193), both bordered with
    ///     grid lines; then Select All (8,256), Select None (96,256), OK (432,256, default) and Cancel (520,256), 81 x 25.
    /// </summary>
    internal sealed class PresetSelectionDialog : TmacDialogForm
    {
        private readonly IReadOnlyList<TpfPreset> _presets;
        private readonly ListView _presetList;
        private readonly ListView _propertyList;
        private readonly List<TmacListPainter> _painters = new();

        public IReadOnlyList<int> SelectedIndices
            => _presetList.CheckedIndices.Cast<int>().ToList();

        public PresetSelectionDialog(string title, IReadOnlyList<TpfPreset> presets) : base(title, 607, 287)
        {
            _presets = presets ?? throw new ArgumentNullException(nameof(presets));
            var frame = new GroupBox { Text = "Select Presets From List Below", Bounds = new Rectangle(8, 8, 593, 241) };
            _presetList = CreateList(new Rectangle(16, 24, 217, 217), checkBoxes: true, ("Presets", 180));
            _propertyList = CreateList(new Rectangle(240, 24, 353, 217), checkBoxes: false, ("Property", 133), ("Value", 193));
            _presetList.TabIndex = 0;
            _propertyList.TabIndex = 1;
            var selectAll = TmacDialog.Button("Select All", 8, 256);
            var selectNone = TmacDialog.Button("Select None", 96, 256);
            var ok = TmacDialog.Button("OK", 432, 256);
            var cancel = TmacDialog.Button("Cancel", 520, 256);
            selectAll.TabIndex = 2;
            selectNone.TabIndex = 3;
            ok.TabIndex = 4;
            cancel.TabIndex = 5;
            ok.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { _presetList, _propertyList, frame, selectAll, selectNone, ok, cancel });
            frame.SendToBack();
            AcceptButton = ok;
            CancelButton = cancel;
            ActiveControl = _presetList;

            selectAll.Click += (_, _) => SetAllChecks(true);
            selectNone.Click += (_, _) => SetAllChecks(false);
            _presetList.SelectedIndexChanged += (_, _) => RefreshProperties();
            foreach (var preset in _presets)
            {
                _presetList.Items.Add(new ListViewItem(preset.Name));
            }

            if (_presetList.Items.Count > 0)
            {
                _presetList.Items[0].Selected = true;
                _presetList.Items[0].Focused = true;
            }
        }

        private ListView CreateList(Rectangle bounds, bool checkBoxes, params (string Text, int Width)[] columns)
        {
            // The checked preset list is drawn by hand: comctl32 v6 puts a checked row's box and text 1 px below TMAC's.
            var list = checkBoxes ? new Dzmac.Controls.TmacCheckList() : new ListView { View = View.Details, GridLines = true };
            list.Bounds = bounds;
            // The selection fills the whole 180 px column in TMAC (VM, December 7).
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.LabelWrap = false;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.HeaderStyle = ColumnHeaderStyle.Clickable;
            list.UseCompatibleStateImageBehavior = false;
            list.Tag = MainForm.TmacFixedColumns;
            foreach (var (text, width) in columns)
            {
                list.Columns.Add(text, width);
            }

            if (!checkBoxes)
            {
                _painters.Add(new TmacListPainter(list, TmacDialog.RasterFont, -1));
            }

            return list;
        }
        private void SetAllChecks(bool checkedState)
        {
            foreach (ListViewItem item in _presetList.Items)
            {
                item.Checked = checkedState;
            }
        }

        private void RefreshProperties()
        {
            if (_presetList.SelectedIndices.Count == 0 || _presetList.SelectedIndices[0] >= _presets.Count)
            {
                return;
            }

            _propertyList.BeginUpdate();
            _propertyList.Items.Clear();
            foreach (var pair in TpfPresetFormatter.ToProperties(_presets[_presetList.SelectedIndices[0]]))
            {
                _propertyList.Items.Add(new ListViewItem(new[] { pair.Key, pair.Value }));
            }

            _propertyList.EndUpdate();
        }
    }
}
