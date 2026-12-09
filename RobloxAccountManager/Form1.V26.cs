// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.6 History page (Health &amp; Diagnostics > History): Day / Week / Month trends.
/// <list type="bullet">
/// <item>Built only from what is already stored: ClientHealthMonitor.History (the live hour), the
/// saved health snapshots, the maintenance log's scores and RepairHistoryManager's repairs, through
/// DiagnosticsAnalyzer.Trend. No new storage, monitor or timer.</item>
/// <item>Refreshes when it is opened, after a new sample (the one-minute heartbeat) and after a
/// repair; nothing runs while it is hidden.</item>
/// </list>
/// </summary>
public partial class Form1
{
    private TabPage tabYtzHistory = null!;
    private HistoryDashboardControl ytzHistoryView = null!;
    private HistoryPeriod _ytzHistoryPeriod = HistoryPeriod.Day;

    private void BuildYtzV26HistoryPage()
    {
        tabYtzHistory = NewStrapPage("tabYtzHistory", "History");

        ytzHistoryView = new HistoryDashboardControl
        {
            Name = "ytzHistoryDashboard",
            Bounds = YtzScaled(new Rectangle(16, 12, HistoryDashboardControl.DesignWidth, HistoryDashboardControl.DesignHeight))
        };
        ytzHistoryView.PeriodChanged += (_, period) =>
        {
            _ytzHistoryPeriod = period;
            ShowYtzHistory();
        };
        ytzHistoryView.SaveSnapshotRequested += (_, _) =>
        {
            SaveYtzSnapshot();
            ShowYtzHistory();
        };
        tabYtzHistory.Controls.Add(ytzHistoryView);

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (tabMain.SelectedTab != tabYtzHistory) return;
            ShowYtzHistory();
            if (_ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue || DateTime.UtcNow - _ytzHealthMonitor.Latest.TakenUtc > TimeSpan.FromSeconds(30))
            {
                await _ytzHealthMonitor.SampleAsync(YtzHealthInputs()); // Sampled refreshes the page.
            }
        };

        _ytzHealthMonitor.Sampled += _ => PostYtzHistoryRefresh();
        YtzRepairHistory.Changed += PostYtzHistoryRefresh;
    }

    private void ReapplyYtzHistoryChrome()
    {
        if (ytzHistoryView == null) return;
        ReapplyStrapChromeTo(tabYtzHistory);
        ytzHistoryView.ApplyTheme();
    }

    private void PostYtzHistoryRefresh()
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && tabMain.SelectedTab == tabYtzHistory) ShowYtzHistory();
            }));
        }
        catch
        {
            // Closing.
        }
    }

    /// <summary>The page from the stored data (no sampling). Never throws.</summary>
    private void ShowYtzHistory()
    {
        if (ytzHistoryView == null) return;

        try
        {
            DateTime now = DateTime.UtcNow;
            PeriodTrend trend = DiagnosticsAnalyzer.Trend(_ytzHistoryPeriod, now,
                _ytzHealthMonitor.History,
                YtzSnapshots.List().Select(s => (s.TakenUtc, s.Score)),
                (_strapSettings.MaintenanceLog ?? new List<MaintenanceRunRecord>()).Select(r => (r.AtUtc, r.Score)),
                YtzRepairHistory.Entries);
            ytzHistoryView.ShowTrend(trend, now);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "The history could not be shown: " + CrashLog.Scrub(ex.Message);
        }
    }

    /// <summary>Layout audit: a real sample before the page is checked.</summary>
    private async Task WaitForYtzHistorySampleAsync()
    {
        DateTime start = DateTime.UtcNow;
        while (_ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
        {
            await _ytzHealthMonitor.SampleAsync(YtzHealthInputs());
            await Task.Delay(200);
        }

        ShowYtzHistory();
        Application.DoEvents();
    }
}
