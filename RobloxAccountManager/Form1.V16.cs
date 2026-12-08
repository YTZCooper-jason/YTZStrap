// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace RobloxAccountManager;

/// <summary>
/// v1.6: Mods, Sky &amp; Audio &gt; Fonts &amp; Crosshair: the in-game font swapper (FontModManager)
/// and the shift-lock crosshair designer (CrosshairDesigner). Both are disk-only swaps with
/// SHA-256 verified backups, re-applied before every launch and restored by the uninstaller.
/// </summary>
public partial class Form1
{
    private FontModManager? _ytzFonts;
    private CrosshairDesigner? _ytzCrosshair;
    private bool _ytzFontBusy;
    private bool _ytzCrossBusy;
    private bool _ytzCrossLoading;

    private TabPage tabStrapFonts = null!;
    private ComboBox cmbYtzFont = null!;
    private StrapPill pillYtzFont = null!;
    private PictureBox picYtzFont = null!;
    private Label lblYtzFontFiles = null!;
    private Label lblYtzFontNote = null!;
    private StrapButton btnYtzFontApply = null!;

    private ComboBox cmbYtzCross = null!;
    private StrapPill pillYtzCross = null!;
    private PictureBox picYtzCross = null!;
    private StrapSlider sldYtzCrossSize = null!;
    private StrapSlider sldYtzCrossThick = null!;
    private Label lblYtzCrossSize = null!;
    private Label lblYtzCrossThick = null!;
    private Label lblYtzCrossColor = null!;
    private CheckBox chkYtzCrossArrow = null!;
    private Label lblYtzCrossNote = null!;

    // =====================================================================
    // Start / stop
    // =====================================================================

    private void StartYtzV16(string dataFolder)
    {
        _ytzFonts = new FontModManager(dataFolder) { SafeModeCheck = () => _strapEngine?.SafeModeActive == true };
        _ytzCrosshair = new CrosshairDesigner(dataFolder, () => StrapPalette.Accent, () => _strapMods?.GetSlotFile("arrow") != null)
        {
            SafeModeCheck = () => _strapEngine?.SafeModeActive == true
        };

        // Before the Roblox UI tint hook (StartYtzPhase10), so the tint sees the crosshair's ownership.
        _ytzFonts.AttachPreLaunchHook();
        _ytzCrosshair.AttachPreLaunchHook();

        LoadYtzCrossIntoUi();
        StartYtzV16Extras(dataFolder);
    }

    private void StopYtzV16()
    {
        try
        {
            _ytzFonts?.Dispose();
            _ytzCrosshair?.Dispose();
            StopYtzV16Extras();
        }
        catch
        {
            // Closing is never blocked.
        }
    }

    private void BuildYtzV16Pages()
    {
        BuildYtzFontsPage();
        BuildYtzV16Extras();
    }

    private void RefreshYtzV16Page(TabPage? page)
    {
        if (page == tabStrapFonts) RefreshYtzFontsPage();
        RefreshYtzV16Extras(page);
    }

    // =====================================================================
    // Page
    // =====================================================================

