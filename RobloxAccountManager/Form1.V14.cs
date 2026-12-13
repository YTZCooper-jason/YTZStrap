// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>
/// v1.4: the new pages and buttons:
/// - Mods, Sky &amp; Audio &gt; Loading &amp; Splash: the in-game loading screen customizer
///   (LoadingScreenManager) and the boot splash banner.
/// - Mods, Sky &amp; Audio &gt; Sound Studio: every sound slot with built-in presets and
///   one-click SHA-256 restore (AssetModManager slots + SoundPackStudio).
/// - Solo Home + Server Browser: Hop to New Server, Join Smallest, Snipe Region (ServerHopper).
/// - Sessions: the HUD overlay switch (F9 toggles it anywhere).
/// - The Fast Cookie Importer and the Quick Account Switcher (Solo Home and the tray).
/// </summary>
public partial class Form1
{
    private const int HudHotkeyId = 0x4B35;
    private const uint VkF9 = 0x78;

    private LoadingScreenManager? _ytzLoading;
    private HudOverlayForm? _ytzHud;
    private bool _ytzHudHotkeyRegistered;
    private bool _ytzHopBusy;
    private bool _ytzLoadingBusy;
    private readonly Dictionary<string, (string Text, Color Color)> _ytzHudPing = new(StringComparer.OrdinalIgnoreCase);
    private bool _ytzHudPingBusy;
    private DateTime _ytzHudPingNextUtc;

    private TabPage tabStrapLoading = null!;
    private TabPage tabStrapSound = null!;
    private ComboBox cmbYtzLoading = null!;
    private PictureBox picYtzLoading = null!;
    private StrapPill pillYtzLoading = null!;
    private Label lblYtzLoading = null!;
    private PictureBox picYtzBanner = null!;
    private Label lblYtzBanner = null!;
    private ComboBox cmbYtzSoundPack = null!;
    private Label lblYtzSoundNote = null!;
    private ComboBox? cmbYtzSnipeRegion;
    private CheckBox? chkYtzHud;
    private ComboBox? cmbYtzHudCorner;
    private ToolStripMenuItem? _ytzTraySwitch;

    // =====================================================================
    // Start / stop / tick
    // =====================================================================

    private void StartYtzV14(string dataFolder)
    {
        _ytzLoading = new LoadingScreenManager(dataFolder)
        {
            SafeModeCheck = () => _strapEngine?.SafeModeActive == true
        };
        _ytzLoading.AttachPreLaunchHook(); // After the skybox hook, before the Roblox UI tint hook.

        BuildYtzTraySwitcher();

        if (StartupOptions.LayoutAuditFolder != null) return; // An audit registers nothing and shows no HUD.

        if (IsHandleCreated) RegisterYtzHudHotkey();
        else HandleCreated += (_, _) => RegisterYtzHudHotkey();

        if (_strapSettings.HudEnabled) SetYtzHud(true, save: false);
    }

    private void StopYtzV14()
    {
        try
        {
            if (_ytzHudHotkeyRegistered && IsHandleCreated) UnregisterHotKey(Handle, HudHotkeyId);
            _ytzHudHotkeyRegistered = false;
            _ytzHud?.Close();
            _ytzHud?.Dispose();
            _ytzHud = null;
            _ytzLoading?.Dispose();
        }
        catch
        {
            // Closing is never blocked.
        }
    }

    /// <summary>Every second: remember the servers the tracker sees (for Hop) and record them in the session history.</summary>
    private void TickYtzV14()
    {
        if (_strapTickCount % 5 != 0) return;

        IReadOnlyList<ServerSession>? sessions = _strapServerTracker?.Sessions;
        if (sessions == null || sessions.Count == 0) return;

        List<SessionHistoryEntry>? entries = null;
        foreach (ServerSession session in sessions)
        {
            if (string.IsNullOrEmpty(session.JobId)) continue;
            ServerHopper.NoteSeen(session.JobId);

            if (_ytzHistory == null) continue;
            entries ??= _ytzHistory.GetEntries();
            SessionHistoryEntry? entry = entries.FirstOrDefault(e => e.Pid == session.Pid &&
                e.Kind is SessionEventKind.SessionStart or SessionEventKind.Rejoined);
            if (entry != null) _ytzHistory.UpdateServer(entry, session.PlaceId, session.JobId);
        }
    }

    // =====================================================================
    // Pages (called from BuildStrapShell before the sections are registered)
    // =====================================================================

    private void BuildYtzV14Pages()
    {
        BuildYtzLoadingPage();
        BuildYtzSoundPage();
        BuildYtzHudRow();
    }

    private void RefreshYtzV14Page(TabPage? page)
    {
        if (page == tabStrapLoading) RefreshYtzLoadingPage();
        else if (page == tabStrapSound) RefreshYtzSlots();
    }

    // ---------------------------------------------------------------------
    // Loading & Splash
    // ---------------------------------------------------------------------

    private void BuildYtzLoadingPage()
    {
        tabStrapLoading = NewStrapPage("tabStrapLoading", "Loading & Splash");

        StrapCard card = NewStrapCard(tabStrapLoading, "Roblox Loading Screen",
            "The background behind Roblox's loading screen (ModsBackup\\loading_screen\\, SHA-256 verified)",
            YtzScaled(new Rectangle(16, 16, 600, 614)));

        AddStrapLabel(card, "Design", 16, 62, 70, muted: true);
        cmbYtzLoading = AddStrapCombo(card, 88, 58, 250);
        pillYtzLoading = new StrapPill { Location = new Point(S(352), S(60)), Height = S(22) };
        pillYtzLoading.SetState("CHECKING", StrapPalette.Muted);
        card.Controls.Add(pillYtzLoading);

        picYtzLoading = new PictureBox
        {
            Location = new Point(S(16), S(100)),
            Size = new Size(S(568), S(320)),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = StrapPalette.Input
        };
        card.Controls.Add(picYtzLoading);

        StrapButton choose = AddStrapButton(card, "Choose Image…", 16, 436, 170, StrapButton.ButtonKind.Secondary);
        StrapButton apply = AddStrapButton(card, "Apply", 196, 436, 180);
        StrapButton restore = AddStrapButton(card, "Restore Vanilla", 386, 436, 198, StrapButton.ButtonKind.Secondary);

        lblYtzLoading = AddStrapLabel(card, "--", 16, 484, 568, muted: true, StrapFonts.Small, height: 54);
        lblYtzLoading.Tag = "dynamic";
        AddStrapLabel(card,
            "Applied right before every launch, so a Roblox update that replaces the textures is fixed on the next launch. Safe Mode launches with vanilla.",
            16, 546, 568, muted: true, StrapFonts.Small, height: 38);

        cmbYtzLoading.SelectedIndexChanged += (_, _) => RenderYtzLoadingPreview();
        cmbYtzLoading.DropDown += (_, _) => FillYtzLoadingList();
        choose.Click += (_, _) => ChooseYtzLoadingImage();
        apply.Click += async (_, _) => await ApplyYtzLoadingAsync(cmbYtzLoading.SelectedItem as string ?? LoadingScreenManager.VanillaPreset);
        restore.Click += async (_, _) => await ApplyYtzLoadingAsync(LoadingScreenManager.VanillaPreset);

        _strapTips?.SetToolTip(cmbYtzLoading,
            "Obsidian Gold, Midnight Nebula, Cyber Grid and Minimal Black are drawn by " + AppBrand.Name + " at the size of Roblox's own texture. Custom Image uses the picture you chose.");
        _strapTips?.SetToolTip(apply,
            "Backs up Roblox's loadingTexture.png and darkLoadingTexture.png (SHA-256 checked) the first time, then writes the chosen design in their place.");
        _strapTips?.SetToolTip(restore, "Puts the verified original textures back.");

        // ---- Boot Splash ----
        StrapCard splash = NewStrapCard(tabStrapLoading, "Boot Splash",
            "The " + AppBrand.Name + " window you see while Roblox gets ready", YtzScaled(new Rectangle(628, 16, 340, 614)));

        picYtzBanner = new PictureBox
        {
            Location = new Point(S(16), S(60)),
            Size = new Size(S(308), S(184)),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = StrapPalette.Input
        };
        splash.Controls.Add(picYtzBanner);

        StrapButton banner = AddStrapButton(splash, "Choose Banner…", 16, 258, 150, StrapButton.ButtonKind.Secondary);
        StrapButton clear = AddStrapButton(splash, "Default", 176, 258, 148, StrapButton.ButtonKind.Secondary);
        StrapButton preview = AddStrapButton(splash, "Preview Splash", 16, 304, 308);

        lblYtzBanner = AddStrapLabel(splash, "--", 16, 352, 308, muted: true, StrapFonts.Small, height: 40);
        lblYtzBanner.Tag = "dynamic";
        AddStrapLabel(splash,
            "Steps: Checking Roblox client → Syncing Gold UI & Fonts → Applying Skybox & Flags → Connecting to Server. Shown for Single-Account Main launches and Play on Roblox.com.",
            16, 400, 308, muted: true, StrapFonts.Small, height: 76).UseMnemonic = false;

        banner.Click += (_, _) => ChooseYtzBanner();
        clear.Click += (_, _) =>
        {
            _ytzLoading?.RemoveSplashBanner();
            RefreshYtzBannerPreview();
        };
        preview.Click += async (_, _) => await PreviewYtzSplashAsync();
        _strapTips?.SetToolTip(banner, "A picture for the top of the boot splash (StrapData\\LoadingScreen\\splash_banner.png). Wide pictures work best.");
        _strapTips?.SetToolTip(preview, "Shows the splash with demo steps. Nothing is launched or changed.");
    }

