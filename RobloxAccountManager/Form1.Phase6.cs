using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// Phase 6 (YTZStrap v6.0):
/// - Window Grid &amp; Audio card (Performance &amp; System): 2×2, 3×2, Main + Side Alts and Cascade
///   window layouts (WindowArranger) and Auto-Mute Background Alts (BackgroundAltMuter).
/// - Recent Watchdog &amp; Session Events table (Rejoin &amp; Watchdog) backed by SessionHistoryManager.
/// - Mod Files card (Mods &amp; Textures) and Live Preview card (Appearance &amp; Behavior) for the
///   two-column page layouts.
/// </summary>
public partial class Form1
{
    // ---- Window Grid & Audio ----
    private StrapButton btnYtzGrid2x2 = null!;
    private StrapButton btnYtzGrid3x2 = null!;
    private StrapButton btnYtzMainSide = null!;
    private StrapButton btnYtzCascade = null!;
    private StrapButton btnYtzUnmuteAll = null!;
    private CheckBox chkYtzAutoMute = null!;
    private Label lblYtzWindowStatus = null!;
    private BackgroundAltMuter? _ytzMuter;
    private System.Windows.Forms.Timer? _ytzMuteTimer;
    private bool _ytzArrangeBusy;
    private string _ytzWindowNote = string.Empty;
    private DateTime _ytzWindowNoteUtc = DateTime.MinValue;

    // ---- Session history ----
    private SessionHistoryManager? _ytzHistory;
    private DataGridView dgvYtzHistory = null!;
    private Label lblYtzHistoryCount = null!;
    private Label lblYtzWatchdogStats = null!;
    private StrapButton btnYtzClearHistory = null!;
    private int _ytzHistoryShownVersion = -1;
    private bool _ytzSeenInit;
    private readonly HashSet<int> _ytzSeenPids = new();
    private readonly HashSet<int> _ytzLoggedExitPids = new();
    private readonly Dictionary<string, DateTime> _ytzLastDisconnectUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _ytzPendingRecoveries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(SessionHistoryEntry Entry, DateTime UntilUtc)> _ytzGamePending = new();

    // ---- Mod files ----
    private StrapSegmented segYtzModFiles = null!;
    private StrapButton btnYtzRefreshModFiles = null!;
    private Label lblYtzModFilesCount = null!;
    private DataGridView dgvYtzModFiles = null!;
    private string _ytzModFilesKey = string.Empty;
    private bool _ytzModFilesBusy;

    // ---- Appearance preview ----
    private DataGridView dgvYtzPreview = null!;

    private const int YtzModFilesMaxRows = 500;

    // =====================================================================
    // Builders
    // =====================================================================

    /// <summary>Performance &amp; System: window layouts and Auto-Mute Background Alts.</summary>
    private void BuildYtzWindowCard(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Window Grid & Audio",
            "Moves Roblox windows only; never steals focus", YtzScaled(design));

        btnYtzGrid2x2 = AddStrapButton(card, "2×2 Grid", 16, 60, 156);
        btnYtzGrid3x2 = AddStrapButton(card, "3×2 Grid", 184, 60, 156);
        btnYtzMainSide = AddStrapButton(card, "Main + Side Alts", 16, 102, 156, StrapButton.ButtonKind.Secondary);
        btnYtzCascade = AddStrapButton(card, "Cascade", 184, 102, 156, StrapButton.ButtonKind.Secondary);

        btnYtzGrid2x2.Click += async (_, _) => await YtzArrangeAsync(WindowLayout.Grid2x2);
        btnYtzGrid3x2.Click += async (_, _) => await YtzArrangeAsync(WindowLayout.Grid3x2);
        btnYtzMainSide.Click += async (_, _) => await YtzArrangeAsync(WindowLayout.MainSideAlts);
        btnYtzCascade.Click += async (_, _) => await YtzArrangeAsync(WindowLayout.Cascade);

        chkYtzAutoMute = AddStrapCheck(card, "Auto-mute background alts", 16, 148, 324);
        chkYtzAutoMute.CheckedChanged += YtzAutoMute_Changed;

        lblYtzWindowStatus = AddStrapLabel(card, "--", 16, 176, 324, muted: true, StrapFonts.Small, height: 32);
        lblYtzWindowStatus.Tag = "dynamic";

        btnYtzUnmuteAll = AddStrapButton(card, "Unmute All Roblox", 16, 210, 160, StrapButton.ButtonKind.Secondary);
        btnYtzUnmuteAll.Click += async (_, _) => await YtzUnmuteAllAsync();

