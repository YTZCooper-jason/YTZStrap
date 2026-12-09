// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.1: "Optimize Windows for Gaming?" Lists the six exact Windows changes, states that Roblox
/// is never modified, that Windows asks for administrator (UAC) approval and that every original
/// is backed up and restorable in one click. [Accept &amp; Optimize (Admin)] stays disabled until
/// the agreement box is ticked.
/// </summary>
public sealed class WindowsOptimizationConsentDialog : StrapDialogBase
{
    private const int DialogWidth = 660;
    private readonly CheckBox _agree;
    private readonly StrapButton _accept;

    public WindowsOptimizationConsentDialog()
        : base("Optimize Windows for Gaming", new Size(DialogWidth, 708))
    {
        AddLabel("Optimize Windows for Gaming?", 20, 16, DialogWidth - 40, 30, font: StrapFonts.PageTitle);
        Label intro = AddLabel(
            "These 6 changes tune Windows itself, completely outside Roblox. No Roblox file, memory or network packet is touched, " +
            "and nothing here breaks Roblox's rules. Exactly what changes:",
            20, 52, DialogWidth - 40, 40, muted: true);
        intro.UseMnemonic = false;

        int y = 102;
        int number = 1;
        foreach (WinTweakInfo tweak in WindowsOptimizer.Tweaks)
        {
            Label title = AddLabel(number + ".  " + tweak.Title, 20, y, DialogWidth - 40, 22, font: StrapFonts.BodySemibold);
            title.UseMnemonic = false;
            title.ForeColor = StrapPalette.Accent;
            Label change = AddLabel(tweak.Change, 42, y + 22, DialogWidth - 62, 18, font: StrapFonts.Small);
            change.UseMnemonic = false;
            Label what = AddLabel(tweak.What, 42, y + 40, DialogWidth - 62, 34, muted: true, StrapFonts.Small);
            what.UseMnemonic = false;
            y += 76;
            number++;
        }

        Label notes = AddLabel(
            "Windows asks for Administrator (UAC) approval once. Before anything changes, your current values and power plan are saved to " +
            "StrapData\\" + WindowsOptimizer.BackupFileName + ", and Restore Windows Defaults puts every one back in one click " +
            "(uninstalling " + AppBrand.Name + " does too). Some changes take full effect after a restart.",
            20, y + 4, DialogWidth - 40, 58, muted: false, StrapFonts.Small);
        notes.UseMnemonic = false;

        _agree = new CheckBox
        {
            Text = "I understand these changes apply to Windows on my PC and agree to apply them",
            Location = new Point(20, y + 68),
            Size = new Size(DialogWidth - 40, 24),
            ForeColor = StrapPalette.Text,
            BackColor = Color.Transparent,
            Font = StrapFonts.Body,
            UseMnemonic = false
        };
        Controls.Add(_agree);

        _accept = AddButton("Accept & Optimize (Admin)", 20, y + 104, 250);
        _accept.Enabled = false;
        StrapButton cancel = AddButton("Cancel", DialogWidth - 140, y + 104, 120, StrapButton.ButtonKind.Secondary);

        _agree.CheckedChanged += (_, _) => _accept.Enabled = _agree.Checked;
        _accept.Click += (_, _) =>
        {
            if (!_agree.Checked) return;
            DialogResult = DialogResult.OK;
            Close();
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        AcceptButton = null;
        CancelButton = null; // Escape is handled by StrapDialogBase.
    }

    /// <summary>True when the user ticked the agreement and pressed Accept &amp; Optimize (Admin).</summary>
    public static bool Ask(IWin32Window owner)
    {
        using var dialog = new WindowsOptimizationConsentDialog();
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }
}
