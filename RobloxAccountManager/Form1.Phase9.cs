using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// Phase 9 (YTZStrap v9.0). 100% disk / Win32 based: nothing here patches memory or spoofs anything.
/// - Engine &amp; FastFlags → "Render &amp; Profiles": Render &amp; FPS Quick-Tuner, per-group / per-place
///   Flag Pack bindings, and the Roblox Client Health &amp; Version banner (Re-Verify &amp; Repair).
/// - Mods &amp; Textures → "Skybox &amp; Slots": Custom Skybox Manager and Cursor &amp; Sound Mod Slots.
/// - Rejoin &amp; Watchdog: Scheduled Memory-Leak Refresh (Auto-Cycle).
/// - Solo Home + tray: Pinned Experiences.
/// Both new pages are appended sub-pages, so every existing section / page index keeps its meaning.
/// </summary>
public partial class Form1
{
    // ---- Pages ----
    private TabPage tabStrapRender = null!;
    private TabPage tabStrapSkybox = null!;

    // ---- Render & FPS Quick-Tuner ----
    private StrapSegmented segYtzRenderProfile = null!;
    private ComboBox cmbYtzFps = null!;
    private ComboBox cmbYtzGraphicsApi = null!;
    private ComboBox cmbYtzLighting = null!;
    private ComboBox cmbYtzTexture = null!;
    private Label lblYtzRenderNote = null!;
    private bool _ytzRenderLoading;

    // ---- Pack bindings ----
    private ComboBox cmbYtzBindScope = null!;
    private ComboBox cmbYtzBindKey = null!;
    private ComboBox cmbYtzBindPack = null!;
    private ListBox lstYtzBindings = null!;
    private Label lblYtzBindNote = null!;

    // ---- Health banner ----
    private Label lblYtzHealthVersion = null!;
    private Label lblYtzHealthInstalled = null!;
    private Label lblYtzHealthFlags = null!;
    private Label lblYtzHealthMods = null!;
    private Label lblYtzHealthSky = null!;
    private Label lblYtzHealthLaunch = null!;
    private Label lblYtzHealthStatus = null!;
    private StrapPill pillYtzHealth = null!;
    private StrapButton btnYtzRepair = null!;
    private bool _ytzHealthBusy;
    private DateTime _ytzHealthCheckedUtc = DateTime.MinValue;

    // ---- Skybox ----
    private SkyboxManager? _ytzSky;
    private ComboBox cmbYtzSky = null!;
    private readonly List<PictureBox> _ytzSkyThumbs = new();
    private StrapButton btnYtzSkyImport = null!;
    private StrapButton btnYtzSkyDelete = null!;
    private StrapButton btnYtzSkyApply = null!;
    private StrapButton btnYtzSkyRestore = null!;
    private Label lblYtzSkyStatus = null!;
    private StrapPill pillYtzSky = null!;
    private bool _ytzSkyBusy;
    private int _ytzSkyPreviewToken;

    // ---- Cursor & Sound slots ----
    private readonly Dictionary<string, (Label Status, PictureBox? Preview)> _ytzSlotRows = new();
    private Label lblYtzSlotNote = null!;
    private bool _ytzSlotBusy;

    // ---- Auto-Cycle ----
    private CheckBox chkYtzAutoCycle = null!;
    private NumericUpDown nudYtzCycleMinutes = null!;
    private NumericUpDown nudYtzCycleStagger = null!;
    private StrapButton btnYtzCycleNow = null!;
    private Label lblYtzCycleStatus = null!;
    private DateTime _ytzCycleNextUtc = DateTime.MaxValue;
    private bool _ytzCycleRunning;
    private CancellationTokenSource? _ytzCycleCts;

    // ---- Favorites ----
    private FavoritesManager? _ytzFavorites;
    private FlowLayoutPanel pnlYtzPinned = null!;
    private int _ytzPinnedShownVersion = -1;
    private ToolStripMenuItem? _ytzTrayPinned;

    // =====================================================================
    // Build
    // =====================================================================

    private void BuildYtzPhase9Pages()
    {
        BuildYtzRenderPage();
        BuildYtzSkyboxPage();
    }

