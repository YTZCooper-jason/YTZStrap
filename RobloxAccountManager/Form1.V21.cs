// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.1: the Windows Optimization page (both modes). A banner with the summary pill and the two
/// actions, then the six tweaks in a 2-column grid, each with a live Optimized / Windows Default
/// pill and its current values. Optimizing needs the consent dialog and Windows' UAC prompt;
/// restoring needs UAC only. Status reads are read-only and run off the UI thread.
/// </summary>
public partial class Form1
{
    private TabPage tabYtzWinOpt = null!;
    private StrapPill pillYtzWinOptSummary = null!;
    private StrapButton btnYtzWinOptApply = null!;
    private StrapButton btnYtzWinOptRestore = null!;
    private Label lblYtzWinOptNote = null!;
    private readonly Dictionary<WinTweak, (StrapPill Pill, Label Now)> _ytzWinOptRows = new();
    private bool _ytzWinOptBusy;
    private bool _ytzWinOptRefreshing;

    // v2.2: the primary button reads "Re-Apply" once all six optimizations are active.
    private const string YtzWinOptApplyText = "Optimize Windows for Gaming (Admin)";
    private const string YtzWinOptReapplyText = "Re-Apply Windows Optimization (Admin)";

    /// <summary>v2.2 layout audit: both primary-button labels fit the button, whichever is showing.</summary>
    private List<string> AuditYtzWinOptButtonLabels()
    {
        var found = new List<string>();
        foreach (string text in new[] { YtzWinOptApplyText, YtzWinOptReapplyText })
        {
            int need = TextRenderer.MeasureText(text, btnYtzWinOptApply.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(16);
            if (need > btnYtzWinOptApply.Width)
            {
                found.Add("cut text: btnYtzWinOptApply needs " + need + " px, has " + btnYtzWinOptApply.Width + " (\"" + text + "\")");
            }
        }

        return found;
    }

    private void BuildYtzV21Pages()
    {
        tabYtzWinOpt = NewStrapPage("tabYtzWinOpt", "Windows Optimization");

        StrapCard banner = NewStrapCard(tabYtzWinOpt, "Tune Windows for Lower Latency",
            "Changes Windows itself, completely outside Roblox: no Roblox file, memory or packet is ever altered",
            YtzScaled(new Rectangle(16, 12, 952, 110)));
        pillYtzWinOptSummary = new StrapPill { Location = new Point(S(820), S(16)), Height = S(22) };
        pillYtzWinOptSummary.SetState("CHECKING", StrapPalette.Blue);
        banner.Controls.Add(pillYtzWinOptSummary);

        lblYtzWinOptNote = AddStrapLabel(banner,
            "Needs Administrator (UAC) approval. Your current settings are backed up first and come back in one click.",
            16, 58, 404, muted: true, StrapFonts.Small, height: 40);
        lblYtzWinOptNote.Tag = "dynamic";
        lblYtzWinOptNote.UseMnemonic = false;

        btnYtzWinOptRestore = AddStrapButton(banner, "Restore Windows Defaults", 430, 58, 214, StrapButton.ButtonKind.Secondary);
        btnYtzWinOptRestore.Enabled = false;
        btnYtzWinOptRestore.Click += async (_, _) => await RunYtzWinOptSafelyAsync(RestoreYtzWindowsAsync);
        _strapTips?.SetToolTip(btnYtzWinOptRestore,
            "Puts every Windows and GPU setting " + AppBrand.Name + " changed (the six here and any Gaming Performance profile) and your power plan back to the exact values saved in StrapData\\" +
            WindowsOptimizer.BackupFileName + " (Administrator approval). The backup is validated first.");

        btnYtzWinOptApply = AddStrapButton(banner, YtzWinOptApplyText, 656, 58, 280);
        btnYtzWinOptApply.Click += async (_, _) => await RunYtzWinOptSafelyAsync(OptimizeYtzWindowsAsync);
        _strapTips?.SetToolTip(btnYtzWinOptApply,
            "Shows exactly what changes and asks for your agreement first. Then Windows asks for Administrator (UAC) approval once.");

        const int width = 470, height = 168, gap = 12, top = 134;
        for (int i = 0; i < WindowsOptimizer.Tweaks.Count; i++)
        {
            WinTweakInfo tweak = WindowsOptimizer.Tweaks[i];
            int x = 16 + (i % 2) * (width + gap);
            int y = top + (i / 2) * (height + gap);
            StrapCard card = NewStrapCard(tabYtzWinOpt, tweak.Title, tweak.Change, YtzScaled(new Rectangle(x, y, width, height)));
            card.Name = "cardYtzWinOpt" + tweak.Id;

            var pill = new StrapPill { Location = new Point(S(16), S(62)), Height = S(22) };
            pill.SetState("CHECKING", StrapPalette.Blue);
            card.Controls.Add(pill);

            Label now = AddStrapLabel(card, "--", 168, 62, 286, muted: false, StrapFonts.Small);
            now.Tag = "dynamic";
            now.UseMnemonic = false;

            Label what = AddStrapLabel(card, tweak.What, 16, 94, 438, muted: true, StrapFonts.Small, height: 58);
            what.UseMnemonic = false;

            _ytzWinOptRows[tweak.Id] = (pill, now);
        }

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (tabMain.SelectedTab == tabYtzWinOpt) await RefreshYtzWinOptAsync();
        };
    }

