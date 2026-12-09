// === PART 1 OF 1 (Phase 3): START ===
using System.Diagnostics;

namespace RobloxAccountManager;

/// <summary>
/// Phase 3 (Strap Launcher): the Sessions &amp; Discord page, the live session line in the sidebar
/// footer, and the glue between ServerTracker and DiscordRpcManager. Built by BuildStrapShell
/// (Form1.Strap.cs) like the other strap pages; it only reads ProcessHelper's tracked clients and
/// never changes launching, the watchdogs or Auto-Rejoin.
/// </summary>
public partial class Form1
{
    private const string StrapCreditText = AppBrand.Credit;
    private const string StrapPrimaryAuto = "Auto (single client / Single-Account Main)";

    private ServerTracker? _strapServerTracker;
    private DiscordRpcManager? _strapDiscord;
    private readonly Dictionary<int, DateTime> _strapUntrackedStartUtc = new();

    private TabPage tabStrapSessions = null!;
    private StrapPill pillStrapSession = null!;
    private Label lblStrapSesAccount = null!;
    private Label lblStrapSesGame = null!;
    private Label lblStrapSesRegion = null!;
    private Label lblStrapSesIp = null!;
    private Label lblStrapSesJob = null!;
    private Label lblStrapSesConnected = null!;
    private TextBox txtStrapDiscordClientId = null!;
    private ComboBox cmbStrapDiscordPrimary = null!;
    private StrapPill pillStrapDiscord = null!;
    private Label lblStrapDiscordStatus = null!;
    private CheckBox chkStrapOnlineRegion = null!;
    private CheckBox chkStrapDiscordRegion = null!;
    private Label lblStrapRegionTable = null!;
    private DataGridView dgvStrapSessions = null!;

    // Test Presence
    private const int StrapDiscordTestSeconds = 60;
    private StrapButton btnStrapDiscordTest = null!;
    private System.Windows.Forms.Timer? _strapDiscordTestTimer;
    private DateTime _strapDiscordTestUntilUtc = DateTime.MinValue;

    private bool StrapDiscordTestActive => DateTime.UtcNow < _strapDiscordTestUntilUtc;

    // =====================================================================
    // Page
    // =====================================================================