    private void BuildYtzRenderPage()
    {
        tabStrapRender = NewStrapPage("tabStrapRender", "Render & Profiles");

        // ---- Render & FPS Quick-Tuner ----
        StrapCard tuner = NewStrapCard(tabStrapRender, "Render & FPS Quick-Tuner",
            "Writes the profile's FastFlags (disk only), then syncs", YtzScaled(new Rectangle(16, 16, 470, 300)));

        segYtzRenderProfile = new StrapSegmented { Location = new Point(S(16), S(54)), Size = new Size(S(438), S(32)) };
        segYtzRenderProfile.SetItems(new[] { "Single-Account Main", "Multi-Alt Potato" }, 0);
        segYtzRenderProfile.SelectedIndexChanged += (_, _) => LoadYtzRenderSettings();
        tuner.Controls.Add(segYtzRenderProfile);

        string[] rowNames = { "Target FPS", "Graphics API", "Lighting", "Texture quality" };
        for (int i = 0; i < rowNames.Length; i++)
        {
            AddStrapLabel(tuner, rowNames[i], 16, 104 + i * 36, 120, muted: true);
        }

        cmbYtzFps = AddStrapCombo(tuner, 140, 100, 150,
            FlagWatchdogEngine.QuickFpsChoices.Select(f => f == 999 ? "999 (uncapped)" : f.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmbYtzGraphicsApi = AddStrapCombo(tuner, 140, 136, 150, FlagWatchdogEngine.GraphicsApiChoices);
        cmbYtzLighting = AddStrapCombo(tuner, 140, 172, 150, FlagWatchdogEngine.LightingChoices);
        cmbYtzTexture = AddStrapCombo(tuner, 140, 208, 150, FlagWatchdogEngine.TextureChoices);

        Label fpsTag = AddStrapLabel(tuner, "native cap ≤ 240", 302, 104, 152, muted: true, StrapFonts.Small);
        Label apiTag = AddStrapLabel(tuner, "allowlisted", 302, 140, 152, muted: true, StrapFonts.Small);
        Label lightTag = AddStrapLabel(tuner, "not allowlisted", 302, 176, 152, muted: true, StrapFonts.Small);
        Label texTag = AddStrapLabel(tuner, "allowlisted", 302, 212, 152, muted: true, StrapFonts.Small);
        apiTag.ForeColor = texTag.ForeColor = StrapPalette.Emerald;
        lightTag.ForeColor = fpsTag.ForeColor = StrapPalette.Amber;
        foreach (Label tag in new[] { fpsTag, apiTag, lightTag, texTag }) tag.Tag = "dynamic";

        lblYtzRenderNote = AddStrapLabel(tuner, string.Empty, 16, 246, 438, muted: true, StrapFonts.Small, height: 40);
        lblYtzRenderNote.Tag = "dynamic";

        foreach (ComboBox combo in new[] { cmbYtzFps, cmbYtzGraphicsApi, cmbYtzLighting, cmbYtzTexture })
        {
            combo.SelectedIndexChanged += (_, _) => ApplyYtzRenderSettings();
        }

        _strapTips?.SetToolTip(cmbYtzFps,
            "Written as DFIntTaskSchedulerTargetFps (not on Roblox's allowlist) and, with \"Sync native FPS cap\" on, as Roblox's own Maximum Frame Rate, " +
            "which only offers 30-240: 360 and 999 are written to the flag but the native cap stays at 240.");
        _strapTips?.SetToolTip(cmbYtzGraphicsApi, "FFlagDebugGraphicsPreferD3D11 / Vulkan / OpenGL (allowlisted). Only one is ever set; Auto removes all three.");
        _strapTips?.SetToolTip(cmbYtzLighting,
            "Voxel: DFFlagDebugRenderForceTechnologyVoxel. ShadowMap: FFlagDebugForceFutureIsBrightPhase2. Future: FFlagDebugForceFutureIsBrightPhase3. " +
            "None of these is on Roblox's allowlist: they are skipped while Strict Allowlist is on, and Roblox may ignore them anyway.");
        _strapTips?.SetToolTip(cmbYtzTexture, "DFFlagTextureQualityOverrideEnabled + DFIntTextureQualityOverride (allowlisted). Auto turns the override off.");

        // ---- Per-group / per-place Flag Pack bindings ----
        StrapCard bind = NewStrapCard(tabStrapRender, "Per-Group / Per-Place Flag Packs",
            "Layered on the profile for one launch", YtzScaled(new Rectangle(498, 16, 470, 300)));

        cmbYtzBindScope = AddStrapCombo(bind, 16, 56, 100, FlagWatchdogEngine.FlagPackBinding.GroupScope, FlagWatchdogEngine.FlagPackBinding.PlaceScope);
        cmbYtzBindKey = AddStrapCombo(bind, 124, 56, 150);
        cmbYtzBindKey.DropDownStyle = ComboBoxStyle.DropDown; // Group tag or PlaceId, typed or picked.
        cmbYtzBindPack = AddStrapCombo(bind, 282, 56, 172);
        cmbYtzBindScope.SelectedIndexChanged += (_, _) => FillYtzBindKeys();
        cmbYtzBindPack.DropDown += (_, _) => FillYtzBindPacks();

        StrapButton bindAdd = AddStrapButton(bind, "Bind Pack", 16, 94, 140);
        StrapButton bindRemove = AddStrapButton(bind, "Remove", 166, 94, 110, StrapButton.ButtonKind.Danger);
        bindAdd.Click += (_, _) => AddYtzBinding();
        bindRemove.Click += (_, _) => RemoveYtzBinding();

        // v1.9: Per-Game Profiles (Flag Pack + Skybox + Color Theme per PlaceId).
        StrapButton gameProfiles = AddStrapButton(bind, "Game Profiles…", 286, 94, 168, StrapButton.ButtonKind.Secondary);
        gameProfiles.Click += (_, _) => ShowYtzGameProfiles();
        _strapTips?.SetToolTip(gameProfiles,
            "Bind a Flag Pack, Skybox and Color Theme to a game (StrapData\\" + GameProfileManager.FileName + "): applied automatically when it launches.");

        lstYtzBindings = new ListBox
        {
            Location = new Point(S(16), S(138)),
            Size = new Size(S(438), S(110)),
            Font = StrapFonts.Body,
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text
        };
        bind.Controls.Add(lstYtzBindings);

        lblYtzBindNote = AddStrapLabel(bind, "A PlaceId binding wins over a group binding. \"Main\" also matches the Main account.",
            16, 254, 438, muted: true, StrapFonts.Small, height: 34);
        lblYtzBindNote.Tag = "dynamic";
        _strapTips?.SetToolTip(cmbYtzBindKey, "A group tag (Main, Farm, Alt or your own tag from the Accounts page) or a numeric PlaceId.");
        _strapTips?.SetToolTip(bindAdd,
            "Saved in StrapData\\flag_profiles.json. Before that account's launch the pack is merged on top of the active profile " +
            "(the pack wins), held for 45 s while the client reads it, and the launch log shows which profile applied.");

        // ---- Client Health & Version banner ----
        StrapCard health = NewStrapCard(tabStrapRender, "Roblox Client Health & Version",
            "What is on disk for the active Roblox version (SHA-256 checks)", YtzScaled(new Rectangle(16, 328, 952, 330)));

        pillYtzHealth = new StrapPill { Location = new Point(S(16), S(56)), Height = S(22) };
        pillYtzHealth.SetState("CHECKING", StrapPalette.Muted);
        health.Controls.Add(pillYtzHealth);

        // Phase 10: a Roblox UI theme row (the YTZ Gold logo & UI tint).
        string[] keys = { "Version hash", "Installed", "FastFlags", "Mods", "Skybox", "Roblox UI theme", "Last launch" };
        Label[] values = new Label[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            AddStrapLabel(health, keys[i], 16, 90 + i * 26, 120, muted: true);
            values[i] = AddStrapLabel(health, "--", 140, 90 + i * 26, 796);
            values[i].Tag = "dynamic";
        }

        (lblYtzHealthVersion, lblYtzHealthInstalled, lblYtzHealthFlags, lblYtzHealthMods, lblYtzHealthSky, lblYtzHealthTheme, lblYtzHealthLaunch) =
            (values[0], values[1], values[2], values[3], values[4], values[5], values[6]);

        btnYtzRepair = AddStrapButton(health, "Re-Verify & Repair Mods/Flags", 16, 278, 260);
        btnYtzRepair.Click += async (_, _) => await RepairYtzClientAsync();

        // v1.9: puts v1.8 leftovers in the stock Roblox folder back to vanilla (one-time migration, on demand).
        btnYtzCleanStock = AddStrapButton(health, "Clean Stock Roblox", 286, 278, 190, StrapButton.ButtonKind.Secondary);
        btnYtzCleanStock.Click += async (_, _) => await CleanYtzStockRobloxAsync(ask: true);
        _strapTips?.SetToolTip(btnYtzCleanStock,
            "YTZStrap v1.9 mods only its own copy (%LocalAppData%\\YTZStrap\\Client). This restores any file an older version changed " +
            "in the stock Roblox folder from its SHA-256-verified backup, so Roblox's own launcher stays vanilla.");

        lblYtzHealthStatus = AddStrapLabel(health, "Repairs what a Roblox update replaced: FastFlags, Mods, slots, the skybox and the Roblox UI theme.",
            490, 280, 446, muted: true, StrapFonts.Small, height: 34);
        lblYtzHealthStatus.Tag = "dynamic";
    }

    private void BuildYtzSkyboxPage()
    {
        tabStrapSkybox = NewStrapPage("tabStrapSkybox", "Skybox & Slots");

        // ---- Custom Skybox ----
        StrapCard sky = NewStrapCard(tabStrapSkybox, "Custom Skybox",
            "Roblox's default sky faces (vanilla backed up to ModsBackup\\sky\\ with SHA-256)", YtzScaled(new Rectangle(16, 16, 952, 372)));

        AddStrapLabel(sky, "Skybox", 16, 60, 70, muted: true);
        cmbYtzSky = AddStrapCombo(sky, 88, 56, 260);
        cmbYtzSky.SelectedIndexChanged += (_, _) => RefreshYtzSkyPreview();
        cmbYtzSky.DropDown += (_, _) => FillYtzSkyList();

        pillYtzSky = new StrapPill { Location = new Point(S(360), S(60)), Height = S(22) };
        pillYtzSky.SetState("VANILLA", StrapPalette.Muted);
        sky.Controls.Add(pillYtzSky);

        btnYtzSkyImport = AddStrapButton(sky, "Import Sky Pack (.zip / Folder)", 566, 52, 250, StrapButton.ButtonKind.Secondary);
        btnYtzSkyDelete = AddStrapButton(sky, "Delete", 826, 52, 110, StrapButton.ButtonKind.Danger);
        btnYtzSkyImport.Click += (_, _) => ShowYtzSkyImportMenu();
        btnYtzSkyDelete.Click += (_, _) => DeleteYtzSkyPack();

        for (int i = 0; i < SkyboxManager.Faces.Count; i++)
        {
            var thumb = new PictureBox
            {
                Location = new Point(S(16 + i * 154), S(100)),
                Size = new Size(S(144), S(144)),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = StrapPalette.Input,
                BorderStyle = BorderStyle.None
            };
            _ytzSkyThumbs.Add(thumb);
            sky.Controls.Add(thumb);
            AddStrapLabel(sky, SkyFaceName(SkyboxManager.Faces[i]), 16 + i * 154, 248, 144, muted: true, StrapFonts.Small);
        }

        btnYtzSkyApply = AddStrapButton(sky, "Apply Skybox", 16, 278, 180);
        btnYtzSkyRestore = AddStrapButton(sky, "Restore Vanilla Sky", 206, 278, 200, StrapButton.ButtonKind.Secondary);
        StrapButton folder = AddStrapButton(sky, "Open Sky Packs", 416, 278, 160, StrapButton.ButtonKind.Secondary);

        // v1.6: what a custom sky can and cannot change.
        Label skyScope = AddStrapLabel(sky,
            "Replaces Roblox's default sky. Experiences that script their own Sky object in-game still show that sky instead.",
            592, 274, 344, muted: false, StrapFonts.Small, height: 40);
        skyScope.ForeColor = StrapPalette.Accent;
        _strapTips?.SetToolTip(skyScope,
            "Roblox draws its built-in sky (the six sky512 faces in PlatformContent\\pc\\textures\\sky) whenever a place has no Sky object of its own. " +
            "Places that add a Sky object with their own textures override it, so those games keep their designed sky.");
        btnYtzSkyApply.Click += async (_, _) => await ApplyYtzSkyAsync(restore: false);
        btnYtzSkyRestore.Click += async (_, _) => await ApplyYtzSkyAsync(restore: true);
        folder.Click += (_, _) =>
        {
            if (_ytzSky == null) return;
            Directory.CreateDirectory(_ytzSky.PacksFolder);
            OpenStrapFolder(_ytzSky.PacksFolder);
        };

        lblYtzSkyStatus = AddStrapLabel(sky, "The chosen skybox is re-applied before every launch if a Roblox update replaced it.",
            16, 322, 920, muted: true, StrapFonts.Small, height: 36);
        lblYtzSkyStatus.Tag = "dynamic";

        _strapTips?.SetToolTip(btnYtzSkyImport,
            "Six images named bk/back, dn/down/bottom, ft/front, lf/left, rt/right and up/top (.png, .jpg, .dds or .tex), in a folder or a .zip. " +
            "They are copied to StrapData\\Skyboxes\\ and converted to Roblox's own sky format when applied.");
        _strapTips?.SetToolTip(btnYtzSkyApply,
            "Backs up the vanilla sky faces (SHA-256 verified) the first time, then writes the chosen faces in the same DDS format, size and mip count Roblox ships.");

        // ---- Cursor & Sound Mod Slots ----
        StrapCard slots = NewStrapCard(tabStrapSkybox, "Cursor Mod Slots", // v1.4: sounds moved to Sound Studio
            "Applied in every profile on top of Mods (StrapData\\Mods-Slots\\)", YtzScaled(new Rectangle(16, 400, 952, 230)));

        int y = 56;
        foreach (AssetModManager.ModSlot slot in AssetModManager.Slots.Where(s => !s.IsSound))
        {
            string id = slot.Id;
            bool isSound = slot.IsSound;

            PictureBox? preview = null;
            if (!isSound)
            {
                preview = new PictureBox
                {
                    Location = new Point(S(16), S(y)),
                    Size = new Size(S(32), S(32)),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = StrapPalette.Input
                };
                slots.Controls.Add(preview);
            }
            else
            {
                AddStrapLabel(slots, "♪", 22, y + 4, 24, font: StrapFonts.CardTitle);
            }

            AddStrapLabel(slots, slot.Name, 58, y + 6, 200);
            Label status = AddStrapLabel(slots, "Vanilla", 262, y + 6, 330, muted: true, StrapFonts.Small);
            status.Tag = "dynamic";

            StrapButton choose = AddStrapButton(slots, "Choose…", 602, y, 104, StrapButton.ButtonKind.Secondary);
            StrapButton test = AddStrapButton(slots, isSound ? "▶ Test" : "Preview", 714, y, 100, StrapButton.ButtonKind.Secondary);
            StrapButton restore = AddStrapButton(slots, "Restore", 822, y, 114, StrapButton.ButtonKind.Secondary);
            choose.Click += async (_, _) => await ChooseYtzSlotAsync(id);
            test.Click += (_, _) => TestYtzSlot(id);
            restore.Click += async (_, _) => await RestoreYtzSlotAsync(id);

            _ytzSlotRows[id] = (status, preview);
            y += 44;
        }

        lblYtzSlotNote = AddStrapLabel(slots,
            "Originals are backed up with SHA-256 before the first replacement; Restore puts the verified original back. Cursors: PNG up to 512×512. Sounds: Mods, Sky && Audio > Sound Studio.",
            16, y + 4, 920, muted: true, StrapFonts.Small, height: 34);
        lblYtzSlotNote.Tag = "dynamic";
    }

    private static string SkyFaceName(string face) => face switch
    {
        "bk" => "Back (bk)",
        "dn" => "Down (dn)",
        "ft" => "Front (ft)",
        "lf" => "Left (lf)",
        "rt" => "Right (rt)",
        _ => "Up (up)"
    };

    /// <summary>Rejoin &amp; Watchdog: Scheduled Memory-Leak Refresh (Auto-Cycle).</summary>
    private void BuildYtzAutoCycleCard(TabPage page, Rectangle design)
    {
        StrapCard card = NewStrapCard(page, "Scheduled Memory-Leak Refresh (Auto-Cycle)",
            "Closes and relaunches farm alts one by one; the Main client is never touched", YtzScaled(design));

        chkYtzAutoCycle = AddStrapCheck(card, "Auto-Cycle farm clients", 16, 60, 230);
        AddStrapLabel(card, "every", 252, 62, 44, muted: true);
        nudYtzCycleMinutes = AddStrapNumeric(card, 298, 58, 74, 120, 720, 240);
        AddStrapLabel(card, "min, stagger", 380, 62, 90, muted: true);
        nudYtzCycleStagger = AddStrapNumeric(card, 472, 58, 64, 5, 120, 15);
        AddStrapLabel(card, "s", 542, 62, 20, muted: true);

        btnYtzCycleNow = AddStrapButton(card, "Cycle Now", 616, 54, 150, StrapButton.ButtonKind.Secondary);
        StrapButton stop = AddStrapButton(card, "Stop", 776, 54, 160, StrapButton.ButtonKind.Danger);
        btnYtzCycleNow.Click += async (_, _) => await RunYtzAutoCycleAsync("manual");
        stop.Click += (_, _) => _ytzCycleCts?.Cancel();

        lblYtzCycleStatus = AddStrapLabel(card, "Off.", 16, 100, 920, muted: true, StrapFonts.Small, height: 34);
        lblYtzCycleStatus.Tag = "dynamic";

        chkYtzAutoCycle.CheckedChanged += (_, _) => SaveYtzAutoCycleSettings();
        nudYtzCycleMinutes.ValueChanged += (_, _) => SaveYtzAutoCycleSettings();
        nudYtzCycleStagger.ValueChanged += (_, _) => SaveYtzAutoCycleSettings();

        _strapTips?.SetToolTip(chkYtzAutoCycle,
            "Off by default. Every interval, each running non-Main alt is closed and relaunched into the same server target, one at a time with the stagger between them. " +
            "Skipped outside the Daily Schedule (Schedules & Settings), during the global cooldown and for quarantined cookies. A webhook summary is sent when alerts are on.");
    }

    /// <summary>Solo Home: the Pinned Experiences chips inside the Quick-Join card.</summary>
    private void BuildYtzPinnedRow(StrapCard join, int top)
    {
        AddStrapLabel(join, "Pinned", 16, top + 8, 60, muted: true);

        pnlYtzPinned = new FlowLayoutPanel
        {
            Location = new Point(S(80), S(top)),
            Size = new Size(S(710), S(40)),
            WrapContents = false,
            AutoScroll = false,
            BackColor = StrapPalette.Surface,
            Padding = new Padding(0),
            Margin = new Padding(0)
        };
        join.Controls.Add(pnlYtzPinned);

        StrapButton pin = AddStrapButton(join, "+ Pin", 800, top, 136, StrapButton.ButtonKind.Secondary);
        pin.Click += (_, _) => PinYtzExperience(txtStrapSoloJoin.Text.Trim());
        _strapTips?.SetToolTip(pin, "Pins a PlaceId, game link or VIP / share link (StrapData\\" + FavoritesManager.FileName + "). Right-click a pin to remove it.");
    }

    // =====================================================================
    // Start / stop / tick
    // =====================================================================

    private void StartYtzPhase9(string dataFolder)
    {
        // v1.9: Per-Game Profiles pick the sky and theme before the Skybox / UI-theme hooks run.
        StartYtzGameProfiles(dataFolder);

        _ytzSky = new SkyboxManager(dataFolder)
        {
            SelectedPreset = _strapSettings.SelectedSkybox,
            SafeModeCheck = () => _strapEngine?.SafeModeActive == true
        };
        _ytzSky.AttachPreLaunchHook(); // After the FastFlag and Mods hooks.

        _ytzFavorites = new FavoritesManager(dataFolder);

        if (_strapEngine != null)
        {
            // The launch log: which profile + pack each account launched with.
            _strapEngine.LaunchProfileResolved += (alias, note) => _ytzHistory?.Add(SessionEventKind.Launch, alias, string.Empty, note);
        }

        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            chkYtzAutoCycle.Checked = _strapSettings.AutoCycleEnabled;
            nudYtzCycleMinutes.Value = ClampNud(nudYtzCycleMinutes, _strapSettings.AutoCycleMinutes);
            nudYtzCycleStagger.Value = ClampNud(nudYtzCycleStagger, _strapSettings.AutoCycleStaggerSeconds);
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }

        ScheduleYtzAutoCycle();
        FillYtzSkyList();
        FillYtzBindKeys();
        FillYtzBindPacks();
        RefreshYtzBindings();
        LoadYtzRenderSettings();
        RefreshYtzPinnedRow(force: true);
        RefreshYtzSlots();
        BuildYtzTrayPinned();
        StartYtzV20(dataFolder); // v2.0: Solo Game Boost, live ping, server age.
    }

    private void ReloadYtzPhase9AfterImport()
    {
        _ytzFavorites?.Reload();
        if (_ytzSky != null) _ytzSky.SelectedPreset = _strapSettings.SelectedSkybox;

        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            chkYtzAutoCycle.Checked = _strapSettings.AutoCycleEnabled;
            nudYtzCycleMinutes.Value = ClampNud(nudYtzCycleMinutes, _strapSettings.AutoCycleMinutes);
            nudYtzCycleStagger.Value = ClampNud(nudYtzCycleStagger, _strapSettings.AutoCycleStaggerSeconds);
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }

        ScheduleYtzAutoCycle();
        FillYtzSkyList(_strapSettings.SelectedSkybox);
        RefreshYtzBindings();
        LoadYtzRenderSettings();
        RefreshYtzPinnedRow(force: true);
        RefreshYtzSlots();
        UpdateStrapSwatches();
    }

