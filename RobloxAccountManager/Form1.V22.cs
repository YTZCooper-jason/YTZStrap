// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.2: a second start of YTZStrap.exe brings this window back (SingleInstance), from the tray,
/// minimized or behind other windows.
/// </summary>
public partial class Form1
{
    /// <summary>Called on the UI thread by SingleInstance when YTZStrap.exe is started again.</summary>
    internal void ShowFromSecondInstance()
    {
        if (IsDisposed) return;

        if (_hiddenInTray || !Visible)
        {
            RestoreFromTray();
            return;
        }

        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        ShowInTaskbar = true;
        Activate();
        BringToFront();
    }
}