    /// <summary>Reads the six settings (registry and powercfg, read-only) and updates every pill.</summary>
    private async Task RefreshYtzWinOptAsync()
    {
        if (_ytzWinOptRefreshing || pillYtzWinOptSummary == null) return;
        _ytzWinOptRefreshing = true;
        try
        {
            string data = StrapDataFolder;
            (List<WinTweakStatus> states, bool backup) = await Task.Run(() => (WindowsOptimizer.ReadStatus(data), WindowsOptimizer.HasBackup(data)));
            if (IsDisposed) return;

            foreach (WinTweakStatus state in states)
            {
                if (!_ytzWinOptRows.TryGetValue(state.Id, out (StrapPill Pill, Label Now) row)) continue;

                if (state.Optimized) row.Pill.SetState("OPTIMIZED", StrapPalette.Emerald);
                else if (state.Partly) row.Pill.SetState("PARTLY OPTIMIZED", StrapPalette.Amber);
                else if (!state.Available) row.Pill.SetState("NOT AVAILABLE", StrapPalette.Muted);
                else row.Pill.SetState("WINDOWS DEFAULT", StrapPalette.Muted);

                row.Now.Left = row.Pill.Right + S(12);
                row.Now.Width = row.Now.Parent!.Width - row.Now.Left - S(16);
                row.Now.Text = state.Now;
                _strapTips?.SetToolTip(row.Now, state.Now);
            }

            int optimized = states.Count(s => s.Optimized);
            pillYtzWinOptSummary.SetState(optimized + " / " + states.Count + " OPTIMIZED",
                optimized == states.Count ? StrapPalette.Emerald : optimized > 0 ? StrapPalette.Amber : StrapPalette.Muted);
            if (pillYtzWinOptSummary.Parent is Control banner) pillYtzWinOptSummary.Left = banner.Width - S(16) - pillYtzWinOptSummary.Width;

            // v2.2: "Re-Apply" once all six are active (Apply is idempotent, so it stays usable).
            btnYtzWinOptApply.Text = optimized == states.Count && states.Count > 0 ? YtzWinOptReapplyText : YtzWinOptApplyText;

            // Restore: whenever a backup exists or anything is optimized.
            btnYtzWinOptRestore.Enabled = !_ytzWinOptBusy && (backup || states.Any(s => s.Optimized || s.Partly));
        }
        catch
        {
            try
            {
                if (!IsDisposed) pillYtzWinOptSummary.SetState("STATUS UNKNOWN", StrapPalette.Amber);
            }
            catch
            {
                // The window is closing.
            }
        }
        finally
        {
            _ytzWinOptRefreshing = false;
        }
    }