        _strapTips?.SetToolTip(btnYtzGrid2x2, "Up to 4 Roblox windows in a 2×2 grid on the primary screen (Main first).");
        _strapTips?.SetToolTip(btnYtzGrid3x2, "Up to 6 Roblox windows in a 3×2 grid on the primary screen (Main first).");
        _strapTips?.SetToolTip(btnYtzMainSide,
            "The Main client takes the left two thirds; the alts stack on the right. Without a tracked Main, the Roblox window in front is used.");
        _strapTips?.SetToolTip(btnYtzCascade, "Overlapping windows, each offset by one title bar.");
        _strapTips?.SetToolTip(chkYtzAutoMute,
            "Windows Core Audio per-app mute: the Main client and the Roblox window you are using stay audible; every other Roblox client is muted. " +
            "Volume levels are never changed. Turning this off (or closing the app) unmutes what it muted.");
        _strapTips?.SetToolTip(btnYtzUnmuteAll, "Unmutes every Roblox client in the Windows volume mixer, including ones muted elsewhere.");
    }

    /// <summary>Rejoin &amp; Watchdog: the session / disconnect log.</summary>
    private void BuildYtzHistoryCard(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Recent Watchdog & Session Events",
            "Session starts, disconnects, watchdog closes and recoveries (latest 200)", YtzScaled(design));

        int width = design.Width;

        lblYtzHistoryCount = AddStrapLabel(card, "No events yet.", 16, 58, width - 170, muted: true);
        lblYtzHistoryCount.Tag = "dynamic";
        btnYtzClearHistory = AddStrapButton(card, "Clear Log", width - 126, 50, 110, StrapButton.ButtonKind.Danger);
        btnYtzClearHistory.Click += BtnYtzClearHistory_Click;
        _strapTips?.SetToolTip(btnYtzClearHistory, "Deletes every entry in StrapData\\" + SessionHistoryManager.FileName + ".");

        dgvYtzHistory = NewYtzGrid(YtzScaled(new Rectangle(16, 92, width - 32, design.Height - 108)));
        dgvYtzHistory.Columns.Add("colYtzHistTime", "Time");
        dgvYtzHistory.Columns.Add("colYtzHistEvent", "Event");
        dgvYtzHistory.Columns.Add("colYtzHistAccount", "Account");
        dgvYtzHistory.Columns.Add("colYtzHistGame", "Game");
        dgvYtzHistory.Columns.Add("colYtzHistDetails", "Details");
        dgvYtzHistory.Columns["colYtzHistTime"]!.FillWeight = 70;
        dgvYtzHistory.Columns["colYtzHistEvent"]!.FillWeight = 75;
        dgvYtzHistory.Columns["colYtzHistAccount"]!.FillWeight = 80;
        dgvYtzHistory.Columns["colYtzHistGame"]!.FillWeight = 110;
        dgvYtzHistory.Columns["colYtzHistDetails"]!.FillWeight = 220;
        card.Controls.Add(dgvYtzHistory);
    }

    /// <summary>Mods &amp; Textures: the files Apply copies over content\.</summary>
    private void BuildYtzModFilesCard(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Mod Files", "What Apply copies over Roblox's content\\ folder", YtzScaled(design));

        segYtzModFiles = new StrapSegmented
        {
            Location = new Point(S(16), S(54)),
            Size = new Size(S(200), S(32))
        };
        segYtzModFiles.SetItems(new[] { "Mods", "Mods-Potato" }, 0);
        segYtzModFiles.SelectedIndexChanged += (_, _) => RefreshYtzModFiles(force: true);
        card.Controls.Add(segYtzModFiles);

        btnStrapOpenPotato = AddStrapButton(card, "Open Folder", 226, 54, 120, StrapButton.ButtonKind.Secondary);
        btnStrapOpenPotato.Click += (_, _) =>
            OpenStrapFolder(segYtzModFiles.SelectedIndex == 1 ? _strapMods?.PotatoFolder : _strapMods?.ModsFolder);
        btnYtzRefreshModFiles = AddStrapButton(card, "Refresh", 356, 54, 98, StrapButton.ButtonKind.Secondary);
        btnYtzRefreshModFiles.Click += (_, _) => RefreshYtzModFiles(force: true);

        lblYtzModFilesCount = AddStrapLabel(card, "--", 16, 96, 438, muted: true, StrapFonts.Small);
        lblYtzModFilesCount.Tag = "dynamic";

        dgvYtzModFiles = NewYtzGrid(YtzScaled(new Rectangle(16, 120, design.Width - 32, design.Height - 136)));
        dgvYtzModFiles.Columns.Add("colYtzModPath", "File (under content\\)");
        dgvYtzModFiles.Columns.Add("colYtzModSize", "Size");
        dgvYtzModFiles.Columns["colYtzModPath"]!.FillWeight = 260;
        dgvYtzModFiles.Columns["colYtzModSize"]!.FillWeight = 70;
        card.Controls.Add(dgvYtzModFiles);
    }

    /// <summary>Appearance &amp; Behavior: sample controls in the current accent and density.</summary>
    private void BuildYtzPreviewCard(TabPage page, Rectangle design)
    {
        // v1.1: a short full-width card (the Appearance page gave its height to the Roblox Client
        // Color Sync card): two rows of samples on the left, the density grid on the right.
        if (design.Height < 160)
        {
            BuildYtzPreviewCardCompact(page, design);
            return;
        }

        StrapCard card = NewStrapCard(page, "Live Preview", "Sample controls in the current accent and row density", YtzScaled(design));

        AddStrapButton(card, "Primary", 16, 58, 128);
        AddStrapButton(card, "Secondary", 156, 58, 128, StrapButton.ButtonKind.Secondary);
        AddStrapButton(card, "Danger", 296, 58, 128, StrapButton.ButtonKind.Danger);

        int x = 16;
        foreach ((string text, Color color) in new[]
                 {
                     ("MAIN BOOST", StrapPalette.Emerald), ("MULTI-ALT POTATO", StrapPalette.Amber), ("OFF", StrapPalette.Muted)
                 })
        {
            var pill = new StrapPill { Location = new Point(S(x), S(104)), Height = S(22) };
            pill.SetState(text, color);
            card.Controls.Add(pill);
            x += pill.Width * 96 / Math.Max(1, DeviceDpi) + 10;
        }

        // Phase 10: a full-width card puts the segmented control and the grid in a right column.
        bool wide = design.Width >= 700;
        int checkTop = wide ? 136 : 138;

        CheckBox on = AddStrapCheck(card, "Checked", 16, checkTop, 120);
        on.Checked = true;
        AddStrapCheck(card, "Unchecked", 146, checkTop, 130);
        CheckBox off = AddStrapCheck(card, "Disabled", 286, checkTop, 130);
        off.Checked = true;
        off.Enabled = false;

        var seg = new StrapSegmented
        {
            Location = wide ? new Point(S(470), S(58)) : new Point(S(16), S(172)),
            Size = new Size(S(300), S(32))
        };
        seg.SetItems(new[] { "Auto", "Force Main", "Multi-Alt" }, 0);
        card.Controls.Add(seg);

        dgvYtzPreview = NewYtzGrid(YtzScaled(wide
            ? new Rectangle(470, 100, design.Width - 486, design.Height - 112)
            : new Rectangle(16, 216, design.Width - 32, design.Height - 232)));
        dgvYtzPreview.Columns.Add("colYtzPrevAccount", "Account");
        dgvYtzPreview.Columns.Add("colYtzPrevRole", "Role");
        dgvYtzPreview.Columns.Add("colYtzPrevRam", "RAM (MB)");
        card.Controls.Add(dgvYtzPreview); // Sample rows: FillYtzPreviewRows, after theming.
    }

    private void BuildYtzPreviewCardCompact(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Live Preview", string.Empty, YtzScaled(design));

        AddStrapButton(card, "Primary", 16, 42, 116);
        AddStrapButton(card, "Secondary", 140, 42, 116, StrapButton.ButtonKind.Secondary);
        AddStrapButton(card, "Danger", 264, 42, 116, StrapButton.ButtonKind.Danger);

        int x = 396;
        foreach ((string text, Color color) in new[] { ("MAIN BOOST", StrapPalette.Emerald), ("OFF", StrapPalette.Muted) })
        {
            var pill = new StrapPill { Location = new Point(S(x), S(48)), Height = S(22) };
            pill.SetState(text, color);
            card.Controls.Add(pill);
            x += pill.Width * 96 / Math.Max(1, DeviceDpi) + 10;
        }

        CheckBox on = AddStrapCheck(card, "Checked", 16, 86, 112);
        on.Checked = true;
        AddStrapCheck(card, "Unchecked", 136, 86, 120);
        CheckBox off = AddStrapCheck(card, "Disabled", 264, 86, 116);
        off.Checked = true;
        off.Enabled = false;

        var seg = new StrapSegmented { Location = new Point(S(396), S(82)), Size = new Size(S(196), S(30)) };
        seg.SetItems(new[] { "Auto", "Main", "Multi-Alt" }, 0);
        card.Controls.Add(seg);

        dgvYtzPreview = NewYtzGrid(YtzScaled(new Rectangle(608, 12, design.Width - 624, design.Height - 24)));
        dgvYtzPreview.Columns.Add("colYtzPrevAccount", "Account");
        dgvYtzPreview.Columns.Add("colYtzPrevRole", "Role");
        dgvYtzPreview.Columns.Add("colYtzPrevRam", "RAM (MB)");
        card.Controls.Add(dgvYtzPreview);
    }

    private void FillYtzPreviewRows()
    {
        if (dgvYtzPreview == null || dgvYtzPreview.Rows.Count > 0) return;

        int height = S(_strapSettings.CompactRows ? 22 : 28);
        foreach (string[] row in new[]
                 {
                     new[] { "MainAccount", "Main", "1,240" }, new[] { "FarmAlt01", "Alt", "612" },
                     new[] { "FarmAlt02", "Alt", "598" }, new[] { "FarmAlt03", "Alt", "605" }
                 })
        {
            int index = dgvYtzPreview.Rows.Add(row.Cast<object>().ToArray());
            dgvYtzPreview.Rows[index].Height = height;
        }

        dgvYtzPreview.ClearSelection();
    }

    private Rectangle YtzScaled(Rectangle design) =>
        new(S(design.X), S(design.Y), S(design.Width), S(design.Height));

    private static DataGridView NewYtzGrid(Rectangle bounds)
    {
        var grid = new DataGridView
        {
            Bounds = bounds,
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
        StrapUi.EnableDoubleBuffering(grid);

        // A grid selects its first row when it is first shown; these are read-only lists.
        grid.VisibleChanged += (_, _) =>
        {
            if (grid.Visible) grid.ClearSelection();
        };
        return grid;
    }

    /// <summary>The Phase 6 grids (for theme, density and scroll bar styling).</summary>
    private IEnumerable<DataGridView> YtzPhase6Grids()
    {
        foreach (DataGridView? grid in new[] { dgvYtzHistory, dgvYtzModFiles, dgvYtzPreview })
        {
            if (grid != null) yield return grid;
        }
    }

    private void StyleYtzPhase6Grids()
    {
        foreach (DataGridView grid in YtzPhase6Grids())
        {
            ThemeManager.StyleDataGridView(grid, true);
            grid.BackgroundColor = StrapPalette.Surface;
        }

        FillYtzPreviewRows();
    }

    // =====================================================================
    // Start / stop
    // =====================================================================

    private void StartYtzPhase6(string dataFolder)
    {
        _ytzHistory = new SessionHistoryManager(dataFolder);
        _ytzMuter = new BackgroundAltMuter();

        _ytzMuteTimer = new System.Windows.Forms.Timer(components) { Interval = 600 };
        _ytzMuteTimer.Tick += YtzMuteTimer_Tick;
        _ytzMuteTimer.Start();

        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            chkYtzAutoMute.Checked = _strapSettings.AutoMuteBackgroundAlts;
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }

        // Phase 7: suspended in Solo Strap (one client; nothing to mute).
        _ytzMuter.Enabled = _strapSettings.AutoMuteBackgroundAlts && !IsStrapSoloMode;
        StyleYtzPhase6Grids();
    }

    private void StopYtzPhase6()
    {
        try
        {
            _ytzMuteTimer?.Stop();
            _ytzMuter?.Dispose(); // Unmutes the alts it muted.
        }
        catch
        {
            // Closing; nothing else to do.
        }
    }

    // =====================================================================
    // Window layouts
    // =====================================================================

    private HashSet<int> YtzMainPids()
    {
        var pids = new HashSet<int>(_processes.GetTrackedClients()
            .Where(c => c.IsMain && !c.Exited && c.Pid > 0)
            .Select(c => c.Pid));

        // v1.9: Solo Strap launches (and Solo browser links) are protected Main clients.
        pids.UnionWith(ProcessTuner.GetProtectedMainPids());
        pids.UnionWith(ProcessTuner.GetUntouchedPids()); // v3.0: RobloxPlayerBeta Compatibility Mode (never muted or treated as an alt)
        return pids;
    }

    private async Task YtzArrangeAsync(WindowLayout layout)
    {
        if (_ytzArrangeBusy) return;
        _ytzArrangeBusy = true;
        SetYtzArrangeButtons(false);

        try
        {
            HashSet<int> mainPids = YtzMainPids();
            Rectangle area = (Screen.PrimaryScreen ?? Screen.FromControl(this)).WorkingArea;

            // SetWindowPos on a frozen client can block, so never on the UI thread.
            WindowArranger.ArrangeResult result = await Task.Run(() => WindowArranger.Arrange(layout, area, mainPids));
            if (IsDisposed) return;

            string name = layout switch
            {
                WindowLayout.Grid2x2 => "2×2 grid",
                WindowLayout.Grid3x2 => "3×2 grid",
                WindowLayout.MainSideAlts => "Main + side alts",
                _ => "Cascade"
            };

            string text;
            if (result.Found == 0) text = "No Roblox windows are open.";
            else if (result.Found > result.Capacity)
                text = $"{name}: arranged {result.Arranged} of {result.Found} windows (room for {result.Capacity}). The rest were left where they are.";
            else text = $"{name}: arranged {result.Arranged} of {result.Found} Roblox window{(result.Found == 1 ? string.Empty : "s")}.";

            _ytzWindowNote = text;
            _ytzWindowNoteUtc = DateTime.UtcNow;
            lblStatus.Text = text;
            RefreshYtzWindowStatus();
        }
        finally
        {
            _ytzArrangeBusy = false;
            if (!IsDisposed) SetYtzArrangeButtons(true);
        }
    }

    private void SetYtzArrangeButtons(bool enabled)
    {
        foreach (StrapButton button in new[] { btnYtzGrid2x2, btnYtzGrid3x2, btnYtzMainSide, btnYtzCascade })
        {
            if (button != null) button.Enabled = enabled;
        }
    }

    // =====================================================================
    // Auto-Mute Background Alts
    // =====================================================================

    private void YtzAutoMute_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        _strapSettings.AutoMuteBackgroundAlts = chkYtzAutoMute.Checked;
        SaveStrapSettings();

        if (_ytzMuter != null) _ytzMuter.Enabled = chkYtzAutoMute.Checked && !IsStrapSoloMode;

        _ytzWindowNote = chkYtzAutoMute.Checked
            ? "Auto-mute on: only Main and the Roblox window you use are audible."
            : "Auto-mute off: the alts it muted were unmuted.";
        _ytzWindowNoteUtc = DateTime.UtcNow;
        RefreshYtzWindowStatus();
    }

    private int _ytzMuteBusy;

    private void YtzMuteTimer_Tick(object? sender, EventArgs e)
    {
        BackgroundAltMuter? muter = _ytzMuter;
        if (muter == null || !muter.Enabled) return;
        if (Interlocked.Exchange(ref _ytzMuteBusy, 1) == 1) return;

        // v1.9: only the in-memory Main set is read here; the process list, the foreground check
        // and the Core Audio pass run on a thread-pool worker, so the UI message pump never waits
        // on them during Alt-Tab.
        HashSet<int> mainPids;
        try
        {
            mainPids = YtzMainPids();
        }
        catch
        {
            Interlocked.Exchange(ref _ytzMuteBusy, 0);
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                muter.Update(mainPids, WindowArranger.GetRobloxPids());
            }
            catch
            {
                // Never break the mute loop.
            }
            finally
            {
                Interlocked.Exchange(ref _ytzMuteBusy, 0);
            }
        });
    }

    private async Task YtzUnmuteAllAsync()
    {
        if (_ytzMuter == null) return;

        btnYtzUnmuteAll.Enabled = false;
        try
        {
            int count = await _ytzMuter.UnmuteAllRobloxAsync();
            if (IsDisposed) return;

            _ytzWindowNote = count == 0
                ? "No muted Roblox clients found."
                : $"Unmuted {count} Roblox audio session{(count == 1 ? string.Empty : "s")}." +
                  (chkYtzAutoMute.Checked ? " Auto-mute is still on and mutes background alts again." : string.Empty);
            _ytzWindowNoteUtc = DateTime.UtcNow;
            RefreshYtzWindowStatus();
        }
        finally
        {
            if (!IsDisposed) btnYtzUnmuteAll.Enabled = true;
        }
    }

    private void RefreshYtzWindowStatus()
    {
        if (lblYtzWindowStatus == null) return;

        if (!string.IsNullOrEmpty(_ytzWindowNote) && (DateTime.UtcNow - _ytzWindowNoteUtc).TotalSeconds < 8)
        {
            lblYtzWindowStatus.Text = _ytzWindowNote;
            lblYtzWindowStatus.ForeColor = StrapPalette.Text;
            return;
        }

        BackgroundAltMuter? muter = _ytzMuter;
        if (muter == null || !muter.Enabled)
        {
            lblYtzWindowStatus.Text = "Auto-mute is off. Layouts use the primary screen; Main goes first.";
            lblYtzWindowStatus.ForeColor = StrapPalette.Muted;
            return;
        }

        if (!string.IsNullOrEmpty(muter.LastError))
        {
            lblYtzWindowStatus.Text = "Windows audio error: " + muter.LastError;
            lblYtzWindowStatus.ForeColor = StrapPalette.Amber;
            return;
        }

        string active = "--";
        if (muter.ActivePid != 0)
        {
            TrackedClient? client = _processes.GetTrackedClients().FirstOrDefault(c => c.Pid == muter.ActivePid && !c.Exited);
            active = client != null ? client.Alias : "PID " + muter.ActivePid.ToString(CultureInfo.InvariantCulture);
        }

        int muted = muter.MutedCount;
        lblYtzWindowStatus.Text = $"{muted} alt{(muted == 1 ? string.Empty : "s")} muted · in focus: {active}";
        lblYtzWindowStatus.ForeColor = muted > 0 ? StrapPalette.Emerald : StrapPalette.Muted;
    }

    // =====================================================================
    // Session history
    // =====================================================================

    private string YtzGameFor(int pid, TrackedClient? client)
    {
        ServerSession? session = _strapServerTracker?.Sessions.FirstOrDefault(s => s.Pid == pid);
        if (session != null && !string.IsNullOrWhiteSpace(session.CurrentGameName)) return session.CurrentGameName;
        if (client != null && !string.IsNullOrWhiteSpace(client.CurrentGameName)) return client.CurrentGameName;
        if (client != null && client.PlaceId > 0) return "Place " + client.PlaceId.ToString(CultureInfo.InvariantCulture);
        return string.Empty;
    }

    private static bool IsYtzPlaceholderGame(string game) =>
        string.IsNullOrWhiteSpace(game) || game.StartsWith("Place ", StringComparison.Ordinal);

    private static string DescribeYtzMode(TrackedClient client) => client.Mode switch
    {
        LaunchMode.Private => "private server",
        LaunchMode.JobId => "specific server",
        LaunchMode.FollowUser => "following a player",
        _ => "public server"
    };

    /// <summary>Called from processes_ClientDisconnected (every unexpected exit, once).</summary>
    private void YtzLogDisconnect(TrackedClient client, DisconnectInfo info)
    {
        if (_ytzHistory == null || client == null) return;

        try
        {
            if (client.Pid > 0 && !_ytzLoggedExitPids.Add(client.Pid)) return;
            if (_ytzLoggedExitPids.Count > 500) _ytzLoggedExitPids.Clear();

            bool watchdog = client.WatchdogDisconnect != null;
            string reason = string.IsNullOrWhiteSpace(info.Summary) ? "Unknown" : info.Summary;

            if (!string.IsNullOrEmpty(info.ErrorCode) && info.ErrorCode.All(char.IsDigit) &&
                !reason.Contains(info.ErrorCode, StringComparison.Ordinal))
            {
                reason += " (error " + info.ErrorCode + ")";
            }

            DateTime started = client.LaunchTime.Kind == DateTimeKind.Local ? client.LaunchTime.ToUniversalTime() : client.LaunchTime;
            TimeSpan uptime = DateTime.UtcNow - started;
            reason += " · after " + SessionHistoryManager.FormatUptime(uptime);

            string game = YtzGameFor(client.Pid, client);
            _ytzHistory.Add(watchdog ? SessionEventKind.WatchdogClose : SessionEventKind.Disconnect,
                client.Alias, game, reason, client.Pid);

            // Phase 8: rich Discord webhook alert (disconnect or watchdog freeze).
            YtzHookDisconnect(client, info, watchdog, uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime, game);

            if (!string.IsNullOrWhiteSpace(client.Alias)) _ytzLastDisconnectUtc[client.Alias] = DateTime.UtcNow;
        }
        catch
        {
            // Logging must never break Auto-Rejoin.
        }
    }

    /// <summary>Auto-Rejoin relaunched alias; the recovery is logged once its client is tracked.</summary>
    private void YtzNoteRejoinLaunched(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return;
        _ytzPendingRecoveries[alias] = DateTime.UtcNow;
    }

    private void YtzLogRejoinFailure(string alias, string reason, bool stopped)
    {
        try
        {
            _ytzHistory?.Add(stopped ? SessionEventKind.RejoinStopped : SessionEventKind.RejoinFailed, alias, string.Empty, reason);
        }
        catch
        {
            // Logging must never break Auto-Rejoin.
        }
    }

    /// <summary>Every second (strap UI timer): new clients, late game names, stale recoveries.</summary>
    private void TickYtzPhase6()
    {
        if (_ytzHistory == null) return;

        try
        {
            DateTime now = DateTime.UtcNow;
            List<TrackedClient> clients = _processes.GetTrackedClients();
            var live = new HashSet<int>();

            foreach (TrackedClient client in clients)
            {
                if (client.Exited || client.Pid <= 0) continue;
                live.Add(client.Pid);

                if (!_ytzSeenPids.Add(client.Pid) || !_ytzSeenInit) continue;

                SessionHistoryEntry entry;
                string game = YtzGameFor(client.Pid, client);

                if (_ytzPendingRecoveries.Remove(client.Alias, out DateTime launchedUtc) &&
                    now - launchedUtc < TimeSpan.FromMinutes(10))
                {
                    bool knownDrop = _ytzLastDisconnectUtc.TryGetValue(client.Alias, out DateTime downUtc);
                    string downtime = knownDrop
                        ? "back online " + SessionHistoryManager.FormatUptime(now - downUtc) + " after the disconnect"
                        : "back online";
                    entry = _ytzHistory.Add(SessionEventKind.Rejoined, client.Alias, game,
                        downtime + " · " + DescribeYtzMode(client), client.Pid);

                    // Phase 8: rich Discord webhook alert (recovery with uptime and downtime).
                    YtzHookRecovered(client, game, knownDrop ? now - downUtc : null);
                }
                else
                {
                    entry = _ytzHistory.Add(SessionEventKind.SessionStart, client.Alias, game,
                        (client.IsMain ? "Main account" : "Alt") + " · " + DescribeYtzMode(client), client.Pid);
                }

                if (IsYtzPlaceholderGame(game)) _ytzGamePending.Add((entry, now.AddMinutes(3)));
            }

            // The first pass only learns the clients that were already running.
            _ytzSeenInit = true;
            _ytzSeenPids.RemoveWhere(pid => !live.Contains(pid));

            // Fill in game titles once the server tracker knows them.
            for (int i = _ytzGamePending.Count - 1; i >= 0; i--)
            {
                (SessionHistoryEntry entry, DateTime until) = _ytzGamePending[i];
                ServerSession? session = _strapServerTracker?.Sessions.FirstOrDefault(s => s.Pid == entry.Pid);

                if (session != null && !IsYtzPlaceholderGame(session.CurrentGameName))
                {
                    _ytzHistory.UpdateGame(entry, session.CurrentGameName);
                    _ytzGamePending.RemoveAt(i);
                }
                else if (now > until)
                {
                    _ytzGamePending.RemoveAt(i);
                }
            }

            // A relaunch whose client never showed up.
            foreach (string alias in _ytzPendingRecoveries.Where(kv => now - kv.Value > TimeSpan.FromMinutes(5))
                         .Select(kv => kv.Key).ToList())
            {
                _ytzPendingRecoveries.Remove(alias);
                _ytzHistory.Add(SessionEventKind.RejoinFailed, alias, string.Empty,
                    "Relaunched, but no client was tracked within 5 minutes");
            }
        }
        catch
        {
            // Never break the UI timer.
        }
    }

    private void RefreshYtzHistory(bool force = false)
    {
        SessionHistoryManager? history = _ytzHistory;
        if (history == null || dgvYtzHistory == null) return;

        DateTime since = DateTime.UtcNow.AddHours(-24);
        (int disconnects, int watchdog, int recoveries, int failures) = history.CountSince(since);

        lblYtzWatchdogStats.Text =
            $"Last 24 h: {disconnects} disconnect{(disconnects == 1 ? string.Empty : "s")} " +
            $"({watchdog} by the watchdog) · {recoveries} recover{(recoveries == 1 ? "y" : "ies")}" +
            (failures > 0 ? $" · {failures} failed" : string.Empty);
        lblYtzWatchdogStats.ForeColor = failures > 0 ? StrapPalette.Amber
            : disconnects > 0 ? StrapPalette.Text
            : StrapPalette.Muted;

        if (!force && history.Version == _ytzHistoryShownVersion) return;
        _ytzHistoryShownVersion = history.Version;

        List<SessionHistoryEntry> entries = history.GetEntries();
        lblYtzHistoryCount.Text = entries.Count == 0
            ? "No events yet. Launches, disconnects and recoveries appear here."
            : $"{entries.Count} of {SessionHistoryManager.MaxEntries} entries · newest first · StrapData\\{SessionHistoryManager.FileName}";

        int height = S(_strapSettings.CompactRows ? 22 : 28);
        DateTime today = DateTime.Now.Date;

        dgvYtzHistory.SuspendLayout();
        try
        {
            dgvYtzHistory.Rows.Clear();

            foreach (SessionHistoryEntry entry in entries)
            {
                DateTime local = entry.TimeUtc.ToLocalTime();
                string time = local.Date == today
                    ? local.ToString("HH:mm:ss", CultureInfo.CurrentCulture)
                    : local.ToString("ddd d MMM HH:mm", CultureInfo.CurrentCulture);

                int index = dgvYtzHistory.Rows.Add(time, entry.KindText, YtzName(entry.Account), entry.Game, entry.Reason);
                DataGridViewRow row = dgvYtzHistory.Rows[index];
                row.Height = height;
                row.Cells[1].Style.ForeColor = entry.Kind switch
                {
                    SessionEventKind.Rejoined => StrapPalette.Emerald,
                    SessionEventKind.SessionStart => StrapPalette.Blue,
                    SessionEventKind.Disconnect => StrapPalette.Amber,
                    _ => StrapPalette.Coral
                };
                row.Cells[4].ToolTipText = entry.Reason;
            }

            dgvYtzHistory.ClearSelection();
        }
        finally
        {
            dgvYtzHistory.ResumeLayout();
        }

        btnYtzClearHistory.Enabled = entries.Count > 0;
    }

    private void BtnYtzClearHistory_Click(object? sender, EventArgs e)
    {
        if (_ytzHistory == null || _ytzHistory.Count == 0) return;

        DialogResult answer = MessageBox.Show(this,
            $"Delete all {_ytzHistory.Count} entries of the session and watchdog log?\n\nThis cannot be undone.",
            "Clear Log", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.Yes) return;

        _ytzHistory.Clear();
        _ytzGamePending.Clear();
        RefreshYtzHistory(force: true);
    }

    // =====================================================================
    // Mod files
    // =====================================================================

    private void RefreshYtzModFiles(bool force = false)
    {
        AssetModManager? mods = _strapMods;
        if (mods == null || dgvYtzModFiles == null || _ytzModFilesBusy) return;

        bool potato = segYtzModFiles.SelectedIndex == 1;
        string folder = potato ? mods.PotatoFolder : mods.ModsFolder;

        // Re-list only when the folder changed (file count + newest write), or on request.
        string key;
        try
        {
            var info = new DirectoryInfo(folder);
            key = info.Exists ? folder + "|" + info.LastWriteTimeUtc.Ticks : folder + "|missing";
        }
        catch
        {
            key = folder + "|error";
        }

        if (!force && key == _ytzModFilesKey) return;
        _ytzModFilesKey = key;
        _ytzModFilesBusy = true;

        _ = Task.Run(() =>
        {
            var rows = new List<(string Path, long Size)>();
            int total = 0;
            long bytes = 0;

            try
            {
                if (Directory.Exists(folder))
                {
                    foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    {
                        string name = Path.GetFileName(file);
                        string relative = Path.GetRelativePath(folder, file);
                        bool atRoot = relative.IndexOfAny(new[] { '\\', '/' }) < 0;

                        // Index, manifest and readme files are not content.
                        if (name.StartsWith(".", StringComparison.Ordinal) ||
                            (atRoot && (name.Equals(AssetModManager.ReadmeFileName, StringComparison.OrdinalIgnoreCase) ||
                                        name.Equals(AssetModManager.ManifestFileName, StringComparison.OrdinalIgnoreCase))))
                        {
                            continue;
                        }

                        long size = 0;
                        try { size = new FileInfo(file).Length; } catch { }

                        total++;
                        bytes += size;
                        if (rows.Count < YtzModFilesMaxRows) rows.Add((relative, size));
                    }
                }
            }
            catch
            {
                // Show what was found.
            }

            return (rows, total, bytes);
        }).ContinueWith(t =>
        {
            _ytzModFilesBusy = false;
            if (IsDisposed || t.IsFaulted) return;

            (List<(string Path, long Size)> rows, int total, long bytes) = t.Result;
            int height = S(_strapSettings.CompactRows ? 22 : 28);

            dgvYtzModFiles.SuspendLayout();
            try
            {
                dgvYtzModFiles.Rows.Clear();
                foreach ((string path, long size) in rows.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase))
                {
                    int index = dgvYtzModFiles.Rows.Add(path, FormatYtzBytes(size));
                    dgvYtzModFiles.Rows[index].Height = height;
                }

                dgvYtzModFiles.ClearSelection();
            }
            finally
            {
                dgvYtzModFiles.ResumeLayout();
            }

            string which = potato ? "Mods-Potato" : "Mods";
            lblYtzModFilesCount.Text = total == 0
                ? (potato ? "Mods-Potato is empty: press Generate Potato Textures." : "Mods is empty: drop files here in content\\ layout (fonts\\, sounds\\, textures\\...).")
                : $"{total} file{(total == 1 ? string.Empty : "s")} in {which} · {FormatYtzBytes(bytes)}" +
                  (total > rows.Count ? $" · first {rows.Count} shown" : string.Empty);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static string FormatYtzBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
        if (bytes >= 1024L * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.CurrentCulture) + " KB";
        return bytes.ToString(CultureInfo.CurrentCulture) + " B";
    }

    // =====================================================================
    // Page refresh (from RefreshStrapVisiblePage)
    // =====================================================================

    private void RefreshYtzPhase6Page(TabPage? page)
    {
        if (page == tabStrapPerformance) RefreshYtzWindowStatus();
        else if (page == tabStrapWatchdog) RefreshYtzHistory();
        else if (page == tabStrapMods) RefreshYtzModFiles();
    }
}
