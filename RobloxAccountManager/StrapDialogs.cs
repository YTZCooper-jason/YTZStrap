using System.Runtime.InteropServices;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// Phase 4: base for the small dark Strap dialogs (StrapPalette colors, dark title bar,
/// Esc closes, DPI aware).
/// </summary>
public abstract class StrapDialogBase : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeOld = 19;

    protected StrapDialogBase(string title, Size size)
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.None; // v1.5: scaled once in OnLoad (see there).
        ClientSize = size;
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Font = StrapFonts.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;
        StrapUi.EnableDoubleBuffering(this);
    }

    private bool _dpiScaled;

    /// <summary>
    /// v1.5: the dialogs are laid out in 96-DPI units. WinForms' AutoScaleMode.Dpi pass never ran
    /// for them (it marked them as scaled without resizing anything), so at 125% the fonts grew
    /// but the boxes did not and two-line labels lost their second line. Scaling once here, before
    /// the first paint, sizes the window and every control for the monitor's DPI.
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        if (!_dpiScaled)
        {
            _dpiScaled = true;
            float factor = DeviceDpi / 96f;
            if (Math.Abs(factor - 1f) > 0.01f) Scale(new SizeF(factor, factor));
        }

        base.OnLoad(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        try
        {
            int dark = 1;
            if (DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkModeOld, ref dark, sizeof(int));
            }
        }
        catch
        {
            // Older Windows: light title bar.
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }

        base.OnKeyDown(e);
    }

    protected Label AddLabel(string text, int x, int y, int width, int height = 20, bool muted = false, Font? font = null)
    {
        var label = new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, height),
            ForeColor = muted ? StrapPalette.Muted : StrapPalette.Text,
            BackColor = Color.Transparent,
            Font = font ?? StrapFonts.Body,
            AutoEllipsis = true
        };
        Controls.Add(label);
        return label;
    }

    protected StrapButton AddButton(string text, int x, int y, int width, StrapButton.ButtonKind kind = StrapButton.ButtonKind.Primary)
    {
        var button = new StrapButton { Text = text, Kind = kind, Location = new Point(x, y), Size = new Size(width, 34) };
        Controls.Add(button);
        return button;
    }

    protected static void StyleInput(TextBox box)
    {
        box.BackColor = StrapPalette.Input;
        box.ForeColor = StrapPalette.Text;
        box.BorderStyle = BorderStyle.FixedSingle;
    }
}

/// <summary>Phase 4: a dark one-line text prompt (pack names).</summary>
public sealed class StrapTextPrompt : StrapDialogBase
{
    private readonly TextBox _input;
    private readonly Label _error;
    private readonly Func<string, string?>? _validate;

    private StrapTextPrompt(string title, string prompt, string initial, Func<string, string?>? validate)
        : base(title, new Size(440, 176))
    {
        _validate = validate;

        AddLabel(prompt, 20, 18, 400, 20);

        _input = new TextBox
        {
            Location = new Point(20, 46),
            Width = 400,
            Font = StrapFonts.Body,
            Text = initial,
            MaxLength = 120
        };
        StyleInput(_input);
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            TryAccept();
        };
        Controls.Add(_input);

        _error = AddLabel(string.Empty, 20, 78, 400, 34, font: StrapFonts.Small);
        _error.ForeColor = StrapPalette.Coral;

