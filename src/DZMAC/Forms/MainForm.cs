using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BrightIdeasSoftware;
using BrightIdeasSoftware.Implementation;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;
using Dzmac.Core.Reporting;
using Dzmac.DTO;
using Dzmac.Properties;

namespace Dzmac.Forms
{
    internal partial class MainForm : Form
    {
        private const string zeroMacValue = "00-00-00-00-00-00";
        private const int performanceRefreshMs = 1000;
        private const int vendorComboBatchSize = 200;
        private const int vendorComboLoadAheadThreshold = 20;
        private readonly ToolTip _connectionDetailsTooltip;
        private readonly VendorList _vm;
        private readonly AdapterAdminService _adminService;
        private readonly TextNetworkReportBuilder _networkReportBuilder;
        private readonly OpenMacReleaseCheck _releaseCheck;
        private static readonly TrafficHistory EmptyTraffic = new TrafficHistory();
        private readonly Dictionary<string, TrafficHistory> _trafficHistories = new Dictionary<string, TrafficHistory>(StringComparer.OrdinalIgnoreCase);
        private TrafficHistory _visibleTraffic = EmptyTraffic;
        private readonly System.Windows.Forms.Timer _loadingProgressTimer;
        private readonly System.Windows.Forms.Timer _performanceTimer;
        private readonly double[] _receivedPaintBuffer = new double[TrafficHistory.Capacity];
        private readonly double[] _sentPaintBuffer = new double[TrafficHistory.Capacity];
        private bool _isRefreshing;
        private bool _isVendorListLoading;
        private bool _isVendorListReady;
        private bool _isVendorComboLoading;
        private bool _isAppendingVendorBatch;
        private bool _isStartupInitialized;
        private bool _changingAdapterState;
        private bool _changingMac;
        private bool _macBoxesEdited;
        private bool _presetFileDirty;
        private bool _clearingMacBoxes;
        private CancellationTokenSource? _refreshCancellation;
        private CancellationTokenSource? _vendorRefreshCancellation;
        private NetworkConnection? _selected;
        private List<Vendor>? _vendorComboItems;
        private int _vendorComboLoadedCount;
        private TpfFile _presetFile = new TpfFile();
        private List<TpfPreset> _presets => _presetFile.Presets;
        private string? _currentPresetFilePath;
        private readonly ToolStripMenuItem _dhcpv6Menu;
        private readonly ToolStripMenuItem _dhcpv6EnabledItem;
        private readonly ToolStripMenuItem _dhcpv6ReleaseItem;
        private readonly ToolStripMenuItem _dhcpv6RenewItem;
        private bool _changingIpSettings;
        private bool _applyingPreset;
        private SplashForm? _splash;

        /// <summary>The splash shown by Program before the main window was built, if any.</summary>
        internal static SplashForm? StartupSplash { get; set; }
        private bool _revealed;
        private Exception? _pendingStartupError;
        public MainForm(string? startupPresetPath = null) : this(startupPresetPath, TmacSettings.LocalPath)
        {
        }

        internal MainForm(string? startupPresetPath, string preferencesPath)
        {
            _preferencesPath = preferencesPath;
            _preferences = LoadPreferences(preferencesPath);
            _releaseCheck = new OpenMacReleaseCheck(preferencesPath + ".release-cache.json");
            _vm = new VendorList();
            _adminService = new AdapterAdminService();
            _networkReportBuilder = new TextNetworkReportBuilder();
            _connectionDetailsTooltip = new ToolTip();
            InitializeComponent();
            Text = AppIdentity.MainWindowTitle;
            Icon = AppIconProvider.GetIcon();
            HandleCreated += (_, _) => BeginInvoke(new Action(() => AppIconProvider.ApplyLargeIcon(this)));
            Shown += (_, _) => AppIconProvider.ApplyLargeIcon(this);
            ConfigureNotificationArea();
            _presetOpenTimer = new System.Windows.Forms.Timer(components) { Interval = 100 };
            _presetOpenTimer.Tick += PresetOpenTimer_Tick;
            ConfigureV1Surface();
            ConfigureTmacMenus();
            ConfigurePresetsFrame();
            // TMAC's Action menu: DHCPv&6 > DHCPv6 &Enabled, &Release IP, Re&new IP (A8:78129-78150).
            _dhcpv6EnabledItem = new ToolStripMenuItem("DHCPv6 &Enabled", null, async (_, _) => await ToggleDhcpv6Async());
            _dhcpv6ReleaseItem = new ToolStripMenuItem("&Release IP", null, (_, _) => ChangeDhcpv6Lease(renew: false));
            _dhcpv6RenewItem = new ToolStripMenuItem("Re&new IP", null, (_, _) => ChangeDhcpv6Lease(renew: true));
            _dhcpv6Menu = new ToolStripMenuItem("DHCPv&6", null, _dhcpv6EnabledItem, _dhcpv6ReleaseItem, _dhcpv6RenewItem) { Enabled = false };
            ActionMenu!.DropDownItems.Insert(ActionMenu.DropDownItems.IndexOf(Dhcp4Item!) + 1, _dhcpv6Menu);
            ConfigureIpContextMenus();
            ConfigureUpdatePreference();
            ConfigureOptionsMenu();
            // TMAC shows frmSplash while the first adapter list loads; the main window has no loading panel.
            _loadingPanel!.Visible = false;
            _loadingProgressTimer = new System.Windows.Forms.Timer { Interval = 60 };
            _loadingProgressTimer.Tick += LoadingProgressTimer_Tick;
            _performanceTimer = new System.Windows.Forms.Timer { Interval = performanceRefreshMs };
            _performanceTimer.Tick += PerformanceTimer_Tick;

            InfoTabs!.SelectedIndexChanged += InfoTabs_SelectedIndexChanged;
            Shown += MainForm_ShownAsync;
            ConnectionsGrid!.CheckBoxes = true;
            ConnectionsGrid.BooleanCheckStateGetter = row => ((NetworkConnection)row).DisplayChecked;
            ConnectionsGrid.BooleanCheckStatePutter = OnAdapterChecked;
            ConnectionsGrid.GridLines = true;
            ConnectionsGrid.UseAlternatingBackColors = !SystemInformation.HighContrast;
            ConnectionsGrid.AlternateRowBackColor = SystemColors.Window.GetBrightness() < 0.5f ? Color.FromArgb(28, 28, 28) : Color.FromArgb(240, 240, 240);
            ConnectionsGrid.EmptyListMsg = string.Empty;
            VendorComboBox!.Enabled = false;
            VendorComboBox.DisplayMember = nameof(Vendor.ComboText);
            VendorComboBox.DropDown += VendorComboBox_DropDown;
            VendorComboBox.SelectionChangeCommitted += VendorComboBox_SelectionChangeCommitted;
            VendorComboBox.SelectedIndexChanged += VendorComboBox_SelectedIndexChanged;
            VendorComboBox.MouseWheel += VendorComboBox_MouseWheel;
            VendorComboBox.KeyDown += VendorComboBox_KeyDown;
            // TMAC's defaults: persistent and auto-restart checked, "Use '02'" clear (VM: tmac-v1-startup-state.png).
            PersistentAddressCheckBox!.Checked = true;
            AutoStartCheckBox!.Checked = true;
            ZeroTwoCheckBox!.Checked = false;
            // TMAC enables Change Now! on any edit of the boxes (even one digit) and clears them after a change.
            macTextBox!.TextChanged += (_, _) =>
            {
                if (!_clearingMacBoxes)
                {
                    _macBoxesEdited = true;
                }

                UpdateSelectionState();
            };
            _currentPresetFilePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Default.tpf");
            _presetListBox!.SelectionMode = SelectionMode.MultiExtended;
            _presetListBox.SelectedIndexChanged += (_, __) => BindSelectedPresetDetails();
            _presetListBox.DoubleClick += PresetEditButton_Click;
            _presetListBox.KeyDown += PresetListBox_KeyDown;
            _presetNewButton!.Click += PresetNewButton_Click;
            _presetEditButton!.Click += PresetEditButton_Click;
            _presetDeleteButton!.Click += PresetDeleteButton_Click;
            _presetApplyButton!.Click += PresetApplyButton_Click;
            ConfigureReferencePalette();
            if (!string.IsNullOrWhiteSpace(startupPresetPath) && System.IO.File.Exists(startupPresetPath)
                && LoadPresetFileIfExists(startupPresetPath, mustExist: true))
            {
                InfoTabs.SelectedTab = PresetsPage;
            }
            else
            {
                LoadPresetFileIfExists(_currentPresetFilePath);
                if (!string.IsNullOrWhiteSpace(startupPresetPath))
                {
                    // TMAC's -o with a path its tokenizer cut at a hyphen: E(9) over the main window (5.5).
                    _pendingStartupError = new AppException($"The preset file was not found: {startupPresetPath}");
                }
            }
            BindPreferences();
            UpdateSelectionState();
            InitializeDesktopTheme();
        }

        internal List<NetworkConnection>? NetworkConnections { get; set; }

        #region EventHandlers

        private void AboutItem_Click(object sender, EventArgs e)
        {
            using var about = new AboutBox();
            about.ShowDialog(this);
        }

        // File > Associate With Preset Files (mnuFileAssociationForced) associates without asking first.
        private void AssociateItem_Click(object sender, EventArgs e) => AssociatePresetFiles();