    private void StopYtzPhase9()
    {
        try
        {
            _ytzCycleCts?.Cancel();
            _ytzSky?.Dispose();
            StopYtzSound();
        }
        catch
        {
            // Closing is never blocked.
        }
    }

    private void TickYtzPhase9()
    {
        if (_strapSettings.AutoCycleEnabled && !_ytzCycleRunning && DateTime.UtcNow >= _ytzCycleNextUtc)
        {
            _ = RunYtzAutoCycleAsync("scheduled");
        }
    }

    private void RefreshYtzPhase9Page(TabPage? page)
    {
        if (page == tabStrapRender) RefreshYtzRenderPage();
        else if (page == tabStrapSkybox) RefreshYtzSkyStatus();
        else if (page == tabStrapWatchdog) RefreshYtzAutoCycleStatus();
        else if (page == tabStrapSoloHome) RefreshYtzPinnedRow(force: false);
    }

    // =====================================================================
    // Render & FPS Quick-Tuner
    // =====================================================================

    private FlagProfileKind YtzRenderKind =>
        segYtzRenderProfile?.SelectedIndex == 1 ? FlagProfileKind.MultiAltPotato : FlagProfileKind.SingleAccountMain;

    private void LoadYtzRenderSettings()
    {
        if (_strapEngine == null) return;

        FlagWatchdogEngine.RenderSettings settings = _strapEngine.GetRenderSettings(YtzRenderKind);
        _ytzRenderLoading = true;
        try
        {
            int fpsIndex = Array.IndexOf(FlagWatchdogEngine.QuickFpsChoices, settings.Fps);
            if (fpsIndex < 0)
            {
                // A custom cap from the JSON editor: the nearest choice is shown (nothing is written).
                fpsIndex = FlagWatchdogEngine.QuickFpsChoices
                    .Select((f, i) => (Diff: Math.Abs(f - settings.Fps), Index: i)).OrderBy(t => t.Diff).First().Index;
            }

            cmbYtzFps.SelectedIndex = fpsIndex;
            cmbYtzGraphicsApi.SelectedIndex = Math.Max(0, Array.IndexOf(FlagWatchdogEngine.GraphicsApiChoices, settings.GraphicsApi));
            cmbYtzLighting.SelectedIndex = Math.Max(0, Array.IndexOf(FlagWatchdogEngine.LightingChoices, settings.Lighting));
            cmbYtzTexture.SelectedIndex = Math.Max(0, Array.IndexOf(FlagWatchdogEngine.TextureChoices, settings.Texture));
        }
        finally
        {
            _ytzRenderLoading = false;
        }

        UpdateYtzRenderNote(settings.Fps);
    }

