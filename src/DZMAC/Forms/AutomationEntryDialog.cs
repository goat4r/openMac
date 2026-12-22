using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Forms
{
    /// <summary>Edits a detached rule or schedule. Only the calling window can commit changes.</summary>
    internal sealed class AutomationEntryDialog : TmacDialogForm
    {
        private readonly AutomationConfig _original;
        private readonly int _index;
        private readonly bool _schedule;
        private readonly TextBox _name = new TextBox { MaxLength = 40, AccessibleName = "Name" };
        private readonly CheckBox _enabled = new CheckBox { Text = "E&nabled", Checked = true };
        private readonly ComboBox _adapter = Choice("Adapter");
        private readonly ComboBox _mode = Choice("Address style");
        private readonly CheckBox _force02 = new CheckBox { Text = "Start with 02" };
        private readonly RadioButton _current = Radio("This network");
        private readonly RadioButton _ssid = Radio("Wi-Fi network named");
        private readonly RadioButton _router = Radio("Router address");
        private readonly RadioButton _other = Radio("Any other network");
        private readonly TextBox _ssidText = new TextBox { MaxLength = 32, AccessibleName = "Wi-Fi name" };
        private readonly TextBox _routerText = new TextBox { MaxLength = 17, AccessibleName = "Router address" };
        private readonly RadioButton _stable = Radio("A private address that stays the same on this network");
        private readonly RadioButton _random = Radio("A new address each time");
        private readonly RadioButton _fixed = Radio("This address");
        private readonly RadioButton _factory = Radio("The factory address");
        private readonly TextBox _fixedText = new TextBox { MaxLength = 17, AccessibleName = "Fixed address" };
        private readonly RadioButton _boot = Radio("At Windows startup");
        private readonly RadioButton _logon = Radio("At sign-in");
        private readonly RadioButton _every = Radio("Every");
        private readonly NumericUpDown _amount = new NumericUpDown { Minimum = 1, Maximum = 99999, Value = 6, AccessibleName = "Interval" };
        private readonly ComboBox _units = Choice("Time unit");
        private readonly List<string> _modes = new List<string> { "laa", "vendor", "keep-vendor" };
        private readonly List<(AdapterSpec Spec, string? Label)> _choices = new List<(AdapterSpec, string?)>();
        private readonly IReadOnlyList<AdapterObservation> _observations;
        private NetworkMatch? _currentMatch;
        internal AddressRule? Rule { get; private set; }
        internal ScheduleEntry? Schedule { get; private set; }

        protected override bool OwnedByApplicationWindow => false;

        internal AutomationEntryDialog(AutomationConfig config, bool schedule, int index,
            IReadOnlyList<AdapterObservation> observations, string? preferredId)
            : base((index < 0 ? "Add " : "Edit ") + (schedule ? "schedule" : "rule"), 532, schedule ? 374 : 444)
        {
            _original = config;
            _index = index;
            _schedule = schedule;
            _observations = observations;
            var entry = schedule && index >= 0 ? config.Schedules[index] : null;
            var rule = !schedule && index >= 0 ? config.Rules[index] : null;
            _name.Text = rule?.Name ?? entry?.Name ?? "";
            _enabled.Checked = rule?.Enabled ?? entry?.Enabled ?? true;
            Controls.Add(TmacDialog.Label("Name", 14, 17, 71, 18));
            Place(this, _name, 90, 14, 307);
            Place(this, _enabled, 416, 13, 102);
            Controls.Add(TmacDialog.Label("Adapter", 14, 48, 71, 18));
            Place(this, _adapter, 90, 44, 428);
            var spec = rule?.Adapter ?? entry?.Adapter;
            foreach (var nic in observations)
                _choices.Add((AdapterSpec.Parse(nic.Id), nic.Name));
            foreach (var kind in new[] { "wifi", "ethernet", "physical" })
                _choices.Add((AdapterSpec.Parse("kind:" + kind), null));
            if (spec != null && !_choices.Any(c => c.Spec.Text == spec.Text))
                _choices.Add((spec, rule?.AdapterLabel ?? entry?.AdapterLabel));
            foreach (var choice in _choices)
                _adapter.Items.Add(AutomationEditor.AdapterName(choice.Spec, choice.Label));
            _adapter.SelectedIndex = Math.Max(0, _choices.FindIndex(c =>
                string.Equals(c.Spec.Text, spec?.Text ?? preferredId, StringComparison.OrdinalIgnoreCase)));

            var originalMode = rule?.Mode ?? entry?.Mode ?? "laa";
            _modes.AddRange(MacGenerator.Brands.Keys.Select(key => "brand:" + key));
            if (!_modes.Contains(originalMode)) _modes.Add(originalMode);
            foreach (var mode in _modes) _mode.Items.Add(AutomationEditor.Style(mode));
            _mode.SelectedIndex = _modes.IndexOf(originalMode);
            _force02.Checked = rule?.Force02 ?? entry?.Force02 ?? false;
            if (schedule) BuildSchedule(entry);
            else BuildRule(rule);
            int bottom = ClientSize.Height - 39;
            var save = TmacDialog.Button("&Save", 348, bottom);
            save.Click += Save;
            var cancel = TmacDialog.Button("Cancel", 437, bottom);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { save, cancel });
            AcceptButton = save;
            CancelButton = cancel;
            ActiveControl = _name;
        }

        private static ComboBox Choice(string name) => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name };
        private static RadioButton Radio(string text) => new RadioButton { Text = text, UseMnemonic = false };
        private static void Place(Control group, Control control, int x, int y, int width, int height = 22)
        {
            control.Bounds = new Rectangle(x, y, width, height);
            group.Controls.Add(control);
        }

        private void BuildSchedule(ScheduleEntry? entry)
        {
            var when = new GroupBox { Text = "When to change the address" };
            Place(this, when, 14, 79, 504, 137);
            Place(when, _boot, 13, 20, 265);
            Place(when, _logon, 13, 48, 265);
            Place(when, _every, 13, 76, 63);
            Place(when, _amount, 82, 76, 94);
            Place(when, _units, 184, 76, 110);
            when.Controls.Add(TmacDialog.Label("Choose an interval from 15 minutes to 365 days.", 83, 105, 400, 20));
            _units.Items.AddRange(new object[] { "minutes", "hours", "days" });
            _units.SelectedIndex = 1;
            if (entry?.On.Kind == TriggerKind.Boot) _boot.Checked = true;
            else if (entry?.On.Kind == TriggerKind.Logon) _logon.Checked = true;
            else
            {
                _every.Checked = true;
                if (entry != null)
                {
                    var text = entry.On.ToString().Substring(6);
                    _units.SelectedIndex = "mhd".IndexOf(text[text.Length - 1]);
                    _amount.Value = int.Parse(text.Substring(0, text.Length - 1), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            _every.CheckedChanged += (_, _) => _amount.Enabled = _units.Enabled = _every.Checked;
            _amount.Enabled = _units.Enabled = _every.Checked;
            var style = new GroupBox { Text = "New address style" };
            Place(this, style, 14, 224, 504, 60);
            Place(style, _mode, 13, 22, 306);
            Place(style, _force02, 336, 21, 150);
            Controls.Add(TmacDialog.Label("Schedules skip adapters covered by an enabled rule. Changing an address restarts the connection.", 15, 295, 501, 36));
        }

        private void BuildRule(AddressRule? existing)
        {
            var match = new GroupBox { Text = "When this adapter connects to" };
            Place(this, match, 14, 79, 504, 141);
            Place(match, _current, 13, 19, 479);
            Place(match, _ssid, 13, 47, 167);
            Place(match, _ssidText, 190, 47, 298);
            Place(match, _router, 13, 76, 167);
            Place(match, _routerText, 190, 76, 170);
            Place(match, _other, 13, 105, 340);
            var address = new GroupBox { Text = "Use" };
            Place(this, address, 14, 229, 504, 137);
            Place(address, _stable, 13, 18, 476);
            Place(address, _random, 13, 46, 172);
            Place(address, _mode, 190, 46, 181);
            Place(address, _force02, 383, 46, 116);
            Place(address, _fixed, 13, 76, 161);
            Place(address, _fixedText, 190, 76, 170);
            address.Controls.Add(TmacDialog.Label("02-11-22-33-44-55", 369, 79, 125, 18));
            Place(address, _factory, 13, 104, 290);
            Controls.Add(TmacDialog.Label("Rules for a specific network take priority. Changing an address restarts the connection.", 15, 377, 502, 24));
            void SetNetwork()
            {
                var index = _adapter.SelectedIndex;
                if (index < 0 || index >= _choices.Count) return;
                var spec = _choices[index].Spec;
                var networks = _observations.Where(spec.Matches).Where(o => o.Connected).ToList();
                _currentMatch = networks.Count == 1 ? AutomationEditor.CurrentNetwork(networks[0]) : null;
                _current.Enabled = _currentMatch != null;
                _current.Text = _currentMatch == null ? "This network (select one connected adapter)" :
                    "This network - " + AutomationEditor.NetworkName(_currentMatch);
                if (!_current.Enabled && _current.Checked) _ssid.Checked = true;
            }
            void SetInputs()
            {
                _ssidText.Enabled = _ssid.Checked;
                _routerText.Enabled = _router.Checked;
                _fixedText.Enabled = _fixed.Checked;
                _mode.Enabled = _force02.Enabled = _random.Checked;
            }
            _adapter.SelectedIndexChanged += (_, _) => SetNetwork();
            SetNetwork();
            if (existing?.Match.Kind == MatchKind.Ssid)
            {
                _ssid.Checked = true;
                _ssidText.Text = existing.Match.Value;
            }
            else if (existing?.Match.Kind == MatchKind.GatewayMac)
            {
                _router.Checked = true;
                _routerText.Text = existing.Match.Value;
            }
            else if (existing != null) _other.Checked = true;
            else if (_current.Enabled) _current.Checked = true;
            else _ssid.Checked = true;
            _fixedText.Text = existing?.FixedAddress?.ToString(MacAddress.MacDelimiter.Dash) ?? "";
            _stable.Checked = existing == null || existing.Policy == RulePolicy.Stable;
            _factory.Checked = existing?.Policy == RulePolicy.Factory;
            _fixed.Checked = existing?.Policy == RulePolicy.Fixed;
            _random.Checked = existing?.Policy == RulePolicy.Random;
            foreach (var choice in new[] { _ssid, _router, _random, _fixed }) choice.CheckedChanged += (_, _) => SetInputs();
            SetInputs();
        }

        private NetworkMatch Match()
        {
            if (_current.Checked && _currentMatch != null) return _currentMatch;
            if (_ssid.Checked) return new NetworkMatch(MatchKind.Ssid, AutomationConfig.CheckSsid(_ssidText.Text));
            if (_router.Checked) return AutomationEditor.Router(_routerText.Text);
            if (_other.Checked) return NetworkMatch.Any;
            throw new FormatException("Select a network for this rule.");
        }

        private void Save(object? sender, EventArgs e)
        {
            try
            {
                // Validate a separate candidate so correcting a field or cancelling never modifies the displayed list.
                var candidate = AutomationConfig.FromJson(_original.ToJson());
                var choice = _choices[_adapter.SelectedIndex];
                var mode = _modes[_mode.SelectedIndex];
                if (_schedule)
                {
                    var trigger = _boot.Checked ? "boot" : _logon.Checked ? "logon" : "every:" +
                        _amount.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "mhd"[_units.SelectedIndex];
                    var name = AutomationConfig.CheckName(_name.Text, "schedule");
                    var old = _index < 0 ? null : candidate.Schedules[_index];
                    Schedule = new ScheduleEntry
                    {
                        Name = name, Adapter = choice.Spec, AdapterLabel = choice.Label, Enabled = _enabled.Checked,
                        On = ScheduleTrigger.Parse(trigger), Mode = mode, Force02 = _force02.Checked,
                        CreatedUtc = old != null && string.Equals(name, old.Name, StringComparison.OrdinalIgnoreCase)
                            ? old.CreatedUtc : DateTime.UtcNow
                    };
                    AutomationEditor.SaveSchedule(candidate, _index, Schedule);
                }
                else
                {
                    Rule = new AddressRule
                    {
                        Name = AutomationConfig.CheckName(_name.Text, "rule"), Adapter = choice.Spec, AdapterLabel = choice.Label,
                        Enabled = _enabled.Checked, Match = Match(),
                        Policy = _stable.Checked ? RulePolicy.Stable : _fixed.Checked ? RulePolicy.Fixed :
                            _random.Checked ? RulePolicy.Random : RulePolicy.Factory,
                        FixedAddress = _fixed.Checked ? AutomationEditor.Address(_fixedText.Text) : null,
                        Mode = _random.Checked ? mode : "laa", Force02 = _random.Checked && _force02.Checked,
                        CreatedUtc = _index < 0 ? DateTime.UtcNow : candidate.Rules[_index].CreatedUtc
                    };
                    AutomationEditor.SaveRule(candidate, _index, Rule);
                }
                candidate.Validate();
                DialogResult = DialogResult.OK;
            }
            catch (FormatException ex)
            {
                AppMessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