    private void BuildYtzFontsPage()
    {
        tabStrapFonts = NewStrapPage("tabStrapFonts", "Fonts & Crosshair");

        // ---- Fonts ----
        StrapCard fonts = NewStrapCard(tabStrapFonts, "In-Game Font Swapper",
            "Roblox's UI fonts in content\\fonts (ModsBackup\\fonts\\, SHA-256 verified)", YtzScaled(new Rectangle(16, 16, 464, 614)));

        AddStrapLabel(fonts, "Font", 16, 62, 60, muted: true);
        cmbYtzFont = AddStrapCombo(fonts, 80, 58, 236, FontModManager.Presets.ToArray());
        pillYtzFont = new StrapPill { Location = new Point(S(330), S(60)), Height = S(22) };
        pillYtzFont.SetState("CHECKING", StrapPalette.Muted);
        fonts.Controls.Add(pillYtzFont);

        picYtzFont = new PictureBox
        {
            Location = new Point(S(16), S(100)),
            Size = new Size(S(432), S(200)),
            SizeMode = PictureBoxSizeMode.Normal,
            BackColor = StrapPalette.Input
        };
        fonts.Controls.Add(picYtzFont);

        lblYtzFontFiles = AddStrapLabel(fonts, "--", 16, 312, 432, muted: true, StrapFonts.Small);
        lblYtzFontFiles.Tag = "dynamic";

        StrapButton import = AddStrapButton(fonts, "Import .ttf…", 16, 352, 132, StrapButton.ButtonKind.Secondary);
        btnYtzFontApply = AddStrapButton(fonts, "Apply", 158, 352, 104);
        StrapButton restore = AddStrapButton(fonts, "Restore Vanilla Fonts", 272, 352, 176, StrapButton.ButtonKind.Secondary);

        lblYtzFontNote = AddStrapLabel(fonts, "--", 16, 400, 432, muted: true, StrapFonts.Small, height: 54);
        lblYtzFontNote.Tag = "dynamic";
        AddStrapLabel(fonts,
            "Every weight keeps its weight (Bold gets the bold file). BuilderIcons is never touched, so the Gold TopBar icons stay. Applied before every launch; Safe Mode launches with Roblox's own fonts.",
            16, 462, 432, muted: true, StrapFonts.Small, height: 76);

        cmbYtzFont.SelectedIndexChanged += (_, _) => RenderYtzFontPreview();
        import.Click += (_, _) => ImportYtzFont();
        btnYtzFontApply.Click += async (_, _) => await ApplyYtzFontAsync(cmbYtzFont.SelectedItem as string ?? FontModManager.VanillaPreset);
        restore.Click += async (_, _) => await ApplyYtzFontAsync(FontModManager.VanillaPreset);
        _strapTips?.SetToolTip(cmbYtzFont,
            "Segoe UI, Consolas and Calibri come with Windows. Arial Rounded comes with Microsoft Office. Custom Font uses the .ttf/.otf you imported.");
        _strapTips?.SetToolTip(restore, "Puts Roblox's verified original font files back.");

        // ---- Crosshair ----
        StrapCard cross = NewStrapCard(tabStrapFonts, "Shift-Lock Crosshair Designer",
            "64 x 64 reticle for MouseLockedCursor.png (ModsBackup\\crosshair\\)", YtzScaled(new Rectangle(492, 16, 476, 614)));

        AddStrapLabel(cross, "Shape", 16, 62, 60, muted: true);
        cmbYtzCross = AddStrapCombo(cross, 80, 58, 200, CrosshairDesigner.Shapes.ToArray());
        pillYtzCross = new StrapPill { Location = new Point(S(294), S(60)), Height = S(22) };
        pillYtzCross.SetState("CHECKING", StrapPalette.Muted);
        cross.Controls.Add(pillYtzCross);

        picYtzCross = new PictureBox
        {
            Location = new Point(S(16), S(100)),
            Size = new Size(S(200), S(200)),
            SizeMode = PictureBoxSizeMode.Normal,
            BackColor = StrapPalette.Input
        };
        cross.Controls.Add(picYtzCross);

        AddStrapLabel(cross, "Size", 232, 102, 120, muted: true);
        lblYtzCrossSize = AddStrapLabel(cross, "22 px", 360, 102, 100);
        lblYtzCrossSize.TextAlign = ContentAlignment.TopRight;
        lblYtzCrossSize.Tag = "dynamic";
        sldYtzCrossSize = new StrapSlider { Minimum = 8, Maximum = 60, Value = 22, Location = new Point(S(232), S(126)), Size = new Size(S(228), S(24)) };
        cross.Controls.Add(sldYtzCrossSize);

        AddStrapLabel(cross, "Thickness", 232, 160, 120, muted: true);
        lblYtzCrossThick = AddStrapLabel(cross, "2 px", 360, 160, 100);
        lblYtzCrossThick.TextAlign = ContentAlignment.TopRight;
        lblYtzCrossThick.Tag = "dynamic";
        sldYtzCrossThick = new StrapSlider { Minimum = 1, Maximum = 8, Value = 2, Location = new Point(S(232), S(184)), Size = new Size(S(228), S(24)) };
        cross.Controls.Add(sldYtzCrossThick);

        AddStrapLabel(cross, "Color", 232, 218, 120, muted: true);
        StrapButton themeColor = AddStrapButton(cross, "Theme Color", 232, 242, 110, StrapButton.ButtonKind.Secondary);
        StrapButton customColor = AddStrapButton(cross, "Custom…", 350, 242, 110, StrapButton.ButtonKind.Secondary);
        lblYtzCrossColor = AddStrapLabel(cross, "--", 232, 282, 228, muted: true, StrapFonts.Small);
        lblYtzCrossColor.Tag = "dynamic";

        chkYtzCrossArrow = AddStrapCheck(cross, "Also replace the normal arrow cursor", 16, 314, 444);

        StrapButton apply = AddStrapButton(cross, "Apply Crosshair", 16, 352, 210);
        StrapButton restoreCross = AddStrapButton(cross, "Restore Vanilla", 236, 352, 224, StrapButton.ButtonKind.Secondary);

        lblYtzCrossNote = AddStrapLabel(cross, "--", 16, 400, 444, muted: true, StrapFonts.Small, height: 54);
        lblYtzCrossNote.Tag = "dynamic";
        AddStrapLabel(cross,
            "Roblox shows this cursor in Shift-Lock and first person. The Roblox UI tint leaves it alone while a crosshair is applied. Applied before every launch; Safe Mode launches vanilla.",
            16, 462, 444, muted: true, StrapFonts.Small, height: 76);

        cmbYtzCross.SelectedIndexChanged += (_, _) => SaveYtzCrossFromUi();
        sldYtzCrossSize.ValueChanged += (_, _) => SaveYtzCrossFromUi();
        sldYtzCrossThick.ValueChanged += (_, _) => SaveYtzCrossFromUi();
        chkYtzCrossArrow.CheckedChanged += (_, _) => SaveYtzCrossFromUi();
        themeColor.Click += (_, _) => SetYtzCrossColor(string.Empty);
        customColor.Click += (_, _) => PickYtzCrossColor();
        apply.Click += async (_, _) => await ApplyYtzCrossAsync(restore: false);
        restoreCross.Click += async (_, _) => await ApplyYtzCrossAsync(restore: true);
        StrapPalette.AccentChanged += (_, _) =>
        {
            if (!IsDisposed) RenderYtzCrossPreview();
        };

        _strapTips?.SetToolTip(themeColor, "Draw the reticle in the active accent color (Gold by default).");
        _strapTips?.SetToolTip(chkYtzCrossArrow,
            "Also swaps ArrowCursor.png, the normal mouse pointer. Skipped while the Arrow cursor slot on Sky & Cursors holds your own image.");
        _strapTips?.SetToolTip(apply, "Backs up MouseLockedCursor.png (SHA-256 checked) the first time, then writes the reticle in its place.");
    }

