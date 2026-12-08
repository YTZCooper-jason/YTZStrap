// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;

namespace RobloxAccountManager;

/// <summary>
/// v1.6 fixes from live testing: Roblox keeps its UI, texture, sky, font and sound files open
/// while it runs, so a manual Apply / Restore of those files first offers to close Roblox, then
/// retries a write that hit a lock (up to about 2 seconds). Everything is plain file I/O and
/// normal process closing through the existing Close All path; nothing is patched in memory.
/// </summary>
public partial class Form1
{
    private bool _ytzLockPromptOpen;

    private static int RunningRobloxCount()
    {
        Process[] processes = Process.GetProcessesByName("RobloxPlayerBeta");
        foreach (Process p in processes) p.Dispose();
        return processes.Length;
    }

    /// <summary>
    /// True when the caller may go on: Roblox is not running, or the user chose
    /// "Close Roblox &amp; Continue" and every client was closed. False on Cancel.
    /// Automated checks (--no-background-tune) never close anything and just go on.
    /// </summary>
    private async Task<bool> EnsureYtzRobloxClosedAsync(string what)
    {
        if (LiveClientGuard.BackgroundTuneDisabled || StartupOptions.LayoutAuditFolder != null) return true;
        if (RunningRobloxCount() == 0) return true;
        if (_ytzLockPromptOpen) return false;

        var closeButton = new TaskDialogButton("Close Roblox && Continue");
        TaskDialogButton cancel = TaskDialogButton.Cancel;
        var page = new TaskDialogPage
        {
            Caption = AppBrand.Name + " · " + what,
            Heading = "Roblox is currently open and locking its UI/texture files.",
            Text = "Close all Roblox windows now so " + AppBrand.Name + " can continue safely?\n\n" +
                   "Unsaved progress in a running game is lost. Auto-Rejoin will not reopen the closed clients.",
            Icon = TaskDialogIcon.Warning,
            Buttons = { closeButton, cancel },
            DefaultButton = cancel,
            AllowCancel = true
        };

        TaskDialogButton picked;
        _ytzLockPromptOpen = true;
        try
        {
            picked = TaskDialog.ShowDialog(this, page);
        }
        finally
        {
            _ytzLockPromptOpen = false;
        }

        if (picked != closeButton)
        {
            lblStatus.Text = what + ": cancelled (Roblox is still open).";
            return false;
        }

        lblStatus.Text = what + ": closing Roblox…";
        ForgetAllDesiredRunning(); // Closed on purpose: Auto-Rejoin must not bring them back.
        KillResult result = await _processes.CloseAllRobloxAsync();

        // Wait (up to 2 s more) until the processes are gone and Windows has released their files.
        DateTime until = DateTime.UtcNow.AddSeconds(2);
        while (RunningRobloxCount() > 0 && DateTime.UtcNow < until) await Task.Delay(150);
        await Task.Delay(400);

        int left = RunningRobloxCount();
        if (left > 0)
        {
            lblStatus.Text = what + ": " + left + " Roblox client(s) could not be closed.";
            MessageBox.Show(this,
                left + " Roblox client(s) could not be closed" + (result.Failures.Count > 0 ? ":\n\n" + string.Join("\n", result.Failures) : ".") +
                "\n\nIf Roblox runs as Administrator, run " + AppBrand.Name + " as Administrator too, or close Roblox yourself and try again.",
                what, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        lblStatus.Text = what + ": closed " + result.Closed + " Roblox client(s).";
        return true;
    }

    /// <summary>
    /// Runs a disk operation off the UI thread and runs it again while files were locked
    /// (4 more tries, 500 ms apart: about 2 seconds for Windows to release them).
    /// </summary>
    private static async Task<T> RunYtzWithLockRetryAsync<T>(Func<T> operation, Func<T, int> lockedCount)
    {
        T result = await Task.Run(operation);
        for (int attempt = 0; attempt < 4 && lockedCount(result) > 0; attempt++)
        {
            await Task.Delay(500);
            result = await Task.Run(operation);
        }

        return result;
    }

    private StrapButton btnYtzThemeRepair = null!;

    /// <summary>v1.6: "Repair / Reset Theme Cache" (closes Roblox first when it is open).</summary>
    private async Task RunYtzThemeRepairAsync()
    {
        ClientThemeSyncManager? theme = _ytzClientTheme;
        if (theme == null || _ytzThemeBusy) return;
        if (_ytzForeignTint)
        {
            await RunYtzOrphanFixAsync(); // another copy's tint: adopting its originals is the repair
            return;
        }

        if (!await EnsureYtzRobloxClosedAsync("Repair Theme Cache")) return;

        _ytzThemeBusy = true;
        btnYtzThemeApply.Enabled = btnYtzThemeRestore.Enabled = btnYtzThemeRepair.Enabled = false;
        pillYtzClientTheme.SetState("Repairing theme cache…", StrapPalette.Amber);
        lblYtzClientTheme.Text = "Verifying backups and resetting to vanilla…";
        lblYtzClientTheme.ForeColor = StrapPalette.Muted;
        ClientThemeResult? result = null;
        try
        {
            result = await RunYtzWithLockRetryAsync(() => theme.RepairThemeCache(), r => r.Locked);
            lblYtzClientTheme.Text = result.Note;
            lblYtzClientTheme.ForeColor = result.Success ? StrapPalette.Emerald : StrapPalette.Amber;
            _strapTips?.SetToolTip(lblYtzClientTheme, result.Note);
        }
        catch (Exception ex)
        {
            lblYtzClientTheme.Text = "Repair failed: " + ex.Message;
            lblYtzClientTheme.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _ytzThemeBusy = false;
            btnYtzThemeApply.Enabled = btnYtzThemeRestore.Enabled = btnYtzThemeRepair.Enabled = true;
            _ytzPreviewSources = null;
            RefreshYtzClientThemeStatus(keepNote: true);
            RefreshYtzHealth(force: true);
            RefreshYtzThemePreview(reloadSources: true);
        }

        if (result != null)
        {
            MessageBox.Show(this, result.Note, "Repair / Reset Theme Cache", MessageBoxButtons.OK,
                result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
    }
}