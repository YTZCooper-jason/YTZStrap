// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v2.9 Performance Intelligence Refinement &amp; Launch Compatibility. Three pages, each extending
/// an existing system (no new background service, monitor, analytics or storage):
/// <list type="bullet">
/// <item>Appearance > Compatibility: Launch Validation, the RobloxPlayerBeta Compatibility
/// Fallback, the detected Roblox processes and third-party tools (LaunchMethods);</item>
/// <item>Windows &amp; Gaming > Insights: Historical Trends (snapshot store, Verification History,
/// live analysis), limiter explanations, the Performance Confidence and hardware recommendations;</item>
/// <item>About > Transparency: how launch methods, backups, data, cookies, diagnostics, config
/// backups and reports are handled.</item>
/// </list>
/// The third launch method (RobloxPlayerBeta Launch) lives in LaunchMethods / RobloxLauncher.
/// </summary>
public partial class Form1
{
    private TabPage tabYtzLaunchCompat = null!;
    private TabPage tabYtzInsights = null!;
    private TabPage tabYtzTransparency = null!;
    private LaunchCompatibilityControl ytzLaunchCompatView = null!;
    private PerformanceInsightsControl ytzInsightsView = null!;
    private PrivacySecurityControl ytzTransparencyView = null!;
    private DateTime _ytzInsightsShownUtc = DateTime.MinValue;

    /// <summary>v2.9: one reading of everything the launch pages show.</summary>
    private sealed record YtzLaunchState(
        LaunchValidationReport Report,
        LaunchRecommendation Recommendation,
        IReadOnlyList<RobloxProcessInfo> Clients,
        IReadOnlyList<ThirdPartyTool> Tools,
        bool ProcessesRead,
        LaunchMethodMismatch? Mismatch,   // v3.0 launch validation
        HandlerOwnership Handler);        // v3.0 handler ownership validation

    private bool YtzInsightsOpen => tabYtzInsights != null && tabMain.SelectedTab == tabYtzInsights;

    private void BuildYtzV29Pages()
    {
        Rectangle bounds = YtzScaled(new Rectangle(16, 12, GamingDashboardBase.DesignWidth, GamingDashboardBase.DesignHeight));

        tabYtzLaunchCompat = NewStrapPage("tabYtzLaunchCompat", "Compatibility");
        ytzLaunchCompatView = new LaunchCompatibilityControl { Name = "ytzLaunchCompatibility", Bounds = bounds };
        ytzLaunchCompatView.ValidateRequested += (_, _) => ValidateYtzLaunchMethod();
        ytzLaunchCompatView.UseRecommendedRequested += (_, method) => SetYtzLaunchMethod(method);
        tabYtzLaunchCompat.Controls.Add(ytzLaunchCompatView);

        tabYtzInsights = NewStrapPage("tabYtzInsights", "Insights");
        ytzInsightsView = new PerformanceInsightsControl { Name = "ytzPerformanceInsights", Bounds = bounds };
        ytzInsightsView.SaveSnapshotRequested += (_, _) =>
        {
            SaveYtzSnapshot(); // the v2.5 snapshot store: one more trend point
            ShowYtzInsights();
        };
        tabYtzInsights.Controls.Add(ytzInsightsView);

        tabYtzTransparency = NewStrapPage("tabYtzTransparency", "Transparency");
        ytzTransparencyView = new PrivacySecurityControl(TrustCatalog.TransparencyCards()) { Name = "ytzTransparency", Bounds = bounds }; // v3.0: generated from the catalogs
        tabYtzTransparency.Controls.Add(ytzTransparencyView);

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (tabMain.SelectedTab == tabYtzLaunchCompat)
            {
                ShowYtzLaunchCompatibility(ReadYtzLaunchState(detectProcesses: true));
            }
            else if (tabMain.SelectedTab == tabYtzInsights)
            {
                await RefreshYtzGraphicsAsync(); // the GPU assignment feeds the hardware recommendations
                ShowYtzInsights();
            }
        };

