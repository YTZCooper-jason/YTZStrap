// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.0: Solo Pro, Low-Latency Engine &amp; Presets.
/// - Presets tab (both modes): Pure Performance &amp; Low Latency (Competitive Pro), Potato Mode for
///   All Alts, Maximum Graphics, AFK Grind &amp; Auto-Recovery, Clean Vanilla Safe Mode and Laptop &amp;
///   Battery Saver, with a "Current Preset" pill here and on Solo Home.
/// - Low Latency &amp; Network page: Solo Game Boost, the live TCP ping and server age, the DNS
///   benchmark and the read-only Windows network check.
/// - Solo Home: Solo Game Boost switch, Reconnect Server, the current-preset pill.
/// Presets set controls (each saves and applies through its own handler, as a click would); files
/// are written by the next launch's pre-launch hooks, so a running game is never touched.
/// </summary>
public partial class Form1
{
    private enum YtzProPreset
    {
        CompetitivePro,
        PotatoAlts,
        MaxGraphics,
        AfkGrind,
        CleanVanilla,
        LaptopSaver
    }

    private sealed record YtzPresetCard(YtzProPreset Preset, string Title, string Subtitle, string ShortName, string[] Tags, string Description);

    private static readonly YtzPresetCard[] YtzPresetCards =
    {
        new(YtzProPreset.CompetitivePro, "Pure Performance & Low Latency", "Competitive Pro: the lowest input lag", "COMPETITIVE PRO",
            new[] { "LOW LATENCY", "SOLO BOOST" },
            "Solo Game Boost (High priority, no power throttling, 1 ms timer), the Competitive Clean flags (D3D11, no MSAA, no grass) with Voxel lighting, " +
            "the Pure Void Black sky, a crisp neon Shift-Lock crosshair and Competitive Clarity audio cues."),
        new(YtzProPreset.PotatoAlts, "Potato Mode for All Alts", "Multi-account farm saver", "POTATO ALTS",
            new[] { "ALTS ONLY", "LOW RAM" },
            "Every Alt / Farm launch gets Potato textures and the minimal Multi-Alt Potato flags, Auto Eco-Purge (400 MB cap, Efficiency Mode, Eco cores), " +
            "muted background alts and 2x2 / grid tiling after a group launch. Your Main / Solo account stays at full speed."),
        new(YtzProPreset.MaxGraphics, "Maximum Graphics & Visuals", "Ultra Showcase", "ULTRA GRAPHICS",
            new[] { "ULTRA", "SHOWCASE" },
            "Full-resolution textures (Potato off), the Ultra Visuals flags with Future lighting and Ultra textures, the Midnight Nebula sky, " +
            "YTZ Gold UI & logo sync, and Solo Game Boost so heavy maps and shaders stay smooth."),
        new(YtzProPreset.AfkGrind, "AFK Grind & Auto-Recovery", "24/7 farm", "AFK GRIND",
            new[] { "24/7", "AUTO-RECOVERY" },
            "Anti-AFK jump loop with random jitter, Auto-Rejoin after disconnects or freezes, the frozen-game watchdog, " +
            "a Scheduled Memory-Leak Refresh (Auto-Cycle) every 240 minutes, and muted background alts."),
        new(YtzProPreset.CleanVanilla, "Clean Vanilla Safe Mode", "Stock experience", "SAFE VANILLA",
            new[] { "SAFE", "VANILLA" },
            "Vanilla textures, Roblox's own sky, fonts, crosshair and sounds, and strict allowlist-only FastFlags with no pack. " +
            "Your YTZ Gold UI theme and " + AppBrand.Name + " window names stay on."),
        new(YtzProPreset.LaptopSaver, "Laptop & Battery Saver", "Cooler, quieter, longer battery", "LAPTOP SAVER",
            new[] { "BATTERY", "QUIET" },
            "A 60 FPS cap, Voxel lighting and balanced textures, Solo Game Boost off (no High priority or 1 ms timer drawing power) " +
            "and Auto Eco-Purge on, so a laptop runs cooler and lasts longer on battery.")
    };

    private TabPage tabYtzPresets = null!;
    private TabPage tabYtzLatency = null!;
    private StrapPill pillYtzPresetCurrent = null!;
    private Label lblYtzPresetsNote = null!;
    private readonly Dictionary<YtzProPreset, StrapPill> _ytzPresetStatus = new();
    private StrapPill? pillYtzSoloPreset;
    private CheckBox chkYtzSoloBoost = null!;
    private StrapButton? btnYtzReconnect;
    private ComboBox? cmbYtzHudOpacity;
    private ComboBox? cmbYtzHudScale;

    // Low Latency & Network page.
    private CheckBox chkYtzBoostPage = null!;
    private StrapPill pillYtzBoost = null!;
    private Label lblYtzBoostPriority = null!;
    private Label lblYtzBoostTimer = null!;
    private Label lblYtzBoostTrim = null!;
    private StrapPill pillYtzPing = null!;
    private Label lblYtzPingServer = null!;
    private Label lblYtzPingLive = null!;
    private Label lblYtzPingAvg = null!;
    private Label lblYtzPingAge = null!;
    private Label lblYtzPingNote = null!;
    private StrapButton btnYtzPingNow = null!;
    private StrapButton btnYtzDns = null!;
    private StrapPill pillYtzDns = null!;
    private readonly List<Label> _ytzDnsRows = new();
    private Label lblYtzDnsBest = null!;
    private Label lblYtzNetCheck = null!;
    private StrapPill pillYtzNet = null!;

