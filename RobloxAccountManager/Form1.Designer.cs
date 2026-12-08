// === Form1.Designer.cs | PART 1 OF 5: START ===
using System.Linq.Expressions;

namespace RobloxAccountManager;

partial class Form1
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        tabMain = new TabControl();
        tabLauncher = new TabPage();
        grpLaunch = new GroupBox();
        lblPlaceId = new Label();
        txtPlaceId = new TextBox();
        lblServerMode = new Label();
        cmbServerMode = new ComboBox();
        lblTarget = new Label();
        txtTarget = new TextBox();
        chkPrivateServer = new StrapCheckBox();
        txtPrivateServer = new TextBox();
        chkAutoMinimize = new StrapCheckBox();
        lblSelectedInfo = new Label();
        btnLaunch = new Button();
        btnLaunchMain = new Button();
        lblGroupFilter = new Label();
        cmbGroupFilter = new ComboBox();
        btnLaunchAll = new Button();
        btnLaunchGroup = new Button();
        btnCloseGroup = new Button();
        grpSession = new GroupBox();
        chkAutoRejoin = new StrapCheckBox();
        lblRunningCount = new Label();
        btnTile = new Button();
        btnMinimizeAll = new Button();
        btnCloseAll = new Button();
        btnCloseAllAlts = new Button();
        lblRollingRestart = new Label();
        nudRollingRestartHours = new NumericUpDown();
        chkExcludeMainRestart = new StrapCheckBox();
        grpMemory = new GroupBox();
        chkAutoTrim = new StrapCheckBox();
        btnTrimRam = new Button();
        btnShrinkAlts = new Button();
        grpDashboard = new GroupBox();
        lblFarmTelemetry = new Label();
        dgvDashboard = new DataGridView();
        colDashAlias = new DataGridViewTextBoxColumn();
        colDashStatus = new DataGridViewTextBoxColumn();
        colDashGame = new DataGridViewTextBoxColumn();
        colDashUptime = new DataGridViewTextBoxColumn();
        colDashRam = new DataGridViewTextBoxColumn();
        colDisconnectReason = new DataGridViewTextBoxColumn();
        grpMacro = new GroupBox();
        lblMacro = new Label();
        txtMacro = new TextBox();
        chkPressEnter = new StrapCheckBox();
        chkMacroAltsOnly = new StrapCheckBox();
        lblMacroDelay = new Label();
        nudMacroDelay = new NumericUpDown();
        btnBroadcastMacro = new Button();
        chkEnableScheduledMacro = new StrapCheckBox();
        lblMacroInterval = new Label();
        nudMacroIntervalSeconds = new NumericUpDown();
        lblHopMax = new Label();
        nudHopMaxPlayers = new NumericUpDown();
        btnLowPopHop = new Button();
        tabAccounts = new TabPage();
        grpSaved = new GroupBox();
        lstAccounts = new ListBox();
        btnMoveUp = new Button();
        btnMoveDown = new Button();
        btnSetMain = new Button();
        btnEdit = new Button();
        btnDelete = new Button();
        grpEditor = new GroupBox();
        lblAlias = new Label();
        txtAlias = new TextBox();
        lblToken = new Label();
        chkShowCookie = new StrapCheckBox();
        txtToken = new TextBox();
        lblGroupTag = new Label();
        txtGroupTag = new TextBox();
        lblCustomPlaceId = new Label();
        txtCustomPlaceId = new TextBox();
        lblCustomPrivateLink = new Label();
        txtCustomPrivateLink = new TextBox();
        lblCustomMacro = new Label();
        txtCustomMacro = new TextBox();
        lblEditHint = new Label();
        btnSave = new Button();
        btnCancelEdit = new Button();
        btnCheckCookies = new Button();
        grpBackup = new GroupBox();
        btnExportBackup = new Button();
        btnImportBackup = new Button();
        lblBackupHint = new Label();
        tabSettings = new TabPage();
        grpAntiAfk = new GroupBox();
        chkAntiAfk = new StrapCheckBox();
        lblAntiAfkInterval = new Label();
        nudAntiAfkMinutes = new NumericUpDown();
        btnTestAntiAfk = new Button();
        lblAntiAfkStatus = new Label();
        grpPerf = new GroupBox();
        chkPotato = new StrapCheckBox();
        btnApplyPerf = new Button();
        btnResetPerf = new Button();
        grpKill = new GroupBox();
        chkKillSwitch = new StrapCheckBox();
        lblKillKey = new Label();
        cmbKillKey = new ComboBox();
        lblKillInfo = new Label();
        grpAppearance = new GroupBox();
        chkDarkMode = new StrapCheckBox();
        chkMinimizeToTray = new StrapCheckBox();
        grpLaunchSecurity = new GroupBox();
        lblLaunchDelay = new Label();
        nudLaunchDelay = new NumericUpDown();
        btnStartupPassword = new Button();
        lblPasswordStatus = new Label();
        grpDiscord = new GroupBox();
        chkWebhookAlerts = new StrapCheckBox();
        lblWebhookUrl = new Label();
        txtWebhookUrl = new TextBox();
        btnTestWebhook = new Button();
        lblWebhookHint = new Label();
        grpMacroHotkey = new GroupBox();
        lblMacroHotkey = new Label();
        cmbMacroHotkey = new ComboBox();
        lblMacroHotkeyInfo = new Label();
        grpClientUpdate = new GroupBox();
        chkAutoUpdateClient = new StrapCheckBox();
        lblAutoUpdateHint = new Label();
        grpMaintenance = new GroupBox();
        chkEnableFollowMain = new StrapCheckBox();
        lblDiscordHeartbeat = new Label();
        nudDiscordHeartbeatHours = new NumericUpDown();
        chkAutoPruneLogs = new StrapCheckBox();
        chkAutoDailyBackup = new StrapCheckBox();
        chkEnableSessionSchedule = new StrapCheckBox();
        nudScheduleStartHour = new NumericUpDown();
        nudScheduleStopHour = new NumericUpDown();
        chkEnableCoffeeBreaks = new StrapCheckBox();
        lblStealthSummary = new Label();
        tabGames = new TabPage();
        grpGames = new GroupBox();
        lstGames = new ListBox();
        btnUseGame = new Button();
        btnEditGame = new Button();
        btnDeleteGame = new Button();
        grpGameEditor = new GroupBox();
        lblGameName = new Label();
        txtGameName = new TextBox();
        lblGamePlaceId = new Label();
        txtGamePlaceId = new TextBox();
        lblGameLink = new Label();
        txtGameLink = new TextBox();
        lblGameHint = new Label();
        btnSaveGame = new Button();
        btnCancelGameEdit = new Button();
        grpPlayers = new GroupBox();
        lstPlayers = new ListBox();
        lblPlayerName = new Label();
        txtPlayerName = new TextBox();
        lblPlayerId = new Label();
        txtPlayerId = new TextBox();
        btnSavePlayer = new Button();
        btnDeletePlayer = new Button();
        btnUsePlayer = new Button();
        tabServers = new TabPage();
        grpServers = new GroupBox();
        lblServerPlaceId = new Label();
        txtServerPlaceId = new TextBox();
        btnFetchServers = new Button();
        lblServerStatus = new Label();
        dgvServers = new DataGridView();
        colServerJobId = new DataGridViewTextBoxColumn();
        colServerPlayers = new DataGridViewTextBoxColumn();
        colServerPing = new DataGridViewTextBoxColumn();
        colServerFps = new DataGridViewTextBoxColumn();
        btnLaunchIntoServer = new Button();
        tabCookieFetcher = new TabPage();
        pnlCookieFetcherTop = new Panel();
        lblFetcherAlias = new Label();
        txtFetcherAlias = new TextBox();
        btnFetcherStart = new Button();
        btnFetcherGrab = new Button();
        btnFetcherClear = new Button();
        lblFetcherStatus = new Label();
        webViewCookieFetcher = new Microsoft.Web.WebView2.WinForms.WebView2();
        tabAutomationStats = new TabPage();
        grpAdvancedStealth = new GroupBox();
        chkAutoThrottleHighRam = new StrapCheckBox();
        chkSendAltsToSecondaryMonitor = new StrapCheckBox();
        chkSpreadAcrossServers = new StrapCheckBox();
        lblMacroTokenHint = new Label();
        pnlStatsBottom = new Panel();
        btnResetLifetimeStats = new Button();
        lblStatsSummary = new Label();
        dgvLifetimeStats = new DataGridView();
        colStatAlias = new DataGridViewTextBoxColumn();
        colStatFarmedTime = new DataGridViewTextBoxColumn();
        colStatSessions = new DataGridViewTextBoxColumn();
        colStatDisconnects = new DataGridViewTextBoxColumn();
        colStatLastError = new DataGridViewTextBoxColumn();
        statusStrip = new StatusStrip();
        lblStatus = new ToolStripStatusLabel();
        lblRam = new ToolStripStatusLabel();
        antiAfkTimer = new System.Windows.Forms.Timer(components);
        rejoinTimer = new System.Windows.Forms.Timer(components);
        monitorTimer = new System.Windows.Forms.Timer(components);
        trayIcon = new NotifyIcon(components);
        trayMenu = new ContextMenuStrip(components);
        menuRestore = new ToolStripMenuItem();
        menuCloseAll = new ToolStripMenuItem();
        menuExit = new ToolStripMenuItem();
        tabMain.SuspendLayout();
        tabLauncher.SuspendLayout();
        grpLaunch.SuspendLayout();
        grpSession.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)nudRollingRestartHours).BeginInit();
        grpMemory.SuspendLayout();
        grpDashboard.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)dgvDashboard).BeginInit();
        grpMacro.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)nudMacroDelay).BeginInit();
        ((System.ComponentModel.ISupportInitialize)nudHopMaxPlayers).BeginInit();
        ((System.ComponentModel.ISupportInitialize)nudMacroIntervalSeconds).BeginInit();
        tabAccounts.SuspendLayout();
        grpSaved.SuspendLayout();
        grpEditor.SuspendLayout();
        grpBackup.SuspendLayout();
        tabSettings.SuspendLayout();
        grpAntiAfk.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)nudAntiAfkMinutes).BeginInit();
        grpPerf.SuspendLayout();
        grpKill.SuspendLayout();
        grpAppearance.SuspendLayout();
        grpLaunchSecurity.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)nudLaunchDelay).BeginInit();
        grpDiscord.SuspendLayout();
        grpMacroHotkey.SuspendLayout();
        grpClientUpdate.SuspendLayout();
        grpMaintenance.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)nudDiscordHeartbeatHours).BeginInit();
        ((System.ComponentModel.ISupportInitialize)nudScheduleStartHour).BeginInit();
        ((System.ComponentModel.ISupportInitialize)nudScheduleStopHour).BeginInit();
        tabGames.SuspendLayout();
        grpGames.SuspendLayout();
        grpGameEditor.SuspendLayout();
        grpPlayers.SuspendLayout();
        tabServers.SuspendLayout();
        grpServers.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)dgvServers).BeginInit();
        tabCookieFetcher.SuspendLayout();
        pnlCookieFetcherTop.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)webViewCookieFetcher).BeginInit();
        tabAutomationStats.SuspendLayout();
        grpAdvancedStealth.SuspendLayout();
        pnlStatsBottom.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)dgvLifetimeStats).BeginInit();
        statusStrip.SuspendLayout();
        trayMenu.SuspendLayout();
        SuspendLayout();
        //
        // tabMain
        //
        tabMain.Controls.Add(tabLauncher);
        tabMain.Controls.Add(tabAccounts);
        tabMain.Controls.Add(tabSettings);
        tabMain.Controls.Add(tabGames);
        tabMain.Controls.Add(tabServers);
        tabMain.Controls.Add(tabCookieFetcher);
        tabMain.Controls.Add(tabAutomationStats);
        tabMain.Dock = DockStyle.Fill;
        tabMain.Location = new Point(0, 0);
        tabMain.Name = "tabMain";
        tabMain.Padding = new Point(18, 6);
        tabMain.SelectedIndex = 0;
        tabMain.Size = new Size(1000, 670);
        tabMain.TabIndex = 0;
        //
        // tabLauncher
        //
        tabLauncher.Controls.Add(grpMacro);
        tabLauncher.Controls.Add(grpDashboard);
        tabLauncher.Controls.Add(grpMemory);
        tabLauncher.Controls.Add(grpSession);
        tabLauncher.Controls.Add(grpLaunch);
        tabLauncher.Location = new Point(4, 30);
        tabLauncher.Name = "tabLauncher";
        tabLauncher.Padding = new Padding(12);
        tabLauncher.Size = new Size(992, 636);
        tabLauncher.TabIndex = 0;
        tabLauncher.Text = "Launcher";
        tabLauncher.UseVisualStyleBackColor = true;
        //
        // grpLaunch
        //
        grpLaunch.Controls.Add(btnCloseGroup);
        grpLaunch.Controls.Add(btnLaunchGroup);
        grpLaunch.Controls.Add(btnLaunchAll);
        grpLaunch.Controls.Add(cmbGroupFilter);
        grpLaunch.Controls.Add(lblGroupFilter);
        grpLaunch.Controls.Add(btnLaunchMain);
        grpLaunch.Controls.Add(btnLaunch);
        grpLaunch.Controls.Add(lblSelectedInfo);
        grpLaunch.Controls.Add(chkAutoMinimize);
        grpLaunch.Controls.Add(txtPrivateServer);
        grpLaunch.Controls.Add(chkPrivateServer);
        grpLaunch.Controls.Add(txtTarget);
        grpLaunch.Controls.Add(lblTarget);
        grpLaunch.Controls.Add(cmbServerMode);
        grpLaunch.Controls.Add(lblServerMode);
        grpLaunch.Controls.Add(txtPlaceId);
        grpLaunch.Controls.Add(lblPlaceId);
        grpLaunch.Location = new Point(12, 12);
        grpLaunch.Name = "grpLaunch";
        grpLaunch.Size = new Size(568, 254);
        grpLaunch.TabIndex = 0;
        grpLaunch.TabStop = false;
        grpLaunch.Text = "Launch";
        //
        // lblPlaceId
        //
        lblPlaceId.AutoSize = true;
        lblPlaceId.Location = new Point(16, 28);
        lblPlaceId.Name = "lblPlaceId";
        lblPlaceId.Size = new Size(48, 15);
        lblPlaceId.TabIndex = 0;
        lblPlaceId.Text = "PlaceId";
        //
        // txtPlaceId
        //
        txtPlaceId.Location = new Point(16, 48);
        txtPlaceId.Name = "txtPlaceId";
        txtPlaceId.Size = new Size(260, 23);
        txtPlaceId.TabIndex = 1;
        //
        // lblServerMode
        //
        lblServerMode.AutoSize = true;
        lblServerMode.Location = new Point(300, 28);
        lblServerMode.Name = "lblServerMode";
        lblServerMode.Size = new Size(72, 15);
        lblServerMode.TabIndex = 2;
        lblServerMode.Text = "Server Mode";
        //
        // cmbServerMode
        //
        cmbServerMode.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbServerMode.FormattingEnabled = true;
        cmbServerMode.Items.AddRange(new object[] { "Public", "Private Server", "Specific JobId", "Follow User ID" });
        cmbServerMode.Location = new Point(300, 48);
        cmbServerMode.Name = "cmbServerMode";
        cmbServerMode.Size = new Size(252, 23);
        cmbServerMode.SelectedIndex = 0;
        cmbServerMode.TabIndex = 3;
        cmbServerMode.SelectedIndexChanged += cmbServerMode_SelectedIndexChanged;
        //
        // lblTarget
        //
        lblTarget.AutoSize = true;
        lblTarget.Location = new Point(16, 84);
        lblTarget.Name = "lblTarget";
        lblTarget.Size = new Size(160, 15);
        lblTarget.TabIndex = 4;
        lblTarget.Text = "Target (not used for Public)";
        //
        // txtTarget
        //
        txtTarget.Enabled = false;
        txtTarget.Location = new Point(16, 104);
        txtTarget.Name = "txtTarget";
        txtTarget.PlaceholderText = "Private server link or code, JobId, or user id (depends on Server Mode)";
        txtTarget.Size = new Size(536, 23);
        txtTarget.TabIndex = 5;
        //
        // chkPrivateServer
        //
        chkPrivateServer.AutoSize = true;
        chkPrivateServer.Location = new Point(300, 142);
        chkPrivateServer.Name = "chkPrivateServer";
        chkPrivateServer.Size = new Size(125, 19);
        chkPrivateServer.TabIndex = 6;
        chkPrivateServer.TabStop = false;
        chkPrivateServer.Text = "Join Private Server";
        chkPrivateServer.UseVisualStyleBackColor = true;
        chkPrivateServer.Visible = false;
        chkPrivateServer.CheckedChanged += chkPrivateServer_CheckedChanged;
        //
        // txtPrivateServer
        //
        txtPrivateServer.Enabled = false;
        txtPrivateServer.Location = new Point(300, 162);
        txtPrivateServer.Name = "txtPrivateServer";
        txtPrivateServer.PlaceholderText = "Paste a private server share link or the raw link code";
        txtPrivateServer.Size = new Size(252, 23);
        txtPrivateServer.TabIndex = 7;
        txtPrivateServer.TabStop = false;
        txtPrivateServer.Visible = false;
        //
        // chkAutoMinimize
        //
        chkAutoMinimize.AutoSize = true;
        chkAutoMinimize.Location = new Point(16, 142);
        chkAutoMinimize.Name = "chkAutoMinimize";
        chkAutoMinimize.Size = new Size(170, 19);
        chkAutoMinimize.TabIndex = 8;
        chkAutoMinimize.Text = "Auto-Minimize Alts (10s)";
        chkAutoMinimize.UseVisualStyleBackColor = true;
        chkAutoMinimize.CheckedChanged += chkAutoMinimize_CheckedChanged;
        //
        // lblSelectedInfo
        //
        lblSelectedInfo.AutoSize = true;
        lblSelectedInfo.Location = new Point(16, 172);
        lblSelectedInfo.Name = "lblSelectedInfo";
        lblSelectedInfo.Size = new Size(190, 15);
        lblSelectedInfo.TabIndex = 9;
        lblSelectedInfo.Text = "Selected account: (none selected)";
        //
        // btnLaunch
        //
        btnLaunch.Location = new Point(16, 206);
        btnLaunch.Name = "btnLaunch";
        btnLaunch.Size = new Size(140, 34);
        btnLaunch.TabIndex = 10;
        btnLaunch.Text = "Launch Selected";
        btnLaunch.UseVisualStyleBackColor = true;
        btnLaunch.Click += btnLaunch_Click;
        //
        // btnLaunchMain
        //
        btnLaunchMain.Location = new Point(162, 206);
        btnLaunchMain.Name = "btnLaunchMain";
        btnLaunchMain.Size = new Size(140, 34);
        btnLaunchMain.TabIndex = 11;
        btnLaunchMain.Text = "Launch Main Account";
        btnLaunchMain.UseVisualStyleBackColor = true;
        btnLaunchMain.Click += btnLaunchMain_Click;
        //
        // lblGroupFilter
        //
        lblGroupFilter.AutoSize = true;
        lblGroupFilter.Location = new Point(310, 189);
        lblGroupFilter.Name = "lblGroupFilter";
        lblGroupFilter.Size = new Size(77, 15);
        lblGroupFilter.TabIndex = 12;
        lblGroupFilter.Text = "Group Filter";
        //
        // cmbGroupFilter
        //
        cmbGroupFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbGroupFilter.FormattingEnabled = true;
        cmbGroupFilter.Items.AddRange(new object[] { "All", "Main", "Alts" });
        cmbGroupFilter.Location = new Point(310, 212);
        cmbGroupFilter.Name = "cmbGroupFilter";
        cmbGroupFilter.Size = new Size(100, 23);
        cmbGroupFilter.SelectedIndex = 0;
        cmbGroupFilter.TabIndex = 13;
        //
        // btnLaunchAll
        //
        btnLaunchAll.Location = new Point(416, 206);
        btnLaunchAll.Name = "btnLaunchAll";
        btnLaunchAll.Size = new Size(136, 34);
        btnLaunchAll.TabIndex = 14;
        btnLaunchAll.Text = "Launch All Alts";
        btnLaunchAll.UseVisualStyleBackColor = true;
        btnLaunchAll.Click += btnLaunchAll_Click;
        //
        // btnLaunchGroup
        //
        btnLaunchGroup.Location = new Point(300, 148);
        btnLaunchGroup.Name = "btnLaunchGroup";
        btnLaunchGroup.Size = new Size(122, 32);
        btnLaunchGroup.TabIndex = 15;
        btnLaunchGroup.Text = "Launch Group";
        btnLaunchGroup.UseVisualStyleBackColor = true;
        //
        // btnCloseGroup
        //
        btnCloseGroup.Location = new Point(430, 148);
        btnCloseGroup.Name = "btnCloseGroup";
        btnCloseGroup.Size = new Size(122, 32);
        btnCloseGroup.TabIndex = 16;
        btnCloseGroup.Text = "Close Group";
        btnCloseGroup.UseVisualStyleBackColor = true;
        //
        // grpSession
        //
        grpSession.Controls.Add(chkExcludeMainRestart);
        grpSession.Controls.Add(nudRollingRestartHours);
        grpSession.Controls.Add(lblRollingRestart);
        grpSession.Controls.Add(btnCloseAllAlts);
        grpSession.Controls.Add(btnCloseAll);
        grpSession.Controls.Add(btnMinimizeAll);
        grpSession.Controls.Add(btnTile);
        grpSession.Controls.Add(lblRunningCount);
        grpSession.Controls.Add(chkAutoRejoin);
        grpSession.Location = new Point(12, 278);
        grpSession.Name = "grpSession";
        grpSession.Size = new Size(568, 184);
        grpSession.TabIndex = 1;
        grpSession.TabStop = false;
        grpSession.Text = "Session";
        //
        // chkAutoRejoin
        //
        chkAutoRejoin.AutoSize = true;
        chkAutoRejoin.Location = new Point(16, 28);
        chkAutoRejoin.Name = "chkAutoRejoin";
        chkAutoRejoin.Size = new Size(176, 19);
        chkAutoRejoin.TabIndex = 0;
        chkAutoRejoin.Text = "Auto-Rejoin on Disconnect";
        chkAutoRejoin.UseVisualStyleBackColor = true;
        chkAutoRejoin.CheckedChanged += chkAutoRejoin_CheckedChanged;
        //
        // lblRunningCount
        //
        lblRunningCount.AutoSize = true;
        lblRunningCount.Location = new Point(16, 58);
        lblRunningCount.Name = "lblRunningCount";
        lblRunningCount.Size = new Size(97, 15);
        lblRunningCount.TabIndex = 1;
        lblRunningCount.Text = "Running clients: 0";
        //
        // btnTile
        //
        btnTile.Location = new Point(16, 88);
        btnTile.Name = "btnTile";
        btnTile.Size = new Size(262, 34);
        btnTile.TabIndex = 2;
        btnTile.Text = "Tile Windows";
        btnTile.UseVisualStyleBackColor = true;
        btnTile.Click += btnTile_Click;
        //
        // btnMinimizeAll
        //
        btnMinimizeAll.Location = new Point(290, 88);
        btnMinimizeAll.Name = "btnMinimizeAll";
        btnMinimizeAll.Size = new Size(262, 34);
        btnMinimizeAll.TabIndex = 3;
        btnMinimizeAll.Text = "Minimize All Roblox";
        btnMinimizeAll.UseVisualStyleBackColor = true;
        btnMinimizeAll.Click += btnMinimizeAll_Click;
        // === Form1.Designer.cs | PART 1 OF 5: END ===
        // === Form1.Designer.cs | PART 2 OF 5: START ===
        //
        // btnCloseAll
        //
        btnCloseAll.Location = new Point(16, 134);
        btnCloseAll.Name = "btnCloseAll";
        btnCloseAll.Size = new Size(262, 34);
        btnCloseAll.TabIndex = 4;
        btnCloseAll.Text = "Close All Roblox";
        btnCloseAll.UseVisualStyleBackColor = true;
        btnCloseAll.Click += btnCloseAll_Click;
        //
        // btnCloseAllAlts
        //
        btnCloseAllAlts.Location = new Point(290, 134);
        btnCloseAllAlts.Name = "btnCloseAllAlts";
        btnCloseAllAlts.Size = new Size(262, 34);
        btnCloseAllAlts.TabIndex = 5;
        btnCloseAllAlts.Text = "Close All Alts";
        btnCloseAllAlts.UseVisualStyleBackColor = true;
        btnCloseAllAlts.Click += btnCloseAllAlts_Click;
        //
        // lblRollingRestart
        //
        lblRollingRestart.AutoSize = true;
        lblRollingRestart.Location = new Point(290, 30);
        lblRollingRestart.Name = "lblRollingRestart";
        lblRollingRestart.Size = new Size(160, 15);
        lblRollingRestart.TabIndex = 6;
        lblRollingRestart.Text = "Rolling Restart (hrs, 0=off):";
        //
        // nudRollingRestartHours
        //
        nudRollingRestartHours.Location = new Point(482, 26);
        nudRollingRestartHours.Maximum = new decimal(new int[] { 48, 0, 0, 0 });
        nudRollingRestartHours.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
        nudRollingRestartHours.Name = "nudRollingRestartHours";
        nudRollingRestartHours.Size = new Size(70, 23);
        nudRollingRestartHours.TabIndex = 7;
        nudRollingRestartHours.TextAlign = HorizontalAlignment.Center;
        nudRollingRestartHours.Value = new decimal(new int[] { 4, 0, 0, 0 });
        //
        // chkExcludeMainRestart
        //
        chkExcludeMainRestart.AutoSize = true;
        chkExcludeMainRestart.Checked = true;
        chkExcludeMainRestart.CheckState = CheckState.Checked;
        chkExcludeMainRestart.Location = new Point(290, 57);
        chkExcludeMainRestart.Name = "chkExcludeMainRestart";
        chkExcludeMainRestart.Size = new Size(197, 19);
        chkExcludeMainRestart.TabIndex = 8;
        chkExcludeMainRestart.Text = "Exclude Main from Auto-Restart";
        chkExcludeMainRestart.UseVisualStyleBackColor = true;
        //
        // grpMemory
        //
        grpMemory.Controls.Add(btnShrinkAlts);
        grpMemory.Controls.Add(btnTrimRam);
        grpMemory.Controls.Add(chkAutoTrim);
        grpMemory.Location = new Point(12, 474);
        grpMemory.Name = "grpMemory";
        grpMemory.Size = new Size(568, 104);
        grpMemory.TabIndex = 2;
        grpMemory.TabStop = false;
        grpMemory.Text = "Memory && Performance";
        //
        // chkAutoTrim
        //
        chkAutoTrim.AutoSize = true;
        chkAutoTrim.Location = new Point(16, 28);
        chkAutoTrim.Name = "chkAutoTrim";
        chkAutoTrim.Size = new Size(190, 19);
        chkAutoTrim.TabIndex = 0;
        chkAutoTrim.Text = "Auto-Trim RAM (Every 60s)";
        chkAutoTrim.UseVisualStyleBackColor = true;
        chkAutoTrim.CheckedChanged += chkAutoTrim_CheckedChanged;
        //
        // btnTrimRam
        //
        btnTrimRam.Location = new Point(16, 56);
        btnTrimRam.Name = "btnTrimRam";
        btnTrimRam.Size = new Size(262, 34);
        btnTrimRam.TabIndex = 1;
        btnTrimRam.Text = "Trim RAM Now";
        btnTrimRam.UseVisualStyleBackColor = true;
        btnTrimRam.Click += btnTrimRam_Click;
        //
        // btnShrinkAlts
        //
        btnShrinkAlts.Location = new Point(290, 56);
        btnShrinkAlts.Name = "btnShrinkAlts";
        btnShrinkAlts.Size = new Size(262, 34);
        btnShrinkAlts.TabIndex = 2;
        btnShrinkAlts.Text = "Shrink Alts (220x160)";
        btnShrinkAlts.UseVisualStyleBackColor = true;
        btnShrinkAlts.Click += btnShrinkAlts_Click;
        //
        // grpDashboard
        //
        grpDashboard.Controls.Add(lblFarmTelemetry);
        grpDashboard.Controls.Add(dgvDashboard);
        grpDashboard.Location = new Point(592, 12);
        grpDashboard.Name = "grpDashboard";
        grpDashboard.Size = new Size(388, 270);
        grpDashboard.TabIndex = 3;
        grpDashboard.TabStop = false;
        grpDashboard.Text = "Live Dashboard";
        //
        // lblFarmTelemetry
        //
        lblFarmTelemetry.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblFarmTelemetry.AutoEllipsis = true;
        lblFarmTelemetry.Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
        lblFarmTelemetry.Location = new Point(12, 22);
        lblFarmTelemetry.Name = "lblFarmTelemetry";
        lblFarmTelemetry.Size = new Size(364, 34);
        lblFarmTelemetry.TabIndex = 1;
        lblFarmTelemetry.Text = "Online 0/0 · RAM 0 MB · API Ready\nRestart Off · Macro Off · Kill F6 ON";
        lblFarmTelemetry.TextAlign = ContentAlignment.MiddleLeft;
        //
        // dgvDashboard
        //
        dgvDashboard.AllowUserToAddRows = false;
        dgvDashboard.AllowUserToDeleteRows = false;
        dgvDashboard.AllowUserToResizeRows = false;
        dgvDashboard.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        dgvDashboard.BackgroundColor = SystemColors.Window;
        dgvDashboard.BorderStyle = BorderStyle.FixedSingle;
        dgvDashboard.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        dgvDashboard.Columns.AddRange(new DataGridViewColumn[] { colDashAlias, colDashStatus, colDashGame, colDashUptime, colDashRam, colDisconnectReason });
        dgvDashboard.Location = new Point(12, 60);
        dgvDashboard.MultiSelect = false;
        dgvDashboard.Name = "dgvDashboard";
        dgvDashboard.ReadOnly = true;
        dgvDashboard.RowHeadersVisible = false;
        dgvDashboard.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        dgvDashboard.Size = new Size(364, 198);
        dgvDashboard.TabIndex = 0;
        //
        // colDashAlias
        //
        colDashAlias.FillWeight = 20F;
        colDashAlias.HeaderText = "Alias";
        colDashAlias.MinimumWidth = 40;
        colDashAlias.Name = "colDashAlias";
        colDashAlias.ReadOnly = true;
        colDashAlias.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colDashStatus
        //
        colDashStatus.FillWeight = 17F;
        colDashStatus.HeaderText = "Status";
        colDashStatus.MinimumWidth = 40;
        colDashStatus.Name = "colDashStatus";
        colDashStatus.ReadOnly = true;
        colDashStatus.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colDashGame
        //
        colDashGame.FillWeight = 19F;
        colDashGame.HeaderText = "Game";
        colDashGame.MinimumWidth = 40;
        colDashGame.Name = "colDashGame";
        colDashGame.ReadOnly = true;
        colDashGame.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colDashUptime
        //
        colDashUptime.FillWeight = 13F;
        colDashUptime.HeaderText = "Uptime";
        colDashUptime.MinimumWidth = 40;
        colDashUptime.Name = "colDashUptime";
        colDashUptime.ReadOnly = true;
        colDashUptime.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colDashRam
        //
        colDashRam.FillWeight = 11F;
        colDashRam.HeaderText = "RAM (MB)";
        colDashRam.MinimumWidth = 40;
        colDashRam.Name = "colDashRam";
        colDashRam.ReadOnly = true;
        colDashRam.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colDisconnectReason
        //
        colDisconnectReason.FillWeight = 20F;
        colDisconnectReason.HeaderText = "Last Note / Reason";
        colDisconnectReason.MinimumWidth = 40;
        colDisconnectReason.Name = "colDisconnectReason";
        colDisconnectReason.ReadOnly = true;
        colDisconnectReason.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // grpMacro
        //
        grpMacro.Controls.Add(btnLowPopHop);
        grpMacro.Controls.Add(nudHopMaxPlayers);
        grpMacro.Controls.Add(lblHopMax);
        grpMacro.Controls.Add(nudMacroIntervalSeconds);
        grpMacro.Controls.Add(lblMacroInterval);
        grpMacro.Controls.Add(chkEnableScheduledMacro);
        grpMacro.Controls.Add(btnBroadcastMacro);
        grpMacro.Controls.Add(nudMacroDelay);
        grpMacro.Controls.Add(lblMacroDelay);
        grpMacro.Controls.Add(chkMacroAltsOnly);
        grpMacro.Controls.Add(chkPressEnter);
        grpMacro.Controls.Add(txtMacro);
        grpMacro.Controls.Add(lblMacro);
        grpMacro.Location = new Point(592, 294);
        grpMacro.Name = "grpMacro";
        grpMacro.Size = new Size(388, 298);
        grpMacro.TabIndex = 4;
        grpMacro.TabStop = false;
        grpMacro.Text = "Multi-Box Macro";
        //
        // lblMacro
        //
        lblMacro.AutoSize = true;
        lblMacro.Location = new Point(16, 28);
        lblMacro.Name = "lblMacro";
        lblMacro.Size = new Size(200, 15);
        lblMacro.TabIndex = 0;
        lblMacro.Text = "Macro text (keys sent to each window)";
        //
        // txtMacro
        //
        txtMacro.Location = new Point(16, 48);
        txtMacro.MaxLength = 500;
        txtMacro.Name = "txtMacro";
        txtMacro.PlaceholderText = "/e dance    or    {SPACE}    or    1";
        txtMacro.Size = new Size(356, 23);
        txtMacro.TabIndex = 1;
        txtMacro.Leave += txtMacro_Leave;
        //
        // chkPressEnter
        //
        chkPressEnter.AutoSize = true;
        chkPressEnter.Location = new Point(16, 82);
        chkPressEnter.Name = "chkPressEnter";
        chkPressEnter.Size = new Size(116, 19);
        chkPressEnter.TabIndex = 2;
        chkPressEnter.Text = "Press Enter After";
        chkPressEnter.UseVisualStyleBackColor = true;
        //
        // chkMacroAltsOnly
        //
        chkMacroAltsOnly.AutoSize = true;
        chkMacroAltsOnly.Location = new Point(196, 82);
        chkMacroAltsOnly.Name = "chkMacroAltsOnly";
        chkMacroAltsOnly.Size = new Size(176, 19);
        chkMacroAltsOnly.TabIndex = 3;
        chkMacroAltsOnly.Text = "Alts only (skip Main account)";
        chkMacroAltsOnly.UseVisualStyleBackColor = true;
        //
        // lblMacroDelay
        //
        lblMacroDelay.AutoSize = true;
        lblMacroDelay.Location = new Point(16, 116);
        lblMacroDelay.Name = "lblMacroDelay";
        lblMacroDelay.Size = new Size(142, 15);
        lblMacroDelay.TabIndex = 4;
        lblMacroDelay.Text = "Delay between keys (ms):";
        //
        // nudMacroDelay
        //
        nudMacroDelay.Increment = new decimal(new int[] { 10, 0, 0, 0 });
        nudMacroDelay.Location = new Point(196, 112);
        nudMacroDelay.Maximum = new decimal(new int[] { 5000, 0, 0, 0 });
        nudMacroDelay.Name = "nudMacroDelay";
        nudMacroDelay.Size = new Size(80, 23);
        nudMacroDelay.TabIndex = 5;
        nudMacroDelay.TextAlign = HorizontalAlignment.Center;
        nudMacroDelay.Value = new decimal(new int[] { 50, 0, 0, 0 });
        //
        // btnBroadcastMacro
        //
        btnBroadcastMacro.Location = new Point(16, 148);
        btnBroadcastMacro.Name = "btnBroadcastMacro";
        btnBroadcastMacro.Size = new Size(356, 34);
        btnBroadcastMacro.TabIndex = 6;
        btnBroadcastMacro.Text = "Broadcast Macro Now";
        btnBroadcastMacro.UseVisualStyleBackColor = true;
        btnBroadcastMacro.Click += btnBroadcastMacro_Click;
        //
        // chkEnableScheduledMacro
        //
        chkEnableScheduledMacro.AutoSize = true;
        chkEnableScheduledMacro.Location = new Point(16, 195);
        chkEnableScheduledMacro.Name = "chkEnableScheduledMacro";
        chkEnableScheduledMacro.Size = new Size(126, 19);
        chkEnableScheduledMacro.TabIndex = 7;
        chkEnableScheduledMacro.Text = "Auto-Repeat Macro";
        chkEnableScheduledMacro.UseVisualStyleBackColor = true;
        //
        // lblMacroInterval
        //
        lblMacroInterval.AutoSize = true;
        lblMacroInterval.Location = new Point(176, 196);
        lblMacroInterval.Name = "lblMacroInterval";
        lblMacroInterval.Size = new Size(110, 15);
        lblMacroInterval.TabIndex = 8;
        lblMacroInterval.Text = "Repeat Every (sec):";
        //
        // nudMacroIntervalSeconds
        //
        nudMacroIntervalSeconds.Increment = new decimal(new int[] { 5, 0, 0, 0 });
        nudMacroIntervalSeconds.Location = new Point(296, 192);
        nudMacroIntervalSeconds.Maximum = new decimal(new int[] { 3600, 0, 0, 0 });
        nudMacroIntervalSeconds.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
        nudMacroIntervalSeconds.Name = "nudMacroIntervalSeconds";
        nudMacroIntervalSeconds.Size = new Size(76, 23);
        nudMacroIntervalSeconds.TabIndex = 9;
        nudMacroIntervalSeconds.TextAlign = HorizontalAlignment.Center;
        nudMacroIntervalSeconds.Value = new decimal(new int[] { 0, 0, 0, 0 });
        //
        // lblHopMax
        //
        lblHopMax.AutoSize = true;
        lblHopMax.Location = new Point(16, 230);
        lblHopMax.Name = "lblHopMax";
        lblHopMax.Size = new Size(176, 15);
        lblHopMax.TabIndex = 10;
        lblHopMax.Text = "Auto-Hop: max players in server:";
        //
        // nudHopMaxPlayers
        //
        nudHopMaxPlayers.Location = new Point(226, 226);
        nudHopMaxPlayers.Maximum = new decimal(new int[] { 100, 0, 0, 0 });
        nudHopMaxPlayers.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
        nudHopMaxPlayers.Name = "nudHopMaxPlayers";
        nudHopMaxPlayers.Size = new Size(70, 23);
        nudHopMaxPlayers.TabIndex = 11;
        nudHopMaxPlayers.TextAlign = HorizontalAlignment.Center;
        nudHopMaxPlayers.Value = new decimal(new int[] { 5, 0, 0, 0 });
        //
        // btnLowPopHop
        //
        btnLowPopHop.Location = new Point(16, 256);
        btnLowPopHop.Name = "btnLowPopHop";
        btnLowPopHop.Size = new Size(356, 34);
        btnLowPopHop.TabIndex = 12;
        btnLowPopHop.Text = "Lowest-Pop Auto-Hop";
        btnLowPopHop.UseVisualStyleBackColor = true;
        btnLowPopHop.Click += btnLowPopHop_Click;
        //
        // tabAccounts
        //
        tabAccounts.Controls.Add(grpBackup);
        tabAccounts.Controls.Add(btnCheckCookies);
        tabAccounts.Controls.Add(grpEditor);
        tabAccounts.Controls.Add(grpSaved);
        tabAccounts.Location = new Point(4, 30);
        tabAccounts.Name = "tabAccounts";
        tabAccounts.Padding = new Padding(12);
        tabAccounts.Size = new Size(992, 636);
        tabAccounts.TabIndex = 1;
        tabAccounts.Text = "Accounts";
        tabAccounts.UseVisualStyleBackColor = true;
        //
        // grpSaved
        //
        grpSaved.Controls.Add(btnMoveDown);
        grpSaved.Controls.Add(btnMoveUp);
        grpSaved.Controls.Add(btnDelete);
        grpSaved.Controls.Add(btnEdit);
        grpSaved.Controls.Add(btnSetMain);
        grpSaved.Controls.Add(lstAccounts);
        grpSaved.Location = new Point(12, 12);
        grpSaved.Name = "grpSaved";
        grpSaved.Size = new Size(280, 450);
        grpSaved.TabIndex = 0;
        grpSaved.TabStop = false;
        grpSaved.Text = "Saved Accounts";
        //
        // lstAccounts
        //
        lstAccounts.DrawMode = DrawMode.OwnerDrawFixed;
        lstAccounts.FormattingEnabled = true;
        lstAccounts.IntegralHeight = false;
        lstAccounts.ItemHeight = 22;
        lstAccounts.Location = new Point(12, 24);
        lstAccounts.Name = "lstAccounts";
        lstAccounts.Size = new Size(216, 340);
        lstAccounts.TabIndex = 0;
        lstAccounts.DrawItem += lstAccounts_DrawItem;
        lstAccounts.SelectedIndexChanged += lstAccounts_SelectedIndexChanged;
        //
        // btnMoveUp
        //
        btnMoveUp.Location = new Point(236, 24);
        btnMoveUp.Name = "btnMoveUp";
        btnMoveUp.Size = new Size(32, 32);
        btnMoveUp.TabIndex = 1;
        btnMoveUp.Text = "↑";
        btnMoveUp.UseVisualStyleBackColor = true;
        btnMoveUp.Click += btnMoveUp_Click;
        //
        // btnMoveDown
        //
        btnMoveDown.Location = new Point(236, 62);
        btnMoveDown.Name = "btnMoveDown";
        btnMoveDown.Size = new Size(32, 32);
        btnMoveDown.TabIndex = 2;
        btnMoveDown.Text = "↓";
        btnMoveDown.UseVisualStyleBackColor = true;
        btnMoveDown.Click += btnMoveDown_Click;
        //
        // btnSetMain
        //
        btnSetMain.Location = new Point(12, 372);
        btnSetMain.Name = "btnSetMain";
        btnSetMain.Size = new Size(256, 30);
        btnSetMain.TabIndex = 3;
        btnSetMain.Text = "Set as Main Account";
        btnSetMain.UseVisualStyleBackColor = true;
        btnSetMain.Click += btnSetMain_Click;
        //
        // btnEdit
        //
        btnEdit.Location = new Point(12, 408);
        btnEdit.Name = "btnEdit";
        btnEdit.Size = new Size(124, 30);
        btnEdit.TabIndex = 4;
        btnEdit.Text = "Edit Selected";
        btnEdit.UseVisualStyleBackColor = true;
        btnEdit.Click += btnEdit_Click;
        //
        // btnDelete
        //
        btnDelete.Location = new Point(144, 408);
        btnDelete.Name = "btnDelete";
        btnDelete.Size = new Size(124, 30);
        btnDelete.TabIndex = 5;
        btnDelete.Text = "Delete Selected";
        btnDelete.UseVisualStyleBackColor = true;
        btnDelete.Click += btnDelete_Click;
        //
        // grpEditor
        //
        grpEditor.Controls.Add(txtCustomMacro);
        grpEditor.Controls.Add(lblCustomMacro);
        grpEditor.Controls.Add(btnCancelEdit);
        grpEditor.Controls.Add(btnSave);
        grpEditor.Controls.Add(lblEditHint);
        grpEditor.Controls.Add(txtCustomPrivateLink);
        grpEditor.Controls.Add(lblCustomPrivateLink);
        grpEditor.Controls.Add(txtCustomPlaceId);
        grpEditor.Controls.Add(lblCustomPlaceId);
        grpEditor.Controls.Add(txtGroupTag);
        grpEditor.Controls.Add(lblGroupTag);
        grpEditor.Controls.Add(txtToken);
        grpEditor.Controls.Add(chkShowCookie);
        grpEditor.Controls.Add(lblToken);
        grpEditor.Controls.Add(txtAlias);
        grpEditor.Controls.Add(lblAlias);
        grpEditor.Location = new Point(304, 12);
        grpEditor.Name = "grpEditor";
        grpEditor.Size = new Size(276, 442);
        grpEditor.TabIndex = 1;
        grpEditor.TabStop = false;
        grpEditor.Text = "Add / Edit Account";
        //
        // lblAlias
        //
        lblAlias.AutoSize = true;
        lblAlias.Location = new Point(16, 28);
        lblAlias.Name = "lblAlias";
        lblAlias.Size = new Size(34, 15);
        lblAlias.TabIndex = 0;
        lblAlias.Text = "Alias";
        //
        // txtAlias
        //
        txtAlias.Location = new Point(16, 48);
        txtAlias.Name = "txtAlias";
        txtAlias.Size = new Size(244, 23);
        txtAlias.TabIndex = 1;
        //
        // lblToken
        //
        lblToken.AutoSize = true;
        lblToken.Location = new Point(16, 82);
        lblToken.Name = "lblToken";
        lblToken.Size = new Size(88, 15);
        lblToken.TabIndex = 2;
        lblToken.Text = ".ROBLOSECURITY";
        //
        // chkShowCookie
        //
        chkShowCookie.AutoSize = true;
        chkShowCookie.Location = new Point(164, 80);
        chkShowCookie.Name = "chkShowCookie";
        chkShowCookie.Size = new Size(96, 19);
        chkShowCookie.TabIndex = 3;
        chkShowCookie.Text = "Show Cookie";
        chkShowCookie.UseVisualStyleBackColor = true;
        chkShowCookie.CheckedChanged += chkShowCookie_CheckedChanged;
        //
        // txtToken
        //
        txtToken.Location = new Point(16, 102);
        txtToken.Name = "txtToken";
        txtToken.PlaceholderText = ".ROBLOSECURITY cookie";
        txtToken.Size = new Size(244, 23);
        txtToken.TabIndex = 4;
        txtToken.UseSystemPasswordChar = true;
        //
        // lblGroupTag
        //
        lblGroupTag.AutoSize = true;
        lblGroupTag.Location = new Point(16, 136);
        lblGroupTag.Name = "lblGroupTag";
        lblGroupTag.Size = new Size(120, 15);
        lblGroupTag.TabIndex = 5;
        lblGroupTag.Text = "Group Tag (optional)";
        //
        // txtGroupTag
        //
        txtGroupTag.Location = new Point(16, 156);
        txtGroupTag.Name = "txtGroupTag";
        txtGroupTag.PlaceholderText = "For example: Farm A";
        txtGroupTag.Size = new Size(244, 23);
        txtGroupTag.TabIndex = 6;
        //
        // lblCustomPlaceId
        //
        lblCustomPlaceId.AutoSize = true;
        lblCustomPlaceId.Location = new Point(16, 190);
        lblCustomPlaceId.Name = "lblCustomPlaceId";
        lblCustomPlaceId.Size = new Size(160, 15);
        lblCustomPlaceId.TabIndex = 7;
        lblCustomPlaceId.Text = "Custom Place ID (optional)";
        //
        // txtCustomPlaceId
        //
        txtCustomPlaceId.Location = new Point(16, 210);
        txtCustomPlaceId.Name = "txtCustomPlaceId";
        txtCustomPlaceId.PlaceholderText = "Blank = use the Launcher's PlaceId";
        txtCustomPlaceId.Size = new Size(244, 23);
        txtCustomPlaceId.TabIndex = 8;
        //
        // lblCustomPrivateLink
        //
        lblCustomPrivateLink.AutoSize = true;
        lblCustomPrivateLink.Location = new Point(16, 244);
        lblCustomPrivateLink.Name = "lblCustomPrivateLink";
        lblCustomPrivateLink.Size = new Size(190, 15);
        lblCustomPrivateLink.TabIndex = 9;
        lblCustomPrivateLink.Text = "Custom Private Link (optional)";
        //
        // txtCustomPrivateLink
        //
        txtCustomPrivateLink.Location = new Point(16, 264);
        txtCustomPrivateLink.Name = "txtCustomPrivateLink";
        txtCustomPrivateLink.PlaceholderText = "Blank = use the Launcher's target";
        txtCustomPrivateLink.Size = new Size(244, 23);
        txtCustomPrivateLink.TabIndex = 10;
        //
        // lblCustomMacro
        //
        lblCustomMacro.AutoSize = true;
        lblCustomMacro.Location = new Point(16, 298);
        lblCustomMacro.Name = "lblCustomMacro";
        lblCustomMacro.Size = new Size(140, 15);
        lblCustomMacro.TabIndex = 14;
        lblCustomMacro.Text = "Custom Macro (optional):";
        // === Form1.Designer.cs | PART 2 OF 5: END ===
        // === Form1.Designer.cs | PART 3 OF 5: START ===
        //
        // txtCustomMacro
        //
        txtCustomMacro.Location = new Point(16, 318);
        txtCustomMacro.MaxLength = 500;
        txtCustomMacro.Name = "txtCustomMacro";
        txtCustomMacro.PlaceholderText = "Blank = use the shared macro text";
        txtCustomMacro.Size = new Size(244, 23);
        txtCustomMacro.TabIndex = 15;
        //
        // lblEditHint
        //
        lblEditHint.Location = new Point(16, 352);
        lblEditHint.Name = "lblEditHint";
        lblEditHint.Size = new Size(244, 36);
        lblEditHint.TabIndex = 11;
        lblEditHint.Text = "Add a new account, or select one in the list and click Edit Selected.";
        //
        // btnSave
        //
        btnSave.Location = new Point(16, 396);
        btnSave.Name = "btnSave";
        btnSave.Size = new Size(118, 32);
        btnSave.TabIndex = 12;
        btnSave.Text = "Save Account";
        btnSave.UseVisualStyleBackColor = true;
        btnSave.Click += btnSave_Click;
        //
        // btnCancelEdit
        //
        btnCancelEdit.Enabled = false;
        btnCancelEdit.Location = new Point(142, 396);
        btnCancelEdit.Name = "btnCancelEdit";
        btnCancelEdit.Size = new Size(118, 32);
        btnCancelEdit.TabIndex = 13;
        btnCancelEdit.Text = "Cancel Edit";
        btnCancelEdit.UseVisualStyleBackColor = true;
        btnCancelEdit.Click += btnCancelEdit_Click;
        //
        // btnCheckCookies
        //
        btnCheckCookies.Location = new Point(592, 12);
        btnCheckCookies.Name = "btnCheckCookies";
        btnCheckCookies.Size = new Size(276, 36);
        btnCheckCookies.TabIndex = 2;
        btnCheckCookies.Text = "Check Cookie Health";
        btnCheckCookies.UseVisualStyleBackColor = true;
        btnCheckCookies.Click += btnCheckCookies_Click;
        //
        // grpBackup
        //
        grpBackup.Controls.Add(lblBackupHint);
        grpBackup.Controls.Add(btnImportBackup);
        grpBackup.Controls.Add(btnExportBackup);
        grpBackup.Location = new Point(592, 60);
        grpBackup.Name = "grpBackup";
        grpBackup.Size = new Size(276, 108);
        grpBackup.TabIndex = 3;
        grpBackup.TabStop = false;
        grpBackup.Text = "Encrypted Backup";
        //
        // btnExportBackup
        //
        btnExportBackup.Location = new Point(16, 28);
        btnExportBackup.Name = "btnExportBackup";
        btnExportBackup.Size = new Size(118, 32);
        btnExportBackup.TabIndex = 0;
        btnExportBackup.Text = "Export Backup";
        btnExportBackup.UseVisualStyleBackColor = true;
        btnExportBackup.Click += btnExportBackup_Click;
        //
        // btnImportBackup
        //
        btnImportBackup.Location = new Point(142, 28);
        btnImportBackup.Name = "btnImportBackup";
        btnImportBackup.Size = new Size(118, 32);
        btnImportBackup.TabIndex = 1;
        btnImportBackup.Text = "Import Backup";
        btnImportBackup.UseVisualStyleBackColor = true;
        btnImportBackup.Click += btnImportBackup_Click;
        //
        // lblBackupHint
        //
        lblBackupHint.Location = new Point(16, 68);
        lblBackupHint.Name = "lblBackupHint";
        lblBackupHint.Size = new Size(244, 32);
        lblBackupHint.TabIndex = 2;
        lblBackupHint.Text = "Password-protected AES .enc file. Works on any PC with the backup password.";
        //
        // tabSettings
        //
        tabSettings.Controls.Add(lblStealthSummary);
        tabSettings.Controls.Add(grpMaintenance);
        tabSettings.Controls.Add(grpClientUpdate);
        tabSettings.Controls.Add(grpMacroHotkey);
        tabSettings.Controls.Add(grpDiscord);
        tabSettings.Controls.Add(grpLaunchSecurity);
        tabSettings.Controls.Add(grpAppearance);
        tabSettings.Controls.Add(grpKill);
        tabSettings.Controls.Add(grpPerf);
        tabSettings.Controls.Add(grpAntiAfk);
        tabSettings.Location = new Point(4, 30);
        tabSettings.Name = "tabSettings";
        tabSettings.Padding = new Padding(12);
        tabSettings.Size = new Size(992, 636);
        tabSettings.TabIndex = 2;
        tabSettings.Text = "Settings && Anti-AFK";
        tabSettings.UseVisualStyleBackColor = true;
        //
        // grpAntiAfk
        //
        grpAntiAfk.Controls.Add(lblAntiAfkStatus);
        grpAntiAfk.Controls.Add(btnTestAntiAfk);
        grpAntiAfk.Controls.Add(nudAntiAfkMinutes);
        grpAntiAfk.Controls.Add(lblAntiAfkInterval);
        grpAntiAfk.Controls.Add(chkAntiAfk);
        grpAntiAfk.Location = new Point(12, 12);
        grpAntiAfk.Name = "grpAntiAfk";
        grpAntiAfk.Size = new Size(568, 130);
        grpAntiAfk.TabIndex = 0;
        grpAntiAfk.TabStop = false;
        grpAntiAfk.Text = "Anti-AFK";
        //
        // chkAntiAfk
        //
        chkAntiAfk.AutoSize = true;
        chkAntiAfk.Location = new Point(16, 28);
        chkAntiAfk.Name = "chkAntiAfk";
        chkAntiAfk.Size = new Size(115, 19);
        chkAntiAfk.TabIndex = 0;
        chkAntiAfk.Text = "Enable Anti-AFK";
        chkAntiAfk.UseVisualStyleBackColor = true;
        chkAntiAfk.CheckedChanged += chkAntiAfk_CheckedChanged;
        //
        // lblAntiAfkInterval
        //
        lblAntiAfkInterval.AutoSize = true;
        lblAntiAfkInterval.Location = new Point(16, 64);
        lblAntiAfkInterval.Name = "lblAntiAfkInterval";
        lblAntiAfkInterval.Size = new Size(186, 15);
        lblAntiAfkInterval.TabIndex = 1;
        lblAntiAfkInterval.Text = "Max Anti-AFK (min, randomized):";
        //
        // nudAntiAfkMinutes
        //
        nudAntiAfkMinutes.Location = new Point(212, 60);
        nudAntiAfkMinutes.Maximum = new decimal(new int[] { 15, 0, 0, 0 });
        nudAntiAfkMinutes.Minimum = new decimal(new int[] { 5, 0, 0, 0 });
        nudAntiAfkMinutes.Name = "nudAntiAfkMinutes";
        nudAntiAfkMinutes.Size = new Size(70, 23);
        nudAntiAfkMinutes.TabIndex = 2;
        nudAntiAfkMinutes.TextAlign = HorizontalAlignment.Center;
        nudAntiAfkMinutes.Value = new decimal(new int[] { 15, 0, 0, 0 });
        nudAntiAfkMinutes.ValueChanged += nudAntiAfkMinutes_ValueChanged;
        //
        // btnTestAntiAfk
        //
        btnTestAntiAfk.Location = new Point(376, 56);
        btnTestAntiAfk.Name = "btnTestAntiAfk";
        btnTestAntiAfk.Size = new Size(176, 30);
        btnTestAntiAfk.TabIndex = 3;
        btnTestAntiAfk.Text = "Test Anti-AFK Now";
        btnTestAntiAfk.UseVisualStyleBackColor = true;
        btnTestAntiAfk.Click += btnTestAntiAfk_Click;
        //
        // lblAntiAfkStatus
        //
        lblAntiAfkStatus.AutoSize = true;
        lblAntiAfkStatus.Location = new Point(16, 98);
        lblAntiAfkStatus.Name = "lblAntiAfkStatus";
        lblAntiAfkStatus.Size = new Size(148, 15);
        lblAntiAfkStatus.TabIndex = 4;
        lblAntiAfkStatus.Text = "Last anti-AFK pulse: never";
        //
        // grpPerf
        //
        grpPerf.Controls.Add(btnResetPerf);
        grpPerf.Controls.Add(btnApplyPerf);
        grpPerf.Controls.Add(chkPotato);
        grpPerf.Location = new Point(12, 154);
        grpPerf.Name = "grpPerf";
        grpPerf.Size = new Size(568, 108);
        grpPerf.TabIndex = 1;
        grpPerf.TabStop = false;
        grpPerf.Text = "Performance && Graphics Optimizer";
        //
        // chkPotato
        //
        chkPotato.AutoSize = true;
        chkPotato.Location = new Point(16, 28);
        chkPotato.Name = "chkPotato";
        chkPotato.Size = new Size(160, 19);
        chkPotato.TabIndex = 0;
        chkPotato.Text = "Potato Graphics Mode (Low Textures / Quality 1 / Muted)";
        chkPotato.UseVisualStyleBackColor = true;
        //
        // btnApplyPerf
        //
        btnApplyPerf.Location = new Point(16, 60);
        btnApplyPerf.Name = "btnApplyPerf";
        btnApplyPerf.Size = new Size(260, 30);
        btnApplyPerf.TabIndex = 1;
        btnApplyPerf.Text = "Apply Performance Settings";
        btnApplyPerf.UseVisualStyleBackColor = true;
        btnApplyPerf.Click += btnApplyPerf_Click;
        //
        // btnResetPerf
        //
        btnResetPerf.Location = new Point(292, 60);
        btnResetPerf.Name = "btnResetPerf";
        btnResetPerf.Size = new Size(260, 30);
        btnResetPerf.TabIndex = 2;
        btnResetPerf.Text = "Reset to Default";
        btnResetPerf.UseVisualStyleBackColor = true;
        btnResetPerf.Click += btnResetPerf_Click;
        //
        // grpKill
        //
        grpKill.Controls.Add(lblKillInfo);
        grpKill.Controls.Add(cmbKillKey);
        grpKill.Controls.Add(lblKillKey);
        grpKill.Controls.Add(chkKillSwitch);
        grpKill.Location = new Point(12, 274);
        grpKill.Name = "grpKill";
        grpKill.Size = new Size(568, 138);
        grpKill.TabIndex = 2;
        grpKill.TabStop = false;
        grpKill.Text = "Global Kill Switch";
        //
        // chkKillSwitch
        //
        chkKillSwitch.AutoSize = true;
        chkKillSwitch.Location = new Point(16, 28);
        chkKillSwitch.Name = "chkKillSwitch";
        chkKillSwitch.Size = new Size(126, 19);
        chkKillSwitch.TabIndex = 0;
        chkKillSwitch.Text = "Enable Kill Switch";
        chkKillSwitch.UseVisualStyleBackColor = true;
        chkKillSwitch.CheckedChanged += chkKillSwitch_CheckedChanged;
        //
        // lblKillKey
        //
        lblKillKey.AutoSize = true;
        lblKillKey.Location = new Point(16, 64);
        lblKillKey.Name = "lblKillKey";
        lblKillKey.Size = new Size(79, 15);
        lblKillKey.TabIndex = 1;
        lblKillKey.Text = "Hotkey:";
        //
        // cmbKillKey
        //
        cmbKillKey.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbKillKey.FormattingEnabled = true;
        cmbKillKey.Items.AddRange(new object[] { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Pause", "End", "Delete" });
        cmbKillKey.Location = new Point(184, 60);
        cmbKillKey.Name = "cmbKillKey";
        cmbKillKey.Size = new Size(110, 23);
        cmbKillKey.SelectedIndex = 5;
        cmbKillKey.TabIndex = 2;
        cmbKillKey.SelectedIndexChanged += cmbKillKey_SelectedIndexChanged;
        //
        // lblKillInfo
        //
        lblKillInfo.Location = new Point(16, 94);
        lblKillInfo.Name = "lblKillInfo";
        lblKillInfo.Size = new Size(536, 36);
        lblKillInfo.TabIndex = 3;
        lblKillInfo.Text = "Works even while Roblox is focused. Pressing the hotkey kills every Roblox client, releases the multi-instance lock and closes this manager.";
        //
        // grpAppearance
        //
        grpAppearance.Controls.Add(chkMinimizeToTray);
        grpAppearance.Controls.Add(chkDarkMode);
        grpAppearance.Location = new Point(12, 424);
        grpAppearance.Name = "grpAppearance";
        grpAppearance.Size = new Size(568, 62);
        grpAppearance.TabIndex = 3;
        grpAppearance.TabStop = false;
        grpAppearance.Text = "Appearance && Tray";
        //
        // chkDarkMode
        //
        chkDarkMode.AutoSize = true;
        chkDarkMode.Location = new Point(16, 28);
        chkDarkMode.Name = "chkDarkMode";
        chkDarkMode.Size = new Size(88, 19);
        chkDarkMode.TabIndex = 0;
        chkDarkMode.Text = "Dark Mode";
        chkDarkMode.UseVisualStyleBackColor = true;
        chkDarkMode.CheckedChanged += chkDarkMode_CheckedChanged;
        //
        // chkMinimizeToTray
        //
        chkMinimizeToTray.AutoSize = true;
        chkMinimizeToTray.Location = new Point(200, 28);
        chkMinimizeToTray.Name = "chkMinimizeToTray";
        chkMinimizeToTray.Size = new Size(165, 19);
        chkMinimizeToTray.TabIndex = 1;
        chkMinimizeToTray.Text = "Minimize to System Tray";
        chkMinimizeToTray.UseVisualStyleBackColor = true;
        chkMinimizeToTray.CheckedChanged += chkMinimizeToTray_CheckedChanged;
        //
        // grpLaunchSecurity
        //
        grpLaunchSecurity.Controls.Add(lblPasswordStatus);
        grpLaunchSecurity.Controls.Add(btnStartupPassword);
        grpLaunchSecurity.Controls.Add(nudLaunchDelay);
        grpLaunchSecurity.Controls.Add(lblLaunchDelay);
        grpLaunchSecurity.Location = new Point(12, 498);
        grpLaunchSecurity.Name = "grpLaunchSecurity";
        grpLaunchSecurity.Size = new Size(568, 96);
        grpLaunchSecurity.TabIndex = 4;
        grpLaunchSecurity.TabStop = false;
        grpLaunchSecurity.Text = "Launch Delay && Startup Lock";
        //
        // lblLaunchDelay
        //
        lblLaunchDelay.AutoSize = true;
        lblLaunchDelay.Location = new Point(16, 28);
        lblLaunchDelay.Name = "lblLaunchDelay";
        lblLaunchDelay.Size = new Size(192, 15);
        lblLaunchDelay.TabIndex = 0;
        lblLaunchDelay.Text = "Base Launch Delay (sec, +jitter):";
        //
        // nudLaunchDelay
        //
        nudLaunchDelay.Location = new Point(260, 24);
        nudLaunchDelay.Maximum = new decimal(new int[] { 30, 0, 0, 0 });
        nudLaunchDelay.Minimum = new decimal(new int[] { 6, 0, 0, 0 });
        nudLaunchDelay.Name = "nudLaunchDelay";
        nudLaunchDelay.Size = new Size(70, 23);
        nudLaunchDelay.TabIndex = 1;
        nudLaunchDelay.TextAlign = HorizontalAlignment.Center;
        nudLaunchDelay.Value = new decimal(new int[] { 6, 0, 0, 0 });
        nudLaunchDelay.ValueChanged += nudLaunchDelay_ValueChanged;
        //
        // btnStartupPassword
        //
        btnStartupPassword.Location = new Point(16, 56);
        btnStartupPassword.Name = "btnStartupPassword";
        btnStartupPassword.Size = new Size(260, 30);
        btnStartupPassword.TabIndex = 2;
        btnStartupPassword.Text = "Set / Clear Startup Password";
        btnStartupPassword.UseVisualStyleBackColor = true;
        btnStartupPassword.Click += btnStartupPassword_Click;
        //
        // lblPasswordStatus
        //
        lblPasswordStatus.AutoSize = true;
        lblPasswordStatus.Location = new Point(292, 63);
        lblPasswordStatus.Name = "lblPasswordStatus";
        lblPasswordStatus.Size = new Size(160, 15);
        lblPasswordStatus.TabIndex = 3;
        lblPasswordStatus.Text = "Startup password: not set";
        //
        // grpDiscord
        //
        grpDiscord.Controls.Add(lblWebhookHint);
        grpDiscord.Controls.Add(btnTestWebhook);
        grpDiscord.Controls.Add(txtWebhookUrl);
        grpDiscord.Controls.Add(lblWebhookUrl);
        grpDiscord.Controls.Add(chkWebhookAlerts);
        grpDiscord.Location = new Point(592, 12);
        grpDiscord.Name = "grpDiscord";
        grpDiscord.Size = new Size(388, 192);
        grpDiscord.TabIndex = 5;
        grpDiscord.TabStop = false;
        grpDiscord.Text = "Discord Alerts";
        //
        // chkWebhookAlerts
        //
        chkWebhookAlerts.AutoSize = true;
        chkWebhookAlerts.Location = new Point(16, 28);
        chkWebhookAlerts.Name = "chkWebhookAlerts";
        chkWebhookAlerts.Size = new Size(142, 19);
        chkWebhookAlerts.TabIndex = 0;
        chkWebhookAlerts.Text = "Enable Discord Alerts";
        chkWebhookAlerts.UseVisualStyleBackColor = true;
        chkWebhookAlerts.CheckedChanged += chkWebhookAlerts_CheckedChanged;
        //
        // lblWebhookUrl
        //
        lblWebhookUrl.AutoSize = true;
        lblWebhookUrl.Location = new Point(16, 62);
        lblWebhookUrl.Name = "lblWebhookUrl";
        lblWebhookUrl.Size = new Size(121, 15);
        lblWebhookUrl.TabIndex = 1;
        lblWebhookUrl.Text = "Discord Webhook URL";
        //
        // txtWebhookUrl
        //
        txtWebhookUrl.Location = new Point(16, 82);
        txtWebhookUrl.Name = "txtWebhookUrl";
        txtWebhookUrl.PlaceholderText = "https://discord.com/api/webhooks/...";
        txtWebhookUrl.Size = new Size(356, 23);
        txtWebhookUrl.TabIndex = 2;
        txtWebhookUrl.Leave += txtWebhookUrl_Leave;
        //
        // btnTestWebhook
        //
        btnTestWebhook.Location = new Point(16, 116);
        btnTestWebhook.Name = "btnTestWebhook";
        btnTestWebhook.Size = new Size(176, 30);
        btnTestWebhook.TabIndex = 3;
        btnTestWebhook.Text = "Test Webhook";
        btnTestWebhook.UseVisualStyleBackColor = true;
        btnTestWebhook.Click += btnTestWebhook_Click;
        //
        // lblWebhookHint
        //
        lblWebhookHint.Location = new Point(16, 152);
        lblWebhookHint.Name = "lblWebhookHint";
        lblWebhookHint.Size = new Size(356, 32);
        lblWebhookHint.TabIndex = 4;
        lblWebhookHint.Text = "Sends an alert when an account disconnects or Auto-Rejoin fails to bring it back.";
        //
        // grpMacroHotkey
        //
        grpMacroHotkey.Controls.Add(lblMacroHotkeyInfo);
        grpMacroHotkey.Controls.Add(cmbMacroHotkey);
        grpMacroHotkey.Controls.Add(lblMacroHotkey);
        grpMacroHotkey.Location = new Point(592, 216);
        grpMacroHotkey.Name = "grpMacroHotkey";
        grpMacroHotkey.Size = new Size(388, 104);
        grpMacroHotkey.TabIndex = 6;
        grpMacroHotkey.TabStop = false;
        grpMacroHotkey.Text = "Macro Hotkey";
        //
        // lblMacroHotkey
        //
        lblMacroHotkey.AutoSize = true;
        lblMacroHotkey.Location = new Point(16, 32);
        lblMacroHotkey.Name = "lblMacroHotkey";
        lblMacroHotkey.Size = new Size(83, 15);
        lblMacroHotkey.TabIndex = 0;
        lblMacroHotkey.Text = "Macro hotkey:";
        //
        // cmbMacroHotkey
        //
        cmbMacroHotkey.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbMacroHotkey.FormattingEnabled = true;
        cmbMacroHotkey.Items.AddRange(new object[] { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Pause", "End", "Delete" });
        cmbMacroHotkey.Location = new Point(184, 28);
        cmbMacroHotkey.Name = "cmbMacroHotkey";
        cmbMacroHotkey.Size = new Size(110, 23);
        cmbMacroHotkey.SelectedIndex = 6;
        cmbMacroHotkey.TabIndex = 1;
        cmbMacroHotkey.SelectedIndexChanged += cmbMacroHotkey_SelectedIndexChanged;
        //
        // lblMacroHotkeyInfo
        //
        lblMacroHotkeyInfo.Location = new Point(16, 62);
        lblMacroHotkeyInfo.Name = "lblMacroHotkeyInfo";
        lblMacroHotkeyInfo.Size = new Size(356, 34);
        lblMacroHotkeyInfo.TabIndex = 2;
        lblMacroHotkeyInfo.Text = "Sends the saved macro to every Roblox window from anywhere. Must be a different key from the kill switch.";
        //
        // grpClientUpdate
        //
        grpClientUpdate.Controls.Add(lblAutoUpdateHint);
        grpClientUpdate.Controls.Add(chkAutoUpdateClient);
        grpClientUpdate.Location = new Point(592, 332);
        grpClientUpdate.Name = "grpClientUpdate";
        grpClientUpdate.Size = new Size(388, 84);
        grpClientUpdate.TabIndex = 7;
        grpClientUpdate.TabStop = false;
        grpClientUpdate.Text = "Roblox Client Updates";
        //
        // chkAutoUpdateClient
        //
        chkAutoUpdateClient.AutoSize = true;
        chkAutoUpdateClient.Checked = true;
        chkAutoUpdateClient.CheckState = CheckState.Checked;
        chkAutoUpdateClient.Location = new Point(16, 28);
        chkAutoUpdateClient.Name = "chkAutoUpdateClient";
        chkAutoUpdateClient.Size = new Size(250, 19);
        chkAutoUpdateClient.TabIndex = 0;
        chkAutoUpdateClient.Text = "Auto-Update Client on Version Mismatch";
        chkAutoUpdateClient.UseVisualStyleBackColor = true;
        //
        // lblAutoUpdateHint
        //
        lblAutoUpdateHint.Location = new Point(16, 48);
        lblAutoUpdateHint.Name = "lblAutoUpdateHint";
        lblAutoUpdateHint.Size = new Size(356, 32);
        lblAutoUpdateHint.TabIndex = 1;
        lblAutoUpdateHint.Text = "When a client is kicked for an outdated version, Roblox is updated once before Auto-Rejoin tries again.";
        //
        // grpMaintenance
        //
        grpMaintenance.Controls.Add(chkAutoDailyBackup);
        grpMaintenance.Controls.Add(chkAutoPruneLogs);
        grpMaintenance.Controls.Add(chkEnableCoffeeBreaks);
        grpMaintenance.Controls.Add(nudScheduleStopHour);
        grpMaintenance.Controls.Add(nudScheduleStartHour);
        grpMaintenance.Controls.Add(chkEnableSessionSchedule);
        grpMaintenance.Controls.Add(nudDiscordHeartbeatHours);
        grpMaintenance.Controls.Add(lblDiscordHeartbeat);
        grpMaintenance.Controls.Add(chkEnableFollowMain);
        grpMaintenance.Location = new Point(592, 428);
        grpMaintenance.Name = "grpMaintenance";
        grpMaintenance.Size = new Size(388, 166);
        grpMaintenance.TabIndex = 8;
        grpMaintenance.TabStop = false;
        grpMaintenance.Text = "Automation && Maintenance";
        //
        // chkEnableFollowMain
        //
        chkEnableFollowMain.AutoSize = true;
        chkEnableFollowMain.Location = new Point(16, 20);
        chkEnableFollowMain.Name = "chkEnableFollowMain";
        chkEnableFollowMain.Size = new Size(196, 19);
        chkEnableFollowMain.TabIndex = 0;
        chkEnableFollowMain.Text = "Auto-Sync Alts to Follow Main";
        chkEnableFollowMain.UseVisualStyleBackColor = true;
        //
        // lblDiscordHeartbeat
        //
        lblDiscordHeartbeat.AutoSize = true;
        lblDiscordHeartbeat.Location = new Point(16, 46);
        lblDiscordHeartbeat.Name = "lblDiscordHeartbeat";
        lblDiscordHeartbeat.Size = new Size(184, 15);
        lblDiscordHeartbeat.TabIndex = 1;
        lblDiscordHeartbeat.Text = "Discord Heartbeat (hrs, 0=off):";
        //
        // nudDiscordHeartbeatHours
        //
        nudDiscordHeartbeatHours.Location = new Point(260, 42);
        nudDiscordHeartbeatHours.Maximum = new decimal(new int[] { 24, 0, 0, 0 });
        nudDiscordHeartbeatHours.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
        nudDiscordHeartbeatHours.Name = "nudDiscordHeartbeatHours";
        nudDiscordHeartbeatHours.Size = new Size(70, 23);
        nudDiscordHeartbeatHours.TabIndex = 2;
        nudDiscordHeartbeatHours.TextAlign = HorizontalAlignment.Center;
        nudDiscordHeartbeatHours.Value = new decimal(new int[] { 0, 0, 0, 0 });
        // === Form1.Designer.cs | PART 3 OF 5: END ===
        // === Form1.Designer.cs | PART 4 OF 5: START ===
        //
        // chkEnableSessionSchedule
        //
        // v2.6: Randomized daily active hours. The two boxes to its right are the local start and
        // stop hours (0 to 23); each account adds its own 0 to 35 minute daily offset to both.
        chkEnableSessionSchedule.AutoSize = true;
        chkEnableSessionSchedule.Location = new Point(16, 70);
        chkEnableSessionSchedule.Name = "chkEnableSessionSchedule";
        chkEnableSessionSchedule.Size = new Size(205, 19);
        chkEnableSessionSchedule.TabIndex = 3;
        chkEnableSessionSchedule.Text = "Daily Schedule (Start/Stop Hr):";
        chkEnableSessionSchedule.UseVisualStyleBackColor = true;
        //
        // nudScheduleStartHour
        //
        nudScheduleStartHour.Location = new Point(232, 68);
        nudScheduleStartHour.Maximum = new decimal(new int[] { 23, 0, 0, 0 });
        nudScheduleStartHour.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
        nudScheduleStartHour.Name = "nudScheduleStartHour";
        nudScheduleStartHour.Size = new Size(45, 23);
        nudScheduleStartHour.TabIndex = 4;
        nudScheduleStartHour.TextAlign = HorizontalAlignment.Center;
        nudScheduleStartHour.Value = new decimal(new int[] { 8, 0, 0, 0 });
        //
        // nudScheduleStopHour
        //
        nudScheduleStopHour.Location = new Point(285, 68);
        nudScheduleStopHour.Maximum = new decimal(new int[] { 23, 0, 0, 0 });
        nudScheduleStopHour.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
        nudScheduleStopHour.Name = "nudScheduleStopHour";
        nudScheduleStopHour.Size = new Size(45, 23);
        nudScheduleStopHour.TabIndex = 5;
        nudScheduleStopHour.TextAlign = HorizontalAlignment.Center;
        nudScheduleStopHour.Value = new decimal(new int[] { 23, 0, 0, 0 });
        //
        // chkEnableCoffeeBreaks
        //
        // v2.6: Lets one non-Main alt at a time take a 15 to 30 minute offline break.
        chkEnableCoffeeBreaks.AutoSize = true;
        chkEnableCoffeeBreaks.Location = new Point(16, 94);
        chkEnableCoffeeBreaks.Name = "chkEnableCoffeeBreaks";
        chkEnableCoffeeBreaks.Size = new Size(230, 19);
        chkEnableCoffeeBreaks.TabIndex = 6;
        chkEnableCoffeeBreaks.Text = "Random Alt Coffee Breaks (15–30m)";
        chkEnableCoffeeBreaks.UseVisualStyleBackColor = true;
        //
        // chkAutoPruneLogs
        //
        chkAutoPruneLogs.AutoSize = true;
        chkAutoPruneLogs.Checked = true;
        chkAutoPruneLogs.CheckState = CheckState.Checked;
        chkAutoPruneLogs.Location = new Point(16, 118);
        chkAutoPruneLogs.Name = "chkAutoPruneLogs";
        chkAutoPruneLogs.Size = new Size(196, 19);
        chkAutoPruneLogs.TabIndex = 7;
        chkAutoPruneLogs.Text = "Auto-Prune Roblox Logs (>48h)";
        chkAutoPruneLogs.UseVisualStyleBackColor = true;
        //
        // chkAutoDailyBackup
        //
        chkAutoDailyBackup.AutoSize = true;
        chkAutoDailyBackup.Checked = true;
        chkAutoDailyBackup.CheckState = CheckState.Checked;
        chkAutoDailyBackup.Location = new Point(16, 142);
        chkAutoDailyBackup.Name = "chkAutoDailyBackup";
        chkAutoDailyBackup.Size = new Size(204, 19);
        chkAutoDailyBackup.TabIndex = 8;
        chkAutoDailyBackup.Text = "Daily Encrypted Backup (Keep 5)";
        chkAutoDailyBackup.UseVisualStyleBackColor = true;
        //
        // lblStealthSummary
        //
        lblStealthSummary.AutoEllipsis = true;
        lblStealthSummary.Location = new Point(12, 604);
        lblStealthSummary.Name = "lblStealthSummary";
        lblStealthSummary.Size = new Size(968, 22);
        lblStealthSummary.TabIndex = 9;
        lblStealthSummary.Text = "Active Stealth (v2.6): Persistent Tracker IDs • Varied Viewport/XML • Weighted Anti-AFK • 2.5–4.5s Web Gate • Cookie Quarantine • Windowed Boot";
        lblStealthSummary.TextAlign = ContentAlignment.MiddleLeft;
        //
        // tabGames
        //
        tabGames.Controls.Add(grpPlayers);
        tabGames.Controls.Add(grpGameEditor);
        tabGames.Controls.Add(grpGames);
        tabGames.Location = new Point(4, 30);
        tabGames.Name = "tabGames";
        tabGames.Padding = new Padding(12);
        tabGames.Size = new Size(992, 636);
        tabGames.TabIndex = 3;
        tabGames.Text = "Saved Games";
        tabGames.UseVisualStyleBackColor = true;
        //
        // grpGames
        //
        grpGames.Controls.Add(btnDeleteGame);
        grpGames.Controls.Add(btnEditGame);
        grpGames.Controls.Add(btnUseGame);
        grpGames.Controls.Add(lstGames);
        grpGames.Location = new Point(12, 12);
        grpGames.Name = "grpGames";
        grpGames.Size = new Size(280, 450);
        grpGames.TabIndex = 0;
        grpGames.TabStop = false;
        grpGames.Text = "Saved Games";
        //
        // lstGames
        //
        lstGames.FormattingEnabled = true;
        lstGames.IntegralHeight = false;
        lstGames.ItemHeight = 15;
        lstGames.Location = new Point(12, 24);
        lstGames.Name = "lstGames";
        lstGames.Size = new Size(256, 340);
        lstGames.TabIndex = 0;
        lstGames.SelectedIndexChanged += lstGames_SelectedIndexChanged;
        lstGames.DoubleClick += btnUseGame_Click;
        //
        // btnUseGame
        //
        btnUseGame.Location = new Point(12, 372);
        btnUseGame.Name = "btnUseGame";
        btnUseGame.Size = new Size(256, 30);
        btnUseGame.TabIndex = 1;
        btnUseGame.Text = "Use Selected Game";
        btnUseGame.UseVisualStyleBackColor = true;
        btnUseGame.Click += btnUseGame_Click;
        //
        // btnEditGame
        //
        btnEditGame.Location = new Point(12, 408);
        btnEditGame.Name = "btnEditGame";
        btnEditGame.Size = new Size(124, 30);
        btnEditGame.TabIndex = 2;
        btnEditGame.Text = "Edit Selected";
        btnEditGame.UseVisualStyleBackColor = true;
        btnEditGame.Click += btnEditGame_Click;
        //
        // btnDeleteGame
        //
        btnDeleteGame.Location = new Point(144, 408);
        btnDeleteGame.Name = "btnDeleteGame";
        btnDeleteGame.Size = new Size(124, 30);
        btnDeleteGame.TabIndex = 3;
        btnDeleteGame.Text = "Delete Selected";
        btnDeleteGame.UseVisualStyleBackColor = true;
        btnDeleteGame.Click += btnDeleteGame_Click;
        //
        // grpGameEditor
        //
        grpGameEditor.Controls.Add(btnCancelGameEdit);
        grpGameEditor.Controls.Add(btnSaveGame);
        grpGameEditor.Controls.Add(lblGameHint);
        grpGameEditor.Controls.Add(txtGameLink);
        grpGameEditor.Controls.Add(lblGameLink);
        grpGameEditor.Controls.Add(txtGamePlaceId);
        grpGameEditor.Controls.Add(lblGamePlaceId);
        grpGameEditor.Controls.Add(txtGameName);
        grpGameEditor.Controls.Add(lblGameName);
        grpGameEditor.Location = new Point(304, 12);
        grpGameEditor.Name = "grpGameEditor";
        grpGameEditor.Size = new Size(276, 284);
        grpGameEditor.TabIndex = 1;
        grpGameEditor.TabStop = false;
        grpGameEditor.Text = "Add / Edit Game";
        //
        // lblGameName
        //
        lblGameName.AutoSize = true;
        lblGameName.Location = new Point(16, 28);
        lblGameName.Name = "lblGameName";
        lblGameName.Size = new Size(72, 15);
        lblGameName.TabIndex = 0;
        lblGameName.Text = "Game Name";
        //
        // txtGameName
        //
        txtGameName.Location = new Point(16, 48);
        txtGameName.Name = "txtGameName";
        txtGameName.Size = new Size(244, 23);
        txtGameName.TabIndex = 1;
        //
        // lblGamePlaceId
        //
        lblGamePlaceId.AutoSize = true;
        lblGamePlaceId.Location = new Point(16, 82);
        lblGamePlaceId.Name = "lblGamePlaceId";
        lblGamePlaceId.Size = new Size(48, 15);
        lblGamePlaceId.TabIndex = 2;
        lblGamePlaceId.Text = "PlaceId";
        //
        // txtGamePlaceId
        //
        txtGamePlaceId.Location = new Point(16, 102);
        txtGamePlaceId.Name = "txtGamePlaceId";
        txtGamePlaceId.Size = new Size(244, 23);
        txtGamePlaceId.TabIndex = 3;
        //
        // lblGameLink
        //
        lblGameLink.AutoSize = true;
        lblGameLink.Location = new Point(16, 136);
        lblGameLink.Name = "lblGameLink";
        lblGameLink.Size = new Size(190, 15);
        lblGameLink.TabIndex = 4;
        lblGameLink.Text = "Private Server Link / Code (optional)";
        //
        // txtGameLink
        //
        txtGameLink.Location = new Point(16, 156);
        txtGameLink.Name = "txtGameLink";
        txtGameLink.PlaceholderText = "Share link or raw link code";
        txtGameLink.Size = new Size(244, 23);
        txtGameLink.TabIndex = 5;
        //
        // lblGameHint
        //
        lblGameHint.Location = new Point(16, 188);
        lblGameHint.Name = "lblGameHint";
        lblGameHint.Size = new Size(244, 44);
        lblGameHint.TabIndex = 6;
        lblGameHint.Text = "Add a new game, or select one in the list and click Edit Selected.";
        //
        // btnSaveGame
        //
        btnSaveGame.Location = new Point(16, 238);
        btnSaveGame.Name = "btnSaveGame";
        btnSaveGame.Size = new Size(118, 32);
        btnSaveGame.TabIndex = 7;
        btnSaveGame.Text = "Save Game";
        btnSaveGame.UseVisualStyleBackColor = true;
        btnSaveGame.Click += btnSaveGame_Click;
        //
        // btnCancelGameEdit
        //
        btnCancelGameEdit.Enabled = false;
        btnCancelGameEdit.Location = new Point(142, 238);
        btnCancelGameEdit.Name = "btnCancelGameEdit";
        btnCancelGameEdit.Size = new Size(118, 32);
        btnCancelGameEdit.TabIndex = 8;
        btnCancelGameEdit.Text = "Cancel Edit";
        btnCancelGameEdit.UseVisualStyleBackColor = true;
        btnCancelGameEdit.Click += btnCancelGameEdit_Click;
        //
        // grpPlayers
        //
        grpPlayers.Controls.Add(btnUsePlayer);
        grpPlayers.Controls.Add(btnDeletePlayer);
        grpPlayers.Controls.Add(btnSavePlayer);
        grpPlayers.Controls.Add(txtPlayerId);
        grpPlayers.Controls.Add(lblPlayerId);
        grpPlayers.Controls.Add(txtPlayerName);
        grpPlayers.Controls.Add(lblPlayerName);
        grpPlayers.Controls.Add(lstPlayers);
        grpPlayers.Location = new Point(12, 474);
        grpPlayers.Name = "grpPlayers";
        grpPlayers.Size = new Size(568, 120);
        grpPlayers.TabIndex = 2;
        grpPlayers.TabStop = false;
        grpPlayers.Text = "Saved Players (Follow IDs)";
        //
        // lstPlayers
        //
        lstPlayers.FormattingEnabled = true;
        lstPlayers.IntegralHeight = false;
        lstPlayers.ItemHeight = 15;
        lstPlayers.Location = new Point(12, 24);
        lstPlayers.Name = "lstPlayers";
        lstPlayers.Size = new Size(240, 84);
        lstPlayers.TabIndex = 0;
        lstPlayers.SelectedIndexChanged += lstPlayers_SelectedIndexChanged;
        lstPlayers.DoubleClick += btnUsePlayer_Click;
        //
        // lblPlayerName
        //
        lblPlayerName.AutoSize = true;
        lblPlayerName.Location = new Point(270, 22);
        lblPlayerName.Name = "lblPlayerName";
        lblPlayerName.Size = new Size(74, 15);
        lblPlayerName.TabIndex = 1;
        lblPlayerName.Text = "Player Name";
        //
        // txtPlayerName
        //
        txtPlayerName.Location = new Point(270, 40);
        txtPlayerName.Name = "txtPlayerName";
        txtPlayerName.Size = new Size(142, 23);
        txtPlayerName.TabIndex = 2;
        //
        // lblPlayerId
        //
        lblPlayerId.AutoSize = true;
        lblPlayerId.Location = new Point(424, 22);
        lblPlayerId.Name = "lblPlayerId";
        lblPlayerId.Size = new Size(46, 15);
        lblPlayerId.TabIndex = 3;
        lblPlayerId.Text = "User ID";
        //
        // txtPlayerId
        //
        txtPlayerId.Location = new Point(424, 40);
        txtPlayerId.Name = "txtPlayerId";
        txtPlayerId.Size = new Size(132, 23);
        txtPlayerId.TabIndex = 4;
        //
        // btnSavePlayer
        //
        btnSavePlayer.Location = new Point(270, 76);
        btnSavePlayer.Name = "btnSavePlayer";
        btnSavePlayer.Size = new Size(90, 30);
        btnSavePlayer.TabIndex = 5;
        btnSavePlayer.Text = "Save Player";
        btnSavePlayer.UseVisualStyleBackColor = true;
        btnSavePlayer.Click += btnSavePlayer_Click;
        //
        // btnDeletePlayer
        //
        btnDeletePlayer.Location = new Point(366, 76);
        btnDeletePlayer.Name = "btnDeletePlayer";
        btnDeletePlayer.Size = new Size(90, 30);
        btnDeletePlayer.TabIndex = 6;
        btnDeletePlayer.Text = "Delete Player";
        btnDeletePlayer.UseVisualStyleBackColor = true;
        btnDeletePlayer.Click += btnDeletePlayer_Click;
        //
        // btnUsePlayer
        //
        btnUsePlayer.Location = new Point(462, 76);
        btnUsePlayer.Name = "btnUsePlayer";
        btnUsePlayer.Size = new Size(94, 30);
        btnUsePlayer.TabIndex = 7;
        btnUsePlayer.Text = "Use Selected";
        btnUsePlayer.UseVisualStyleBackColor = true;
        btnUsePlayer.Click += btnUsePlayer_Click;
        //
        // tabServers
        //
        tabServers.Controls.Add(grpServers);
        tabServers.Location = new Point(4, 30);
        tabServers.Name = "tabServers";
        tabServers.Padding = new Padding(12);
        tabServers.Size = new Size(992, 636);
        tabServers.TabIndex = 4;
        tabServers.Text = "Server Browser";
        tabServers.UseVisualStyleBackColor = true;
        //
        // grpServers
        //
        grpServers.Controls.Add(btnLaunchIntoServer);
        grpServers.Controls.Add(dgvServers);
        grpServers.Controls.Add(lblServerStatus);
        grpServers.Controls.Add(btnFetchServers);
        grpServers.Controls.Add(txtServerPlaceId);
        grpServers.Controls.Add(lblServerPlaceId);
        grpServers.Location = new Point(12, 12);
        grpServers.Name = "grpServers";
        grpServers.Size = new Size(968, 560);
        grpServers.TabIndex = 0;
        grpServers.TabStop = false;
        grpServers.Text = "Public Servers";
        //
        // lblServerPlaceId
        //
        lblServerPlaceId.AutoSize = true;
        lblServerPlaceId.Location = new Point(16, 28);
        lblServerPlaceId.Name = "lblServerPlaceId";
        lblServerPlaceId.Size = new Size(48, 15);
        lblServerPlaceId.TabIndex = 0;
        lblServerPlaceId.Text = "PlaceId";
        //
        // txtServerPlaceId
        //
        txtServerPlaceId.Location = new Point(16, 48);
        txtServerPlaceId.Name = "txtServerPlaceId";
        txtServerPlaceId.Size = new Size(200, 23);
        txtServerPlaceId.TabIndex = 1;
        //
        // btnFetchServers
        //
        btnFetchServers.Location = new Point(228, 45);
        btnFetchServers.Name = "btnFetchServers";
        btnFetchServers.Size = new Size(140, 29);
        btnFetchServers.TabIndex = 2;
        btnFetchServers.Text = "Fetch Servers";
        btnFetchServers.UseVisualStyleBackColor = true;
        btnFetchServers.Click += btnFetchServers_Click;
        //
        // lblServerStatus
        //
        lblServerStatus.AutoSize = true;
        lblServerStatus.Location = new Point(384, 52);
        lblServerStatus.Name = "lblServerStatus";
        lblServerStatus.Size = new Size(168, 15);
        lblServerStatus.TabIndex = 3;
        lblServerStatus.Text = "Enter a PlaceId and click Fetch.";
        //
        // dgvServers
        //
        dgvServers.AllowUserToAddRows = false;
        dgvServers.AllowUserToDeleteRows = false;
        dgvServers.AllowUserToResizeRows = false;
        dgvServers.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        dgvServers.BackgroundColor = SystemColors.Window;
        dgvServers.BorderStyle = BorderStyle.FixedSingle;
        dgvServers.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        dgvServers.Columns.AddRange(new DataGridViewColumn[] { colServerJobId, colServerPlayers, colServerPing, colServerFps });
        dgvServers.Location = new Point(16, 84);
        dgvServers.MultiSelect = false;
        dgvServers.Name = "dgvServers";
        dgvServers.ReadOnly = true;
        dgvServers.RowHeadersVisible = false;
        dgvServers.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        dgvServers.Size = new Size(936, 404);
        dgvServers.TabIndex = 4;
        //
        // colServerJobId
        //
        colServerJobId.FillWeight = 52F;
        colServerJobId.HeaderText = "JobId";
        colServerJobId.MinimumWidth = 80;
        colServerJobId.Name = "colServerJobId";
        colServerJobId.ReadOnly = true;
        colServerJobId.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colServerPlayers
        //
        colServerPlayers.FillWeight = 18F;
        colServerPlayers.HeaderText = "Players (Playing / Max)";
        colServerPlayers.MinimumWidth = 80;
        colServerPlayers.Name = "colServerPlayers";
        colServerPlayers.ReadOnly = true;
        colServerPlayers.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colServerPing
        //
        colServerPing.FillWeight = 15F;
        colServerPing.HeaderText = "Ping (ms)";
        colServerPing.MinimumWidth = 60;
        colServerPing.Name = "colServerPing";
        colServerPing.ReadOnly = true;
        colServerPing.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colServerFps
        //
        colServerFps.FillWeight = 15F;
        colServerFps.HeaderText = "FPS";
        colServerFps.MinimumWidth = 60;
        colServerFps.Name = "colServerFps";
        colServerFps.ReadOnly = true;
        colServerFps.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // btnLaunchIntoServer
        //
        btnLaunchIntoServer.Location = new Point(16, 502);
        btnLaunchIntoServer.Name = "btnLaunchIntoServer";
        btnLaunchIntoServer.Size = new Size(936, 40);
        btnLaunchIntoServer.TabIndex = 5;
        btnLaunchIntoServer.Text = "Launch All Into Selected Server";
        btnLaunchIntoServer.UseVisualStyleBackColor = true;
        btnLaunchIntoServer.Click += btnLaunchIntoServer_Click;
        //
        // tabCookieFetcher
        //
        // Dock order: the Fill control is added first so it takes the space the Top panel and the
        // Bottom status label leave.
        //
        tabCookieFetcher.Controls.Add(webViewCookieFetcher);
        tabCookieFetcher.Controls.Add(lblFetcherStatus);
        tabCookieFetcher.Controls.Add(pnlCookieFetcherTop);
        tabCookieFetcher.Location = new Point(4, 30);
        tabCookieFetcher.Name = "tabCookieFetcher";
        tabCookieFetcher.Padding = new Padding(12);
        tabCookieFetcher.Size = new Size(992, 636);
        tabCookieFetcher.TabIndex = 5;
        tabCookieFetcher.Text = "Cookie Fetcher";
        tabCookieFetcher.UseVisualStyleBackColor = true;
        //
        // pnlCookieFetcherTop
        //
        pnlCookieFetcherTop.Controls.Add(btnFetcherClear);
        pnlCookieFetcherTop.Controls.Add(btnFetcherGrab);
        pnlCookieFetcherTop.Controls.Add(btnFetcherStart);
        pnlCookieFetcherTop.Controls.Add(txtFetcherAlias);
        pnlCookieFetcherTop.Controls.Add(lblFetcherAlias);
        pnlCookieFetcherTop.Dock = DockStyle.Top;
        pnlCookieFetcherTop.Location = new Point(12, 12);
        pnlCookieFetcherTop.Name = "pnlCookieFetcherTop";
        pnlCookieFetcherTop.Size = new Size(968, 44);
        pnlCookieFetcherTop.TabIndex = 0;
        //
        // lblFetcherAlias
        //
        lblFetcherAlias.AutoSize = true;
        lblFetcherAlias.Location = new Point(0, 15);
        lblFetcherAlias.Name = "lblFetcherAlias";
        lblFetcherAlias.Size = new Size(143, 15);
        lblFetcherAlias.TabIndex = 0;
        lblFetcherAlias.Text = "Account Alias (optional):";
        //
        // txtFetcherAlias
        //
        txtFetcherAlias.Location = new Point(150, 11);
        txtFetcherAlias.MaxLength = 64;
        txtFetcherAlias.Name = "txtFetcherAlias";
        txtFetcherAlias.Size = new Size(150, 23);
        txtFetcherAlias.TabIndex = 1;
        //
        // btnFetcherStart
        //
        btnFetcherStart.Location = new Point(312, 8);
        btnFetcherStart.Name = "btnFetcherStart";
        btnFetcherStart.Size = new Size(135, 29);
        btnFetcherStart.TabIndex = 2;
        btnFetcherStart.Text = "Load Roblox Login";
        btnFetcherStart.UseVisualStyleBackColor = true;
        //
        // btnFetcherGrab
        //
        btnFetcherGrab.Location = new Point(455, 8);
        btnFetcherGrab.Name = "btnFetcherGrab";
        btnFetcherGrab.Size = new Size(125, 29);
        btnFetcherGrab.TabIndex = 3;
        btnFetcherGrab.Text = "Grab Cookie Now";
        btnFetcherGrab.UseVisualStyleBackColor = true;
        //
        // btnFetcherClear
        //
        btnFetcherClear.Location = new Point(588, 8);
        btnFetcherClear.Name = "btnFetcherClear";
        btnFetcherClear.Size = new Size(140, 29);
        btnFetcherClear.TabIndex = 4;
        btnFetcherClear.Text = "Clear / Reset Session";
        btnFetcherClear.UseVisualStyleBackColor = true;
        //
        // lblFetcherStatus
        //
        lblFetcherStatus.AutoEllipsis = true;
        lblFetcherStatus.Dock = DockStyle.Bottom;
        lblFetcherStatus.Location = new Point(12, 598);
        lblFetcherStatus.Name = "lblFetcherStatus";
        lblFetcherStatus.Size = new Size(968, 26);
        lblFetcherStatus.TabIndex = 2;
        lblFetcherStatus.Text = "Click 'Load Roblox Login' to sign in and automatically capture .ROBLOSECURITY.";
        lblFetcherStatus.TextAlign = ContentAlignment.MiddleLeft;
        //
        // webViewCookieFetcher
        //
        webViewCookieFetcher.AllowExternalDrop = false;
        webViewCookieFetcher.CreationProperties = null;
        webViewCookieFetcher.DefaultBackgroundColor = Color.White;
        webViewCookieFetcher.Dock = DockStyle.Fill;
        webViewCookieFetcher.Location = new Point(12, 56);
        webViewCookieFetcher.Name = "webViewCookieFetcher";
        webViewCookieFetcher.Size = new Size(968, 542);
        webViewCookieFetcher.TabIndex = 1;
        webViewCookieFetcher.ZoomFactor = 1D;
        // === Form1.Designer.cs | PART 4 OF 5: END ===
        // === Form1.Designer.cs | PART 5 OF 5: START ===
        //
        // tabAutomationStats
        //
        // v2.7: Dock order: the Fill grid is added first so it takes the space the Bottom action
        // bar and the Top group box leave.
        //
        tabAutomationStats.Controls.Add(dgvLifetimeStats);
        tabAutomationStats.Controls.Add(pnlStatsBottom);
        tabAutomationStats.Controls.Add(grpAdvancedStealth);
        tabAutomationStats.Location = new Point(4, 30);
        tabAutomationStats.Name = "tabAutomationStats";
        tabAutomationStats.Padding = new Padding(12);
        tabAutomationStats.Size = new Size(992, 636);
        tabAutomationStats.TabIndex = 6;
        tabAutomationStats.Text = "Automation && Stats";
        tabAutomationStats.UseVisualStyleBackColor = true;
        //
        // grpAdvancedStealth
        //
        grpAdvancedStealth.Controls.Add(lblMacroTokenHint);
        grpAdvancedStealth.Controls.Add(chkSpreadAcrossServers);
        grpAdvancedStealth.Controls.Add(chkSendAltsToSecondaryMonitor);
        grpAdvancedStealth.Controls.Add(chkAutoThrottleHighRam);
        grpAdvancedStealth.Dock = DockStyle.Top;
        grpAdvancedStealth.Location = new Point(12, 12);
        grpAdvancedStealth.Name = "grpAdvancedStealth";
        grpAdvancedStealth.Size = new Size(968, 128);
        grpAdvancedStealth.TabIndex = 0;
        grpAdvancedStealth.TabStop = false;
        grpAdvancedStealth.Text = "Advanced Resource, Multi-Monitor && Server Controls";
        //
        // chkAutoThrottleHighRam
        //
        chkAutoThrottleHighRam.AutoSize = true;
        chkAutoThrottleHighRam.Checked = true;
        chkAutoThrottleHighRam.CheckState = CheckState.Checked;
        chkAutoThrottleHighRam.Location = new Point(16, 24);
        chkAutoThrottleHighRam.Name = "chkAutoThrottleHighRam";
        chkAutoThrottleHighRam.Size = new Size(300, 19);
        chkAutoThrottleHighRam.TabIndex = 0;
        chkAutoThrottleHighRam.Text = "Auto-Throttle Launches When System RAM > 92%";
        chkAutoThrottleHighRam.UseVisualStyleBackColor = true;
        //
        // chkSendAltsToSecondaryMonitor
        //
        chkSendAltsToSecondaryMonitor.AutoSize = true;
        chkSendAltsToSecondaryMonitor.Location = new Point(16, 48);
        chkSendAltsToSecondaryMonitor.Name = "chkSendAltsToSecondaryMonitor";
        chkSendAltsToSecondaryMonitor.Size = new Size(336, 19);
        chkSendAltsToSecondaryMonitor.TabIndex = 1;
        chkSendAltsToSecondaryMonitor.Text = "Send Shrunk / Tiled Alts to Secondary Monitor (Screen 2)";
        chkSendAltsToSecondaryMonitor.UseVisualStyleBackColor = true;
        //
        // chkSpreadAcrossServers
        //
        chkSpreadAcrossServers.AutoSize = true;
        chkSpreadAcrossServers.Location = new Point(16, 72);
        chkSpreadAcrossServers.Name = "chkSpreadAcrossServers";
        chkSpreadAcrossServers.Size = new Size(322, 19);
        chkSpreadAcrossServers.TabIndex = 2;
        chkSpreadAcrossServers.Text = "Spread Batch Launches Across Different Public Servers";
        chkSpreadAcrossServers.UseVisualStyleBackColor = true;
        //
        // lblMacroTokenHint
        //
        lblMacroTokenHint.AutoEllipsis = true;
        lblMacroTokenHint.Location = new Point(16, 98);
        lblMacroTokenHint.Name = "lblMacroTokenHint";
        lblMacroTokenHint.Size = new Size(936, 20);
        lblMacroTokenHint.TabIndex = 3;
        lblMacroTokenHint.Text = "Macro Tokens: {KEY:E}  {HOLD:E:2000}  {CLICK}  {SPACE}  {ENTER}  {TAB}  {ESC}  {WAIT:500}";
        lblMacroTokenHint.TextAlign = ContentAlignment.MiddleLeft;
        //
        // pnlStatsBottom
        //
        pnlStatsBottom.Controls.Add(lblStatsSummary);
        pnlStatsBottom.Controls.Add(btnResetLifetimeStats);
        pnlStatsBottom.Dock = DockStyle.Bottom;
        pnlStatsBottom.Location = new Point(12, 584);
        pnlStatsBottom.Name = "pnlStatsBottom";
        pnlStatsBottom.Size = new Size(968, 40);
        pnlStatsBottom.TabIndex = 2;
        //
        // btnResetLifetimeStats
        //
        btnResetLifetimeStats.Location = new Point(0, 6);
        btnResetLifetimeStats.Name = "btnResetLifetimeStats";
        btnResetLifetimeStats.Size = new Size(150, 29);
        btnResetLifetimeStats.TabIndex = 0;
        btnResetLifetimeStats.Text = "Reset Lifetime Stats";
        btnResetLifetimeStats.UseVisualStyleBackColor = true;
        //
        // lblStatsSummary
        //
        lblStatsSummary.AutoEllipsis = true;
        lblStatsSummary.Location = new Point(162, 6);
        lblStatsSummary.Name = "lblStatsSummary";
        lblStatsSummary.Size = new Size(806, 29);
        lblStatsSummary.TabIndex = 1;
        lblStatsSummary.Text = "Total Farmed Across All Accounts: 0h 0m";
        lblStatsSummary.TextAlign = ContentAlignment.MiddleLeft;
        //
        // dgvLifetimeStats
        //
        dgvLifetimeStats.AllowUserToAddRows = false;
        dgvLifetimeStats.AllowUserToDeleteRows = false;
        dgvLifetimeStats.AllowUserToResizeRows = false;
        dgvLifetimeStats.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        dgvLifetimeStats.BackgroundColor = SystemColors.Window;
        dgvLifetimeStats.BorderStyle = BorderStyle.FixedSingle;
        dgvLifetimeStats.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        dgvLifetimeStats.Columns.AddRange(new DataGridViewColumn[] { colStatAlias, colStatFarmedTime, colStatSessions, colStatDisconnects, colStatLastError });
        dgvLifetimeStats.Dock = DockStyle.Fill;
        dgvLifetimeStats.Location = new Point(12, 140);
        dgvLifetimeStats.MultiSelect = false;
        dgvLifetimeStats.Name = "dgvLifetimeStats";
        dgvLifetimeStats.ReadOnly = true;
        dgvLifetimeStats.RowHeadersVisible = false;
        dgvLifetimeStats.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        dgvLifetimeStats.Size = new Size(968, 444);
        dgvLifetimeStats.TabIndex = 1;
        //
        // colStatAlias
        //
        colStatAlias.FillWeight = 18F;
        colStatAlias.HeaderText = "Account";
        colStatAlias.MinimumWidth = 60;
        colStatAlias.Name = "colStatAlias";
        colStatAlias.ReadOnly = true;
        colStatAlias.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colStatFarmedTime
        //
        colStatFarmedTime.FillWeight = 16F;
        colStatFarmedTime.HeaderText = "Total Farmed Time";
        colStatFarmedTime.MinimumWidth = 60;
        colStatFarmedTime.Name = "colStatFarmedTime";
        colStatFarmedTime.ReadOnly = true;
        colStatFarmedTime.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colStatSessions
        //
        colStatSessions.FillWeight = 10F;
        colStatSessions.HeaderText = "Sessions";
        colStatSessions.MinimumWidth = 50;
        colStatSessions.Name = "colStatSessions";
        colStatSessions.ReadOnly = true;
        colStatSessions.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colStatDisconnects
        //
        colStatDisconnects.FillWeight = 11F;
        colStatDisconnects.HeaderText = "Disconnects";
        colStatDisconnects.MinimumWidth = 50;
        colStatDisconnects.Name = "colStatDisconnects";
        colStatDisconnects.ReadOnly = true;
        colStatDisconnects.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // colStatLastError
        //
        colStatLastError.FillWeight = 45F;
        colStatLastError.HeaderText = "Last Error / Note";
        colStatLastError.MinimumWidth = 80;
        colStatLastError.Name = "colStatLastError";
        colStatLastError.ReadOnly = true;
        colStatLastError.SortMode = DataGridViewColumnSortMode.NotSortable;
        //
        // statusStrip
        //
        statusStrip.Items.AddRange(new ToolStripItem[] { lblStatus, lblRam });
        statusStrip.Location = new Point(0, 670);
        statusStrip.Name = "statusStrip";
        statusStrip.Size = new Size(1000, 22);
        statusStrip.SizingGrip = false;
        statusStrip.TabIndex = 1;
        //
        // lblStatus
        //
        lblStatus.Name = "lblStatus";
        lblStatus.Size = new Size(626, 17);
        lblStatus.Spring = true;
        lblStatus.Text = "Ready";
        lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        //
        // lblRam
        //
        lblRam.Alignment = ToolStripItemAlignment.Right;
        lblRam.AutoSize = false;
        lblRam.Name = "lblRam";
        lblRam.Size = new Size(360, 17);
        lblRam.Text = "Roblox RAM: 0 MB (0 clients) | System RAM: --%";
        lblRam.TextAlign = ContentAlignment.MiddleRight;
        //
        // antiAfkTimer
        //
        antiAfkTimer.Enabled = false;
        antiAfkTimer.Interval = 900000;
        antiAfkTimer.Tick += antiAfkTimer_Tick;
        //
        // rejoinTimer
        //
        rejoinTimer.Enabled = false;
        rejoinTimer.Interval = 10000;
        rejoinTimer.Tick += rejoinTimer_Tick;
        //
        // monitorTimer
        //
        monitorTimer.Enabled = false;
        monitorTimer.Interval = 2000;
        monitorTimer.Tick += monitorTimer_Tick;
        //
        // trayMenu
        //
        trayMenu.Items.AddRange(new ToolStripItem[] { menuRestore, menuCloseAll, menuExit });
        trayMenu.Name = "trayMenu";
        trayMenu.Size = new Size(181, 92);
        //
        // menuRestore
        //
        menuRestore.Name = "menuRestore";
        menuRestore.Size = new Size(180, 22);
        menuRestore.Text = "Restore Manager";
        menuRestore.Click += menuRestore_Click;
        //
        // menuCloseAll
        //
        menuCloseAll.Name = "menuCloseAll";
        menuCloseAll.Size = new Size(180, 22);
        menuCloseAll.Text = "Close All Roblox";
        menuCloseAll.Click += menuCloseAll_Click;
        //
        // menuExit
        //
        menuExit.Name = "menuExit";
        menuExit.Size = new Size(180, 22);
        menuExit.Text = "Exit";
        menuExit.Click += menuExit_Click;
        //
        // trayIcon
        //
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.Icon = SystemIcons.Application;
        trayIcon.Text = "YTZStrap";
        trayIcon.Visible = false;
        trayIcon.DoubleClick += trayIcon_DoubleClick;
        //
        // Form1
        //
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1000, 692);
        Controls.Add(tabMain);
        Controls.Add(statusStrip);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Name = "Form1";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "YTZStrap";
        FormClosed += Form1_FormClosed;
        Load += Form1_Load;
        Resize += Form1_Resize;
        tabMain.ResumeLayout(false);
        tabLauncher.ResumeLayout(false);
        grpLaunch.ResumeLayout(false);
        grpLaunch.PerformLayout();
        grpSession.ResumeLayout(false);
        grpSession.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)nudRollingRestartHours).EndInit();
        grpMemory.ResumeLayout(false);
        grpMemory.PerformLayout();
        grpDashboard.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)dgvDashboard).EndInit();
        grpMacro.ResumeLayout(false);
        grpMacro.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)nudMacroDelay).EndInit();
        ((System.ComponentModel.ISupportInitialize)nudHopMaxPlayers).EndInit();
        ((System.ComponentModel.ISupportInitialize)nudMacroIntervalSeconds).EndInit();
        tabAccounts.ResumeLayout(false);
        grpSaved.ResumeLayout(false);
        grpEditor.ResumeLayout(false);
        grpEditor.PerformLayout();
        grpBackup.ResumeLayout(false);
        tabSettings.ResumeLayout(false);
        tabSettings.PerformLayout();
        grpAntiAfk.ResumeLayout(false);
        grpAntiAfk.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)nudAntiAfkMinutes).EndInit();
        grpPerf.ResumeLayout(false);
        grpPerf.PerformLayout();
        grpKill.ResumeLayout(false);
        grpKill.PerformLayout();
        grpAppearance.ResumeLayout(false);
        grpAppearance.PerformLayout();
        grpLaunchSecurity.ResumeLayout(false);
        grpLaunchSecurity.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)nudLaunchDelay).EndInit();
        grpDiscord.ResumeLayout(false);
        grpDiscord.PerformLayout();
        grpMacroHotkey.ResumeLayout(false);
        grpMacroHotkey.PerformLayout();
        grpClientUpdate.ResumeLayout(false);
        grpClientUpdate.PerformLayout();
        grpMaintenance.ResumeLayout(false);
        grpMaintenance.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)nudDiscordHeartbeatHours).EndInit();
        ((System.ComponentModel.ISupportInitialize)nudScheduleStartHour).EndInit();
        ((System.ComponentModel.ISupportInitialize)nudScheduleStopHour).EndInit();
        tabGames.ResumeLayout(false);
        grpGames.ResumeLayout(false);
        grpGameEditor.ResumeLayout(false);
        grpGameEditor.PerformLayout();
        grpPlayers.ResumeLayout(false);
        grpPlayers.PerformLayout();
        tabServers.ResumeLayout(false);
        grpServers.ResumeLayout(false);
        grpServers.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)dgvServers).EndInit();
        tabCookieFetcher.ResumeLayout(false);
        pnlCookieFetcherTop.ResumeLayout(false);
        pnlCookieFetcherTop.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)webViewCookieFetcher).EndInit();
        tabAutomationStats.ResumeLayout(false);
        grpAdvancedStealth.ResumeLayout(false);
        grpAdvancedStealth.PerformLayout();
        pnlStatsBottom.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)dgvLifetimeStats).EndInit();
        statusStrip.ResumeLayout(false);
        statusStrip.PerformLayout();
        trayMenu.ResumeLayout(false);
        ResumeLayout(false);
        PerformLayout();
    }

    #endregion

    private TabControl tabMain;
    private TabPage tabLauncher;
    private TabPage tabAccounts;
    private TabPage tabSettings;
    private TabPage tabGames;
    private TabPage tabServers;

    private GroupBox grpLaunch;
    private Label lblPlaceId;
    private TextBox txtPlaceId;
    private Label lblServerMode;
    private ComboBox cmbServerMode;
    private Label lblTarget;
    private TextBox txtTarget;
    private CheckBox chkPrivateServer;
    private TextBox txtPrivateServer;
    private CheckBox chkAutoMinimize;
    private Label lblSelectedInfo;
    private Button btnLaunch;
    private Button btnLaunchMain;
    private Label lblGroupFilter;
    private ComboBox cmbGroupFilter;
    private Button btnLaunchAll;
    private Button btnLaunchGroup;
    private Button btnCloseGroup;

    private GroupBox grpSession;
    private CheckBox chkAutoRejoin;
    private Label lblRunningCount;
    private Button btnTile;
    private Button btnMinimizeAll;
    private Button btnCloseAll;
    private Button btnCloseAllAlts;
    private Label lblRollingRestart;
    private NumericUpDown nudRollingRestartHours;
    private CheckBox chkExcludeMainRestart;

    private GroupBox grpMemory;
    private CheckBox chkAutoTrim;
    private Button btnTrimRam;
    private Button btnShrinkAlts;

    private GroupBox grpDashboard;
    private Label lblFarmTelemetry;
    private DataGridView dgvDashboard;
    private DataGridViewTextBoxColumn colDashAlias;
    private DataGridViewTextBoxColumn colDashStatus;
    private DataGridViewTextBoxColumn colDashGame;
    private DataGridViewTextBoxColumn colDashUptime;
    private DataGridViewTextBoxColumn colDashRam;
    private DataGridViewTextBoxColumn colDisconnectReason;

    private GroupBox grpMacro;
    private Label lblMacro;
    private TextBox txtMacro;
    private CheckBox chkPressEnter;
    private CheckBox chkMacroAltsOnly;
    private Label lblMacroDelay;
    private NumericUpDown nudMacroDelay;
    private Button btnBroadcastMacro;
    private CheckBox chkEnableScheduledMacro;
    private Label lblMacroInterval;
    private NumericUpDown nudMacroIntervalSeconds;
    private Label lblHopMax;
    private NumericUpDown nudHopMaxPlayers;
    private Button btnLowPopHop;

    private GroupBox grpSaved;
    private ListBox lstAccounts;
    private Button btnMoveUp;
    private Button btnMoveDown;
    private Button btnSetMain;
    private Button btnEdit;
    private Button btnDelete;

    private GroupBox grpEditor;
    private Label lblAlias;
    private TextBox txtAlias;
    private Label lblToken;
    private CheckBox chkShowCookie;
    private TextBox txtToken;
    private Label lblGroupTag;
    private TextBox txtGroupTag;
    private Label lblCustomPlaceId;
    private TextBox txtCustomPlaceId;
    private Label lblCustomPrivateLink;
    private TextBox txtCustomPrivateLink;
    private Label lblCustomMacro;
    private TextBox txtCustomMacro;
    private Label lblEditHint;
    private Button btnSave;
    private Button btnCancelEdit;
    private Button btnCheckCookies;

    private GroupBox grpBackup;
    private Button btnExportBackup;
    private Button btnImportBackup;
    private Label lblBackupHint;

    private GroupBox grpAntiAfk;
    private CheckBox chkAntiAfk;
    private Label lblAntiAfkInterval;
    private NumericUpDown nudAntiAfkMinutes;
    private Button btnTestAntiAfk;
    private Label lblAntiAfkStatus;

    private GroupBox grpPerf;
    private CheckBox chkPotato;
    private Button btnApplyPerf;
    private Button btnResetPerf;

    private GroupBox grpKill;
    private CheckBox chkKillSwitch;
    private Label lblKillKey;
    private ComboBox cmbKillKey;
    private Label lblKillInfo;

    private GroupBox grpAppearance;
    private CheckBox chkDarkMode;
    private CheckBox chkMinimizeToTray;

    private GroupBox grpLaunchSecurity;
    private Label lblLaunchDelay;
    private NumericUpDown nudLaunchDelay;
    private Button btnStartupPassword;
    private Label lblPasswordStatus;

    private GroupBox grpDiscord;
    private CheckBox chkWebhookAlerts;
    private Label lblWebhookUrl;
    private TextBox txtWebhookUrl;
    private Button btnTestWebhook;
    private Label lblWebhookHint;

    private GroupBox grpMacroHotkey;
    private Label lblMacroHotkey;
    private ComboBox cmbMacroHotkey;
    private Label lblMacroHotkeyInfo;

    private GroupBox grpClientUpdate;
    private CheckBox chkAutoUpdateClient;
    private Label lblAutoUpdateHint;

    private GroupBox grpMaintenance;
    private CheckBox chkEnableFollowMain;
    private Label lblDiscordHeartbeat;
    private NumericUpDown nudDiscordHeartbeatHours;
    private CheckBox chkAutoPruneLogs;
    private CheckBox chkAutoDailyBackup;

    // v2.6: Session schedule and coffee breaks (inside grpMaintenance).
    private CheckBox chkEnableSessionSchedule;
    private NumericUpDown nudScheduleStartHour;
    private NumericUpDown nudScheduleStopHour;
    private CheckBox chkEnableCoffeeBreaks;

    // v2.6: Read-only summary of the built-in stealth protections (bottom of the Settings tab).
    private Label lblStealthSummary;

    private GroupBox grpGames;
    private ListBox lstGames;
    private Button btnUseGame;
    private Button btnEditGame;
    private Button btnDeleteGame;

    private GroupBox grpGameEditor;
    private Label lblGameName;
    private TextBox txtGameName;
    private Label lblGamePlaceId;
    private TextBox txtGamePlaceId;
    private Label lblGameLink;
    private TextBox txtGameLink;
    private Label lblGameHint;
    private Button btnSaveGame;
    private Button btnCancelGameEdit;

    private GroupBox grpPlayers;
    private ListBox lstPlayers;
    private Label lblPlayerName;
    private TextBox txtPlayerName;
    private Label lblPlayerId;
    private TextBox txtPlayerId;
    private Button btnSavePlayer;
    private Button btnDeletePlayer;
    private Button btnUsePlayer;

    private GroupBox grpServers;
    private Label lblServerPlaceId;
    private TextBox txtServerPlaceId;
    private Button btnFetchServers;
    private Label lblServerStatus;
    private DataGridView dgvServers;
    private DataGridViewTextBoxColumn colServerJobId;
    private DataGridViewTextBoxColumn colServerPlayers;
    private DataGridViewTextBoxColumn colServerPing;
    private DataGridViewTextBoxColumn colServerFps;
    private Button btnLaunchIntoServer;

    private TabPage tabCookieFetcher;
    private Panel pnlCookieFetcherTop;
    private Label lblFetcherAlias;
    private TextBox txtFetcherAlias;
    private Button btnFetcherStart;
    private Button btnFetcherGrab;
    private Button btnFetcherClear;
    private Label lblFetcherStatus;
    private Microsoft.Web.WebView2.WinForms.WebView2 webViewCookieFetcher;

    // v2.7: Automation & Stats tab.
    private TabPage tabAutomationStats;
    private GroupBox grpAdvancedStealth;
    private CheckBox chkAutoThrottleHighRam;
    private CheckBox chkSendAltsToSecondaryMonitor;
    private CheckBox chkSpreadAcrossServers;
    private Label lblMacroTokenHint;
    private Panel pnlStatsBottom;
    private Button btnResetLifetimeStats;
    private Label lblStatsSummary;
    private DataGridView dgvLifetimeStats;
    private DataGridViewTextBoxColumn colStatAlias;
    private DataGridViewTextBoxColumn colStatFarmedTime;
    private DataGridViewTextBoxColumn colStatSessions;
    private DataGridViewTextBoxColumn colStatDisconnects;
    private DataGridViewTextBoxColumn colStatLastError;

    private StatusStrip statusStrip;
    private ToolStripStatusLabel lblStatus;
    private ToolStripStatusLabel lblRam;

    private System.Windows.Forms.Timer antiAfkTimer;
    private System.Windows.Forms.Timer rejoinTimer;
    private System.Windows.Forms.Timer monitorTimer;

    private NotifyIcon trayIcon;
    private ContextMenuStrip trayMenu;
    private ToolStripMenuItem menuRestore;
    private ToolStripMenuItem menuCloseAll;
    private ToolStripMenuItem menuExit;
}
// === Form1.Designer.cs | PART 5 OF 5: END ===