using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Forms
{
    internal sealed class AutomationDialog : TmacDialogForm
    {
        private sealed class Snapshot
        {
            public AutomationConfig Config { get; } = AutomationStore.Load();
            public PauseStatus Pause { get; } = AutomationPause.GetStatus();
            public AgentStateFile State { get; } = AutomationStore.LoadState();
            public IReadOnlyDictionary<string, AgentTaskStatus> Tasks { get; } = AgentTasks.Query();
            public AdapterObservation[] Adapters { get; } = new WindowsAgentHost().Observe().Where(o => o.Live is not null).ToArray();
            public IEnumerable<ChangeRecord> History { get; } = ChangeHistory.Read(500)
                .Where(r => r.Source == "rule" || r.Source == "schedule").Take(100);
        }

        private readonly TabControl _tabs = new TabControl { Bounds = new Rectangle(10, 10, 728, 339) };
        private readonly TmacTabPainter _tabPainter;
        private readonly ListView _rules = Grid("Rules", ("Enabled / Name", 158), ("Adapter", 151), ("Network", 202), ("Address", 161));
        private readonly ListView _schedules = Grid("Schedules", ("Enabled / Name", 122), ("Adapter", 105),
            ("When", 108), ("Style", 102), ("Last run", 116), ("Next due", 116));
        private readonly ListView _history = Grid("Recent actions", ("Time", 126), ("Adapter", 132),
            ("Source", 80), ("Action", 92), ("Result", 233));
        private readonly ComboBox _testAdapter = new ComboBox { AccessibleName = "Test adapter",
            Bounds = new Rectangle(328, 264, 206, 22), DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Button _test = TmacDialog.Button("&Test on adapter", 542, 261, 161);
        private readonly Button _run = TmacDialog.Button("&Run now...", 590, 261, 113);
        private readonly Button _install = TmacDialog.Button("&Install...", 12, 63, 90);
        private readonly Button _start = TmacDialog.Button("&Start...", 109, 63, 90);
        private readonly Button _stop = TmacDialog.Button("S&top...", 206, 63, 90);
        private readonly Button _uninstall = TmacDialog.Button("Re&move...", 303, 63, 90);
        private readonly Label _taskStatus = TmacDialog.Label("", 14, 13, 680, 19);
        private readonly Label _lastCheck = TmacDialog.Label("", 14, 36, 680, 21);
        private readonly TextBox _detail = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Bounds = new Rectangle(12, 253, 690, 43), AccessibleName = "Result details" };
        private readonly Panel _lamp = new Panel { Bounds = new Rectangle(14, 363, 11, 11), BorderStyle = BorderStyle.FixedSingle };
        private readonly Label _status = TmacDialog.Label("", 33, 361, 545, 19);
        private readonly Label _note = TmacDialog.Label("", 14, 390, 390, 28);
        private readonly Button _offer = TmacDialog.Button("&Turn on automation...", 586, 356, 151);
        private readonly Button _pause = TmacDialog.Button("&Pause automation...", 410, 386, 139);
        private readonly Button _refresh = TmacDialog.Button("Re&fresh", 558, 386, 84);
        private readonly Button _close = TmacDialog.Button("Close", 652, 386, 85);
        private Snapshot? _snapshot;
        private string? _preferredId;
        private bool _busy;

        protected override bool OwnedByApplicationWindow => false;

        internal AutomationDialog(string? selectedAdapterId, bool showAgent = false) : base("Automation", 748, 423)
        {
            _preferredId = selectedAdapterId;
            _tabs.TabPages.Add(BuildPage(_rules, false));
            _tabs.TabPages.Add(BuildPage(_schedules, true));
            _tabs.TabPages.Add(BuildAgentPage());
            _tabPainter = new TmacTabPainter(_tabs, TmacDialog.RasterFont, new[] { (2, 47, 9), (48, 116, 55), (117, 164, 124) });
            if (showAgent) _tabs.SelectedIndex = 2;
            _test.Click += (_, _) => Preview();
            _run.Click += (_, _) => RunSchedule();
            _offer.Click += (_, _) => AgentAction(_install.Enabled ? "install" : "start");
            ConfigurePause();
            _refresh.Click += (_, _) => Reload();
            _close.DialogResult = DialogResult.Cancel;
            CancelButton = _close;
            Controls.AddRange(new Control[] { _tabs, _lamp, _status, _note, _offer, _pause, _refresh, _close });
            Shown += (_, _) => Reload();
            FormClosing += (_, e) =>
            {
                if (_busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
        }

        private static ListView Grid(string name, params (string Label, int Width)[] columns)
        {
            var list = new ListView { AccessibleName = name, View = View.Details, FullRowSelect = true,
                HideSelection = false, GridLines = true, MultiSelect = false, ShowItemToolTips = true,
                Bounds = new Rectangle(11, 39, 692, 211), HeaderStyle = ColumnHeaderStyle.Nonclickable };
            foreach (var column in columns) list.Columns.Add(column.Label, column.Width);
            return list;
        }

        private static int Selected(ListView list) => list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;

        private TabPage BuildPage(ListView list, bool schedule)
        {
            var page = new TabPage(schedule ? "Schedules" : "Rules");
            var text = schedule ? "Schedules skip adapters covered by an enabled rule. Times are local." :
                "Specific networks take priority. Use Test to preview all enabled rules without changing the adapter.";
            list.CheckBoxes = true;
            list.ItemCheck += (_, e) => Toggle(schedule, e);
            var add = TmacDialog.Button("&Add...", 11, 261);
            var edit = TmacDialog.Button("&Edit...", 99, 261);
            var remove = TmacDialog.Button("Re&move...", 187, 261);
            add.Click += (_, _) => Edit(schedule, -1);
            edit.Click += (_, _) => Edit(schedule, Selected(list));
            remove.Click += (_, _) => Remove(schedule, Selected(list));
            edit.Enabled = remove.Enabled = false;
            list.SelectedIndexChanged += (_, _) =>
            {
                edit.Enabled = remove.Enabled = Selected(list) >= 0;
                if (schedule) _run.Enabled = edit.Enabled && _snapshot?.Pause.IsPaused == false;
            };
            page.Controls.AddRange(new Control[] { TmacDialog.Label(text, 12, 13, 687, 21), list, add, edit, remove });
            if (schedule) page.Controls.Add(_run);
            else page.Controls.AddRange(new Control[] { _testAdapter, _test });
            return page;
        }

        private TabPage BuildAgentPage()
        {
            var page = new TabPage("Agent");
            _history.Bounds = new Rectangle(12, 122, 690, 124);
            _history.SelectedIndexChanged += (_, _) =>
            {
                var i = Selected(_history);
                if (i >= 0 && i < _history.Items.Count) _detail.Text = _history.Items[i].Tag as string;
            };
            _install.Click += (_, _) => AgentAction("install");
            _uninstall.Click += (_, _) => AgentAction("remove");
            _start.Click += (_, _) => AgentAction("start");
            _stop.Click += (_, _) => AgentAction("stop");
            page.Controls.AddRange(new Control[] { _taskStatus, _lastCheck, _install, _start, _stop, _uninstall,
                TmacDialog.Label("Recent rule and schedule activity", 13, 101, 680, 18), _history, _detail });
            return page;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.F5) return base.ProcessCmdKey(ref msg, keyData);
            Reload();
            return true;
        }

        // Device discovery and Task Scheduler COM calls can block, especially while the connection is restarting.
        private async void Reload(Action? operation = null, string? focus = null)
        {
            if (_busy || IsDisposed) return;
            _busy = true;
            UseWaitCursor = true;
            _tabs.Enabled = _refresh.Enabled = _offer.Enabled = _pause.Enabled = _close.Enabled = false;
            _status.Text = operation == null ? "Reading automation settings..." : "Working...";
            try
            {
                if (_testAdapter.SelectedIndex >= 0 && _snapshot != null)
                    _preferredId = _snapshot.Adapters[_testAdapter.SelectedIndex].Id;
                if (operation != null)
                {
                    try { await Task.Run(operation); }
                    catch (Exception ex) { if (!IsDisposed) ReportError(ex); }
                }
                var fresh = await Task.Run(() => new Snapshot());
                if (!IsDisposed) ShowSnapshot(fresh, focus);
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _status.Text = "Could not load settings. Refresh to try again.";
                _note.Text = "";
                _offer.Visible = false;
                ReportError(ex);
            }
            finally
            {
                if (!IsDisposed)
                {
                    _refresh.Enabled = _close.Enabled = true;
                    UseWaitCursor = false;
                }
                _busy = false;
            }
        }

        private void ReportError(Exception ex)
        {
            var error = ex.GetBaseException();
            AppMessageBox.Show(this, error.Message, "Automation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ShowSnapshot(Snapshot data, string? focus)
        {
            _snapshot = data;
            _tabs.Enabled = _pause.Enabled = true;
            _testAdapter.Items.Clear();
            foreach (var adapter in data.Adapters) _testAdapter.Items.Add(adapter.Name);
            _test.Enabled = data.Adapters.Length > 0;
            if (_test.Enabled)
                _testAdapter.SelectedIndex = Math.Max(0, Array.FindIndex(data.Adapters,
                    a => string.Equals(a.Id, _preferredId, StringComparison.OrdinalIgnoreCase)));

            string Adapter(AdapterSpec spec, string? label) => AutomationEditor.AdapterName(spec,
                data.Adapters.FirstOrDefault(o => o.Id == spec.Text)?.Name ?? label);
            Fill(_rules, data.Config.Rules.Select(r =>
                new ListViewItem(new[] { r.Name, Adapter(r.Adapter, r.AdapterLabel), AutomationEditor.NetworkName(r.Match),
                    AutomationEditor.RuleAddress(r) }) { Checked = r.Enabled, ToolTipText = r.Describe() }),
                _tabs.SelectedIndex == 0 ? focus : null);
            Fill(_schedules, data.Config.Schedules.Select(s =>
            {
                DateTime? last = data.State.ScheduleLastRunUtc.TryGetValue(s.Name, out var ran) ? ran : null;
                return new ListViewItem(new[] { s.Name, Adapter(s.Adapter, s.AdapterLabel), AutomationEditor.Frequency(s.On),
                    AutomationEditor.Style(s.Mode, s.Force02), last.HasValue ? AutomationEditor.Time(last.Value) : "Never",
                    AutomationEditor.Next(s, last, DateTime.UtcNow) }) { Checked = s.Enabled, ToolTipText = s.Describe() };
            }), _tabs.SelectedIndex == 1 ? focus : null);
            _run.Enabled = Selected(_schedules) >= 0 && !data.Pause.IsPaused;
            Fill(_history, data.History.Select(h => new ListViewItem(new[] { h.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                h.Connection, h.Source, h.Action, h.Code }) { Tag = h.Message, ToolTipText = h.Message }), null);
            if (_history.Items.Count == 0) _detail.Text = "No recent automation actions.";

            var available = data.Tasks.TryGetValue(AgentTasks.ResidentName, out var task);
            data.Tasks.TryGetValue(AgentTasks.LogonName, out var signIn);
            var installed = task?.Installed == true;
            var running = task?.Running == true;
            var state = !available ? "Task Scheduler unavailable" : !installed ? "Not installed" : running ? "Running" :
                task!.Enabled ? "Stopped" : "Disabled in Task Scheduler";
            var lastCheck = "Last check: " + (data.State.LastTickUtc?.ToLocalTime().ToString("g") ?? "Never");
            _taskStatus.Text = $"Agent: {state} · Sign-in task: " +
                (signIn == null ? "Unavailable" : !signIn.Installed ? "Not installed" : signIn.Enabled ? "Enabled" : "Disabled");
            var message = data.State.LastMessage?.Trim();
            _lastCheck.Text = string.IsNullOrEmpty(message) ? lastCheck : $"{lastCheck} · {message}";
            _lamp.BackColor = data.Pause.IsPaused ? Color.DarkOrange : running ? Color.SeaGreen : DesktopTheme.Muted;
            _status.Text = $"Agent: {state} · {lastCheck}";
            var rules = data.Config.Rules.Count(r => r.Enabled);
            var schedules = data.Config.Schedules.Count(s => s.Enabled);
            _note.Text = data.Pause.IsPaused ? data.Pause.Description :
                $"{rules} {(rules == 1 ? "rule" : "rules")} enabled · {schedules} {(schedules == 1 ? "schedule" : "schedules")} enabled";
            _pause.Text = data.Pause.IsPaused ? "&Resume automation..." : "&Pause automation...";
            _install.Enabled = available && (!installed || signIn?.Installed != true);
            _install.Text = installed ? "&Repair..." : "&Install...";
            _start.Enabled = installed && !running && task!.Enabled;
            _stop.Enabled = running;
            _uninstall.Enabled = installed || signIn?.Installed == true;
            _offer.Visible = _offer.Enabled = !data.Pause.IsPaused && !running && (_install.Enabled || _start.Enabled)
                && (data.Config.Rules.Any(r => r.Enabled) || data.Config.Schedules.Any(s => s.Enabled));
        }

        private static void Fill(ListView list, IEnumerable<ListViewItem> items, string? focus)
        {
            if (focus == null && Selected(list) >= 0) focus = list.SelectedItems[0].Text;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                list.Items.AddRange(items.ToArray());
            }
            finally { list.EndUpdate(); }
            if (list.Items.Count == 0) return;
            var row = list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Text == focus) ?? list.Items[0];
            row.Selected = row.Focused = true;
            row.EnsureVisible();
        }

        private bool Confirm(string message) => AppMessageBox.Show(this, message, "Automation", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private void UpdateConfig(Action<AutomationConfig> edit, string? focus = null)
        {
            var displayed = _snapshot!.Config;
            Reload(() => AutomationStore.Update(current =>
            {
                AutomationEditor.RequireCurrent(displayed, current);
                edit(current);
            }), focus);
        }

        private void Edit(bool schedule, int index)
        {
            if (_busy || _snapshot == null) return;
            try
            {
                var id = _testAdapter.SelectedIndex >= 0 ? _snapshot.Adapters[_testAdapter.SelectedIndex].Id : _preferredId;
                using var editor = new AutomationEntryDialog(_snapshot.Config, schedule, index, _snapshot.Adapters, id);
                if (editor.ShowDialog(this) != DialogResult.OK) return;
                var rule = editor.Rule;
                var entry = editor.Schedule;
                if ((entry?.Enabled ?? rule!.Enabled) && !_snapshot.Pause.IsPaused &&
                    _snapshot.Tasks.TryGetValue(AgentTasks.ResidentName, out var task) && task.Running &&
                    !Confirm("Save this enabled entry? The running agent may restart matching connections immediately.")) return;
                if (entry != null) UpdateConfig(c => AutomationEditor.SaveSchedule(c, index, entry), entry.Name);
                else UpdateConfig(c => AutomationEditor.SaveRule(c, index, rule!), rule!.Name);
            }
            catch (Exception ex) { ReportError(ex); }
        }

        private void Toggle(bool schedule, ItemCheckEventArgs e)
        {
            if (_busy || _snapshot == null) return;
            var index = e.Index;
            if (index < 0 || index >= (schedule ? _snapshot.Config.Schedules.Count : _snapshot.Config.Rules.Count)) return;
            var enabled = e.NewValue == CheckState.Checked;
            // A hidden page may create its native list lazily and replay the saved checks.
            if (enabled == (schedule ? _snapshot.Config.Schedules[index].Enabled : _snapshot.Config.Rules[index].Enabled)) return;
            // Leave the original check visible until the change has been saved and read back.
            e.NewValue = e.CurrentValue;
            var snapshot = _snapshot;
            var name = schedule ? snapshot.Config.Schedules[index].Name : snapshot.Config.Rules[index].Name;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || _busy || _snapshot != snapshot) return;
                if (enabled && !Confirm($"Enable '{name}'? The agent may restart matching connections.")) return;
                UpdateConfig(c =>
                {
                    if (schedule) c.Schedules[index].Enabled = enabled;
                    else c.Rules[index].Enabled = enabled;
                }, name);
            }));
        }

        private void Remove(bool schedule, int index)
        {
            if (_busy || index < 0 || _snapshot == null) return;
            var config = _snapshot.Config;
            var name = schedule ? config.Schedules[index].Name : config.Rules[index].Name;
            if (!Confirm($"Remove '{name}'? The adapter will keep its current address.")) return;
            UpdateConfig(c =>
            {
                if (schedule) c.Schedules.RemoveAt(index);
                else c.Rules.RemoveAt(index);
            });
        }

        private async void Preview()
        {
            if (_busy || _snapshot == null || _testAdapter.SelectedIndex < 0) return;
            var adapter = _snapshot.Adapters[_testAdapter.SelectedIndex];
            _test.Enabled = false;
            try
            {
                var result = await Task.Run(() => AutomationEditor.Preview(adapter.Id));
                if (!IsDisposed) AppMessageBox.Show(this, result, "Rule preview", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { if (!IsDisposed) ReportError(ex); }
            finally { if (!IsDisposed) _test.Enabled = _testAdapter.Items.Count > 0; }
        }

        private void RunSchedule()
        {
            var index = Selected(_schedules);
            if (_busy || _snapshot == null || index < 0 || _snapshot.Pause.IsPaused) return;
            var displayed = _snapshot.Config;
            var schedule = displayed.Schedules[index];
            var target = AutomationEditor.AdapterName(schedule.Adapter, schedule.AdapterLabel);
            if (!Confirm($"Run '{schedule.Name}' once now for {target}?\r\n\r\n" +
                "This can change the address and restart each matching connection. The next interval starts from this run.")) return;
            Reload(() =>
            {
                AutomationEditor.RequireCurrent(displayed, AutomationStore.Load());
                var report = new AgentRunner(new WindowsAgentHost()).RunScheduleNow(schedule.Name);
                var result = report.Messages.Count == 0 ? "No adapters were changed." : string.Join("\r\n", report.Messages);
                Invoke(new Action(() => AppMessageBox.Show(this, result, "Schedule result", MessageBoxButtons.OK,
                    report.Failures > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information)));
            });
        }

        private void AgentAction(string command)
        {
            var prompt = command switch
            {
                "install" => "Install and start OpenMAC automation?\r\n\r\nThis creates two Windows tasks that run as SYSTEM at startup and sign-in. Enabled rules and schedules may restart connections.",
                "remove" => "Stop automation and remove both Windows tasks? Your saved rules, schedules and private address key will be kept.",
                "start" => "Start the agent now? Enabled rules and schedules may restart connections.",
                _ => "Stop the running agent? It can start again when Windows restarts. Sign-in schedules remain active. Use Pause to suspend both tasks."
            };
            if (!Confirm(prompt)) return;
            Reload(() =>
            {
                switch (command)
                {
                    case "install": AutomationEditor.InstallAgent(); break;
                    case "remove": AgentTasks.Uninstall(); break;
                    case "start": AgentTasks.StartResident(); break;
                    case "stop": AgentTasks.StopResident(); break;
                }
            });
        }

        private void ConfigurePause()
        {
            MenuItem Option(string text, PauseMode mode) => new MenuItem(text, (_, _) =>
            {
                if (_busy) return;
                if (mode == PauseMode.None && !Confirm("Resume rules and schedules? The agent may restart matching connections.")) return;
                Reload(() => AutomationPause.Set(mode));
            }) { Tag = mode };
            var menu = new ThemedContextMenu(new[]
            {
                Option("Pause for &1 hour", PauseMode.OneHour),
                Option("Pause until Windows &restarts", PauseMode.UntilRestart),
                Option("Pause until I re&sume", PauseMode.UntilResumed),
                new MenuItem("-"),
                Option("Res&ume now", PauseMode.None)
            });
            menu.Popup += (_, _) =>
            {
                foreach (MenuItem option in menu.MenuItems)
                {
                    if (option.Tag is not PauseMode mode) continue;
                    option.Checked = mode != PauseMode.None && mode == _snapshot?.Pause.Mode;
                    option.Enabled = mode != PauseMode.None || _snapshot?.Pause.IsPaused == true;
                }
            };
            _pause.ContextMenu = menu;
            _pause.Click += (_, _) => menu.Show(_pause, new Point(0, _pause.Height));
            _pause.Disposed += (_, _) => menu.Dispose();
        }
    }
}
