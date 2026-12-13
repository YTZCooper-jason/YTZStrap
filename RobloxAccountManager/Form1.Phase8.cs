using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// Phase 8 (YTZStrap v8.0): power features.
///
/// 1. Macro &amp; Anti-AFK card (Automation &amp; Watchdog) driving MacroEngine, a Solo Home quick
///    toggle, and a global Stop All Macros hotkey (F8).
/// 2. Discord Webhook Alerts card (Sessions &amp; Discord, both modes): rich embeds for
///    disconnects / watchdog freezes, Auto-Rejoin recoveries (uptime before the drop and downtime)
///    and finished staggered group launches. Text is scrubbed of anything cookie- or token-shaped.
/// 3. Server Browser quick filters (Smallest, Lowest Ping, Not Full) and Copy Join Link.
/// 4. Tray quick actions and Streamer Privacy Mode (masks usernames as YTZ***, hides JobIds and
///    server IPs in the UI).
/// Everything is disk / Win32 based; nothing touches Roblox's memory.
/// </summary>
public partial class Form1
{
    private const int StopMacrosHotkeyId = 0x4B34;
    private const uint VkF8 = 0x77;

    private const string PrivacyHidden = "hidden (privacy)";
    private const string PrivacyGlyphOff = ""; // View
    private const string PrivacyGlyphOn = "";  // Hide

    // ---- Macro & Anti-AFK ----
    private MacroEngine? _ytzMacro;
    private bool _ytzStopHotkeyRegistered;
    private volatile bool _ytzAbortMacros;
    private bool _ytzMacroSyncing;

    private CheckBox chkYtzMacroOn = null!;
    private StrapPill pillYtzMacro = null!;
    private StrapSegmented segYtzMacroAction = null!;
    private TextBox txtYtzMacroKey = null!;
    private ComboBox cmbYtzMacroTarget = null!;
    private NumericUpDown nudYtzMacroInterval = null!;
    private NumericUpDown nudYtzMacroJitter = null!;
    private Label lblYtzMacroNext = null!;
    private StrapButton btnYtzMacroRunNow = null!;
    private StrapButton btnYtzMacroStopAll = null!;
    private CheckBox? chkYtzSoloAfk;
    private Label? lblYtzSoloAfk;

    // ---- Webhook alerts ----
    private CheckBox chkYtzHookEnabled = null!;
    private TextBox txtYtzHookUrl = null!;
    private CheckBox chkYtzHookDisconnect = null!;
    private CheckBox chkYtzHookRecovered = null!;
    private CheckBox chkYtzHookGroup = null!;
    private StrapButton btnYtzHookTest = null!;
    private Label lblYtzHookStatus = null!;
    private readonly Dictionary<string, TimeSpan> _ytzUptimeBeforeDrop = new(StringComparer.OrdinalIgnoreCase);

    // ---- Server Browser ----
    private enum YtzServerSort { Smallest, LowestPing }

    private YtzServerSort _ytzServerSort = YtzServerSort.Smallest;
    private bool _ytzServerNotFull;
    private Button btnYtzSrvSmallest = null!;
    private Button btnYtzSrvPing = null!;
    private Button btnYtzSrvNotFull = null!;
    private Button btnYtzSrvCopy = null!;
    private ContextMenuStrip? _ytzServerMenu;

    // ---- Tray + privacy ----
    private ToolStripMenuItem? _ytzTrayLaunchMain;
    private ToolStripMenuItem? _ytzTrayMute;
    private CheckBox chkYtzPrivacy = null!;
    private Label lblYtzPrivacyIcon = null!;

    // =====================================================================
    // Streamer Privacy Mode
    // =====================================================================

    private bool YtzPrivacy => _strapSettings?.StreamerPrivacy == true || PrivacyMode.Active; // v3.0: Privacy Mode hides names too

    /// <summary>"YTZ***" while Streamer Privacy Mode is on; the name itself otherwise.</summary>
    private string YtzName(string? name)
    {
        if (string.IsNullOrEmpty(name) || !YtzPrivacy) return name ?? string.Empty;

        string trimmed = name.Trim();
        return (trimmed.Length <= 3 ? trimmed[..1] : trimmed[..3]) + "***";
    }

    /// <summary>Hides a JobId or server IP while Streamer Privacy Mode is on.</summary>
    private string YtzSecret(string? value)
    {
        if (string.IsNullOrEmpty(value) || value == "--" || !YtzPrivacy) return value ?? string.Empty;
        return PrivacyHidden;
    }

    /// <summary>A session's account (masked); untracked clients keep their "PID 123" label.</summary>
    private string YtzSessionName(ServerSession session) =>
        string.IsNullOrEmpty(session.Alias) ? session.DisplayName : YtzName(session.Alias);

    private void BuildYtzPrivacyControls(StrapCard layoutCard, int top)
    {
        chkYtzPrivacy = AddStrapCheck(layoutCard, "Streamer Privacy Mode (YTZ***, hide JobIds and IPs)", 16, top, 438);
        chkYtzPrivacy.CheckedChanged += (_, _) =>
        {
            if (!_strapLoadingUi) SetYtzPrivacy(chkYtzPrivacy.Checked);
        };
        _strapTips?.SetToolTip(chkYtzPrivacy,
            "While streaming or recording: saved account names show as their first three letters + ***, and JobIds and server IPs are hidden everywhere in the app. Nothing is changed on disk; copy buttons still copy the real value.");

        // Footer quick toggle (eye icon, top right of the sidebar footer).
        lblStrapFootClients.Width = S(150);
        lblYtzPrivacyIcon = new Label
        {
            Name = "lblYtzPrivacyIcon",
            Text = PrivacyGlyphOff,
            Font = new Font("Segoe MDL2 Assets", 11f, FontStyle.Regular, GraphicsUnit.Point),
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(S(170), S(8)),
            Size = new Size(S(30), S(26)),
            ForeColor = StrapPalette.Muted,
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
            Tag = "dynamic"
        };
        lblYtzPrivacyIcon.Click += (_, _) => SetYtzPrivacy(!YtzPrivacy);
        _strapTips?.SetToolTip(lblYtzPrivacyIcon, "Streamer Privacy Mode: click to mask usernames, JobIds and server IPs.");
        pnlStrapFooter.Controls.Add(lblYtzPrivacyIcon);
        lblYtzPrivacyIcon.BringToFront();
    }