    private void BuildStrapSessionsPage()
    {
        tabStrapSessions = NewStrapPage("tabStrapSessions", "Sessions & Discord");

        // ---- Current session ----
        StrapCard current = NewStrapCard(tabStrapSessions, "Current Session",
            "The game and server you are in right now (stays on your PC)",
            new Rectangle(S(16), S(12), S(470), S(286)));

        pillStrapSession = new StrapPill { Location = new Point(S(16), S(62)), Height = S(22) };
        pillStrapSession.SetState("NO SESSION", StrapPalette.Muted);
        current.Controls.Add(pillStrapSession);

        string[] keys = { "Account", "Game", "Server Region", "Server address", "Server ID", "Connected" };
        for (int i = 0; i < keys.Length; i++)
        {
            AddStrapLabel(current, keys[i], 16, 96 + i * 24, 110, muted: true);
        }

        lblStrapSesAccount = AddStrapLabel(current, "--", 130, 96, 324);
        lblStrapSesGame = AddStrapLabel(current, "--", 130, 120, 324);
        lblStrapSesRegion = AddStrapLabel(current, "--", 130, 144, 324);
        lblStrapSesIp = AddStrapLabel(current, "--", 130, 168, 324);
        lblStrapSesJob = AddStrapLabel(current, "--", 130, 192, 324, muted: false, StrapFonts.Small);
        lblStrapSesConnected = AddStrapLabel(current, "--", 130, 216, 324);

        // ---- Discord ----
        StrapCard discord = NewStrapCard(tabStrapSessions, "Discord Rich Presence",
            "Shows the game you are playing on your Discord profile",
            new Rectangle(S(498), S(12), S(470), S(286)));
        int top = 60;

        chkStrapP2RichPresence = AddStrapCheck(discord, "Show my Roblox session on Discord", 16, top, 300);
        pillStrapDiscord = new StrapPill { Location = new Point(S(330), S(top + 1)), Height = S(22) };
        pillStrapDiscord.SetState("OFF", StrapPalette.Muted);
        discord.Controls.Add(pillStrapDiscord);

        AddStrapLabel(discord, "Application ID", 16, top + 38, 110, muted: true);
        txtStrapDiscordClientId = new TextBox
        {
            Location = new Point(S(130), S(top + 35)),
            Width = S(200),
            Font = StrapFonts.Body,
            MaxLength = 20,
            PlaceholderText = "Discord client ID"
        };
        StyleStrapInput(txtStrapDiscordClientId);
        discord.Controls.Add(txtStrapDiscordClientId);
        StrapButton apply = AddStrapButton(discord, "Apply", 340, top + 33, 110, StrapButton.ButtonKind.Secondary);

        AddStrapLabel(discord, "Primary account", 16, top + 76, 110, muted: true);
        cmbStrapDiscordPrimary = AddStrapCombo(discord, 130, top + 72, 320, StrapPrimaryAuto);

        chkStrapDiscordRegion = AddStrapCheck(discord, "Show server region in Discord status (city / country)", 16, top + 106, 438);
        chkStrapDiscordRegion.CheckedChanged += StrapDiscordRegion_Changed;
        _strapTips?.SetToolTip(chkStrapDiscordRegion,
            "Off (default): Discord only gets the game title, the elapsed time and the credit line. On: the server's datacenter city and country (for example \"Sydney, AU\") is added, which hints at where you are.");

        lblStrapDiscordStatus = AddStrapLabel(discord, "Off.", 16, top + 136, 438, muted: true, StrapFonts.Small, height: 34);
        lblStrapDiscordStatus.Tag = "dynamic";

        btnStrapDiscordTest = AddStrapButton(discord, "Test Presence", 16, top + 176, 140);
        StrapButton reconnect = AddStrapButton(discord, "Reconnect", 166, top + 176, 110, StrapButton.ButtonKind.Secondary);
        StrapButton portal = AddStrapButton(discord, "Developer Portal", 286, top + 176, 168, StrapButton.ButtonKind.Secondary);
        btnStrapDiscordTest.Click += (_, _) => ToggleStrapDiscordTest();
        _strapTips?.SetToolTip(btnStrapDiscordTest,
            "Shows a sample presence on Discord for " + StrapDiscordTestSeconds + " seconds, without Roblox running and even while the switch above is off. Click again to stop.");

        chkStrapP2RichPresence.CheckedChanged += StrapDiscordToggle_Changed;
        apply.Click += (_, _) => ApplyStrapDiscordClientId(showErrors: true);
        txtStrapDiscordClientId.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ApplyStrapDiscordClientId(showErrors: true);
        };
        cmbStrapDiscordPrimary.DropDown += (_, _) => FillStrapPrimaryCombo();
        cmbStrapDiscordPrimary.SelectedIndexChanged += StrapDiscordPrimary_Changed;
        reconnect.Click += (_, _) =>
        {
            _strapDiscord?.Reconnect();
            lblStatus.Text = "Reconnecting to Discord…";
        };
        portal.Click += (_, _) => OpenStrapUrl("https://discord.com/developers/applications");

        _strapTips?.SetToolTip(txtStrapDiscordClientId,
            "Create an application at discord.com/developers/applications and paste its Application ID. Discord shows the application's name after \"Playing\".");
        _strapTips?.SetToolTip(cmbStrapDiscordPrimary,
            "Auto shows the session while exactly one Roblox client runs (Single-Account Main). Pick an account to always show that account's session, also while farming.");

        // ---- Phase 8: Discord Webhook Alerts (both modes) ----
        BuildYtzWebhookCard(tabStrapSessions, new Rectangle(16, 310, 952, 132));

        // ---- All sessions ----
        StrapCard all = NewStrapCard(tabStrapSessions, "Live Sessions", string.Empty,
            new Rectangle(S(16), S(454), S(952), S(190)));