    private void RefreshYtzFontsPage()
    {
        if (_ytzFonts == null) return;
        string selected = _ytzFonts.SelectedPreset;
        if (!_ytzFontBusy && cmbYtzFont.SelectedItem as string != selected) cmbYtzFont.SelectedItem = selected;
        RenderYtzFontPreview();
        UpdateYtzFontStatus();
        LoadYtzCrossIntoUi();
        UpdateYtzCrossStatus();
    }

    // =====================================================================
    // Fonts
    // =====================================================================

    private void UpdateYtzFontStatus()
    {
        if (_ytzFonts == null) return;

        IReadOnlyList<string> files = DiskSwapManagerHelpers.ActiveUiFonts();
        lblYtzFontFiles.Text = files.Count == 0
            ? "No Roblox UI fonts found (is Roblox installed?)."
            : files.Count + " UI font file(s): " + string.Join(", ", files.Select(f => Path.GetFileNameWithoutExtension(f))
                  .GroupBy(n => n.Split('-')[0]).Select(g => g.Key + " ×" + g.Count()));
        _strapTips?.SetToolTip(lblYtzFontFiles, string.Join(Environment.NewLine, files.Select(Path.GetFileName)));

        string status = _ytzFonts.DescribeStatus();
        bool vanilla = !_ytzFonts.HasBackup();
        bool intact = status.Contains("verified", StringComparison.Ordinal);
        pillYtzFont.SetState(vanilla ? "VANILLA" : intact ? "APPLIED" : "CHECK", vanilla ? StrapPalette.Muted : intact ? StrapPalette.Emerald : StrapPalette.Amber);
        if (!_ytzFontBusy) SetYtzFontNote(_ytzFonts.LastNote.Length > 0 ? _ytzFonts.LastNote : status, StrapPalette.Muted);
    }