    /// <summary>
    /// v2.2: the button handlers are async void, so anything they throw would end the app. Every
    /// failure is caught here, reported in the status bar, and the page is unlocked and refreshed.
    /// </summary>
    private async Task RunYtzWinOptSafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            try
            {
                if (IsDisposed) return;
                lblStatus.Text = "Windows Optimization: " + ex.Message;
                SetYtzWinOptBusy(false);
                await RefreshYtzWinOptAsync();
            }
            catch
            {
                // The window is closing.
            }
        }
    }

    private void SetYtzWinOptBusy(bool busy, string? note = null)
    {
        _ytzWinOptBusy = busy;
        btnYtzWinOptApply.Enabled = !busy;
        if (busy) btnYtzWinOptRestore.Enabled = false;
        if (note != null) lblStatus.Text = note;
    }

    /// <summary>Consent dialog, then the elevated apply. v2.4: returns the result (null when busy or declined) for the Repair Wizard.</summary>
    private async Task<WinOptRunResult?> OptimizeYtzWindowsAsync()
    {
        if (_ytzWinOptBusy) return null;
        if (!WindowsOptimizationConsentDialog.Ask(this))
        {
            lblStatus.Text = "Windows Optimization cancelled: nothing was changed.";
            return null;
        }

        SetYtzWinOptBusy(true, "Measuring the score before the change…");
        try
        {
            // v2.8 Performance Verification: the scores before and after, with snapshots on each side.
            GamingReport before = await SampleYtzGamingNowAsync();
            SaveYtzGamingSnapshot("Before Windows Optimization");

            SetYtzWinOptBusy(true, "Saving your current Windows settings, then waiting for Administrator approval…");
            string data = StrapDataFolder;
            WinOptRunResult result = await Task.Run(() => WindowsOptimizer.Apply(data));
            if (IsDisposed) return result;

            GamingVerificationRecord? record = null;
            if (result.Ran)
            {
                SetYtzWinOptBusy(true, "Verifying: reading the settings back and measuring the score after the change…");
                _ytzHealthMonitor.InvalidateSlowChecks();
                List<WinTweakStatus> states = await Task.Run(() => WindowsOptimizer.ReadStatus(data));
                GamingReport after = await SampleYtzGamingNowAsync();
                SaveYtzGamingSnapshot("After Windows Optimization");
                if (IsDisposed) return result;

                record = new GamingVerificationRecord
                {
                    AtUtc = DateTime.UtcNow,
                    Kind = GamingVerificationRecord.KindWindows,
                    Profile = "Windows Optimization",
                    Before = before.Score,
                    After = after.Score,
                    ReadinessBefore = before.Readiness,
                    ReadinessAfter = after.Readiness,
                    Validated = states.Count(s => s.Optimized || !s.Available),
                    Expected = states.Count,
                    RestartNeeded = true
                };
                RecordYtzVerification(record);
            }

            lblStatus.Text = result.Cancelled ? result.Message
                : result.Ran ? "✓ Windows Optimization: " + result.Message +
                               (record != null ? " Gaming Performance " + record.Before + " → " + record.After + " (" + record.ImprovementText + ")." : string.Empty) +
                               " Restart Windows for the full effect."
                : "Windows Optimization: " + result.Message;
            lblYtzWinOptNote.Text = result.Ran && result.Failed == 0
                ? "Optimized. Your original settings are saved in StrapData\\" + WindowsOptimizer.BackupFileName + ". A restart gives the full effect."
                : result.Message;
            _strapTips?.SetToolTip(lblYtzWinOptNote, lblYtzWinOptNote.Text);
            if (record != null) ShowYtzVerificationResult(record);
            return result;
        }
        finally
        {
            if (!IsDisposed)
            {
                SetYtzWinOptBusy(false);
                await RefreshYtzWinOptAsync();
            }
        }
    }

    private async Task RestoreYtzWindowsAsync()
    {
        if (_ytzWinOptBusy) return;

        string data = StrapDataFolder;
        if (!WindowsOptimizer.HasBackup(data))
        {
            DialogResult go = MessageBox.Show(this,
                "No backup from " + AppBrand.Name + " was found, so these settings were changed by hand or by another tool.\n\n" +
                "Restore Windows' own stock values instead (network throttling 10 / 20, Nagle on, Games task Medium / Normal, " +
                "Win32PrioritySeparation 2, Game DVR on, the Balanced power plan)? Windows asks for Administrator approval.",
                "Restore Windows Defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (go != DialogResult.Yes) return;
        }

        SetYtzWinOptBusy(true, "Restoring your original Windows settings: waiting for Administrator approval…");
        try
        {
            WinOptRunResult result = await Task.Run(() => WindowsOptimizer.Restore(data));
            if (IsDisposed) return;

            lblStatus.Text = result.Cancelled ? result.Message
                : result.Ran ? "✓ Restore Windows Defaults: " + result.Message
                : "Restore Windows Defaults: " + result.Message;
            lblYtzWinOptNote.Text = result.Ran && result.Failed == 0
                ? "Windows is back to your original settings. Restart Windows to finish restoring the scheduler and network values."
                : result.Message;
            _strapTips?.SetToolTip(lblYtzWinOptNote, lblYtzWinOptNote.Text);
        }
        finally
        {
            if (!IsDisposed)
            {
                SetYtzWinOptBusy(false);
                await RefreshYtzWinOptAsync();
            }
        }
    }
}