    private void FillYtzLoadingList()
    {
        if (_ytzLoading == null) return;

        string current = cmbYtzLoading.SelectedItem as string ?? _ytzLoading.SelectedPreset;
        IReadOnlyList<string> presets = _ytzLoading.ListPresets();
        if (cmbYtzLoading.Items.Count == presets.Count && presets.All(cmbYtzLoading.Items.Contains)) return;

        cmbYtzLoading.BeginUpdate();
        cmbYtzLoading.Items.Clear();
        foreach (string preset in presets) cmbYtzLoading.Items.Add(preset);
        cmbYtzLoading.EndUpdate();
        cmbYtzLoading.SelectedItem = presets.Contains(current) ? current : LoadingScreenManager.VanillaPreset;
    }

    private void RefreshYtzLoadingPage()
    {
        if (_ytzLoading == null || cmbYtzLoading == null) return;

        if (cmbYtzLoading.Items.Count == 0)
        {
            FillYtzLoadingList();
            cmbYtzLoading.SelectedItem = _ytzLoading.SelectedPreset;
            if (cmbYtzLoading.SelectedIndex < 0) cmbYtzLoading.SelectedIndex = 0;
        }

        if (!_ytzLoadingBusy) UpdateYtzLoadingStatus();
        RefreshYtzBannerPreview();
    }

    private void UpdateYtzLoadingStatus()
    {
        LoadingScreenManager? loading = _ytzLoading;
        if (loading == null) return;

        LoadingStatus status = loading.GetStatus();
        bool vanilla = string.Equals(status.Selected, LoadingScreenManager.VanillaPreset, StringComparison.OrdinalIgnoreCase);
        pillYtzLoading.SetState(status.VersionHash == null ? "NO ROBLOX" : vanilla ? "VANILLA" : status.Intact ? "APPLIED" : "PENDING",
            status.VersionHash == null ? StrapPalette.Muted : vanilla ? StrapPalette.Blue : status.Intact ? StrapPalette.Emerald : StrapPalette.Amber);
        lblYtzLoading.Text = status.Note + (status.VersionHash != null ? "  (" + status.VersionHash + ")" : string.Empty);
    }

    private void RenderYtzLoadingPreview()
    {
        if (_ytzLoading == null || picYtzLoading == null) return;

        string preset = cmbYtzLoading.SelectedItem as string ?? LoadingScreenManager.VanillaPreset;
        Image? old = picYtzLoading.Image;
        picYtzLoading.Image = null;
        old?.Dispose();

        try
        {
            if (preset == LoadingScreenManager.VanillaPreset)
            {
                // The real vanilla texture (the verified backup when a design is applied).
                string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
                string? hash = exe == null ? null : Path.GetFileName(Path.GetDirectoryName(exe));
                string backup = hash == null ? string.Empty : Path.Combine(_ytzLoading.BackupRoot, hash, "loadingTexture.png");
                string live = exe == null ? string.Empty : Path.Combine(Path.GetDirectoryName(exe)!, LoadingScreenManager.TargetFiles[0]);
                string file = File.Exists(backup) ? backup : live;
                if (File.Exists(file))
                {
                    using var stream = new MemoryStream(File.ReadAllBytes(file));
                    using Image image = Image.FromStream(stream);
                    picYtzLoading.Image = TileYtzPreview(new Bitmap(image));
                }

                return;
            }

            using Bitmap tile = LoadingScreenManager.RenderPreset(preset, 512, 512, dark: false, _ytzLoading.CustomImagePath);
            picYtzLoading.Image = preset == LoadingScreenManager.CustomPreset ? new Bitmap(tile) : TileYtzPreview(new Bitmap(tile));
        }
        catch
        {
            // No preview.
        }
    }

    /// <summary>A 16:9 preview with the tile repeated, the way Roblox tiles the texture behind the loading screen.</summary>
    private static Bitmap TileYtzPreview(Bitmap tile)
    {
        using (tile)
        {
            var preview = new Bitmap(960, 540);
            using Graphics g = Graphics.FromImage(preview);
            using var brush = new TextureBrush(tile, System.Drawing.Drawing2D.WrapMode.Tile);
            brush.ScaleTransform(0.75f, 0.75f);
            g.FillRectangle(brush, 0, 0, preview.Width, preview.Height);

            // A hint of Roblox's centered loading panel.
            using var panel = new SolidBrush(Color.FromArgb(150, 8, 8, 10));
            using System.Drawing.Drawing2D.GraphicsPath path = StrapUi.RoundedRect(new RectangleF(300, 190, 360, 160), 18);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillPath(panel, path);
            return preview;
        }
    }