        chkStrapOnlineRegion = AddStrapCheck(all, "Online region lookup for unknown servers (ipinfo.io, then cached offline)", 16, 40, 560);
        chkStrapOnlineRegion.CheckedChanged += StrapOnlineRegion_Changed;
        lblStrapRegionTable = AddStrapLabel(all, string.Empty, 586, 43, 230, muted: true, StrapFonts.Small);
        StrapButton table = AddStrapButton(all, "Region Table", 826, 36, 110, StrapButton.ButtonKind.Secondary);
        table.Click += (_, _) => OpenStrapRegionTable();
        _strapTips?.SetToolTip(chkStrapOnlineRegion,
            "Only the game server's IP is sent. Each answer is saved per /24 in StrapData\\server_regions.json (editable), so that datacenter resolves offline from then on.");

        dgvStrapSessions = new DataGridView
        {
            Location = new Point(S(16), S(76)),
            Size = new Size(S(920), S(102)),
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BorderStyle = BorderStyle.None,
            BackgroundColor = StrapPalette.Surface
        };
        dgvStrapSessions.Columns.Add("colSesAccount", "Account");
        dgvStrapSessions.Columns.Add("colSesGame", "Game");
        dgvStrapSessions.Columns.Add("colSesRegion", "Region");
        dgvStrapSessions.Columns.Add("colSesIp", "Server address");
        dgvStrapSessions.Columns.Add("colSesJob", "Server ID");
        dgvStrapSessions.Columns.Add("colSesConnected", "Connected");
        dgvStrapSessions.Columns["colSesGame"]!.FillWeight = 180;
        dgvStrapSessions.Columns["colSesJob"]!.FillWeight = 150;
        StrapUi.EnableDoubleBuffering(dgvStrapSessions);
        all.Controls.Add(dgvStrapSessions);
    }

    // =====================================================================
    // Tracking + presence (every 5 s from StrapUiTimer_Tick)
    // =====================================================================

    private void RefreshStrapServerTracking()
    {
        ServerTracker? tracker = _strapServerTracker;
        if (tracker == null) return;

        List<TrackedProcessRef> clients = BuildStrapTrackerRefs();
        _ = RunStrapTrackerAsync(tracker, clients);
    }

    private async Task RunStrapTrackerAsync(ServerTracker tracker, List<TrackedProcessRef> clients)
    {
        await tracker.RefreshAsync(clients).ConfigureAwait(true);

        if (IsDisposed) return;

        UpdateStrapDiscordPresence();
        UpdateStrapFooterSession();
    }

    /// <summary>Tracked clients (with alias) plus any other running RobloxPlayerBeta (for example a browser launch).</summary>
    private List<TrackedProcessRef> BuildStrapTrackerRefs()
    {
        var refs = new List<TrackedProcessRef>();
        var seen = new HashSet<int>();

        try
        {
            foreach (TrackedClient client in _processes.GetTrackedClients())
            {
                if (client.Exited || client.Pid <= 0 || !seen.Add(client.Pid)) continue;
                refs.Add(new TrackedProcessRef(client.Pid, client.Alias, client.IsMain, client.LaunchTimeUtc));
            }

            HashSet<int> running = ProcessHelper.SnapshotRobloxPids();

            foreach (int pid in running)
            {
                if (seen.Contains(pid)) continue;

                if (!_strapUntrackedStartUtc.TryGetValue(pid, out DateTime startUtc))
                {
                    try
                    {
                        using Process process = Process.GetProcessById(pid);
                        startUtc = process.StartTime.ToUniversalTime();
                    }
                    catch
                    {
                        continue;
                    }

                    _strapUntrackedStartUtc[pid] = startUtc;
                }

                refs.Add(new TrackedProcessRef(pid, _processes.GetAliasForPid(pid), false, startUtc));
            }

            foreach (int gone in _strapUntrackedStartUtc.Keys.Where(p => !running.Contains(p)).ToList())
            {
                _strapUntrackedStartUtc.Remove(gone);
            }
        }
        catch
        {
            // Partial list is fine.
        }

        return refs;
    }

    /// <summary>The designated primary account's session, else the only running session.</summary>
    private ServerSession? PickStrapPrimarySession()
    {
        ServerTracker? tracker = _strapServerTracker;
        if (tracker == null) return null;

        IReadOnlyList<ServerSession> sessions = tracker.Sessions;
        string primary = _strapSettings.DiscordPrimaryAlias;

        if (!string.IsNullOrWhiteSpace(primary))
        {
            return tracker.FindByAlias(primary);
        }

        // Single-Account Main: exactly one client.
        return sessions.Count == 1 && (_strapTuner?.ActiveClientCount ?? 1) <= 1 ? sessions[0] : null;
    }

    private void UpdateStrapDiscordPresence()
    {
        DiscordRpcManager? discord = _strapDiscord;
        if (discord == null || StrapDiscordTestActive) return; // A test owns the presence.

        ServerSession? session = PickStrapPrimarySession();
        if (session == null)
        {
            discord.SetActivity(null);
            return;
        }

        string game = string.IsNullOrWhiteSpace(session.CurrentGameName) ? "Roblox" : session.CurrentGameName;
        string details = session.InGame ? "Playing " + game : "Joining " + game;

        // Location is opt-in: by default Discord gets no city, country or region at all.
        if (_strapSettings.DiscordShowRegion && IsStrapRegionKnown(session.ServerRegion))
        {
            details += " • " + session.ServerRegion;
        }

        discord.SetActivity(new DiscordActivity(
            details,
            StrapCreditText,
            session.ConnectedAt.ToUniversalTime(),
            session.GameIconUrl,
            AppBrand.Name + " · " + StrapCreditText,
            "View Game",
            "https://www.roblox.com/games/" + session.PlaceId));
    }

    private static bool IsStrapRegionKnown(string region)
    {
        return !string.IsNullOrWhiteSpace(region) && region != RegionInfo.Unknown.Label && region != RegionInfo.Pending.Label;
    }

    private void UpdateStrapFooterSession()
    {
        if (lblStrapFootSession == null) return;

        ServerSession? session = PickStrapPrimarySession() ?? _strapServerTracker?.Sessions.FirstOrDefault();
        if (session == null)
        {
            lblStrapFootSession.Text = "No live session";
            lblStrapFootSession.ForeColor = StrapPalette.Muted;
            _strapTips?.SetToolTip(lblStrapFootSession, string.Empty);
            return;
        }

        string region = IsStrapRegionKnown(session.ServerRegion) ? "  ·  " + session.ServerRegion : string.Empty;
        lblStrapFootSession.Text = "▶ " + session.CurrentGameName + region;
        lblStrapFootSession.ForeColor = session.InGame ? StrapPalette.Accent : StrapPalette.Amber;
        _strapTips?.SetToolTip(lblStrapFootSession,
            YtzSessionName(session) + " · " + session.CurrentGameName + region + " · " + YtzSecret(session.ServerIp));
    }

    // =====================================================================
    // Page refresh
    // =====================================================================

    private void RefreshStrapSessionsPage()
    {
        ServerTracker? tracker = _strapServerTracker;
        if (tracker == null) return;

        IReadOnlyList<ServerSession> sessions = tracker.Sessions;
        ServerSession? session = PickStrapPrimarySession() ?? sessions.FirstOrDefault();

        if (session == null)
        {
            pillStrapSession.SetState("NO SESSION", StrapPalette.Muted);
            foreach (Label label in new[] { lblStrapSesAccount, lblStrapSesGame, lblStrapSesRegion, lblStrapSesIp, lblStrapSesJob, lblStrapSesConnected })
            {
                label.Text = "--";
            }
        }
        else
        {
            pillStrapSession.SetState(session.InGame ? "IN GAME" : "CONNECTING", session.InGame ? StrapPalette.Emerald : StrapPalette.Amber);
            lblStrapSesAccount.Text = YtzSessionName(session) + (session.IsMain ? "  (Main)" : string.Empty);
            lblStrapSesGame.Text = session.CurrentGameName + "  (" + session.PlaceId + ")";
            lblStrapSesRegion.Text = session.ServerRegion + (session.RegionGroup.Length > 0 ? "  ·  " + session.RegionGroup : string.Empty) +
                                     YtzLivePingSuffix(session); // v2.0
            lblStrapSesIp.Text = YtzSecret(session.ServerIp);
            lblStrapSesJob.Text = YtzSecret(session.JobId);
            lblStrapSesConnected.Text = session.ConnectedAt.ToString("HH:mm:ss") + "  (" +
                                        ProcessHelper.FormatUptime(DateTime.Now - session.ConnectedAt) + ")" +
                                        YtzServerAgeSuffix(session); // v2.0
            _strapTips?.SetToolTip(lblStrapSesJob, YtzSecret(session.JobId));
        }

        RefreshStrapSessionGrid(sessions);
        RefreshStrapDiscordStatus();
        LoadYtzWebhookCard(); // Phase 8: follows Schedules & Settings changes to the URL / switch.
        lblStrapRegionTable.Text = tracker.Regions.LearnedCount + " datacenter prefix(es) known offline";
    }

    private void RefreshStrapSessionGrid(IReadOnlyList<ServerSession> sessions)
    {
        var rows = sessions.Select(s => new[]
        {
            YtzSessionName(s) + (s.IsMain ? " (Main)" : string.Empty),
            s.CurrentGameName,
            s.ServerRegion,
            YtzSecret(s.ServerIp),
            YtzSecret(s.JobId),
            (s.InGame ? "" : "joining · ") + ProcessHelper.FormatUptime(DateTime.Now - s.ConnectedAt)
        }).ToList();

        // Update in place when the row count is unchanged, so the selection does not flicker.
        if (dgvStrapSessions.Rows.Count != rows.Count)
        {
            dgvStrapSessions.Rows.Clear();
            int height = S(_strapSettings.CompactRows ? 22 : 28);
            foreach (string[] row in rows)
            {
                int index = dgvStrapSessions.Rows.Add(row.Cast<object>().ToArray());
                dgvStrapSessions.Rows[index].Height = height;
            }

            return;
        }

        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < rows[r].Length; c++)
            {
                if (!Equals(dgvStrapSessions.Rows[r].Cells[c].Value, rows[r][c]))
                {
                    dgvStrapSessions.Rows[r].Cells[c].Value = rows[r][c];
                }
            }
        }
    }

    private void RefreshStrapDiscordStatus()
    {
        DiscordRpcManager? discord = _strapDiscord;
        if (discord == null) return;

        if (StrapDiscordTestActive)
        {
            int left = (int)Math.Ceiling((_strapDiscordTestUntilUtc - DateTime.UtcNow).TotalSeconds);
            pillStrapDiscord.SetState(discord.IsConnected ? "TESTING" : "TEST: CONNECTING",
                discord.IsConnected ? StrapPalette.Blue : StrapPalette.Amber);
            lblStrapDiscordStatus.Text = (discord.IsConnected
                    ? "Test presence sent: check your Discord profile. "
                    : "Connecting to Discord for the test… " + (discord.LastError != null ? "(" + discord.LastError + ") " : string.Empty)) +
                left + " s left.";
            lblStrapDiscordStatus.ForeColor = discord.IsConnected ? StrapPalette.Emerald : StrapPalette.Amber;
            return;
        }

        if (!_strapSettings.Phase2RichPresence)
        {
            pillStrapDiscord.SetState("OFF", StrapPalette.Muted);
        }
        else if (discord.IsConnected)
        {
            pillStrapDiscord.SetState("CONNECTED", StrapPalette.Emerald);
        }
        else
        {
            pillStrapDiscord.SetState("WAITING", StrapPalette.Amber);
        }

        string text = discord.StatusText;
        if (!discord.IsConnected && !string.IsNullOrEmpty(discord.LastError)) text += "  (" + discord.LastError + ")";
        if (_strapSettings.Phase2RichPresence && PickStrapPrimarySession() == null)
        {
            text += string.IsNullOrWhiteSpace(_strapSettings.DiscordPrimaryAlias)
                ? "  ·  Nothing shown: Auto only shows a single running client."
                : "  ·  Nothing shown: " + _strapSettings.DiscordPrimaryAlias + " is not in a server.";
        }

        lblStrapDiscordStatus.Text = text;
        lblStrapDiscordStatus.ForeColor = discord.IsConnected ? StrapPalette.Muted : (_strapSettings.Phase2RichPresence ? StrapPalette.Amber : StrapPalette.Muted);
    }

    // =====================================================================
    // Handlers
    // =====================================================================

    private void StrapDiscordToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        EndStrapDiscordTest(restore: false);
        _strapSettings.Phase2RichPresence = chkStrapP2RichPresence.Checked;

        // Pick up a typed but not yet applied ID.
        if (chkStrapP2RichPresence.Checked) ApplyStrapDiscordClientId(showErrors: true, save: false);

        SaveStrapSettings();
        _strapDiscord?.Configure(_strapSettings.Phase2RichPresence, _strapSettings.DiscordClientId);
        UpdateStrapDiscordPresence();
        RefreshStrapDiscordStatus();
    }

    /// <summary>Saves the typed Application ID. False when it is not a valid ID.</summary>
    private bool ApplyStrapDiscordClientId(bool showErrors, bool save = true)
    {
        string id = txtStrapDiscordClientId.Text.Trim();

        if (id.Length > 0 && !DiscordRpcManager.IsValidClientId(id))
        {
            if (showErrors)
            {
                lblStrapDiscordStatus.Text = "That is not a Discord Application ID (17 to 20 digits).";
                lblStrapDiscordStatus.ForeColor = StrapPalette.Coral;
            }

            return false;
        }

        _strapSettings.DiscordClientId = id;
        if (save) SaveStrapSettings();

        // During a test the connection stays on with the new ID; otherwise follow the switch.
        _strapDiscord?.Configure(_strapSettings.Phase2RichPresence || StrapDiscordTestActive, id);
        lblStatus.Text = id.Length == 0 ? "Discord Application ID cleared." : "Discord Application ID saved.";
        return true;
    }

    // =====================================================================
    // Test Presence (no Roblox needed)
    // =====================================================================

    private void ToggleStrapDiscordTest()
    {
        if (StrapDiscordTestActive)
        {
            EndStrapDiscordTest(restore: true);
            lblStatus.Text = "Discord test presence stopped.";
            return;
        }

        if (_strapDiscord == null) return;

        if (!ApplyStrapDiscordClientId(showErrors: true)) return;

        if (_strapSettings.DiscordClientId.Length == 0)
        {
            lblStrapDiscordStatus.Text = "Enter your Discord Application ID first (Developer Portal → your app → Application ID).";
            lblStrapDiscordStatus.ForeColor = StrapPalette.Coral;
            txtStrapDiscordClientId.Focus();
            return;
        }

        _strapDiscordTestUntilUtc = DateTime.UtcNow.AddSeconds(StrapDiscordTestSeconds);

        // Connect even while the switch is off; the test activity replaces any live one.
        _strapDiscord.Configure(true, _strapSettings.DiscordClientId);
        _strapDiscord.SetActivity(new DiscordActivity(
            _strapSettings.DiscordShowRegion ? "Playing " + AppBrand.Name + " Test • Sydney, AU" : "Playing " + AppBrand.Name + " Test",
            StrapCreditText,
            DateTime.UtcNow,
            null,
            AppBrand.Name + " · " + StrapCreditText,
            AppBrand.Name + " Test",
            "https://www.roblox.com/"));

        if (_strapDiscordTestTimer == null)
        {
            _strapDiscordTestTimer = new System.Windows.Forms.Timer(components) { Interval = 1000 };
            _strapDiscordTestTimer.Tick += (_, _) => StrapDiscordTestTimer_Tick();
        }

        _strapDiscordTestTimer.Start();
        StrapDiscordTestTimer_Tick();
        lblStatus.Text = "Discord test presence on for " + StrapDiscordTestSeconds + " seconds.";
    }

    private void StrapDiscordTestTimer_Tick()
    {
        if (IsDisposed) return;

        if (!StrapDiscordTestActive)
        {
            EndStrapDiscordTest(restore: true);
            lblStatus.Text = "Discord test presence finished.";
            return;
        }

        int left = (int)Math.Ceiling((_strapDiscordTestUntilUtc - DateTime.UtcNow).TotalSeconds);
        btnStrapDiscordTest.Text = "Stop Test (" + left + ")";
        RefreshStrapDiscordStatus();
    }

    /// <summary>Ends a test; restore puts the saved switch, ID and live session back.</summary>
    private void EndStrapDiscordTest(bool restore)
    {
        bool wasActive = _strapDiscordTestUntilUtc != DateTime.MinValue;

        _strapDiscordTestUntilUtc = DateTime.MinValue;
        _strapDiscordTestTimer?.Stop();
        if (btnStrapDiscordTest != null) btnStrapDiscordTest.Text = "Test Presence";

        if (!wasActive || !restore || _strapDiscord == null) return;

        _strapDiscord.SetActivity(null);
        _strapDiscord.Configure(_strapSettings.Phase2RichPresence, _strapSettings.DiscordClientId);
        UpdateStrapDiscordPresence();
        RefreshStrapDiscordStatus();
    }

    private void StrapDiscordRegion_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        _strapSettings.DiscordShowRegion = chkStrapDiscordRegion.Checked;
        SaveStrapSettings();
        UpdateStrapDiscordPresence();
        lblStatus.Text = chkStrapDiscordRegion.Checked
            ? "Discord status now includes the server region."
            : "Discord status no longer includes any location.";
    }

    private void StrapDiscordPrimary_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        string selected = cmbStrapDiscordPrimary.SelectedItem as string ?? StrapPrimaryAuto;
        _strapSettings.DiscordPrimaryAlias = selected == StrapPrimaryAuto ? string.Empty : selected;
        SaveStrapSettings();
        UpdateStrapDiscordPresence();
        UpdateStrapFooterSession();
    }

    /// <summary>Auto + every saved account; keeps the saved choice even if that account is gone.</summary>
    private void FillStrapPrimaryCombo()
    {
        if (cmbStrapDiscordPrimary == null) return;

        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            var items = new List<string> { StrapPrimaryAuto };
            items.AddRange(_accounts.Select(a => a.Alias).Where(a => !string.IsNullOrWhiteSpace(a))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.OrdinalIgnoreCase));

            string saved = _strapSettings.DiscordPrimaryAlias;
            if (saved.Length > 0 && !items.Contains(saved, StringComparer.OrdinalIgnoreCase)) items.Add(saved);

            bool same = cmbStrapDiscordPrimary.Items.Count == items.Count &&
                        items.Select((x, i) => (string)cmbStrapDiscordPrimary.Items[i]! == x).All(b => b);
            if (!same)
            {
                cmbStrapDiscordPrimary.Items.Clear();
                cmbStrapDiscordPrimary.Items.AddRange(items.Cast<object>().ToArray());
            }

            int index = saved.Length == 0 ? 0 : items.FindIndex(x => string.Equals(x, saved, StringComparison.OrdinalIgnoreCase));
            cmbStrapDiscordPrimary.SelectedIndex = Math.Max(0, index);
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }
    }

    private void StrapOnlineRegion_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        _strapSettings.OnlineRegionLookup = chkStrapOnlineRegion.Checked;
        if (_strapServerTracker != null) _strapServerTracker.OnlineRegionLookup = chkStrapOnlineRegion.Checked;
        SaveStrapSettings();
    }

    private void OpenStrapRegionTable()
    {
        string? path = _strapServerTracker?.Regions.TablePath;
        if (path == null) return;

        if (File.Exists(path))
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "/select,\"" + path + "\"", UseShellExecute = true });
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Could not open the folder: " + ex.Message;
            }
        }
        else
        {
            OpenStrapFolder(Path.GetDirectoryName(path));
            lblStatus.Text = ServerRegionResolver.TableFileName + " is created after the first region lookup.";
        }
    }

    private void OpenStrapUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not open the browser: " + ex.Message;
        }
    }
}
// === PART 1 OF 1 (Phase 3): END ===