    private void SetYtzPrivacy(bool on)
    {
        _strapSettings.StreamerPrivacy = on;
        SaveStrapSettings();
        ApplyYtzPrivacyUi();

        // Redraw every surface that shows names, JobIds or IPs.
        RefreshList(GetSelectedAccount()?.Alias);
        dgvStrapClients?.Rows.Clear();
        RefreshYtzHistory(force: true);
        RenderYtzServers();
        if (IsStrapSoloMode) FillStrapSoloCombos();
        RefreshYtzDiscordComboText();
        RefreshStrapVisiblePage();
        RefreshStrapSidebar();
        RefreshLifetimeStatsIfVisible();

        lblStatus.Text = on
            ? "Streamer Privacy Mode on: usernames are masked and JobIds / server IPs are hidden."
            : "Streamer Privacy Mode off.";
    }

    private void ApplyYtzPrivacyUi()
    {
        bool on = YtzPrivacy;

        if (chkYtzPrivacy != null && chkYtzPrivacy.Checked != on)
        {
            bool loading = _strapLoadingUi;
            _strapLoadingUi = true;
            chkYtzPrivacy.Checked = on;
            _strapLoadingUi = loading;
        }

        if (lblYtzPrivacyIcon != null)
        {
            lblYtzPrivacyIcon.Text = on ? PrivacyGlyphOn : PrivacyGlyphOff;
            lblYtzPrivacyIcon.ForeColor = on ? StrapPalette.Accent : StrapPalette.Muted;
            _strapTips?.SetToolTip(lblYtzPrivacyIcon, on
                ? "Streamer Privacy Mode is ON (names masked, JobIds / IPs hidden). Click to turn it off."
                : "Streamer Privacy Mode: click to mask usernames, JobIds and server IPs.");
        }
    }

