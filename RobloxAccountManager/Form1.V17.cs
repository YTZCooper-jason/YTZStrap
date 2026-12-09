// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v1.7: the YTZ monogram everywhere follows the active color design. Some paths set
/// StrapPalette.Accent directly (settings load at startup, config import, Reset to Default,
/// the Emerald → Gold migration) instead of going through SetStrapAccent, which left the window,
/// taskbar and tray icons on the previous design. Every accent change now regenerates the
/// icons (old handles disposed safely) and repaints every emblem in every open window.
/// </summary>
public partial class Form1
{
    private bool _ytzBrandRefreshQueued;
    private int _ytzBrandIconArgb;

    private void StartYtzV17()
    {
        StrapPalette.AccentChanged += OnYtzAccentChangedForBrand;
        Shown += (_, _) => RefreshYtzBrandIcons(force: true); // settings are loaded by now
        RefreshYtzBrandIcons(force: true);
    }

    private void StopYtzV17()
    {
        StrapPalette.AccentChanged -= OnYtzAccentChangedForBrand;
    }

    private void OnYtzAccentChangedForBrand(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
        {
            return;
        }

        // Coalesce bursts (clicking through swatches) into one regeneration on the UI thread.
        if (_ytzBrandRefreshQueued) return;
        _ytzBrandRefreshQueued = true;
        try
        {
            BeginInvoke(new Action(() =>
            {
                _ytzBrandRefreshQueued = false;
                RefreshYtzBrandIcons(force: false);
            }));
        }
        catch (InvalidOperationException)
        {
            _ytzBrandRefreshQueued = false; // the window is closing
        }
    }

    /// <summary>
    /// Regenerates the window / taskbar and tray icons for the active design and repaints every
    /// YTZ emblem (sidebar header, About hero, open dialogs), the HUD and the Roblox UI preview.
    /// </summary>
    private void RefreshYtzBrandIcons(bool force)
    {
        if (IsDisposed) return;
        int argb = StrapPalette.Accent.ToArgb();
        if (!force && argb == _ytzBrandIconArgb) return;
        _ytzBrandIconArgb = argb;

        ApplyYtzAppIcons(); // new Icon objects first, then the old ones are disposed

        foreach (Form form in Application.OpenForms.Cast<Form>().ToList())
        {
            if (form.IsDisposed) continue;
            InvalidateYtzEmblems(form);
            if (form is HudOverlayForm hud)
            {
                hud.RefreshNow();
                hud.Invalidate(); // the accent changed even if the HUD data did not
            }
        }

        _ytzBrander?.SetAccent(StrapPalette.Accent);
        RefreshYtzThemePreview();
    }

    private static void InvalidateYtzEmblems(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is StrapLogo logo) logo.Invalidate();
            if (child.HasChildren) InvalidateYtzEmblems(child);
        }
    }
}
