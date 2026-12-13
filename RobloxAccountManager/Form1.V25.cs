// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.5: the Diagnostics &amp; Analytics Center page (third page of "Health &amp; Diagnostics",
/// both modes). No storage or monitor of its own:
/// <list type="bullet">
/// <item>health: ClientHealthMonitor (Latest, History, the Sampled event), sampled every 3 s
/// while the page is open and once a minute by the v2.4 heartbeat;</item>
/// <item>repairs: RepairHistoryManager (Entries, the Changed event);</item>
/// <item>numbers: DiagnosticsAnalyzer; the export: DiagnosticReport (scrubbed text, saved only
/// where the user picks, never uploaded).</item>
/// </list>
/// </summary>
public partial class Form1
{
    private TabPage tabYtzDiagnostics = null!;
    private DiagnosticsCenterControl ytzDiagnosticsView = null!;
    private System.Windows.Forms.Timer? _ytzDiagnosticsTimer;
    private bool _ytzDiagnosticsShown;

    private void BuildYtzV25Pages()
    {
        tabYtzDiagnostics = NewStrapPage("tabYtzDiagnostics", "Diagnostics");

        ytzDiagnosticsView = new DiagnosticsCenterControl
        {
            Name = "ytzDiagnosticsCenter",
            Bounds = YtzScaled(new Rectangle(16, 12, DiagnosticsCenterControl.DesignWidth, DiagnosticsCenterControl.DesignHeight))
        };
        ytzDiagnosticsView.ExportRequested += async (_, _) => await ExportYtzDiagnosticReportAsync();
        tabYtzDiagnostics.Controls.Add(ytzDiagnosticsView);

        _ytzDiagnosticsTimer = new System.Windows.Forms.Timer(components) { Interval = (int)ClientHealthMonitor.PollInterval.TotalMilliseconds };
        _ytzDiagnosticsTimer.Tick += async (_, _) => await SampleYtzDiagnosticsAsync();

        // Every new sample (any page or the heartbeat) and every new repair updates the page while it is open.
        _ytzHealthMonitor.Sampled += _ => PostYtzDiagnosticsRefresh(repairs: false);
        YtzRepairHistory.Changed += () => PostYtzDiagnosticsRefresh(repairs: true);

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (_ytzDiagnosticsTimer == null) return;
            if (tabMain.SelectedTab != tabYtzDiagnostics)
            {
                _ytzDiagnosticsTimer.Stop();
                return;
            }

            _ytzDiagnosticsTimer.Start();
            ShowYtzDiagnostics(repairs: true);
            await SampleYtzDiagnosticsAsync();
        };

        FormClosed += (_, _) => _ytzDiagnosticsTimer?.Stop();