    private SoloBoostEngine? _ytzBoost;
    private LivePingMonitor? _ytzLivePing;
    private System.Threading.Timer? _ytzBoostTimer;
    private System.Windows.Forms.Timer? _ytzV20UiTimer;
    private readonly Dictionary<string, (DateTime? FirstUtc, DateTime CheckedUtc)> _ytzJobHistory = new(StringComparer.OrdinalIgnoreCase);
    private bool _ytzDnsBusy;
    private bool _ytzNetChecked;
    private bool _ytzReconnectBusy;

    // =====================================================================
    // Build (BuildStrapShell, before the layout snapshot)
    // =====================================================================

    private void BuildYtzV20Pages()
    {
        BuildYtzPresetsPage();
        BuildYtzLatencyPage();
        BuildYtzSoloHomeV20();
    }

    private void BuildYtzPresetsPage()
    {
        tabYtzPresets = NewStrapPage("tabYtzPresets", "Presets");

        StrapCard head = NewStrapCard(tabYtzPresets, "Current Preset",
            "One click sets many settings at once. Every setting stays yours to change afterwards.", YtzScaled(new Rectangle(16, 12, 952, 70)));
        pillYtzPresetCurrent = new StrapPill { Location = new Point(S(700), S(16)), Height = S(22) };
        pillYtzPresetCurrent.SetState("NONE YET", StrapPalette.Muted);
        head.Controls.Add(pillYtzPresetCurrent);
        lblYtzPresetsNote = AddStrapLabel(head, string.Empty, 520, 40, 416, muted: true, StrapFonts.Small);
        lblYtzPresetsNote.Tag = "dynamic";
        lblYtzPresetsNote.UseMnemonic = false;
        lblYtzPresetsNote.TextAlign = ContentAlignment.MiddleRight;

        const int width = 309, height = 278, gap = 12, top = 94;
        for (int i = 0; i < YtzPresetCards.Length; i++)
        {
            YtzPresetCard p = YtzPresetCards[i];
            int x = 16 + (i % 3) * (width + gap);
            int y = top + (i / 3) * (height + gap);
            StrapCard card = NewStrapCard(tabYtzPresets, p.Title, p.Subtitle, YtzScaled(new Rectangle(x, y, width, height)));
            card.Name = "cardYtzPreset" + p.Preset;

            var tags = new StrapPillRow { Location = new Point(S(16), S(60)), Size = new Size(S(277), S(24)) };
            tags.SetPills(p.Tags.Select((t, n) => (t, n == 0 ? StrapPalette.Accent : StrapPalette.Blue)));
            card.Controls.Add(tags);

            Label description = AddStrapLabel(card, p.Description, 16, 92, 277, muted: true, StrapFonts.Small, height: 124);
            description.UseMnemonic = false;

            var status = new StrapPill { Location = new Point(S(16), S(232)), Height = S(22) };
            status.SetState("READY", StrapPalette.Muted);
            card.Controls.Add(status);
            _ytzPresetStatus[p.Preset] = status;

            StrapButton apply = AddStrapButton(card, "Apply Preset", 150, 226, 143);
            YtzProPreset preset = p.Preset;
            apply.Click += async (_, _) => await ApplyYtzProPresetAsync(preset);
            _strapTips?.SetToolTip(apply, p.Title + ": " + p.Description);
        }
    }