    private void SetYtzFontNote(string text, Color color)
    {
        lblYtzFontNote.Text = text;
        lblYtzFontNote.ForeColor = color;
    }

    private void RenderYtzFontPreview()
    {
        if (picYtzFont == null) return;
        string preset = cmbYtzFont.SelectedItem as string ?? FontModManager.VanillaPreset;
        bool available = _ytzFonts?.IsAvailable(preset) ?? true;
        btnYtzFontApply.Enabled = available;

        int w = Math.Max(1, picYtzFont.Width), h = Math.Max(1, picYtzFont.Height);
        var bitmap = new Bitmap(w, h);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(StrapPalette.Input);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            PrivateFontCollection? privateFonts = null;
            FontFamily? family = null;
            string caption;
            try
            {
                string? file = preset switch
                {
                    FontModManager.VanillaPreset => DiskSwapManagerHelpers.VanillaPreviewFont(_ytzFonts?.BackupRoot),
                    FontModManager.CustomPreset => _ytzFonts?.CustomFontPath,
                    _ => null
                };

                if (file != null)
                {
                    privateFonts = new PrivateFontCollection();
                    privateFonts.AddFontFile(file);
                    family = privateFonts.Families.FirstOrDefault();
                }
                else if (FontModManager.PreviewFamily(preset) is string name && available)
                {
                    family = new FontFamily(name);
                }

                caption = preset == FontModManager.VanillaPreset ? "Roblox's own UI font" :
                          family == null ? (available ? "No preview for this font file (CFF outlines); Roblox can still use it." : "Not installed on this PC: " + preset + " comes with Microsoft Office.") :
                          family.Name;
            }
            catch
            {
                family = null;
                caption = preset == FontModManager.CustomPreset && _ytzFonts?.CustomFontPath == null
                    ? "Import a .ttf or .otf font first."
                    : "No preview for this font file (CFF outlines); Roblox can still use it.";
            }

            using (var mutedBrush = new SolidBrush(StrapPalette.Muted))
            using (Font small = new("Segoe UI", 8.5f * DeviceDpi / 96f, FontStyle.Regular, GraphicsUnit.Point))
            {
                g.DrawString(caption, small, mutedBrush, new RectangleF(S(12), h - S(28), w - S(24), S(22)));
            }

            if (family != null)
            {
                using var text = new SolidBrush(StrapPalette.Text);
                using var gold = new SolidBrush(StrapPalette.Accent);
                float y = S(10);
                (string Text, float Size, FontStyle Style, Brush Brush)[] lines =
                {
                    ("Play  ·  Settings  ·  Leave", 20, FontStyle.Bold, gold),
                    ("The quick brown fox jumps over the lazy dog", 12.5f, FontStyle.Regular, text),
                    ("0123456789  ·  Robux  ·  Chat  ·  Backpack", 11, FontStyle.Regular, text),
                    ("YTZStrap v1.6 — Built by YTZ / Cooper_jason", 9.5f, FontStyle.Regular, text)
                };

                foreach (var line in lines)
                {
                    FontStyle style = family.IsStyleAvailable(line.Style) ? line.Style : family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
                    using var font = new Font(family, line.Size * DeviceDpi / 96f, style, GraphicsUnit.Point);
                    g.DrawString(line.Text, font, line.Brush, new RectangleF(S(12), y, w - S(24), font.GetHeight(g) + 2), new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter });
                    y += font.GetHeight(g) + S(8);
                }
            }