    private void ApplyYtzRenderSettings()
    {
        if (_ytzRenderLoading || _strapLoadingUi || _strapEngine == null) return;

        int fps = FlagWatchdogEngine.QuickFpsChoices[Math.Max(0, cmbYtzFps.SelectedIndex)];
        var settings = new FlagWatchdogEngine.RenderSettings(fps,
            FlagWatchdogEngine.GraphicsApiChoices[Math.Max(0, cmbYtzGraphicsApi.SelectedIndex)],
            FlagWatchdogEngine.LightingChoices[Math.Max(0, cmbYtzLighting.SelectedIndex)],
            FlagWatchdogEngine.TextureChoices[Math.Max(0, cmbYtzTexture.SelectedIndex)]);

        _strapEngine.ApplyRenderSettings(YtzRenderKind, settings);

        // Keep the Engine page's FPS boxes and JSON editor in step.
        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            nudStrapMainFps.Value = ClampNud(nudStrapMainFps, _strapEngine.GetProfile(FlagProfileKind.SingleAccountMain).FpsCap);
            nudStrapMultiFps.Value = ClampNud(nudStrapMultiFps, _strapEngine.GetProfile(FlagProfileKind.MultiAltPotato).FpsCap);
            LoadStrapJsonEditor(force: true);
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }

        UpdateYtzRenderNote(fps);
        lblStatus.Text = "Render Quick-Tuner: saved to the " + YtzRenderKind + " profile and synced.";
    }

    private void UpdateYtzRenderNote(int fps)
    {
        if (_strapEngine == null) return;

        string strict = _strapEngine.StrictAllowlist
            ? "Strict Allowlist is on: the FPS flag and lighting flags are skipped (only allowlisted flags are written)."
            : "Strict Allowlist is off: every flag is written; Roblox still ignores the non-allowlisted ones.";
        string native = fps > 240 ? " Native FPS cap: 240 (Roblox's menu maximum)." : string.Empty;
        lblYtzRenderNote.Text = strict + native;
    }

    private void RefreshYtzRenderPage()
    {
        RefreshYtzHealth(force: false);
        if (_strapEngine != null) UpdateYtzRenderNote(FlagWatchdogEngine.QuickFpsChoices[Math.Max(0, cmbYtzFps.SelectedIndex)]);
    }

    // =====================================================================
    // Pack bindings
    // =====================================================================

    private void FillYtzBindKeys()
    {
        if (cmbYtzBindKey == null) return;

        string current = cmbYtzBindKey.Text;
        cmbYtzBindKey.Items.Clear();

        if (cmbYtzBindScope.SelectedIndex == 1)
        {
            foreach (long place in _games.Select(g => g.PlaceId).Where(p => p > 0).Distinct().Take(50))
            {
                cmbYtzBindKey.Items.Add(place.ToString(CultureInfo.InvariantCulture));
            }
        }
        else
        {
            var tags = new List<string> { "Main", "Farm", "Alt" };
            foreach (string tag in _accounts.Select(a => a.GroupTag?.Trim() ?? string.Empty).Where(t => t.Length > 0))
            {
                if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) tags.Add(tag);
            }

            foreach (string tag in tags) cmbYtzBindKey.Items.Add(tag);
        }

        cmbYtzBindKey.Text = current;
    }

    private void FillYtzBindPacks()
    {
        if (cmbYtzBindPack == null) return;

        string? current = cmbYtzBindPack.SelectedItem as string;
        cmbYtzBindPack.Items.Clear();
        foreach (string pack in StrapFlagPacks.List()) cmbYtzBindPack.Items.Add(pack);

        int index = current == null ? -1 : cmbYtzBindPack.Items.IndexOf(current);
        cmbYtzBindPack.SelectedIndex = index >= 0 ? index : cmbYtzBindPack.Items.Count > 0 ? 0 : -1;
    }

    private void RefreshYtzBindings()
    {
        if (_strapEngine == null || lstYtzBindings == null) return;

        lstYtzBindings.BeginUpdate();
        try
        {
            lstYtzBindings.Items.Clear();
            foreach (FlagWatchdogEngine.FlagPackBinding binding in _strapEngine.GetPackBindings()
                         .OrderBy(b => b.Scope).ThenBy(b => b.Key, StringComparer.OrdinalIgnoreCase))
            {
                lstYtzBindings.Items.Add(binding);
            }
        }
        finally
        {
            lstYtzBindings.EndUpdate();
        }
    }

    private void AddYtzBinding()
    {
        if (_strapEngine == null) return;

        string scope = cmbYtzBindScope.SelectedIndex == 1 ? FlagWatchdogEngine.FlagPackBinding.PlaceScope : FlagWatchdogEngine.FlagPackBinding.GroupScope;
        string key = cmbYtzBindKey.Text.Trim();
        string? pack = cmbYtzBindPack.SelectedItem as string;

        if (pack == null)
        {
            lblYtzBindNote.Text = "Pick a Flag Pack first (Engine & FastFlags → Flag pack → Save As… creates one).";
            lblYtzBindNote.ForeColor = StrapPalette.Amber;
            return;
        }

        if (_strapEngine.SetPackBinding(scope, key, pack, out string error))
        {
            lblYtzBindNote.Text = "Bound: " + (scope == FlagWatchdogEngine.FlagPackBinding.PlaceScope ? "place " : "group ") + key + " → '" + pack + "'.";
            lblYtzBindNote.ForeColor = StrapPalette.Emerald;
            RefreshYtzBindings();
        }
        else
        {
            lblYtzBindNote.Text = error;
            lblYtzBindNote.ForeColor = StrapPalette.Coral;
        }
    }

    private void RemoveYtzBinding()
    {
        if (_strapEngine == null || lstYtzBindings.SelectedItem is not FlagWatchdogEngine.FlagPackBinding binding) return;

        _strapEngine.RemovePackBinding(binding);
        RefreshYtzBindings();
        lblYtzBindNote.Text = "Removed: " + binding + ".";
        lblYtzBindNote.ForeColor = StrapPalette.Muted;
    }

    // =====================================================================
    // Client Health & Version banner
    // =====================================================================

    private sealed record YtzHealthReport(
        string Version, string Installed, string Flags, bool FlagsOk, string Mods, bool ModsOk, string Sky, bool SkyOk, bool Found,
        string Theme = "--", bool ThemeOk = true);

    private void RefreshYtzHealth(bool force)
    {
        if (_strapEngine == null || _strapMods == null || _ytzSky == null || _ytzHealthBusy) return;
        if (!force && DateTime.UtcNow - _ytzHealthCheckedUtc < TimeSpan.FromSeconds(10)) return;

        _ytzHealthBusy = true;
        _ytzHealthCheckedUtc = DateTime.UtcNow;

        FlagWatchdogEngine engine = _strapEngine;
        AssetModManager mods = _strapMods;
        SkyboxManager sky = _ytzSky;
        ClientThemeSyncManager? theme = _ytzClientTheme;

        Task.Run(() => BuildYtzHealthReport(engine, mods, sky, theme)).ContinueWith(task =>
        {
            _ytzHealthBusy = false;
            if (IsDisposed || !task.IsCompletedSuccessfully) return;
            ShowYtzHealth(task.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>v1.1: the installed Roblox version folder name ("version-xxxx"), or null. The one
    /// detector Client Health and the About page both use.</summary>
    internal static string? DetectInstalledRobloxVersion() =>
        DetectInstalledRobloxFolder() is { } folder ? Path.GetFileName(folder) : null;

    /// <summary>The folder of the installed RobloxPlayerBeta.exe, or null.</summary>
    private static string? DetectInstalledRobloxFolder()
    {
        try
        {
            string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
            string? folder = exe == null ? null : Path.GetDirectoryName(exe);
            return string.IsNullOrEmpty(folder) || Path.GetFileName(folder).Length == 0 ? null : folder;
        }
        catch
        {
            return null;
        }
    }

    private static YtzHealthReport BuildYtzHealthReport(FlagWatchdogEngine engine, AssetModManager mods, SkyboxManager sky,
        ClientThemeSyncManager? theme)
    {
        string? folder = DetectInstalledRobloxFolder();
        if (folder == null)
        {
            return new YtzHealthReport("Not found", "--", "--", false, "--", false, "--", false, false);
        }

        string version = Path.GetFileName(folder);
        string installed;
        try
        {
            // v1.9: when stock Roblox installed this version, and the isolated YTZStrap copy.
            string stock = Path.GetDirectoryName(RobloxLauncher.FindVanillaRobloxPlayerBetaPath() ?? folder) ?? folder;
            DateTime created = Directory.GetCreationTime(stock);
            installed = created.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture) + "  (" +
                        SessionHistoryManager.FormatUptime(DateTime.Now - created) + " ago)  ·  YTZStrap client: " +
                        IsolatedClientManager.DescribeStatus();
        }
        catch
        {
            installed = "--";
        }

        FlagProfileKind kind = engine.ResolveActiveProfile();
        FlagDryRunResult dry = engine.BuildDryRun(kind);
        bool flagsOk = !engine.Enabled || dry.InSyncOnDisk;
        string flags = !engine.Enabled
            ? "Config watchdog off: ClientAppSettings.json is left alone."
            : dry.InSyncOnDisk
                ? kind + ": " + dry.FlagsWritten + " flag(s) verified on disk."
                : kind + ": differs on disk (a Roblox update?). Re-Verify & Repair writes it.";

        (bool modsOk, _, _, string modsNote) = mods.VerifyApplied();
        SkyStatus skyStatus = sky.GetStatus();
        string skyText = skyStatus.Note + (skyStatus.Format != "--" ? "  [" + skyStatus.Format + "]" : string.Empty);

        // Phase 10: the Roblox logo & UI tint.
        string themeText = "--";
        bool themeOk = true;
        if (theme != null)
        {
            ClientThemeStatus themeStatus = theme.GetStatus();
            // Not applied yet (first run, or a new Roblox version) is pending, not a fault: the
            // next launch applies it. Replaced files or an old design are worth a repair.
            themeOk = !themeStatus.ForeignTint &&
                      (!theme.Enabled ? !themeStatus.Applied : !themeStatus.Applied || themeStatus.InPlace && themeStatus.MatchesCurrentDesign);
            themeText = (theme.Enabled ? "Sync on: " : "Sync off: ") + themeStatus.Note;
        }

        return new YtzHealthReport(version, installed, flags, flagsOk, modsNote, modsOk, skyText, skyStatus.Intact, true, themeText, themeOk);
    }

    private void ShowYtzHealth(YtzHealthReport report)
    {
        lblYtzHealthVersion.Text = report.Version;
        lblYtzHealthInstalled.Text = report.Installed;
        lblYtzHealthFlags.Text = report.Flags;
        lblYtzHealthMods.Text = report.Mods;
        lblYtzHealthSky.Text = report.Sky;

        string launch = _strapEngine?.LastLaunchProfileNote ?? string.Empty;
        lblYtzHealthLaunch.Text = launch.Length == 0 ? "No account launch since the app started." : launch;

        lblYtzHealthFlags.ForeColor = report.FlagsOk ? StrapPalette.Text : StrapPalette.Amber;
        lblYtzHealthMods.ForeColor = report.ModsOk ? StrapPalette.Text : StrapPalette.Amber;
        lblYtzHealthSky.ForeColor = report.SkyOk ? StrapPalette.Text : StrapPalette.Amber;
        lblYtzHealthTheme.Text = report.Theme;
        lblYtzHealthTheme.ForeColor = report.ThemeOk ? StrapPalette.Text : StrapPalette.Amber;

        if (!report.Found) pillYtzHealth.SetState("ROBLOX NOT FOUND", StrapPalette.Coral);
        else if (report.FlagsOk && report.ModsOk && report.SkyOk && report.ThemeOk) pillYtzHealth.SetState("VERIFIED", StrapPalette.Emerald);
        else pillYtzHealth.SetState("NEEDS REPAIR", StrapPalette.Amber);
    }

    private async Task RepairYtzClientAsync()
    {
        if (_strapEngine == null || _strapMods == null || _ytzSky == null || btnYtzRepair == null) return;

        btnYtzRepair.Enabled = false;
        lblYtzHealthStatus.Text = "Re-verifying FastFlags, Mods, slots and the skybox…";
        lblYtzHealthStatus.ForeColor = StrapPalette.Muted;

        FlagWatchdogEngine engine = _strapEngine;
        AssetModManager mods = _strapMods;
        SkyboxManager sky = _ytzSky;
        ClientThemeSyncManager? theme = _ytzClientTheme;

        try
        {
            string summary = await Task.Run(() =>
            {
                FlagSyncResult flags = engine.SyncNow("re-verify & repair");
                ModApplyResult modResult = mods.RepairNow(engine.ResolveActiveProfile());
                SkyApplyResult skyResult = sky.EnsureSelectedApplied("re-verify & repair");
                ClientThemeResult? themeResult = theme?.VerifyAndRepair(); // Phase 10

                return "FastFlags: " + (flags.Success ? (flags.Written ? "rewritten" : "verified") : flags.Note) +
                       "  ·  Mods: " + (modResult.Success ? modResult.Copied + " copied, " + modResult.Unchanged + " verified" : modResult.Note) +
                       "  ·  " + (skyResult.NothingToDo ? "Sky: verified" : skyResult.Note) +
                       (themeResult == null ? string.Empty
                           : "  ·  UI theme: " + (themeResult.Success && themeResult.Tinted + themeResult.Restored == 0
                               ? (theme!.Enabled ? themeResult.Unchanged + " verified" : "vanilla")
                               : themeResult.Note));
            });
            RefreshYtzClientThemeStatus(); // Phase 10: the Appearance card follows the repair.

            lblYtzHealthStatus.Text = summary;
            lblYtzHealthStatus.ForeColor = StrapPalette.Emerald;
        }
        catch (Exception ex)
        {
            lblYtzHealthStatus.Text = "Repair failed: " + ex.Message;
            lblYtzHealthStatus.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            btnYtzRepair.Enabled = true;
            RefreshYtzHealth(force: true);
        }
    }

    // =====================================================================
    // Skybox
    // =====================================================================

    private void FillYtzSkyList(string? select = null)
    {
        if (_ytzSky == null || cmbYtzSky == null) return;

        string current = select ?? (cmbYtzSky.SelectedItem as string) ?? _ytzSky.SelectedPreset;
        IReadOnlyList<string> presets = _ytzSky.ListPresets();

        cmbYtzSky.BeginUpdate();
        try
        {
            cmbYtzSky.Items.Clear();
            foreach (string preset in presets) cmbYtzSky.Items.Add(preset);
            int index = presets.ToList().FindIndex(p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
            cmbYtzSky.SelectedIndex = index >= 0 ? index : 0;
        }
        finally
        {
            cmbYtzSky.EndUpdate();
        }

        RefreshYtzSkyPreview();
    }

    private void RefreshYtzSkyPreview()
    {
        if (_ytzSky == null || cmbYtzSky.SelectedItem is not string preset) return;

        btnYtzSkyDelete.Enabled = !SkyboxManager.IsBuiltIn(preset);
        int token = ++_ytzSkyPreviewToken;
        int size = S(144);
        SkyboxManager sky = _ytzSky;

        Task.Run(() => sky.RenderThumbnails(preset, size)).ContinueWith(task =>
        {
            Bitmap?[] images = task.IsCompletedSuccessfully ? task.Result : new Bitmap?[SkyboxManager.Faces.Count];
            if (IsDisposed || token != _ytzSkyPreviewToken)
            {
                foreach (Bitmap? image in images) image?.Dispose();
                return;
            }

            for (int i = 0; i < _ytzSkyThumbs.Count; i++)
            {
                Image? old = _ytzSkyThumbs[i].Image;
                _ytzSkyThumbs[i].Image = images[i];
                old?.Dispose();
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void RefreshYtzSkyStatus()
    {
        if (_ytzSky == null || _ytzSkyBusy) return;

        if (DateTime.UtcNow - _ytzSkyStatusUtc < TimeSpan.FromSeconds(6)) return;
        _ytzSkyStatusUtc = DateTime.UtcNow;

        SkyboxManager sky = _ytzSky;
        Task.Run(sky.GetStatus).ContinueWith(task =>
        {
            if (IsDisposed || !task.IsCompletedSuccessfully) return;
            SkyStatus status = task.Result;

            bool vanilla = string.Equals(status.AppliedOnDisk, SkyboxManager.VanillaPreset, StringComparison.OrdinalIgnoreCase);
            if (status.VersionHash == null) pillYtzSky.SetState("NO SKY FOLDER", StrapPalette.Coral);
            else if (!status.Intact) pillYtzSky.SetState("NEEDS REPAIR", StrapPalette.Amber);
            else if (vanilla) pillYtzSky.SetState("VANILLA", StrapPalette.Muted);
            else pillYtzSky.SetState("APPLIED: " + status.AppliedOnDisk.ToUpperInvariant(), StrapPalette.Emerald);

            _strapTips?.SetToolTip(pillYtzSky, status.Note + (status.Format != "--" ? "  Format: " + status.Format : string.Empty));
            RefreshYtzSlots();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private DateTime _ytzSkyStatusUtc = DateTime.MinValue;

    private async Task ApplyYtzSkyAsync(bool restore)
    {
        if (_ytzSky == null || _ytzSkyBusy) return;

        string preset = restore ? SkyboxManager.VanillaPreset : (cmbYtzSky.SelectedItem as string ?? SkyboxManager.VanillaPreset);
        if (!await EnsureYtzRobloxClosedAsync(restore ? "Restore Vanilla Sky" : "Apply Skybox")) return; // v1.6
        _ytzSkyBusy = true;
        btnYtzSkyApply.Enabled = btnYtzSkyRestore.Enabled = false;
        lblYtzSkyStatus.Text = restore ? "Restoring the vanilla sky…" : "Applying " + preset + "…";
        lblYtzSkyStatus.ForeColor = StrapPalette.Muted;

        SkyboxManager sky = _ytzSky;
        try
        {
            SkyApplyResult result = await RunYtzWithLockRetryAsync(() => sky.Apply(preset, restore ? "restore vanilla sky" : "manual"), r => r.Locked);
            _strapSettings.SelectedSkybox = sky.SelectedPreset;
            SaveStrapSettings();

            lblYtzSkyStatus.Text = result.Note;
            lblYtzSkyStatus.ForeColor = result.Success ? StrapPalette.Emerald : StrapPalette.Amber;
            if (restore) FillYtzSkyList(SkyboxManager.VanillaPreset);
        }
        catch (Exception ex)
        {
            lblYtzSkyStatus.Text = "Skybox failed: " + ex.Message;
            lblYtzSkyStatus.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _ytzSkyBusy = false;
            btnYtzSkyApply.Enabled = btnYtzSkyRestore.Enabled = true;
            _ytzSkyStatusUtc = DateTime.MinValue;
            RefreshYtzSkyStatus();
        }
    }

    private void ShowYtzSkyImportMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("From a .zip file…", null, (_, _) => ImportYtzSky(folder: false));
        menu.Items.Add("From a folder…", null, (_, _) => ImportYtzSky(folder: true));
        ThemeManager.ApplyMenuTheme(menu, true);
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(btnYtzSkyImport, new Point(0, btnYtzSkyImport.Height));
    }

    private void ImportYtzSky(bool folder)
    {
        if (_ytzSky == null) return;

        string? path = null;
        if (folder)
        {
            using var dialog = new FolderBrowserDialog { Description = "Folder with the six sky faces", UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) path = dialog.SelectedPath;
        }
        else
        {
            using var dialog = new OpenFileDialog { Filter = "Sky pack (*.zip)|*.zip", Title = "Import Sky Pack" };
            if (dialog.ShowDialog(this) == DialogResult.OK) path = dialog.FileName;
        }

        if (path == null) return;

        if (_ytzSky.TryImport(path, out string name, out string error))
        {
            FillYtzSkyList(name);
            lblYtzSkyStatus.Text = "Imported '" + name + "'. Click Apply Skybox to use it.";
            lblYtzSkyStatus.ForeColor = StrapPalette.Emerald;
        }
        else
        {
            lblYtzSkyStatus.Text = error;
            lblYtzSkyStatus.ForeColor = StrapPalette.Coral;
        }
    }

    private void DeleteYtzSkyPack()
    {
        if (_ytzSky == null || cmbYtzSky.SelectedItem is not string preset || SkyboxManager.IsBuiltIn(preset)) return;

        if (MessageBox.Show(this, "Delete the sky pack '" + preset + "' from StrapData\\Skyboxes?\n\nIf it is applied, the sky on disk stays until you apply another or restore vanilla.",
                AppBrand.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (_ytzSky.TryDeletePack(preset, out string error))
        {
            FillYtzSkyList(SkyboxManager.VanillaPreset);
            lblYtzSkyStatus.Text = "Deleted '" + preset + "'.";
            lblYtzSkyStatus.ForeColor = StrapPalette.Muted;
        }
        else
        {
            lblYtzSkyStatus.Text = error;
            lblYtzSkyStatus.ForeColor = StrapPalette.Coral;
        }
    }

    // =====================================================================
    // Cursor & Sound slots
    // =====================================================================

    private void RefreshYtzSlots()
    {
        if (_strapMods == null) return;

        foreach ((string id, (Label status, PictureBox? preview)) in _ytzSlotRows)
        {
            string? custom = _strapMods.GetSlotFile(id);
            status.Text = custom == null ? "Vanilla" : "Custom: " + new FileInfo(custom).Length.ToString("N0") + " bytes";
            status.ForeColor = custom == null ? StrapPalette.Muted : StrapPalette.Emerald;

            if (preview == null) continue;

            string? file = custom ?? _strapMods.GetVanillaSlotFile(id);
            string key = file == null ? string.Empty : file + "|" + File.GetLastWriteTimeUtc(file).Ticks;
            if (Equals(preview.Tag, key)) continue;

            preview.Tag = key;
            Image? old = preview.Image;
            preview.Image = null;
            old?.Dispose();

            if (file == null) continue;
            try
            {
                using var stream = new MemoryStream(File.ReadAllBytes(file));
                using Image image = Image.FromStream(stream);
                preview.Image = new Bitmap(image);
            }
            catch
            {
                // No preview.
            }
        }
    }

    private async Task ChooseYtzSlotAsync(string id)
    {
        AssetModManager.ModSlot? slot = AssetModManager.FindSlot(id);
        if (_strapMods == null || slot == null || _ytzSlotBusy) return;

        using var dialog = new OpenFileDialog
        {
            Title = slot.Name,
            Filter = slot.IsSound ? "Audio (*.ogg;*.mp3;*.wav)|*.ogg;*.mp3;*.wav" : "PNG image (*.png)|*.png"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        if (!_strapMods.TrySetSlot(id, dialog.FileName, out string error))
        {
            lblYtzSlotNote.Text = error;
            lblYtzSlotNote.ForeColor = StrapPalette.Coral;
            return;
        }

        await ApplyYtzSlotsAsync(slot.Name + " set");
    }

    private async Task RestoreYtzSlotAsync(string id)
    {
        AssetModManager.ModSlot? slot = AssetModManager.FindSlot(id);
        if (_strapMods == null || slot == null || _ytzSlotBusy) return;

        if (!_strapMods.ClearSlot(id, out string error))
        {
            lblYtzSlotNote.Text = error;
            lblYtzSlotNote.ForeColor = StrapPalette.Coral;
            return;
        }

        await ApplyYtzSlotsAsync(slot.Name + " restored to vanilla");
    }

    /// <summary>Applies the active profile now, so a slot change lands on disk at once.</summary>
    private async Task ApplyYtzSlotsAsync(string what)
    {
        if (_strapMods == null || _strapEngine == null) return;
        if (!await EnsureYtzRobloxClosedAsync("Apply Sounds & Slots")) // v1.6
        {
            lblYtzSlotNote.Text = what + ": saved; it is written before the next launch (Roblox is still open).";
            lblYtzSlotNote.ForeColor = StrapPalette.Amber;
            return;
        }

        _ytzSlotBusy = true;
        lblYtzSlotNote.Text = what + ": applying…";
        lblYtzSlotNote.ForeColor = StrapPalette.Muted;

        AssetModManager mods = _strapMods;
        FlagProfileKind kind = _strapEngine.ResolveActiveProfile();

        try
        {
            ModApplyResult result = await RunYtzWithLockRetryAsync(() => mods.ApplyProfile(kind, "slot change"), r => r.Locked);
            lblYtzSlotNote.Text = what + ". " + result.Note;
            lblYtzSlotNote.ForeColor = result.Success ? StrapPalette.Emerald : StrapPalette.Amber;
        }
        catch (Exception ex)
        {
            lblYtzSlotNote.Text = what + ", but applying failed: " + ex.Message;
            lblYtzSlotNote.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _ytzSlotBusy = false;
            RefreshYtzSlots();
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr callback);

    private bool _ytzSoundOpen;

    /// <summary>Plays the sound slot (MCI first; Windows has no built-in Ogg codec, so the default player is the fallback). Cursors open in the image viewer.</summary>
    private void TestYtzSlot(string id)
    {
        if (_strapMods == null) return;

        string? file = _strapMods.GetSlotFile(id) ?? _strapMods.GetVanillaSlotFile(id);
        if (file == null)
        {
            lblYtzSlotNote.Text = "No file to test: Roblox's content folder was not found.";
            lblYtzSlotNote.ForeColor = StrapPalette.Amber;
            return;
        }

        // A temp copy, so the player never holds Roblox's own file open, named after what the
        // content really is (an Ogg Vorbis file under Roblox's .mp3 name is tested as .ogg).
        bool isSound = AssetModManager.FindSlot(id)?.IsSound == true;
        string extension = Path.GetExtension(file);
        if (isSound)
        {
            try
            {
                byte[] head = new byte[16];
                using (FileStream stream = File.OpenRead(file)) _ = stream.Read(head, 0, head.Length);
                string? kind = AssetModManager.SniffAudio(head);
                if (kind != null) extension = "." + kind;
            }
            catch
            {
                // Keep the file's own extension.
            }
        }

        StopYtzSound(); // Release the previous temp file before overwriting it.
        string temp = Path.Combine(Path.GetTempPath(), "ytzstrap-slot-test" + extension);
        try
        {
            // v1.6: Sound Pack Studio presets are Ogg Vorbis, which Windows cannot play. A preset
            // (recognised by YTZStrap's own setup header) is decoded to a temporary WAV instead.
            if (isSound && extension == ".ogg" &&
                VorbisEncoder.TryDecodeOwn(File.ReadAllBytes(file), out float[] pcm, out int rate))
            {
                temp = Path.Combine(Path.GetTempPath(), "ytzstrap-slot-test.wav");
                File.WriteAllBytes(temp, VorbisEncoder.ToWav(pcm, rate));
            }
            else
            {
                File.Copy(file, temp, overwrite: true);
            }
        }
        catch
        {
            temp = file;
        }
        if (isSound)
        {
            StopYtzSound();
            if (mciSendString("open \"" + temp + "\" type mpegvideo alias ytzslot", null, 0, IntPtr.Zero) == 0 &&
                mciSendString("play ytzslot", null, 0, IntPtr.Zero) == 0)
            {
                _ytzSoundOpen = true;
                lblYtzSlotNote.Text = "Playing " + Path.GetFileName(file) + "…";
                lblYtzSlotNote.ForeColor = StrapPalette.Muted;
                return;
            }

            StopYtzSound();
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = temp, UseShellExecute = true })?.Dispose();
            lblYtzSlotNote.Text = isSound
                ? "Opened in your default audio player (Windows cannot play Ogg directly without a codec)."
                : "Opened the cursor image in your default viewer.";
            lblYtzSlotNote.ForeColor = StrapPalette.Muted;
        }
        catch (Exception ex)
        {
            lblYtzSlotNote.Text = "No app is set up to open " + Path.GetExtension(file) + " files: " + ex.Message;
            lblYtzSlotNote.ForeColor = StrapPalette.Amber;
        }
    }

    private void StopYtzSound()
    {
        if (!_ytzSoundOpen) return;
        try
        {
            mciSendString("close ytzslot", null, 0, IntPtr.Zero);
        }
        catch
        {
            // Ignore.
        }

        _ytzSoundOpen = false;
    }

    // =====================================================================
    // Auto-Cycle
    // =====================================================================

    private void SaveYtzAutoCycleSettings()
    {
        if (_strapLoadingUi) return;

        bool wasEnabled = _strapSettings.AutoCycleEnabled;
        int oldMinutes = _strapSettings.AutoCycleMinutes;

        _strapSettings.AutoCycleEnabled = chkYtzAutoCycle.Checked;
        _strapSettings.AutoCycleMinutes = (int)nudYtzCycleMinutes.Value;
        _strapSettings.AutoCycleStaggerSeconds = (int)nudYtzCycleStagger.Value;
        SaveStrapSettings();

        if (wasEnabled != _strapSettings.AutoCycleEnabled || oldMinutes != _strapSettings.AutoCycleMinutes)
        {
            ScheduleYtzAutoCycle();
        }

        RefreshYtzAutoCycleStatus();
    }

    private void ScheduleYtzAutoCycle()
    {
        _ytzCycleNextUtc = _strapSettings.AutoCycleEnabled
            ? DateTime.UtcNow.AddMinutes(Math.Clamp(_strapSettings.AutoCycleMinutes, 120, 720))
            : DateTime.MaxValue;
    }

    private string _ytzCycleLastNote = string.Empty;

    private void RefreshYtzAutoCycleStatus()
    {
        if (lblYtzCycleStatus == null) return;

        string text;
        if (_ytzCycleRunning) text = _ytzCycleLastNote;
        else if (!_strapSettings.AutoCycleEnabled) text = "Off." + (_ytzCycleLastNote.Length > 0 ? "  Last: " + _ytzCycleLastNote : string.Empty);
        else text = "Next cycle at " + _ytzCycleNextUtc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) +
                    (_ytzCycleLastNote.Length > 0 ? ".  Last: " + _ytzCycleLastNote : ".");

        lblYtzCycleStatus.Text = text;
        btnYtzCycleNow.Enabled = !_ytzCycleRunning;
    }

    /// <summary>True when the Daily Schedule ("quiet hours" outside it) allows a cycle now.</summary>
    private bool YtzInsideActiveHours()
    {
        if (!_settings.EnableSessionSchedule) return true;

        int start = _settings.ScheduleStartHour, stop = _settings.ScheduleStopHour, hour = DateTime.Now.Hour;
        if (start == stop) return true;
        return start < stop ? hour >= start && hour < stop : hour >= start || hour < stop;
    }

    private async Task RunYtzAutoCycleAsync(string reason)
    {
        if (_ytzCycleRunning) return;

        ScheduleYtzAutoCycle(); // The next scheduled pass counts from now, whatever happens below.

        string? skip = LiveClientGuard.BackgroundTuneDisabled ? "started with --no-background-tune"
            : !YtzInsideActiveHours() ? "outside the Daily Schedule (quiet hours)"
            : RobloxLauncher.IsGlobalCooldownActive ? "Roblox web requests are paused (global cooldown)"
            : _killing ? "Close All is running"
            : null;

        if (skip != null)
        {
            _ytzCycleLastNote = DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture) + " skipped: " + skip + ".";
            RefreshYtzAutoCycleStatus();
            return;
        }

        List<TrackedClient> alts = _processes.GetTrackedClients()
            .Where(c => !c.IsMain && !c.Exited && _processes.IsAccountRunning(c.Alias) && !_processes.HasPendingLaunch(c.Alias))
            .ToList();

        if (alts.Count == 0)
        {
            _ytzCycleLastNote = DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture) + ": no running farm alts to cycle.";
            RefreshYtzAutoCycleStatus();
            return;
        }

        _ytzCycleRunning = true;
        _ytzCycleCts = new CancellationTokenSource();
        CancellationToken ct = _ytzCycleCts.Token;
        int stagger = Math.Clamp(_strapSettings.AutoCycleStaggerSeconds, 5, 120);
        int cycled = 0, failed = 0, skipped = 0;
        long freedMb = 0;
        DateTime started = DateTime.Now;

        try
        {
            for (int i = 0; i < alts.Count; i++)
            {
                if (ct.IsCancellationRequested || IsDisposed) break;

                TrackedClient client = alts[i];
                string alias = client.Alias;
                SavedAccount? account = _accounts.FirstOrDefault(a => string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase));

                if (account == null || (_farmManager != null && _farmManager.IsAccountQuarantined(alias)) ||
                    RobloxLauncher.IsGlobalCooldownActive || !YtzInsideActiveHours())
                {
                    skipped++;
                    continue;
                }

                _ytzCycleLastNote = $"Cycling {i + 1} of {alts.Count}: {YtzName(alias)}…";
                RefreshYtzAutoCycleStatus();

                LaunchTarget target = _processes.GetRejoinTarget(client);
                bool autoMinimize = client.AutoMinimize;
                int oldPid = client.Pid;
                long ramBefore = YtzProcessRamMb(oldPid);

                bool closed = await _processes.CloseAccountClientGracefullyAsync(alias);
                if (!closed)
                {
                    failed++;
                    continue;
                }

                freedMb += ramBefore;

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(stagger), ct);
                }
                catch (OperationCanceledException)
                {
                    YtzHandOverToRejoin(alias, oldPid);
                    break;
                }

                // Wait for any other launch to finish (never two at once).
                for (int wait = 0; (_launchRunning || _groupActionRunning) && wait < 120 && !ct.IsCancellationRequested; wait++)
                {
                    await Task.Delay(1000, CancellationToken.None);
                }

                bool launched = false;
                if (target != null && !_launchRunning && !_killing && !RobloxLauncher.IsGlobalCooldownActive)
                {
                    _launchRunning = true;
                    try
                    {
                        await LaunchTargetAndTrackAsync(account, target, false, 0, autoMinimize);
                        launched = true;
                    }
                    catch (Exception ex)
                    {
                        lblStatus.Text = "Auto-Cycle: " + alias + " could not be relaunched: " + ex.Message;
                    }
                    finally
                    {
                        _launchRunning = false;
                    }
                }

                if (launched)
                {
                    cycled++;
                }
                else
                {
                    failed++;
                    YtzHandOverToRejoin(alias, oldPid); // Auto-Rejoin brings it back when allowed.
                }

                if (i < alts.Count - 1)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(stagger), ct);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            _ytzCycleRunning = false;
            _ytzCycleCts?.Dispose();
            _ytzCycleCts = null;
        }

        string summary = $"{cycled} relaunched, {failed} failed, {skipped} skipped of {alts.Count} alt(s); about {freedMb:N0} MB of old client RAM released";
        _ytzCycleLastNote = started.ToString("HH:mm", CultureInfo.CurrentCulture) + " (" + reason + "): " + summary + ".";
        RefreshYtzAutoCycleStatus();
        _ytzHistory?.Add(SessionEventKind.AutoCycle, "(farm alts)", string.Empty, summary);

        if (YtzHookReady(true))
        {
            SendYtzHook("♻️ Auto-Cycle finished", "Scheduled memory-leak refresh (" + reason + ").",
                failed == 0 ? WebhookNotifier.ColorRecovered : WebhookNotifier.ColorWarning,
                new List<(string, string, bool)>
                {
                    ("Relaunched", cycled.ToString(CultureInfo.InvariantCulture), true),
                    ("Failed", failed.ToString(CultureInfo.InvariantCulture), true),
                    ("Skipped", skipped.ToString(CultureInfo.InvariantCulture), true),
                    ("RAM released", "≈ " + freedMb.ToString("N0", CultureInfo.InvariantCulture) + " MB", true),
                    ("Next", _strapSettings.AutoCycleEnabled ? _ytzCycleNextUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) : "off", true)
                });
        }
    }

    private void YtzHandOverToRejoin(string alias, int oldPid)
    {
        if (_processes.TryGetTrackedClient(alias, out TrackedClient? client) && client != null && client.Pid == oldPid)
        {
            client.ClosedByUser = false;
        }
    }

    private static long YtzProcessRamMb(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.WorkingSet64 / (1024 * 1024);
        }
        catch
        {
            return 0;
        }
    }

    // =====================================================================
    // Pinned Experiences (Solo Home + tray)
    // =====================================================================

    private void RefreshYtzPinnedRow(bool force)
    {
        if (_ytzFavorites == null || pnlYtzPinned == null) return;
        if (!force && _ytzFavorites.Version == _ytzPinnedShownVersion) return;
        _ytzPinnedShownVersion = _ytzFavorites.Version;

        pnlYtzPinned.SuspendLayout();
        try
        {
            foreach (Control old in pnlYtzPinned.Controls.Cast<Control>().ToList())
            {
                pnlYtzPinned.Controls.Remove(old);
                old.Dispose();
            }

            IReadOnlyList<FavoriteExperience> favorites = _ytzFavorites.List();
            if (favorites.Count == 0)
            {
                var empty = NewStrapLabel("No pins yet: paste a link above and click + Pin.", 0, 0, S(600), muted: true, StrapFonts.Small);
                empty.Margin = new Padding(0, S(10), 0, 0);
                pnlYtzPinned.Controls.Add(empty);
                return;
            }

            int used = 0;
            foreach (FavoriteExperience favorite in favorites)
            {
                string text = (favorite.IsVip ? "★ " : "▶ ") + favorite.Name;
                int width = Math.Min(S(200), TextRenderer.MeasureText(text, StrapFonts.Body).Width + S(28));
                if (used + width > pnlYtzPinned.Width) break; // The tray menu lists every pin.

                var chip = new StrapButton
                {
                    Text = text,
                    Kind = StrapButton.ButtonKind.Secondary,
                    Size = new Size(width, S(34)),
                    Margin = new Padding(0, S(2), S(8), 0)
                };
                FavoriteExperience pinned = favorite;
                chip.Click += (_, _) => LaunchYtzFavorite(pinned);

                var menu = new ContextMenuStrip();
                menu.Items.Add("Unpin '" + favorite.Name + "'", null, (_, _) =>
                {
                    _ytzFavorites.Remove(pinned.Name);
                    RefreshYtzPinnedRow(force: true);
                });
                menu.Opening += (_, _) => ThemeManager.ApplyMenuTheme(menu, true);
                chip.ContextMenuStrip = menu;
                chip.Disposed += (_, _) => menu.Dispose();

                _strapTips?.SetToolTip(chip, (favorite.IsVip ? "VIP / share link" : "Place " + favorite.PlaceId) + ". Right-click to unpin.");
                pnlYtzPinned.Controls.Add(chip);
                used += width + S(8);
            }
        }
        finally
        {
            pnlYtzPinned.ResumeLayout(true);
        }
    }

    private void PinYtzExperience(string initialLink)
    {
        if (_ytzFavorites == null) return;

        FavoritesManager favorites = _ytzFavorites;
        bool pinned = StrapPinPrompt.Ask(this, initialLink, (name, link) =>
            favorites.TryAdd(name, link, out string error) ? null : error);

        if (pinned)
        {
            RefreshYtzPinnedRow(force: true);
            lblStatus.Text = "Pinned. It is on Solo Home and in the tray menu under Pinned Experiences.";
        }
    }

    /// <summary>
    /// Joins a pin: Solo Strap uses Home's account choice (no account = Roblox.com in the
    /// browser); Multi-Alt Manager uses the Main account.
    /// </summary>
    private async void LaunchYtzFavorite(FavoriteExperience favorite)
    {
        if (StrapSoloBusy) return;

        txtStrapSoloJoin.Text = favorite.JoinText;

        if (IsStrapSoloMode)
        {
            BtnStrapSoloJoin_Click(this, EventArgs.Empty);
            return;
        }

        SavedAccount? main = _accounts.FirstOrDefault(a => a.IsMain);
        if (main == null)
        {
            lblStatus.Text = "Pinned Experiences: set a Main account first (Accounts page), or use Solo Strap.";
            return;
        }

        if (_farmManager != null && _farmManager.IsAccountQuarantined(main.Alias))
        {
            lblStatus.Text = $"Pinned Experiences: '{main.Alias}' is quarantined ({FarmAutomationManager.QuarantinedReasonText}).";
            return;
        }

        LaunchTarget? target = await ResolveYtzQuickJoinAsync(main, txtStrapSoloJoin, pillStrapSoloJoin, favorite.PlaceId);
        if (target == null || StrapSoloBusy) return;

        await LaunchSingleWithUiAsync(main, target);
    }

    private void BuildYtzTrayPinned()
    {
        if (_ytzTrayPinned != null) return;

        _ytzTrayPinned = new ToolStripMenuItem("Pinned Experiences");
        int index = _ytzTrayLaunchMain != null ? trayMenu.Items.IndexOf(_ytzTrayLaunchMain) + 1 : 1;
        trayMenu.Items.Insert(Math.Clamp(index, 0, trayMenu.Items.Count), _ytzTrayPinned);

        trayMenu.Opening += (_, _) =>
        {
            if (_ytzTrayPinned == null || _ytzFavorites == null) return;

            _ytzTrayPinned.DropDownItems.Clear();
            IReadOnlyList<FavoriteExperience> favorites = _ytzFavorites.List();
            bool busy = StrapSoloBusy;

            if (favorites.Count == 0)
            {
                _ytzTrayPinned.DropDownItems.Add(new ToolStripMenuItem("(none yet: pin one on Solo Home)") { Enabled = false });
            }

            foreach (FavoriteExperience favorite in favorites)
            {
                FavoriteExperience pinned = favorite;
                _ytzTrayPinned.DropDownItems.Add(new ToolStripMenuItem((favorite.IsVip ? "★ " : "▶ ") + favorite.Name, null,
                    (_, _) => LaunchYtzFavorite(pinned)) { Enabled = !busy });
            }

            ThemeManager.ApplyMenuTheme(trayMenu, ThemeManager.IsDark);
        };
    }
}