    private void BuildYtzLatencyPage()
    {
        tabYtzLatency = NewStrapPage("tabYtzLatency", "Low Latency & Network");

        // ---- Solo Game Boost ----
        StrapCard boost = NewStrapCard(tabYtzLatency, "Solo Game Boost",
            "Your Solo / Main game at full speed while it runs (never alts)", YtzScaled(new Rectangle(16, 12, 470, 300)));
        chkYtzBoostPage = AddStrapCheck(boost, "Solo Game Boost", 16, 58, 200);
        pillYtzBoost = new StrapPill { Location = new Point(S(232), S(59)), Height = S(22) };
        pillYtzBoost.SetState("READY", StrapPalette.Muted);
        boost.Controls.Add(pillYtzBoost);

        string[] boostKeys = { "Priority", "1 ms timer", "Memory" };
        for (int i = 0; i < boostKeys.Length; i++) AddStrapLabel(boost, boostKeys[i], 16, 96 + i * 26, 100, muted: true);
        lblYtzBoostPriority = AddStrapLabel(boost, "--", 120, 96, 334);
        lblYtzBoostTimer = AddStrapLabel(boost, "--", 120, 122, 334);
        lblYtzBoostTrim = AddStrapLabel(boost, "--", 120, 148, 334);
        foreach (Label l in new[] { lblYtzBoostPriority, lblYtzBoostTimer, lblYtzBoostTrim }) l.Tag = "dynamic";

        Label boostNote = AddStrapLabel(boost,
            "High priority and no Windows power throttling (EcoQoS) for the game process, a 1 ms Windows timer while it runs " +
            "(released when it closes), and one gentle memory trim 25 s after launch, never mid-game. Windows process settings only: " +
            "Roblox's memory and network traffic are never touched.",
            16, 184, 438, muted: true, StrapFonts.Small, height: 100);
        boostNote.UseMnemonic = false;

        // ---- Live Server Ping ----
        StrapCard ping = NewStrapCard(tabYtzLatency, "Live Server Ping",
            "Your real round trip to the game server you are in", YtzScaled(new Rectangle(498, 12, 470, 300)));
        pillYtzPing = new StrapPill { Location = new Point(S(16), S(59)), Height = S(22) };
        pillYtzPing.SetState("NO SESSION", StrapPalette.Muted);
        ping.Controls.Add(pillYtzPing);

        string[] pingKeys = { "Server", "Your ping", "Server avg", "Server age" };
        for (int i = 0; i < pingKeys.Length; i++) AddStrapLabel(ping, pingKeys[i], 16, 96 + i * 26, 100, muted: true);
        lblYtzPingServer = AddStrapLabel(ping, "--", 120, 96, 334);
        lblYtzPingLive = AddStrapLabel(ping, "--", 120, 122, 334);
        lblYtzPingAvg = AddStrapLabel(ping, "--", 120, 148, 334);
        lblYtzPingAge = AddStrapLabel(ping, "--", 120, 174, 334);
        foreach (Label l in new[] { lblYtzPingServer, lblYtzPingLive, lblYtzPingAvg, lblYtzPingAge }) l.Tag = "dynamic";

        btnYtzPingNow = AddStrapButton(ping, "Ping Now", 16, 246, 130, StrapButton.ButtonKind.Secondary);
        btnYtzPingNow.Click += async (_, _) => await PingYtzNowAsync();
        lblYtzPingNote = AddStrapLabel(ping, "A TCP handshake to the server every 5 s (1.5 s timeout), off the UI thread.",
            158, 242, 296, muted: true, StrapFonts.Small, height: 42);
        lblYtzPingNote.Tag = "dynamic";

        // ---- DNS benchmark ----
        StrapCard dns = NewStrapCard(tabYtzLatency, "DNS Latency Benchmark",
            "Which DNS answers Roblox's servers fastest on your connection", YtzScaled(new Rectangle(16, 324, 470, 338)));
        btnYtzDns = AddStrapButton(dns, "Run DNS Benchmark", 16, 56, 190);
        btnYtzDns.Click += async (_, _) => await RunYtzDnsBenchmarkAsync();
        pillYtzDns = new StrapPill { Location = new Point(S(220), S(62)), Height = S(22) };
        pillYtzDns.SetState("NOT RUN", StrapPalette.Muted);
        dns.Controls.Add(pillYtzDns);

        for (int i = 0; i < 4; i++)
        {
            Label row = AddStrapLabel(dns, i == 0 ? "Press Run DNS Benchmark: 6 lookups of Roblox host names per DNS server." : string.Empty, 16, 104 + i * 26, 438);
            row.Tag = "dynamic";
            _ytzDnsRows.Add(row);
        }

        lblYtzDnsBest = AddStrapLabel(dns,
            "To switch DNS: Windows Settings > Network & internet > your connection > Hardware properties > DNS server assignment > Edit > Manual, " +
            "then enter the fastest address. YTZStrap never changes it for you.",
            16, 216, 438, muted: true, StrapFonts.Small, height: 106);
        lblYtzDnsBest.Tag = "dynamic";
        lblYtzDnsBest.UseMnemonic = false;

        // ---- Windows network check ----
        StrapCard net = NewStrapCard(tabYtzLatency, "Windows Network Check",
            "Read only: shows what Windows does with game traffic", YtzScaled(new Rectangle(498, 324, 470, 338)));
        StrapButton netCheck = AddStrapButton(net, "Check Again", 16, 56, 150, StrapButton.ButtonKind.Secondary);
        netCheck.Click += async (_, _) => await RunYtzNetworkCheckAsync();
        pillYtzNet = new StrapPill { Location = new Point(S(180), S(62)), Height = S(22) };
        pillYtzNet.SetState("NOT CHECKED", StrapPalette.Muted);
        net.Controls.Add(pillYtzNet);
        lblYtzNetCheck = AddStrapLabel(net, "Open this page to check.", 16, 100, 438, muted: true, StrapFonts.Small, height: 222);
        lblYtzNetCheck.Tag = "dynamic";
        lblYtzNetCheck.UseMnemonic = false;

        chkYtzBoostPage.Checked = _strapSettings.SoloGameBoost;
        chkYtzBoostPage.CheckedChanged += (_, _) => SetYtzSoloBoost(chkYtzBoostPage.Checked);
        _strapTips?.SetToolTip(chkYtzBoostPage,
            "On by default. Only for Solo / Main clients started by " + AppBrand.Name + "; alts are never boosted. Off restores Normal priority right away.");

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (tabMain.SelectedTab == tabYtzLatency && !_ytzNetChecked) await RunYtzNetworkCheckAsync();
        };
    }

    /// <summary>Solo Home: Reconnect Server in the launch row, the boost switch, the current-preset pill.</summary>
    private void BuildYtzSoloHomeV20()
    {
        StrapCard? launch = tabStrapSoloHome?.Controls.OfType<StrapCard>().FirstOrDefault(c => c.Title == "Launch Roblox");
        if (launch != null)
        {
            // Launch | Reconnect Server | Hop to New Server | Join Smallest | region | Snipe
            btnStrapSoloLaunch.Width = S(180);
            btnYtzReconnect = AddStrapButton(launch, "Reconnect Server", 204, 136, 144, StrapButton.ButtonKind.Secondary);
            btnYtzReconnect.Height = S(46);
            btnYtzReconnect.Click += async (_, _) => await ReconnectYtzServerAsync();
            _strapTips?.SetToolTip(btnYtzReconnect,
                "Rejoins the exact server (PlaceId + JobId) of your current or last session: after a disconnect, or for a quick client refresh mid-match. " +
                "A client of the same account that is still open is closed first.");

            // The current-preset pill: the right end of the note row under the launch buttons.
            lblStrapSoloNote.Width = S(700);
            pillYtzSoloPreset = new StrapPill { Location = new Point(S(740), S(188)), Height = S(22) };
            pillYtzSoloPreset.SetState("NO PRESET", StrapPalette.Muted);
            launch.Controls.Add(pillYtzSoloPreset);
            _strapTips?.SetToolTip(pillYtzSoloPreset, "The preset applied last (Presets page).");
        }

        chkYtzSoloBoost.Checked = _strapSettings.SoloGameBoost;
        chkYtzSoloBoost.CheckedChanged += (_, _) => SetYtzSoloBoost(chkYtzSoloBoost.Checked);
        _strapTips?.SetToolTip(chkYtzSoloBoost,
            "Solo Game Boost: High priority, no power throttling and a 1 ms Windows timer for your Solo game while it runs, plus one memory trim 25 s after launch.");
    }

    // =====================================================================
    // Start (StartYtzPhase9) / ticks
    // =====================================================================

    private void StartYtzV20(string dataFolder)
    {
        ServerAgeTracker.Initialize(dataFolder);

        _ytzBoost = new SoloBoostEngine { Enabled = _strapSettings.SoloGameBoost };
        _ytzLivePing = new LivePingMonitor();

        // The boost pass runs on a thread-pool thread (OpenProcess / SetPriorityClass never on the UI thread).
        SoloBoostEngine boost = _ytzBoost;
        _ytzBoostTimer = new System.Threading.Timer(_ =>
        {
            try
            {
                boost.Tick(ProcessTuner.GetProtectedMainPids());
            }
            catch
            {
                // Next pass.
            }
        }, null, 2000, 2000);

        _ytzV20UiTimer = new System.Windows.Forms.Timer(components) { Interval = 2000 };
        _ytzV20UiTimer.Tick += (_, _) => TickYtzV20();
        _ytzV20UiTimer.Start();

        FormClosed += (_, _) =>
        {
            _ytzV20UiTimer?.Stop();
            _ytzBoostTimer?.Dispose();
            _ytzBoost?.Dispose(); // releases the 1 ms timer
            _ytzLivePing?.Dispose();
        };

        RefreshYtzPresetPills();
        _ = RefreshYtzWinOptAsync(); // v2.1: the Windows Optimization pills (read-only)
    }

    private void TickYtzV20()
    {
        if (IsDisposed) return;

        ServerSession? session = PickStrapPrimarySession();
        if (session != null && session.InGame && session.ServerIp.Length > 0) _ytzLivePing?.SetTarget(session.ServerIp, session.ServerPort);
        else _ytzLivePing?.SetTarget(null, 0);

        if (tabMain.SelectedTab == tabYtzLatency) RefreshYtzLatencyPage(session);
        if (tabMain.SelectedTab == tabStrapSoloHome) RefreshYtzSoloBoostRow();
    }

    // =====================================================================
    // Solo Game Boost
    // =====================================================================

    private void SetYtzSoloBoost(bool on)
    {
        if (_strapLoadingUi) return;
        _strapSettings.SoloGameBoost = on;
        SaveStrapSettings();
        if (_ytzBoost != null) _ytzBoost.Enabled = on;

        _strapLoadingUi = true;
        try
        {
            if (chkYtzSoloBoost.Checked != on) chkYtzSoloBoost.Checked = on;
            if (chkYtzBoostPage.Checked != on) chkYtzBoostPage.Checked = on;
        }
        finally
        {
            _strapLoadingUi = false;
        }

        lblStatus.Text = on ? "Solo Game Boost on: your Solo game gets High priority, no power throttling and a 1 ms timer while it runs."
                            : "Solo Game Boost off: Normal priority restored, 1 ms timer released.";
        RefreshYtzSoloBoostRow();
    }

    private void RefreshYtzSoloBoostRow()
    {
        if (lblStrapSoloLock == null) return;
        SoloBoostStatus status = _ytzBoost?.Status ?? (_strapSettings.SoloGameBoost ? new SoloBoostStatus(true, false, 0, false, 0, string.Empty) : SoloBoostStatus.Off);
        lblStrapSoloLock.Text = !status.Enabled ? "Off: Windows decides" : status.Active ? "BOOST ON  ·  High priority, 1 ms timer" : "Ready for your next game";
        lblStrapSoloLock.ForeColor = status.Active ? StrapPalette.Emerald : StrapPalette.Text;
        _strapTips?.SetToolTip(lblStrapSoloLock, status.Note);
    }

    // =====================================================================
    // Live ping & server age
    // =====================================================================

    /// <summary>"18 ms (Sydney, AU)" with a color, when a fresh live reading for this session's server exists.</summary>
    private (string Text, Color Color)? YtzLivePing(ServerSession session)
    {
        PingReading? reading = _ytzLivePing?.Latest;
        if (reading == null || !reading.Measured || reading.Ip != session.ServerIp || DateTime.UtcNow - reading.AtUtc > TimeSpan.FromSeconds(20)) return null;

        int ms = reading.Milliseconds!.Value;
        string region = IsStrapRegionKnown(session.ServerRegion) ? session.ServerRegion : "server";
        return (ms + " ms (" + region + ")", YtzPingColor(ms));
    }

    private static Color YtzPingColor(int ms) => ms < 60 ? StrapPalette.Emerald : ms < 130 ? StrapPalette.Amber : StrapPalette.Coral;

    private string YtzLivePingSuffix(ServerSession session)
    {
        if (!session.InGame) return string.Empty;
        PingReading? reading = _ytzLivePing?.Latest;
        if (reading != null && reading.Measured && reading.Ip == session.ServerIp) return "  ·  " + reading.Milliseconds + " ms";
        return _ytzHudPing.TryGetValue(session.JobId, out (string Text, Color Color) avg) && avg.Text.Contains("ms", StringComparison.Ordinal)
            ? "  ·  ~" + avg.Text.Split(' ')[0] + " ms avg"
            : string.Empty;
    }

    private ServerAgeInfo? YtzServerAge(ServerSession session)
    {
        if (!session.InGame || string.IsNullOrEmpty(session.JobId)) return null;

        if (!_ytzJobHistory.TryGetValue(session.JobId, out (DateTime? FirstUtc, DateTime CheckedUtc) known) || DateTime.UtcNow - known.CheckedUtc > TimeSpan.FromMinutes(1))
        {
            DateTime? first = _ytzHistory?.GetEntries()
                .Where(e => string.Equals(e.JobId, session.JobId, StringComparison.OrdinalIgnoreCase))
                .Select(e => (DateTime?)e.TimeUtc).Min();
            known = (first, DateTime.UtcNow);
            _ytzJobHistory[session.JobId] = known;
        }

        return ServerAgeTracker.Estimate(session.JobId, session.ConnectedAt, known.FirstUtc);
    }

    private string YtzServerAgeSuffix(ServerSession session) =>
        YtzServerAge(session) is { } age ? "  ·  server ≥ " + SessionHistoryManager.FormatUptime(age.MinimumAge) : string.Empty;

    private void RefreshYtzLatencyPage(ServerSession? session)
    {
        SoloBoostStatus boost = _ytzBoost?.Status ?? SoloBoostStatus.Off;
        pillYtzBoost.SetState(!boost.Enabled ? "OFF" : boost.Active ? "BOOST ON" : "READY",
            !boost.Enabled ? StrapPalette.Muted : boost.Active ? StrapPalette.Emerald : StrapPalette.Blue);
        lblYtzBoostPriority.Text = boost.Active ? "High, power throttling off (" + boost.BoostedClients + " client" + (boost.BoostedClients == 1 ? ")" : "s)") :
                                   boost.Enabled ? "Applied when your Solo game starts" : "Windows default";
        lblYtzBoostTimer.Text = boost.TimerHeld ? "Held (1 ms) while your game runs" : boost.Enabled ? "Released (no game running)" : "Off";
        lblYtzBoostTrim.Text = boost.Trimmed > 0 ? boost.Trimmed + " post-load trim(s) this session" : "One trim 25 s after launch";
        _strapTips?.SetToolTip(pillYtzBoost, boost.Note);

        if (session == null || !session.InGame)
        {
            pillYtzPing.SetState("NO SESSION", StrapPalette.Muted);
            foreach (Label l in new[] { lblYtzPingServer, lblYtzPingLive, lblYtzPingAvg, lblYtzPingAge }) l.Text = "--";
            lblYtzPingLive.ForeColor = StrapPalette.Text;
            return;
        }

        lblYtzPingServer.Text = (IsStrapRegionKnown(session.ServerRegion) ? session.ServerRegion : "Locating…") + "  ·  " + YtzSecret(session.ServerIp);
        PingReading? reading = _ytzLivePing?.Latest;
        if (reading != null && reading.Ip == session.ServerIp && reading.Measured)
        {
            int ms = reading.Milliseconds!.Value;
            pillYtzPing.SetState("LIVE", StrapPalette.Emerald);
            lblYtzPingLive.Text = ms + " ms  (" + reading.Method + ", " + Math.Max(0, (int)(DateTime.UtcNow - reading.AtUtc).TotalSeconds) + " s ago)";
            lblYtzPingLive.ForeColor = YtzPingColor(ms);
        }
        else
        {
            pillYtzPing.SetState(reading == null ? "MEASURING" : "FILTERED", reading == null ? StrapPalette.Blue : StrapPalette.Amber);
            lblYtzPingLive.Text = reading == null ? "Measuring…" : "Filtered by this server: the server average below applies";
            lblYtzPingLive.ForeColor = StrapPalette.Text;
        }

        // The fallback: Roblox's server-list average (the same 90 s lookup the HUD uses).
        if (DateTime.UtcNow >= _ytzHudPingNextUtc && !_ytzHudPingBusy && session.PlaceId > 0 && !RobloxLauncher.IsGlobalCooldownActive)
        {
            _ = RefreshYtzHudPingAsync(session.PlaceId, session.JobId);
        }

        lblYtzPingAvg.Text = _ytzHudPing.TryGetValue(session.JobId, out (string Text, Color Color) avg) ? avg.Text : "Looking it up…";
        lblYtzPingAge.Text = YtzServerAge(session)?.Describe() ?? "--";
    }

    private async Task PingYtzNowAsync()
    {
        ServerSession? session = PickStrapPrimarySession();
        if (session == null || !session.InGame || session.ServerIp.Length == 0)
        {
            lblYtzPingNote.Text = "Join a game first: the server address comes from Roblox's own log.";
            return;
        }

        btnYtzPingNow.Enabled = false;
        lblYtzPingNote.Text = "Pinging…";
        try
        {
            PingReading reading = await LivePingMonitor.MeasureOnceAsync(session.ServerIp, session.ServerPort);
            if (IsDisposed) return;
            lblYtzPingNote.Text = reading.Measured
                ? reading.Milliseconds + " ms by " + reading.Method + " at " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture) + "."
                : "No answer: this server filters TCP and ICMP. The server average is the fallback.";
        }
        finally
        {
            if (!IsDisposed) btnYtzPingNow.Enabled = true;
        }
    }

    // =====================================================================
    // DNS benchmark & network check
    // =====================================================================

    private async Task RunYtzDnsBenchmarkAsync()
    {
        if (_ytzDnsBusy) return;
        _ytzDnsBusy = true;
        btnYtzDns.Enabled = false;
        pillYtzDns.SetState("TESTING", StrapPalette.Blue);
        foreach (Label row in _ytzDnsRows) row.Text = string.Empty;
        _ytzDnsRows[0].Text = "Testing… (about 5 s)";

        try
        {
            List<DnsBenchmarkResult> results = await Task.Run(() => LatencyOptimizer.BenchmarkDnsAsync());
            if (IsDisposed) return;

            DnsBenchmarkResult? best = results.Where(r => r.MedianMs.HasValue).OrderBy(r => r.MedianMs).FirstOrDefault();
            for (int i = 0; i < _ytzDnsRows.Count; i++)
            {
                _ytzDnsRows[i].Text = i < results.Count ? (results[i] == best ? "★ " : "    ") + results[i].Describe() : string.Empty;
                _ytzDnsRows[i].ForeColor = i < results.Count && results[i] == best ? StrapPalette.Emerald : StrapPalette.Text;
            }

            pillYtzDns.SetState(best == null ? "NO ANSWERS" : "FASTEST: " + best.Name.ToUpperInvariant(), best == null ? StrapPalette.Coral : StrapPalette.Emerald);
            DnsBenchmarkResult? current = results.FirstOrDefault(r => r.Name == "Your current DNS");
            if (best != null && current?.MedianMs is int now && best != current && best.MedianMs < now - 5)
            {
                lblYtzDnsBest.Text = best.Name + " (" + best.Address + ") answered " + (now - best.MedianMs) + " ms faster than your current DNS. " +
                                     "To switch: Windows Settings > Network & internet > your connection > Hardware properties > DNS server assignment > Edit > Manual.";
            }
            else if (best != null)
            {
                lblYtzDnsBest.Text = "Your DNS is already among the fastest here (" + best.MedianMs + " ms). DNS only affects how fast Roblox finds servers, not in-game ping.";
            }
        }
        catch (Exception ex)
        {
            _ytzDnsRows[0].Text = "Benchmark failed: " + ex.Message;
            pillYtzDns.SetState("FAILED", StrapPalette.Coral);
        }
        finally
        {
            _ytzDnsBusy = false;
            if (!IsDisposed) btnYtzDns.Enabled = true;
        }
    }

    private async Task RunYtzNetworkCheckAsync()
    {
        _ytzNetChecked = true;
        pillYtzNet.SetState("CHECKING", StrapPalette.Blue);
        List<(string Text, bool Ok)> lines = await Task.Run(LatencyOptimizer.CheckNetwork);
        if (IsDisposed) return;

        lblYtzNetCheck.Text = string.Join("\n", lines.Select(l => (l.Ok ? "✓  " : "!  ") + l.Text));
        lblYtzNetCheck.ForeColor = StrapPalette.Text;
        int issues = lines.Count(l => !l.Ok);
        pillYtzNet.SetState(issues == 0 ? "ALL GOOD" : issues + " TIP" + (issues == 1 ? string.Empty : "S"), issues == 0 ? StrapPalette.Emerald : StrapPalette.Amber);
    }

    // =====================================================================
    // Reconnect Server
    // =====================================================================

    /// <summary>The current session's server, else the newest one in the session history.</summary>
    private (long PlaceId, string JobId)? YtzLastServer()
    {
        ServerSession? session = PickStrapPrimarySession() ?? _strapServerTracker?.Sessions.FirstOrDefault(s => s.PlaceId > 0 && s.JobId.Length > 0);
        if (session != null && session.PlaceId > 0 && session.JobId.Length > 0) return (session.PlaceId, session.JobId);

        SessionHistoryEntry? last = _ytzHistory?.GetEntries()
            .Where(e => e.PlaceId > 0 && !string.IsNullOrEmpty(e.JobId))
            .OrderByDescending(e => e.TimeUtc)
            .FirstOrDefault();
        return last == null ? null : (last.PlaceId, last.JobId!);
    }

    private async Task ReconnectYtzServerAsync()
    {
        if (_ytzReconnectBusy || StrapSoloBusy) return;

        if (YtzLastServer() is not (long placeId, string jobId))
        {
            lblStatus.Text = "Reconnect Server: no current or recent server yet. Join a game first.";
            return;
        }

        SavedAccount? account = StrapSoloAccount;
        if (account == null)
        {
            // Default client: the exact server through Roblox.com (the roblox-player: link starts the YTZStrap client).
            OpenStrapUrl("https://www.roblox.com/games/start?placeId=" + placeId.ToString(CultureInfo.InvariantCulture) +
                         "&gameInstanceId=" + Uri.EscapeDataString(jobId));
            lblStatus.Text = "Reconnect Server: opened the exact server on Roblox.com (signed in there).";
            return;
        }

        if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
        {
            lblStatus.Text = $"'{account.Alias}' is quarantined ({FarmAutomationManager.QuarantinedReasonText}).";
            return;
        }

        _ytzReconnectBusy = true;
        if (btnYtzReconnect != null) btnYtzReconnect.Enabled = false;
        try
        {
            lblStatus.Text = "Reconnect Server: closing the old client and rejoining the same server…";
            await _processes.CloseAccountClientGracefullyAsync(account.Alias, 4000);
            if (IsDisposed) return;
            await LaunchSingleWithUiAsync(account, LaunchTarget.ForJob(placeId, jobId));
            RefreshStrapSoloHome();
        }
        finally
        {
            _ytzReconnectBusy = false;
            if (btnYtzReconnect != null && !IsDisposed) btnYtzReconnect.Enabled = true;
        }
    }

    // =====================================================================
    // Auto-tiling after a group launch (Potato Mode for All Alts)
    // =====================================================================

    private async Task AutoTileYtzAfterGroupLaunchAsync()
    {
        if (!_strapSettings.AutoTileAfterGroupLaunch || LiveClientGuard.BackgroundTuneDisabled) return;

        await Task.Delay(TimeSpan.FromSeconds(15)); // windows appear after the loading screen
        if (IsDisposed) return;

        int windows = await Task.Run(() => WindowArranger.GetRobloxPids().Count);
        if (windows < 2) return;
        await YtzArrangeAsync(windows <= 4 ? WindowLayout.Grid2x2 : WindowLayout.Grid3x2);
    }

    // =====================================================================
    // Presets
    // =====================================================================

    private void AddYtzV20PresetMenuItems(ContextMenuStrip menu)
    {
        menu.Items.Add(new ToolStripSeparator());
        foreach (YtzPresetCard card in YtzPresetCards)
        {
            YtzProPreset preset = card.Preset;
            var item = new ToolStripMenuItem(card.Title) { ToolTipText = card.Description, Checked = _strapSettings.ActivePreset == preset.ToString() };
            item.Click += async (_, _) => await ApplyYtzProPresetAsync(preset);
            menu.Items.Add(item);
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open the Presets page…", null, (_, _) => NavigateStrapSection(_strapSections.FindIndex(s => s.Pages.Any(p => p.Page == tabYtzPresets))));
    }

    private void RefreshYtzPresetPills()
    {
        YtzPresetCard? active = YtzPresetCards.FirstOrDefault(c => c.Preset.ToString() == _strapSettings.ActivePreset);

        if (pillYtzPresetCurrent != null)
        {
            pillYtzPresetCurrent.SetState(active == null ? "NONE YET" : "CURRENT: " + active.ShortName, active == null ? StrapPalette.Muted : StrapPalette.Accent);
            if (pillYtzPresetCurrent.Parent is Control head) pillYtzPresetCurrent.Left = head.Width - S(16) - pillYtzPresetCurrent.Width;
        }

        if (pillYtzSoloPreset != null)
        {
            pillYtzSoloPreset.SetState(active == null ? "NO PRESET" : "PRESET: " + active.ShortName, active == null ? StrapPalette.Muted : StrapPalette.Accent);
            if (pillYtzSoloPreset.Parent is Control card) pillYtzSoloPreset.Left = card.Width - S(16) - pillYtzSoloPreset.Width;
            _strapTips?.SetToolTip(pillYtzSoloPreset, active == null ? "No preset applied yet (Presets page)." : "Current preset: " + active.Title);
        }

        foreach ((YtzProPreset preset, StrapPill pill) in _ytzPresetStatus)
        {
            bool on = active?.Preset == preset;
            pill.SetState(on ? "✓ ACTIVE" : "READY", on ? StrapPalette.Emerald : StrapPalette.Muted);
        }
    }

    private async Task ApplyYtzProPresetAsync(YtzProPreset preset)
    {
        YtzPresetCard card = YtzPresetCards.First(c => c.Preset == preset);
        var done = new List<string>();

        void Check(CheckBox? box, bool value, string what)
        {
            if (box == null) return;
            if (box.Checked != value) box.Checked = value;
            done.Add(what);
        }

        try
        {
            switch (preset)
            {
                case YtzProPreset.CompetitivePro:
                    SetYtzSoloBoost(true);
                    done.Add("Solo Game Boost");
                    Check(chkStrapStrict, true, "Strict Allowlist");
                    SetYtzRenderPreset(FlagProfileKind.SingleAccountMain, Math.Max(240, CurrentYtzMainFps()), "Direct3D 11", "Voxel", "Auto");
                    SetYtzMainPack("Competitive Clean");
                    done.Add("low-latency render flags");
                    SelectYtzSkyQuietly("Pure Void Black");
                    done.Add("Pure Void Black sky");
                    SetYtzCrosshairPreset(CrosshairDesigner.OpenCross, "#39FF14", 22, 2);
                    done.Add("neon Shift-Lock crosshair");
                    await ApplyYtzSoundPresetAsync(AssetModManager.Slots.Where(s => s.IsSound).Select(s => s.Id).ToList(), SoundPackStudio.CompetitiveClarity);
                    done.Add("Competitive Clarity audio");
                    break;

                case YtzProPreset.PotatoAlts:
                    Check(chkStrapPotato, true, "Potato textures for alts");
                    SetYtzRenderPreset(FlagProfileKind.MultiAltPotato, 60, "Direct3D 11", "Voxel", "Potato (0)");
                    SetYtzGroupPack("Alt", "Multi-Alt Potato");
                    SetYtzGroupPack("Farm", "Multi-Alt Potato");
                    done.Add("minimal alt flags");
                    Check(chkAutoTrim, true, "Auto Eco-Purge");
                    Check(chkYtzAutoMute, true, "muted background alts");
                    Check(chkStrapTuner, true, "Main at full speed");
                    _strapSettings.AutoTileAfterGroupLaunch = true;
                    done.Add("grid tiling after group launches");
                    if (!IsStrapSoloMode && segStrapProfileMode != null && segStrapProfileMode.Enabled)
                    {
                        segStrapProfileMode.SelectedIndex = (int)FlagProfileOverride.Auto;
                    }
                    break;

                case YtzProPreset.MaxGraphics:
                    Check(chkStrapPotato, false, "full-resolution textures");
                    SetYtzRenderPreset(FlagProfileKind.SingleAccountMain, Math.Max(240, CurrentYtzMainFps()), "Direct3D 11", "Future", "Ultra (3)");
                    SetYtzMainPack("Ultra Visuals");
                    done.Add("Ultra graphics flags");
                    SelectYtzSkyQuietly("Midnight Nebula");
                    done.Add("Midnight Nebula sky");
                    if (StrapPalette.Accent.ToArgb() != StrapPalette.DefaultAccent.ToArgb()) SetStrapAccent(StrapPalette.DefaultAccent);
                    SetYtzClientThemeSyncQuietly(true);
                    done.Add("YTZ Gold UI & logo");
                    SetYtzSoloBoost(true);
                    done.Add("Solo Game Boost");
                    break;

                case YtzProPreset.AfkGrind:
                    if (segYtzMacroAction != null && segYtzMacroAction.SelectedIndex != (int)AfkAction.Jump) segYtzMacroAction.SelectedIndex = (int)AfkAction.Jump;
                    if (nudYtzMacroJitter != null && nudYtzMacroJitter.Value < 30) nudYtzMacroJitter.Value = ClampNud(nudYtzMacroJitter, 30);
                    Check(chkYtzMacroOn, true, "Anti-AFK jump loop (random jitter)");
                    Check(chkAutoRejoin, true, "Auto-Rejoin");
                    Check(chkStrapClientWatchdog, true, "frozen-game watchdog");
                    nudYtzCycleMinutes.Value = ClampNud(nudYtzCycleMinutes, 240);
                    Check(chkYtzAutoCycle, true, "Auto-Cycle every 240 min");
                    Check(chkYtzAutoMute, true, "muted background alts");
                    break;

                case YtzProPreset.CleanVanilla:
                    Check(chkStrapPotato, false, "vanilla textures");
                    SelectYtzSkyQuietly(SkyboxManager.VanillaPreset);
                    done.Add("Roblox's own sky");
                    SetYtzFontPreset(FontModManager.VanillaPreset);
                    done.Add("vanilla fonts");
                    SetYtzCrosshairPreset(CrosshairDesigner.Vanilla, string.Empty, 22, 2);
                    done.Add("vanilla crosshair");
                    await RestoreYtzAllSoundsAsync();
                    done.Add("vanilla sounds");
                    Check(chkStrapStrict, true, "strict allowlist-only flags");
                    SetYtzMainPack(null);
                    SetYtzRenderPreset(FlagProfileKind.SingleAccountMain, CurrentYtzMainFps(), "Auto", "Default", "Auto");
                    SetYtzClientThemeSyncQuietly(true);
                    Check(chkYtzBrandWindow, true, "YTZ Gold theme & window names kept");
                    break;

                case YtzProPreset.LaptopSaver:
                    SetYtzRenderPreset(FlagProfileKind.SingleAccountMain, 60, "Auto", "Voxel", "Balanced (2)");
                    done.Add("60 FPS, Voxel lighting, balanced textures");
                    SetYtzSoloBoost(false);
                    done.Add("Solo Game Boost off");
                    Check(chkAutoTrim, true, "Auto Eco-Purge");
                    break;
            }

            _strapSettings.ActivePreset = preset.ToString();
            SaveStrapSettings();
            RefreshYtzPresetPills();
            RefreshYtzBindings();
            RefreshYtzClientThemeStatus();

            string note = "✓ " + card.Title + ": " + string.Join(", ", done) + ". Roblox picks it up at the next launch.";
            if (preset == YtzProPreset.PotatoAlts && IsStrapSoloMode) note += " (Alt settings apply in Multi-Alt mode.)";
            lblStatus.Text = note;
            lblYtzPresetsNote.Text = "Applied " + DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture) + ": " + card.Title;
            _strapTips?.SetToolTip(lblYtzPresetsNote, note);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Preset not fully applied: " + ex.Message;
        }
    }

    private int CurrentYtzMainFps() =>
        _strapEngine?.GetRenderSettings(FlagProfileKind.SingleAccountMain).Fps ?? 240;

    private void SetYtzRenderPreset(FlagProfileKind kind, int fps, string api, string lighting, string texture)
    {
        if (_strapEngine == null) return;
        if (!FlagWatchdogEngine.QuickFpsChoices.Contains(fps))
        {
            fps = FlagWatchdogEngine.QuickFpsChoices.OrderBy(f => Math.Abs(f - fps)).First();
        }

        _strapEngine.ApplyRenderSettings(kind, new FlagWatchdogEngine.RenderSettings(fps, api, lighting, texture));
        LoadYtzRenderSettings();

        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            nudStrapMainFps.Value = ClampNud(nudStrapMainFps, _strapEngine.GetProfile(FlagProfileKind.SingleAccountMain).FpsCap);
            nudStrapMultiFps.Value = ClampNud(nudStrapMultiFps, _strapEngine.GetProfile(FlagProfileKind.MultiAltPotato).FpsCap);
            LoadStrapJsonEditor(force: true);
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }
    }

    private static readonly string[] YtzPresetPacks = { "Competitive Clean", "Ultra Visuals", "Multi-Alt Potato" };

    /// <summary>The "Main" group's Flag Pack (null removes one a preset set; a pack you bound yourself is kept).</summary>
    private void SetYtzMainPack(string? pack) => SetYtzGroupPack("Main", pack);

    private void SetYtzGroupPack(string group, string? pack)
    {
        if (_strapEngine == null) return;
        new FlagPackManager(StrapDataFolder).EnsureBuiltIns();

        FlagWatchdogEngine.FlagPackBinding? existing = _strapEngine.GetPackBindings()
            .FirstOrDefault(b => b.Scope == FlagWatchdogEngine.FlagPackBinding.GroupScope && string.Equals(b.Key, group, StringComparison.OrdinalIgnoreCase));

        if (pack == null)
        {
            if (existing != null && YtzPresetPacks.Contains(existing.Pack, StringComparer.OrdinalIgnoreCase)) _strapEngine.RemovePackBinding(existing);
            return;
        }

        _strapEngine.SetPackBinding(FlagWatchdogEngine.FlagPackBinding.GroupScope, group, pack, out _);
    }

    private void SetYtzCrosshairPreset(string shape, string color, int size, int thickness)
    {
        if (_ytzCrosshair == null) return;
        CrosshairDesign d = _ytzCrosshair.Design;
        d.Shape = shape;
        d.Color = color;
        d.Size = size;
        d.Thickness = thickness;
        _ytzCrosshair.Design = d; // the crosshair pre-launch hook writes it before the next launch
        LoadYtzCrossIntoUi();
        UpdateYtzCrossStatus();
    }

    private void SetYtzFontPreset(string preset)
    {
        if (_ytzFonts == null) return;
        _ytzFonts.SelectedPreset = preset; // the fonts pre-launch hook writes it before the next launch
        if (cmbYtzFont != null && cmbYtzFont.Items.Contains(preset) && cmbYtzFont.SelectedItem as string != preset) cmbYtzFont.SelectedItem = preset;
        UpdateYtzFontStatus();
    }
}