    private void ChooseYtzLoadingImage()
    {
        if (_ytzLoading == null) return;

        using var dialog = new OpenFileDialog { Title = "Loading screen picture", Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        if (!_ytzLoading.TryImportImage(dialog.FileName, asSplashBanner: false, out string error))
        {
            lblYtzLoading.Text = error;
            return;
        }

        FillYtzLoadingList();
        cmbYtzLoading.SelectedItem = LoadingScreenManager.CustomPreset;
        RenderYtzLoadingPreview();
        lblYtzLoading.Text = "Picture ready: click Apply to put it behind Roblox's loading screen.";
    }

    private async Task ApplyYtzLoadingAsync(string preset)
    {
        LoadingScreenManager? loading = _ytzLoading;
        if (loading == null || _ytzLoadingBusy) return;
        if (!await EnsureYtzRobloxClosedAsync(preset == LoadingScreenManager.VanillaPreset ? "Restore Loading Screen" : "Apply Loading Screen")) return; // v1.6

        _ytzLoadingBusy = true;
        lblYtzLoading.Text = (preset == LoadingScreenManager.VanillaPreset ? "Restoring" : "Applying " + preset) + "…";

        try
        {
            LoadingApplyResult result = await RunYtzWithLockRetryAsync(() => loading.Apply(preset), r => r.Locked);
            if (preset == LoadingScreenManager.VanillaPreset) cmbYtzLoading.SelectedItem = LoadingScreenManager.VanillaPreset;

            // The Roblox UI tint takes the vanilla textures back (and re-tints them) when they are released.
            if (preset == LoadingScreenManager.VanillaPreset && _ytzClientTheme != null && _strapSettings.ClientThemeSync)
            {
                ClientThemeSyncManager theme = _ytzClientTheme;
                await Task.Run(() => theme.EnsureForLaunch("loading screen restored"));
            }

            UpdateYtzLoadingStatus();
            lblYtzLoading.Text = result.Note;
            lblStatus.Text = result.Note;
        }
        catch (Exception ex)
        {
            lblYtzLoading.Text = "Failed: " + ex.Message;
        }
        finally
        {
            _ytzLoadingBusy = false;
        }
    }

    private void ChooseYtzBanner()
    {
        if (_ytzLoading == null) return;

        using var dialog = new OpenFileDialog { Title = "Boot splash banner", Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        lblYtzBanner.Text = _ytzLoading.TryImportImage(dialog.FileName, asSplashBanner: true, out string error)
            ? "Banner saved. Preview Splash shows it."
            : error;
        RefreshYtzBannerPreview(force: true);
    }

    private void RefreshYtzBannerPreview(bool force = false)
    {
        if (picYtzBanner == null) return;

        string path = BootstrapSplashForm.BannerPath;
        string key = File.Exists(path) ? path + "|" + File.GetLastWriteTimeUtc(path).Ticks : "default";
        if (!force && Equals(picYtzBanner.Tag, key)) return;
        picYtzBanner.Tag = key;

        Image? old = picYtzBanner.Image;
        picYtzBanner.Image = null;
        old?.Dispose();

        try
        {
            if (File.Exists(path))
            {
                using var stream = new MemoryStream(File.ReadAllBytes(path));
                using Image image = Image.FromStream(stream);
                picYtzBanner.Image = new Bitmap(image);
                lblYtzBanner.Text = "Your banner (" + image.Width + " × " + image.Height + ").";
            }
            else
            {
                picYtzBanner.Image = LoadingScreenManager.RenderPreset("Obsidian Gold", 512, 288, dark: false);
                lblYtzBanner.Text = "Default: the Obsidian Gold pattern in your accent color.";
            }
        }
        catch
        {
            lblYtzBanner.Text = "The banner could not be read.";
        }
    }

    /// <summary>Shows the splash with demo steps; nothing is launched.</summary>
    private async Task PreviewYtzSplashAsync()
    {
        await BootstrapLauncher.RunWithSplashAsync(this, "Preview  ·  nothing is launched", async (splash, ct) =>
        {
            splash.SetStep(0, "Roblox client is ready.");
            await Task.Delay(900, ct);
            splash.SetStep(1, "Mods, loading screen and Gold UI in place.");
            await Task.Delay(1100, ct);
            splash.SetStep(2, "Skybox and FastFlags synced.");
            await Task.Delay(1100, ct);
            splash.SetStep(3, "Connecting to server…");
            await Task.Delay(900, ct);
        });
    }

    // ---------------------------------------------------------------------
    // Sound Studio
    // ---------------------------------------------------------------------

    private void BuildYtzSoundPage()
    {
        tabStrapSound = NewStrapPage("tabStrapSound", "Sound Studio");

        StrapCard card = NewStrapCard(tabStrapSound, "Sound Pack Studio",
            "Character and UI sounds, applied in every profile on top of Mods (StrapData\\Mods-Slots\\)", YtzScaled(new Rectangle(16, 16, 952, 614)));

        AddStrapLabel(card, "Whole pack", 16, 62, 96, muted: true);
        cmbYtzSoundPack = AddStrapCombo(card, 116, 58, 200, SoundPackStudio.Presets.ToArray());
        cmbYtzSoundPack.SelectedIndex = 0;
        StrapButton all = AddStrapButton(card, "Apply to All Sounds", 330, 54, 200);
        StrapButton restoreAll = AddStrapButton(card, "Restore All Sounds", 736, 54, 200, StrapButton.ButtonKind.Secondary);

        int y = 108;
        foreach (AssetModManager.ModSlot slot in AssetModManager.Slots.Where(s => s.IsSound))
        {
            string id = slot.Id;
            AddStrapLabel(card, "♪", 22, y + 4, 24, font: StrapFonts.CardTitle);
            AddStrapLabel(card, slot.Name, 50, y + 6, 236);
            Label status = AddStrapLabel(card, "Vanilla", 290, y + 6, 176, muted: true, StrapFonts.Small);
            status.Tag = "dynamic";
            status.AutoEllipsis = true;

            ComboBox preset = AddStrapCombo(card, 474, y + 2, 148, new[] { "Preset…" }.Concat(SoundPackStudio.Presets).ToArray());
            preset.SelectedIndex = 0;
            StrapButton choose = AddStrapButton(card, "Choose…", 632, y, 96, StrapButton.ButtonKind.Secondary);
            StrapButton test = AddStrapButton(card, "▶ Test", 736, y, 92, StrapButton.ButtonKind.Secondary);
            StrapButton restore = AddStrapButton(card, "Restore", 836, y, 100, StrapButton.ButtonKind.Secondary);

            preset.SelectionChangeCommitted += async (_, _) =>
            {
                string? chosen = preset.SelectedIndex > 0 ? preset.SelectedItem as string : null;
                preset.SelectedIndex = 0;
                if (chosen != null) await ApplyYtzSoundPresetAsync(new[] { id }, chosen);
            };
            choose.Click += async (_, _) => await ChooseYtzSlotAsync(id);
            test.Click += (_, _) => TestYtzSlot(id);
            restore.Click += async (_, _) => await RestoreYtzSlotAsync(id);

            _ytzSlotRows[id] = (status, null);
            y += 50;
        }

        lblYtzSoundNote = AddStrapLabel(card,
            "Every original is backed up with SHA-256 before the first replacement; Restore puts the verified original back. Presets are real Ogg Vorbis; your own .ogg (Vorbis), MP3 or WAV files work in every slot.",
            16, y + 6, 920, muted: true, StrapFonts.Small, height: 40);
        lblYtzSoundNote.Tag = "dynamic";

        all.Click += async (_, _) => await ApplyYtzSoundPresetAsync(
            AssetModManager.Slots.Where(s => s.IsSound).Select(s => s.Id).ToArray(), cmbYtzSoundPack.SelectedItem as string ?? SoundPackStudio.Soft);
        restoreAll.Click += async (_, _) => await RestoreYtzAllSoundsAsync();

        // The slot actions on Phase 9's page report to lblYtzSlotNote: mirror them here.
        void Mirror()
        {
            if (tabMain.SelectedTab != tabStrapSound || lblYtzSlotNote == null) return;
            lblYtzSoundNote.Text = lblYtzSlotNote.Text;
            lblYtzSoundNote.ForeColor = lblYtzSlotNote.ForeColor;
        }

        tabStrapSound.HandleCreated += (_, _) =>
        {
            if (lblYtzSlotNote == null) return;
            lblYtzSlotNote.TextChanged += (_, _) => Mirror();
            lblYtzSlotNote.ForeColorChanged += (_, _) => Mirror();
        };

        _strapTips?.SetToolTip(all, "Gives every sound the chosen preset (Soft, Retro 8-bit, Gold Chime or Silent), then applies it.");
        _strapTips?.SetToolTip(restoreAll, "Empties every sound slot and puts Roblox's verified original sounds back.");
        _strapTips?.SetToolTip(cmbYtzSoundPack,
            "The presets are made by " + AppBrand.Name + " (no downloads): short clips shaped for each sound, encoded as real Ogg Vorbis, the same format as Roblox's own ouch.ogg.");
    }

    private void SetYtzSoundNote(string text, Color color)
    {
        if (lblYtzSoundNote == null) return;
        lblYtzSoundNote.Text = text;
        lblYtzSoundNote.ForeColor = color;
    }

    private async Task ApplyYtzSoundPresetAsync(IReadOnlyList<string> ids, string preset)
    {
        if (_strapMods == null || _ytzSlotBusy) return;

        int done = 0;
        string? error = null;
        string temp = Path.Combine(Path.GetTempPath(), "ytzstrap-sound-preset.ogg");

        foreach (string id in ids)
        {
            try
            {
                File.WriteAllBytes(temp, SoundPackStudio.Render(id, preset));
                if (_strapMods.TrySetSlot(id, temp, out string slotError)) done++;
                else error ??= slotError;
            }
            catch (Exception ex)
            {
                error ??= ex.Message;
            }
        }

        try
        {
            File.Delete(temp);
        }
        catch
        {
            // Temp file.
        }

        if (error != null) SetYtzSoundNote(error, StrapPalette.Coral);
        await ApplyYtzSlotsAsync(preset + " preset on " + done + " sound(s)");
        SetYtzSoundNote(lblYtzSlotNote.Text, lblYtzSlotNote.ForeColor);
    }

    private async Task RestoreYtzAllSoundsAsync()
    {
        if (_strapMods == null || _ytzSlotBusy) return;

        int cleared = 0;
        foreach (AssetModManager.ModSlot slot in AssetModManager.Slots.Where(s => s.IsSound))
        {
            if (_strapMods.GetSlotFile(slot.Id) != null && _strapMods.ClearSlot(slot.Id, out _)) cleared++;
        }

        await ApplyYtzSlotsAsync(cleared + " sound(s) restored to vanilla");
        SetYtzSoundNote(lblYtzSlotNote.Text, lblYtzSlotNote.ForeColor);
    }

    // ---------------------------------------------------------------------
    // HUD (Sessions page row, F9)
    // ---------------------------------------------------------------------

    private void BuildYtzHudRow()
    {
        StrapCard? current = tabStrapSessions?.Controls.OfType<StrapCard>().FirstOrDefault(c => c.Title.Contains("Current Session", StringComparison.Ordinal));
        if (current == null) return;

        // v2.0: one row: the switch, corner, opacity (50-100%) and scale (Standard / Compact).
        chkYtzHud = AddStrapCheck(current, "In-game HUD (F9)", 16, 248, 150);
        cmbYtzHudCorner = AddStrapCombo(current, 172, 246, 110, HudOverlayForm.Corners);
        cmbYtzHudCorner.SelectedItem = HudOverlayForm.Corners.Contains(_strapSettings.HudCorner) ? _strapSettings.HudCorner : "Top Right";
        chkYtzHud.Checked = _strapSettings.HudEnabled;

        string[] opacities = HudOverlayForm.OpacityChoices.Select(p => p + "%").ToArray();
        cmbYtzHudOpacity = AddStrapCombo(current, 290, 246, 70, opacities);
        int opacity = HudOverlayForm.OpacityChoices.OrderBy(p => Math.Abs(p - _strapSettings.HudOpacity)).First();
        cmbYtzHudOpacity.SelectedItem = opacity + "%";
        cmbYtzHudScale = AddStrapCombo(current, 368, 246, 86, HudOverlayForm.Scales);
        cmbYtzHudScale.SelectedItem = HudOverlayForm.Scales.Contains(_strapSettings.HudScale) ? _strapSettings.HudScale : "Standard";

        cmbYtzHudOpacity.SelectedIndexChanged += (_, _) =>
        {
            if (_strapLoadingUi || cmbYtzHudOpacity.SelectedIndex < 0) return;
            _strapSettings.HudOpacity = HudOverlayForm.OpacityChoices[cmbYtzHudOpacity.SelectedIndex];
            SaveStrapSettings();
            _ytzHud?.SetOpacityPercent(_strapSettings.HudOpacity);
        };
        cmbYtzHudScale.SelectedIndexChanged += (_, _) =>
        {
            if (_strapLoadingUi || cmbYtzHudScale.SelectedItem is not string scale) return;
            _strapSettings.HudScale = scale;
            SaveStrapSettings();
            if (_ytzHud != null)
            {
                _ytzHud.HudScale = scale;
                _ytzHud.RefreshNow();
            }
        };
        _strapTips?.SetToolTip(cmbYtzHudCorner, "The screen corner the HUD sits in.");
        _strapTips?.SetToolTip(cmbYtzHudOpacity, "HUD opacity (50% to 100%).");
        _strapTips?.SetToolTip(cmbYtzHudScale, "Standard: Ping, Region, Server age, Boost, Session and Account. Compact: Ping, Region and Boost.");

        chkYtzHud.CheckedChanged += (_, _) =>
        {
            if (_strapLoadingUi) return;
            SetYtzHud(chkYtzHud.Checked, save: true);
        };
        cmbYtzHudCorner.SelectedIndexChanged += (_, _) =>
        {
            if (_strapLoadingUi || cmbYtzHudCorner.SelectedItem is not string corner) return;
            _strapSettings.HudCorner = corner;
            SaveStrapSettings();
            if (_ytzHud != null)
            {
                _ytzHud.Corner = corner;
                _ytzHud.RefreshNow();
            }
        };

        _strapTips?.SetToolTip(chkYtzHud,
            "A small always-on-top panel with your live Ping, Datacenter Region, Server age, Solo Game Boost status, Session timer and the account. " +
            "Click-through: it never takes a click or focus from Roblox. F9 shows or hides it from anywhere. " +
            "Ping is your real round trip to the game server (a TCP handshake every 5 s); when the server filters that, Roblox's server-list average is shown.");
    }

    private void RegisterYtzHudHotkey()
    {
        if (_ytzHudHotkeyRegistered || !IsHandleCreated) return;
        _ytzHudHotkeyRegistered = RegisterHotKey(Handle, HudHotkeyId, MOD_NOREPEAT, VkF9);
        if (!_ytzHudHotkeyRegistered && chkYtzHud != null)
        {
            _strapTips?.SetToolTip(chkYtzHud, "F9 could not be registered (another program uses it). This switch still shows and hides the HUD.");
        }
    }

    private bool HandleYtzHudHotkey(int id)
    {
        if (id != HudHotkeyId) return false;
        SetYtzHud(_ytzHud == null || !_ytzHud.Visible, save: true);
        return true;
    }

    private void SetYtzHud(bool on, bool save)
    {
        if (on)
        {
            if (_ytzHud == null)
            {
                _ytzHud = new HudOverlayForm(BuildYtzHudSnapshot)
                {
                    Corner = _strapSettings.HudCorner,
                    TargetWindow = YtzHudTargetWindow,
                    HudScale = _strapSettings.HudScale
                };
                _ytzHud.SetOpacityPercent(_strapSettings.HudOpacity); // v2.0
            }
            if (!_ytzHud.Visible) _ytzHud.Show();
            _ytzHud.RefreshNow();
        }
        else
        {
            _ytzHud?.Hide();
        }

        if (save)
        {
            _strapSettings.HudEnabled = on;
            SaveStrapSettings();
        }

        if (chkYtzHud != null && chkYtzHud.Checked != on)
        {
            _strapLoadingUi = true;
            try
            {
                chkYtzHud.Checked = on;
            }
            finally
            {
                _strapLoadingUi = false;
            }
        }

        lblStatus.Text = on ? "HUD overlay on (F9 hides it)." : "HUD overlay off (F9 shows it).";
    }

    private IntPtr YtzHudTargetWindow()
    {
        ServerSession? session = PickStrapPrimarySession();
        if (session == null) return IntPtr.Zero;

        try
        {
            using Process process = Process.GetProcessById(session.Pid);
            return process.MainWindowHandle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private HudSnapshot BuildYtzHudSnapshot()
    {
        ServerSession? session = PickStrapPrimarySession();
        if (session == null || !session.InGame)
        {
            return new HudSnapshot(false, "--", "--", TimeSpan.Zero, "--", StrapPalette.Muted, string.Empty);
        }

        TimeSpan uptime = DateTime.Now - session.ConnectedAt;
        if (uptime < TimeSpan.Zero) uptime = TimeSpan.Zero;

        string ping = "…";
        Color color = StrapPalette.Muted;
        if (_ytzHudPing.TryGetValue(session.JobId, out (string Text, Color Color) known))
        {
            (ping, color) = known;
        }

        // v2.0: the live TCP round trip wins over Roblox's server-list average.
        if (YtzLivePing(session) is (string live, Color liveColor)) (ping, color) = (live, liveColor);

        if (DateTime.UtcNow >= _ytzHudPingNextUtc && !_ytzHudPingBusy && !string.IsNullOrEmpty(session.JobId) && !RobloxLauncher.IsGlobalCooldownActive)
        {
            _ = RefreshYtzHudPingAsync(session.PlaceId, session.JobId);
        }

        string region = string.IsNullOrWhiteSpace(session.ServerRegion) ? "Locating…" : session.ServerRegion;
        SoloBoostStatus boost = _ytzBoost?.Status ?? SoloBoostStatus.Off;
        string boostText = boost.Active ? "BOOST ON" : boost.Enabled ? "Ready" : "Off";
        string age = YtzServerAge(session)?.Describe() ?? string.Empty;
        return new HudSnapshot(true, YtzName(session.Alias ?? "Default client"), region, uptime, ping, color, session.CurrentGameName,
            boostText, boost.Active, age);
    }

    /// <summary>Looks the current server up in Roblox's server list (at most every 90 s, 2 pages).</summary>
    private async Task RefreshYtzHudPingAsync(long placeId, string jobId)
    {
        _ytzHudPingBusy = true;
        _ytzHudPingNextUtc = DateTime.UtcNow.AddSeconds(90);

        try
        {
            List<PublicServerInfo> servers = await ServerBrowser.GetPublicServersAsync(placeId.ToString(CultureInfo.InvariantCulture), 2);
            PublicServerInfo? mine = servers.FirstOrDefault(s => string.Equals(s.JobId, jobId, StringComparison.OrdinalIgnoreCase));

            _ytzHudPing[jobId] = mine?.Ping is int ms
                ? (ms + " ms (server avg)", ms < 80 ? StrapPalette.Emerald : ms < 150 ? StrapPalette.Amber : StrapPalette.Coral)
                : ("n/a (server not listed)", StrapPalette.Muted);
        }
        catch
        {
            _ytzHudPing[jobId] = ("n/a", StrapPalette.Muted);
        }
        finally
        {
            _ytzHudPingBusy = false;
        }
    }

    // ---------------------------------------------------------------------
    // Server Hopper (Solo Home + Server Browser)
    // ---------------------------------------------------------------------

    /// <summary>Solo Home's Launch card: the launch button gets narrower, the hopper takes the rest of the row.</summary>
    private void BuildYtzSoloHopRow(StrapCard launch)
    {
        btnStrapSoloLaunch.Width = S(330);
        btnStrapSoloLaunch.Text = "▶  Launch";

        int y = 136;
        StrapButton hop = AddStrapButton(launch, "Hop to New Server", 356, y, 160, StrapButton.ButtonKind.Secondary);
        StrapButton small = AddStrapButton(launch, "Join Smallest", 524, y, 132, StrapButton.ButtonKind.Secondary);
        cmbYtzSnipeRegion = AddStrapCombo(launch, 664, y + 1, 152, ServerHopper.Regions.Select(r => r.Name).ToArray());
        StrapButton snipe = AddStrapButton(launch, "Snipe", 824, y, 112);
        foreach (StrapButton b in new[] { hop, small, snipe }) b.Height = S(46);
        cmbYtzSnipeRegion.Top = btnStrapSoloLaunch.Top + (btnStrapSoloLaunch.Height - cmbYtzSnipeRegion.Height) / 2;

        string saved = _strapSettings.SnipeRegion;
        cmbYtzSnipeRegion.SelectedItem = ServerHopper.FindRegion(saved)?.Name ?? ServerHopper.Regions[0].Name;
        cmbYtzSnipeRegion.SelectedIndexChanged += (_, _) =>
        {
            if (_strapLoadingUi || cmbYtzSnipeRegion.SelectedItem is not string region) return; // v3.0: silent refresh
            _strapSettings.SnipeRegion = region;
            SaveStrapSettings();
        };

        hop.Click += async (_, _) => await RunYtzSoloHopAsync(YtzHopKind.NewServer);
        small.Click += async (_, _) => await RunYtzSoloHopAsync(YtzHopKind.Smallest);
        snipe.Click += async (_, _) => await RunYtzSoloHopAsync(YtzHopKind.Snipe);

        _strapTips?.SetToolTip(hop,
            "Joins another public server of the game you are in (or the selected game): one you were not in during the last 24 hours (session_history.json) or this run.");
        _strapTips?.SetToolTip(small, "Joins the server with the fewest players that still has room.");
        _strapTips?.SetToolTip(snipe,
            "Finds a server in the chosen region: asks Roblox for the address of up to " + ServerHopper.MaxProbes +
            " servers with your account (the request the Roblox client makes before joining; nothing is joined), looks each address up, then joins the match. Takes up to ~40 s.");
    }

    private enum YtzHopKind
    {
        NewServer,
        Smallest,
        Snipe
    }

    /// <summary>The place to hop in: the game the account is playing, else the Solo game.</summary>
    private (long PlaceId, string? JobId) YtzHopPlace(string? alias)
    {
        ServerSession? session = _strapServerTracker?.Sessions.FirstOrDefault(s =>
            s.InGame && s.PlaceId > 0 && string.Equals(s.Alias, alias, StringComparison.OrdinalIgnoreCase)) ?? PickStrapPrimarySession();

        if (session != null && session.PlaceId > 0) return (session.PlaceId, session.JobId);
        return (StrapSoloGame?.PlaceId ?? 0, null);
    }

    private async Task RunYtzSoloHopAsync(YtzHopKind kind)
    {
        if (_ytzHopBusy || StrapSoloBusy) return;

        SavedAccount? account = StrapSoloAccount;
        if (account == null || string.IsNullOrEmpty(account.EncryptedCookie))
        {
            lblStatus.Text = "Server Hopper: pick an account with a saved cookie in \"Play as\" first.";
            return;
        }

        if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
        {
            lblStatus.Text = $"'{account.Alias}' is quarantined ({FarmAutomationManager.QuarantinedReasonText}).";
            return;
        }

        (long placeId, string? currentJob) = YtzHopPlace(account.Alias);
        if (placeId <= 0)
        {
            lblStatus.Text = "Server Hopper: join a game first, or pick one in \"Game\".";
            return;
        }

        HopPick? pick = await FindYtzHopAsync(kind, account, placeId, currentJob);
        if (pick == null) return;

        await HopYtzAccountAsync(account, placeId, pick);
    }

    /// <summary>Finds the server (status line shows progress). Null when nothing was found or it failed.</summary>
    private async Task<HopPick?> FindYtzHopAsync(YtzHopKind kind, SavedAccount account, long placeId, string? currentJob)
    {
        _ytzHopBusy = true;
        string what = kind switch { YtzHopKind.NewServer => "Hop", YtzHopKind.Smallest => "Smallest server", _ => "Region Sniper" };
        lblStatus.Text = what + ": reading the server list of place " + placeId + "…";

        // v1.6: the Smart Server Sniper filters apply to every kind. A preferred region turns a
        // Hop into a region snipe (the region can only be told by probing server addresses).
        SniperFilters filters = YtzSniperFilters;
        HashSet<string> avoid = ServerHopper.RecentServers(_ytzHistory, placeId);
        bool explicitSnipe = kind == YtzHopKind.Snipe;
        if (kind == YtzHopKind.NewServer && filters.SnipeRegion != null) kind = YtzHopKind.Snipe;

        try
        {
            switch (kind)
            {
                case YtzHopKind.NewServer:
                {
                    HopPick? pick = await ServerHopper.FindNewServerAsync(placeId, avoid, currentJob, _launchCts.Token, filters);
                    if (pick == null) lblStatus.Text = "Hop: no public server matches (" + filters.Describe() + ").";
                    return pick;
                }

                case YtzHopKind.Smallest:
                {
                    HopPick? pick = await ServerHopper.FindSmallestAsync(placeId, currentJob, _launchCts.Token, filters, avoid);
                    if (pick == null) lblStatus.Text = "Smallest server: no public server matches (" + filters.Describe() + ").";
                    return pick;
                }

                default:
                {
                    // Snipe uses the region picked next to it; a filtered Hop uses the preferred region.
                    SnipeRegion region = (explicitSnipe ? ServerHopper.FindRegion(_strapSettings.SnipeRegion) : filters.SnipeRegion)
                                         ?? ServerHopper.Regions[0];
                    ServerRegionResolver? resolver = _strapServerTracker?.Regions;
                    if (resolver == null) return null;

                    string cookie = StorageManager.DecryptToken(account.EncryptedCookie);
                    var progress = new Progress<string>(text => lblStatus.Text = "Region Sniper: " + text);
                    (HopPick? pick, string note) = await ServerHopper.SnipeRegionAsync(cookie, placeId, region, resolver, currentJob, progress, _launchCts.Token, filters, avoid);
                    lblStatus.Text = "Region Sniper: " + note;
                    return pick;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            lblStatus.Text = what + " failed: " + ex.Message;
            return null;
        }
        finally
        {
            _ytzHopBusy = false;
        }
    }

    /// <summary>
    /// Moves the account to the picked server: its running client (if any) is closed first and
    /// Auto-Rejoin is told not to bring the old server back, then it launches into the new one.
    /// </summary>
    private async Task HopYtzAccountAsync(SavedAccount account, long placeId, HopPick pick)
    {
        bool running = _processes.GetTrackedClients().Any(c => !c.Exited && string.Equals(c.Alias, account.Alias, StringComparison.OrdinalIgnoreCase));
        if (running)
        {
            ForgetDesiredRunning(account.Alias);
            lblStatus.Text = "Hop: leaving the current server…";
            await _processes.CloseAccountClientGracefullyAsync(account.Alias);
            await Task.Delay(1500);
        }

        ServerHopper.NoteSeen(pick.Server.JobId);
        await LaunchSingleWithUiAsync(account, LaunchTarget.ForJob(placeId, pick.Server.JobId));
        lblStatus.Text = "Hop: " + YtzName(account.Alias) + " → " + pick.Why + ".";
        RefreshStrapSoloHome();
    }

    /// <summary>Server Browser: a "Hop / Snipe ▾" menu button after the quick filters.</summary>
    private void BuildYtzServerHopButton()
    {
        if (btnYtzSrvCopy == null || grpServers == null) return;

        var button = new Button
        {
            Text = "Hop / Snipe ▾",
            Location = new Point(btnYtzSrvCopy.Right + S(8), btnYtzSrvCopy.Top),
            Size = new Size(S(150), btnYtzSrvCopy.Height),
            UseVisualStyleBackColor = true,
            UseMnemonic = false
        };
        grpServers.Controls.Add(button);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Hop to New Server", null, async (_, _) => await RunYtzBrowserHopAsync(YtzHopKind.NewServer, null));
        menu.Items.Add("Join Smallest / Low-Pop Server", null, async (_, _) => await RunYtzBrowserHopAsync(YtzHopKind.Smallest, null));
        var snipe = new ToolStripMenuItem("Snipe Best Region");
        foreach (SnipeRegion region in ServerHopper.Regions)
        {
            string name = region.Name;
            snipe.DropDownItems.Add(name, null, async (_, _) => await RunYtzBrowserHopAsync(YtzHopKind.Snipe, name));
        }

        menu.Items.Add(snipe);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sniper Filters…", null, (_, _) => ShowYtzSniperFilters()); // v1.6
        menu.Items.Add("Clear Hop History", null, (_, _) => ClearYtzHopHistory());  // v1.6
        menu.Opening += (_, _) => ThemeManager.ApplyMenuTheme(menu, ThemeManager.IsDark);
        button.Click += (_, _) => menu.Show(button, new Point(0, button.Height));

        _strapTips?.SetToolTip(button,
            "Picks a server for the PlaceId above and selects it in the list, then Launch Into Server asks which accounts join (the Group Filter, as usual). " +
            "Snipe asks Roblox for the address of up to " + ServerHopper.MaxProbes + " servers with your Main account to find the region.");
    }

    private async Task RunYtzBrowserHopAsync(YtzHopKind kind, string? regionName)
    {
        if (_ytzHopBusy || _launchRunning) return;

        string placeText = txtServerPlaceId.Text.Trim();
        if (placeText.Length == 0) placeText = txtPlaceId.Text.Trim();
        if (!long.TryParse(placeText, NumberStyles.None, CultureInfo.InvariantCulture, out long placeId) || placeId <= 0)
        {
            lblServerStatus.Text = "Enter a PlaceId first.";
            return;
        }

        txtServerPlaceId.Text = placeId.ToString(CultureInfo.InvariantCulture);
        SavedAccount? main = _accounts.FirstOrDefault(a => a.IsMain && !string.IsNullOrEmpty(a.EncryptedCookie)) ??
                             _accounts.FirstOrDefault(a => !string.IsNullOrEmpty(a.EncryptedCookie));

        if (kind == YtzHopKind.Snipe)
        {
            if (main == null)
            {
                lblServerStatus.Text = "Snipe needs a saved account (it asks Roblox for server addresses with it).";
                return;
            }

            _strapSettings.SnipeRegion = regionName ?? _strapSettings.SnipeRegion;
            if (cmbYtzSnipeRegion != null) cmbYtzSnipeRegion.SelectedItem = _strapSettings.SnipeRegion;
            SaveStrapSettings();
        }

        HopPick? pick = await FindYtzHopAsync(kind, main ?? new SavedAccount(), placeId, null);
        lblServerStatus.Text = lblStatus.Text;
        if (pick == null) return;

        // Show it in the list (added when the list does not have it) and select it.
        string placeId0 = placeId.ToString(CultureInfo.InvariantCulture);
        if (_serversPlaceId != placeId0)
        {
            _servers = new List<PublicServerInfo>();
            _serversPlaceId = placeId0;
        }

        if (!_servers.Any(s => s.JobId == pick.Server.JobId)) _servers.Insert(0, pick.Server);
        RenderYtzServers();

        foreach (DataGridViewRow row in dgvServers.Rows)
        {
            if (row.Tag is PublicServerInfo server && server.JobId == pick.Server.JobId)
            {
                dgvServers.ClearSelection();
                row.Selected = true;
                dgvServers.FirstDisplayedScrollingRowIndex = row.Index;
                break;
            }
        }

        lblServerStatus.Text = "Picked: " + pick.Why + ". Click Launch Into Server to join it.";
    }

    // ---------------------------------------------------------------------
    // Quick Account Switcher + Fast Cookie Importer
    // ---------------------------------------------------------------------

    /// <summary>Solo Home's "Accounts ▾" button: switch the Play-as account in one click, import cookies, manage.</summary>
    private void ShowYtzAccountMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        FillYtzSwitchItems(menu.Items);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Join Friend / Player…", null, (_, _) => PromptYtzJoinPlayer()); // v1.9
        menu.Items.Add("Fast Cookie Importer…", null, async (_, _) => await ShowYtzCookieImporterAsync());
        menu.Items.Add("Manage Accounts…", null, (_, _) => NavigateStrapPage(0, 1));
        ThemeManager.ApplyMenuTheme(menu, ThemeManager.IsDark);
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    /// <summary>One item per account (Main checked) plus the default client; a click makes it the Solo / Main account.</summary>
    private void FillYtzSwitchItems(ToolStripItemCollection items)
    {
        items.Clear();
        SavedAccount? current = StrapSoloAccount;

        var defaultItem = new ToolStripMenuItem(StrapSoloNoAccount) { Checked = current == null };
        defaultItem.Click += (_, _) => SwitchYtzAccount(null);
        items.Add(defaultItem);

        foreach (SavedAccount account in _accounts.OrderByDescending(a => a.IsMain).ThenBy(a => a.Alias, StringComparer.OrdinalIgnoreCase).Take(40))
        {
            string alias = account.Alias;
            var item = new ToolStripMenuItem(YtzName(alias) + (account.IsMain ? "   (Main)" : string.Empty))
            {
                Checked = current != null && string.Equals(current.Alias, alias, StringComparison.OrdinalIgnoreCase),
                Enabled = !string.IsNullOrEmpty(account.EncryptedCookie)
            };
            item.Click += (_, _) => SwitchYtzAccount(alias);
            items.Add(item);
        }
    }

    private void SwitchYtzAccount(string? alias)
    {
        FillStrapSoloCombos();
        int index = alias == null ? 0 : _strapSoloAliases.FindIndex(a => string.Equals(a, alias, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;

        cmbStrapSoloAccount.SelectedIndex = index; // StrapSoloAccount_Changed makes it Main and saves.
        lblStatus.Text = alias == null ? "Playing as the default Roblox client." : "Switched to " + YtzName(alias) + " (now your Main account).";
    }

    private void BuildYtzTraySwitcher()
    {
        if (trayMenu == null || _ytzTraySwitch != null) return;

        _ytzTraySwitch = new ToolStripMenuItem("Switch Account");
        _ytzTraySwitch.DropDownItems.Add("(loading)");
        int at = Math.Min(1, trayMenu.Items.Count);
        trayMenu.Items.Insert(at, _ytzTraySwitch);
        trayMenu.Opening += (_, _) =>
        {
            FillYtzSwitchItems(_ytzTraySwitch.DropDownItems);
            ThemeManager.ApplyMenuTheme(trayMenu, ThemeManager.IsDark);
        };
    }

    private static readonly Regex YtzCookieRegex = new(@"_\|WARNING:-DO-NOT-SHARE-THIS\.[^|]*\|_[A-Za-z0-9+/=_\-\.%]{50,}", RegexOptions.CultureInvariant);

    /// <summary>The .ROBLOSECURITY values in pasted text: the full "_|WARNING…|_…" form, else long cookie-like lines.</summary>
    public static List<string> ParseYtzCookies(string text)
    {
        var found = new List<string>();
        foreach (Match m in YtzCookieRegex.Matches(text ?? string.Empty)) found.Add(m.Value.Trim());

        if (found.Count == 0)
        {
            foreach (string raw in (text ?? string.Empty).Split('\n'))
            {
                string line = raw.Trim().Trim('"', '\'', ';', ',');
                if (line.StartsWith(".ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase)) line = line[".ROBLOSECURITY=".Length..];
                if (line.Length >= 100 && !line.Contains(' ')) found.Add(line);
            }
        }

        return found.Distinct(StringComparer.Ordinal).ToList();
    }

    private async Task ShowYtzCookieImporterAsync()
    {
        using var dialog = new YtzCookieImporterDialog();
        dialog.ValidateCookies = ValidateYtzCookiesAsync;
        dialog.SaveRows = SaveYtzImportedAccounts;
        ThemeManager.ApplyTheme(dialog, ThemeManager.IsDark);
        dialog.ShowDialog(this);
        await Task.CompletedTask;
    }

    /// <summary>Validates each cookie (users + economy API), then fetches all avatar headshots in one call.</summary>
    private async Task<List<YtzImportRow>> ValidateYtzCookiesAsync(List<string> cookies, IProgress<string> progress, CancellationToken ct)
    {
        var rows = new List<YtzImportRow>();

        for (int i = 0; i < cookies.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report("Checking cookie " + (i + 1) + " of " + cookies.Count + "… (Roblox requests are spaced 2.5–4.5 s apart)");

            try
            {
                RobloxAccountProfile? profile = await RobloxLauncher.GetAccountProfileAsync(cookies[i], ct);
                rows.Add(profile == null
                    ? new YtzImportRow(cookies[i], null, "Rejected by Roblox (expired or logged out)")
                    : new YtzImportRow(cookies[i], profile, "Valid"));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                rows.Add(new YtzImportRow(cookies[i], null, ex.Message));
                if (ex is RobloxRateLimitedException) break;
            }
        }

        List<long> ids = rows.Where(r => r.Profile != null).Select(r => r.Profile!.UserId).ToList();
        if (ids.Count > 0)
        {
            progress.Report("Fetching avatars…");
            try
            {
                Dictionary<long, string> urls = await RobloxLauncher.GetAvatarHeadshotUrlsAsync(ids, ct);
                foreach (YtzImportRow row in rows.Where(r => r.Profile != null))
                {
                    if (urls.TryGetValue(row.Profile!.UserId, out string? url)) row.Avatar = await RobloxLauncher.DownloadThumbnailAsync(url, ct);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Avatars are optional.
            }
        }

        return rows;
    }

    /// <summary>Adds (or updates the cookie of) each valid account; the alias is the username.</summary>
    private string SaveYtzImportedAccounts(List<YtzImportRow> rows)
    {
        int added = 0, updated = 0, failed = 0;

        foreach (YtzImportRow row in rows.Where(r => r.Profile != null))
        {
            if (SaveFetchedAccount(row.Profile!.Name, row.Cookie.Trim(), out bool isNew))
            {
                if (isNew) added++;
                else updated++;
            }
            else
            {
                failed++;
            }
        }

        FillStrapSoloCombos();
        string summary = "Fast Cookie Importer: " + added + " added, " + updated + " updated" + (failed > 0 ? ", " + failed + " could not be saved" : string.Empty) + ".";
        lblStatus.Text = summary;
        return summary;
    }
}

/// <summary>v1.4: one pasted cookie and what Roblox said about it.</summary>
public sealed class YtzImportRow
{
    public YtzImportRow(string cookie, RobloxAccountProfile? profile, string status)
    {
        Cookie = cookie;
        Profile = profile;
        Status = status;
    }

    public string Cookie { get; }
    public RobloxAccountProfile? Profile { get; }
    public string Status { get; }
    public byte[]? Avatar { get; set; }
}

/// <summary>
/// v1.4: Fast Cookie Importer. Paste one or many .ROBLOSECURITY cookies (any text that contains
/// them), Validate checks each with Roblox (username, display name, Robux, avatar), Import saves
/// the valid ones (encrypted, like every saved account). Cookies are never shown in full.
/// </summary>
public sealed class YtzCookieImporterDialog : Form
{
    private readonly TextBox _paste;
    private readonly ListView _list;
    private readonly ImageList _avatars = new() { ImageSize = new Size(40, 40), ColorDepth = ColorDepth.Depth32Bit };
    private readonly Label _status;
    private readonly Button _validate;
    private readonly Button _import;
    private CancellationTokenSource? _cts;
    private List<YtzImportRow> _rows = new();

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<List<string>, IProgress<string>, CancellationToken, Task<List<YtzImportRow>>>? ValidateCookies { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<List<YtzImportRow>, string>? SaveRows { get; set; }

    public YtzCookieImporterDialog()
    {
        Text = AppBrand.Name + " · Fast Cookie Importer";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(720, 520);
        MinimumSize = new Size(600, 440);
        StartPosition = FormStartPosition.CenterParent;
        Font = StrapFonts.Body;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var intro = new Label
        {
            Text = "Paste one or more .ROBLOSECURITY cookies (one per line, or any text that contains them). Cookies are checked with Roblox, saved encrypted, and never shown in full.",
            Location = new Point(12, 10),
            Size = new Size(696, 36),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        _paste = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Location = new Point(12, 50),
            Size = new Size(696, 110),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = StrapFonts.Mono,
            UseSystemPasswordChar = false
        };

        _validate = new Button { Text = "Validate", Location = new Point(12, 168), Size = new Size(120, 30), UseVisualStyleBackColor = true };
        var cancel = new Button { Text = "Stop", Location = new Point(140, 168), Size = new Size(90, 30), UseVisualStyleBackColor = true };
        _status = new Label
        {
            Text = "Paste cookies, then Validate.",
            Location = new Point(240, 174),
            Size = new Size(468, 22),
            AutoEllipsis = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };

        _list = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            Location = new Point(12, 206),
            Size = new Size(696, 260),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            SmallImageList = _avatars,
            CheckBoxes = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _list.Columns.Add("Username", 170);
        _list.Columns.Add("Display name", 150);
        _list.Columns.Add("Robux", 80, HorizontalAlignment.Right);
        _list.Columns.Add("Cookie", 110);
        _list.Columns.Add("Status", 170);

        _import = new Button
        {
            Text = "Import Checked",
            Location = new Point(468, 476),
            Size = new Size(140, 32),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Enabled = false,
            UseVisualStyleBackColor = true
        };
        var close = new Button
        {
            Text = "Close",
            Location = new Point(616, 476),
            Size = new Size(92, 32),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.Cancel,
            UseVisualStyleBackColor = true
        };
        CancelButton = close;

        Controls.AddRange(new Control[] { intro, _paste, _validate, cancel, _status, _list, _import, close });

        _validate.Click += async (_, _) => await RunValidateAsync();
        cancel.Click += (_, _) => _cts?.Cancel();
        _import.Click += (_, _) => RunImport();
    }

    private async Task RunValidateAsync()
    {
        if (ValidateCookies == null) return;

        List<string> cookies = Form1.ParseYtzCookies(_paste.Text);
        if (cookies.Count == 0)
        {
            _status.Text = "No .ROBLOSECURITY cookie was found in the pasted text.";
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _validate.Enabled = false;
        _import.Enabled = false;
        _list.Items.Clear();
        _avatars.Images.Clear();

        try
        {
            var progress = new Progress<string>(text => _status.Text = text);
            _rows = await ValidateCookies(cookies, progress, _cts.Token);
            ShowRows();
            int valid = _rows.Count(r => r.Profile != null);
            _status.Text = valid + " of " + cookies.Count + " cookie(s) are valid." + (valid > 0 ? " Uncheck any you do not want, then Import Checked." : string.Empty);
            _paste.Clear(); // The raw cookies are not kept on screen.
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Stopped.";
        }
        catch (Exception ex)
        {
            _status.Text = "Validation failed: " + ex.Message;
        }
        finally
        {
            _validate.Enabled = true;
        }
    }

    private void ShowRows()
    {
        _list.BeginUpdate();
        _list.Items.Clear();

        for (int i = 0; i < _rows.Count; i++)
        {
            YtzImportRow row = _rows[i];
            string key = "a" + i;
            if (row.Avatar != null)
            {
                try
                {
                    using var stream = new MemoryStream(row.Avatar);
                    using Image image = Image.FromStream(stream);
                    _avatars.Images.Add(key, new Bitmap(image, _avatars.ImageSize));
                }
                catch
                {
                    // No avatar.
                }
            }

            string tail = row.Cookie.Length > 6 ? "…" + row.Cookie[^6..] : "…";
            var item = new ListViewItem(row.Profile?.Name ?? "--", _avatars.Images.ContainsKey(key) ? key : string.Empty)
            {
                Checked = row.Profile != null,
                Tag = row,
                ForeColor = row.Profile != null ? ForeColor : Color.IndianRed
            };
            item.SubItems.Add(row.Profile?.DisplayName ?? "--");
            item.SubItems.Add(row.Profile?.Robux is long robux ? robux.ToString("N0", CultureInfo.InvariantCulture) : "--");
            item.SubItems.Add(tail);
            item.SubItems.Add(row.Status);
            _list.Items.Add(item);
        }

        _list.EndUpdate();
        _import.Enabled = _rows.Any(r => r.Profile != null);
    }

    private void RunImport()
    {
        if (SaveRows == null) return;

        List<YtzImportRow> chosen = _list.Items.Cast<ListViewItem>()
            .Where(i => i.Checked && i.Tag is YtzImportRow { Profile: not null })
            .Select(i => (YtzImportRow)i.Tag!)
            .ToList();

        if (chosen.Count == 0)
        {
            _status.Text = "Check at least one valid account.";
            return;
        }

        _status.Text = SaveRows(chosen);
        _import.Enabled = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _avatars.Dispose();
        }

        base.Dispose(disposing);
    }
}