        // v2.9 Compatibility Fallback: a Standard Roblox Launch is verified once its client is seen
        // running as RobloxPlayerBeta.exe (one check per launch, ~20 s later; no background service).
        RobloxLauncher.ClientStarted += method =>
        {
            if (!LaunchMethods.IsStandard(method) || StartupOptions.LayoutAuditFolder != null) return;
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(20));
                    if (!IsDisposed) VerifyYtzStandardLaunch(await Task.Run(() => RobloxProcessIdentity.Detect(_strapSettings.LaunchMethod)));
                }));
            }
            catch
            {
                // Closing.
            }
        };

        ShowYtzLaunchCompatibility(ReadYtzLaunchState(detectProcesses: false));
    }

    private void ReapplyYtzV29Chrome()
    {
        if (ytzInsightsView == null) return;
        foreach (TabPage page in new[] { tabYtzLaunchCompat, tabYtzInsights, tabYtzTransparency }) ReapplyStrapChromeTo(page);
        ytzLaunchCompatView.ApplyTheme();
        ytzInsightsView.ApplyTheme();
        ytzTransparencyView.ApplyTheme();
    }

    // =====================================================================
    // Launch compatibility
    // =====================================================================

    /// <summary>Validation, tools, (optionally) the running clients and the recommendation. Reads only.</summary>
    private YtzLaunchState ReadYtzLaunchState(bool detectProcesses)
    {
        string method = _strapSettings.LaunchMethod;
        IReadOnlyList<ThirdPartyTool> tools = StartupOptions.LayoutAuditFolder != null ? Array.Empty<ThirdPartyTool>() : ThirdPartyTools.Detect();
        bool read = detectProcesses && !LiveClientGuard.BackgroundTuneDisabled;
        IReadOnlyList<RobloxProcessInfo> clients = read ? RobloxProcessIdentity.Detect(method) : Array.Empty<RobloxProcessInfo>();
        if (read) VerifyYtzStandardLaunch(clients);

        // v3.0: the newest launch since the method was chosen must have run the client it starts.
        LaunchMethodMismatch? mismatch = LaunchMethodMismatch.Find(method, LaunchHistoryStore.Load(), _strapSettings.LaunchMethodChangedUtc);
        HandlerOwnership handler = BootstrapLauncher.ReadHandlerOwnership();
        LaunchValidationReport report = LaunchMethods.ValidateDetailed(method, tools, read ? clients : null, mismatch);
        bool enhancedReady = LaunchMethods.IsEnhanced(method) ? report.Summary.Ready : LaunchMethods.Validate(LaunchMethods.Enhanced).Ready;
        LaunchRecommendation recommendation = LaunchMethods.Recommend(method, tools, clients, _strapSettings.StandardLaunchVerifiedUtc, enhancedReady, DateTime.UtcNow);
        return new YtzLaunchState(report, recommendation, clients, tools, read, mismatch, handler);
    }

    private void ShowYtzLaunchCompatibility(YtzLaunchState state)
    {
        ytzLaunchCompatView?.ShowState(state.Report, state.Recommendation, state.Clients, state.Tools, state.ProcessesRead);
    }

    /// <summary>Records a verified Standard launch: one of its clients runs as RobloxPlayerBeta.exe.</summary>
    private void VerifyYtzStandardLaunch(IReadOnlyList<RobloxProcessInfo> clients)
    {
        if (StartupOptions.LayoutAuditFolder != null) return;
        if (!clients.Any(c => c.Method == LaunchMethods.Standard && c.IsPlayerBetaName)) return;
        if (_strapSettings.StandardLaunchVerifiedUtc is DateTime last && DateTime.UtcNow - last < TimeSpan.FromHours(1)) return;
        _strapSettings.StandardLaunchVerifiedUtc = DateTime.UtcNow;
        SaveStrapSettings();
    }

    /// <summary>Launch-Method.txt of the diagnostic package (no paths).</summary>
    private string YtzLaunchMethodText()
    {
        YtzLaunchState state = ReadYtzLaunchState(detectProcesses: true);
        return LaunchMethods.ToText(_strapSettings.LaunchMethod, state.Report, state.Recommendation, state.Clients, state.Tools, _strapSettings.LaunchMethodMigratedFrom) +
               "Standard launch verified: " + (_strapSettings.StandardLaunchVerifiedUtc is DateTime v ? v.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC" : "never") + Environment.NewLine +
               "Last launch (this session): " + DiagnosticReport.Sanitize(string.IsNullOrEmpty(RobloxLauncher.LastLaunchMethod) ? "none" : RobloxLauncher.LastLaunchMethod) + Environment.NewLine;
    }

    // =====================================================================
    // Insights
    // =====================================================================

    private GraphicsPreferenceStatus _ytzLastGraphicsStatus = GraphicsPreferenceStatus.Empty;

    private IReadOnlyList<TrendMetric> CurrentYtzTrends() =>
        PerformanceTrends.Build(_ytzGaming.Latest, _ytzGaming.History, YtzSnapshots.List(), YtzVerificationHistory, DateTime.UtcNow);

    /// <summary>The Insights page from the latest report (UI thread; called by ShowYtzV28 and on open).</summary>
    private void ShowYtzInsights()
    {
        if (ytzInsightsView == null) return;
        try
        {
            GamingReport report = _ytzGaming.Latest;
            ytzInsightsView.ShowInsights(report, CurrentYtzTrends(), YtzSnapshots.List().Count,
                HardwareRecommendations.For(report, _ytzLastGraphicsStatus, DateTime.UtcNow));
            _ytzInsightsShownUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Insights could not be shown: " + CrashLog.Scrub(ex.Message);
        }
    }

    /// <summary>The v2.9 entries of the diagnostic package (scrubbed again by DiagnosticPackage).</summary>
    private IReadOnlyList<(string Name, string Text)> YtzV29DiagnosticEntries()
    {
        GamingReport report = _ytzGaming.Latest;
        var why = new StringBuilder("WHY AM I LIMITED?").AppendLine();
        foreach (LimiterExplanation e in PerformanceExplanations.For(report))
        {
            why.AppendLine("  " + e.Question + (e.Current ? " [likely limiter now]" : e.Near ? " [close]" : string.Empty) + " " + e.Why + " This PC: " + e.Measured + ".");
        }

        why.AppendLine("PERFORMANCE CONFIDENCE");
        foreach (ConfidencePart p in PerformanceExplanations.Confidence(report.Insight)) why.AppendLine("  " + p.Name + ": " + p.Points + " / " + p.Max + " - " + p.Text);

        return new[]
        {
            ("Graphics-Assignment.txt", _ytzLastGraphicsStatus.ToText()),
            ("Performance-Trends.txt", PerformanceTrends.ToText(CurrentYtzTrends()) + Environment.NewLine + why),
            ("Hardware-Recommendations.txt", HardwareRecommendations.ToText(HardwareRecommendations.For(report, _ytzLastGraphicsStatus, DateTime.UtcNow))),
            ("Profile-Review.txt", ProfileReview.ToText(GamingProfiles.ParseTweaks(_strapSettings.GamingCustomTweaks)))
        };
    }

    /// <summary>Layout audit: real values on the v2.9 pages before they are checked.</summary>
    private async Task WaitForYtzV29PageAsync(TabPage page)
    {
        if (page == tabYtzInsights)
        {
            await WaitForYtzGamingSampleAsync();
            await RefreshYtzGraphicsAsync();
            ShowYtzInsights();
        }
        else if (page == tabYtzLaunchCompat)
        {
            ShowYtzLaunchCompatibility(ReadYtzLaunchState(detectProcesses: true));
        }

        Application.DoEvents();
    }
}