    /// <summary>The Discord primary-account combo shows masked names (its items stay real).</summary>
    private void RefreshYtzDiscordComboText()
    {
        if (cmbStrapDiscordPrimary == null) return;

        bool loading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            int index = cmbStrapDiscordPrimary.SelectedIndex;
            cmbStrapDiscordPrimary.SelectedIndex = -1;
            cmbStrapDiscordPrimary.SelectedIndex = index;
        }
        finally
        {
            _strapLoadingUi = loading;
        }
    }

    private void HookYtzDiscordComboFormat()
    {
        cmbStrapDiscordPrimary.FormattingEnabled = true;
        cmbStrapDiscordPrimary.Format += (_, e) =>
        {
            if (e.ListItem is string text && text != StrapPrimaryAuto) e.Value = YtzName(text);
        };
    }

    // =====================================================================
    // Macro & Anti-AFK card (Automation & Watchdog)
    // =====================================================================

    private void BuildYtzMacroCard(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Macro & Anti-AFK",
            "Key-tap loop that beats the 20-min idle kick", YtzScaled(design));

        chkYtzMacroOn = AddStrapCheck(card, "Run the Anti-AFK loop", 16, 58, 210);
        pillYtzMacro = new StrapPill { Location = new Point(S(236), S(59)), Height = S(22) };
        pillYtzMacro.SetState("STOPPED", StrapPalette.Muted);
        card.Controls.Add(pillYtzMacro);

        segYtzMacroAction = new StrapSegmented
        {
            Location = new Point(S(16), S(90)),
            Size = new Size(S(design.Width - 32), S(32))
        };
        segYtzMacroAction.SetItems(new[] { "Jump", "W/S Tap", "Custom" }, 0);
        card.Controls.Add(segYtzMacroAction);

        AddStrapLabel(card, "Key", 16, 138, 36, muted: true);
        txtYtzMacroKey = new TextBox
        {
            Location = new Point(S(54), S(134)),
            Width = S(70),
            Font = StrapFonts.Body,
            MaxLength = MacroBroadcaster.MaxMacroLength,
            PlaceholderText = "E"
        };
        StyleStrapInput(txtYtzMacroKey);
        card.Controls.Add(txtYtzMacroKey);

        AddStrapLabel(card, "Target", 136, 138, 48, muted: true);
        cmbYtzMacroTarget = AddStrapCombo(card, 186, 134, design.Width - 202, "All Roblox Clients", "Alts Only", "Main Only");

        AddStrapLabel(card, "Every", 16, 176, 46, muted: true);
        nudYtzMacroInterval = AddStrapNumeric(card, 64, 172, 70, MacroEngine.MinIntervalSeconds, MacroEngine.MaxIntervalSeconds, 300);
        AddStrapLabel(card, "s  ±", 138, 176, 32, muted: true);
        nudYtzMacroJitter = AddStrapNumeric(card, 172, 172, 60, 0, MacroEngine.MaxJitterSeconds, 30);
        AddStrapLabel(card, "s jitter", 236, 176, design.Width - 252, muted: true);

        lblYtzMacroNext = AddStrapLabel(card, "Stopped.", 16, 208, design.Width - 32, muted: true, StrapFonts.Small, height: 36);
        lblYtzMacroNext.Tag = "dynamic";

        btnYtzMacroRunNow = AddStrapButton(card, "Run Now", 16, 250, 110, StrapButton.ButtonKind.Secondary);
        btnYtzMacroStopAll = AddStrapButton(card, "Stop All Macros (F8)", 136, 250, design.Width - 152, StrapButton.ButtonKind.Danger);

        chkYtzMacroOn.CheckedChanged += (_, _) => YtzMacroToggle(chkYtzMacroOn.Checked);
        segYtzMacroAction.SelectedIndexChanged += (_, _) => YtzMacroSettingsChanged();
        txtYtzMacroKey.TextChanged += (_, _) => YtzMacroSettingsChanged();
        cmbYtzMacroTarget.SelectedIndexChanged += (_, _) => YtzMacroSettingsChanged();
        nudYtzMacroInterval.ValueChanged += (_, _) => YtzMacroSettingsChanged();
        nudYtzMacroJitter.ValueChanged += (_, _) => YtzMacroSettingsChanged();
        btnYtzMacroRunNow.Click += async (_, _) =>
        {
            if (_ytzMacro == null) return;
            _ytzAbortMacros = false;
            await _ytzMacro.RunNowAsync();
        };
        btnYtzMacroStopAll.Click += (_, _) => StopAllYtzMacros("button");

        _strapTips?.SetToolTip(segYtzMacroAction,
            "Jump taps Space. W/S Tap holds W then S for ~0.1 s (a tiny step there and back). Custom sends the Key box.");
        _strapTips?.SetToolTip(txtYtzMacroKey,
            "Custom key: a letter, digit, F1-F12, SPACE, ENTER, TAB or ESC, or macro text with tokens such as {KEY:E}{WAIT:200}{KEY:Q}.");
        _strapTips?.SetToolTip(cmbYtzMacroTarget,
            "All Roblox Clients, only alts (everything except the Main client), or only the Main client.");
        _strapTips?.SetToolTip(nudYtzMacroJitter,
            "Random ± seconds on every wait (at most half the interval), so the timing never looks robotic.");
        _strapTips?.SetToolTip(btnYtzMacroStopAll,
            "Stops this loop and aborts any macro that is sending right now. Works anywhere with F8.");
        _strapTips?.SetToolTip(chkYtzMacroOn,
            "Each window is brought to the front for a moment, gets the key press (SendInput) and focus returns to what you were using. Clients still booting are skipped.");
    }

    /// <summary>Solo Home quick toggle (Current Session card).</summary>
    private void BuildYtzSoloAfkToggle(StrapCard sessionCard)
    {
        chkYtzSoloAfk = AddStrapCheck(sessionCard, "Anti-AFK loop", 16, 204, 150);
        lblYtzSoloAfk = AddStrapLabel(sessionCard, "Off", 170, 207, 284, muted: true, StrapFonts.Small);
        lblYtzSoloAfk.Tag = "dynamic";
        chkYtzSoloAfk.CheckedChanged += (_, _) => YtzMacroToggle(chkYtzSoloAfk.Checked);
        _strapTips?.SetToolTip(chkYtzSoloAfk,
            "Taps a key on your Roblox window every few minutes (with jitter) so you are not kicked for idling. F8 stops it anywhere.");
    }

    private void StartYtzPhase8()
    {
        _ytzMacro = new MacroEngine(YtzMainPids, () => WindowArranger.GetRobloxPids());
        _ytzMacro.StateChanged += (_, _) =>
        {
            if (!IsDisposed) RefreshYtzMacroUi();
        };

        LoadYtzMacroSettings();
        RegisterYtzStopHotkey();
        LoadYtzWebhookCard();
        BuildYtzTrayMenu();
        HookYtzDiscordComboFormat();
        ApplyYtzPrivacyUi();
        RefreshYtzMacroUi();
    }

    private void StopYtzPhase8()
    {
        _ytzMacro?.Stop();

        if (_ytzStopHotkeyRegistered && IsHandleCreated)
        {
            UnregisterHotKey(Handle, StopMacrosHotkeyId);
        }

        _ytzStopHotkeyRegistered = false;
    }

    private void LoadYtzMacroSettings()
    {
        if (_ytzMacro == null) return;

        StrapSettings s = _strapSettings;
        _ytzMacro.Action = Enum.TryParse(s.MacroAction, out AfkAction action) ? action : AfkAction.Jump;
        _ytzMacro.Target = Enum.TryParse(s.MacroTarget, out AfkTarget target) ? target : AfkTarget.All;
        _ytzMacro.CustomKey = string.IsNullOrWhiteSpace(s.MacroCustomKey) ? "E" : s.MacroCustomKey;
        _ytzMacro.IntervalSeconds = s.MacroIntervalSeconds;
        _ytzMacro.JitterSeconds = s.MacroJitterSeconds;

        _ytzMacroSyncing = true;
        try
        {
            segYtzMacroAction.SetSelectedSilently((int)_ytzMacro.Action);
            txtYtzMacroKey.Text = _ytzMacro.CustomKey;
            cmbYtzMacroTarget.SelectedIndex = (int)_ytzMacro.Target;
            nudYtzMacroInterval.Value = _ytzMacro.IntervalSeconds;
            nudYtzMacroJitter.Value = Math.Clamp(_ytzMacro.JitterSeconds, (int)nudYtzMacroJitter.Minimum, (int)nudYtzMacroJitter.Maximum);
        }
        finally
        {
            _ytzMacroSyncing = false;
        }
    }

    private void YtzMacroSettingsChanged()
    {
        if (_ytzMacroSyncing || _ytzMacro == null) return;

        _ytzMacro.Action = (AfkAction)Math.Clamp(segYtzMacroAction.SelectedIndex, 0, 2);
        _ytzMacro.Target = (AfkTarget)Math.Clamp(cmbYtzMacroTarget.SelectedIndex, 0, 2);
        _ytzMacro.CustomKey = txtYtzMacroKey.Text.Trim();
        _ytzMacro.IntervalSeconds = (int)nudYtzMacroInterval.Value;
        _ytzMacro.JitterSeconds = (int)nudYtzMacroJitter.Value;

        _strapSettings.MacroAction = _ytzMacro.Action.ToString();
        _strapSettings.MacroTarget = _ytzMacro.Target.ToString();
        _strapSettings.MacroCustomKey = _ytzMacro.CustomKey;
        _strapSettings.MacroIntervalSeconds = _ytzMacro.IntervalSeconds;
        _strapSettings.MacroJitterSeconds = _ytzMacro.JitterSeconds;
        SaveStrapSettings();
        RefreshYtzMacroUi();
    }

    private void YtzMacroToggle(bool on)
    {
        if (_ytzMacroSyncing || _ytzMacro == null) return;

        if (on)
        {
            _ytzAbortMacros = false;
            _ytzMacro.Start();
            lblStatus.Text = $"Anti-AFK loop on: {MacroEngine.DescribeAction(_ytzMacro.Action)} to {MacroEngine.DescribeTarget(_ytzMacro.Target)} " +
                             $"every {_ytzMacro.IntervalSeconds} s ± {Math.Min(_ytzMacro.JitterSeconds, _ytzMacro.IntervalSeconds / 2)} s. F8 stops it.";
        }
        else
        {
            _ytzMacro.Stop("Stopped.");
            lblStatus.Text = "Anti-AFK loop off.";
        }

        RefreshYtzMacroUi();
    }

    /// <summary>F8, the card button and the tray: stops the loop and aborts sends in progress.</summary>
    private void StopAllYtzMacros(string source)
    {
        _ytzAbortMacros = true;
        bool wasRunning = _ytzMacro?.Running == true;
        _ytzMacro?.Stop("Stopped by Stop All Macros (" + source + ").");
        RefreshYtzMacroUi();

        lblStatus.Text = wasRunning || _macroRunning
            ? "Stop All Macros: the Anti-AFK loop is off and macros in progress were aborted."
            : "Stop All Macros: nothing was running.";
    }

    private void RegisterYtzStopHotkey()
    {
        if (!IsHandleCreated) return;

        _ytzStopHotkeyRegistered = RegisterHotKey(Handle, StopMacrosHotkeyId, MOD_NOREPEAT, VkF8);
        if (!_ytzStopHotkeyRegistered)
        {
            btnYtzMacroStopAll.Text = "Stop All Macros";
            _strapTips?.SetToolTip(btnYtzMacroStopAll,
                "F8 could not be registered (another program, or the Kill Switch / Macro hotkey, uses it). This button still stops everything.");
        }
    }

    /// <summary>Called from WndProc for WM_HOTKEY.</summary>
    private bool HandleYtzHotkey(int id)
    {
        if (HandleYtzHudHotkey(id)) return true; // v1.4: F9 = HUD overlay on/off.
        if (id != StopMacrosHotkeyId) return false;
        StopAllYtzMacros("F8");
        return true;
    }

    private void RefreshYtzMacroUi()
    {
        MacroEngine? engine = _ytzMacro;
        if (engine == null || lblYtzMacroNext == null) return;

        _ytzMacroSyncing = true;
        try
        {
            if (chkYtzMacroOn.Checked != engine.Running) chkYtzMacroOn.Checked = engine.Running;
            if (chkYtzSoloAfk != null && chkYtzSoloAfk.Checked != engine.Running) chkYtzSoloAfk.Checked = engine.Running;
        }
        finally
        {
            _ytzMacroSyncing = false;
        }

        bool custom = engine.Action == AfkAction.CustomKey;
        txtYtzMacroKey.Enabled = custom;

        string next;
        if (engine.Busy)
        {
            pillYtzMacro.SetState("SENDING", StrapPalette.Blue);
            next = "Sending " + MacroEngine.DescribeAction(engine.Action) + "…";
        }
        else if (engine.Running)
        {
            int seconds = engine.SecondsUntilNext;
            pillYtzMacro.SetState("RUNNING", StrapPalette.Emerald);
            next = $"Next {MacroEngine.DescribeAction(engine.Action)} in {seconds / 60}:{seconds % 60:00} → {MacroEngine.DescribeTarget(engine.Target)}";
        }
        else
        {
            pillYtzMacro.SetState("STOPPED", StrapPalette.Muted);
            next = "Stopped";
        }

        lblYtzMacroNext.Text = next + "\n" + engine.LastResult;
        lblYtzMacroNext.ForeColor = engine.Running ? StrapPalette.Text : StrapPalette.Muted;

        if (lblYtzSoloAfk != null)
        {
            lblYtzSoloAfk.Text = engine.Running
                ? (engine.Busy ? "sending…" : $"next {MacroEngine.DescribeAction(engine.Action).ToLowerInvariant()} in {engine.SecondsUntilNext / 60}:{engine.SecondsUntilNext % 60:00}")
                : "Off  ·  F8 stops all macros";
        }
    }

    /// <summary>Every second from the strap UI timer (also while hidden in the tray).</summary>
    private void TickYtzPhase8()
    {
        _ytzMacro?.Tick();

        if (!_hiddenInTray && Visible && WindowState != FormWindowState.Minimized) RefreshYtzMacroUi();
    }

    // =====================================================================
    // Discord Webhook Alerts card (Sessions & Discord)
    // =====================================================================

    private void BuildYtzWebhookCard(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Discord Webhook Alerts",
            "Rich embeds for disconnects, recoveries and group launches. Never cookies or tokens.", YtzScaled(design));

        chkYtzHookEnabled = AddStrapCheck(card, "Send alerts", 16, 58, 136);
        txtYtzHookUrl = new TextBox
        {
            Location = new Point(S(160), S(56)),
            Width = S(440),
            Font = StrapFonts.Body,
            PlaceholderText = "https://discord.com/api/webhooks/…",
            UseSystemPasswordChar = true
        };
        StyleStrapInput(txtYtzHookUrl);
        card.Controls.Add(txtYtzHookUrl);
        StrapButton save = AddStrapButton(card, "Save URL", 612, 52, 110, StrapButton.ButtonKind.Secondary);
        btnYtzHookTest = AddStrapButton(card, "Test Webhook", 732, 52, 204);

        chkYtzHookDisconnect = AddStrapCheck(card, "Disconnect / freeze", 16, 96, 200);
        chkYtzHookRecovered = AddStrapCheck(card, "Auto-Rejoin recovered", 226, 96, 210);
        chkYtzHookGroup = AddStrapCheck(card, "Group launch finished", 446, 96, 200);
        lblYtzHookStatus = AddStrapLabel(card, string.Empty, 656, 99, 280, muted: true, StrapFonts.Small);
        lblYtzHookStatus.Tag = "dynamic";

        chkYtzHookEnabled.CheckedChanged += (_, _) =>
        {
            if (_strapLoadingUi) return;
            chkWebhookAlerts.Checked = chkYtzHookEnabled.Checked; // Settings tab handler saves it.
            LoadYtzWebhookCard();
        };
        save.Click += (_, _) => SaveYtzWebhookUrl();
        txtYtzHookUrl.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            SaveYtzWebhookUrl();
        };
        txtYtzHookUrl.Enter += (_, _) => txtYtzHookUrl.UseSystemPasswordChar = YtzPrivacy;
        txtYtzHookUrl.Leave += (_, _) => txtYtzHookUrl.UseSystemPasswordChar = true;
        btnYtzHookTest.Click += async (_, _) => await TestYtzWebhookAsync();

        foreach (CheckBox check in new[] { chkYtzHookDisconnect, chkYtzHookRecovered, chkYtzHookGroup })
        {
            check.CheckedChanged += (_, _) =>
            {
                if (_strapLoadingUi) return;
                _strapSettings.WebhookOnDisconnect = chkYtzHookDisconnect.Checked;
                _strapSettings.WebhookOnRecovered = chkYtzHookRecovered.Checked;
                _strapSettings.WebhookOnGroupLaunch = chkYtzHookGroup.Checked;
                SaveStrapSettings();
                _processes.SuppressDisconnectAlert = _strapSettings.WebhookOnDisconnect;
                LoadYtzWebhookCard();
            };
        }

        _strapTips?.SetToolTip(txtYtzHookUrl,
            "The same webhook URL as Schedules & Settings. Shown as dots (it is a secret: anyone with it can post to your channel).");
        _strapTips?.SetToolTip(chkYtzHookDisconnect,
            "A client left the game or was closed by the watchdog (frozen, or no log output for " + ProcessHelper.WatchdogStaleLogSeconds + " s). Includes uptime and reason.");
        _strapTips?.SetToolTip(chkYtzHookRecovered, "Auto-Rejoin brought an account back: uptime before the drop and the downtime.");
        _strapTips?.SetToolTip(chkYtzHookGroup, "A Staggered Group Launch finished: launched, failed and skipped counts.");
    }

    private void LoadYtzWebhookCard()
    {
        if (chkYtzHookEnabled == null) return;

        bool loading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            chkYtzHookEnabled.Checked = _settings.EnableWebhookAlerts;
            if (!txtYtzHookUrl.Focused) txtYtzHookUrl.Text = _settings.DiscordWebhookUrl ?? string.Empty;
            chkYtzHookDisconnect.Checked = _strapSettings.WebhookOnDisconnect;
            chkYtzHookRecovered.Checked = _strapSettings.WebhookOnRecovered;
            chkYtzHookGroup.Checked = _strapSettings.WebhookOnGroupLaunch;
        }
        finally
        {
            _strapLoadingUi = loading;
        }

        _processes.SuppressDisconnectAlert = _strapSettings.WebhookOnDisconnect;

        bool urlOk = WebhookNotifier.IsValidWebhookUrl(_settings.DiscordWebhookUrl);
        (lblYtzHookStatus.Text, lblYtzHookStatus.ForeColor) =
            !_settings.EnableWebhookAlerts ? ("Alerts off.", StrapPalette.Muted)
            : !urlOk ? ("On, but no valid webhook URL yet.", StrapPalette.Amber)
            : ("On: alerts are sent to your channel.", StrapPalette.Emerald);
    }

    private void SaveYtzWebhookUrl()
    {
        string url = txtYtzHookUrl.Text.Trim();

        if (url.Length > 0 && !WebhookNotifier.IsValidWebhookUrl(url))
        {
            lblYtzHookStatus.Text = "Not a Discord webhook URL; not saved.";
            lblYtzHookStatus.ForeColor = StrapPalette.Coral;
            return;
        }

        txtWebhookUrl.Text = url;
        txtWebhookUrl_Leave(txtWebhookUrl, EventArgs.Empty); // Validates, saves settings.json, reconfigures alerts.
        LoadYtzWebhookCard();
    }

    private async Task TestYtzWebhookAsync()
    {
        string url = txtYtzHookUrl.Text.Trim();
        if (url.Length == 0) url = _settings.DiscordWebhookUrl ?? string.Empty;

        if (!WebhookNotifier.IsValidWebhookUrl(url))
        {
            lblYtzHookStatus.Text = "Paste a Discord webhook URL first.";
            lblYtzHookStatus.ForeColor = StrapPalette.Amber;
            txtYtzHookUrl.Focus();
            return;
        }

        btnYtzHookTest.Enabled = false;
        lblYtzHookStatus.Text = "Sending a test embed…";
        lblYtzHookStatus.ForeColor = StrapPalette.Muted;

        try
        {
            string? error = await WebhookNotifier.SendRichAlertAsync(url,
                "✅ " + AppBrand.Name + " test alert",
                "If you can read this, Discord Webhook Alerts work. Real alerts look like this one.",
                WebhookNotifier.ColorRecovered,
                new List<(string, string, bool)>
                {
                    ("Account", YtzName("ExampleAlt"), true),
                    ("Game", "Example Game", true),
                    ("Uptime before drop", "2h 14m", true),
                    ("Downtime", "38s", true),
                    ("Events on", DescribeYtzHookEvents(), false)
                });

            if (IsDisposed) return;

            lblYtzHookStatus.Text = error ?? "Test sent: check your Discord channel.";
            lblYtzHookStatus.ForeColor = error == null ? StrapPalette.Emerald : StrapPalette.Coral;
            lblStatus.Text = error == null ? "Test webhook delivered." : "Test webhook failed: " + error;
        }
        finally
        {
            if (!IsDisposed) btnYtzHookTest.Enabled = true;
        }
    }

    private string DescribeYtzHookEvents()
    {
        var on = new List<string>();
        if (_strapSettings.WebhookOnDisconnect) on.Add("disconnect / freeze");
        if (_strapSettings.WebhookOnRecovered) on.Add("Auto-Rejoin recovered");
        if (_strapSettings.WebhookOnGroupLaunch) on.Add("group launch finished");
        return on.Count == 0 ? "none" : string.Join(", ", on);
    }

    private bool YtzHookReady(bool eventOn) =>
        eventOn && _settings.EnableWebhookAlerts && WebhookNotifier.IsValidWebhookUrl(_settings.DiscordWebhookUrl);

    private void SendYtzHook(string title, string description, int color, List<(string, string, bool)> fields)
    {
        string url = _settings.DiscordWebhookUrl;
        _ = WebhookNotifier.SendRichAlertAsync(url, title, description, color, fields);
    }

    /// <summary>From YtzLogDisconnect: every unexpected exit, once.</summary>
    private void YtzHookDisconnect(TrackedClient client, DisconnectInfo info, bool watchdog, TimeSpan uptime, string game)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(client.Alias)) _ytzUptimeBeforeDrop[client.Alias] = uptime;
            if (!YtzHookReady(_strapSettings.WebhookOnDisconnect)) return;

            string reason = string.IsNullOrWhiteSpace(info.Summary) ? "Unknown" : info.Summary;
            bool rejoin = chkAutoRejoin.Checked && _desiredRunningAliases.Contains(client.Alias);

            SendYtzHook(
                watchdog ? "🧊 Client frozen: closed by the watchdog" : "🔴 Client disconnected",
                watchdog
                    ? $"**{YtzName(client.Alias)}** stopped responding (frozen, or no log output for {ProcessHelper.WatchdogStaleLogSeconds} s) and was closed."
                    : $"**{YtzName(client.Alias)}** left the game.",
                watchdog ? WebhookNotifier.ColorFrozen : (info.IsTaintOrSecurityBlock ? WebhookNotifier.ColorError : WebhookNotifier.ColorWarning),
                new List<(string, string, bool)>
                {
                    ("Account", YtzName(client.Alias), true),
                    ("Game", string.IsNullOrWhiteSpace(game) ? "-" : game, true),
                    ("Uptime", SessionHistoryManager.FormatUptime(uptime), true),
                    ("Reason", reason, false),
                    ("Auto-Rejoin", info.IsTaintOrSecurityBlock ? "Paused (security block)" : rejoin ? "Rejoining" : "Off for this account", true)
                });
        }
        catch
        {
            // Alerts must never break Auto-Rejoin.
        }
    }

    /// <summary>From TickYtzPhase6: an Auto-Rejoin relaunch is tracked again.</summary>
    private void YtzHookRecovered(TrackedClient client, string game, TimeSpan? downtime)
    {
        try
        {
            if (!YtzHookReady(_strapSettings.WebhookOnRecovered)) return;

            string before = _ytzUptimeBeforeDrop.Remove(client.Alias, out TimeSpan up)
                ? SessionHistoryManager.FormatUptime(up)
                : "-";

            SendYtzHook("🟢 Auto-Rejoin recovered a session",
                $"**{YtzName(client.Alias)}** is back online.",
                WebhookNotifier.ColorRecovered,
                new List<(string, string, bool)>
                {
                    ("Account", YtzName(client.Alias), true),
                    ("Game", string.IsNullOrWhiteSpace(game) ? "-" : game, true),
                    ("Server", DescribeYtzMode(client), true),
                    ("Uptime before drop", before, true),
                    ("Downtime", downtime.HasValue ? SessionHistoryManager.FormatUptime(downtime.Value) : "-", true)
                });
        }
        catch
        {
            // Alerts are best effort.
        }
    }

    /// <summary>From LaunchYtzStaggeredAsync once the batch is over.</summary>
    private void YtzHookGroupDone(string description, int launched, int total, int failed, int skipped,
        int alreadyRunning, string? stopReason, IReadOnlyList<string> failures)
    {
        try
        {
            if (!YtzHookReady(_strapSettings.WebhookOnGroupLaunch)) return;

            bool clean = stopReason == null && failed <= 0;
            string title = stopReason != null
                ? "⏹ Staggered group launch stopped"
                : clean ? "🚀 Staggered group launch complete" : "⚠ Staggered group launch finished with failures";

            var fields = new List<(string, string, bool)>
            {
                ("Group", description, true),
                ("Launched", $"{launched} of {total}", true),
                ("Failed", Math.Max(0, failed).ToString(CultureInfo.InvariantCulture), true),
                ("Quarantined", skipped.ToString(CultureInfo.InvariantCulture), true),
                ("Already running", alreadyRunning.ToString(CultureInfo.InvariantCulture), true)
            };

            if (stopReason != null) fields.Add(("Stopped because", stopReason, false));

            if (failures.Count > 0)
            {
                // Aliases are masked in privacy mode; messages come from launch errors (never cookies).
                IEnumerable<string> lines = failures.Take(8).Select(f =>
                {
                    int colon = f.IndexOf(':');
                    return YtzPrivacy && colon > 0 ? YtzName(f[..colon]) + f[colon..] : f;
                });
                fields.Add(("Not launched", string.Join("\n", lines) + (failures.Count > 8 ? $"\n… and {failures.Count - 8} more" : string.Empty), false));
            }

            SendYtzHook(title, "Stagger " + (int)nudYtzStagger.Value + " s between accounts.",
                stopReason != null ? WebhookNotifier.ColorWarning : clean ? WebhookNotifier.ColorRecovered : WebhookNotifier.ColorWarning,
                fields);
        }
        catch
        {
            // Alerts are best effort.
        }
    }

    // =====================================================================
    // Server Browser: quick filters + Copy Join Link
    // =====================================================================

    private void BuildYtzServerFilters()
    {
        int x = dgvServers.Left;
        int y = btnFetchServers.Bottom + S(8);
        int h = btnFetchServers.Height;

        Button NewButton(string text, int width)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(S(width), h),
                UseVisualStyleBackColor = true,
                UseMnemonic = false
            };
            grpServers.Controls.Add(b);
            x += b.Width + S(8);
            return b;
        }

        btnYtzSrvSmallest = NewButton("Smallest Server", 150);
        btnYtzSrvPing = NewButton("Lowest Ping", 130);
        btnYtzSrvNotFull = NewButton("Not Full", 110);
        btnYtzSrvCopy = NewButton("Copy Join Link", 150);
        BuildYtzServerHopButton(); // v1.4: Hop / Snipe menu, laid out and themed with the row.

        int gridTop = y + h + S(8);
        int delta = gridTop - dgvServers.Top;
        if (delta > 0)
        {
            dgvServers.Top = gridTop;
            dgvServers.Height = Math.Max(S(120), dgvServers.Height - delta);
        }

        btnYtzSrvSmallest.Click += (_, _) => { _ytzServerSort = YtzServerSort.Smallest; RenderYtzServers(); };
        btnYtzSrvPing.Click += (_, _) => { _ytzServerSort = YtzServerSort.LowestPing; RenderYtzServers(); };
        btnYtzSrvNotFull.Click += (_, _) => { _ytzServerNotFull = !_ytzServerNotFull; RenderYtzServers(); };
        btnYtzSrvCopy.Click += (_, _) => CopyYtzServer(YtzServerCopy.RobloxLink);

        _ytzServerMenu = new ContextMenuStrip();
        _ytzServerMenu.Items.Add("Copy roblox:// join link", null, (_, _) => CopyYtzServer(YtzServerCopy.RobloxLink));
        _ytzServerMenu.Items.Add("Copy PlaceId + JobId", null, (_, _) => CopyYtzServer(YtzServerCopy.PlaceAndJob));
        _ytzServerMenu.Items.Add("Copy JobId", null, (_, _) => CopyYtzServer(YtzServerCopy.JobId));
        _ytzServerMenu.Opening += (_, _) => ThemeManager.ApplyMenuTheme(_ytzServerMenu, ThemeManager.IsDark);
        dgvServers.ContextMenuStrip = _ytzServerMenu;
        dgvServers.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
            {
                dgvServers.ClearSelection();
                dgvServers.Rows[e.RowIndex].Selected = true;
            }
        };

        var tips = _strapTips;
        tips?.SetToolTip(btnYtzSrvSmallest, "Sort by fewest players first.");
        tips?.SetToolTip(btnYtzSrvPing, "Sort by lowest ping first (servers without a ping go last).");
        tips?.SetToolTip(btnYtzSrvNotFull, "Hide servers that are full.");
        tips?.SetToolTip(btnYtzSrvCopy,
            "Copies roblox://experiences/start?placeId=…&gameInstanceId=… for the selected server (paste it in Quick-Join or the browser). Right-click a row for PlaceId + JobId or the JobId alone.");

        UpdateYtzServerButtons();
    }

    private void UpdateYtzServerButtons()
    {
        btnYtzSrvSmallest.Text = (_ytzServerSort == YtzServerSort.Smallest ? "✓ " : string.Empty) + "Smallest Server";
        btnYtzSrvPing.Text = (_ytzServerSort == YtzServerSort.LowestPing ? "✓ " : string.Empty) + "Lowest Ping";
        btnYtzSrvNotFull.Text = (_ytzServerNotFull ? "✓ " : string.Empty) + "Not Full";
    }

    /// <summary>Fills the grid from _servers with the current sort and filter. Each row's Tag holds the server.</summary>
    private void RenderYtzServers()
    {
        if (btnYtzSrvSmallest == null) return;

        UpdateYtzServerButtons();

        string? selectedJob = SelectedYtzServer()?.JobId;
        IEnumerable<PublicServerInfo> list = _servers;
        if (_ytzServerNotFull) list = list.Where(s => s.MaxPlayers <= 0 || s.Playing < s.MaxPlayers);

        list = _ytzServerSort == YtzServerSort.LowestPing
            ? list.OrderBy(s => s.Ping ?? int.MaxValue).ThenBy(s => s.Playing)
            : list.OrderBy(s => s.Playing).ThenBy(s => s.Ping ?? int.MaxValue);

        List<PublicServerInfo> shown = list.ToList();

        dgvServers.SuspendLayout();
        try
        {
            dgvServers.Rows.Clear();
            foreach (PublicServerInfo server in shown)
            {
                int index = dgvServers.Rows.Add(
                    YtzSecret(server.JobId),
                    $"{server.Playing} / {server.MaxPlayers}",
                    server.Ping?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    server.Fps is double fps ? fps.ToString("0", CultureInfo.InvariantCulture) : "-");
                dgvServers.Rows[index].Tag = server;

                if (server.JobId == selectedJob)
                {
                    dgvServers.ClearSelection();
                    dgvServers.Rows[index].Selected = true;
                }
            }
        }
        finally
        {
            dgvServers.ResumeLayout();
        }

        if (_servers.Count > 0)
        {
            string order = _ytzServerSort == YtzServerSort.LowestPing ? "lowest ping first" : "smallest first";
            lblServerStatus.Text = $"{shown.Count} of {_servers.Count} server(s), {order}" + (_ytzServerNotFull ? ", not full." : ".");
        }
    }

    private PublicServerInfo? SelectedYtzServer()
    {
        if (dgvServers.SelectedRows.Count == 0) return null;
        return dgvServers.SelectedRows[0].Tag as PublicServerInfo;
    }

    private enum YtzServerCopy { RobloxLink, PlaceAndJob, JobId }

    private void CopyYtzServer(YtzServerCopy kind)
    {
        PublicServerInfo? server = SelectedYtzServer();
        if (server == null || !long.TryParse(_serversPlaceId, NumberStyles.None, CultureInfo.InvariantCulture, out long placeId) || placeId <= 0)
        {
            lblServerStatus.Text = "Fetch the servers and select one first.";
            return;
        }

        string place = placeId.ToString(CultureInfo.InvariantCulture);
        string text = kind switch
        {
            YtzServerCopy.PlaceAndJob => place + " " + server.JobId,
            YtzServerCopy.JobId => server.JobId,
            _ => "roblox://experiences/start?placeId=" + place + "&gameInstanceId=" + server.JobId
        };

        try
        {
            Clipboard.SetText(text);
            lblStatus.Text = kind switch
            {
                YtzServerCopy.PlaceAndJob => "Copied PlaceId + JobId (paste it into Quick-Join).",
                YtzServerCopy.JobId => "Copied the JobId.",
                _ => "Copied the roblox:// join link (paste it into Quick-Join or a browser)."
            };
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not copy: " + ex.Message;
        }
    }

    // =====================================================================
    // Tray quick actions
    // =====================================================================

    private void BuildYtzTrayMenu()
    {
        menuRestore.Text = "Show " + AppBrand.Name;
        menuRestore.Font = new Font(menuRestore.Font, FontStyle.Bold);

        _ytzTrayLaunchMain = new ToolStripMenuItem("Launch Main", null, (_, _) => YtzTrayLaunchMain());
        var tile = new ToolStripMenuItem("Tile Windows (Main + Side Alts)", null, async (_, _) => await YtzArrangeAsync(WindowLayout.MainSideAlts));
        _ytzTrayMute = new ToolStripMenuItem("Auto-Mute Alts", null, (_, _) =>
        {
            chkYtzAutoMute.Checked = !chkYtzAutoMute.Checked; // Its handler saves and applies.
            if (IsStrapSoloMode) lblStatus.Text += "  (Paused in Solo Strap; it applies in Multi-Alt Manager.)";
        });
        var stop = new ToolStripMenuItem("Stop All Macros (F8)", null, (_, _) => StopAllYtzMacros("tray"));

        trayMenu.Items.Clear();
        trayMenu.Items.AddRange(new ToolStripItem[]
        {
            menuRestore,
            new ToolStripSeparator(),
            _ytzTrayLaunchMain,
            tile,
            _ytzTrayMute,
            stop,
            new ToolStripSeparator(),
            menuCloseAll,
            new ToolStripSeparator(),
            menuExit
        });

        trayMenu.Opening += (_, _) =>
        {
            _ytzTrayMute.Checked = chkYtzAutoMute.Checked;
            _ytzTrayMute.Text = IsStrapSoloMode ? "Auto-Mute Alts (Multi-Alt only)" : "Auto-Mute Alts";
            _ytzTrayLaunchMain.Enabled = !_launchRunning && !_groupActionRunning && !_killing;

            SavedAccount? main = _accounts.FirstOrDefault(a => a.IsMain);
            _ytzTrayLaunchMain.Text = IsStrapSoloMode && StrapSoloAccount == null
                ? "Launch Roblox (default client)"
                : main == null ? "Launch Main (no Main set)" : "Launch Main  ·  " + YtzName(main.Alias);
            stop.Enabled = _ytzMacro?.Running == true || _macroRunning;

            ThemeManager.ApplyMenuTheme(trayMenu, ThemeManager.IsDark);
        };
    }

    private void YtzTrayLaunchMain()
    {
        if (_launchRunning || _groupActionRunning || _killing) return;

        // Solo Strap: exactly what Launch Roblox on Home does. Multi-Alt: the Launcher's Launch Main.
        if (IsStrapSoloMode) BtnStrapSoloLaunch_Click(this, EventArgs.Empty);
        else btnLaunchMain_Click(this, EventArgs.Empty);
    }
}