        StrapButton ok = AddButton("Save", 210, 124, 100);
        StrapButton cancel = AddButton("Cancel", 320, 124, 100, StrapButton.ButtonKind.Secondary);
        ok.Click += (_, _) => TryAccept();
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Shown += (_, _) =>
        {
            _input.Focus();
            _input.SelectAll();
        };
    }

    public string Value => _input.Text.Trim();

    private void TryAccept()
    {
        string? problem = _validate?.Invoke(Value);
        if (!string.IsNullOrEmpty(problem))
        {
            _error.Text = problem;
            _input.Focus();
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>The entered text, or null when cancelled. validate returns an error or null.</summary>
    public static string? Ask(IWin32Window owner, string title, string prompt, string initial = "",
        Func<string, string?>? validate = null)
    {
        using var dialog = new StrapTextPrompt(title, prompt, initial, validate);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Value : null;
    }
}

/// <summary>Phase 9: a dark two-field prompt for a pinned experience (name + PlaceId / link).</summary>
public sealed class StrapPinPrompt : StrapDialogBase
{
    private readonly TextBox _name;
    private readonly TextBox _link;
    private readonly Label _error;
    private readonly Func<string, string, string?> _accept;

    private StrapPinPrompt(string initialLink, Func<string, string, string?> accept)
        : base("Pin Experience", new Size(480, 250))
    {
        _accept = accept;

        AddLabel("Name", 20, 18, 440, 20, muted: true);
        _name = new TextBox { Location = new Point(20, 40), Width = 440, Font = StrapFonts.Body, MaxLength = FavoritesManager.MaxNameLength };
        StyleInput(_name);
        Controls.Add(_name);

        AddLabel("PlaceId, game link, or VIP / share link", 20, 76, 440, 20, muted: true);
        _link = new TextBox { Location = new Point(20, 98), Width = 440, Font = StrapFonts.Body, MaxLength = 600, Text = initialLink };
        StyleInput(_link);
        Controls.Add(_link);

        _error = AddLabel(string.Empty, 20, 132, 440, 52, font: StrapFonts.Small);
        _error.ForeColor = StrapPalette.Coral;

        StrapButton ok = AddButton("Pin", 250, 196, 100);
        StrapButton cancel = AddButton("Cancel", 360, 196, 100, StrapButton.ButtonKind.Secondary);
        ok.Click += (_, _) => TryAccept();
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        foreach (TextBox box in new[] { _name, _link })
        {
            box.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                TryAccept();
            };
        }

        Shown += (_, _) => _name.Focus();
    }

    private void TryAccept()
    {
        string? problem = _accept(_name.Text.Trim(), _link.Text.Trim());
        if (!string.IsNullOrEmpty(problem))
        {
            _error.Text = problem;
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>Shows the prompt; accept(name, link) saves and returns an error, or null when it worked.</summary>
    public static bool Ask(IWin32Window owner, string initialLink, Func<string, string, string?> accept)
    {
        using var dialog = new StrapPinPrompt(initialLink, accept);
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }
}

/// <summary>
/// Phase 4: Dry-Run Merged JSON Preview: the exact ClientAppSettings.json a sync would write,
/// where it goes, and which flags are Allowlisted (Active) or Non-Allowlisted (Ignored).
/// </summary>
public sealed class StrapJsonPreviewForm : StrapDialogBase
{
    private StrapJsonPreviewForm(FlagDryRunResult dryRun, FlagAllowlistReport report, string source)
        : base("Dry-Run Preview: ClientAppSettings.json", new Size(900, 600))
    {
        AddLabel("Dry-Run: exactly what will be written before the next launch", 20, 16, 860, 24,
            font: StrapFonts.PageTitle);
        AddLabel("Nothing is written by this preview. Source: " + source + ".", 20, 46, 860, 20, muted: true, StrapFonts.Small);

        var pill = new StrapPill { Location = new Point(20, 74), Height = 22 };
        pill.SetState(report.Active.Count + " ALLOWLISTED (ACTIVE)", StrapPalette.Emerald);
        Controls.Add(pill);

        var ignoredPill = new StrapPill { Location = new Point(pill.Right + 10, 74), Height = 22 };
        ignoredPill.SetState(report.Ignored.Count + " NON-ALLOWLISTED (IGNORED BY ROBLOX)",
            report.Ignored.Count == 0 ? StrapPalette.Muted : StrapPalette.Amber);
        Controls.Add(ignoredPill);

        // ---- Facts ----
        string profile = dryRun.Profile + (dryRun.ActiveNow ? "  (active now)" : "  (written when it becomes active)");
        string target = dryRun.TargetPath ?? "No Roblox version folder found: install or launch Roblox once.";
        string mode;
        if (dryRun.SafeMode) mode = "SAFE MODE: an empty {} is written (no FastFlags) until the Safe Mode launch is done.";
        else if (!dryRun.WatchdogEnabled) mode = "Config watchdog is OFF: nothing is written until you turn it on.";
        else if (dryRun.StrictAllowlist) mode = "Strict allowlist ON: only allowlisted flags are written (" + dryRun.FlagsWritten + ").";
        else mode = "Strict allowlist OFF: every flag is written (" + dryRun.FlagsWritten + "); Roblox still ignores non-allowlisted ones.";

        string[] keys = { "Profile", "Target file", "Mode", "On disk now" };
        string[] values =
        {
            profile,
            target,
            mode,
            dryRun.TargetPath == null ? "--" : dryRun.InSyncOnDisk ? "Already identical (no write needed)." : "Differs: will be written on the next sync or launch."
        };

        for (int i = 0; i < keys.Length; i++)
        {
            AddLabel(keys[i], 20, 108 + i * 22, 100, 20, muted: true);
            AddLabel(values[i], 124, 108 + i * 22, 756, 20, font: i == 1 ? StrapFonts.Small : StrapFonts.Body);
        }

        // ---- JSON ----
        AddLabel("ClientAppSettings.json", 20, 200, 420, 20, muted: true, StrapFonts.Small);
        var json = new TextBox
        {
            Location = new Point(20, 222),
            Size = new Size(480, 316),
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Font = StrapFonts.Mono,
            Text = dryRun.Json.Replace("\r\n", "\n").Replace("\n", "\r\n")
        };
        StyleInput(json);
        Controls.Add(json);

        // ---- Allowlist breakdown ----
        AddLabel("Allowlist check", 516, 200, 364, 20, muted: true, StrapFonts.Small);
        var breakdown = new TextBox
        {
            Location = new Point(516, 222),
            Size = new Size(364, 316),
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            Font = StrapFonts.Small,
            Text = BuildBreakdown(report, dryRun)
        };
        StyleInput(breakdown);
        Controls.Add(breakdown);

        StrapButton copy = AddButton("Copy JSON", 20, 550, 130, StrapButton.ButtonKind.Secondary);
        StrapButton close = AddButton("Close", 780, 550, 100);
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(json.Text);
                copy.Text = "Copied";
            }
            catch
            {
                copy.Text = "Copy failed";
            }
        };
        close.Click += (_, _) => Close();
    }

    private static string BuildBreakdown(FlagAllowlistReport report, FlagDryRunResult dryRun)
    {
        var text = new StringBuilder();

        text.Append("ALLOWLISTED (ACTIVE): ").Append(report.Active.Count).Append("\r\n");
        foreach (IGrouping<string, FlagAllowlistItem> group in report.Active.GroupBy(i => i.Category).OrderBy(g => g.Key))
        {
            text.Append("\r\n[").Append(group.Key).Append("]\r\n");
            foreach (FlagAllowlistItem item in group)
            {
                text.Append("  ✓ ").Append(item.Name).Append("\r\n     ").Append(item.Note).Append("\r\n");
            }
        }

        text.Append("\r\nNON-ALLOWLISTED (IGNORED BY ROBLOX): ").Append(report.Ignored.Count).Append("\r\n");
        if (report.Ignored.Count > 0)
        {
            text.Append(dryRun.StrictAllowlist
                ? "Strict allowlist is on, so these are not written.\r\n"
                : "Strict allowlist is off, so these are written but Roblox ignores them.\r\n");
        }

        foreach (FlagAllowlistItem item in report.Ignored)
        {
            text.Append("  ✗ ").Append(item.Name).Append("  [").Append(item.Category).Append("]\r\n     ")
                .Append(item.Note).Append("\r\n");
        }

        return text.ToString();
    }

    public static void ShowPreview(IWin32Window owner, FlagDryRunResult dryRun, FlagAllowlistReport report, string source)
    {
        using var form = new StrapJsonPreviewForm(dryRun, report, source);
        form.ShowDialog(owner);
    }
}