            if (family != null && privateFonts == null) family.Dispose();
            privateFonts?.Dispose();
        }

        Image? old = picYtzFont.Image;
        picYtzFont.Image = bitmap;
        old?.Dispose();
    }

    private void ImportYtzFont()
    {
        if (_ytzFonts == null) return;
        using var dialog = new OpenFileDialog
        {
            Title = "Import a font for Roblox",
            Filter = "Fonts (*.ttf;*.otf)|*.ttf;*.otf",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        if (_ytzFonts.TryImport(dialog.FileName, out string error))
        {
            cmbYtzFont.SelectedItem = FontModManager.CustomPreset;
            RenderYtzFontPreview();
            SetYtzFontNote("Imported " + Path.GetFileName(dialog.FileName) + ". Press Apply to use it in Roblox.", StrapPalette.Emerald);
        }
        else
        {
            SetYtzFontNote(error, StrapPalette.Coral);
        }
    }

    private async Task ApplyYtzFontAsync(string preset)
    {
        if (_ytzFonts == null || _ytzFontBusy) return;
        if (!_ytzFonts.IsAvailable(preset))
        {
            SetYtzFontNote(preset == FontModManager.CustomPreset ? "Import a .ttf or .otf font first." : preset + " is not installed on this PC.", StrapPalette.Amber);
            return;
        }

        if (!await EnsureYtzRobloxClosedAsync(preset == FontModManager.VanillaPreset ? "Restore Vanilla Fonts" : "Apply Fonts")) return; // v1.6
        _ytzFontBusy = true;
        SetYtzFontNote("Working…", StrapPalette.Muted);
        try
        {
            _ytzFonts.SelectedPreset = preset;
            DiskSwapResult result = await RunYtzWithLockRetryAsync(() => _ytzFonts.Apply("Fonts page"), r => r.Locked);
            if (cmbYtzFont.SelectedItem as string != preset) cmbYtzFont.SelectedItem = preset;
            SetYtzFontNote(result.Note, result.Success ? StrapPalette.Emerald : StrapPalette.Amber);
        }
        finally
        {
            _ytzFontBusy = false;
            UpdateYtzFontStatus();
            if (lblYtzFontNote.Text != _ytzFonts.LastNote) SetYtzFontNote(_ytzFonts.LastNote, lblYtzFontNote.ForeColor);
        }
    }

    // =====================================================================
    // Crosshair
    // =====================================================================

    private void LoadYtzCrossIntoUi()
    {
        if (_ytzCrosshair == null || cmbYtzCross == null) return;
        CrosshairDesign d = _ytzCrosshair.Design;
        _ytzCrossLoading = true;
        try
        {
            cmbYtzCross.SelectedItem = d.Shape;
            sldYtzCrossSize.Value = d.Size;
            sldYtzCrossThick.Value = d.Thickness;
            chkYtzCrossArrow.Checked = d.AlsoArrow;
        }
        finally
        {
            _ytzCrossLoading = false;
        }

        RenderYtzCrossPreview();
    }

    private void SaveYtzCrossFromUi()
    {
        if (_ytzCrosshair == null || _ytzCrossLoading) return;
        CrosshairDesign d = _ytzCrosshair.Design;
        d.Shape = cmbYtzCross.SelectedItem as string ?? CrosshairDesigner.Vanilla;
        d.Size = sldYtzCrossSize.Value;
        d.Thickness = sldYtzCrossThick.Value;
        d.AlsoArrow = chkYtzCrossArrow.Checked;
        _ytzCrosshair.Design = d;
        RenderYtzCrossPreview();
        UpdateYtzCrossStatus();
    }

    private void SetYtzCrossColor(string hex)
    {
        if (_ytzCrosshair == null) return;
        CrosshairDesign d = _ytzCrosshair.Design;
        d.Color = hex;
        if (d.Shape == CrosshairDesigner.Vanilla) d.Shape = CrosshairDesigner.ClassicCross;
        _ytzCrosshair.Design = d;
        LoadYtzCrossIntoUi();
        UpdateYtzCrossStatus();
    }

    private void PickYtzCrossColor()
    {
        if (_ytzCrosshair == null) return;
        CrosshairDesign d = _ytzCrosshair.Design;
        using var dialog = new ColorDialog { FullOpen = true, AnyColor = true, Color = _ytzCrosshair.ResolveColor(d) };
        if (dialog.ShowDialog(this) == DialogResult.OK) SetYtzCrossColor(CrosshairDesigner.ToHex(dialog.Color));
    }

    private void RenderYtzCrossPreview()
    {
        if (picYtzCross == null || _ytzCrosshair == null) return;
        CrosshairDesign d = _ytzCrosshair.Design;
        Color color = _ytzCrosshair.ResolveColor(d);

        lblYtzCrossSize.Text = d.Size + " px";
        lblYtzCrossThick.Text = d.Thickness + " px";
        lblYtzCrossColor.Text = (string.IsNullOrEmpty(d.Color) ? "Theme color " : "Custom ") + CrosshairDesigner.ToHex(color);
        lblYtzCrossColor.ForeColor = color;

        int w = Math.Max(1, picYtzCross.Width), h = Math.Max(1, picYtzCross.Height);
        var bitmap = new Bitmap(w, h);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            // A small game-like scene: sky to ground, so the reticle is judged on light and dark.
            using (var sky = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(120, 170, 220), Color.FromArgb(70, 110, 60), 90f))
            {
                g.FillRectangle(sky, 0, 0, w, h);
            }

            using (var block = new SolidBrush(Color.FromArgb(200, 200, 200))) g.FillRectangle(block, w * 0.62f, h * 0.38f, w * 0.26f, h * 0.30f);

            if (d.Shape == CrosshairDesigner.Vanilla)
            {
                using var muted = new SolidBrush(Color.FromArgb(230, 20, 20, 24));
                using var font = new Font("Segoe UI", 9f, FontStyle.Regular);
                g.DrawString("Roblox's own mouse-lock cursor", font, muted, new RectangleF(S(8), S(8), w - S(16), S(40)));
            }
            else
            {
                using Bitmap reticle = CrosshairDesigner.RenderReticle(d, color);
                // 2x, sharp pixels, centred: what the 64 x 64 PNG looks like on a large display.
                int size = Math.Min(w, h) * 2 / 3;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(reticle, new Rectangle((w - size) / 2, (h - size) / 2, size, size));
                g.DrawImage(reticle, new Rectangle(w - S(8) - CrosshairDesigner.CanvasSize / 2, h - S(8) - CrosshairDesigner.CanvasSize / 2,
                    CrosshairDesigner.CanvasSize / 2, CrosshairDesigner.CanvasSize / 2));
            }
        }

        Image? old = picYtzCross.Image;
        picYtzCross.Image = bitmap;
        old?.Dispose();
    }

    private void UpdateYtzCrossStatus()
    {
        if (_ytzCrosshair == null || pillYtzCross == null) return;
        string status = _ytzCrosshair.DescribeStatus();
        bool vanilla = !_ytzCrosshair.HasBackup();
        bool intact = status.Contains("verified", StringComparison.Ordinal);
        pillYtzCross.SetState(vanilla ? "VANILLA" : intact ? "APPLIED" : "PENDING", vanilla ? StrapPalette.Muted : intact ? StrapPalette.Emerald : StrapPalette.Amber);
        if (_ytzCrossBusy) return;

        string text = vanilla && _ytzCrosshair.SelectionIsVanilla ? "Roblox's own mouse-lock cursor." :
                      vanilla ? "Not applied yet: press Apply Crosshair (or launch Roblox)." : status;
        if (_ytzCrosshair.ArrowBlockedBySlot) text += " The arrow cursor is skipped: the Arrow cursor slot holds your own image.";
        lblYtzCrossNote.Text = text;
        lblYtzCrossNote.ForeColor = StrapPalette.Muted;
    }

    private async Task ApplyYtzCrossAsync(bool restore)
    {
        if (_ytzCrosshair == null || _ytzCrossBusy) return;
        if (!await EnsureYtzRobloxClosedAsync(restore ? "Restore Vanilla Crosshair" : "Apply Crosshair")) return; // v1.6
        _ytzCrossBusy = true;
        lblYtzCrossNote.Text = "Working…";
        lblYtzCrossNote.ForeColor = StrapPalette.Muted;
        try
        {
            if (restore)
            {
                CrosshairDesign d = _ytzCrosshair.Design;
                d.Shape = CrosshairDesigner.Vanilla;
                _ytzCrosshair.Design = d;
                LoadYtzCrossIntoUi();
            }
            else if (_ytzCrosshair.SelectionIsVanilla)
            {
                CrosshairDesign d = _ytzCrosshair.Design;
                d.Shape = CrosshairDesigner.ClassicCross;
                _ytzCrosshair.Design = d;
                LoadYtzCrossIntoUi();
            }

            DiskSwapResult result = await RunYtzWithLockRetryAsync(() => restore ? _ytzCrosshair.Restore("Crosshair page") : _ytzCrosshair.Apply("Crosshair page"), r => r.Locked);

            // The Roblox UI tint re-tints a restored cursor (and lets go of one the crosshair now owns).
            ClientThemeSyncManager? theme = _ytzClientTheme;
            if (theme != null && theme.Enabled) _ = Task.Run(() => theme.EnsureForLaunch("crosshair changed"));

            lblYtzCrossNote.Text = result.Note;
            lblYtzCrossNote.ForeColor = result.Success ? StrapPalette.Emerald : StrapPalette.Amber;
        }
        finally
        {
            _ytzCrossBusy = false;
            bool vanilla = !_ytzCrosshair.HasBackup();
            pillYtzCross.SetState(vanilla ? "VANILLA" : "APPLIED", vanilla ? StrapPalette.Muted : StrapPalette.Emerald);
        }
    }
}

/// <summary>Small helpers the Fonts page needs from the active Roblox version.</summary>
internal static class DiskSwapManagerHelpers
{
    public static IReadOnlyList<string> ActiveUiFonts()
    {
        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        string? folder = exe == null ? null : Path.GetDirectoryName(exe);
        return folder == null ? Array.Empty<string>() : FontModManager.ListUiFonts(folder);
    }

    /// <summary>
    /// Roblox's TrueType UI font for the preview (GDI+ cannot draw the CFF BuilderSans .otf): the
    /// verified backup while fonts are swapped, otherwise the live file.
    /// </summary>
    public static string? VanillaPreviewFont(string? backupRoot)
    {
        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        string? folder = exe == null ? null : Path.GetDirectoryName(exe);
        if (folder == null) return null;
        string rel = Path.Combine("content", "fonts", "SourceSansPro-Regular.ttf");
        if (backupRoot != null)
        {
            string backup = Path.Combine(backupRoot, Path.GetFileName(folder), DiskSwapManager.FilesFolderName, rel);
            if (File.Exists(backup)) return backup;
        }

        string path = Path.Combine(folder, rel);
        return File.Exists(path) ? path : null;
    }
}
