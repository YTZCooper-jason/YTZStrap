// === Form1.cs | PART 1 OF 8: START ===
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

public partial class Form1 : Form
{
    // ---------- P/Invoke: global hotkeys (need this form's window handle) ----------
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int KillHotkeyId = 0x4B31;
    private const int MacroHotkeyId = 0x4B32;
    private const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    // Auto Eco-Purge runs Eco Mode this often (4 seconds).
    private const int EcoIntervalMilliseconds = 4000;

    // ---------- Helpers and data ----------
    private readonly ProcessHelper _processes = new();

    private List<SavedAccount> _accounts = new();
    private List<SavedGame> _games = new();
    private List<SavedPlayer> _players = new();
    private List<PublicServerInfo> _servers = new();

    // The place the server list on the Server Browser tab was fetched for.
    private string _serversPlaceId = string.Empty;

    private SavedAccount? _editingAccount = null;
    private SavedGame? _editingGame = null;

    // Everything stored in settings.json.
    private AppSettings _settings = new();

    // The startup password, kept in memory only while the app runs. When it is not null,
    // accounts.json is saved encrypted with it. It is never written to disk.
    private string? _accountsPassword = null;

    // Startup unlock state (see SetVisibleCore).
    private bool _startupChecked = false;
    private bool _abortStartup = false;

    // Accounts whose cookie failed the last health check. Display only; never saved to disk.
    private readonly HashSet<string> _expiredAliases = new(StringComparer.OrdinalIgnoreCase);

    // Updates the RAM label in the status bar every 3 seconds.
    private readonly System.Windows.Forms.Timer _ramTimer = new() { Interval = 3000 };

    // Runs Eco Mode (EnableEcoModeAndPurgeMemory) every 4 seconds while Auto Eco-Purge is ticked.
    private readonly System.Windows.Forms.Timer _ecoTimer = new() { Interval = EcoIntervalMilliseconds };

    // ---------- UI state ----------
    private bool _pulseRunning = false;
    private bool _launchRunning = false;
    private bool _rejoinRunning = false;

    // v2.8.1: Auto-Rejoin spacing. No rejoin launch starts before this time (UTC), so two rejoins
    // are always a random 15 to 30 seconds apart, also across rejoinTimer ticks.
    private DateTime _nextAutoRejoinUtc = DateTime.MinValue;

    // v2.8.3: every account the user wants online. An alias is added each time it is launched
    // (Launch Selected, Launch Main, Launch All, server browser, Auto-Hop, Launch Group,
    // Auto-Rejoin, Rolling Restart and Follow Main all go through LaunchTargetAndTrackAsync) and
    // removed ONLY when the user closes it on purpose: Close All, Close All Alts, Close Group or
    // the Kill Switch (or when the account is deleted). Coffee Breaks, Scheduled Sleep, Rolling
    // Restart and disconnects never remove it, so Auto-Rejoin always knows to bring it back.
    private readonly HashSet<string> _desiredRunningAliases = new(StringComparer.OrdinalIgnoreCase);

    // v2.8.3: the last target each desired account was launched into, so an account that has no
    // tracked client any more can still be relaunched into the same place.
    private readonly Dictionary<string, LaunchTarget> _desiredTargets = new(StringComparer.OrdinalIgnoreCase);

    // v2.8.3: desired accounts whose relaunch hit a fatal launch error (for example an invalid
    // cookie). Auto-Rejoin skips them until the account is launched again by hand.
    private readonly HashSet<string> _rejoinStoppedAliases = new(StringComparer.OrdinalIgnoreCase);

    // v2.8.3: when a desired account whose client automation closed on purpose (Coffee Break,
    // Scheduled Sleep, Rolling Restart, Follow Main) was first seen offline. It is only relaunched
    // after DesiredClosedConfirmSeconds, so a break or restart has time to register first.
    private readonly Dictionary<string, DateTime> _desiredOfflineSinceUtc = new(StringComparer.OrdinalIgnoreCase);
    private const int DesiredClosedConfirmSeconds = 12;
    private bool _checkingCookies = false;
    private bool _closingAll = false;
    private bool _backupRunning = false;
    private bool _trimRunning = false;
    private bool _macroRunning = false;
    private bool _fetchingServers = false;
    private bool _hopping = false;
    private bool _killing = false;
    private bool _hotkeyRegistered = false;
    private bool _macroHotkeyRegistered = false;
    private bool _suppressKillEvents = false;
    private bool _updatingGroupFilter = false;
    private string _lastRunningSignature = string.Empty;

    // Settings / tray state
    private bool _loadingSettings = false;
    private bool _hiddenInTray = false;
    private bool _trayHintShown = false;

    private readonly CancellationTokenSource _launchCts = new();

    // Delay between cookie checks so Roblox's API is not hammered.
    private const int CookieCheckDelayMilliseconds = 400;

    private const int MaxGroupTagLength = 32;
    private const int MaxPlayerNameLength = 40;

    // Performance settings
    private const string ClientSettingsFolderName = "ClientSettings";
    private const string ClientSettingsFileName = "ClientAppSettings.json";
    private const string GlobalSettingsFileName = "GlobalBasicSettings_13.xml";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly Color InGameColor = Color.FromArgb(46, 184, 76);

    private sealed class CookieCheckResult
    {
        public SavedAccount Account { get; init; } = null!;
        public string Alias { get; init; } = string.Empty;
        public string EncryptedCookie { get; init; } = string.Empty;
        public bool? IsValid { get; set; }      // null = could not be checked
        public string Username { get; set; } = string.Empty;
        public string Problem { get; set; } = string.Empty;
    }

    /// <summary>
    /// One entry of the Group Filter drop-down. Tag is null for the built-in entries
    /// (All, Main, Alts) and holds the GroupTag for a custom group.
    /// </summary>
    private sealed class GroupFilterItem
    {
        public GroupFilterItem(string text, string? tag)
        {
            Text = text;
            Tag = tag;
        }

        public string Text { get; }
        public string? Tag { get; }

        public override string ToString() => Text;
    }

    public Form1()
    {
        InitializeComponent();

        // YTZStrap: a resizable window (the shell in Form1.Strap.cs sizes it to fit every
        // page and sets MinimumSize to that). Set before the window handle exists.
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;

        // Phase 5: YTZStrap branding.
        Text = AppBrand.WindowTitle + "  ·  " + AppBrand.Credit;
        trayIcon.Text = AppBrand.WindowTitle; // v1.4: "YTZStrap v1.4", from the assembly version

        AcquireMutex();
    }

    // =====================================================================
    // Startup unlock (password-encrypted accounts.json)
    // =====================================================================

    protected override void SetVisibleCore(bool value)
    {
        if (value && !_startupChecked)
        {
            _startupChecked = true;

            if (!LoadAccountsAtStartup())
            {
                _abortStartup = true;
            }
        }

        if (_abortStartup)
        {
            base.SetVisibleCore(false);

            _processes.DisposeTracking();
            _processes.ReleaseMutex();

            Application.Exit();

            // Fallback in case the message loop has not started yet when Exit is called.
            SynchronizationContext.Current?.Post(_ => Application.Exit(), null);
            return;
        }

        base.SetVisibleCore(value);
    }