        BuildYtzV25MaintenancePage(); // v2.5 Maintenance Suite
        BuildYtzV26HistoryPage();     // v2.6 History (Day / Week / Month)
        BuildYtzV27Pages();           // v2.7 Gaming Performance, GPU & Profiles
        BuildYtzV28Pages();           // v2.8 Performance Intelligence, Graphics, Launch Method, Privacy & Security
        BuildYtzV29Pages();         // v2.9 Launch Compatibility, Insights, Transparency
        BuildYtzV30Pages();         // v3.0 Security & Transparency, Launch History
        PolishYtzSidebarCredit();      // v2.5 UI polish
    }

    /// <summary>
    /// v2.5 polish: the sidebar attribution line showed "Built by YTZ / Cooper_ja…". It now uses the
    /// full width beside the logo and the compact credit font when needed, so it is never cut.
    /// </summary>
    private void PolishYtzSidebarCredit()
    {
        void Fit()
        {
            if (lblStrapAppSub == null || pnlStrapSidebar == null) return;
            lblStrapAppSub.AutoEllipsis = false;
            lblStrapAppSub.Width = pnlStrapSidebar.Width - lblStrapAppSub.Left - S(4);
            int needed = TextRenderer.MeasureText(AppBrand.Credit, StrapFonts.Small, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            lblStrapAppSub.Font = needed <= lblStrapAppSub.Width ? StrapFonts.Small : StrapFonts.Credit;
            lblStrapAppSub.Text = AppBrand.Credit;
            _strapTips?.SetToolTip(lblStrapAppSub, AppBrand.Credit + "  ·  " + AppBrand.Copyright + "  ·  GPL-3.0");
        }

        Fit();
        DpiChanged += (_, _) => BeginInvoke(new Action(Fit));
        pnlStrapSidebar.Resize += (_, _) => Fit();
    }

    private void ReapplyYtzV25Chrome()
    {
        if (ytzDiagnosticsView == null) return;
        ReapplyStrapChromeTo(tabYtzDiagnostics);
        ytzDiagnosticsView.ApplyTheme();
    }

    private async Task SampleYtzDiagnosticsAsync()
    {
        try
        {
            // v2.7: the same 3-second timer also drives the Gaming Performance pages while one is open.
            if (IsDisposed || (tabMain.SelectedTab != tabYtzDiagnostics && !YtzGamingPageOpen)) return;
            await _ytzHealthMonitor.SampleAsync(YtzHealthInputs()); // Sampled shows it.
        }
        catch
        {
            // The next tick tries again.
        }
    }

    /// <summary>From any thread: refresh the page on the UI thread if it is open.</summary>
    private void PostYtzDiagnosticsRefresh(bool repairs)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && tabMain.SelectedTab == tabYtzDiagnostics) ShowYtzDiagnostics(repairs);
            }));
        }
        catch
        {
            // Closing.
        }
    }

    /// <summary>Health, history and (when asked or first shown) the repair figures.</summary>
    private void ShowYtzDiagnostics(bool repairs)
    {
        DateTime now = DateTime.UtcNow;
        ClientHealthSnapshot snapshot = _ytzHealthMonitor.Latest;
        IReadOnlyList<(DateTime AtUtc, int Score)> history = _ytzHealthMonitor.History;

        ytzDiagnosticsView.ShowHealth(snapshot);
        ytzDiagnosticsView.ShowHistory(
            DiagnosticsAnalyzer.HistoryStats(history, snapshot.TakenUtc == DateTime.MinValue ? null : snapshot.Score, now), history, now);

        if (repairs || !_ytzDiagnosticsShown)
        {
            IReadOnlyList<RepairHistoryEntry> entries = YtzRepairHistory.Entries;
            ytzDiagnosticsView.ShowRepairs(entries, DiagnosticsAnalyzer.Repairs(entries), DiagnosticsAnalyzer.HourlyActivity(entries, now));
        }

        _ytzDiagnosticsShown = _ytzDiagnosticsShown || snapshot.TakenUtc != DateTime.MinValue;
    }

    /// <summary>Layout audit: waits (up to 10 s) for a real sample, like the other health pages.</summary>
    private async Task WaitForYtzDiagnosticsSampleAsync()
    {
        DateTime start = DateTime.UtcNow;
        ShowYtzDiagnostics(repairs: true);
        await SampleYtzDiagnosticsAsync();
        while (_ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(200);
            await SampleYtzDiagnosticsAsync();
        }

        ShowYtzDiagnostics(repairs: true);
        Application.DoEvents();
    }

    // =====================================================================
    // Export
    // =====================================================================

    /// <summary>
    /// v2.5 "Export Diagnostic Package": a fresh sample, then
    /// YTZStrap-Diagnostic-Package-YYYYMMDD-HHMMSS.zip (Diagnostic Report, Health, Repair History,
    /// Analytics and Snapshot summaries), scrubbed, saved only where the user picks.
    /// </summary>
    private async Task ExportYtzDiagnosticReportAsync()
    {
        if (StartupOptions.LayoutAuditFolder != null) return; // An audit never writes reports.

        ytzDiagnosticsView.SetExporting(true);
        try
        {
            await _ytzHealthMonitor.SampleAsync(YtzHealthInputs());
            if (IsDisposed) return;

            DateTime now = DateTime.UtcNow;
            (ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics, IReadOnlyList<RepairHistoryEntry> entries) = YtzDiagnosticsData(now);
            IReadOnlyList<(string Name, string Text)> package = DiagnosticPackage.Build(snapshot, stats, analytics, entries,
                MaintenanceRecommender.Recommend(snapshot, stats, analytics), YtzSnapshots.List(),
                IsStrapSoloMode ? "Solo Strap" : "Multi-Alt", now, _ytzGaming.Latest,  // v2.7: + Gaming Performance, Backup & Restore Health
                YtzV28DiagnosticEntries().Concat(YtzV29DiagnosticEntries()).Concat(YtzV30DiagnosticEntries()).ToList()); // v2.8 + v2.9: Graphics, Trends, Hardware, Profile Review

            using var dialog = new SaveFileDialog
            {
                Title = "Export Diagnostic Package",
                FileName = DiagnosticPackage.FileNameFor(DateTime.Now),
                Filter = "Diagnostic package (*.zip)|*.zip",
                DefaultExt = "zip",
                AddExtension = true,
                OverwritePrompt = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            string file = dialog.FileName;
            await Task.Run(() => DiagnosticPackage.Write(file, package));
            lblStatus.Text = "Diagnostic package saved as " + Path.GetFileName(file) + ": " + package.Count +
                             " files, no names, paths, addresses or machine identifiers.";
        }
        catch (Exception ex)
        {
            if (!IsDisposed) lblStatus.Text = "Diagnostic package not saved: " + DiagnosticReport.Sanitize(ex.Message);
        }
        finally
        {
            if (!IsDisposed) ytzDiagnosticsView.SetExporting(false);
        }
    }
}