        private void OfferPresetAssociation()
        {
            if (MessageBox.Show(this, $"Preset files (.tpf) are not associated with {AppIdentity.AppTitle}. Associate them now so a double-click opens them here?", AppIdentity.AppTitle,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                AssociatePresetFiles();
            }
        }

        private void AssociatePresetFiles()
        {
            try
            {
                TpfFileAssociationService.AssociateWithCurrentUser(Application.ExecutablePath);
                var message = TpfFileAssociationService.IsAssociatedWith(Application.ExecutablePath)
                    ? $"Preset files (.tpf) were associated with {AppIdentity.AppTitle}."
                    : $"{AppIdentity.AppTitle} is registered for .tpf files. Select {AppIdentity.AppTitle} in Windows Default apps to make it the handler.";
                _ = MessageBox.Show(this, message, AppIdentity.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
        }

        private void AutoStartCheckBox_CheckedChanged(object sender, EventArgs e)
        {
        }

        private async void ChangeMacButton_Click(object sender, EventArgs e)
        {
            if (_selected is null || _selected.Adapter.InspectionOnly || _selected.Adapter.IsDisabledDevice)
            {
                return;
            }

            var selected = _selected;
            var composed = TmacMacChange.ComposeAddress(macTextBox!.Text).Replace("-", string.Empty);
            if (!MacAddress.IsValidMac(composed))
            {
                _ = MessageBox.Show(this, Resources.MacAddressInvalid, TmacMacChange.ChangeFailedTitle, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return;
            }

            if (SupportInfo.HotspotWarning() is string warning && MessageBox.Show(this, warning + " Continue?",
                "Mobile Hotspot", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var protect = _protectConnection.Checked;
            var target = new MacAddress(composed);
            var autoRestart = AutoStartCheckBox!.Checked;
            var persistent = PersistentAddressCheckBox!.Checked;
            var allowPrefixRetry = ZeroTwoCheckBox!.Checked;
            var options = new MacChangeOptions { Restart = autoRestart, Persistent = persistent, AllowPrefixRetry = allowPrefixRetry, Source = "gui" };
            await RunMacOperationAsync(selected, TmacMacChange.ChangingCell, () =>
            {
                var result = ConnectionRecovery.Apply(selected.Adapter, target, options, protect ? 30 : 0, ConfirmChange);
                return result.Success
                    ? MacOperationOutcome.Succeeded(result.Note is null
                        ? TmacMacChange.ChangeSuccessText
                        : TmacMacChange.ChangeSuccessText + Environment.NewLine + Environment.NewLine + result.Note)
                    : MacOperationOutcome.Failed(result.Message);
            }, TmacMacChange.ChangedCell, TmacMacChange.ChangeFailedCell, TmacMacChange.ChangeSuccessTitle, TmacMacChange.ChangeFailedTitle);
        }

        /// <summary>The result of Change Now! or Restore Original as the user sees it.</summary>
        private readonly struct MacOperationOutcome
        {
            private MacOperationOutcome(bool success, string message, MessageBoxIcon icon)
            {
                Success = success;
                Message = message;
                Icon = icon;
            }

            public bool Success { get; }
            public string Message { get; }
            public MessageBoxIcon Icon { get; }

            public static MacOperationOutcome Succeeded(string message) => new MacOperationOutcome(true, message, MessageBoxIcon.Information);
            public static MacOperationOutcome Warning(string message) => new MacOperationOutcome(false, message, MessageBoxIcon.Warning);
            public static MacOperationOutcome Failed(string message) => new MacOperationOutcome(false, message, MessageBoxIcon.Exclamation);
        }

        /// <summary>
        ///     Change Now! and Restore Original: the row's Link Status shows the progress text, the MAC field and vendor are
        ///     cleared, the list is refreshed, and the result box appears after the connection is back.
        /// </summary>
        private async Task RunMacOperationAsync(NetworkConnection selected, string startCell, Func<MacOperationOutcome> operation,
            string successCell, string failureCell, string successTitle, string failureTitle)
        {
            _changingMac = true;
            UseWaitCursor = true;
            SetLinkStatusCell(selected, startCell);
            UpdateSelectionState();
            var refreshed = false;
            var wasUp = IsLinkUp(selected.ConfigId);
            try
            {
                var outcome = await Task.Run(operation);
                _clearingMacBoxes = true;
                try
                {
                    macTextBox!.Text = string.Empty;
                }
                finally
                {
                    _clearingMacBoxes = false;
                }

                _macBoxesEdited = false;
                VendorComboBox!.SelectedItem = null;
                VendorComboBox.Text = string.Empty;
                SetLinkStatusCell(selected, outcome.Success ? successCell : failureCell);
                _changingMac = false;
                refreshed = true;
                await WaitForLinkAsync(selected.ConfigId, wasUp);
                await RefreshConnectionsBackground();
                UseWaitCursor = false;
                _notificationArea.Notify(outcome.Message);
                _ = MessageBox.Show(this, outcome.Message, outcome.Success ? successTitle : failureTitle, MessageBoxButtons.OK, outcome.Icon);
            }
            catch (Exception ex)
            {
                UseWaitCursor = false;
                AppError.Show(ex, this);
            }
            finally
            {
                UseWaitCursor = false;
                _changingMac = false;
                UpdateSelectionState();
                if (!refreshed)
                {
                    _ = RefreshConnectionsBackground();
                }
            }
        }

        private static bool IsLinkUp(string interfaceId)
        {
            try
            {
                return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .Any(n => string.Equals(n.Id, interfaceId, StringComparison.OrdinalIgnoreCase) && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up);
            }
            catch (System.Net.NetworkInformation.NetworkInformationException)
            {
                return false;
            }
        }

        /// <summary>Waits, at most 15 s, for a connection that was up to report Up with a non-zero speed again.</summary>
        private static async Task WaitForLinkAsync(string interfaceId, bool wasUp)
        {
            if (!wasUp)
            {
                return;
            }

            var wait = Stopwatch.StartNew();
            while (wait.Elapsed < TimeSpan.FromSeconds(15))
            {
                try
                {
                    if (System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n => string.Equals(n.Id, interfaceId, StringComparison.OrdinalIgnoreCase)
                            && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.Speed > 0))
                    {
                        return;
                    }
                }
                catch (System.Net.NetworkInformation.NetworkInformationException)
                {
                    return;
                }

                await Task.Delay(250);
            }
        }

        private void SetLinkStatusCell(NetworkConnection connection, string text)
        {
            connection.LinkStatusOverride = text;
            ConnectionsGrid?.RefreshObject(connection);
        }

        private async void CheckUpdateItem_Click(object sender, EventArgs e) => await CheckForUpdateAsync(manual: true);

        private async Task CheckForUpdateAsync(bool manual)
        {
            if (!CheckUpdateItem!.Enabled || IsDisposed)
            {
                return;
            }

            CheckUpdateItem.Enabled = false;
            UseWaitCursor = manual;
            var caption = Text;
            if (manual)
            {
                Text = "Checking for software updates, please wait...";
            }

            var installed = OpenMacReleaseCheck.InstalledVersion;
            try
            {
                var feed = OpenMacProject.LatestReleaseApi(OpenMacProject.Repository);
                var result = await _releaseCheck.CheckAsync(feed, installed, revalidate: !manual);
                if (IsDisposed || (!manual && !_preferences.AutomaticUpdatesEnabled))
                {
                    return;
                }

                SaveUpdateCheck(DateTime.Now);
                UseWaitCursor = false;
                if (result.Update is { } update)
                {
                    await OfferUpdateAsync(update.Version, update.Page, update.Setup);
                }
                else if (manual)
                {
                    var message = result.ReleaseAvailable
                        ? $"No new update is currently available for {AppIdentity.AppTitle}. Version {installed} is the latest."
                        : $"No {AppIdentity.AppTitle} release is available from the update feed. Check the releases page or try again later.";
                    MessageBox.Show(this, message, "No Update Available - Automatic Updates", MessageBoxButtons.OK,
                        result.ReleaseAvailable ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || ex is System.IO.InvalidDataException
                || ex is OperationCanceledException)
            {
                if (manual && !IsDisposed)
                {
                    UseWaitCursor = false;
                    var message = ex is System.IO.InvalidDataException
                        ? ex.Message
                        : $"{AppIdentity.AppTitle} couldn't check for updates. Check your internet connection and try again.";
                    MessageBox.Show(this, message, "Error - Automatic Updates", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    UseWaitCursor = false;
                    CheckUpdateItem.Enabled = true;
                    Text = caption;
                }
            }
        }

        /// <summary>
        ///     Offers a newer release: Yes downloads the setup, checks it against the SHA-256 published with the release and
        ///     runs it; No opens the release page. A setup that does not match is never run.
        /// </summary>
        private async Task OfferUpdateAsync(Version version, Uri page, Uri? setup)
        {
            const string title = "New Update Available - Automatic Updates";
            if (setup is null)
            {
                if (MessageBox.Show(this, $"{AppIdentity.AppTitle} {version} is available. Open the release page?", title,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) == DialogResult.Yes)
                {
                    VisitUrl(page.AbsoluteUri);
                }

                return;
            }

            var answer = MessageBox.Show(this,
                $"{AppIdentity.AppTitle} {version} is available.\r\n\r\nYes: download it, check it against the SHA-256 published with the release, and install it.\r\nNo: open the release page instead.",
                title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (answer == DialogResult.No)
            {
                VisitUrl(page.AbsoluteUri);
                return;
            }

            if (answer != DialogResult.Yes)
            {
                return;
            }

            var caption = Text;
            UseWaitCursor = true;
            try
            {
                var progress = new Progress<int>(percent => Text = $"Downloading {AppIdentity.AppTitle} {version}... {percent}%");
                var path = await OpenMacUpdater.DownloadVerifiedSetupAsync(setup, version, progress);
                Text = caption;
                UseWaitCursor = false;
                OpenMacUpdater.RunSetup(path);
                Close();
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || ex is System.IO.InvalidDataException
                || ex is OperationCanceledException || ex is System.IO.IOException || ex is System.ComponentModel.Win32Exception)
            {
                Text = caption;
                UseWaitCursor = false;
                if (MessageBox.Show(this, $"{AppError.Describe(ex)}\r\n\r\nOpen the release page to download it yourself?", "Error - Automatic Updates",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
                {
                    VisitUrl(page.AbsoluteUri);
                }
            }
        }

        private void CliParamsHelpItem_Click(object sender, EventArgs e) => new CommandLineParametersHelpForm().Show(this);

        private void ConnectionsGrid_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_isRefreshing)
            {
                return;
            }

            if (ConnectionsGrid?.SelectedItem is not null)
            {
                // The event is triggered twice:
                // First one is a reset event where index is 0xffffff (-1),
                // and the second is the actual value.
                if (ConnectionsGrid.SelectedItem.Index != -1)
                {
                    var row = ConnectionsGrid.SelectedItem.RowObject as NetworkConnection;
                    _selected = row;
                    BindSelection();
                }
            }
            else
            {
                _selected = null;
                BindSelection();
            }
        }

        private void DeleteItem_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var selected = _selected;
            // TMAC 6.0.7 in the VM refuses an active adapter straight away, before the warning and confirmation.
            if (selected.Enabled)
            {
                MessageBox.Show(this, "You cannot delete active network adapter. The network adapter must be disabled before proceeding.",
                    "Cannot Delete Network Adapter", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (MessageBox.Show(this, DeleteAdapterWarning, "WARNING! " + AppIdentity.AppTitle, MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Exclamation, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            {
                return;
            }

            if (MessageBox.Show(this, $"Are you sure to delete registry information associated with '{selected.Device}' network adapter?",
                    "Delete Network Adapter?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }

            var result = _adminService.DeleteAdapterFromRegistry(selected.Adapter);
            if (!result.IsSuccess)
            {
                AppError.Show(new AppException(result.Message), this);
            }

            _ = RefreshConnectionsBackground();
        }

        private const string DeleteAdapterWarning = "WARNING: This option would remove all information regarding the selected network adapter. "
            + "This must be used only in case you have removed the Network Interface Card or Wireless Card from the computer physically "
            + "and want to delete all the registry associated with it. Deleting registry information of an existing NIC would make it "
            + "non functional and would require you to reinstall its drivers manually for it to work again.\r\n\r\nAre you damn sure you want to proceed?";

        private void Dhcp4EnabledItem_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var enable = !DhcpEnabledItem!.Checked;
            var result = _adminService.SetDhcpEnabled(_selected.Adapter, enable);
            if (result.IsSuccess)
            {
                DhcpEnabledItem.Checked = enable;
            }
            else
            {
                AppError.Show(new AppException(result.Message), this);
            }

            _ = RefreshConnectionsBackground();
        }

        private void DhcpReleaseIpItem_Click(object sender, EventArgs e) => RunDhcpAction(ipv6: false, renew: false);

        private void DhcpRenewIpItem_Click(object sender, EventArgs e) => RunDhcpAction(ipv6: false, renew: true);

        private void ChangeDhcpv6Lease(bool renew) => RunDhcpAction(ipv6: true, renew);

        internal static (string Text, string Title) DhcpQuestion(bool ipv6, bool renew)
        {
            var family = ipv6 ? "DHCPv6" : "DHCPv4";
            var verb = renew ? "renew" : "release";
            return ($"Are you sure to {verb} {family} allocated IP address?\r\n\r\nWARNING: The software will freeze until the {family} {verb} IP operation succeeds or timeouts.",
                $"{family} {(renew ? "Renew" : "Release")} IP?");
        }

        /// <summary>TMAC asks first, then runs the lease operation on the UI thread (the window freezes) and shows no result.</summary>
        private void RunDhcpAction(bool ipv6, bool renew)
        {
            var selected = _selected;
            if (selected is null)
            {
                return;
            }

            var (text, title) = DhcpQuestion(ipv6, renew);
            if (MessageBox.Show(this, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            Cursor = Cursors.WaitCursor;
            try
            {
                if (ipv6)
                {
                    // Blocks the UI thread like TMAC's "ipconfig /release6" / "/renew6" call.
                    Task.Run(() => Ipv6PresetPlan.ChangeDhcpLeaseAsync(selected.ConfigId, renew)).GetAwaiter().GetResult();
                }
                else
                {
                    var result = renew ? _adminService.RenewDhcpLease(selected.Adapter) : _adminService.ReleaseDhcpLease(selected.Adapter);
                    if (!result.IsSuccess)
                    {
                        throw new AppException(result.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
            finally
            {
                Cursor = Cursors.Default;
                _ = RefreshConnectionsBackground();
            }
        }

        private void ExitItem_Click(object sender, EventArgs e) => Close();

        private void ConfigureNotificationArea()
        {
            components ??= new System.ComponentModel.Container();
            var trayCommands = new ToolStripItem[]
            {
                new ToolStripSeparator(),
                new ToolStripMenuItem("Change &history...", null, (_, _) => ShowHistory()),
                new ToolStripMenuItem("&Restore all...", null, async (_, _) => await RestoreAllAsync()),
                new ToolStripMenuItem("Copy &support info", null, (_, _) => CopySupport()),
                new ToolStripSeparator(),
                new ToolStripMenuItem("Check For Software &Updates", null, CheckUpdateItem_Click),
                new ToolStripSeparator(),
                new ToolStripMenuItem("OpenMAC &Releases", null, BlogItem_Click),
                new ToolStripMenuItem("OpenMAC &Website", null, WebsiteItem_Click),
                new ToolStripMenuItem("Report An &Issue", null, (_, _) => VisitUrl(AppIdentity.IssuesUrl)),
                new ToolStripSeparator(),
                new ToolStripMenuItem("&Help Topics", null, HelpTopicsItem_Click),
                new ToolStripMenuItem("&About OpenMAC", null, AboutItem_Click),
                new ToolStripSeparator(),
            };
            _notificationArea = new NotificationArea(this, _preferences.ShowTrayIcon, _preferences.AnimateTrayIcon, trayCommands);
            components.Add(_notificationArea);
            ConfigureAutomationTray();

            _showTrayIconItem = new ToolStripMenuItem("System Tray &Icon")
            {
                CheckOnClick = true
            };
            _showTrayIconItem.CheckedChanged += (_, _) =>
            {
                SavePreferencesFromMenu();
                _notificationArea.SetShowIcon(_showTrayIconItem.Checked);
            };

            _animateTrayIconItem = new ToolStripMenuItem("System Tray &Animation")
            {
                CheckOnClick = true
            };
            _animateTrayIconItem.CheckedChanged += (_, _) =>
            {
                SavePreferencesFromMenu();
                _notificationArea.SetAnimateIcon(_animateTrayIconItem.Checked);
            };
        }

        private void ConfigureUpdatePreference()
        {
            _automaticUpdateTimer = new System.Windows.Forms.Timer(components) { Interval = 10_000 };
            _automaticUpdateTimer.Tick += AutomaticUpdateTimer_Tick;
            _automaticUpdatesItem = new ToolStripMenuItem("Automatic &Updates Enabled")
            {
                CheckOnClick = true,
            };
            _automaticUpdatesItem.CheckedChanged += (_, _) =>
            {
                if (!_bindingPreferences)
                {
                    SavePreferencesFromMenu();
                    ResetAutomaticUpdateTimer();
                }
            };
        }

        private void EditWindowsProxy(TpfProxySettings? preset = null)
        {
            try
            {
                using var dialog = new WindowsProxyDialog(WindowsProxySettings.Read(), WindowsProxySettings.IsManaged(), preset);
                dialog.ShowDialog(this);
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
        }

        private void ExportPresetItem_Click(object sender, EventArgs e)
        {
            using var picker = new PresetSelectionDialog("Export Presets", _presets);
            if (picker.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var exportPath = TmacFileDialog.Save(this, "Export Selected Presets As", "Preset File (*.tpf)|*.tpf", "tpf");
            if (exportPath is null)
            {
                return;
            }

            var exportFile = new TpfFile();
            foreach (var selectedIndex in picker.SelectedIndices)
            {
                exportFile.Presets.Add(ClonePreset(_presets[selectedIndex]));
            }

            try
            {
                TmacPresetRules.ThrowIfTmacCannotSave(exportFile);
                TpfSerializer.Save(exportPath, exportFile);
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
        }

        private void ExportReportItem_Click(object sender, EventArgs e)
        {
            var reportPath = TmacFileDialog.Save(this, "Save Text Report As", "Text File (*.txt)|*.txt", "txt");
            if (reportPath is null)
            {
                return;
            }

            try
            {
                var report = BuildTextReport();
                TextNetworkReportBuilder.WriteFile(reportPath, report);
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
                return;
            }

            if (string.Equals(System.IO.Path.GetExtension(reportPath), ".txt", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var viewer = Process.Start(new ProcessStartInfo(reportPath) { UseShellExecute = true, Verb = "open" });
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }
        }

        private void BlogItem_Click(object sender, EventArgs e) => VisitUrl(AppIdentity.ReleasesUrl);

        private void WebsiteItem_Click(object sender, EventArgs e) => VisitUrl(AppIdentity.RepositoryUrl);

        // TMAC opens help.html from App.Path; there is no online fallback.
        private void HelpTopicsItem_Click(object sender, EventArgs e)
            => VisitUrl(System.IO.Path.Combine(AppContext.BaseDirectory, "help.html"));

        private void ImportPresetItem_Click(object sender, EventArgs e)
        {
            var importPath = TmacFileDialog.Open(this, "Import Presets From File",
                "Preset Files (*.tpf;*.cpf)|*.tpf;*.cpf|Preset File (*.tpf)|*.tpf|Configuration Preset File (*.cpf)|*.cpf", "tpf");
            if (importPath is null)
            {
                return;
            }

            TpfFile imported;
            try
            {
                imported = TmacPresetRules.LoadForImport(importPath);
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
                return;
            }

            using var picker = new PresetSelectionDialog("Import Presets", imported.Presets);
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedIndices.Count == 0)
            {
                return;
            }

            // TMAC has no duplicate-name check: every selected preset is added.
            var firstImportedIndex = _presets.Count;
            foreach (var selectedIndex in picker.SelectedIndices)
            {
                _presets.Add(ClonePreset(imported.Presets[selectedIndex]));
            }

            _presetFileDirty = true;

            BindPresetList();
            _presetListBox!.SelectedIndex = firstImportedIndex;
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && (_changingIpSettings || _applyingPreset || _changingMac))
            {
                e.Cancel = true;
                return;
            }

            _refreshCancellation?.Cancel();
            _refreshCancellation?.Dispose();
            _vendorRefreshCancellation?.Cancel();
            _vendorRefreshCancellation?.Dispose();
            _performanceTimer.Stop();
            _performanceTimer.Dispose();
            _loadingProgressTimer?.Stop();
            _loadingProgressTimer?.Dispose();
            // Detach the bound rows while the native list handle is still alive.
            _isRefreshing = true;
            ConnectionsGrid!.SelectedIndexChanged -= ConnectionsGrid_SelectedIndexChanged;
            ConnectionsGrid.DataSource = null;
            ConnectionsGrid.ClearObjects();
            _selected = null;
            DisposeConnections(NetworkConnections);
            _connectionDetailsTooltip?.Dispose();
            _vm?.Dispose();
        }

        private void MainForm_LoadAsync(object sender, EventArgs e)
        {
        }

        private void MainForm_ShownAsync(object sender, EventArgs e)
        {
        }

        /// <summary>
        ///     TMAC shows frmSplash until the first adapter list is loaded and only then shows the main window. The first
        ///     request to show this form starts loading behind the splash instead.
        /// </summary>
        protected override void SetVisibleCore(bool value)
        {
            if (value && !_revealed)
            {
                if (!IsHandleCreated)
                {
                    CreateHandle();
                }

                if (_splash is null && !_isStartupInitialized)
                {
                    _splash = StartupSplash ?? new SplashForm();
                    StartupSplash = null;
                    if (!_splash.Visible)
                    {
                        _splash.Show();
                    }
                    _isStartupInitialized = true;
                    BeginInvoke(new Action(async () => await InitializeStartupAsync()));
                }

                base.SetVisibleCore(false);
                return;
            }

            base.SetVisibleCore(value);
        }

        private void RevealMainWindow()
        {
            if (_revealed || IsDisposed)
            {
                return;
            }

            _revealed = true;
            Show();
            _splash?.Close();
            _splash?.Dispose();
            _splash = null;
            Activate();
        }

        private async Task InitializeStartupAsync()
        {
            try
            {
                // Like TMAC's main window, record missing original addresses before the connections are shown.
                _ = await Task.Run(() => NetworkAdapterFactory.RecordMissingOriginalAddresses());
                var vendorLoad = LoadVendorsInBackground();
                await RefreshConnectionsBackground(clearListWhileLoading: true);
                await vendorLoad;
                await FillVendorListBeforeRevealAsync();
            }
            catch (Exception ex)
            {
                RevealMainWindow();
                AppError.Show(ex, this);
            }

            // TMAC asks for the missing vendor list while its splash is still up, before the main window appears (VM,
            // December 7).
            if (!_revealed && !VendorList.AnyDatabaseExists())
            {
                await OfferVendorListDownloadAsync();
            }

            RevealMainWindow();
            ResetAutomaticUpdateTimer();
            if (_pendingStartupError is { } startupError)
            {
                _pendingStartupError = null;
                AppError.Show(startupError, this);
            }

            if (ChangeHistory.TakeInterruptedChange() is { } interrupted)
            {
                MessageBox.Show(this,
                    $"OpenMAC or Windows stopped while {interrupted.Connection} was being changed ({interrupted.Action}, {interrupted.Time:g}).\r\n\r\n"
                    + "Check the connection's address on the Information tab. Use Restore Original if it is not the address you want.",
                    "Interrupted MAC Address Change", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            if (_preferences.CheckFileAssociation && !TpfFileAssociationService.IsAssociatedWith(Application.ExecutablePath))
            {
                OfferPresetAssociation();
            }
        }

        /// <summary>
        ///     TMAC fills its vendor list while the splash is still up, so its main window appears only after about 30 s in
        ///     the VM and responds at once. Fill it here, before the window is revealed, instead of in a visible, busy window.
        /// </summary>
        private async Task FillVendorListBeforeRevealAsync()
        {
            var wait = Stopwatch.StartNew();
            while (!IsDisposed && wait.Elapsed < TimeSpan.FromSeconds(120)
                   && (!_isVendorListReady || _isVendorComboLoading || _vendorComboItems is null))
            {
                if (_isVendorListReady && !_isVendorComboLoading && _vendorComboItems is null)
                {
                    _ = VendorComboBox!.Handle;
                    await EnsureVendorComboDataSourceAsync();
                    if (_vendorComboItems is null)
                    {
                        return;
                    }
                }
                else
                {
                    await Task.Delay(50);
                }
            }
        }

        // TMAC's startup prompt when oui.db is missing; note that it still names IEEE's old URL (VA 0x4443E5).
        private async Task OfferVendorListDownloadAsync()
        {
            const string text = "Vendors List file (oui.db) is missing. Do you want to download the file from IEEE.ORG now?\r\n\r\n"
                + "This will download OUI.TXT file (approx. 2-4 MB) from IEEE.ORG (http://standards.ieee.org/develop/regauth/oui/oui.txt).";
            if (MessageBox.Show(this, text, "Vendors List (OUI) File Missing. Download It?", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) == DialogResult.Yes)
            {
                await DownloadVendorListAsync();
            }
        }

        private void MainForm_Resize(object sender, EventArgs e) => SizeConnectionColumns();

        private void SizeConnectionColumns()
        {
            if (ConnectionsGrid is null)
            {
                return;
            }

            var scale = DeviceDpi / 96.0;
            foreach (OLVColumn column in ConnectionsGrid.Columns)
            {
                // TMAC's list (VM, December 7): 200, 63, 117, 133, 63 px; Changed centred, Link Status and Speed right-aligned.
                var (width, align) = column.AspectName switch
                {
                    nameof(NetworkConnection.ConnectionName) => (200, HorizontalAlignment.Left),
                    nameof(NetworkConnection.Changed) => (63, HorizontalAlignment.Center),
                    nameof(NetworkConnection.MacAddress) => (117, HorizontalAlignment.Left),
                    nameof(NetworkConnection.LinkStatus) => (133, HorizontalAlignment.Right),
                    nameof(NetworkConnection.Speed) => (63, HorizontalAlignment.Right),
                    _ => (column.Width, column.TextAlign),
                };
                column.Width = (int)Math.Round(width * scale);
                column.TextAlign = align;
                column.HeaderTextAlign = align;
            }
        }

        private void LoadingProgressTimer_Tick(object sender, EventArgs e)
        {
            if (_loadingProgressBar is null || IsDisposed)
            {
                return;
            }

            var nextValue = _loadingProgressBar.Value + 3;
            _loadingProgressBar.Value = nextValue > _loadingProgressBar.Maximum ? _loadingProgressBar.Minimum : nextValue;
        }

        private void NetworkConnectionsItem_Click(object sender, EventArgs e) => OpenNetworkConnections();

        private void SetConnectionDetailValue(Control? field, string? value)
        {
            if (field is null)
            {
                return;
            }
            // TMAC's detail boxes show an empty value as empty (the disabled connection's vendor line, VM December 6).
            var displayValue = value ?? string.Empty;
            field.Text = displayValue;
            _connectionDetailsTooltip.SetToolTip(field, displayValue);
        }

        private void InfoTabs_SelectedIndexChanged(object sender, EventArgs e) => ShowSelectedTraffic();

        private void OpenPresetItem_Click(object sender, EventArgs e)
        {
            // Native .tpf files open in the Presets tab; a legacy .cpf opens a read-only preview.
            var openPath = TmacFileDialog.Open(this, "Open Preset File",
                "Preset Files (*.tpf;*.cpf)|*.tpf;*.cpf|Preset File (*.tpf)|*.tpf|Configuration Preset File (*.cpf)|*.cpf", "tpf");
            if (openPath is null)
            {
                return;
            }

            if (string.Equals(System.IO.Path.GetExtension(openPath), ".cpf", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var preview = new LegacyCpfPreview(openPath, LegacyCpfReader.Load(openPath));
                    preview.ShowDialog(this);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(this, ex.Message, "Open Legacy Preset", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return;
            }

            LoadPresetFileIfExists(openPath, mustExist: true);
        }

        // TMAC: a non-persistent change only takes effect through a restart, so clearing "persistent" forces auto-restart on.
        private void PersistentAddressCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            var persistent = PersistentAddressCheckBox!.Checked;
            if (!persistent)
            {
                AutoStartCheckBox!.Checked = true;
            }

            AutoStartCheckBox!.Enabled = persistent;
        }

        /// <summary>
        ///     cmdRandomMAC (VA 0x475D39-0x475EB4): a random address under a random vendor OUI. With "Use '02'" the first octet
        ///     becomes a literal 02. The vendor shown is the one drawn, and Change Now! is enabled.
        /// </summary>
        private void RandomMacButton_Click(object sender, EventArgs e)
        {
            if (_selected is null || _selected.Adapter.InspectionOnly || _selected.Adapter.IsDisabledDevice)
            {
                return;
            }

            try
            {
                var randomVendor = _vm.GetRandom();
                var random = _selected.GetRandom(randomVendor.Oui).ToString();
                var address = new MacAddress(TmacMacChange.ApplyFirstOctet02(random, ZeroTwoCheckBox!.Checked));
                VendorComboBox!.SelectedItem = null;
                VendorComboBox.Text = randomVendor.ComboText;
                macTextBox!.Text = address.ToString(MacAddress.MacDelimiter.Colon);
                ChangeMacButton!.Enabled = true;
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
        }

        private async void RefreshItem_Click(object sender, EventArgs e) => await RefreshConnectionsBackground();

        private async void VendorComboBox_DropDown(object sender, EventArgs e) => await EnsureVendorComboDataSourceAsync();

        private void VendorComboBox_HandleCreated(object sender, EventArgs e)
        {
            VendorComboBox!.HandleCreated -= VendorComboBox_HandleCreated;
            BeginInvoke(new Action(() => _ = EnsureVendorComboDataSourceAsync()));
        }

        private void VendorComboBox_SelectionChangeCommitted(object sender, EventArgs e)
        {
            // TMAC: picking a vendor keeps the list and its selection and fills the boxes with that OUI and three random
            // octets, enabling Change Now! (VM, December 6: "[2C-30-33] NETGEAR" gave 2C-30-33-B7-D1-B2).
            if (VendorComboBox!.SelectedItem is not Vendor selectedVendor || _selected is null)
            {
                return;
            }

            try
            {
                var address = new MacAddress(_selected.GetRandom(selectedVendor.Oui).ToString());
                macTextBox!.Text = address.ToString(MacAddress.MacDelimiter.Colon);
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
        }

        private async void VendorComboBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.PageDown || e.KeyCode == Keys.End)
            {
                await TryLoadNextVendorBatchIfNeededAsync();
            }
        }

        private async void VendorComboBox_MouseWheel(object sender, MouseEventArgs e) => await TryLoadNextVendorBatchIfNeededAsync();

        private async void VendorComboBox_SelectedIndexChanged(object sender, EventArgs e) => await TryLoadNextVendorBatchIfNeededAsync();

        private async void RestoreMacButton_Click(object sender, EventArgs e)
        {
            if (_selected is null)
            {
                return;
            }

            var selected = _selected;
            var autoRestart = AutoStartCheckBox!.Checked;
            var options = new MacChangeOptions { Restart = autoRestart, Source = "gui" };
            await RunMacOperationAsync(selected, TmacMacChange.ChangingCell, () =>
            {
                // Reports what the connection actually uses, not what the registry write or restart call returned.
                var result = MacOperations.Restore(selected.Adapter, options, _adminService);
                return result.Code switch
                {
                    MacResultCodes.Ok => MacOperationOutcome.Succeeded(TmacMacChange.RestoreSuccessText),
                    MacResultCodes.StillChanged => MacOperationOutcome.Warning(result.Message),
                    _ when result.Success => MacOperationOutcome.Succeeded(TmacMacChange.RestoreSuccessText + Environment.NewLine + Environment.NewLine + result.Note),
                    _ => MacOperationOutcome.Failed(result.Message),
                };
            }, TmacMacChange.RestoredCell, TmacMacChange.RestoreFailedCell, TmacMacChange.RestoreSuccessTitle, TmacMacChange.RestoreFailedTitle);
        }

        private void SavePresetAsItem_Click(object sender, EventArgs e)
        {
            // TMAC's Save Preset As opens with an empty file name (VM, December 6).
            var savePath = TmacFileDialog.Save(this, "Save Preset As", "Preset File (*.tpf)|*.tpf", "tpf");
            if (savePath is null)
            {
                return;
            }

            SavePresetsToCurrentPath(savePath);
        }

        // TMAC's Save Preset writes nothing while the list is unchanged: in the VM, opening a preset file holding an IPv6
        // gateway and pressing Save left the file untouched without E(13), which Save Preset As then raised.
        private void SavePresetItem_Click(object sender, EventArgs e)
        {
            if (_presetFileDirty)
            {
                SavePresetsToCurrentPath();
            }
        }

        private void ShowSpeedInKBytesPerSecItem_CheckedChanged(object sender, EventArgs e) => SavePreferencesFromMenu();

        private async void ShowAllAdaptersItem_CheckedChanged(object sender, EventArgs e)
        {
            if (!_isStartupInitialized)
            {
                return;
            }

            SaveDesktopPreferences();
            await RefreshConnectionsBackground();
        }

        private async void ToggleAdapterEnabledItem_Click(object sender, EventArgs e)
        {
            if (ConnectionsGrid?.SelectedObject is not NetworkConnection selectedConnection)
            {
                return;
            }

            await ToggleAdapterEnabledAsync(selectedConnection);
        }

        private async void UpdateOuiItem_ClickAsync(object sender, EventArgs e)
        {
            const string text = "This will download OUI.TXT file (approx. 2-4 MB) from IEEE.ORG (http://standards-oui.ieee.org/oui/oui.txt).\r\n\r\n"
                + "Do you want to proceed with download & update?";
            if (MessageBox.Show(this, text, "Download OUI.TXT From IEEE.ORG?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                await DownloadVendorListAsync();
            }
        }

        /// <summary>NICVendor.OnlineUpdateDB with TMAC's result dialogs (VA 0x44C935-0x44CCDC).</summary>
        private async Task DownloadVendorListAsync()
        {
            // "Downloading OUI.TXT from IEEE.ORG, please wait..." (where TMAC shows it is undetermined, 13.3).
            UseWaitCursor = true;
            _vendorRefreshCancellation?.Cancel();
            _vendorRefreshCancellation?.Dispose();
            _vendorRefreshCancellation = new CancellationTokenSource();
            try
            {
                var changed = await _vm.RefreshAsync(_vendorRefreshCancellation.Token);
                UseWaitCursor = false;
                if (changed)
                {
                    MessageBox.Show(this, "Vendor List (OUI) data was downloaded and updated successfully from IEEE.ORG.",
                        "Vendor List (OUI) Data Updated Successfully", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    ResetVendorComboData();
                    _isVendorListReady = false;
                    await LoadVendorsInBackground();
                    await RefreshConnectionsBackground();
                }
                else
                {
                    MessageBox.Show(this, "You already have latest Vendor List (OUI) data. No update was necessary.",
                        "No Vendor List (OUI) Update Necessary", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                UseWaitCursor = false;
                MessageBox.Show(this, $"An error occurred while downloading the vendor list (OUI) data.\r\n\r\n{AppError.Describe(ex)}",
                    "Error - Downloading Vendor List (OUI)", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private void WikiLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            WikiLink!.LinkVisited = true;
            VisitUrl(AppIdentity.WhyUrl);
        }

        private void ZeroTwoCheckBox_CheckedChanged(object sender, EventArgs e)
        {
        }
        #endregion EventHandlers

        #region Private Methods

        private static void DisposeConnections(List<NetworkConnection>? connections)
        {
            if (connections is null)
            {
                return;
            }

            foreach (var networkConnection in connections)
            {
                networkConnection.Dispose();
            }
        }

        private static void DisposeConnections(List<NetworkConnection>? connections, ISet<NetworkConnection> excludedConnections)
        {
            if (connections is null)
            {
                return;
            }

            foreach (var networkConnection in connections)
            {
                if (excludedConnections is not null && excludedConnections.Contains(networkConnection))
                {
                    continue;
                }

                networkConnection.Dispose();
            }
        }

        /// <summary>
        ///     A placeholder method for events not implemented.
        /// </summary>
        private static void NotImplemented() => _ = MessageBox.Show(Resources.NotImplemented, Resources.Information_Title, MessageBoxButtons.OK, MessageBoxIcon.Information);

        private static void OpenNetworkConnections()
        {
            try
            {
                _ = Process.Start(new ProcessStartInfo
                {
                    FileName = "ncpa.cpl",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                _ = MessageBox.Show($"Unable to open Network Connections.{Environment.NewLine}{Environment.NewLine}{ex.Message}", Resources.NetworkConnections_Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void PopulateSingleValueRows(ListView? listView, IEnumerable<string> values, string fallback)
        {
            if (listView is null)
            {
                return;
            }

            listView.BeginUpdate();
            listView.Items.Clear();

            foreach (var value in values)
            {
                listView.Items.Add(new ListViewItem(value));
            }

            if (listView.Items.Count == 0 && fallback.Length != 0)
            {
                listView.Items.Add(new ListViewItem(fallback));
            }

            IpListViewLayout.FitColumns(listView);
            listView.EndUpdate();
        }

        private static void VisitUrl(string url)
        {
            try
            {
                _ = Process.Start(url);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is System.IO.FileNotFoundException)
            {
                Diagnostics.Warning("url_open_failed", ex.Message, ("url", url));
                MessageBox.Show($"Windows could not open {url}.", AppIdentity.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void BindIpAddressDetails()
        {
            if (Ipv4AddressListView is null)
            {
                return;
            }

            // TMAC leaves empty lists empty and puts the entry count in the first column header (U16:2362-2397).
            PopulateIpv4AddressRows(_selected?.Ipv4Addresses ?? Array.Empty<AdapterIpv4Address>());
            PopulateGatewayRows(Ipv4GatewayListView, _selected, ipv6: false);
            PopulateSingleValueRows(Ipv4DnsListView, _selected?.Ipv4DnsServers ?? Array.Empty<string>(), string.Empty);

            // TMAC's IPv6 lists (VM, December 6): addresses from the unicast table in full upper-case form with the zone
            // ("FE80:0000:0000:0000:B8C9:E431:2DE3:AB21%5" before the fec0 address), gateways upper-case ("FE80::2") and
            // DNS servers from the registry only, so Windows' default fec0:0:0:ffff::1-3 are not listed.
            PopulateIpv6AddressRows(_selected is null ? Array.Empty<AdapterIpv6Address>()
                : ReportNetworkSettings.ReadIpv6Addresses(_selected.ConfigId, _selected.Ipv6Addresses)
                    .Select(entry => new AdapterIpv6Address(TextNetworkReportBuilder.FormatIpv6Address(entry.Address), entry.PrefixLength)));
            PopulateGatewayRows(Ipv6GatewayListView, _selected, ipv6: true);
            PopulateSingleValueRows(Ipv6DnsListView, _selected is null ? Array.Empty<string>()
                : ReportNetworkSettings.ReadIpv6Dns(_selected.ConfigId,
                    _selected.Adapter.IsIPv6Enabled && ReportNetworkSettings.ReadDhcpv6(_selected.ConfigId)), string.Empty);

            Ipv4AddressColumnHeader!.Text = $"IP Address ({Ipv4AddressListView.Items.Count})";
            Ipv4GatewayColumnHeader!.Text = $"Gateway ({Ipv4GatewayListView!.Items.Count})";
            Ipv4DnsColumnHeader!.Text = $"DNS Server ({Ipv4DnsListView!.Items.Count})";
            Ipv6AddressColumnHeader!.Text = $"Unicast IP Address ({Ipv6AddressListView!.Items.Count})";
            Ipv6GatewayColumnHeader!.Text = $"Gateway/Next Hop ({Ipv6GatewayListView!.Items.Count})";
            Ipv6DnsColumnHeader!.Text = $"DNS Server ({Ipv6DnsListView!.Items.Count})";
            Ipv4AddressGroupBox!.Text = Ipv4Caption(_selected);
            Ipv6AddressGroupBox!.Text = Ipv6Caption(_selected);
        }

        internal static string Ipv4Caption(NetworkConnection? connection) => "Internet Protocol v4 " + (connection is null
            ? "[Not Selected]"
            : !connection.Adapter.IsIPv4Enabled ? "[Not Installed]"
            : connection.IsDhcpEnabled ? "[DHCPv4]" : "[Static IP]");

        internal static string Ipv6Caption(NetworkConnection? connection)
        {
            if (connection is null)
            {
                return "Internet Protocol v6 [Not Selected]";
            }

            if (!connection.Adapter.IsIPv6Enabled)
            {
                return "Internet Protocol v6 [Not Installed]";
            }

            return ReportNetworkSettings.ReadDhcpv6(connection.ConfigId)
                ? "Internet Protocol v6 [Stateless | DHCPv6]"
                : "Internet Protocol v6 [Stateless]";
        }

        private void BindSelection()
        {
            _ = ShowDriverVerdictAsync();
            var hasSelection = _selected is not null;
            if (!hasSelection)
            {
                SetConnectionDetailValue(ConnectionValueTextbox, null);
                SetConnectionDetailValue(DeviceValueTextbox, null);
                SetConnectionDetailValue(HardwareIdValueTextbox, null);
                SetConnectionDetailValue(ConfigIdValueTextbox, null);
                SetConnectionDetailValue(Ipv4ValueTextbox, null);
                SetConnectionDetailValue(Ipv6ValueTextbox, null);
                SetConnectionDetailValue(OriginalMacValueTextbox, null);
                SetConnectionDetailValue(OriginalMacVendorTextbox, null);
                SetConnectionDetailValue(ActiveMacValueTextbox, null);
                SetConnectionDetailValue(ActiveMacVendorTextbox, null);
                DhcpEnabledItem!.Checked = false;
                _dhcpv6EnabledItem.Checked = false;
                BindIpAddressDetails();
                ShowSelectedTraffic();
                UpdateSelectionState();
                return;
            }

            var selected = _selected!;
            SetConnectionDetailValue(ConnectionValueTextbox, selected.Name);
            SetConnectionDetailValue(DeviceValueTextbox, selected.Device);
            SetConnectionDetailValue(HardwareIdValueTextbox, ReportNetworkSettings.ReadHardwareId(selected.HardwareId));
            SetConnectionDetailValue(ConfigIdValueTextbox, selected.ConfigId.ToUpperInvariant());
            SetConnectionDetailValue(Ipv4ValueTextbox, selected.IPv4Status);
            SetConnectionDetailValue(Ipv6ValueTextbox, selected.IPv6Status);

            SetConnectionDetailValue(OriginalMacValueTextbox, selected.OriginalMac);
            SetConnectionDetailValue(OriginalMacVendorTextbox, selected.OriginalVendorDetails ?? "Unknown Vendor");
            SetConnectionDetailValue(ActiveMacValueTextbox, selected.DisplayMac);
            SetConnectionDetailValue(ActiveMacVendorTextbox, selected.ActiveVendorDetails ?? "Unknown Vendor");
            DhcpEnabledItem!.Checked = selected.IsDhcpEnabled;
            _dhcpv6EnabledItem.Checked = selected.Adapter.IsIPv6Enabled && ReportNetworkSettings.ReadDhcpv6(selected.ConfigId);
            BindIpAddressDetails();
            ShowSelectedTraffic();
            UpdateSelectionState();
        }

        // TMAC's main window has no status bar or status text (spec 1.10). The hidden MainStatusBar control is never shown.
        private void ConfigureTmacMenus()
        {
            MainStatusBar!.Visible = false;
            // TMAC's IP Address tab: the gateway lists carry a Metric column and only the protocol frames have captions.
            Ipv4GatewayListView!.Columns.Add("Metric", 25);
            Ipv6GatewayListView!.Columns.Add("Metric", 25);
            Ipv4GatewayGroupBox!.Text = Ipv4DnsGroupBox!.Text = Ipv6GatewayGroupBox!.Text = Ipv6DnsGroupBox!.Text = string.Empty;
            // Like TMAC, every Windows connection is listed in device order unless Show All Adapters is cleared.
            var options = DesktopPreferences.Read(_preferencesPath, Settings.Default.ShowAllAdapters);
            ShowAllAdaptersItem!.Checked = options.AllAdapters;
            _protectConnection.Checked = options.CheckConnection;
            DesktopTheme.PreferDark = options.DarkMode;
        }

        private void ConfigureV1Surface()
        {
            // Keep v1 UI surface aligned with implemented feature set.
            ExportReportItem!.Visible = true;
            toolStripSeparator1!.Visible = true;
            OpenPresetItem!.Visible = true;
            SavePresetItem!.Visible = true;
            SavePresetAsItem!.Visible = true;
            toolStripSeparator2!.Visible = true;
            ImportPresetItem!.Visible = true;
            ExportPresetItem!.Visible = true;
            AssociateItem!.Visible = true;
            toolStripSeparator7!.Visible = false;
            CliParamsHelpItem!.Visible = true;
            toolStripSeparator6!.Visible = true;
            CheckUpdateItem!.Visible = true;

            PersistentAddressCheckBox!.Visible = true;
        }

        private void PresetNewButton_Click(object sender, EventArgs e)
        {
            var draft = new TpfPreset
            {
                Name = string.Empty,
                MacMode = TpfMacMode.Excluded,
                CustomMac = string.Empty,
                Ipv4 = null
            };
            using var dialog = new PresetEditorDialog("Create New Preset", draft, startBlank: true);
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            // TMAC has no duplicate-name check.
            _presets.Add(dialog.Preset);
            _presetFileDirty = true;
            BindPresetList();
            _presetListBox!.SelectedIndex = _presets.Count - 1;
        }

        private void PresetEditButton_Click(object sender, EventArgs e)
        {
            var selectedIndex = _presetListBox!.SelectedIndex;
            var selected = GetSelectedPreset();
            if (selected is null)
            {
                return;
            }

            using var dialog = new PresetEditorDialog("Edit Preset", selected);
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            _presets[selectedIndex] = dialog.Preset;
            _presetFileDirty = true;
            BindPresetList();
            _presetListBox.SelectedIndex = selectedIndex;
        }

        private void PresetListBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                PresetDeleteButton_Click(sender, e);
            }
        }

        private void PresetDeleteButton_Click(object sender, EventArgs e)
        {
            var indices = _presetListBox!.SelectedIndices.Cast<int>().OrderByDescending(index => index).ToArray();
            if (indices.Length == 0)
            {
                return;
            }

            // VA 0x49BBBD-0x49BBF8: 0x24 Yes/No + Question.
            if (MessageBox.Show(this, "Are you sure to delete selected presets?", "Delete Selected Presets",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            foreach (var index in indices)
            {
                _presets.RemoveAt(index);
            }

            _presetFileDirty = true;

            BindPresetList();
        }

        private void UpdatePresetNetworkActions()
        {
            var preset = GetSelectedPreset();
            var canChange = CanEditLiveIp;
            // Disable Apply whenever a change would be ignored or overlap another operation.
            _presetApplyButton!.Enabled = preset is not null && canChange && !_changingMac;
            _dhcpv6Menu.Enabled = canChange;
            PresetsFrameCaption = TmacPresetMatcher.Caption(_currentPresetFilePath, _presets, _selected is null ? null
                : new TmacPresetMatcher.ConnectionState
                {
                    MacChanged = _selected.Changed == "Yes",
                    ActiveMac = _selected.ActiveMac,
                    DhcpEnabled = _selected.IsDhcpEnabled,
                    Ipv4Addresses = _selected.Ipv4Addresses.Select(address => address.Address).ToList(),
                    Ipv4Gateways = _selected.Ipv4Gateways,
                    Ipv4Dns = _selected.Ipv4DnsServers,
                });
        }

        private GroupBox? _presetsFrame;

        /// <summary>The Presets frame caption, "Network Connection Presets (file) [match]" (U16:2423-2424).</summary>
        private string PresetsFrameCaption
        {
            set
            {
                if (_presetsFrame is not null)
                {
                    _presetsFrame.Text = value;
                }
            }
        }

        // TMAC's PresetPanel puts the list, details and buttons in Frame1 "Network Connection Presets (n)".
        private void ConfigurePresetsFrame()
        {
            _presetsFrame = new GroupBox { Dock = DockStyle.Fill, Text = "Network Connection Presets (0)", Padding = new Padding(3) };
            PresetsPage!.Controls.Remove(PresetRootLayout!);
            _presetsFrame.Controls.Add(PresetRootLayout);
            PresetsPage.Controls.Add(_presetsFrame);
        }

        private async Task ToggleDhcpv6Async()
        {
            var connection = _selected;
            if (connection is null || !CanEditLiveIp)
            {
                return;
            }

            var enable = !_dhcpv6EnabledItem.Checked;
            _changingIpSettings = true;
            try
            {
                await Task.Run(async () =>
                {
                    var plan = Ipv6PresetPlan.ReadAdapterAndPlanDhcpMode(connection.ConfigId, enable);
                    await plan.ApplyAsync().ConfigureAwait(false);
                });
                _dhcpv6EnabledItem.Checked = enable;
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
            finally
            {
                _changingIpSettings = false;
                _ = RefreshConnectionsBackground();
                UpdatePresetNetworkActions();
            }
        }

        /// <summary>
        ///     Presets tab Apply: no confirmation; the row shows "Applying Preset..."; success shows
        ///     "Preset '&lt;name&gt;' was applied successfully." titled "Preset Applied" (VA 0x44DD58-0x44DDA4).
        ///     Errors go to the generic error box.
        /// </summary>
        private async void PresetApplyButton_Click(object sender, EventArgs e)
        {
            var preset = GetSelectedPreset();
            var connection = _selected;
            if (preset is null || connection is null || !CanEditLiveIp)
            {
                return;
            }

            if (preset.MacMode != TpfMacMode.Excluded && SupportInfo.HotspotWarning() is string warning &&
                MessageBox.Show(this, warning + " Continue?", "Mobile Hotspot",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var autoRestart = AutoStartCheckBox!.Checked;
            _applyingPreset = true;
            UseWaitCursor = true;
            SetLinkStatusCell(connection, TmacMacChange.ApplyingPresetCell);
            UpdatePresetNetworkActions();
            var refreshed = false;
            var wasUp = IsLinkUp(connection.ConfigId);
            try
            {
                var mac = preset.MacMode == TpfMacMode.Excluded ? null : CreatePresetMac(preset);
                var allowPrefixRetry = ZeroTwoCheckBox!.Checked;
                string? macNote = null;
                await Task.Run(() =>
                {
                    if (mac is not null)
                    {
                        macNote = ApplyPresetMac(connection, mac, autoRestart, allowPrefixRetry);
                    }

                    var hasNetworkSettings = preset.NativeRecord is not null || preset.Ipv4 is { Enabled: true }
                        || preset.EditedNativeIpv4 is not null || preset.EditedIpv6 is not null || preset.EditedProxy is not null;
                    if (hasNetworkSettings)
                    {
                        try
                        {
                            NetworkPresetSettings.FromPreset(preset).Apply(connection.Adapter);
                        }
                        catch (System.IO.InvalidDataException) when (mac is not null)
                        {
                            // A MAC-only preset has no network settings to apply.
                        }
                    }
                });
                // TMAC refreshes the connection list before it reports success (VM, December 7): the row already shows
                // the new address behind "Preset Applied".
                _applyingPreset = false;
                refreshed = true;
                await WaitForLinkAsync(connection.ConfigId, wasUp);
                await RefreshConnectionsBackground();
                UseWaitCursor = false;
                var applied = $"Preset '{preset.Name}' was applied successfully.";
                MessageBox.Show(this, macNote is null ? applied : applied + Environment.NewLine + Environment.NewLine + macNote, "Preset Applied",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                UseWaitCursor = false;
                AppError.Show(ex, this);
            }
            finally
            {
                UseWaitCursor = false;
                _applyingPreset = false;
                UpdatePresetNetworkActions();
                if (!refreshed)
                {
                    _ = RefreshConnectionsBackground();
                }
            }
        }

        /// <summary>
        ///     Applies a preset's MAC: "" restores the original address, anything else is changed and verified like
        ///     Change Now!. Without "Automatically restart" only the stored override changes. Returns a note for the
        ///     result box, or null; throws <see cref="AppException"/> when the adapter did not take the address.
        /// </summary>
        private string? ApplyPresetMac(NetworkConnection connection, string mac, bool autoRestart, bool allowPrefixRetry)
        {
            var options = new MacChangeOptions { Restart = autoRestart, AllowPrefixRetry = allowPrefixRetry, Source = "preset", Action = "preset" };
            var result = mac.Length == 0
                ? MacOperations.Restore(connection.Adapter, options, _adminService)
                : MacOperations.Change(connection.Adapter, new MacAddress(mac.Replace(":", string.Empty).Replace("-", string.Empty)), options);
            if (result.Code == MacResultCodes.StillChanged)
            {
                return result.Message;
            }

            if (!result.Success)
            {
                throw new AppException(result.Message);
            }

            return result.Note;
        }

        /// <summary>The address a preset's MAC selection writes: "" for Use Original, else 12 hex digits.</summary>
        private string CreatePresetMac(TpfPreset preset)
        {
            switch (preset.MacMode)
            {
                case TpfMacMode.Original:
                    return string.Empty;
                case TpfMacMode.Custom:
                    return preset.CustomMac ?? string.Empty;
                case TpfMacMode.Random:
                    return MacAddress.GetNewMac(_vm.GetRandom().Oui).ToString();
                case TpfMacMode.RandomWith02:
                    return TmacMacChange.ApplyFirstOctet02(MacAddress.GetNewMac(_vm.GetRandom().Oui).ToString(), use02: true);
                default:
                    throw new AppException("The preset contains a setting OpenMAC cannot apply.");
            }
        }

        private bool TryApplyPresetIpv4(TpfIpv4Settings? ipv4, NetworkConnection selectedConnection, out string error)
        {
            error = string.Empty;
            if (ipv4 is null || !ipv4.Enabled)
            {
                return true;
            }

            if (!ipv4.IsStatic)
            {
                var dhcpEnableResult = _adminService.SetDhcpEnabled(selectedConnection.Adapter, true);
                if (!dhcpEnableResult.IsSuccess)
                {
                    error = $"Failed to enable DHCPv4: {dhcpEnableResult.Message}";
                    return false;
                }

                return true;
            }

            if (!IpAddressValidator.TryValidateIpv4Address(ipv4.Address, out var normalizedAddress))
            {
                error = $"Invalid IPv4 address '{ipv4.Address}'.";
                return false;
            }

            if (!IpAddressValidator.TryValidateIpv4SubnetMask(ipv4.SubnetMask, out var normalizedSubnet))
            {
                error = $"Invalid IPv4 subnet mask '{ipv4.SubnetMask}'.";
                return false;
            }

            if (!selectedConnection.Adapter.TrySetIPv4Addresses(new[] { normalizedAddress }, new[] { normalizedSubnet }))
            {
                error = "Failed to set static IPv4 address.";
                return false;
            }

            if (ipv4.GatewayEnabled && !string.IsNullOrWhiteSpace(ipv4.DefaultGateway))
            {
                if (!IpAddressValidator.TryValidateIpv4Address(ipv4.DefaultGateway, out var normalizedGateway))
                {
                    error = $"Invalid IPv4 gateway '{ipv4.DefaultGateway}'.";
                    return false;
                }

                if (!selectedConnection.Adapter.TrySetIPv4Gateways(new[] { normalizedGateway }, new[] { ipv4.GatewayMetric }))
                {
                    error = "Failed to set IPv4 default gateway.";
                    return false;
                }
            }

            if (ipv4.DnsEnabled)
            {
                if (!IpAddressValidator.TryValidateIpv4Address(ipv4.PrimaryDnsServer, out var normalizedDns))
                {
                    error = $"Invalid IPv4 DNS server '{ipv4.PrimaryDnsServer}'.";
                    return false;
                }

                if (!selectedConnection.Adapter.TrySetIPv4DnsServers(new[] { normalizedDns }))
                {
                    error = "Failed to set IPv4 DNS server.";
                    return false;
                }
            }

            return true;
        }

        private void BindPresetList()
        {
            _presetListBox!.BeginUpdate();
            _presetListBox.Items.Clear();
            foreach (var preset in _presets)
            {
                _presetListBox.Items.Add(preset.Name);
            }

            _presetListBox.EndUpdate();
            SyncPresetView();
            BindSelectedPresetDetails();
        }

        private void BindSelectedPresetDetails()
        {
            _presetPropertyListView!.BeginUpdate();
            _presetPropertyListView.Items.Clear();

            var selected = GetSelectedPreset();
            _presetEditButton!.Enabled = selected is not null;
            _presetDeleteButton!.Enabled = _presetListBox!.SelectedIndices.Count > 0;
            UpdatePresetNetworkActions();
            if (selected is not null)
            {
                foreach (var pair in TpfPresetFormatter.ToProperties(selected))
                {
                    _presetPropertyListView.Items.Add(new ListViewItem(new[] { pair.Key, pair.Value }));
                }
            }

            _presetPropertyListView.EndUpdate();
        }

        private TpfPreset? GetSelectedPreset()
        {
            var index = _presetListBox!.SelectedIndex;
            if (_presetListBox.SelectedIndices.Count != 1 || index < 0 || index >= _presets.Count)
            {
                return null;
            }

            return _presets[index];
        }

        private static TpfPreset ClonePreset(TpfPreset preset) => new TpfPreset
        {
            Name = preset.Name,
            MacMode = preset.MacMode,
            CustomMac = preset.CustomMac,
            NativeRecord = preset.NativeRecord,
            EditedNativeIpv4 = preset.EditedNativeIpv4,
            EditedIpv6 = preset.EditedIpv6,
            EditedProxy = preset.EditedProxy,
            Ipv4 = preset.Ipv4 is null
                    ? null
                    : new TpfIpv4Settings
                    {
                        Enabled = preset.Ipv4.Enabled,
                        IsStatic = preset.Ipv4.IsStatic,
                        Address = preset.Ipv4.Address,
                        SubnetMask = preset.Ipv4.SubnetMask,
                        GatewayEnabled = preset.Ipv4.GatewayEnabled,
                        DefaultGateway = preset.Ipv4.DefaultGateway,
                        GatewayMetric = preset.Ipv4.GatewayMetric,
                        DnsEnabled = preset.Ipv4.DnsEnabled,
                        PrimaryDnsServer = preset.Ipv4.PrimaryDnsServer
                    }
        };

        private bool LoadPresetFileIfExists(string? path, bool mustExist = false)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            if (!System.IO.File.Exists(path))
            {
                if (mustExist)
                {
                    AppError.Show(new System.IO.FileNotFoundException(path), this);
                    return false;
                }

                // TMAC's behaviour with a missing Default.tpf is undetermined (spec 13.14): the factory file is recreated.
                _currentPresetFilePath = path;
                _presetFile = TpfDefaults.CreateDefaultFile();
                BindPresetList();

                if (_presets.Count > 0)
                {
                    _presetListBox!.SelectedIndex = _presetFile.SelectedPresetIndex;
                }

                SavePresetsToCurrentPath();
                return true;
            }

            try
            {
                _presetFile = TmacPresetRules.LoadNativeTpf(System.IO.File.ReadAllBytes(path));
                _currentPresetFilePath = path;
                _presetFileDirty = false;
                BindPresetList();
                if (_presets.Count > 0)
                {
                    _presetListBox!.SelectedIndex = _presetFile.SelectedPresetIndex;
                }

                return true;
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
                return false;
            }
        }

        private void SavePresetsToCurrentPath(string? saveAsPath = null)
        {
            try
            {
                if (_presetListBox!.SelectedIndex >= 0 && _presetListBox.SelectedIndex < _presets.Count)
                {
                    _presetFile.SelectedPresetIndex = (byte)_presetListBox.SelectedIndex;
                }

                TmacPresetRules.ThrowIfTmacCannotSave(_presetFile);
                var path = saveAsPath ?? _currentPresetFilePath;
                TpfSerializer.Save(path!, _presetFile);
                BindSelectedPresetDetails();
                _currentPresetFilePath = path;
                _presetFileDirty = false;
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }
        }

        private string BuildTextReport()
        {
            var entries = CreateReportEntries(NetworkConnections ?? new List<NetworkConnection>());
            return _networkReportBuilder.BuildReport(entries, DateTime.Now, AppIdentity.VersionText);
        }

        internal static IReadOnlyList<NetworkReportEntry> CreateReportEntries(IEnumerable<NetworkConnection> connections)
        {
            var order = ReportNetworkSettings.ReadDeviceOrder();
            var entries = new List<NetworkReportEntry>();
            foreach (var connection in connections)
            {
                var entry = ToReportEntry(connection);
                if (order.TryGetValue(connection.HardwareId, out var index))
                    entry.DriverOrder = index;
                entries.Add(entry);
            }
            return entries;
        }

        private static NetworkReportEntry ToReportEntry(NetworkConnection connection)
        {
            if (connection is null)
            {
                throw new ArgumentNullException(nameof(connection));
            }

            var dhcpv6 = ReportNetworkSettings.ReadDhcpv6(connection.ConfigId);
            return new NetworkReportEntry
            {
                Name = connection.Name,
                Device = connection.Device,
                DeviceManufacturer = connection.DeviceManufacturer,
                HardwareId = ReportNetworkSettings.ReadHardwareId(connection.HardwareId),
                ConfigId = connection.ConfigId,
                ActiveMac = connection.ActiveMac,
                ActiveVendor = connection.ActiveVendor,
                Speed = connection.Adapter.Speed,
                LinkStatus = connection.LinkStatus,
                Ipv4Enabled = connection.Adapter.IsIPv4Enabled,
                Ipv6Enabled = connection.Adapter.IsIPv6Enabled,
                Dhcpv4Enabled = ReportNetworkSettings.ReadDhcpv4(connection.ConfigId, connection.IsDhcpEnabled),
                Dhcpv6Enabled = dhcpv6,
                Ipv4Addresses = connection.Ipv4Addresses,
                Ipv6Addresses = ReportNetworkSettings.ReadIpv6Addresses(connection.ConfigId, connection.Ipv6Addresses),
                Ipv4Gateways = ReportNetworkSettings.ReadGateways(connection.ConfigId, connection.Ipv4Gateways, false, connection.Enabled),
                Ipv6Gateways = ReportNetworkSettings.ReadGateways(connection.ConfigId, connection.Ipv6Gateways, true, connection.Enabled),
                Ipv4DnsServers = connection.Ipv4DnsServers,
                Ipv6DnsServers = ReportNetworkSettings.ReadIpv6Dns(connection.ConfigId, dhcpv6)
            };
        }

        private async Task LoadVendorsInBackground()
        {
            if (_isVendorListLoading || _isVendorListReady)
            {
                return;
            }

            _isVendorListLoading = true;
            if (!IsDisposed)
            {
                MainStatusBar!.Text = Resources.StatusLoadingVendorList;
            }

            try
            {
                await Task.Run(() => {
                    _ = _vm.Count;
                });
                if (IsDisposed)
                {
                    return;
                }

                BeginInvoke(new Action(() => {
                    if (IsDisposed)
                    {
                        return;
                    }

                    VendorComboBox!.Enabled = true;
                    _isVendorListReady = true;
                    UpdateSelectionState();
                    // TMAC fills the vendor list when it starts, not when the list is first opened.
                    _ = EnsureVendorComboDataSourceAsync();

                    if (MainStatusBar!.Text == Resources.StatusLoadingVendorList)
                    {
                        MainStatusBar.Text = Resources.StatusReady;
                    }
                }));
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    BeginInvoke(new Action(() => {
                        if (IsDisposed)
                        {
                            return;
                        }

                        AppError.Show(ex, this);
                    }));
                }
            }
            finally
            {
                _isVendorListLoading = false;
            }
        }

        private async Task EnsureVendorComboDataSourceAsync()
        {
            if (!_isVendorListReady || _isVendorComboLoading || IsDisposed)
            {
                return;
            }

            // Items added before the combo has a window are re-added one by one when it is created, which took minutes
            // for the 21362 vendors in the VM; fill it once the window exists so AddRange runs inside BeginUpdate.
            if (!VendorComboBox!.IsHandleCreated)
            {
                VendorComboBox.HandleCreated -= VendorComboBox_HandleCreated;
                VendorComboBox.HandleCreated += VendorComboBox_HandleCreated;
                return;
            }

            _isVendorComboLoading = true;
            var existingStatus = MainStatusBar!.Text;
            MainStatusBar.Text = Resources.StatusPreparingVendorList;

            try
            {
                // TMAC lists the vendors in oui.db order (VM, December 6: 21362 entries starting "[E0-43-DB] Shenzhen ViewAt").
                _vendorComboItems ??= await Task.Run(() => _vm.GetDisplayList());

                if (IsDisposed)
                {
                    return;
                }

                if (VendorComboBox!.Items.Count == 0)
                {
                    VendorComboBox.BeginUpdate();
                    try
                    {
                        VendorComboBox.Items.Clear();
                        VendorComboBox.Items.AddRange(_vendorComboItems.Cast<object>().ToArray());
                    }
                    finally
                    {
                        VendorComboBox.EndUpdate();
                    }
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    AppError.Show(ex, this);
                }
            }
            finally
            {
                if (!IsDisposed && MainStatusBar.Text == Resources.StatusPreparingVendorList)
                {
                    MainStatusBar.Text = string.IsNullOrWhiteSpace(existingStatus) ? Resources.StatusReady : existingStatus;
                }

                _isVendorComboLoading = false;
            }
        }

        private async Task AppendNextVendorBatchAsync()
        {
            if (_isAppendingVendorBatch || _vendorComboItems is null || _vendorComboLoadedCount >= _vendorComboItems.Count || IsDisposed)
            {
                return;
            }

            _isAppendingVendorBatch = true;
            try
            {
                var startIndex = _vendorComboLoadedCount;
                var batch = await Task.Run(() => _vendorComboItems
                    .Skip(startIndex)
                    .Take(vendorComboBatchSize)
                    .ToArray());
                if (batch.Length == 0)
                {
                    return;
                }

                VendorComboBox!.BeginUpdate();
                try
                {
                    VendorComboBox.Items.AddRange(batch.Cast<object>().ToArray());
                }
                finally
                {
                    VendorComboBox.EndUpdate();
                }

                _vendorComboLoadedCount += batch.Length;
                await Task.Yield();
            }
            finally
            {
                _isAppendingVendorBatch = false;
            }
        }

        private async Task TryLoadNextVendorBatchIfNeededAsync()
        {
            if (!VendorComboBox!.DroppedDown || _vendorComboItems is null || _vendorComboLoadedCount >= _vendorComboItems.Count)
            {
                return;
            }

            var selectedIndex = VendorComboBox.SelectedIndex;
            if (selectedIndex < 0)
            {
                return;
            }

            var thresholdIndex = VendorComboBox.Items.Count - vendorComboLoadAheadThreshold;
            if (selectedIndex >= thresholdIndex)
            {
                await AppendNextVendorBatchAsync();
            }
        }

        private void ResetVendorComboData(string? preserveText = null)
        {
            _vendorComboItems = null;
            _vendorComboLoadedCount = 0;
            _isAppendingVendorBatch = false;
            VendorComboBox!.BeginUpdate();
            try
            {
                VendorComboBox.DataSource = null;
                VendorComboBox.Items.Clear();
                VendorComboBox.SelectedItem = null;
                if (!string.IsNullOrWhiteSpace(preserveText))
                {
                    VendorComboBox.Text = preserveText;
                }
            }
            finally
            {
                VendorComboBox.EndUpdate();
            }
        }

        private static void PopulateGatewayRows(ListView? listView, NetworkConnection? connection, bool ipv6)
        {
            if (listView is null)
            {
                return;
            }

            var gateways = connection is null
                ? Array.Empty<(string Address, int? Metric)>()
                : ReportNetworkSettings.ReadGateways(connection.ConfigId, ipv6 ? connection.Ipv6Gateways : connection.Ipv4Gateways, ipv6, connection.Enabled);
            listView.BeginUpdate();
            listView.Items.Clear();
            foreach (var (address, metric) in gateways)
            {
                listView.Items.Add(new ListViewItem(new[] { ipv6 ? address.ToUpperInvariant() : address,
                    metric?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty }));
            }

            IpListViewLayout.FitColumns(listView);
            listView.EndUpdate();
        }

        private void PopulateIpv4AddressRows(IEnumerable<AdapterIpv4Address> addresses)
        {
            Ipv4AddressListView!.BeginUpdate();
            Ipv4AddressListView.Items.Clear();

            foreach (var entry in addresses)
            {
                Ipv4AddressListView.Items.Add(new ListViewItem(new[] { entry.Address, entry.SubnetMask }));
            }


            IpListViewLayout.FitColumns(Ipv4AddressListView);
            Ipv4AddressListView.EndUpdate();
        }

        private void PopulateIpv6AddressRows(IEnumerable<AdapterIpv6Address> addresses)
        {
            Ipv6AddressListView!.BeginUpdate();
            Ipv6AddressListView.Items.Clear();

            foreach (var entry in addresses)
            {
                Ipv6AddressListView.Items.Add(new ListViewItem(new[] { entry.Address, entry.PrefixLength.ToString() }));
            }


            IpListViewLayout.FitColumns(Ipv6AddressListView);
            Ipv6AddressListView.EndUpdate();
        }

        private async Task RefreshConnectionsBackground(bool clearListWhileLoading = false)
        {
            if (_isRefreshing || _applyingPreset)
            {
                return;
            }

            _refreshCancellation?.Cancel();
            _refreshCancellation?.Dispose();
            _refreshCancellation = new CancellationTokenSource();
            var cancellationToken = _refreshCancellation.Token;
            var selectedConfigId = _selected?.ConfigId;

            SetLoadingState(true, clearListWhileLoading);

            try
            {
                var physicalOnly = !ShowAllAdaptersItem!.Checked;
                var updatedConnections = await Task.Run(() => {
                    cancellationToken.ThrowIfCancellationRequested();

                    var deviceOrder = physicalOnly ? null : ReportNetworkSettings.ReadDeviceOrder();
                    var adapters = NetworkAdapterFactory
                        .GetNetworkAdapters(_vm, physicalOnly, windowsConnectionsOnly: !physicalOnly, includeIpOnly: !physicalOnly, includeDisabled: true)
                        .OrderBy(adapter => deviceOrder != null && deviceOrder.TryGetValue(adapter.HardwareId, out var index) ? index : int.MaxValue)
                        .ThenByDescending(adapter => adapter.Enabled)
                        .ThenBy(adapter => adapter.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();
                    cancellationToken.ThrowIfCancellationRequested();

                    return adapters.Select(adapter => new NetworkConnection(adapter, _adminService)).ToList();
                }, cancellationToken);
                var showRules = await Task.Run(() => ReadRuleColumn(updatedConnections));

                if (cancellationToken.IsCancellationRequested || IsDisposed)
                {
                    DisposeConnections(updatedConnections);
                    return;
                }

                RunOnUiThread(() => {
                    if (IsDisposed)
                    {
                        DisposeConnections(updatedConnections);
                        return;
                    }

                    var retainedDisabledConnections = GetRetainedDisabledConnections(updatedConnections, physicalOnly);
                    if (retainedDisabledConnections.Count > 0)
                    {
                        updatedConnections.AddRange(retainedDisabledConnections);
                        updatedConnections = updatedConnections
                            .OrderByDescending(connection => connection.Enabled)
                            .ThenBy(connection => connection.Name, StringComparer.CurrentCultureIgnoreCase)
                            .ToList();
                    }

                    ConnectionsGrid!.BeginUpdate();
                    DisposeConnections(NetworkConnections, new HashSet<NetworkConnection>(retainedDisabledConnections));
                    NetworkConnections = updatedConnections;
                    RefreshTrafficScope(updatedConnections);
                    ConnectionsGrid.DataSource = NetworkConnections;
                    ShowRuleColumn(ConnectionsGrid, showRules);
                    ConnectionsGrid.EndUpdate();
                    SizeConnectionColumns();
                    FitRuleColumn(ConnectionsGrid);
                    _verdicts.Clear();
                    RestoreSelection(selectedConfigId);
                    BindSelection();
                    MainStatusBar!.Text = $"Loaded {NetworkConnections.Count} adapters.";
                });
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed)
                {
                    MainStatusBar!.Text = Resources.StatusAdapterLoadCancelled;
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    AppError.Show(ex, this);
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    RunOnUiThread(() => {
                        if (!IsDisposed)
                        {
                            SetLoadingState(false, false);
                        }
                    });
                }
            }
        }

        private void SetLoadingState(bool isLoading, bool clearListWhileLoading)
        {
            _isRefreshing = isLoading;
            RefreshItem!.Enabled = !isLoading;
            ConnectionsGrid!.Enabled = !isLoading;
            if (isLoading)
            {
                _loadingPanel!.Visible = true;
                _loadingProgressBar!.Value = _loadingProgressBar.Minimum;
                if (_loadingProgressTimer is not null && !_loadingProgressTimer.Enabled)
                {
                    _loadingProgressTimer.Start();
                }

                if (clearListWhileLoading)
                {
                    ConnectionsGrid.EmptyListMsg = string.Empty;
                    ConnectionsGrid.DataSource = Array.Empty<NetworkConnection>();
                    _selected = null;
                    BindSelection();
                }
            }
            else
            {
                _loadingPanel!.Visible = false;
                if (_loadingProgressTimer is not null && _loadingProgressTimer.Enabled)
                {
                    _loadingProgressTimer.Stop();
                }
                _loadingProgressBar!.Value = _loadingProgressBar.Minimum;
                ConnectionsGrid.EmptyListMsg = string.Empty;
            }

            UpdateSelectionState();
        }

        private void RestoreSelection(string? selectedConfigId)
        {
            if (NetworkConnections is null || NetworkConnections.Count == 0)
            {
                _selected = null;
                return;
            }
            if (!NetworkConnections.Any(row => string.Equals(row.ConfigId, selectedConfigId, StringComparison.OrdinalIgnoreCase)))
            {
                selectedConfigId = NetworkConnections.FirstOrDefault(row =>
                    row.Adapter.IsPhysicalAdapter && row.Enabled && IsLinkUp(row.ConfigId))?.ConfigId;
            }

            foreach (OLVListItem item in ConnectionsGrid!.Items)
            {
                if (item.RowObject is not NetworkConnection row)
                {
                    continue;
                }

                if (string.Equals(row.ConfigId, selectedConfigId, StringComparison.OrdinalIgnoreCase))
                {
                    ConnectionsGrid.SelectedItem = item;
                    _selected = row;
                    return;
                }
            }

            ConnectionsGrid.SelectedItem = ConnectionsGrid.GetItem(0);
            _selected = ConnectionsGrid.SelectedItem?.RowObject as NetworkConnection;
        }

        private void RunOnUiThread(Action? action)
        {
            if (IsDisposed || action is null)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(action);
                return;
            }

            action();
        }

        private void UpdateSelectionState()
        {
            var hasSelection = _selected is not null && !_selected.Adapter.InspectionOnly && !_selected.Adapter.IsDisabledDevice;
            var enableActions = _selected?.CanConfigure == true && !_isRefreshing;
            _savedLink.Enabled = hasSelection && enableActions && _selected!.Enabled && !_changingMac && !_applyingPreset;
            _privateNetworkLink.Enabled = enableActions && _selected!.Enabled && _selected.Adapter.IsPhysicalAdapter &&
                !_savingNetworkRule && !_changingMac && !_applyingPreset && !_changingAdapterState && !_changingIpSettings;
            UpdatePresetNetworkActions();

            // TMAC: Change Now! is disabled until the boxes are edited; Restore Original only while the address is changed.
            // TMAC enables Random MAC Address, and Change Now! after an edit, for any selected connection, the kernel
            // debug adapter included (VM, December 7).
            ChangeMacButton!.Enabled = hasSelection && !_isRefreshing && !_changingMac && _macBoxesEdited;
            RestoreMacButton!.Enabled = enableActions && !_changingMac && _selected!.Changed == "Yes";
            RandomMacButton!.Enabled = hasSelection && !_isRefreshing && _isVendorListReady;
            DhcpEnabledItem!.Enabled = enableActions;
            DhcpRenewIpItem!.Enabled = enableActions && _selected is not null && _selected.IsDhcpEnabled;
            DhcpReleaseIpItem!.Enabled = enableActions && _selected is not null && _selected.IsDhcpEnabled;
            DeleteItem!.Enabled = enableActions;
            ToggleAdapterEnabledItem!.Enabled = _selected?.CanToggle == true && !_isRefreshing;
            ToggleAdapterEnabledItem.Text = _selected is null || _selected.Enabled ? "Disable &Adapter" : "Enable &Adapter";
            _dhcpv6ReleaseItem.Enabled = _dhcpv6RenewItem.Enabled = _dhcpv6EnabledItem.Enabled = hasSelection && enableActions;
        }

        private List<NetworkConnection> GetRetainedDisabledConnections(IReadOnlyCollection<NetworkConnection> refreshedConnections, bool physicalOnly)
        {
            if (NetworkConnections is null || NetworkConnections.Count == 0)
            {
                return new List<NetworkConnection>();
            }

            var refreshedConfigIds = new HashSet<string>(
                refreshedConnections.Select(connection => connection.ConfigId),
                StringComparer.OrdinalIgnoreCase);

            var retainedConnections = NetworkConnections
                .Where(connection => connection.CanConfigure && !connection.Enabled
                                  && !refreshedConfigIds.Contains(connection.ConfigId)
                                  && (!physicalOnly || connection.Adapter.IsPhysicalAdapter))
                .ToList();

            if (retainedConnections.Count > 0)
            {
                Diagnostics.Info(
                    "adapter_discovery_retained_disabled",
                    ("retainedCount", retainedConnections.Count),
                    ("retainedAdapters", string.Join(", ", retainedConnections.Select(connection => $"{connection.Name}[{connection.ConfigId}]"))));
            }

            return retainedConnections;
        }

        private bool OnAdapterChecked(object row, bool requestedState)
        {
            var connection = (NetworkConnection)row;
            if (connection.CanToggle && requestedState != connection.Enabled && !_isRefreshing && !_changingAdapterState)
            {
                BeginInvoke(new Action(() =>
                {
                    if (NetworkConnections?.Contains(connection) == true && requestedState != connection.Enabled)
                    {
                        _ = ToggleAdapterEnabledAsync(connection);
                    }
                }));
            }
            return connection.DisplayChecked;
        }

        private async Task ToggleAdapterEnabledAsync(NetworkConnection connection)
        {
            if (!connection.CanToggle || _isRefreshing || _changingAdapterState || _changingIpSettings || _applyingPreset)
            {
                return;
            }

            _changingAdapterState = true;
            try
            {
                var shouldEnable = !connection.Enabled;
                var selectedAdapterName = connection.Name;
                var targetState = shouldEnable ? "enable" : "disable";
                Diagnostics.Info("adapter_toggle_requested", ("adapter", selectedAdapterName), ("targetState", targetState));

                // TMAC asks only before disabling (VA 0x4475D2-0x447652); checking a row enables without asking.
                if (!shouldEnable && MessageBox.Show(this,
                        $"Are you sure you want to disable the selected network connection?\r\n\r\nNetwork: {selectedAdapterName}",
                        "Disable Network Connection?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    ConnectionsGrid!.RefreshObject(connection);
                    return;
                }


                MainStatusBar!.Text = $"{(shouldEnable ? "Enabling" : "Disabling")} {selectedAdapterName}...";

                var operationResult = await Task.Run(() => connection.TrySetEnabled(shouldEnable));
                if (operationResult.IsSuccess)
                {
                    MainStatusBar!.Text = $"{(shouldEnable ? "Enabled" : "Disabled")} {selectedAdapterName}.";
                    Diagnostics.Info("adapter_toggle_succeeded", ("adapter", selectedAdapterName), ("targetState", targetState));
                    _selected = connection;
                    UpdateSelectionState();
                    ConnectionsGrid!.RefreshObject(connection);
                    // A successful enable can precede link negotiation. Refresh immediately, then
                    // replace the transient zero-speed snapshot when Windows has a working link.
                    var id = connection.ConfigId;
                    await RefreshConnectionsBackground();
                    if (shouldEnable && !IsDisposed)
                    {
                        await WaitForLinkAsync(id, wasUp: true);
                        if (!IsDisposed && !_applyingPreset && !_changingIpSettings && !_changingMac)
                            await RefreshConnectionsBackground();
                    }
                    return;
                }

                Diagnostics.Warning(
                    "adapter_toggle_failed",
                    operationResult.Message,
                    ("adapter", selectedAdapterName),
                    ("targetState", targetState),
                    ("operationCode", operationResult.Code.ToString()));
                AppError.Show(new AppException("Windows could not change the state of the network adapter. Check Device Manager and try again."), this);
                ConnectionsGrid!.RefreshObject(connection);
            }
            finally
            {
                _changingAdapterState = false;
            }
        }

        private bool ShouldMonitorPerformance() =>
            InfoTabs!.SelectedTab == InformationPage;

        private static void DrawSampleSeries(Graphics graphics, Rectangle plot, double[] samples, double maxSample, Color color)
        {
            // At the compact size the original distributes its 120 sample centres
            // over 225.75 pixels. The last centre rounds to panel coordinate 227.
            var step = (plot.Width - 1.25d) / (samples.Length - 1);
            var right = plot.Right - 1.16d;
            // The native plot keeps fractional vertical coordinates until rasterizing each sample.
            var baseline = plot.Bottom - 7d / 30d;
            var height = plot.Height + 0.60d;
            var points = new Point[samples.Length];
            for (var i = 0; i < samples.Length; i++)
            {
                var x = right - (samples.Length - 1 - i) * step;
                var y = baseline - height * samples[i] / maxSample;
                points[i] = new Point((int)Math.Round(x), (int)Math.Round(y));
            }

            DrawTrafficPolyline(graphics, points, color);
        }

        private void PerformancePanel_Paint(object sender, PaintEventArgs e)
        {
            var bounds = PerformancePanel!.ClientRectangle;
            if (bounds.Width < 2 || bounds.Height < 2)
                return;

            using var border = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : TrafficBaselineColor);
            e.Graphics.DrawRectangle(border, 0, 0, bounds.Width - 1, bounds.Height - 1);
        }

        private void PerformanceGraphPanel_Paint(object sender, PaintEventArgs e)
        {
            var panel = _performanceGraphPanel!;
            var bounds = panel.ClientRectangle;
            e.Graphics.Clear(panel.BackColor);
            if (bounds.Width < 4 || bounds.Height < 4)
            {
                return;
            }

            var maxSample = _visibleTraffic.CopyPlot(_receivedPaintBuffer, _sentPaintBuffer);

            var plot = Rectangle.Inflate(bounds, -1, -1);
            var highContrast = SystemInformation.HighContrast;
            var scaleMax = TrafficDisplay.ComputeAutoScaleMax(maxSample, plot.Height);
            DrawSampleSeries(e.Graphics, plot, _sentPaintBuffer, scaleMax, highContrast ? SystemColors.Highlight : TrafficSendPlotColor);
            DrawSampleSeries(e.Graphics, plot, _receivedPaintBuffer, scaleMax, highContrast ? SystemColors.WindowText : Color.Red);
            using var border = new Pen(highContrast ? SystemColors.WindowText : Color.Black);
            e.Graphics.DrawRectangle(border, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
            using var baseline = new Pen(highContrast ? SystemColors.WindowText : TrafficBaselineColor);
            e.Graphics.DrawLine(baseline, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
        }

        private void RefreshTrafficScope(List<NetworkConnection> connections)
        {
            var activeIds = new HashSet<string>(connections
                .Where(connection => connection.Adapter.TrafficInterface.OperationalStatus == OperationalStatus.Up)
                .Select(connection => connection.ConfigId), StringComparer.OrdinalIgnoreCase);
            foreach (var removed in _trafficHistories.Keys.Where(id => !activeIds.Contains(id)).ToArray())
                _trafficHistories.Remove(removed);

            _performanceTimer.Enabled = activeIds.Count > 0;
        }

        private void PerformanceTimer_Tick(object? sender, EventArgs e)
        {
            if (NetworkConnections is null)
                return;

            foreach (var connection in NetworkConnections)
            {
                var networkInterface = connection.Adapter.TrafficInterface;
                if (networkInterface.OperationalStatus != OperationalStatus.Up)
                {
                    _trafficHistories.Remove(connection.ConfigId);
                    continue;
                }

                TrafficHistory.RecordReading(_trafficHistories, connection.ConfigId,
                    () => TrafficCounters.Read(networkInterface));
            }

            if (_selected != null && _selected.Adapter.InventoryInterface is null)
                ShowSelectedTraffic();
        }

        private void UpdatePerformanceDisplay(long receivedBytes, long sentBytes, long receivedBitsPerSecond,
            long sentBitsPerSecond, long receivedDelta, long sentDelta)
        {
            var inBytes = ShowSpeedInKBytesPerSecItem!.Checked;
            _performanceReceivedLabel!.Text = $"Received   {TrafficDisplay.FormatTotal(receivedBytes)}";
            _performanceReceivedSpeedLabel!.Text = $"   --Speed   {TrafficDisplay.FormatRate(receivedBitsPerSecond, receivedDelta, inBytes)}";
            _performanceSentLabel!.Text = $"Sent           {TrafficDisplay.FormatTotal(sentBytes)}";
            _performanceSentSpeedLabel!.Text = $"   --Speed   {TrafficDisplay.FormatRate(sentBitsPerSecond, sentDelta, inBytes)}";
            SetTrafficRows(TrafficDisplay.FormatTotal(receivedBytes), TrafficDisplay.FormatRate(receivedBitsPerSecond, receivedDelta, inBytes),
                TrafficDisplay.FormatTotal(sentBytes), TrafficDisplay.FormatRate(sentBitsPerSecond, sentDelta, inBytes));
            _performanceGraphPanel!.Invalidate();
        }

        private void ShowSelectedTraffic()
        {
            if (!ShouldMonitorPerformance())
                return;

            _visibleTraffic = EmptyTraffic;
            if (_selected is null)
            {
                UpdatePerformanceDisplay(0, 0, 0, 0, 0, 0);
                return;
            }

            if (_trafficHistories.TryGetValue(_selected.ConfigId, out var history))
            {
                _visibleTraffic = history;
                UpdatePerformanceDisplay(history.ReceivedBytes, history.SentBytes, history.ReceivedDelta * 8,
                    history.SentDelta * 8, history.ReceivedDelta, history.SentDelta);
                return;
            }

            if (_selected.Adapter.InventoryInterface is { } inventory)
            {
                try
                {
                    var counters = TrafficCounters.Read(inventory);
                    UpdatePerformanceDisplay(counters.Received, counters.Sent, 0, 0, 0, 0);
                }
                catch (NetworkInformationException)
                {
                    // TMAC raises no traffic event for a failed GetIfEntry; the readout keeps its values.
                }
                return;
            }

            if (_selected.Adapter.TrafficInterface.OperationalStatus != OperationalStatus.Up)
            {
                UpdatePerformanceDisplay(0, 0, 0, 0, 0, 0);
                return;
            }

            // TMAC shows zeros until the first sample; it has no "waiting for sample" text.
            UpdatePerformanceDisplay(0, 0, 0, 0, 0, 0);
        }

        #endregion Private Methods
    }
}