    private bool LoadAccountsAtStartup()
    {
        if (!StorageManager.IsAccountsFilePasswordEncrypted())
        {
            LoadAccounts();
            return true;
        }

        // Only used so the prompt matches the dark mode setting.
        AppSettings preview = StorageManager.LoadSettings(out _);

        try
        {
            using var dialog = new PasswordDialog(
                AppBrand.Name,
                "accounts.json is password-protected. Enter the startup password:",
                false,
                preview.DarkMode)
            {
                StartPosition = FormStartPosition.CenterScreen,
                TopMost = true
            };

            if (dialog.ShowDialog() != DialogResult.OK)
            {
                throw new CryptographicException("Password entry was canceled.");
            }

            string password = dialog.PasswordText;

            _accounts = StorageManager.LoadAccountsWithPassword(password);
            _accountsPassword = password;
            return true;
        }
        catch (CryptographicException)
        {
            _accounts = new List<SavedAccount>();
            _accountsPassword = null;

            MessageBox.Show("Incorrect password. The manager will now close.",
                AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
        {
            _accounts = new List<SavedAccount>();
            _accountsPassword = null;

            MessageBox.Show(
                "The protected accounts.json could not be read:\n\n" + ex.Message +
                "\n\nThe manager will now close. The file was not changed.",
                AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    // =====================================================================
    // Startup / shutdown
    // =====================================================================

    private void AcquireMutex()
    {
        MutexStatus status = _processes.AcquireMutex(out int err);

        if (status == MutexStatus.Failed)
        {
            MessageBox.Show(
                $"Failed to create the multi-instance mutex (Win32 error {err}).\n" +
                "Multiple Roblox clients may not be able to run at once.",
                "Mutex Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else if (status == MutexStatus.AlreadyExisted)
        {
            MessageBox.Show(
                "The mutex already exists (Roblox or another manager is already running).\n" +
                "Close all Roblox clients and restart this app BEFORE launching Roblox so that " +
                "this app owns the mutex.",
                "Mutex Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Form1_Load(object? sender, EventArgs e)
    {
        // Eco Mode captions and tooltips.
        btnTrimRam.Text = "Eco Mode + Purge RAM";
        chkAutoTrim.Text = "Auto Eco-Purge (4s)";
        btnShrinkAlts.Text = "Shrink Alts (220x160)";

        var ecoTips = new ToolTip { AutoPopDelay = 10000, InitialDelay = 400, ReshowDelay = 200 };
        ecoTips.SetToolTip(btnTrimRam,
            "Turns on Windows Efficiency Mode (EcoQoS) for alts, caps their RAM at 400 MB, pins them to a few CPU cores and purges working set RAM.");
        ecoTips.SetToolTip(chkAutoTrim,
            "Automatically trims RAM and enforces Efficiency Mode, the RAM cap and CPU pinning every 4 seconds.");
        ecoTips.SetToolTip(btnShrinkAlts,
            "Shrinks alt windows to 220x160 to minimize GPU/Direct3D memory buffers.");

        // Accounts were already loaded (and unlocked if needed) in SetVisibleCore.
        // RefreshList also fills the Group Filter drop-down.
        RefreshList();
        SetEditMode(null);
        UpdateSelectedInfo();

        LoadGames();
        RefreshGameList();
        SetGameEditMode(null);

        LoadPlayers();
        RefreshPlayerList();

        // Server Mode starts on Public.
        UpdateServerModeUi();

        // Group Filter: wired here, and it starts on "Alts" so the batch button keeps its
        // original behavior (launch every account except the Main).
        cmbGroupFilter.DropDownWidth = 200;
        cmbGroupFilter.SelectedIndexChanged += cmbGroupFilter_SelectedIndexChanged;
        cmbGroupFilter.SelectedIndex = 2;
        UpdateLaunchAllButtonText();

        // Kill switch hotkey defaults to F6 (index 5).
        if (cmbKillKey.SelectedIndex < 0)
        {
            cmbKillKey.SelectedIndex = 5;
        }

        // Shows the result of each automatic RAM trim in the status bar.
        _processes.MemoryTrimmed += processes_MemoryTrimmed;

        // Restore every saved setting.
        LoadSettingsIntoUi();

        // The macro hotkey is global, so it is registered as soon as the window exists.
        RegisterMacroHotkey(false);

        // Live RAM readout in the status bar, refreshed every 3 seconds.
        _ramTimer.Tick += ramTimer_Tick;
        _ramTimer.Start();
        UpdateRamLabel();

        // Eco Mode timer: it only starts when Auto Eco-Purge is ticked.
        _ecoTimer.Tick += ecoTimer_Tick;

        // The dashboard refreshes right away when you switch back to the Launcher tab.
        tabMain.SelectedIndexChanged += (_, _) => UpdateDashboard();

        // Keeps the green circles, running count and dashboard current.
        monitorTimer.Start();
        RefreshProcessState();

        // v2.2: Rolling Restart, scheduled macro, rejoin backoff and client auto-update.
        InitializeAutomation();
        InitializeCookieFetcher();
    }

    private void Form1_FormClosed(object? sender, FormClosedEventArgs e)
    {
        // v2.7: lifetime stats (stats.json) are written before anything is torn down, so the
        // farmed time of the last minute is never lost. DisposeAutomation saves once more.
        try
        {
            _farmManager?.SaveLifetimeStatsNow();
        }
        catch
        {
            // Closing must never be blocked by a stats file that cannot be written.
        }

        DisposeAutomation();
        DisposeCookieFetcher();
        antiAfkTimer.Stop();
        rejoinTimer.Stop();
        monitorTimer.Stop();

        _ramTimer.Stop();
        _ramTimer.Dispose();

        _ecoTimer.Stop();
        _ecoTimer.Dispose();

        // Stops ProcessHelper's own auto-trim timer (not used by the form any more, but harmless).
        _processes.MemoryTrimmed -= processes_MemoryTrimmed;
        _processes.AutoTrimMemory = false;

        // Let Windows sleep again.
        _processes.SetKeepAwake(false);

        UnregisterKillHotkey();
        UnregisterMacroHotkey();

        // Remove the tray icon so no ghost icon is left behind.
        trayIcon.Visible = false;

        // Stop any batch launch or cookie check that is still waiting between accounts.
        _launchCts.Cancel();

        _accountsPassword = null;

        // Release handles on tracked processes (the Roblox clients keep running), then the mutex.
        _processes.DisposeTracking();
        _processes.ReleaseMutex();
    }

    // =====================================================================
    // RAM status label
    // =====================================================================

    private void UpdateRamLabel()
    {
        try
        {
            lblRam.Text = SystemMonitor.GetResourceSummary();
        }
        catch
        {
            // The label is informational only; never let it break the app.
        }
    }

    private void ramTimer_Tick(object? sender, EventArgs e)
    {
        // Nothing to show while the window is hidden in the tray.
        if (_hiddenInTray || _killing || IsDisposed)
        {
            return;
        }

        UpdateRamLabel();
    }

    // =====================================================================
    // Live dashboard
    // =====================================================================

    private static void SetCell(DataGridViewRow row, int column, object value)
    {
        DataGridViewCell cell = row.Cells[column];

        if (!Equals(cell.Value, value))
        {
            cell.Value = value;
        }
    }

    /// <summary>
    /// Refreshes the dashboard grid from ProcessHelper. Rows are updated in place, so the
    /// selection and scroll position are kept. Skipped while the Launcher tab is not showing.
    /// </summary>
    private void UpdateDashboard()
    {
        if (_hiddenInTray || _killing || IsDisposed || !Visible || tabMain.SelectedTab != tabLauncher)
        {
            return;
        }

        List<AccountLiveStatus> statuses = _processes.GetAllAccountLiveStatuses(_accounts);
        _farmManager?.ApplyStateTo(statuses);
        UpdateFarmTelemetryHeader(statuses);

        if (dgvDashboard.Rows.Count != statuses.Count)
        {
            dgvDashboard.Rows.Clear();

            for (int i = 0; i < statuses.Count; i++)
            {
                dgvDashboard.Rows.Add();
            }
        }

        for (int i = 0; i < statuses.Count; i++)
        {
            AccountLiveStatus status = statuses[i];
            DataGridViewRow row = dgvDashboard.Rows[i];

            bool isMain = i < _accounts.Count && _accounts[i].IsMain;

            string statusText = status.IsInGame
                ? "● In-Game"
                : status.StatusText is "Launching..." or "Disconnected" or "Closed"
                    ? status.StatusText
                    : "Idle";

            SetCell(row, 0, isMain ? $"[MAIN] {YtzName(status.Alias)}" : YtzName(status.Alias));
            SetCell(row, 1, statusText);
            SetCell(row, 2, string.IsNullOrWhiteSpace(status.GameName) ? "-" : status.GameName);
            SetCell(row, 3, status.UptimeFormatted);
            SetCell(row, 4, status.IsInGame ? status.RamMb.ToString(CultureInfo.InvariantCulture) : "-");
            SetCell(row, 5, GetDisconnectReasonText(status));

            row.Cells[1].Style.ForeColor = status.IsInGame ? InGameColor : Color.Empty;
        }
    }

    /// <summary>
    /// Colors a data grid for dark mode, or restores the system look. ThemeManager only sets the
    /// text color on grids, so the cell and header colors are set here.
    /// </summary>
    private static void StyleGrid(DataGridView grid, bool dark)
    {
        if (dark)
        {
            grid.EnableHeadersVisualStyles = false;
            grid.BackgroundColor = ThemeManager.DarkBack;
            grid.GridColor = ThemeManager.DarkBorder;

            grid.DefaultCellStyle.BackColor = ThemeManager.DarkPanel;
            grid.DefaultCellStyle.ForeColor = ThemeManager.DarkText;
            grid.DefaultCellStyle.SelectionBackColor = ThemeManager.DarkButton;
            grid.DefaultCellStyle.SelectionForeColor = ThemeManager.DarkText;

            grid.ColumnHeadersDefaultCellStyle.BackColor = ThemeManager.DarkButton;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = ThemeManager.DarkText;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = ThemeManager.DarkButton;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = ThemeManager.DarkText;
        }
        else
        {
            grid.EnableHeadersVisualStyles = true;
            grid.BackgroundColor = SystemColors.Window;
            grid.GridColor = SystemColors.ControlDark;

            grid.DefaultCellStyle.BackColor = Color.Empty;
            grid.DefaultCellStyle.ForeColor = Color.Empty;
            grid.DefaultCellStyle.SelectionBackColor = Color.Empty;
            grid.DefaultCellStyle.SelectionForeColor = Color.Empty;

            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.Empty;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.Empty;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.Empty;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.Empty;
        }
    }

    // =====================================================================
    // Memory: Eco Mode + Purge RAM, Auto Eco-Purge, Shrink Alts
    // =====================================================================

    private void processes_MemoryTrimmed(int trimmed)
    {
        if (IsDisposed || _killing)
        {
            return;
        }

        lblStatus.Text = trimmed == 0
            ? "Auto-Trim: no Roblox processes could be trimmed."
            : $"Auto-Trim: trimmed {trimmed} Roblox process(es) at {DateTime.Now:HH:mm:ss}.";

        UpdateRamLabel();
    }

    /// <summary>
    /// One Eco Mode pass: BelowNormal priority, Windows Efficiency Mode and CPU core pinning for
    /// every alt, the 400 MB working set cap plus a purge, and (once per window) alt windows
    /// shrunk to 160x120 and minimized. Runs on the UI thread. Returns null (and sets the status
    /// bar) if something unexpected goes wrong.
    /// </summary>
    private EcoResult? RunEcoPass()
    {
        try
        {
            return _processes.EnableEcoModeAndPurgeMemory();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                lblStatus.Text = "Eco Mode failed: " + ex.Message;
            }

            return null;
        }
    }

    private static string DescribeEco(EcoResult result)
    {
        return $"{result.PriorityChanged} alt(s) set to low priority, " +
               $"{result.EfficiencyApplied} in Efficiency Mode, " +
               $"{result.HardCapped} capped at 400 MB, " +
               $"{result.AffinityApplied} pinned to Eco cores, " +
               $"{result.Shrunk} window(s) shrunk, " +
               $"{result.Purged} process(es) purged";
    }

    /// <summary>
    /// Fires every 4 seconds while Auto Eco-Purge is ticked.
    /// </summary>
    private bool _ecoPassRunning;

    private async void ecoTimer_Tick(object? sender, EventArgs e)
    {
        if (_killing || IsDisposed || _trimRunning || _ecoPassRunning || !chkAutoTrim.Checked)
        {
            return;
        }

        // v1.9: the tracked clients are read here (UI thread); every Win32 process / window call
        // and EmptyWorkingSet runs on a thread-pool worker, so Alt-Tab never waits on an eco pass.
        _ecoPassRunning = true;
        EcoResult? result;
        try
        {
            ProcessHelper.EcoSnapshot snapshot = _processes.CaptureEcoSnapshot();
            result = await Task.Run(() => _processes.RunEcoPassWithSnapshot(snapshot));
        }
        catch (Exception ex)
        {
            if (!IsDisposed) lblStatus.Text = "Eco Mode failed: " + ex.Message;
            return;
        }
        finally
        {
            _ecoPassRunning = false;
        }

        if (IsDisposed || !chkAutoTrim.Checked) return;

        lblStatus.Text = $"Auto Eco-Purge at {DateTime.Now:HH:mm:ss}: {DescribeEco(result)}.";
        UpdateRamLabel();
    }

    /// <summary>
    /// Starts or stops Auto Eco-Purge. v2.7: the new state is written to settings.json
    /// (EnableEcoMode) right after this runs, by persistentToggle_CheckedChanged in
    /// Form1.Automation.cs; it is restored by LoadSettingsIntoUi at startup.
    /// </summary>
    private void chkAutoTrim_CheckedChanged(object? sender, EventArgs e)
    {
        if (chkAutoTrim.Checked)
        {
            // 4 second interval; Eco Mode also runs once straight away.
            _ecoTimer.Interval = EcoIntervalMilliseconds;
            _ecoTimer.Start();

            EcoResult? result = RunEcoPass();

            if (result != null)
            {
                lblStatus.Text =
                    $"Auto Eco-Purge on (every 4 s): {DescribeEco(result)}.";
            }

            UpdateRamLabel();
        }
        else
        {
            _ecoTimer.Stop();
            lblStatus.Text =
                "Auto Eco-Purge disabled. Alts keep their low priority, RAM cap and CPU pinning " +
                "until the Roblox clients are restarted.";
        }
    }

    // === Form1.cs | PART 1 OF 8: END ===
    // === Form1.cs | PART 2 OF 8: START ===
    private async void btnTrimRam_Click(object? sender, EventArgs e)
    {
        if (_trimRunning || _killing) return;

        _trimRunning = true;
        btnTrimRam.Enabled = false;
        lblStatus.Text = "Turning on Eco Mode and purging Roblox memory...";

        try
        {
            long before = SystemMonitor.GetSummary().RobloxBytes;

            // Runs on the UI thread: it moves and minimizes windows and updates tracking state.
            EcoResult? result = RunEcoPass();

            if (result == null || IsDisposed) return;

            // Give Windows a moment to apply the purge before measuring again.
            await Task.Delay(500);

            if (IsDisposed) return;

            long after = SystemMonitor.GetSummary().RobloxBytes;
            UpdateRamLabel();

            long saved = Math.Max(0, before - after);

            lblStatus.Text =
                $"Eco Mode: {DescribeEco(result)}. Roblox RAM: {SystemMonitor.FormatBytes(before)} " +
                $"to {SystemMonitor.FormatBytes(after)} (saved {SystemMonitor.FormatBytes(saved)}).";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Eco Mode failed.";
            MessageBox.Show($"Could not run Eco Mode:\n{ex.Message}", "Eco Mode",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _trimRunning = false;

            if (!IsDisposed)
            {
                btnTrimRam.Enabled = true;
            }
        }
    }

    private void btnShrinkAlts_Click(object? sender, EventArgs e)
    {
        try
        {
            int resized = _processes.ShrinkAltWindowsToMicroSize();

            if (resized == 0)
            {
                lblStatus.Text = "Shrink Alts: no alt Roblox windows found.";
                return;
            }

            lblStatus.Text =
                $"Shrunk {resized} alt window(s) to 220x160 (stacked at the top-left corner). " +
                "Use Tile Windows to spread them out again.";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Shrink Alts failed.";
            MessageBox.Show($"Could not resize the alt windows:\n{ex.Message}", "Shrink Alts",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // =====================================================================
    // Settings (settings.json via StorageManager)
    // =====================================================================

    private void LoadSettingsIntoUi()
    {
        _settings = StorageManager.LoadSettings(out string? error);

        if (error != null)
        {
            MessageBox.Show($"Could not read settings.json (defaults will be used):\n{error}",
                "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Setting the controls must not trigger saves or tray changes while loading.
        _loadingSettings = true;
        try
        {
            chkDarkMode.Checked = _settings.DarkMode;
            chkMinimizeToTray.Checked = _settings.MinimizeToTray;
            chkAutoMinimize.Checked = _settings.AutoMinimizeAlts;

            nudLaunchDelay.Value = Math.Clamp(
                _settings.LaunchDelaySeconds,
                StorageManager.MinLaunchDelaySeconds,
                StorageManager.MaxLaunchDelaySeconds);

            nudAntiAfkMinutes.Value = Math.Clamp(
                _settings.AntiAfkMinutes,
                StorageManager.MinAntiAfkMinutes,
                StorageManager.MaxAntiAfkMinutes);

            int keyIndex = cmbKillKey.Items.IndexOf(_settings.KillSwitchKey);
            if (keyIndex >= 0)
            {
                cmbKillKey.SelectedIndex = keyIndex;
            }

            int macroKeyIndex = cmbMacroHotkey.Items.IndexOf(_settings.MacroHotkey ?? "F7");
            cmbMacroHotkey.SelectedIndex = macroKeyIndex >= 0 ? macroKeyIndex : cmbMacroHotkey.Items.IndexOf("F7");

            txtWebhookUrl.Text = _settings.DiscordWebhookUrl ?? string.Empty;
            chkWebhookAlerts.Checked = _settings.EnableWebhookAlerts;

            string macro = _settings.LastMacroText ?? string.Empty;
            txtMacro.Text = macro.Length > txtMacro.MaxLength ? macro.Substring(0, txtMacro.MaxLength) : macro;

            // v2.7: every main toggle comes back exactly as it was left; none is reset to a
            // designer default. These are set before anything can call SaveSettings, so a save
            // can never write a designer default over the stored value. The handlers of Auto
            // Eco-Purge, Auto-Rejoin and Anti-AFK do not check _loadingSettings, so their timers
            // start here just as if the box had been ticked by hand. The kill switch is restored
            // by ArmKillSwitchOnStartup (Form1.Automation.cs), because it needs the window handle.
            // EnableAutoShrink has no checkbox and keeps its stored value.
            chkAutoTrim.Checked = _settings.EnableEcoMode;
            chkAutoRejoin.Checked = _settings.EnableAutoRejoin;
            chkAntiAfk.Checked = _settings.EnableAntiAfk;
            chkAutoThrottleHighRam.Checked = _settings.AutoThrottleHighRam;
            chkSendAltsToSecondaryMonitor.Checked = _settings.SendAltsToSecondaryMonitor;
            chkSpreadAcrossServers.Checked = _settings.SpreadAcrossServers;
        }
        finally
        {
            _loadingSettings = false;
        }

        // v2.7: shrunk and tiled alt windows use Screen 2 when this is on.
        ProcessHelper.SendAltsToSecondaryMonitor = _settings.SendAltsToSecondaryMonitor;

        antiAfkTimer.Interval = GetAntiAfkIntervalMs();
        _processes.ConfigureWebhook(_settings.DiscordWebhookUrl, _settings.EnableWebhookAlerts);

        UpdatePasswordStatus();

        // An old settings.json password hash protected nothing real, so it is removed.
        if (StorageManager.HasStartupPassword(_settings))
        {
            StorageManager.ClearStartupPassword(_settings);

            if (SaveSettings())
            {
                lblStatus.Text =
                    "The old settings.json startup password was removed. " +
                    "Set a new startup password to encrypt accounts.json.";
            }
        }

        if (_settings.DarkMode)
        {
            ApplyTheme(true);
        }
    }

    /// <summary>
    /// Copies the current UI values into the settings object and writes settings.json.
    /// A webhook URL that is not a valid Discord address is not saved. Returns false if the
    /// file could not be written.
    /// v2.7: the six main toggles are copied too, so any save (from any setting) writes their
    /// current state. EnableKillSwitch is not copied here: Form1.Automation.cs saves it on every
    /// change of the checkbox, and a hotkey that could not be registered at startup must not
    /// overwrite the saved choice. EnableAutoShrink (no checkbox) keeps its stored value.
    /// </summary>
    private bool SaveSettings()
    {
        _settings.DarkMode = chkDarkMode.Checked;
        _settings.MinimizeToTray = chkMinimizeToTray.Checked;
        _settings.AutoMinimizeAlts = chkAutoMinimize.Checked;
        _settings.EnableEcoMode = chkAutoTrim.Checked;
        _settings.EnableAutoRejoin = chkAutoRejoin.Checked;
        _settings.EnableAntiAfk = chkAntiAfk.Checked;
        _settings.AutoThrottleHighRam = chkAutoThrottleHighRam.Checked;
        _settings.SendAltsToSecondaryMonitor = chkSendAltsToSecondaryMonitor.Checked;
        _settings.SpreadAcrossServers = chkSpreadAcrossServers.Checked;
        _settings.LaunchDelaySeconds = GetLaunchDelaySeconds();
        _settings.AntiAfkMinutes = GetAntiAfkMinutes();
        _settings.KillSwitchKey = cmbKillKey.SelectedItem as string ?? StorageManager.DefaultKillSwitchKey;
        _settings.MacroHotkey = cmbMacroHotkey.SelectedItem as string ?? "F7";
        _settings.LastMacroText = txtMacro.Text;
        _settings.EnableWebhookAlerts = chkWebhookAlerts.Checked;

        string url = txtWebhookUrl.Text.Trim();
        if (url.Length == 0 || WebhookNotifier.IsValidWebhookUrl(url))
        {
            _settings.DiscordWebhookUrl = url;
        }

        _processes.ConfigureWebhook(_settings.DiscordWebhookUrl, _settings.EnableWebhookAlerts);

        if (!StorageManager.SaveSettings(_settings, out string? error))
        {
            lblStatus.Text = "Could not save settings.json: " + error;
            return false;
        }

        return true;
    }

    private void chkDarkMode_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        ApplyTheme(chkDarkMode.Checked);

        if (SaveSettings())
        {
            lblStatus.Text = chkDarkMode.Checked ? "Dark mode on." : "Dark mode off.";
        }
    }

    private void chkMinimizeToTray_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        if (SaveSettings())
        {
            lblStatus.Text = chkMinimizeToTray.Checked
                ? "Minimize to System Tray on. Minimizing hides the window; Kill Switch, Anti-AFK and Auto-Rejoin keep running."
                : "Minimize to System Tray off.";
        }
    }

    private void chkAutoMinimize_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        if (SaveSettings())
        {
            lblStatus.Text = chkAutoMinimize.Checked
                ? "Auto-Minimize Alts on. Alt windows minimize 10 seconds after launching (the Main account is never minimized)."
                : "Auto-Minimize Alts off.";
        }
    }

    // ---------- Launch delay ----------
    private int GetLaunchDelaySeconds()
    {
        int seconds = (int)nudLaunchDelay.Value;
        return Math.Clamp(seconds, StorageManager.MinLaunchDelaySeconds, StorageManager.MaxLaunchDelaySeconds);
    }

    private void nudLaunchDelay_ValueChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        if (SaveSettings())
        {
            lblStatus.Text = $"Launch delay set to {GetLaunchDelaySeconds()} seconds.";
        }
    }

    // ---------- Discord alerts ----------
    private void chkWebhookAlerts_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        bool urlOk = WebhookNotifier.IsValidWebhookUrl(txtWebhookUrl.Text);

        if (SaveSettings())
        {
            if (!chkWebhookAlerts.Checked)
            {
                lblStatus.Text = "Discord alerts off.";
            }
            else if (!urlOk)
            {
                lblStatus.Text = "Discord alerts on, but no valid webhook URL is set yet, so nothing will be sent.";
            }
            else
            {
                lblStatus.Text = "Discord alerts on.";
            }
        }
    }

    private void txtWebhookUrl_Leave(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        string url = txtWebhookUrl.Text.Trim();
        txtWebhookUrl.Text = url;

        if (url.Length > 0 && !WebhookNotifier.IsValidWebhookUrl(url))
        {
            lblStatus.Text =
                "That is not a Discord webhook URL (https://discord.com/api/webhooks/...). It was not saved.";
            return;
        }

        if (SaveSettings())
        {
            lblStatus.Text = url.Length == 0 ? "Discord webhook URL cleared." : "Discord webhook URL saved.";
        }
    }

    private async void btnTestWebhook_Click(object? sender, EventArgs e)
    {
        string url = txtWebhookUrl.Text.Trim();

        if (!WebhookNotifier.IsValidWebhookUrl(url))
        {
            MessageBox.Show(
                "Enter a Discord webhook URL first. It looks like:\n\n" +
                "https://discord.com/api/webhooks/123456/abcdef...",
                "Test Webhook", MessageBoxButtons.OK, MessageBoxIcon.Information);
            txtWebhookUrl.Focus();
            return;
        }

        btnTestWebhook.Enabled = false;
        lblStatus.Text = "Sending test alert...";

        try
        {
            await WebhookNotifier.SendDiscordAlertAsync(
                url, "Test alert",
                "This is a test from " + AppBrand.Name + ". If you can read this, alerts work.",
                WebhookNotifier.ColorInfo);

            if (IsDisposed) return;

            // WebhookNotifier hides network and Discord errors on purpose, so success cannot be
            // confirmed from here.
            lblStatus.Text = "Test alert sent. Check your Discord channel; a failed send is not reported here.";
        }
        finally
        {
            if (!IsDisposed)
            {
                btnTestWebhook.Enabled = true;
            }
        }
    }

    // ---------- Startup password (encrypts accounts.json) ----------
    private void UpdatePasswordStatus()
    {
        lblPasswordStatus.Text = _accountsPassword != null
            ? "Startup password: set (encrypted)"
            : "Startup password: not set";
    }

    private static bool PasswordsMatch(string? stored, string typed)
    {
        if (stored == null) return false;

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(stored), Encoding.UTF8.GetBytes(typed));
    }

    private void btnStartupPassword_Click(object? sender, EventArgs e)
    {
        bool hasPassword = _accountsPassword != null;

        if (hasPassword)
        {
            // Changing or removing the password requires the current one.
            using var verify = new PasswordDialog(
                "Startup Password", "Enter the current startup password:", false, ThemeManager.IsDark);

            if (verify.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            if (!PasswordsMatch(_accountsPassword, verify.PasswordText))
            {
                MessageBox.Show("That password is not correct.", "Startup Password",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var choice = MessageBox.Show(
                "Do you want to set a NEW startup password?\n\n" +
                "Yes: set a new password\n" +
                "No: remove the startup password (accounts.json is saved unencrypted again)\n" +
                "Cancel: leave it as it is",
                "Startup Password", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

            if (choice == DialogResult.Cancel)
            {
                return;
            }

            if (choice == DialogResult.No)
            {
                string? oldPassword = _accountsPassword;
                _accountsPassword = null;

                if (!SaveAccountsToDisk())
                {
                    _accountsPassword = oldPassword;
                    return;
                }

                UpdatePasswordStatus();
                lblStatus.Text = "Startup password removed. accounts.json is no longer password-encrypted.";
                return;
            }
        }
        else
        {
            var warning = MessageBox.Show(
                "A startup password ENCRYPTS accounts.json. The manager will ask for it every time " +
                "it starts, and nobody can open the accounts without it.\n\n" +
                "There is NO way to recover the password. If you forget it, the saved accounts cannot " +
                "be opened and you would have to add them again.\n\nContinue?",
                "Startup Password", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (warning != DialogResult.Yes)
            {
                return;
            }
        }

        using var setDialog = new PasswordDialog(
            hasPassword ? "New Startup Password" : "Set Startup Password",
            $"Enter a password (at least {StorageManager.MinPasswordLength} characters).",
            true, ThemeManager.IsDark);

        if (setDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string? previousPassword = _accountsPassword;
        _accountsPassword = setDialog.PasswordText;

        if (!SaveAccountsToDisk())
        {
            _accountsPassword = previousPassword;
            return;
        }

        UpdatePasswordStatus();
        lblStatus.Text = hasPassword
            ? "Startup password changed. accounts.json was re-encrypted."
            : "Startup password set. accounts.json is now encrypted.";
    }

    // =====================================================================
    // Theme (styling lives in ThemeManager)
    // =====================================================================

    private void ApplyTheme(bool dark)
    {
        ThemeManager.ApplyTheme(this, dark);

        // The tray menu is not a child control of the form, so it is themed separately.
        ThemeManager.ApplyMenuTheme(trayMenu, dark);

        // Data grids keep their own cell and header colors.
        StyleGrid(dgvDashboard, dark);
        StyleGrid(dgvServers, dark);

        lstAccounts.Invalidate();
        lstGames.Invalidate();
        lstPlayers.Invalidate();
    }

    // =====================================================================
    // System tray (minimize to tray)
    // =====================================================================

    private void Form1_Resize(object? sender, EventArgs e)
    {
        if (!IsHandleCreated || _hiddenInTray) return;

        if (WindowState == FormWindowState.Minimized && chkMinimizeToTray.Checked)
        {
            HideToTray();
        }
    }

    private void HideToTray()
    {
        _hiddenInTray = true;
        trayIcon.Visible = true;
        Hide();

        if (!_trayHintShown)
        {
            _trayHintShown = true;
            trayIcon.ShowBalloonTip(
                2500, AppBrand.Name,
                "Still running in the system tray. Double-click the icon to restore.",
                ToolTipIcon.Info);
        }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        ShowInTaskbar = true;
        Activate();
        BringToFront();

        trayIcon.Visible = false;
        _hiddenInTray = false;

        UpdateRamLabel();
        UpdateDashboard();
    }

    private void trayIcon_DoubleClick(object? sender, EventArgs e)
    {
        RestoreFromTray();
    }

    private void menuRestore_Click(object? sender, EventArgs e)
    {
        RestoreFromTray();
    }

    private async void menuCloseAll_Click(object? sender, EventArgs e)
    {
        await CloseAllRobloxWithUiAsync();
    }

    private void menuExit_Click(object? sender, EventArgs e)
    {
        // Closes the manager normally (timers stop, mutex is released). Roblox clients keep running.
        Close();
    }

    // =====================================================================
    // Global hotkeys: Kill Switch and Macro
    // =====================================================================

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();

            if (id == KillHotkeyId)
            {
                TriggerKillSwitch();
                return;
            }

            if (id == MacroHotkeyId)
            {
                _ = RunMacroBroadcastAsync(true);
                return;
            }

            // Phase 8: F8 = Stop All Macros.
            if (HandleYtzHotkey(id))
            {
                return;
            }
        }

        base.WndProc(ref m);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterKillHotkey();
        UnregisterMacroHotkey();
        base.OnHandleDestroyed(e);
    }

    private static uint GetVirtualKey(string key, uint fallback)
    {
        if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out int fNumber) &&
            fNumber >= 1 && fNumber <= 12)
        {
            return (uint)(0x70 + fNumber - 1); // VK_F1 = 0x70
        }

        return key switch
        {
            "Pause" => 0x13,   // VK_PAUSE
            "End" => 0x23,     // VK_END
            "Delete" => 0x2E,  // VK_DELETE
            _ => fallback
        };
    }

    private bool RegisterKillHotkey()
    {
        UnregisterKillHotkey();

        if (!IsHandleCreated)
        {
            return false;
        }

        string key = cmbKillKey.SelectedItem as string ?? "F6";

        if (_macroHotkeyRegistered && string.Equals(key, cmbMacroHotkey.SelectedItem as string, StringComparison.Ordinal))
        {
            if (StartupOptions.LayoutAuditFolder == null) // an unattended audit never stops on a box
            MessageBox.Show($"{key} is already the macro hotkey. The kill switch needs a different key.\n\n" +
                "Change either hotkey and try again.",
                "Kill Switch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        if (!RegisterHotKey(Handle, KillHotkeyId, MOD_NOREPEAT, GetVirtualKey(key, 0x75)))
        {
            int err = Marshal.GetLastWin32Error();
            string reason = err == ERROR_HOTKEY_ALREADY_REGISTERED
                ? "Another program is already using that key."
                : $"Windows error {err}.";

            if (StartupOptions.LayoutAuditFolder == null) // an unattended audit never stops on a box

            MessageBox.Show($"Could not register {key} as the kill switch hotkey.\n\n{reason}\n\n" +
                "Pick a different key and try again.",
                "Kill Switch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        _hotkeyRegistered = true;
        return true;
    }

    private void UnregisterKillHotkey()
    {
        if (_hotkeyRegistered && IsHandleCreated)
        {
            UnregisterHotKey(Handle, KillHotkeyId);
        }

        _hotkeyRegistered = false;
    }

    private void chkKillSwitch_CheckedChanged(object? sender, EventArgs e)
    {
        if (_suppressKillEvents) return;

        if (chkKillSwitch.Checked)
        {
            if (RegisterKillHotkey())
            {
                lblStatus.Text = $"Kill switch armed on {cmbKillKey.SelectedItem}. " +
                                 "Pressing it closes all Roblox clients and this manager.";
            }
            else
            {
                _suppressKillEvents = true;
                chkKillSwitch.Checked = false;
                _suppressKillEvents = false;
                lblStatus.Text = "Kill switch could not be enabled.";
            }
        }
        else
        {
            UnregisterKillHotkey();
            lblStatus.Text = "Kill switch disabled.";
        }
    }

    private void cmbKillKey_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_suppressKillEvents || _loadingSettings) return;

        // The chosen key is remembered in settings.json.
        SaveSettings();

        // Re-register on the new key if the kill switch is currently armed.
        if (chkKillSwitch.Checked)
        {
            if (RegisterKillHotkey())
            {
                lblStatus.Text = $"Kill switch moved to {cmbKillKey.SelectedItem}.";
            }
            else
            {
                _suppressKillEvents = true;
                chkKillSwitch.Checked = false;
                _suppressKillEvents = false;
                lblStatus.Text = "Kill switch disabled: the new key could not be registered.";
            }
        }
    }

    // === Form1.cs | PART 2 OF 8: END ===
    // === Form1.cs | PART 3 OF 8: START ===
    // ---------- Macro hotkey ----------
    private bool RegisterMacroHotkey(bool showErrors)
    {
        UnregisterMacroHotkey();

        if (!IsHandleCreated)
        {
            return false;
        }

        string key = cmbMacroHotkey.SelectedItem as string ?? "F7";
        string? problem = null;

        if (chkKillSwitch.Checked && string.Equals(key, cmbKillKey.SelectedItem as string, StringComparison.Ordinal))
        {
            problem = $"{key} is already the kill switch key. The macro hotkey needs a different key.";
        }
        else if (!RegisterHotKey(Handle, MacroHotkeyId, MOD_NOREPEAT, GetVirtualKey(key, 0x76)))
        {
            int err = Marshal.GetLastWin32Error();
            problem = err == ERROR_HOTKEY_ALREADY_REGISTERED
                ? $"Another program is already using {key}."
                : $"Could not register {key} (Windows error {err}).";
        }

        if (problem != null)
        {
            if (showErrors && StartupOptions.LayoutAuditFolder == null)
            {
                MessageBox.Show(problem + "\n\nPick a different macro hotkey.", "Macro Hotkey",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            lblStatus.Text = "Macro hotkey is off: " + problem;
            return false;
        }

        _macroHotkeyRegistered = true;
        return true;
    }

    private void UnregisterMacroHotkey()
    {
        if (_macroHotkeyRegistered && IsHandleCreated)
        {
            UnregisterHotKey(Handle, MacroHotkeyId);
        }

        _macroHotkeyRegistered = false;
    }

    private void cmbMacroHotkey_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        SaveSettings();

        if (RegisterMacroHotkey(true))
        {
            lblStatus.Text = $"Macro hotkey set to {cmbMacroHotkey.SelectedItem}.";
        }
    }

    /// <summary>
    /// Kills every RobloxPlayerBeta process, releases the mutex, and exits the manager.
    /// Runs with no confirmation on purpose: it is an emergency stop. Works while the window
    /// is hidden in the system tray.
    /// </summary>
    private void TriggerKillSwitch()
    {
        if (_killing) return;
        _killing = true;

        try
        {
            antiAfkTimer.Stop();
            rejoinTimer.Stop();
            monitorTimer.Stop();
            _ramTimer.Stop();
            _ecoTimer.Stop();
            _processes.AutoTrimMemory = false;
            _processes.SetKeepAwake(false);
            _launchCts.Cancel();

            // v2.8.3: the Kill Switch is a manual close of everything: nothing is wanted online.
            ForgetAllDesiredRunning();

            _processes.KillAllRobloxImmediately();

            UnregisterKillHotkey();
            UnregisterMacroHotkey();
            _processes.ReleaseMutex();

            trayIcon.Visible = false;
        }
        finally
        {
            Application.Exit();
        }
    }

    // =====================================================================
    // Multi-Box Macro and Lowest-Pop Auto-Hop
    // =====================================================================

    private void txtMacro_Leave(object? sender, EventArgs e)
    {
        if (_loadingSettings) return;

        if (!string.Equals(_settings.LastMacroText, txtMacro.Text, StringComparison.Ordinal))
        {
            SaveSettings();
        }
    }

    private async void btnBroadcastMacro_Click(object? sender, EventArgs e)
    {
        await RunMacroBroadcastAsync(false);
    }

    /// <summary>
    /// Sends the macro to every Roblox window (or only the alts). Used by the button and by the
    /// macro hotkey. Never throws.
    /// </summary>
    private async Task RunMacroBroadcastAsync(bool fromHotkey)
    {
        if (_macroRunning || _killing || IsDisposed) return;

        string text = txtMacro.Text;
        bool pressEnter = chkPressEnter.Checked;

        if (string.IsNullOrWhiteSpace(text) && !pressEnter && BuildPerAccountMacroOverrides().Count == 0)
        {
            lblStatus.Text = "Macro is empty. Type something in the Multi-Box Macro box first.";

            if (!fromHotkey)
            {
                MessageBox.Show("The macro is empty. Type keys such as /e dance or {SPACE} first.",
                    "Multi-Box Macro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            return;
        }

        _macroRunning = true;
        btnBroadcastMacro.Enabled = false;

        try
        {
            HashSet<int>? exclude = null;

            if (chkMacroAltsOnly.Checked)
            {
                exclude = new HashSet<int>(_processes.GetTrackedClients()
                    .Where(t => t.IsMain && !t.Exited)
                    .Select(t => t.Pid));
            }

            lblStatus.Text = "Broadcasting macro...";
            _ytzAbortMacros = false; // Phase 8: Stop All Macros (F8) aborts this broadcast.

            MacroResult result = await BroadcastManualMacroAsync(
                text, pressEnter, (int)nudMacroDelay.Value, exclude, () => _killing || IsDisposed || _ytzAbortMacros);

            if (IsDisposed || _killing) return;

            if (result.WindowCount == 0)
            {
                lblStatus.Text = DescribeEmptyMacroResult(result);
            }
            else if (result.Aborted)
            {
                lblStatus.Text = $"Macro stopped early ({result.Succeeded} of {result.WindowCount} windows).";
            }
            else
            {
                lblStatus.Text = $"Macro sent to {result.Succeeded} of {result.WindowCount} Roblox window(s).";

                if (result.Succeeded < result.WindowCount && !fromHotkey)
                {
                    MessageBox.Show(
                        $"Only {result.Succeeded} of {result.WindowCount} window(s) accepted the keys.\n\n" +
                        "Common cause: Roblox is running as Administrator while this app is not, so " +
                        "Windows blocks the input or the focus change.",
                        "Multi-Box Macro", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        catch (ArgumentException ex)
        {
            lblStatus.Text = "Macro not sent: " + ex.Message;

            if (!fromHotkey)
            {
                MessageBox.Show(ex.Message, "Multi-Box Macro", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Macro failed.";

            if (!fromHotkey)
            {
                MessageBox.Show($"The macro could not be sent:\n{ex.Message}", "Multi-Box Macro",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            _macroRunning = false;

            if (!IsDisposed)
            {
                btnBroadcastMacro.Enabled = true;
            }
        }
    }

    private async void btnLowPopHop_Click(object? sender, EventArgs e)
    {
        if (_hopping || _launchRunning || _killing) return;

        if (!TryReadPlaceId(out long placeId)) return;

        int maxPlayers = (int)nudHopMaxPlayers.Value;

        _hopping = true;
        btnLowPopHop.Enabled = false;
        lblStatus.Text = $"Looking for a quiet server (at most {maxPlayers} players)...";

        string? jobId;

        try
        {
            jobId = await ServerBrowser.GetBestLowPopServerAsync(
                placeId.ToString(CultureInfo.InvariantCulture), maxPlayers, _launchCts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is ArgumentException)
        {
            lblStatus.Text = "Auto-Hop failed.";
            MessageBox.Show($"Could not get the server list:\n\n{ex.Message}", "Lowest-Pop Auto-Hop",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            _hopping = false;

            if (!IsDisposed)
            {
                btnLowPopHop.Enabled = true;
            }
        }

        if (IsDisposed || _killing) return;

        if (jobId == null)
        {
            lblStatus.Text = "Auto-Hop: no server with that few players was found.";
            MessageBox.Show(
                $"No public server with {maxPlayers} players or fewer (and free space) was found in the " +
                "first 50 servers.\n\nRaise the player limit and try again.",
                "Lowest-Pop Auto-Hop", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Put the server into the Launcher so it can also be used with the normal buttons.
        cmbServerMode.SelectedIndex = 2;
        UpdateServerModeUi();
        txtTarget.Text = jobId;

        List<SavedAccount> selected = GetAccountsForGroupFilter(out string description);

        if (selected.Count == 0)
        {
            lblStatus.Text = $"Found server {jobId}. It is in the Launcher target box (no accounts match the filter).";
            return;
        }

        var confirm = MessageBox.Show(
            $"Found a quiet server:\n{jobId}\n\nLaunch {selected.Count} account(s) ({description}) into it now?",
            "Lowest-Pop Auto-Hop", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes)
        {
            lblStatus.Text = $"Found server {jobId}. It is in the Launcher target box.";
            return;
        }

        await LaunchBatchAsync(
            selected.Select(a => a.Clone()).ToList(), LaunchTarget.ForJob(placeId, jobId), description, false);
    }

    // =====================================================================
    // Server Browser tab
    // =====================================================================

    private async void btnFetchServers_Click(object? sender, EventArgs e)
    {
        if (_fetchingServers || _killing) return;

        string placeText = txtServerPlaceId.Text.Trim();

        // Convenience: reuse the Launcher's PlaceId when the box is empty.
        if (placeText.Length == 0)
        {
            placeText = txtPlaceId.Text.Trim();
            txtServerPlaceId.Text = placeText;
        }

        _fetchingServers = true;
        btnFetchServers.Enabled = false;
        lblServerStatus.Text = "Fetching servers...";

        try
        {
            List<PublicServerInfo> servers = await ServerBrowser.GetPublicServersAsync(
                placeText, 1, _launchCts.Token);

            if (IsDisposed) return;

            _servers = servers;
            _serversPlaceId = long.Parse(placeText, NumberStyles.None, CultureInfo.InvariantCulture)
                .ToString(CultureInfo.InvariantCulture);

            // Phase 8: sorted / filtered by the quick-filter buttons; each row's Tag is the server.
            RenderYtzServers();

            if (servers.Count == 0) lblServerStatus.Text = "No public servers found for that place.";
            lblStatus.Text = lblServerStatus.Text;
        }
        catch (OperationCanceledException)
        {
            // Closing the form.
        }
        catch (ArgumentException ex)
        {
            lblServerStatus.Text = "Invalid PlaceId.";
            MessageBox.Show(ex.Message, "Server Browser", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
        {
            lblServerStatus.Text = "Could not fetch servers.";
            MessageBox.Show($"Could not get the server list:\n\n{ex.Message}", "Server Browser",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _fetchingServers = false;

            if (!IsDisposed)
            {
                btnFetchServers.Enabled = true;
            }
        }
    }

    private async void btnLaunchIntoServer_Click(object? sender, EventArgs e)
    {
        if (_launchRunning || _killing) return;

        // Phase 8: the real JobId is on the row (the cell may be masked by Streamer Privacy Mode).
        string jobId = SelectedYtzServer()?.JobId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(jobId))
        {
            MessageBox.Show("Fetch the servers and select one in the list first.", "No Server Selected",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!long.TryParse(_serversPlaceId, NumberStyles.None, CultureInfo.InvariantCulture, out long placeId) ||
            placeId <= 0)
        {
            MessageBox.Show("Fetch the servers again first.", "Server Browser",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_accounts.Count == 0)
        {
            MessageBox.Show("There are no saved accounts to launch. Save at least one account first.",
                "No Accounts", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        List<SavedAccount> selected = GetAccountsForGroupFilter(out string description);

        if (selected.Count == 0)
        {
            MessageBox.Show(
                $"No accounts match the Group Filter ({description}).\n\n" +
                "Pick another filter on the Launcher tab.",
                "Nothing to Launch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"Launch {selected.Count} account(s) ({description}) into server\n{jobId}\nof place {placeId}?\n\n" +
            "The accounts chosen by the Group Filter on the Launcher tab are used. " +
            "Per-account custom targets are ignored for this launch.",
            "Launch Into Server", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes) return;

        await LaunchBatchAsync(
            selected.Select(a => a.Clone()).ToList(), LaunchTarget.ForJob(placeId, jobId), description, false);
    }

    // =====================================================================
    // Accounts (accounts.json via StorageManager)
    // =====================================================================

    private void LoadAccounts()
    {
        _accounts = StorageManager.LoadAccounts(out string? error);

        if (error != null)
        {
            MessageBox.Show($"Could not read accounts.json:\n{error}",
                "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Saves accounts.json. When a startup password is active, the file is saved encrypted
    /// with it; otherwise it is saved as a plain list.
    /// </summary>
    private bool SaveAccountsToDisk()
    {
        string? error;
        bool saved = _accountsPassword != null
            ? StorageManager.SaveAccountsWithPassword(_accounts, _accountsPassword, out error)
            : StorageManager.SaveAccounts(_accounts, out error);

        if (saved)
        {
            return true;
        }

        MessageBox.Show($"Could not write accounts.json:\n{error}",
            "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        return false;
    }

    private string GetAccountDisplayText(SavedAccount account)
    {
        string alias = YtzName(account.Alias); // Phase 8: Streamer Privacy Mode.
        string text = account.IsMain ? $"[MAIN] {alias}" : alias;

        if (!string.IsNullOrWhiteSpace(account.GroupTag))
        {
            text += $"  ({account.GroupTag})";
        }

        if (_expiredAliases.Contains(account.Alias))
        {
            text += "  [EXPIRED]";
        }

        return text;
    }

    private void RefreshList(string? selectAlias = null)
    {
        lstAccounts.BeginUpdate();
        lstAccounts.Items.Clear();
        foreach (var account in _accounts)
        {
            lstAccounts.Items.Add(GetAccountDisplayText(account));
        }
        lstAccounts.EndUpdate();

        if (selectAlias != null)
        {
            int idx = _accounts.FindIndex(a =>
                string.Equals(a.Alias, selectAlias, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) lstAccounts.SelectedIndex = idx;
        }

        RefreshGroupFilter();
        UpdateSelectedInfo();
        lstAccounts.Invalidate();
        UpdateDashboard();
    }

    private SavedAccount? GetSelectedAccount()
    {
        int index = lstAccounts.SelectedIndex;
        return index >= 0 && index < _accounts.Count ? _accounts[index] : null;
    }

    private void UpdateSelectedInfo()
    {
        var account = GetSelectedAccount();
        if (account == null)
        {
            lblSelectedInfo.Text = "Selected account: (none selected)";
        }
        else
        {
            lblSelectedInfo.Text = "Selected account: " + GetAccountDisplayText(account);
        }
    }

    private void lstAccounts_SelectedIndexChanged(object? sender, EventArgs e)
    {
        UpdateSelectedInfo();
    }

    // ---------- Reordering (saved immediately) ----------
    private void btnMoveUp_Click(object? sender, EventArgs e)
    {
        MoveSelectedAccount(-1);
    }

    private void btnMoveDown_Click(object? sender, EventArgs e)
    {
        MoveSelectedAccount(1);
    }

    private void MoveSelectedAccount(int direction)
    {
        int index = lstAccounts.SelectedIndex;

        if (index < 0 || index >= _accounts.Count)
        {
            MessageBox.Show("Select an account to move.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        int newIndex = index + direction;

        if (newIndex < 0 || newIndex >= _accounts.Count)
        {
            // Already at the top or bottom.
            return;
        }

        SavedAccount account = _accounts[index];

        _accounts.RemoveAt(index);
        _accounts.Insert(newIndex, account);

        if (!SaveAccountsToDisk())
        {
            // Put it back exactly where it was.
            _accounts.RemoveAt(newIndex);
            _accounts.Insert(index, account);

            RefreshList(account.Alias);
            return;
        }

        RefreshList(account.Alias);
        lblStatus.Text = $"Moved '{account.Alias}' {(direction < 0 ? "up" : "down")} (position {newIndex + 1} of {_accounts.Count}).";
    }

    // ---------- Show / hide cookie ----------
    private void chkShowCookie_CheckedChanged(object? sender, EventArgs e)
    {
        // Masked by default. Saved cookies are never loaded into this box, so only what you type
        // or paste here can be revealed.
        txtToken.UseSystemPasswordChar = !chkShowCookie.Checked;
    }

    // ---------- Live status circle (owner-drawn list) ----------
    private void lstAccounts_DrawItem(object? sender, DrawItemEventArgs e)
    {
        // Phase 5: YTZStrap dark rows (alternating shading, emerald selection and status badge).
        if (ThemeManager.IsDark)
        {
            DrawYtzAccountRow(e);
            return;
        }

        e.DrawBackground();

        if (e.Index < 0 || e.Index >= _accounts.Count)
        {
            return;
        }

        var account = _accounts[e.Index];
        bool running = _processes.IsAccountRunning(account.Alias);
        bool expired = _expiredAliases.Contains(account.Alias);
        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

        Graphics g = e.Graphics;
        SmoothingMode oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Green circle when RobloxPlayerBeta is running for this account, gray otherwise.
        const int diameter = 12;
        int x = e.Bounds.Left + 8;
        int y = e.Bounds.Top + (e.Bounds.Height - diameter) / 2;
        Color circleColor = running ? InGameColor : Color.FromArgb(160, 160, 160);
        using (var brush = new SolidBrush(circleColor))
        {
            g.FillEllipse(brush, x, y, diameter, diameter);
        }

        g.SmoothingMode = oldMode;

        string text = GetAccountDisplayText(account);

        Color textColor = selected
            ? SystemColors.HighlightText
            : expired ? ThemeManager.ErrorText : lstAccounts.ForeColor;

        var textBounds = new Rectangle(
            e.Bounds.Left + 28, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 28), e.Bounds.Height);

        TextRenderer.DrawText(
            g, text, e.Font ?? lstAccounts.Font, textBounds, textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        e.DrawFocusRectangle();
    }

    // ---------- Add / Edit accounts ----------
    private void SetEditMode(SavedAccount? account)
    {
        _editingAccount = account;

        if (account == null)
        {
            grpEditor.Text = "Add / Edit Account";
            btnSave.Text = "Save Account";
            btnCancelEdit.Enabled = false;
            txtToken.PlaceholderText = ".ROBLOSECURITY cookie";
            lblEditHint.Text = "Add a new account, or select one in the list and click Edit Selected.";
        }
        else
        {
            grpEditor.Text = "Editing Account";
            btnSave.Text = "Update Account";
            btnCancelEdit.Enabled = true;
            txtToken.PlaceholderText = "Leave blank to keep current cookie";
            lblEditHint.Text = $"Editing '{account.Alias}'. Leave the cookie box blank to keep the existing cookie.";
        }
    }

    private void ClearAccountEditor()
    {
        txtAlias.Clear();
        txtToken.Clear();
        txtGroupTag.Clear();
        txtCustomPlaceId.Clear();
        txtCustomPrivateLink.Clear();
        LoadCustomMacroIntoUi(null);
    }

    private void btnEdit_Click(object? sender, EventArgs e)
    {
        var account = GetSelectedAccount();
        if (account == null)
        {
            MessageBox.Show("Select an account to edit.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        txtAlias.Text = account.Alias;
        txtGroupTag.Text = account.GroupTag;
        txtCustomPlaceId.Text = account.CustomPlaceId;
        txtCustomPrivateLink.Text = account.CustomPrivateLink;
        LoadCustomMacroIntoUi(account);
        txtToken.Clear(); // The old cookie is never shown; blank means "keep it".
        SetEditMode(account);
        txtAlias.Focus();
        txtAlias.SelectAll();
        lblStatus.Text = $"Editing '{account.Alias}'.";
    }

    private void btnCancelEdit_Click(object? sender, EventArgs e)
    {
        SetEditMode(null);
        ClearAccountEditor();
        lblStatus.Text = "Edit cancelled.";
    }

    // === Form1.cs | PART 3 OF 8: END ===
    // === Form1.cs | PART 4 OF 8: START ===
    /// <summary>
    /// Checks the optional per-account launch overrides: the Custom Place ID must be a positive
    /// number and the Custom Private Link must contain a usable link code.
    /// </summary>
    private bool ValidateCustomTargets(string customPlaceId, string customPrivateLink)
    {
        if (customPlaceId.Length > 0 &&
            (!long.TryParse(customPlaceId, NumberStyles.None, CultureInfo.InvariantCulture, out long place) || place <= 0))
        {
            MessageBox.Show("The Custom Place ID must be a number, or blank.", "Invalid Custom Place ID",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txtCustomPlaceId.Focus();
            return false;
        }

        if (customPrivateLink.Length > 0 &&
            !RobloxLauncher.TryParsePrivateServerCode(customPrivateLink, out _, out string linkError))
        {
            MessageBox.Show(linkError, "Invalid Custom Private Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txtCustomPrivateLink.Focus();
            return false;
        }

        return true;
    }

    private void btnSave_Click(object? sender, EventArgs e)
    {
        string alias = txtAlias.Text.Trim();
        string token = txtToken.Text.Trim();
        string groupTag = txtGroupTag.Text.Trim();
        string customPlaceId = txtCustomPlaceId.Text.Trim();
        string customPrivateLink = txtCustomPrivateLink.Text.Trim();

        if (string.IsNullOrWhiteSpace(alias))
        {
            MessageBox.Show("Please enter an alias.", "Missing Alias",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (groupTag.Length > MaxGroupTagLength)
        {
            MessageBox.Show($"The group tag can be at most {MaxGroupTagLength} characters.", "Group Tag Too Long",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!ValidateCustomTargets(customPlaceId, customPrivateLink))
        {
            return;
        }

        if (_editingAccount != null)
        {

            SaveEditedAccount(_editingAccount, alias, token, groupTag, customPlaceId, customPrivateLink);
            return;
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            MessageBox.Show("Please enter a .ROBLOSECURITY token.", "Missing Token",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            string encrypted = StorageManager.EncryptToken(token);

            var existing = _accounts.FirstOrDefault(a =>
                string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase));

            string? oldCookie = existing?.EncryptedCookie;
            string? oldTag = existing?.GroupTag;
            string? oldCustomPlace = existing?.CustomPlaceId;
            string? oldCustomLink = existing?.CustomPrivateLink;
            string? oldCustomMacro = existing?.CustomMacroText;
            SavedAccount target;

            if (existing != null)
            {
                // Updating the token keeps the account's IsMain flag. Blank optional fields keep
                // their old values (use Edit Selected to clear them).
                existing.EncryptedCookie = encrypted;
                if (groupTag.Length > 0) existing.GroupTag = groupTag;
                if (customPlaceId.Length > 0) existing.CustomPlaceId = customPlaceId;
                if (customPrivateLink.Length > 0) existing.CustomPrivateLink = customPrivateLink;

                target = existing;
            }
            else
            {
                target = new SavedAccount
                {
                    Alias = alias,
                    EncryptedCookie = encrypted,
                    GroupTag = groupTag,
                    IsMain = false,
                    CustomPlaceId = customPlaceId,
                    CustomPrivateLink = customPrivateLink
                };
                _accounts.Add(target);
            }

            ApplyCustomMacroFromUi(target, keepWhenBlank: existing != null);

            if (!SaveAccountsToDisk())
            {
                if (existing != null)
                {
                    existing.EncryptedCookie = oldCookie ?? string.Empty;
                    existing.GroupTag = oldTag ?? string.Empty;
                    existing.CustomPlaceId = oldCustomPlace ?? string.Empty;
                    existing.CustomPrivateLink = oldCustomLink ?? string.Empty;
                    existing.CustomMacroText = oldCustomMacro ?? string.Empty;
                }
                else
                {
                    _accounts.Remove(target);
                }

                return;
            }

            // A new cookie has not been checked yet, so any old [EXPIRED] mark no longer applies.
            _expiredAliases.Remove(target.Alias);

            RefreshList(target.Alias);
            ClearAccountEditor();
            lblStatus.Text = $"Saved account '{target.Alias}'.";
            OnAccountCookieSaved(token);
        }
        catch (CryptographicException ex)
        {
            MessageBox.Show($"Encryption failed:\n{ex.Message}", "Encryption Error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unexpected error while saving:\n{ex.Message}", "Error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveEditedAccount(SavedAccount account, string newAlias, string newToken, string newGroupTag,
        string newCustomPlaceId, string newCustomPrivateLink)
    {
        bool aliasTaken = _accounts.Any(a =>
            !ReferenceEquals(a, account) &&
            string.Equals(a.Alias, newAlias, StringComparison.OrdinalIgnoreCase));

        if (aliasTaken)
        {
            MessageBox.Show($"Another account is already named '{newAlias}'. Choose a different alias.",
                "Alias In Use", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string oldAlias = account.Alias;
        string oldEncrypted = account.EncryptedCookie;
        string oldTag = account.GroupTag;
        string oldCustomPlace = account.CustomPlaceId;
        string oldCustomLink = account.CustomPrivateLink;
        string oldCustomMacro = account.CustomMacroText;

        void Revert()
        {
            account.Alias = oldAlias;
            account.EncryptedCookie = oldEncrypted;
            account.GroupTag = oldTag;
            account.CustomPlaceId = oldCustomPlace;
            account.CustomPrivateLink = oldCustomLink;
            account.CustomMacroText = oldCustomMacro;
        }

        try
        {
            account.Alias = newAlias;
            account.GroupTag = newGroupTag;

            // In edit mode the boxes are the full truth, so blank clears an override.
            account.CustomPlaceId = newCustomPlaceId;
            account.CustomPrivateLink = newCustomPrivateLink;
            ApplyCustomMacroFromUi(account);
            // A blank cookie box keeps the old cookie; otherwise replace it.
            if (!string.IsNullOrWhiteSpace(newToken))
            {
                account.EncryptedCookie = StorageManager.EncryptToken(newToken);
            }

            if (!SaveAccountsToDisk())
            {
                Revert();
                return;
            }

            if (!string.IsNullOrWhiteSpace(newToken))
            {
                OnAccountCookieSaved(newToken);
            }
        }
        catch (CryptographicException ex)
        {
            Revert();
            MessageBox.Show($"Encryption failed:\n{ex.Message}", "Encryption Error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // Keep the live-status tracking and the automation state attached to the renamed account.
        // v2.7: FarmAutomationManager.RenameAccount also moves the account's lifetime stats
        // (merged if the new alias already had some) and saves stats.json straight away.
        _processes.RenameAccount(oldAlias, newAlias);
        _farmManager?.RenameAccount(oldAlias, newAlias);

        bool cookieChanged = !string.IsNullOrWhiteSpace(newToken);

        // Carry the [EXPIRED] mark over a rename, but drop it when the cookie was replaced.
        bool wasExpired = _expiredAliases.Remove(oldAlias);
        if (wasExpired && !cookieChanged)
        {
            _expiredAliases.Add(newAlias);
        }

        SetEditMode(null);
        ClearAccountEditor();
        RefreshList(newAlias);

        lblStatus.Text = cookieChanged
            ? $"Updated '{newAlias}' (alias, group, custom targets and cookie)."
            : $"Updated '{newAlias}' (cookie unchanged).";
    }

    private void btnDelete_Click(object? sender, EventArgs e)
    {
        var account = GetSelectedAccount();
        if (account == null)
        {
            MessageBox.Show("Select an account to delete.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string alias = account.Alias;
        int oldIndex = _accounts.IndexOf(account);

        string prompt = account.IsMain
            ? $"'{alias}' is your Main Account. Delete it anyway?"
            : $"Delete account '{alias}'?";

        var confirm = MessageBox.Show(prompt, "Confirm Delete",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        _accounts.Remove(account);
        if (SaveAccountsToDisk())
        {
            // Forget the deleted account's rejoin backoff and rotation state.
            _farmManager?.ResetAccount(account.Alias);

            if (ReferenceEquals(_editingAccount, account))
            {
                SetEditMode(null);
                ClearAccountEditor();
            }

            _expiredAliases.Remove(alias);

            // Stop tracking it (the Roblox window itself, if any, is left alone).
            _processes.StopTracking(alias);

            RefreshList();
            lblStatus.Text = $"Deleted account '{alias}'.";
        }
        else
        {
            // Saving failed, so put the account back where it was.
            _accounts.Insert(Math.Clamp(oldIndex, 0, _accounts.Count), account);
            RefreshList(alias);
        }
    }

    // ---------- Main Account designation ----------
    private void btnSetMain_Click(object? sender, EventArgs e)
    {
        var account = GetSelectedAccount();
        if (account == null)
        {
            MessageBox.Show("Select an account to set as your Main Account.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (account.IsMain)
        {
            lblStatus.Text = $"'{account.Alias}' is already your Main Account.";
            return;
        }

        // Only one account can be main at a time.
        foreach (var a in _accounts)
        {
            a.IsMain = false;
        }
        account.IsMain = true;

        if (!SaveAccountsToDisk()) return;

        RefreshList(account.Alias);
        lblStatus.Text = $"'{account.Alias}' is now your Main Account.";
    }

    // ---------- Cookie Health Check ----------
    private async void btnCheckCookies_Click(object? sender, EventArgs e)
    {
        if (_checkingCookies || _killing) return;

        if (_accounts.Count == 0)
        {
            MessageBox.Show("There are no saved accounts to check. Save at least one account first.",
                "No Accounts", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Snapshot so edits made while the check runs cannot disturb the loop.
        var results = _accounts
            .Select(a => new CookieCheckResult
            {
                Account = a,
                Alias = a.Alias,
                EncryptedCookie = a.EncryptedCookie
            })
            .ToList();

        _checkingCookies = true;
        btnCheckCookies.Enabled = false;

        bool cancelled = false;

        try
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (_launchCts.IsCancellationRequested || IsDisposed)
                {
                    cancelled = true;
                    break;
                }

                var result = results[i];
                lblStatus.Text = $"Checking cookie {i + 1} of {results.Count}: {result.Alias}...";

                try
                {
                    string cookie = StorageManager.DecryptToken(result.EncryptedCookie);
                    var (isValid, username) = await RobloxLauncher.CheckCookieHealthAsync(cookie);

                    result.IsValid = isValid;
                    result.Username = username;
                }
                catch (Exception ex)
                {
                    // Could not be checked: never report this as expired.
                    result.IsValid = null;
                    RobloxLauncher.DescribeLaunchError(ex, out string title);
                    result.Problem = $"{title}: {ex.Message.Split('\n')[0]}";
                }

                if (i < results.Count - 1)
                {
                    try
                    {
                        await Task.Delay(CookieCheckDelayMilliseconds, _launchCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                        break;
                    }
                }
            }
        }
        finally
        {
            _checkingCookies = false;

            if (!IsDisposed)
            {
                btnCheckCookies.Enabled = true;
            }
        }

        // The form was closed mid-check; nothing left to update or report.
        if (cancelled || IsDisposed || _killing) return;

        ApplyCookieCheckResults(results);
        NoteYtzCookieChecks(results.Where(r => _accounts.Contains(r.Account) && r.Account.EncryptedCookie == r.EncryptedCookie)
            .Select(r => (r.Account, r.IsValid))); // v1.6: Cookie Health pills
    }

    private void ApplyCookieCheckResults(List<CookieCheckResult> results)
    {
        // Only apply a result if the account still exists and its cookie was not replaced meanwhile.
        bool IsStillCurrent(CookieCheckResult r) =>
            _accounts.Contains(r.Account) &&
            string.Equals(r.Account.EncryptedCookie, r.EncryptedCookie, StringComparison.Ordinal);

        var current = results.Where(IsStillCurrent).ToList();

        string? selectedAlias = GetSelectedAccount()?.Alias;

        foreach (var r in current)
        {
            if (r.IsValid == false)
            {
                _expiredAliases.Add(r.Account.Alias);
            }
            else if (r.IsValid == true)
            {
                _expiredAliases.Remove(r.Account.Alias);
            }
        }

        int validCount = current.Count(r => r.IsValid == true);
        int expiredCount = current.Count(r => r.IsValid == false);
        var unchecked_ = current.Where(r => r.IsValid == null).ToList();

        RefreshList(selectedAlias);

        // Offer to rename valid accounts to their real Roblox usernames.
        int renamed = 0;
        var wantRename = current
            .Where(r => r.IsValid == true &&
                        !string.IsNullOrWhiteSpace(r.Username) &&
                        !string.Equals(r.Account.Alias, r.Username, StringComparison.Ordinal))
            .ToList();

        if (wantRename.Count > 0)
        {
            string preview = string.Join("\n",
                wantRename.Take(8).Select(r => $"   {r.Account.Alias}  ->  {r.Username}"));
            if (wantRename.Count > 8)
            {
                preview += $"\n   ...and {wantRename.Count - 8} more";
            }

            var answer = MessageBox.Show(
                $"{wantRename.Count} valid account(s) have an alias that differs from the real " +
                "Roblox username:\n\n" + preview +
                "\n\nRename them to their Roblox usernames?",
                "Update Aliases", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (answer == DialogResult.Yes)
            {
                renamed = RenameAccountsToUsernames(wantRename);
            }
        }

        string summary =
            $"Cookie check: {validCount} valid, {expiredCount} expired, " +
            $"{unchecked_.Count} could not be checked.";

        if (renamed > 0)
        {
            summary += $" Renamed {renamed}.";
        }

        lblStatus.Text = summary;

        if (unchecked_.Count > 0)
        {
            MessageBox.Show(
                $"{unchecked_.Count} account(s) could not be checked. They were NOT marked as expired:\n\n" +
                string.Join("\n", unchecked_.Select(r => $"{r.Account.Alias}: {r.Problem}")) +
                "\n\nTry again in a moment.",
                "Cookie Check", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private int RenameAccountsToUsernames(List<CookieCheckResult> candidates)
    {
        var done = new List<(SavedAccount account, string oldAlias)>();

        foreach (var r in candidates)
        {
            var account = r.Account;
            string newAlias = r.Username.Trim();

            bool clash = _accounts.Any(a =>
                !ReferenceEquals(a, account) &&
                string.Equals(a.Alias, newAlias, StringComparison.OrdinalIgnoreCase));

            if (clash || string.IsNullOrWhiteSpace(newAlias))
            {
                continue;
            }

            string oldAlias = account.Alias;
            account.Alias = newAlias;
            _processes.RenameAccount(oldAlias, newAlias);
            // v2.7: the lifetime stats follow the rename too (and follow it back on a revert).
            _farmManager?.RenameAccount(oldAlias, newAlias);
            done.Add((account, oldAlias));
        }

        if (done.Count == 0)
        {
            return 0;
        }

        if (!SaveAccountsToDisk())
        {
            foreach (var (account, oldAlias) in done)
            {
                string attempted = account.Alias;
                account.Alias = oldAlias;
                _processes.RenameAccount(attempted, oldAlias);
                _farmManager?.RenameAccount(attempted, oldAlias);
            }

            return 0;
        }

        // If the editor was open on a renamed account, close it so it does not show a stale alias.
        if (_editingAccount != null && done.Any(d => ReferenceEquals(d.account, _editingAccount)))
        {
            SetEditMode(null);
            ClearAccountEditor();
        }

        string? selectedAlias = GetSelectedAccount()?.Alias;
        RefreshList(selectedAlias);

        return done.Count;
    }

    // =====================================================================
    // Encrypted backup export / import (.enc files)
    // =====================================================================

    private void SetBackupButtonsEnabled(bool enabled)
    {
        btnExportBackup.Enabled = enabled;
        btnImportBackup.Enabled = enabled;
    }

    private async void btnExportBackup_Click(object? sender, EventArgs e)
    {
        if (_backupRunning || _killing) return;

        if (_accounts.Count == 0)
        {
            MessageBox.Show("There are no saved accounts to back up.", "No Accounts",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string path = string.Empty;

        using (var saveDialog = new SaveFileDialog
        {
            Title = "Export encrypted account backup",
            Filter = "Encrypted account backup (*.enc)|*.enc",
            DefaultExt = "enc",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"RobloxAccounts-{DateTime.Now:yyyyMMdd}.enc"
        })
        {
            if (saveDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            path = saveDialog.FileName;
        }

        string password = string.Empty;

        using (var passwordDialog = new PasswordDialog(
            "Backup Password",
            $"Choose a password for this backup (at least {StorageManager.MinPasswordLength} characters). " +
            "You need it to import the backup on another PC. It cannot be recovered.",
            true, ThemeManager.IsDark))
        {
            if (passwordDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            password = passwordDialog.PasswordText;
        }

        // Work on a copy, because the encryption runs on a background thread.
        var snapshot = _accounts.Select(a => a.Clone()).ToList();

        _backupRunning = true;
        SetBackupButtonsEnabled(false);
        lblStatus.Text = "Encrypting backup...";

        try
        {
            await Task.Run(() => StorageManager.ExportEncryptedBackup(path, password, snapshot));

            if (IsDisposed) return;

            lblStatus.Text = $"Backup exported: {snapshot.Count} account(s) to {Path.GetFileName(path)}.";

            MessageBox.Show(
                $"Exported {snapshot.Count} account(s) to:\n\n{path}\n\n" +
                "The file is encrypted with your backup password. Anyone who has both the file and " +
                "the password can use these accounts, so keep them separate and safe.",
                "Export Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (ArgumentException ex)
        {
            lblStatus.Text = "Backup failed.";
            MessageBox.Show(ex.Message, "Export Backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (CryptographicException ex)
        {
            lblStatus.Text = "Backup failed.";
            MessageBox.Show($"The backup could not be created:\n\n{ex.Message}", "Export Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            lblStatus.Text = "Backup failed.";
            MessageBox.Show($"The backup file could not be written:\n\n{ex.Message}", "Export Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Backup failed.";
            MessageBox.Show($"Unexpected error while exporting:\n\n{ex.Message}", "Export Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _backupRunning = false;

            if (!IsDisposed)
            {
                SetBackupButtonsEnabled(true);
            }
        }
    }

    // === Form1.cs | PART 4 OF 8: END ===
    // === Form1.cs | PART 5 OF 8: START ===
    private async void btnImportBackup_Click(object? sender, EventArgs e)
    {
        if (_backupRunning || _killing) return;

        string path = string.Empty;

        using (var openDialog = new OpenFileDialog
        {
            Title = "Import encrypted account backup",
            Filter = "Encrypted account backup (*.enc)|*.enc|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        })
        {
            if (openDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            path = openDialog.FileName;
        }

        string password = string.Empty;

        using (var passwordDialog = new PasswordDialog(
            "Backup Password", "Enter the password this backup was created with:", false, ThemeManager.IsDark))
        {
            if (passwordDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            password = passwordDialog.PasswordText;
        }

        List<SavedAccount> imported = new();

        _backupRunning = true;
        SetBackupButtonsEnabled(false);
        lblStatus.Text = "Decrypting backup...";

        try
        {
            imported = await Task.Run(() => StorageManager.ImportEncryptedBackup(path, password));
        }
        catch (CryptographicException)
        {
            lblStatus.Text = "Import failed: incorrect password.";
            MessageBox.Show("Incorrect password, or the backup file was modified.", "Import Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        catch (InvalidDataException ex)
        {
            lblStatus.Text = "Import failed: not a valid backup.";
            MessageBox.Show($"That file is not a valid backup:\n\n{ex.Message}", "Import Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            lblStatus.Text = "Import failed.";
            MessageBox.Show($"The backup file could not be read:\n\n{ex.Message}", "Import Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Import failed.";
            MessageBox.Show($"Unexpected error while importing:\n\n{ex.Message}", "Import Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            _backupRunning = false;

            if (!IsDisposed)
            {
                SetBackupButtonsEnabled(true);
            }
        }

        if (IsDisposed || _killing) return;

        MergeImportedAccounts(imported);
    }

    private void MergeImportedAccounts(List<SavedAccount> imported)
    {
        if (imported.Count == 0)
        {
            lblStatus.Text = "The backup contains no accounts.";
            MessageBox.Show("The backup contains no accounts.", "Import Backup",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var duplicates = imported
            .Where(i => _accounts.Any(a => string.Equals(a.Alias, i.Alias, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        bool overwrite = false;

        if (duplicates.Count > 0)
        {
            string preview = string.Join("\n", duplicates.Take(8).Select(d => "   " + d.Alias));
            if (duplicates.Count > 8)
            {
                preview += $"\n   ...and {duplicates.Count - 8} more";
            }

            var choice = MessageBox.Show(
                $"{duplicates.Count} account(s) in the backup already exist here:\n\n{preview}\n\n" +
                "Yes: replace their cookies with the backup versions\n" +
                "No: keep the current ones and skip those accounts\n" +
                "Cancel: cancel the import",
                "Import Backup", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

            if (choice == DialogResult.Cancel)
            {
                lblStatus.Text = "Import cancelled.";
                return;
            }

            overwrite = choice == DialogResult.Yes;
        }

        var updated = new List<(SavedAccount account, string oldCookie, string oldTag)>();
        var added = new List<SavedAccount>();
        int skipped = 0;
        bool hasMain = _accounts.Any(a => a.IsMain);

        foreach (var item in imported)
        {
            var existing = _accounts.FirstOrDefault(a =>
                string.Equals(a.Alias, item.Alias, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                if (!overwrite)
                {
                    skipped++;
                    continue;
                }

                updated.Add((existing, existing.EncryptedCookie, existing.GroupTag));
                existing.EncryptedCookie = item.EncryptedCookie;

                if (!string.IsNullOrWhiteSpace(item.GroupTag))
                {
                    existing.GroupTag = item.GroupTag;
                }

                continue;
            }

            var fresh = item.Clone();

            // Only one Main account; the one already here wins.
            if (fresh.IsMain)
            {
                if (hasMain)
                {
                    fresh.IsMain = false;
                }
                else
                {
                    hasMain = true;
                }
            }

            _accounts.Add(fresh);
            added.Add(fresh);
        }

        if (updated.Count == 0 && added.Count == 0)
        {
            lblStatus.Text = $"Import finished: nothing new to add ({skipped} skipped).";
            MessageBox.Show("Nothing was imported, because every account already exists here.",
                "Import Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!SaveAccountsToDisk())
        {
            // Put everything back exactly as it was.
            foreach (var (account, oldCookie, oldTag) in updated)
            {
                account.EncryptedCookie = oldCookie;
                account.GroupTag = oldTag;
            }

            foreach (var account in added)
            {
                _accounts.Remove(account);
            }

            RefreshList(GetSelectedAccount()?.Alias);
            lblStatus.Text = "Import failed: accounts.json could not be saved.";
            return;
        }

        foreach (var (account, _, _) in updated)
        {
            // The cookie was replaced, so an old [EXPIRED] mark no longer applies.
            _expiredAliases.Remove(account.Alias);
        }

        RefreshList(GetSelectedAccount()?.Alias);

        lblStatus.Text =
            $"Import complete: {added.Count} added, {updated.Count} replaced, {skipped} skipped.";

        MessageBox.Show(
            $"Import complete.\n\nAdded: {added.Count}\nReplaced: {updated.Count}\nSkipped: {skipped}\n\n" +
            "Use Check Cookie Health to confirm the imported cookies are still valid.",
            "Import Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // =====================================================================
    // Saved Games (games.json via StorageManager)
    // =====================================================================

    private void LoadGames()
    {
        _games = StorageManager.LoadGames(out string? error);

        if (error != null)
        {
            MessageBox.Show($"Could not read games.json:\n{error}",
                "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool SaveGamesToDisk()
    {
        if (StorageManager.SaveGames(_games, out string? error))
        {
            return true;
        }

        MessageBox.Show($"Could not write games.json:\n{error}",
            "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        return false;
    }

    private void RefreshGameList(string? selectName = null)
    {
        lstGames.BeginUpdate();
        lstGames.Items.Clear();
        foreach (var game in _games)
        {
            string suffix = string.Empty;

            if (!string.IsNullOrWhiteSpace(game.JobId))
            {
                suffix += "  [JobId]";
            }

            if (!string.IsNullOrWhiteSpace(game.PrivateLink))
            {
                suffix += "  [Private Server]";
            }

            lstGames.Items.Add($"{game.Name}  ({game.PlaceId}){suffix}");
        }
        lstGames.EndUpdate();

        if (selectName != null)
        {
            int idx = _games.FindIndex(g =>
                string.Equals(g.Name, selectName, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) lstGames.SelectedIndex = idx;
        }

        UpdateGameButtons();
    }

    private SavedGame? GetSelectedGame()
    {
        int index = lstGames.SelectedIndex;
        return index >= 0 && index < _games.Count ? _games[index] : null;
    }

    private void UpdateGameButtons()
    {
        bool hasSelection = GetSelectedGame() != null;
        btnUseGame.Enabled = hasSelection;
        btnEditGame.Enabled = hasSelection;
        btnDeleteGame.Enabled = hasSelection;
    }

    private void lstGames_SelectedIndexChanged(object? sender, EventArgs e)
    {
        UpdateGameButtons();
    }

    private void SetGameEditMode(SavedGame? game)
    {
        _editingGame = game;

        if (game == null)
        {
            grpGameEditor.Text = "Add / Edit Game";
            btnSaveGame.Text = "Save Game";
            btnCancelGameEdit.Enabled = false;
            lblGameHint.Text = "Add a new game, or select one in the list and click Edit Selected.";
        }
        else
        {
            grpGameEditor.Text = "Editing Game";
            btnSaveGame.Text = "Update Game";
            btnCancelGameEdit.Enabled = true;
            lblGameHint.Text = $"Editing '{game.Name}'. Change any field and click Update Game.";
        }
    }

    private void ClearGameEditor()
    {
        txtGameName.Clear();
        txtGamePlaceId.Clear();
        txtGameLink.Clear();
    }

    private void btnEditGame_Click(object? sender, EventArgs e)
    {
        var game = GetSelectedGame();
        if (game == null)
        {
            MessageBox.Show("Select a game to edit.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        txtGameName.Text = game.Name;
        txtGamePlaceId.Text = game.PlaceId.ToString(CultureInfo.InvariantCulture);
        txtGameLink.Text = game.PrivateLink;
        SetGameEditMode(game);
        txtGameName.Focus();
        txtGameName.SelectAll();
        lblStatus.Text = $"Editing game '{game.Name}'.";
    }

    private void btnCancelGameEdit_Click(object? sender, EventArgs e)
    {
        SetGameEditMode(null);
        ClearGameEditor();
        lblStatus.Text = "Game edit cancelled.";
    }

    private void btnSaveGame_Click(object? sender, EventArgs e)
    {
        string name = txtGameName.Text.Trim();
        string placeText = txtGamePlaceId.Text.Trim();
        string link = txtGameLink.Text.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("Please enter a game name.", "Missing Name",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!long.TryParse(placeText, NumberStyles.None, CultureInfo.InvariantCulture, out long placeId) || placeId <= 0)
        {
            MessageBox.Show("Please enter a valid numeric PlaceId.", "Invalid PlaceId",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // The private server field is optional, but if it is filled in it must be usable.
        if (!string.IsNullOrWhiteSpace(link) &&
            !RobloxLauncher.TryParsePrivateServerCode(link, out _, out string linkError))
        {
            MessageBox.Show(linkError, "Invalid Private Server",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_editingGame != null)
        {
            bool nameTaken = _games.Any(g =>
                !ReferenceEquals(g, _editingGame) &&
                string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

            if (nameTaken)
            {
                MessageBox.Show($"Another game is already named '{name}'. Choose a different name.",
                    "Name In Use", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string oldName = _editingGame.Name;
            long oldPlaceId = _editingGame.PlaceId;
            string oldLink = _editingGame.PrivateLink;

            // JobId is not shown in the editor, so it is left exactly as it was.
            _editingGame.Name = name;
            _editingGame.PlaceId = placeId;
            _editingGame.PrivateLink = link;

            if (!SaveGamesToDisk())
            {
                _editingGame.Name = oldName;
                _editingGame.PlaceId = oldPlaceId;
                _editingGame.PrivateLink = oldLink;
                return;
            }

            SetGameEditMode(null);
            ClearGameEditor();
            RefreshGameList(name);
            lblStatus.Text = $"Updated game '{name}'.";
            return;
        }

        var existing = _games.FirstOrDefault(g =>
            string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            existing.PlaceId = placeId;
            existing.PrivateLink = link;
        }
        else
        {
            _games.Add(new SavedGame { Name = name, PlaceId = placeId, PrivateLink = link });
        }

        if (!SaveGamesToDisk()) return;

        ClearGameEditor();
        RefreshGameList(existing?.Name ?? name);
        lblStatus.Text = existing != null ? $"Updated game '{name}'." : $"Saved game '{name}'.";
    }

    private void btnDeleteGame_Click(object? sender, EventArgs e)
    {
        var game = GetSelectedGame();
        if (game == null)
        {
            MessageBox.Show("Select a game to delete.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var confirm = MessageBox.Show($"Delete game '{game.Name}'?", "Confirm Delete",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        string name = game.Name;
        _games.Remove(game);

        if (SaveGamesToDisk())
        {
            if (ReferenceEquals(_editingGame, game))
            {
                SetGameEditMode(null);
                ClearGameEditor();
            }

            RefreshGameList();
            lblStatus.Text = $"Deleted game '{name}'.";
        }
    }

    // "Use Selected Game": fills the Launcher tab and switches to it. Also used for double-click.
    private void btnUseGame_Click(object? sender, EventArgs e)
    {
        var game = GetSelectedGame();
        if (game == null)
        {
            MessageBox.Show("Select a game to use.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        txtPlaceId.Text = game.PlaceId.ToString(CultureInfo.InvariantCulture);

        string modeNote;

        if (!string.IsNullOrWhiteSpace(game.JobId))
        {
            // A specific server is the most precise target, so it wins over a private link.
            cmbServerMode.SelectedIndex = 2;
            txtTarget.Text = game.JobId;
            modeNote = " with its saved server (JobId)";
        }
        else if (!string.IsNullOrWhiteSpace(game.PrivateLink))
        {
            cmbServerMode.SelectedIndex = 1;
            txtTarget.Text = game.PrivateLink;
            modeNote = " with its private server";
        }
        else
        {
            // A public game should not accidentally reuse a previous game's private server.
            cmbServerMode.SelectedIndex = 0;
            txtTarget.Clear();
            modeNote = string.Empty;
        }

        UpdateServerModeUi();

        tabMain.SelectedTab = tabLauncher;
        lblStatus.Text = $"Loaded '{game.Name}' (PlaceId {game.PlaceId}){modeNote} into the Launcher.";
    }

    // =====================================================================
    // Saved Players (players.json via StorageManager)
    // =====================================================================

    private void LoadPlayers()
    {
        _players = StorageManager.LoadPlayers(out string? error);

        if (error != null)
        {
            MessageBox.Show($"Could not read players.json:\n{error}",
                "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool SavePlayersToDisk()
    {
        if (StorageManager.SavePlayers(_players, out string? error))
        {
            return true;
        }

        MessageBox.Show($"Could not write players.json:\n{error}",
            "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        return false;
    }

    private void RefreshPlayerList(long? selectUserId = null)
    {
        lstPlayers.BeginUpdate();
        lstPlayers.Items.Clear();
        foreach (var player in _players)
        {
            lstPlayers.Items.Add($"{player.PlayerName}  ({player.UserId})");
        }
        lstPlayers.EndUpdate();

        if (selectUserId != null)
        {
            int idx = _players.FindIndex(p => p.UserId == selectUserId.Value);
            if (idx >= 0) lstPlayers.SelectedIndex = idx;
        }

        UpdatePlayerButtons();
    }

    private SavedPlayer? GetSelectedPlayer()
    {
        int index = lstPlayers.SelectedIndex;
        return index >= 0 && index < _players.Count ? _players[index] : null;
    }

    private void UpdatePlayerButtons()
    {
        bool hasSelection = GetSelectedPlayer() != null;
        btnDeletePlayer.Enabled = hasSelection;
        btnUsePlayer.Enabled = hasSelection;
    }

    private void lstPlayers_SelectedIndexChanged(object? sender, EventArgs e)
    {
        UpdatePlayerButtons();

        // Show the selected player in the boxes so they can be edited and saved again.
        var player = GetSelectedPlayer();
        if (player != null)
        {
            txtPlayerName.Text = player.PlayerName;
            txtPlayerId.Text = player.UserId.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void btnSavePlayer_Click(object? sender, EventArgs e)
    {
        string name = txtPlayerName.Text.Trim();
        string idText = txtPlayerId.Text.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("Please enter a player name.", "Missing Name",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (name.Length > MaxPlayerNameLength)
        {
            MessageBox.Show($"The player name can be at most {MaxPlayerNameLength} characters.", "Name Too Long",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!RobloxLauncher.TryParseUserId(idText, out long userId, out string idError))
        {
            MessageBox.Show(idError, "Invalid User ID", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // The same user id (or the same name) updates the existing entry instead of duplicating it.
        var existing = _players.FirstOrDefault(p => p.UserId == userId) ??
                       _players.FirstOrDefault(p =>
                           string.Equals(p.PlayerName, name, StringComparison.OrdinalIgnoreCase));

        string? oldName = existing?.PlayerName;
        long oldId = existing?.UserId ?? 0;
        SavedPlayer target;

        if (existing != null)
        {
            existing.PlayerName = name;
            existing.UserId = userId;
            target = existing;
        }
        else
        {
            target = new SavedPlayer { PlayerName = name, UserId = userId };
            _players.Add(target);
        }

        if (!SavePlayersToDisk())
        {
            if (existing != null)
            {
                existing.PlayerName = oldName ?? string.Empty;
                existing.UserId = oldId;
            }
            else
            {
                _players.Remove(target);
            }

            return;
        }

        RefreshPlayerList(userId);
        lblStatus.Text = existing != null ? $"Updated player '{name}'." : $"Saved player '{name}'.";
    }

    private void btnDeletePlayer_Click(object? sender, EventArgs e)
    {
        var player = GetSelectedPlayer();
        if (player == null)
        {
            MessageBox.Show("Select a player to delete.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var confirm = MessageBox.Show($"Delete player '{player.PlayerName}'?", "Confirm Delete",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        string name = player.PlayerName;
        int oldIndex = _players.IndexOf(player);
        _players.Remove(player);

        if (!SavePlayersToDisk())
        {
            _players.Insert(Math.Clamp(oldIndex, 0, _players.Count), player);
            RefreshPlayerList(player.UserId);
            return;
        }

        txtPlayerName.Clear();
        txtPlayerId.Clear();
        RefreshPlayerList();
        lblStatus.Text = $"Deleted player '{name}'.";
    }

    // "Use Selected Player": fills the Launcher target box, sets Server Mode to Follow User ID
    // and switches to the Launcher tab. Also used for double-click.
    private void btnUsePlayer_Click(object? sender, EventArgs e)
    {
        var player = GetSelectedPlayer();
        if (player == null)
        {
            MessageBox.Show("Select a player to use.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        cmbServerMode.SelectedIndex = 3;
        UpdateServerModeUi();

        txtTarget.Text = player.UserId.ToString(CultureInfo.InvariantCulture);

        tabMain.SelectedTab = tabLauncher;
        lblStatus.Text = $"Loaded '{player.PlayerName}' ({player.UserId}) as the Follow User target.";
    }

    // =====================================================================
    // Process tracking (green dots, running count, dashboard)
    // =====================================================================

    private void RefreshProcessState()
    {
        ProcessSnapshot? snapshot = _processes.Refresh();
        if (snapshot == null)
        {
            return;
        }

        lblRunningCount.Text =
            $"Running clients: {snapshot.TotalRunning} (tracked: {snapshot.TrackedRunning})";

        string signature = string.Join(",",
            _accounts.Select(a => _processes.IsAccountRunning(a.Alias) ? "1" : "0"));

        if (!string.Equals(signature, _lastRunningSignature, StringComparison.Ordinal))
        {
            _lastRunningSignature = signature;
            lstAccounts.Invalidate();
        }

        UpdateDashboard();
    }

    // === Form1.cs | PART 5 OF 8: END ===
    // === Form1.cs | PART 6 OF 8: START ===
    private void monitorTimer_Tick(object? sender, EventArgs e)
    {
        RefreshProcessState();
    }

    // =====================================================================
    // Launcher: server mode, group filter, targets
    // =====================================================================

    /// <summary>
    /// Server Mode drop-down: 0 Public, 1 Private Server, 2 Specific JobId, 3 Follow User ID.
    /// </summary>
    private void cmbServerMode_SelectedIndexChanged(object? sender, EventArgs e)
    {
        UpdateServerModeUi();
    }

    private void UpdateServerModeUi()
    {
        int mode = cmbServerMode.SelectedIndex;

        switch (mode)
        {
            case 1:
                lblTarget.Text = "Private server link or code";
                txtTarget.PlaceholderText = "Paste a private server share link or the raw link code";
                txtTarget.Enabled = true;
                break;

            case 2:
                lblTarget.Text = "Server JobId";
                txtTarget.PlaceholderText = "For example: 3f2b8c1e-5a4d-4e7a-9c1b-0d2e6f7a8b9c";
                txtTarget.Enabled = true;
                break;

            case 3:
                lblTarget.Text = "Roblox user id to follow";
                txtTarget.PlaceholderText = "Numeric user id, for example 1234567";
                txtTarget.Enabled = true;
                break;

            default:
                lblTarget.Text = "Target (not used for Public)";
                txtTarget.PlaceholderText = "Private server link or code, JobId, or user id (depends on Server Mode)";
                txtTarget.Enabled = false;
                break;
        }

        // Following a user does not need a PlaceId: the place is wherever that user is.
        txtPlaceId.Enabled = mode != 3;
        lblPlaceId.Text = mode == 3 ? "PlaceId (not used when following a user)" : "PlaceId";
    }

    // The old "Join Private Server" controls are hidden in the designer and replaced by the
    // Server Mode drop-down. This handler only keeps their wiring valid.
    private void chkPrivateServer_CheckedChanged(object? sender, EventArgs e)
    {
        txtPrivateServer.Enabled = chkPrivateServer.Checked;
    }

    private void cmbGroupFilter_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_updatingGroupFilter) return;

        UpdateLaunchAllButtonText();
    }

    private void RefreshGroupFilter()
    {
        int oldIndex = cmbGroupFilter.SelectedIndex;
        string? oldTag = (cmbGroupFilter.SelectedItem as GroupFilterItem)?.Tag;

        _updatingGroupFilter = true;
        try
        {
            cmbGroupFilter.BeginUpdate();
            cmbGroupFilter.Items.Clear();

            cmbGroupFilter.Items.Add(new GroupFilterItem("All", null));
            cmbGroupFilter.Items.Add(new GroupFilterItem("Main", null));
            cmbGroupFilter.Items.Add(new GroupFilterItem("Alts", null));

            var tags = _accounts
                .Select(a => (a.GroupTag ?? string.Empty).Trim())
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (string tag in tags)
            {
                bool reserved =
                    string.Equals(tag, "All", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tag, "Main", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tag, "Alts", StringComparison.OrdinalIgnoreCase);

                cmbGroupFilter.Items.Add(new GroupFilterItem(reserved ? $"Group: {tag}" : tag, tag));
            }

            int newIndex = 2;

            if (oldIndex >= 0 && oldIndex <= 2)
            {
                newIndex = oldIndex;
            }
            else if (oldTag != null)
            {
                for (int i = 3; i < cmbGroupFilter.Items.Count; i++)
                {
                    if (cmbGroupFilter.Items[i] is GroupFilterItem item &&
                        string.Equals(item.Tag, oldTag, StringComparison.OrdinalIgnoreCase))
                    {
                        newIndex = i;
                        break;
                    }
                }
            }

            cmbGroupFilter.SelectedIndex = newIndex;
        }
        finally
        {
            cmbGroupFilter.EndUpdate();
            _updatingGroupFilter = false;
        }

        UpdateLaunchAllButtonText();
    }

    private void UpdateLaunchAllButtonText()
    {
        btnLaunchAll.Text = cmbGroupFilter.SelectedIndex switch
        {
            0 => "Launch All",
            1 => "Launch Main",
            2 => "Launch All Alts",
            _ => "Launch Group"
        };
    }

    private List<SavedAccount> GetAccountsForGroupFilter(out string description)
    {
        switch (cmbGroupFilter.SelectedIndex)
        {
            case 0:
                description = "all accounts";
                return _accounts.ToList();

            case 1:
                description = "the Main account";
                return _accounts.Where(a => a.IsMain).ToList();

            case 2:
                description = "all alts";
                return _accounts.Where(a => !a.IsMain).ToList();

            default:
                string tag = (cmbGroupFilter.SelectedItem as GroupFilterItem)?.Tag ?? string.Empty;
                description = $"group '{tag}'";

                if (tag.Length == 0)
                {
                    return new List<SavedAccount>();
                }

                return _accounts
                    .Where(a => string.Equals(a.GroupTag, tag, StringComparison.OrdinalIgnoreCase))
                    .ToList();
        }
    }

    private void SetLaunchButtonsEnabled(bool enabled)
    {
        btnLaunch.Enabled = enabled;
        btnLaunchMain.Enabled = enabled;
        btnLaunchAll.Enabled = enabled;
        btnLaunchIntoServer.Enabled = enabled;

        if (!_hopping)
        {
            btnLowPopHop.Enabled = enabled;
        }
    }

    private bool TryReadPlaceId(out long placeId)
    {
        if (!long.TryParse(txtPlaceId.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out placeId) ||
            placeId <= 0)
        {
            MessageBox.Show("Please enter a valid numeric PlaceId.", "Invalid PlaceId",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            tabMain.SelectedTab = tabLauncher;
            txtPlaceId.Focus();
            return false;
        }

        return true;
    }

    private bool TryBuildLaunchTarget(out LaunchTarget target)
    {
        target = LaunchTarget.Public(0);
        int mode = cmbServerMode.SelectedIndex;

        if (mode == 3)
        {
            if (!RobloxLauncher.TryParseUserId(txtTarget.Text, out long userId, out string userError))
            {
                MessageBox.Show(userError, "Invalid User Id", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                tabMain.SelectedTab = tabLauncher;
                txtTarget.Focus();
                return false;
            }

            target = LaunchTarget.Follow(userId);
            return true;
        }

        if (!TryReadPlaceId(out long placeId))
        {
            return false;
        }

        switch (mode)
        {
            case 1:
                {
                    if (!RobloxLauncher.TryParsePrivateServerCode(txtTarget.Text, out string? code, out string codeError) ||
                        code == null)
                    {
                        MessageBox.Show(codeError, "Invalid Private Server", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        tabMain.SelectedTab = tabLauncher;
                        txtTarget.Focus();
                        return false;
                    }

                    target = LaunchTarget.Private(placeId, code);
                    return true;
                }

            case 2:
                {
                    if (!RobloxLauncher.TryParseJobId(txtTarget.Text, out string jobId, out string jobError))
                    {
                        MessageBox.Show(jobError, "Invalid JobId", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        tabMain.SelectedTab = tabLauncher;
                        txtTarget.Focus();
                        return false;
                    }

                    target = LaunchTarget.ForJob(placeId, jobId);
                    return true;
                }

            default:
                target = LaunchTarget.Public(placeId);
                return true;
        }
    }

    /// <summary>
    /// The launch target for one account during "Launch All". A Custom Private Link wins (it
    /// uses the Custom Place ID, or the Launcher's PlaceId when there is none). Otherwise a
    /// Custom Place ID launches that place as a public server. With neither, the Launcher's
    /// target is used. Returns null and sets error when the override cannot be used.
    /// </summary>
    private static LaunchTarget? ResolveAccountTarget(SavedAccount account, LaunchTarget baseTarget, out string error)
    {
        error = string.Empty;

        string customPlace = (account.CustomPlaceId ?? string.Empty).Trim();
        string customLink = (account.CustomPrivateLink ?? string.Empty).Trim();

        long overridePlace = 0;

        if (customPlace.Length > 0 &&
            (!long.TryParse(customPlace, NumberStyles.None, CultureInfo.InvariantCulture, out overridePlace) ||
             overridePlace <= 0))
        {
            error = "its Custom Place ID is not a valid number";
            return null;
        }

        if (customLink.Length > 0)
        {
            if (!RobloxLauncher.TryParsePrivateServerCode(customLink, out string? code, out string linkError) ||
                code == null)
            {
                error = "its Custom Private Link is invalid: " + linkError.Split('\n')[0];
                return null;
            }

            long place = overridePlace > 0 ? overridePlace : baseTarget.PlaceId;

            if (place <= 0)
            {
                error = "its Custom Private Link needs a Custom Place ID (the Launcher has no PlaceId in this mode)";
                return null;
            }

            return LaunchTarget.Private(place, code);
        }

        if (overridePlace > 0)
        {
            return LaunchTarget.Public(overridePlace);
        }

        return baseTarget;
    }

    // =====================================================================
    // Launching
    // =====================================================================

    /// <summary>
    /// Launches an account in the given mode (Public, Private, JobId or FollowUser) and
    /// registers a pending launch, so the monitor can attach the new RobloxPlayerBeta process
    /// to the account. The target is remembered, so Auto-Rejoin can repeat exactly this launch.
    /// A saved game with the same PlaceId supplies the name shown on the dashboard.
    /// v2.5: every launch in Form1 (single, Main, batch, server browser, Auto-Rejoin, Launch
    /// Group, Rolling Restart and Follow-Main) comes through here, so:
    /// - EnsureLaunchTrackerId gives the account its persistent BrowserTrackerId first, and the
    ///   RobloxLauncher account overloads pass account.BrowserTrackerId on to
    ///   RobloxLauncher.LaunchClientAsync(..., browserTrackerId), which starts the client with
    ///   -b {id} (Form1 never calls LaunchClientAsync directly).
    /// - RobloxLauncher.SetAltGraphicsProfile(!account.IsMain) runs right before the launch:
    ///   Fullscreen = false for every client, low graphics and muted for alts, full graphics for
    ///   the Main account. Roblox reads GlobalBasicSettings_13.xml when the client starts, and the
    ///   15 to 30 second launch spacing lets each client read its own profile.
    /// </summary>
    private async Task LaunchTargetAndTrackAsync(SavedAccount account, LaunchTarget target,
        bool isRejoin = false, int previousStreak = 0, bool autoMinimize = false)
    {
        // v2.5: the persistent tracker ID (-b) for this account.
        EnsureLaunchTrackerId(account);

        // v2.5: windowed for everyone, alt or Main graphics profile. Never throws.
        RobloxLauncher.SetAltGraphicsProfile(!account.IsMain);

        HashSet<int> baseline = ProcessHelper.SnapshotRobloxPids();

        // Each account overload passes account.BrowserTrackerId to LaunchClientAsync.
        switch (target.Mode)
        {
            case LaunchMode.Private:
                await RobloxLauncher.LaunchAsync(account, target.PlaceId, target.LinkCode);
                break;

            case LaunchMode.JobId:
                await RobloxLauncher.LaunchJobIdAsync(
                    account, target.PlaceId.ToString(CultureInfo.InvariantCulture), target.JobId ?? string.Empty);
                break;

            case LaunchMode.FollowUser:
                await RobloxLauncher.LaunchFollowUserAsync(
                    account, target.UserId.ToString(CultureInfo.InvariantCulture));
                break;

            default:
                await RobloxLauncher.LaunchAsync(account, target.PlaceId, null);
                break;
        }

        string? gameName = target.PlaceId > 0
            ? _games.FirstOrDefault(g => g.PlaceId == target.PlaceId)?.Name
            : null;

        // The main account is never auto-minimized (ProcessHelper checks account.IsMain).
        _processes.AddPendingLaunch(account, target, baseline, isRejoin, previousStreak, autoMinimize, gameName);

        // v2.8.3: every successful launch (manual, group, rejoin, restart) marks the account as
        // wanted online, so Auto-Rejoin brings it back whenever it goes offline.
        MarkDesiredRunning(account.Alias, target, isRejoin);
    }

    // =====================================================================
    // v2.8.3: Desired running accounts (drives Auto-Rejoin)
    // =====================================================================

    /// <summary>
    /// v2.8.3: Adds alias to _desiredRunningAliases and remembers target as its relaunch target.
    /// A launch that is not an Auto-Rejoin (the user, a group, Rolling Restart or Follow Main
    /// launched it) also clears a fatal-error stop, so a fixed cookie is rejoined again.
    /// </summary>
    private void MarkDesiredRunning(string? alias, LaunchTarget? target, bool isRejoin)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            return;
        }

        _desiredRunningAliases.Add(alias);
        _desiredOfflineSinceUtc.Remove(alias);

        if (target != null)
        {
            _desiredTargets[alias] = target;
        }

        if (!isRejoin)
        {
            _rejoinStoppedAliases.Remove(alias);
        }
    }

    /// <summary>
    /// v2.8.3: Removes alias from _desiredRunningAliases. Only called when the user closes the
    /// account on purpose (Close All, Close All Alts, Close Group, Kill Switch) or the account no
    /// longer exists. Returns true when it was wanted online before.
    /// </summary>
    private bool ForgetDesiredRunning(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            return false;
        }

        bool removed = _desiredRunningAliases.Remove(alias);
        _desiredTargets.Remove(alias);
        _rejoinStoppedAliases.Remove(alias);
        _desiredOfflineSinceUtc.Remove(alias);

        return removed;
    }

    /// <summary>
    /// v2.8.3: Forgets every desired account (Close All and the Kill Switch).
    /// </summary>
    private void ForgetAllDesiredRunning()
    {
        _desiredRunningAliases.Clear();
        _desiredTargets.Clear();
        _rejoinStoppedAliases.Clear();
        _desiredOfflineSinceUtc.Clear();
    }

    /// <summary>
    /// v2.8.3: Close All Alts: forgets every desired account except the running Main client(s)
    /// that CloseAllAltsOnly keeps. When no Main client is tracked as running, CloseAllAltsOnly
    /// closes everything, so everything is forgotten. Call it before CloseAllAltsOnly, while the
    /// tracked clients still say which one is Main.
    /// </summary>
    private void ForgetDesiredAltsOnly(bool mainTracked)
    {
        if (!mainTracked)
        {
            ForgetAllDesiredRunning();
            return;
        }

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (TrackedClient client in _processes.GetTrackedClients())
        {
            if (client != null && client.IsMain && !client.Exited && !string.IsNullOrWhiteSpace(client.Alias))
            {
                keep.Add(client.Alias);
            }
        }

        foreach (string alias in _desiredRunningAliases.ToList())
        {
            if (!keep.Contains(alias))
            {
                ForgetDesiredRunning(alias);
            }
        }
    }

    private async Task LaunchSingleWithUiAsync(SavedAccount account, LaunchTarget target)
    {
        _launchRunning = true;
        SetLaunchButtonsEnabled(false);
        lblStatus.Text = $"Launching '{account.Alias}'...";

        try
        {
            // Phase 2: a Single-Account Main launch goes through the bootstrapper splash
            // (Form1.Strap.cs); Multi-Alt launches, batches and Auto-Rejoin stay silent.
            bool launched = true;
            if (ShouldShowStrapBootstrapSplash())
            {
                launched = await LaunchWithStrapSplashAsync(account, target, chkAutoMinimize.Checked);
            }
            else
            {
                await LaunchTargetAndTrackAsync(account, target, false, 0, chkAutoMinimize.Checked);
            }

            lblStatus.Text = launched
                ? $"Launched '{account.Alias}' into {target.Describe()}."
                : $"Launch of '{account.Alias}' cancelled.";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Launch failed.";
            string message = RobloxLauncher.DescribeLaunchError(ex, out string title);
            MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _launchRunning = false;

            if (!IsDisposed)
            {
                SetLaunchButtonsEnabled(true);
            }
        }
    }

    // Launch Selected: works for any single highlighted account (main or alt).
    private async void btnLaunch_Click(object? sender, EventArgs e)
    {
        if (_launchRunning) return;

        var account = GetSelectedAccount();
        if (account == null)
        {
            MessageBox.Show("Select an account in the Accounts tab first.", "No Selection",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!TryBuildLaunchTarget(out LaunchTarget target)) return;

        await LaunchSingleWithUiAsync(account, target);
    }

    // Launch Main Account: launches whichever account is marked IsMain.
    private async void btnLaunchMain_Click(object? sender, EventArgs e)
    {
        if (_launchRunning) return;

        var main = _accounts.FirstOrDefault(a => a.IsMain);
        if (main == null)
        {
            MessageBox.Show(
                "No Main Account is set.\n\nSelect an account in the Accounts tab and click " +
                "\"Set as Main Account\" first.",
                "No Main Account", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!TryBuildLaunchTarget(out LaunchTarget target)) return;

        await LaunchSingleWithUiAsync(main, target);
    }

    // Batch launch: every account matching the Group Filter, one after another with the custom
    // delay between accounts. Accounts with a Custom Place ID or Custom Private Link use those.
    private async void btnLaunchAll_Click(object? sender, EventArgs e)
    {
        if (_launchRunning) return;

        if (!TryBuildLaunchTarget(out LaunchTarget target)) return;

        if (_accounts.Count == 0)
        {
            MessageBox.Show("There are no saved accounts to launch. Save at least one account first.",
                "No Accounts", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        List<SavedAccount> selected = GetAccountsForGroupFilter(out string description);

        if (selected.Count == 0)
        {
            MessageBox.Show(
                $"No accounts match the Group Filter ({description}).\n\n" +
                "Pick another filter, or give accounts a Group Tag in the Accounts tab.",
                "Nothing to Launch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Snapshot the chosen accounts so edits during the batch cannot affect the loop.
        await LaunchBatchAsync(selected.Select(a => a.Clone()).ToList(), target, description, true);
    }

    // === Form1.cs | PART 6 OF 8: END ===
    // === Form1.cs | PART 7 OF 8: START ===
    /// <summary>
    /// Launches a list of accounts one after another. v2.5: accounts are spaced a random 15 to
    /// 30 seconds apart (Random.Shared.Next(15000, 30001) ms, drawn fresh for every gap; a longer
    /// Launch Delay setting still wins), and every launch carries the account's persistent
    /// BrowserTrackerId through LaunchTargetAndTrackAsync.
    /// applyOverrides lets each account's Custom Place ID / Custom Private Link replace the
    /// target (used by "Launch All"; the server browser and Auto-Hop pass false).
    /// v2.7: with Spread Across Servers on and applyOverrides true, the distinct healthy public
    /// server JobIds are fetched ONCE per place before the first launch
    /// (GetSpreadJobIdsAsync, through ServerBrowser.GetDistinctHealthyServersAsync), and every
    /// Public-mode launch takes the next one (ApplySpreadServer), so each alt joins a separate
    /// public server. Accounts left without a JobId use a normal public server. The server
    /// browser and Auto-Hop already target one chosen server, so they are never spread.
    /// </summary>
    private async Task LaunchBatchAsync(List<SavedAccount> batch, LaunchTarget baseTarget,
        string description, bool applyOverrides)
    {
        if (_launchRunning || batch.Count == 0) return;

        // Read once, so changing the boxes mid-batch does not affect this run.
        int delaySeconds = GetLaunchDelaySeconds();
        int delayMs = delaySeconds * 1000;
        bool autoMinimize = chkAutoMinimize.Checked;

        _launchRunning = true;
        SetLaunchButtonsEnabled(false);
        await UpdateClientIfMismatchAsync();

        var failures = new List<string>();
        int launched = 0;
        int customUsed = 0;
        int spreadUsed = 0;
        bool cancelled = false;
        string? spreadNote = null;

        try
        {
            // v2.7: Spread Across Servers: one cached server list per place, before the first launch.
            var spreadJobIds = new Dictionary<long, Queue<string>>();

            if (applyOverrides && _settings.SpreadAcrossServers)
            {
                (Dictionary<long, Queue<string>> JobIds, string? Note) spread = await GetSpreadJobIdsAsync(batch, baseTarget);
                spreadJobIds = spread.JobIds;
                spreadNote = spread.Note;
            }

            for (int i = 0; i < batch.Count; i++)
            {
                if (_launchCts.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                var account = batch[i];
                lblStatus.Text = $"Launching {i + 1} of {batch.Count}: {account.Alias}...";

                try
                {
                    LaunchTarget accountTarget = baseTarget;

                    if (applyOverrides)
                    {
                        LaunchTarget? resolved = ResolveAccountTarget(account, baseTarget, out string targetError);

                        if (resolved == null)
                        {
                            failures.Add($"{account.Alias}: {targetError}");
                            goto Pause;
                        }

                        if (!ReferenceEquals(resolved, baseTarget))
                        {
                            customUsed++;
                        }

                        accountTarget = resolved;

                        // v2.7: a different public server for each alt while Spread Across Servers is on.
                        LaunchTarget spreadTarget = ApplySpreadServer(accountTarget, spreadJobIds);

                        if (!ReferenceEquals(spreadTarget, accountTarget))
                        {
                            spreadUsed++;
                            accountTarget = spreadTarget;
                        }
                    }

                    // v2.5: the persistent tracker ID reaches LaunchClientAsync through the
                    // account overloads.
                    EnsureLaunchTrackerId(account);

                    await LaunchTargetAndTrackAsync(account, accountTarget, false, 0, autoMinimize);
                    launched++;
                }
                catch (Exception ex)
                {
                    string message = RobloxLauncher.DescribeLaunchError(ex, out string title);
                    failures.Add($"{account.Alias} ({title}): {message.Split('\n')[0]}");
                }

            Pause:
                // v2.5: a random 15 to 30 seconds between accounts (not after the last one).
                if (i < batch.Count - 1)
                {
                    int waitMs = Math.Max(Random.Shared.Next(15000, 30001), delayMs);

                    lblStatus.Text =
                        $"Launched {i + 1} of {batch.Count}: {account.Alias}. " +
                        $"Waiting {(waitMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)}s before the next account...";

                    try
                    {
                        await Task.Delay(waitMs, _launchCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                        break;
                    }
                }
            }
        }
        finally
        {
            _launchRunning = false;

            if (!IsDisposed)
            {
                SetLaunchButtonsEnabled(true);
            }
        }

        // The form was closed mid-batch; nothing left to update or report.
        if (cancelled || IsDisposed) return;

        string customNote = customUsed > 0 ? $", {customUsed} with custom targets" : string.Empty;
        string spreadCountNote = spreadUsed > 0 ? $", {spreadUsed} spread across separate servers" : string.Empty;
        string spreadText = spreadNote == null ? string.Empty : $" Spread Across Servers: {spreadNote}.";

        lblStatus.Text = failures.Count == 0
            ? $"Launch complete ({description}, {baseTarget.Describe()}): {launched} of {batch.Count} launched{customNote}{spreadCountNote}.{spreadText}"
            : $"Launch finished ({description}): {launched} of {batch.Count} launched, {failures.Count} failed{customNote}{spreadCountNote}.{spreadText}";

        if (failures.Count > 0)
        {
            MessageBox.Show(
                $"{launched} of {batch.Count} account(s) launched ({description}).\n\n" +
                "The following account(s) failed:\n\n" + string.Join("\n", failures),
                "Launch Results", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // =====================================================================
    // Auto-Rejoin on Disconnect
    // =====================================================================

    /// <summary>
    /// Starts or stops Auto-Rejoin. v2.7: the new state is written to settings.json
    /// (EnableAutoRejoin) right after this runs, by persistentToggle_CheckedChanged in
    /// Form1.Automation.cs; it is restored by LoadSettingsIntoUi at startup.
    /// </summary>
    private void chkAutoRejoin_CheckedChanged(object? sender, EventArgs e)
    {
        if (chkAutoRejoin.Checked)
        {
            // v2.8.3: desired accounts that are offline are still rejoined (after 12 s when closed on purpose).
            RefreshProcessState();
            _processes.MarkExitedClientsClosedByUser();

            rejoinTimer.Start();
            lblStatus.Text = "Auto-Rejoin enabled. Checking every launched account every 10 seconds.";
        }
        else
        {
            rejoinTimer.Stop();
            lblStatus.Text = "Auto-Rejoin disabled.";
        }
    }

    /// <summary>
    /// v2.8.3: Every 10 seconds while Auto-Rejoin is ticked, brings back every account the user
    /// wants online that is offline:
    /// - The accounts are _desiredRunningAliases: every account launched since the app started
    ///   (by hand, Launch All, Launch Group, Auto-Rejoin, Rolling Restart or Follow Main) that the
    ///   user has not closed on purpose (Close All, Close All Alts, Close Group, Kill Switch).
    ///   Coffee Breaks, Scheduled Sleep, Rolling Restart and disconnects never remove an account,
    ///   so a kicked or crashed client is never missed, even one whose tracked client was closed
    ///   on purpose, replaced, or never matched.
    /// - Each one that is not running (!_processes.IsAccountRunning) and has no launch in flight
    ///   is due. A client whose process vanished without Refresh reporting the exit is reported
    ///   through ReportSilentExit first (its log is read and the disconnect recorded for the
    ///   backoff). A client that automation closed on purpose must stay offline for
    ///   DesiredClosedConfirmSeconds (12 s) first, so a Coffee Break or restart registers before
    ///   anything is relaunched.
    /// - Each due account is relaunched only while CanAutomationRejoin allows it
    ///   (FarmAutomationManager.CanAttemptRejoin: Auto-Rejoin on, cookie not quarantined, no
    ///   global cooldown, RAM not throttled, not on a Coffee Break, in Scheduled Sleep or being
    ///   rotated, and its kick / disconnect backoff over). There is no give-up limit: only a fatal
    ///   launch error (for example an invalid cookie) stops Auto-Rejoin for that account, until
    ///   it is launched again by hand.
    /// - With Spread Across Servers on, a non-Main alt that was in a public server (Public or
    ///   JobId mode) rejoins a different healthy public server (PickRejoinTargetAsync, through
    ///   ServerBrowser.GetDistinctHealthyServersAsync). Private servers and Follow User keep their
    ///   exact target.
    /// - Rejoins are spaced a random 15 to 30 seconds apart (a longer Launch Delay still wins),
    ///   also across ticks, and every launch carries account.BrowserTrackerId to
    ///   RobloxLauncher.LaunchClientAsync through LaunchTargetAndTrackAsync.
    /// </summary>
    private async void rejoinTimer_Tick(object? sender, EventArgs e)
    {
        if (_rejoinRunning || _launchRunning || _killing || !chkAutoRejoin.Checked) return;

        _rejoinRunning = true;

        try
        {
            RefreshProcessState();
            await UpdateClientIfMismatchAsync();

            List<SavedAccount> due = GetDesiredAccountsDueForRejoin();

            foreach (SavedAccount account in due)
            {
                if (IsDisposed || _killing || _launchCts.IsCancellationRequested || !chkAutoRejoin.Checked) return;

                string alias = account.Alias;

                if (!CanAutomationRejoin(alias)) continue;

                // v2.8.1: keep a random 15 to 30 seconds between consecutive rejoins.
                if (!await WaitForRejoinSpacingAsync(alias)) return;

                // Things may have changed during the wait: it came back, was closed by hand, a
                // launch is in flight, or a cooldown / pause / backoff started.
                if (IsDisposed || _killing || _launchRunning || !chkAutoRejoin.Checked) return;

                if (!IsDesiredAndOffline(alias) || !CanAutomationRejoin(alias))
                {
                    continue;
                }

                // The latest tracked client of the account, if there is one.
                TrackedClient? client = GetTrackedClientOrNull(alias);

                LaunchTarget? baseTarget = GetDesiredRelaunchTarget(alias, client);
                if (baseTarget == null)
                {
                    lblStatus.Text = $"Auto-Rejoin: '{alias}' has no saved target to rejoin. Launch it again by hand.";
                    continue;
                }

                // A client that ran for a while resets the crash streak (kept for the dashboard).
                int streak = client != null ? _processes.GetRejoinStreak(client) : 0;
                bool autoMinimize = client?.AutoMinimize ?? chkAutoMinimize.Checked;

                // The same launch as before, or (v2.8.1) a different healthy public server.
                (LaunchTarget target, string? spreadNote) = await PickRejoinTargetAsync(client, account, baseTarget);

                if (IsDisposed || _killing || !IsDesiredAndOffline(alias)) continue;

                lblStatus.Text = $"Auto-Rejoin: '{alias}' is offline. Getting a fresh ticket...";

                try
                {
                    // v2.5: the persistent tracker ID reaches RobloxLauncher.LaunchClientAsync
                    // (account.BrowserTrackerId) through the account overloads.
                    EnsureLaunchTrackerId(account);

                    await LaunchTargetAndTrackAsync(account, target, true, streak, autoMinimize);

                    if (client != null)
                    {
                        client.UnclaimedRejoins++;
                        client.LaunchFailures = 0;
                    }

                    lblStatus.Text = $"Auto-Rejoin: relaunched '{alias}' into {target.Describe()}." +
                                     (spreadNote == null ? string.Empty : " " + spreadNote);

                    // Phase 6: logged as a recovery once the new client is tracked.
                    YtzNoteRejoinLaunched(alias);
                }
                catch (Exception ex)
                {
                    if (client != null)
                    {
                        client.LaunchFailures++;
                    }

                    string message = RobloxLauncher.DescribeLaunchError(ex, out string title);

                    if (RobloxLauncher.IsFatalLaunchError(ex))
                    {
                        // Invalid cookie and similar: retrying cannot help until it is fixed. The
                        // account stays wanted online; launching it by hand clears this stop.
                        _rejoinStoppedAliases.Add(alias);
                        lblStatus.Text =
                            $"Auto-Rejoin stopped for '{alias}' ({title}): {message.Split('\n')[0]}";
                        YtzLogRejoinFailure(alias, $"Stopped: {title}", stopped: true);

                        if (client != null)
                        {
                            client.ClosedByUser = true;

                            // Discord alert (only sent when alerts are enabled).
                            _processes.NotifyRejoinFailed(client, $"{title}: {message.Split('\n')[0]}");
                        }
                    }
                    else
                    {
                        // v2.8.1: never give up; FarmAutomationManager counts this failure and
                        // backs off (at most 5 minutes) before the next try.
                        lblStatus.Text =
                            $"Auto-Rejoin failed for '{alias}' ({title}). Will retry after a short backoff.";
                        YtzLogRejoinFailure(alias, $"{title} · will retry after a backoff", stopped: false);
                    }
                }
                finally
                {
                    // v2.8.1: the next rejoin waits a fresh random 15 to 30 seconds.
                    ScheduleNextRejoinSpacing();
                }
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                lblStatus.Text = "Auto-Rejoin error: " + ex.Message;
            }
        }
        finally
        {
            _rejoinRunning = false;
        }
    }

    /// <summary>
    /// v2.8.3: Every account in _desiredRunningAliases that is offline and should come back now:
    /// not running, no launch in flight, not stopped by a fatal launch error, and (when its
    /// client was closed on purpose by automation) offline for at least
    /// DesiredClosedConfirmSeconds. A client whose process is gone but that Refresh has not
    /// marked as exited (a silent exit) is reported through ReportSilentExit first. An alias
    /// whose account was deleted is forgotten.
    /// </summary>
    private List<SavedAccount> GetDesiredAccountsDueForRejoin()
    {
        var due = new List<SavedAccount>();
        DateTime now = DateTime.UtcNow;

        foreach (string alias in _desiredRunningAliases.ToList())
        {
            SavedAccount? account = _accounts.FirstOrDefault(a =>
                string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase));

            if (account == null)
            {
                // The account was deleted; there is nothing to relaunch.
                ForgetDesiredRunning(alias);
                continue;
            }

            if (_processes.HasPendingLaunch(account.Alias) || _processes.IsAccountRunning(account.Alias))
            {
                _desiredOfflineSinceUtc.Remove(alias);
                continue;
            }

            if (_rejoinStoppedAliases.Contains(alias))
            {
                continue;
            }

            TrackedClient? client = GetTrackedClientOrNull(account.Alias);

            if (client != null && !client.Exited && !client.ClosedByUser)
            {
                ReportSilentExit(client);
            }

            if (client != null && client.ClosedByUser)
            {
                // Closed on purpose by automation (or before Auto-Rejoin was turned on): give a
                // Coffee Break, Scheduled Sleep or restart time to register first.
                if (!_desiredOfflineSinceUtc.TryGetValue(alias, out DateTime since))
                {
                    _desiredOfflineSinceUtc[alias] = now;
                    continue;
                }

                if ((now - since).TotalSeconds < DesiredClosedConfirmSeconds)
                {
                    continue;
                }
            }

            due.Add(account);
        }

        return due;
    }

    /// <summary>
    /// v2.8.3: True while alias is still wanted online, is not stopped by a fatal launch error,
    /// is not running and has no launch in flight.
    /// </summary>
    private bool IsDesiredAndOffline(string alias)
    {
        return _desiredRunningAliases.Contains(alias) &&
               !_rejoinStoppedAliases.Contains(alias) &&
               !_processes.IsAccountRunning(alias) &&
               !_processes.HasPendingLaunch(alias);
    }

    /// <summary>
    /// v2.8.3: The account's latest tracked client, or null when it has none.
    /// </summary>
    private TrackedClient? GetTrackedClientOrNull(string alias)
    {
        return _processes.TryGetTrackedClient(alias, out TrackedClient? client) ? client : null;
    }

    /// <summary>
    /// v2.8.3: Where a desired account is relaunched: its tracked client's rejoin target when it
    /// has one, otherwise the target it was last launched into. Null when neither is known.
    /// </summary>
    private LaunchTarget? GetDesiredRelaunchTarget(string alias, TrackedClient? client)
    {
        if (client != null)
        {
            LaunchTarget? tracked = _processes.GetRejoinTarget(client);
            if (tracked != null)
            {
                return tracked;
            }
        }

        return _desiredTargets.TryGetValue(alias, out LaunchTarget? last) ? last : null;
    }

    /// <summary>
    /// v2.8.1: A client whose process is gone without Refresh having reported its exit. It is
    /// marked as exited, its log is read (LogAnalyzer.AnalyzeProcessExit) and the disconnect is
    /// recorded like any other (processes_ClientDisconnected), so the kick / disconnect backoff
    /// applies. Never throws.
    /// </summary>
    private void ReportSilentExit(TrackedClient client)
    {
        try
        {
            client.Exited = true;

            DisconnectInfo info = client.WatchdogDisconnect ??
                                  LogAnalyzer.AnalyzeProcessExit(client.Pid, client.LaunchTime);

            client.LastDisconnect = info;

            if (!string.IsNullOrEmpty(info.ErrorCode))
            {
                client.LastDisconnectReason = info.Summary;
            }

            processes_ClientDisconnected(client, info);
        }
        catch
        {
            // The rejoin still happens; only the reason and the backoff are missing.
        }
    }

    /// <summary>
    /// v2.8.1: Waits until the 15 to 30 second gap since the previous rejoin has passed. Returns
    /// false when the form is closing or the launch was cancelled meanwhile.
    /// </summary>
    private async Task<bool> WaitForRejoinSpacingAsync(string alias)
    {
        TimeSpan wait = _nextAutoRejoinUtc - DateTime.UtcNow;

        if (wait <= TimeSpan.Zero)
        {
            return true;
        }

        lblStatus.Text =
            $"Auto-Rejoin: waiting {wait.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s " +
            $"before relaunching '{alias}'...";

        try
        {
            await Task.Delay(wait, _launchCts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // v2.8.1: a random 15 to 30 seconds (a longer Launch Delay setting still wins) until the next
    // rejoin may start.
    private void ScheduleNextRejoinSpacing()
    {
        int waitMs = Math.Max(Random.Shared.Next(15000, 30001), GetLaunchDelaySeconds() * 1000);
        _nextAutoRejoinUtc = DateTime.UtcNow.AddMilliseconds(waitMs);
    }

    /// <summary>
    /// v2.8.1: The target for an Auto-Rejoin. Normally the exact same launch as before (same
    /// private server, JobId or followed user). With Spread Across Servers on, a non-Main alt
    /// whose last target was a public server (Public or JobId mode with a PlaceId) gets a
    /// different healthy public server from ServerBrowser.GetDistinctHealthyServersAsync: not
    /// the server it was in (so a kicked alt never lands back in the same lobby) and not a
    /// server another running client is in. When no such server is found (or the list cannot be
    /// fetched), a JobId target becomes a normal public join of the same place and a Public
    /// target stays as it is. note says what was done, or is null. Never throws.
    /// v2.8.3: target is passed in (the tracked client's rejoin target, or the last target of a
    /// desired account that has no tracked client, in which case client is null).
    /// </summary>
    private async Task<(LaunchTarget Target, string? Note)> PickRejoinTargetAsync(TrackedClient? client,
        SavedAccount account, LaunchTarget target)
    {
        bool publicServer = target.PlaceId > 0 &&
                            (target.Mode == LaunchMode.Public || target.Mode == LaunchMode.JobId);

        if (!_settings.SpreadAcrossServers || !publicServer || account.IsMain || (client != null && client.IsMain))
        {
            return (target, null);
        }

        // The server it left, and the servers the other running clients are in.
        var avoid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (target.Mode == LaunchMode.JobId && !string.IsNullOrWhiteSpace(target.JobId))
        {
            avoid.Add(target.JobId.Trim());
        }

        foreach (TrackedClient other in _processes.GetTrackedClients())
        {
            if (other == null || ReferenceEquals(other, client) || other.Exited ||
                other.Target == null || other.Target.Mode != LaunchMode.JobId ||
                other.Target.PlaceId != target.PlaceId || string.IsNullOrWhiteSpace(other.Target.JobId))
            {
                continue;
            }

            avoid.Add(other.Target.JobId.Trim());
        }

        LaunchTarget fallback = LaunchTarget.Public(target.PlaceId);

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            return (fallback, "Spread Across Servers: Roblox web requests are paused, so it joined a normal public server.");
        }

        try
        {
            string placeText = target.PlaceId.ToString(CultureInfo.InvariantCulture);
            lblStatus.Text = $"Auto-Rejoin: finding a different public server of place {placeText} for '{account.Alias}'...";

            // Ask for a few more than one, so the avoided servers can be skipped.
            List<string> servers = await ServerBrowser.GetDistinctHealthyServersAsync(
                target.PlaceId, avoid.Count + 3, _launchCts.Token);

            string? jobId = servers.FirstOrDefault(j => !string.IsNullOrWhiteSpace(j) && !avoid.Contains(j.Trim()));

            if (jobId != null)
            {
                return (LaunchTarget.ForJob(target.PlaceId, jobId.Trim()), "Spread Across Servers: joined a different public server.");
            }

            return (fallback, "Spread Across Servers: no other healthy server was free, so it joined a normal public server.");
        }
        catch (Exception ex)
        {
            return (fallback,
                $"Spread Across Servers: the server list could not be fetched ({ex.Message.Split('\n')[0]}), " +
                "so it joined a normal public server.");
        }
    }

    // === Form1.cs | PART 7 OF 8: END ===
    // === Form1.cs | PART 8 OF 8: START ===
    // =====================================================================
    // Window management: Tile Windows, Minimize All
    // =====================================================================

    private void btnTile_Click(object? sender, EventArgs e)
    {
        try
        {
            int arranged = _processes.TileAllRobloxWindows();

            if (arranged == 0)
            {
                lblStatus.Text = "Tile Windows: no Roblox windows found.";
                return;
            }

            lblStatus.Text = arranged == 1
                ? "Tiled 1 Roblox window."
                : $"Tiled {arranged} Roblox windows across the primary screen.";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Tile Windows failed.";
            MessageBox.Show($"Could not arrange the Roblox windows:\n{ex.Message}",
                "Tile Windows", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void btnMinimizeAll_Click(object? sender, EventArgs e)
    {
        try
        {
            int minimized = _processes.MinimizeAllRobloxWindows();

            if (minimized == 0)
            {
                lblStatus.Text = "Minimize All: no Roblox windows found.";
                return;
            }

            lblStatus.Text = minimized == 1
                ? "Minimized 1 Roblox window."
                : $"Minimized {minimized} Roblox windows. Anti-AFK still works while they are minimized.";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Minimize All failed.";
            MessageBox.Show($"Could not minimize the Roblox windows:\n{ex.Message}",
                "Minimize All Roblox", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // =====================================================================
    // Close All Roblox / Close All Alts
    // =====================================================================

    private async void btnCloseAll_Click(object? sender, EventArgs e)
    {
        await CloseAllRobloxWithUiAsync();
    }

    private async Task CloseAllRobloxWithUiAsync()
    {
        if (_closingAll) return;

        var confirm = MessageBox.Show(
            "Do you want to close all active Roblox windows?",
            "Close All Roblox", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        _closingAll = true;
        btnCloseAll.Enabled = false;
        btnCloseAllAlts.Enabled = false;
        menuCloseAll.Enabled = false;

        // v2.8.3: closed by hand, so Auto-Rejoin must not bring any of them back.
        ForgetAllDesiredRunning();

        try
        {
            // Marks tracked clients as closed on purpose (no Auto-Rejoin), then kills everything.
            // The mutex is intentionally untouched, so new clients can be launched immediately.
            KillResult result = await _processes.CloseAllRobloxAsync();

            if (result.Found == 0)
            {
                lblStatus.Text = "No Roblox instances were running.";
                return;
            }

            lblStatus.Text = result.Closed == 1
                ? "Closed 1 Roblox instance."
                : $"Closed {result.Closed} Roblox instances.";

            if (result.Failures.Count > 0)
            {
                lblStatus.Text += $" {result.Failures.Count} could not be closed.";

                MessageBox.Show(
                    $"{result.Failures.Count} Roblox instance(s) could not be closed:\n\n" +
                    string.Join("\n", result.Failures) + "\n\n" +
                    "If Roblox is running as Administrator, run this manager as Administrator too.",
                    "Close All Roblox", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Close All failed.";
            MessageBox.Show($"Could not close Roblox instances:\n{ex.Message}",
                "Close All Roblox", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _closingAll = false;

            if (!IsDisposed)
            {
                btnCloseAll.Enabled = true;
                btnCloseAllAlts.Enabled = true;
                menuCloseAll.Enabled = true;
                RefreshProcessState();
                UpdateRamLabel();
            }
        }
    }

    private async void btnCloseAllAlts_Click(object? sender, EventArgs e)
    {
        if (_closingAll || _killing) return;

        // The Main account is only protected if the manager launched it and it is still running.
        bool mainTracked = _processes.GetTrackedClients().Any(t => t.IsMain && !t.Exited);

        string prompt = mainTracked
            ? "Close every Roblox window except your Main account?"
            : "No running Main account was launched by this manager, so it cannot be told apart " +
              "from the alts.\n\nThis will close EVERY Roblox window. Continue?";

        var confirm = MessageBox.Show(prompt, "Close All Alts",
            MessageBoxButtons.YesNo, mainTracked ? MessageBoxIcon.Question : MessageBoxIcon.Warning);
        if (confirm != DialogResult.Yes) return;

        _closingAll = true;
        btnCloseAll.Enabled = false;
        btnCloseAllAlts.Enabled = false;
        menuCloseAll.Enabled = false;

        try
        {
            // v2.8.3: the alts are closed by hand; only the running Main stays wanted online.
            ForgetDesiredAltsOnly(mainTracked);

            int closed = _processes.CloseAllAltsOnly();

            // Give Windows a moment to finish ending the processes before refreshing the dots.
            await Task.Delay(500);

            if (IsDisposed) return;

            lblStatus.Text = closed == 0
                ? "Close All Alts: no alt Roblox windows were running."
                : closed == 1
                    ? "Closed 1 alt Roblox instance."
                    : $"Closed {closed} alt Roblox instances.";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Close All Alts failed.";
            MessageBox.Show($"Could not close the alt windows:\n{ex.Message}",
                "Close All Alts", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _closingAll = false;

            if (!IsDisposed)
            {
                btnCloseAll.Enabled = true;
                btnCloseAllAlts.Enabled = true;
                menuCloseAll.Enabled = true;
                RefreshProcessState();
                UpdateRamLabel();
            }
        }
    }

    // =====================================================================
    // Performance & Graphics Optimizer
    // =====================================================================

    /// <summary>
    /// v1.9: the isolated YTZStrap client folder (%LocalAppData%\YTZStrap\Client\version-xxxx\).
    /// The Potato graphics FastFlags are written there, never into stock Roblox.
    /// </summary>
    private static string? FindActiveRobloxVersionFolder()
    {
        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        return exe == null ? null : Path.GetDirectoryName(exe);
    }

    private static string GetGlobalSettingsPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox", GlobalSettingsFileName);
    }

    private static readonly Regex QualityLevelRegex = new(
        "(<token\\s+name=\"SavedQualityLevel\"\\s*>)[^<]*(</token>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex MasterVolumeRegex = new(
        "(<float\\s+name=\"MasterVolume\"\\s*>)[^<]*(</float>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string UpdateGlobalBasicSettings(int qualityLevel, bool muteVolume)
    {
        string path = GetGlobalSettingsPath();
        if (!File.Exists(path))
        {
            return $"{GlobalSettingsFileName} not found (launch Roblox once so it is created)";
        }

        string xml = File.ReadAllText(path, Encoding.UTF8);
        string updated = xml;

        bool qualityFound = QualityLevelRegex.IsMatch(updated);
        if (qualityFound)
        {
            updated = QualityLevelRegex.Replace(updated, "${1}" + qualityLevel + "${2}");
        }

        bool volumeFound = true;
        if (muteVolume)
        {
            volumeFound = MasterVolumeRegex.IsMatch(updated);
            if (volumeFound)
            {
                updated = MasterVolumeRegex.Replace(updated, "${1}0${2}");
            }
        }

        if (!string.Equals(xml, updated, StringComparison.Ordinal))
        {
            File.WriteAllText(path, updated, new UTF8Encoding(false));
        }

        var notes = new List<string>();
        notes.Add(qualityFound
            ? $"SavedQualityLevel = {qualityLevel}"
            : "SavedQualityLevel entry not found");
        if (muteVolume)
        {
            notes.Add(volumeFound ? "MasterVolume = 0" : "MasterVolume entry not found");
        }

        return string.Join(", ", notes);
    }

    private void btnApplyPerf_Click(object? sender, EventArgs e)
    {
        if (!chkPotato.Checked)
        {
            MessageBox.Show(
                "Potato Graphics Mode is not checked.\n\n" +
                "Check it to apply the low-spec settings, or use \"Reset to Default\" to restore " +
                "normal graphics.",
                "Nothing to Apply", MessageBoxButtons.OK, MessageBoxIcon.Information);
            lblStatus.Text = "Nothing applied: Potato Graphics Mode is off.";
            return;
        }

        try
        {
            string? versionFolder = FindActiveRobloxVersionFolder();
            if (versionFolder == null)
            {
                MessageBox.Show(
                    "Could not find a Roblox installation.\n\n" +
                    "Looked for RobloxPlayerBeta.exe inside %localappdata%\\Roblox\\Versions (YTZStrap works on its own copy in %localappdata%\\YTZStrap\\Client).\n" +
                    "Install and launch Roblox once, then try again.",
                    "Roblox Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                lblStatus.Text = "Performance settings not applied: Roblox not found.";
                return;
            }

            // 1. ClientAppSettings.json: only the allowlisted Potato flags.
            string settingsFolder = Path.Combine(versionFolder, ClientSettingsFolderName);
            Directory.CreateDirectory(settingsFolder); // No-op if it already exists.

            var flags = new Dictionary<string, object>
            {
                ["DFFlagTextureQualityOverrideEnabled"] = true,
                ["DFIntTextureQualityOverride"] = 0,
                ["FIntDebugForceMSAASamples"] = 1,
                ["DFFlagDebugPauseVoxelizer"] = true,
                ["DFIntDebugFRMQualityLevelOverride"] = 1,
                ["FIntFRMMaxGrassDistance"] = 0,
                ["FIntFRMMinGrassDistance"] = 0,
                ["FFlagDebugSkyGray"] = true
            };

            string json = JsonSerializer.Serialize(flags, JsonOptions);
            string settingsFile = Path.Combine(settingsFolder, ClientSettingsFileName);
            File.WriteAllText(settingsFile, json, new UTF8Encoding(false));

            // 2. GlobalBasicSettings_13.xml: quality level 1 and muted.
            string xmlResult;
            try
            {
                xmlResult = UpdateGlobalBasicSettings(1, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                xmlResult = "could not edit " + GlobalSettingsFileName + " (" + ex.Message + ")";
            }

            bool robloxRunning = ProcessHelper.SnapshotRobloxPids().Count > 0;

            lblStatus.Text = "Potato Graphics applied. " + xmlResult + ". " +
                (robloxRunning
                    ? "Restart running Roblox clients to use it."
                    : "It takes effect on the next launch.");
        }
        catch (UnauthorizedAccessException ex)
        {
            lblStatus.Text = "Performance settings failed (access denied).";
            MessageBox.Show(
                "Access was denied while writing the settings files.\n\n" +
                $"{ex.Message}\n\nTry running the manager as Administrator.",
                "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (IOException ex)
        {
            lblStatus.Text = "Performance settings failed (file error).";
            MessageBox.Show($"Could not write the settings files:\n{ex.Message}",
                "File Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Performance settings failed.";
            MessageBox.Show($"Unexpected error while applying settings:\n{ex.Message}",
                "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void btnResetPerf_Click(object? sender, EventArgs e)
    {
        try
        {
            bool deletedFlags = false;

            // 1. Delete ClientAppSettings.json from the newest Roblox version folder.
            string? versionFolder = FindActiveRobloxVersionFolder();
            if (versionFolder != null)
            {
                string settingsFile = Path.Combine(versionFolder, ClientSettingsFolderName, ClientSettingsFileName);
                if (File.Exists(settingsFile))
                {
                    File.Delete(settingsFile);
                    deletedFlags = true;
                }
            }

            // 2. Put SavedQualityLevel back to 0 (Automatic). MasterVolume is left as it is.
            string xmlResult;
            try
            {
                xmlResult = UpdateGlobalBasicSettings(0, false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                xmlResult = "could not edit " + GlobalSettingsFileName + " (" + ex.Message + ")";
            }

            chkPotato.Checked = false;

            lblStatus.Text = "Normal graphics restored for future launches" +
                (deletedFlags ? " (ClientAppSettings.json deleted). " : ". ") + xmlResult + ".";
        }
        catch (UnauthorizedAccessException ex)
        {
            lblStatus.Text = "Reset failed (access denied).";
            MessageBox.Show(
                "Access was denied while resetting the settings.\n\n" +
                $"{ex.Message}\n\nTry running the manager as Administrator.",
                "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (IOException ex)
        {
            lblStatus.Text = "Reset failed (file error).";
            MessageBox.Show(
                $"Could not reset the settings. A Roblox client may still be using a file.\n\n{ex.Message}",
                "File Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Reset failed.";
            MessageBox.Show($"Unexpected error while resetting settings:\n{ex.Message}",
                "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // =====================================================================
    // Anti-AFK (v2.5: 15-second scheduler, independent per-account schedules)
    // =====================================================================

    private int GetAntiAfkMinutes()
    {
        int minutes = (int)nudAntiAfkMinutes.Value;
        return Math.Clamp(minutes, StorageManager.MinAntiAfkMinutes, StorageManager.MaxAntiAfkMinutes);
    }

    /// <summary>
    /// v2.5: The Anti-AFK timer is only a 15-second scheduler check (AntiAfkSchedulerTickMs in
    /// Form1.Automation.cs). Each tracked client is pulsed on its own random 4 to 14 minute
    /// NextAntiAfkUtc by ProcessHelper.RunAntiAfkPulseAsync, so the minutes box no longer sets
    /// the pulse rate (its value is still saved in settings.json).
    /// </summary>
    private int GetAntiAfkIntervalMs()
    {
        return AntiAfkSchedulerTickMs;
    }

    /// <summary>
    /// Starts or stops Anti-AFK. v2.7: the new state is written to settings.json
    /// (EnableAntiAfk) right after this runs, by persistentToggle_CheckedChanged in
    /// Form1.Automation.cs; it is restored by LoadSettingsIntoUi at startup.
    /// </summary>
    private void chkAntiAfk_CheckedChanged(object? sender, EventArgs e)
    {
        if (chkAntiAfk.Checked)
        {
            // Stop Windows from sleeping while Anti-AFK is active (the screen can still turn off).
            bool awake = _processes.SetKeepAwake(true);

            antiAfkTimer.Interval = GetAntiAfkIntervalMs();
            antiAfkTimer.Start();

            // Form1.Automation's antiAfkScheduler_SettingChanged runs next and replaces the text
            // after "Next pulse at " with the per-account schedule and the next due account.
            lblStatus.Text = "Anti-AFK enabled. " +
                (awake ? "PC will stay awake. " : "Could not keep the PC awake. ") +
                "Next pulse at " + DateTime.Now.AddMilliseconds(antiAfkTimer.Interval).ToString("HH:mm:ss") + ".";
        }
        else
        {
            antiAfkTimer.Stop();
            _processes.SetKeepAwake(false);
            lblStatus.Text = "Anti-AFK disabled. Windows can sleep again.";
        }
    }

    private void nudAntiAfkMinutes_ValueChanged(object? sender, EventArgs e)
    {
        bool wasRunning = antiAfkTimer.Enabled;

        // v2.5: the timer stays a 15-second scheduler tick; restart it so the next check counts
        // from now.
        antiAfkTimer.Stop();
        antiAfkTimer.Interval = GetAntiAfkIntervalMs();

        if (wasRunning)
        {
            antiAfkTimer.Start();
        }

        if (_loadingSettings) return;

        SaveSettings();

        lblStatus.Text =
            $"Anti-AFK minutes saved ({GetAntiAfkMinutes()} min). " +
            "Each account keeps its own random 4-14 min schedule, checked every 15 seconds.";
    }

    /// <summary>
    /// v2.5: InitializeAutomation (Form1.Automation.cs) unhooks this handler and hooks
    /// antiAfkScheduler_Tick instead. If this one is still hooked (automation not initialized
    /// yet), it runs the same per-account scheduler check, so the 15-second tick can never
    /// pulse every window at once.
    /// </summary>
    private void antiAfkTimer_Tick(object? sender, EventArgs e)
    {
        antiAfkScheduler_Tick(sender, e);
    }

    private async void btnTestAntiAfk_Click(object? sender, EventArgs e)
    {
        await RunAntiAfkPulseAsync(true);
    }

    /// <summary>
    /// v2.5: Runs ProcessHelper.RunAntiAfkPulseAsync once. isManualTest (the Test Anti-AFK
    /// button) passes forceAll: true, so every tracked client past its 25 s boot grace period is
    /// pulsed now with one random action and then gets a fresh 4 to 14 minute schedule; the
    /// window you are using is still skipped. Clients this manager did not launch are not
    /// tracked, so they are not pulsed.
    /// </summary>
    private async Task RunAntiAfkPulseAsync(bool isManualTest)
    {
        if (_pulseRunning || _killing)
        {
            if (isManualTest && _pulseRunning)
            {
                MessageBox.Show("An anti-AFK pulse is already running. Please wait a moment.",
                    "Busy", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        _pulseRunning = true;
        btnTestAntiAfk.Enabled = false;

        try
        {
            AntiAfkResult result = await _processes.RunAntiAfkPulseAsync(
                count => lblStatus.Text = $"Anti-AFK: pulsing {count} account(s)...",
                () => _killing || IsDisposed,
                forceAll: isManualTest);

            if (_killing || IsDisposed) return;

            string stamp = DateTime.Now.ToString("HH:mm:ss");

            if (result.WindowCount == 0)
            {
                if (result.Skipped > 0)
                {
                    // Every due Roblox window is the one you are playing in.
                    lblAntiAfkStatus.Text =
                        $"Last anti-AFK pulse: {stamp} (skipped, you are playing in {result.Skipped} window(s))";
                    lblStatus.Text = "Anti-AFK: skipped, you are playing in that Roblox window.";

                    if (isManualTest)
                    {
                        MessageBox.Show(
                            "The only Roblox window that was due is the one you are using, so it was skipped.\n\n" +
                            "Anti-AFK never pulses a window you are actively playing in.",
                            "Anti-AFK Skipped", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                else if (result.SkippedBusy)
                {
                    lblStatus.Text = "Anti-AFK: input is busy (macro or client launching). It will retry shortly.";

                    if (isManualTest)
                    {
                        MessageBox.Show(
                            "Input is busy right now (a macro is running or a client is launching).\n\n" +
                            "The accounts will be retried within a minute.",
                            "Anti-AFK Busy", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                else if (result.NotYetDue > 0)
                {
                    lblStatus.Text = isManualTest
                        ? $"Anti-AFK: {result.NotYetDue} client(s) are still loading (25 s boot grace)."
                        : "Anti-AFK: no account is due yet.";

                    if (isManualTest)
                    {
                        MessageBox.Show(
                            $"{result.NotYetDue} Roblox client(s) are still in their 25 second boot grace period.\n\n" +
                            "Try again in a few seconds.",
                            "Anti-AFK Waiting", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                else
                {
                    lblAntiAfkStatus.Text = $"Last anti-AFK pulse: {stamp} (no tracked Roblox windows found)";
                    lblStatus.Text = "Anti-AFK: no Roblox windows launched by this manager were found.";

                    if (isManualTest)
                    {
                        MessageBox.Show(
                            "No running Roblox clients launched by this manager were found.\n\n" +
                            "Launch at least one account from the manager first, then try again.",
                            "No Roblox Windows", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }

                return;
            }

            if (result.Aborted) return;

            string skippedNote = result.Skipped > 0 ? $", {result.Skipped} skipped" : string.Empty;

            lblAntiAfkStatus.Text =
                $"Last anti-AFK pulse: {stamp} ({result.Succeeded}/{result.WindowCount} account(s){skippedNote})";
            lblStatus.Text =
                $"Anti-AFK pulse complete ({result.Succeeded}/{result.WindowCount}{skippedNote}). " +
                DescribeNextAntiAfkDue();

            UpdateRamLabel();

            if (isManualTest && result.Succeeded < result.WindowCount)
            {
                MessageBox.Show(
                    $"Only {result.Succeeded} of {result.WindowCount} Roblox window(s) accepted the input.\n\n" +
                    "Common causes: Roblox is running as Administrator while this app is not " +
                    "(Windows blocks input between different privilege levels), Windows " +
                    "refused to change the foreground window, or input was busy. Those accounts " +
                    "are retried within a minute.",
                    "Partial Result", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Anti-AFK failed.";
            MessageBox.Show($"Anti-AFK pulse failed:\n{ex.Message}", "Anti-AFK Error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _pulseRunning = false;

            if (!IsDisposed)
            {
                btnTestAntiAfk.Enabled = true;
            }
        }
    }
}
// === Form1.cs | PART 8 OF 8: END ===