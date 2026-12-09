// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>
/// v2.3: the Health Dashboard page (both modes). Hosts ClientHealthControl, feeds
/// ClientHealthMonitor with the state Form1's services already keep (Main PIDs, Solo Game Boost,
/// live ping, FastFlag profile and preset, the theme manager) and samples only while the page is
/// visible: once when it opens, then every 3 s, on a worker thread.
/// </summary>
public partial class Form1
{
    private TabPage tabYtzHealth = null!;
    private ClientHealthControl ytzHealthView = null!;
    private readonly ClientHealthMonitor _ytzHealthMonitor = new();
    private System.Windows.Forms.Timer? _ytzHealthTimer;

    /// <summary>The monitor behind the dashboard (for future Auto Heal, exports and graphs).</summary>
    internal ClientHealthMonitor YtzHealthMonitor => _ytzHealthMonitor;

    private void BuildYtzV23Pages()
    {
        tabYtzHealth = NewStrapPage("tabYtzHealth", "Health Dashboard");

        ytzHealthView = new ClientHealthControl
        {
            Name = "ytzHealthDashboard",
            Bounds = YtzScaled(new Rectangle(16, 12, ClientHealthControl.DesignWidth, ClientHealthControl.DesignHeight))
        };
        ytzHealthView.RefreshRequested += async (_, _) =>
        {
            _ytzHealthMonitor.InvalidateSlowChecks();
            await SampleYtzHealthAsync();
        };
        tabYtzHealth.Controls.Add(ytzHealthView);

        _ytzHealthTimer = new System.Windows.Forms.Timer(components) { Interval = (int)ClientHealthMonitor.PollInterval.TotalMilliseconds };
        _ytzHealthTimer.Tick += async (_, _) => await SampleYtzHealthAsync();

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            bool visible = tabMain.SelectedTab == tabYtzHealth;
            if (_ytzHealthTimer == null) return;
            if (!visible)
            {
                _ytzHealthTimer.Stop();
                return;
            }

            _ytzHealthTimer.Start();
            await SampleYtzHealthAsync();
        };

        FormClosed += (_, _) => _ytzHealthTimer?.Stop();
    }

    /// <summary>Gathers the inputs on the UI thread, samples on a worker and shows the result. Never throws.</summary>
    private async Task SampleYtzHealthAsync()
    {
        try
        {
            if (IsDisposed || tabMain.SelectedTab != tabYtzHealth) return;

            ClientHealthInputs inputs = YtzHealthInputs();
            ClientHealthSnapshot? snapshot = await _ytzHealthMonitor.SampleAsync(inputs);
            if (snapshot == null || IsDisposed) return;

            ytzHealthView.ShowSnapshot(snapshot);
            int issues = snapshot.Issues.Count;
            _strapTips?.SetToolTip(ytzHealthView, "Health " + snapshot.Score + " / 100 (" + HealthScore.BandName(snapshot.Band) + "), " +
                                                  issues + " issue" + (issues == 1 ? "" : "s"));
        }
        catch
        {
            // Diagnostics never break the app; the next tick tries again.
        }
    }

    /// <summary>Layout audit: waits (up to 10 s) until the dashboard shows a real sample.</summary>
    private async Task WaitForYtzHealthSampleAsync()
    {
        DateTime start = DateTime.UtcNow;
        await SampleYtzHealthAsync();
        while (ytzHealthView.Snapshot.TakenUtc == DateTime.MinValue && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(200);
            await SampleYtzHealthAsync();
        }

        Application.DoEvents();
    }

    private ClientHealthInputs YtzHealthInputs(bool background = false)
    {
        ServerSession? session = PickStrapPrimarySession();
        bool inGame = session != null && session.InGame && session.ServerIp.Length > 0;

        int? ping = null;
        string source = string.Empty;
        if (inGame)
        {
            PingReading? reading = _ytzLivePing?.Latest;
            if (reading != null && reading.Measured && reading.Ip == session!.ServerIp && DateTime.UtcNow - reading.AtUtc < TimeSpan.FromSeconds(20))
            {
                ping = reading.Milliseconds;
                source = reading.Method;
            }
        }

        YtzPresetCard? preset = YtzPresetCards.FirstOrDefault(c => c.Preset.ToString() == _strapSettings.ActivePreset);
        string profile = _strapEngine?.ActiveProfileName ?? string.Empty;

        return new ClientHealthInputs
        {
            DataFolder = StrapDataFolder,
            MainPids = YtzMainPids().ToList(),
            Boost = _ytzBoost?.Status ?? (_strapSettings.SoloGameBoost
                ? new SoloBoostStatus(true, false, 0, false, 0, "Applied when your Solo game starts.")
                : SoloBoostStatus.Off),
            InGame = inGame,
            PingMs = ping,
            PingSource = source,
            ActiveProfile = Regex.Replace(profile, "(?<=[a-z])(?=[A-Z])", " "),
            ActivePreset = preset?.ShortName,
            Theme = _ytzClientTheme,
            ThemeSyncEnabled = _strapSettings.ClientThemeSync,
            Background = background
        };
    }
}
