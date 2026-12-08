namespace RobloxAccountManager;

/// <summary>
/// Phase 10 / v1.1 (YTZStrap): the brand's live parts. 100% disk / Win32 based: nothing here
/// patches memory or spoofs anything.
/// - Roblox client window &amp; taskbar branding (RobloxWindowBrander: SetWindowTextW + WM_SETICON
///   with the YTZ monogram in the active color design), on by default, privacy-aware.
/// - Roblox client logo &amp; UI color sync (ClientThemeSyncManager: SHA-256 backed-up PNG tint in
///   the color design), on by default, re-applied before every launch and by Re-Verify &amp; Repair.
/// - The window, tray and splash icons follow the color design.
/// Both live engines do nothing to running clients under --no-background-tune.
/// </summary>
public partial class Form1
{
    private ClientThemeSyncManager? _ytzClientTheme;
    private RobloxWindowBrander? _ytzBrander;
    private System.Threading.Timer? _ytzBrandTimer;
    private System.Windows.Forms.Timer? _ytzDesignDebounce;
    private bool _ytzThemeBusy;
    private Icon? _ytzFormIcon;
    private Icon? _ytzTrayIcon;

    private CheckBox chkYtzBrandWindow = null!;
    private CheckBox chkYtzClientTheme = null!;
    private StrapButton btnYtzThemeApply = null!;
    private StrapButton btnYtzThemeRestore = null!;
    private StrapPill pillYtzClientTheme = null!;
    private Label lblYtzClientTheme = null!;
    private Label lblYtzHealthTheme = null!;

    private const int YtzBrandIntervalMs = 2000;

    // =====================================================================
    // Appearance card
    // =====================================================================

    private void BuildYtzClientThemeCard(TabPage page, Rectangle design)
    {
        // v1.1: "Roblox Client Color Sync": window branding, the in-game tint, a live status badge,
        // a Before → After preview of Roblox's own Tilt logo and TopBar icons, and the two actions.
        StrapCard card = NewStrapCard(page, "Roblox Client Color Sync",
            "Your color in Roblox + window names", YtzScaled(design)); // v1.6: short, the header holds Repair
        const int top = 58;

        chkYtzBrandWindow = AddStrapCheck(card, "Name Roblox windows " + AppBrand.Name, 16, top, 438);
        ((StrapCheckBox)chkYtzBrandWindow).Badge = StrapBadge.Recommended;
        AddStrapLabel(card, "Title bar and taskbar show " + AppBrand.Name + RobloxWindowBrander.TitleSeparator + "<account> (never the color name).",
            38, top + 24, 416, muted: true, StrapFonts.Small);
        _strapTips?.SetToolTip(chkYtzBrandWindow,
            "Renames Roblox's game window to " + AppBrand.Name + " (or " + AppBrand.Name + RobloxWindowBrander.TitleSeparator + "<account>) and gives it the YTZ icon. " +
            "Streamer Privacy Mode shows " + AppBrand.Name + RobloxWindowBrander.TitleSeparator + "YTZ***. Uses standard Windows window titles only; " +
            "the original title and icon come back when this is off or the app closes.");

        chkYtzClientTheme = AddStrapCheck(card, "Color Roblox's logo, menus & icons", 16, top + 48, 438);
        ((StrapCheckBox)chkYtzClientTheme).Badge = StrapBadge.Recommended;
        // v1.2: the breakdown of what is (or will be) tinted on disk.
        lblYtzThemeCounts = AddStrapLabel(card, "-- PNGs · -- atlases · -- icon fonts · --",
            38, top + 72, 416, muted: true, StrapFonts.Small);
        lblYtzThemeCounts.Tag = "dynamic";
        lblYtzThemeCounts.AutoEllipsis = true;
        const string themeTip =
            "White, light-gray and Roblox-blue pixels in Roblox's interface pictures (logo, loading screen, TopBar, menus, player list, chat and the modern sprite sheets, " +
            "PNG and DDS/TEX) turn into your color; size, shape, mip levels and transparency are kept. The TopBar and Escape-menu icons are glyphs of Roblox's " +
            "BuilderIcons font: they get a color table so they draw in your color too. Game worlds, terrain, sky and avatars are never touched. " +
            "Every original is backed up (SHA-256 checked) in StrapData\\ModsBackup\\client_theme\\; one click undoes it. Applied right before every launch.";
        _strapTips?.SetToolTip(chkYtzClientTheme, themeTip);
        _strapTips?.SetToolTip(lblYtzThemeCounts, themeTip);

        pillYtzClientTheme = new StrapPill { Location = new Point(S(16), S(top + 96)), Height = S(22) };
        pillYtzClientTheme.SetState("Checking…", StrapPalette.Muted);
        card.Controls.Add(pillYtzClientTheme);
        lblYtzClientTheme = AddStrapLabel(card, "--", 16, top + 122, 438, muted: true, StrapFonts.Small);
        lblYtzClientTheme.Tag = "dynamic";
        lblYtzClientTheme.AutoEllipsis = true;

        // v1.6: Repair / Reset Theme Cache, in the card header (like Solo Home's Beginner Presets).
        btnYtzThemeRepair = AddStrapButton(card, "Repair / Reset Theme Cache", 246, 12, 208, StrapButton.ButtonKind.Secondary);
        btnYtzThemeRepair.Click += async (_, _) => await RunYtzThemeRepairAsync();
        _strapTips?.SetToolTip(btnYtzThemeRepair,
            "Re-checks every original in ModsBackup\\client_theme\\ against its SHA-256, puts all of Roblox's UI files (and the BuilderIcons fonts) back to vanilla, " +
            "then rebuilds your current color from those originals. Use it when Roblox shows an old color or colors look doubled.");

        // Before → After: Roblox's real Tilt logo and TopBar icons, tinted in memory (read only).
        _ytzThemePreview = new YtzThemePreview { Location = new Point(S(16), S(top + 144)), Size = new Size(S(438), S(62)) };
        card.Controls.Add(_ytzThemePreview);
        _strapTips?.SetToolTip(_ytzThemePreview,
            "Roblox's own Tilt logo and TopBar icons from your install: as they are now (Before) and in your color (After). Nothing is written to show this.");

        btnYtzThemeApply = AddStrapButton(card, "Apply Color to Roblox Now", 16, top + 214, 214);
        btnYtzThemeRestore = AddStrapButton(card, "Restore Vanilla Roblox UI", 240, top + 214, 214, StrapButton.ButtonKind.Secondary);
        _strapTips?.SetToolTip(btnYtzThemeApply,
            "Backs up and tints Roblox's UI pictures now. Roblox shows them the next time it starts (a running game keeps what it already loaded).");
        _strapTips?.SetToolTip(btnYtzThemeRestore,
            "Puts every original Roblox picture and icon font back (SHA-256 checked) and turns color sync off.");

        StrapPalette.AccentChanged += (_, _) => RefreshYtzThemePreview();

        chkYtzBrandWindow.CheckedChanged += (_, _) =>
        {
            if (_strapLoadingUi) return;
            _strapSettings.BrandRobloxWindow = chkYtzBrandWindow.Checked;
            SaveStrapSettings();
            if (_ytzBrander != null) _ytzBrander.Enabled = chkYtzBrandWindow.Checked;
            KickYtzBrander(); // Brands (or reverts) right away.
        };

        chkYtzClientTheme.CheckedChanged += async (_, _) =>
        {
            if (_strapLoadingUi) return;
            _strapSettings.ClientThemeSync = chkYtzClientTheme.Checked;
            SaveStrapSettings();
            if (_ytzClientTheme != null) _ytzClientTheme.Enabled = chkYtzClientTheme.Checked;

            // On: tinted now. Off: vanilla now (both also happen before the next launch).
            await RunYtzThemeActionAsync(chkYtzClientTheme.Checked ? YtzThemeAction.Apply : YtzThemeAction.Restore);
        };

        btnYtzThemeApply.Click += async (_, _) =>
        {
            if (_ytzThemeBusy || !await EnsureYtzRobloxClosedAsync("Apply Color to Roblox")) return; // v1.6

            // Apply also turns Sync on, otherwise the next launch would put vanilla back.
            if (!chkYtzClientTheme.Checked)
            {
                bool wasLoading = _strapLoadingUi;
                _strapLoadingUi = true;
                try { chkYtzClientTheme.Checked = true; }
                finally { _strapLoadingUi = wasLoading; }

                _strapSettings.ClientThemeSync = true;
                SaveStrapSettings();
                if (_ytzClientTheme != null) _ytzClientTheme.Enabled = true;
            }

            await RunYtzThemeActionAsync(YtzThemeAction.Apply);
        };
        btnYtzThemeRestore.Click += async (_, _) =>
        {
            // v1.2: while another copy's tint blocks this one, the button is the orphan fix.
            if (_ytzForeignTint)
            {
                await RunYtzOrphanFixAsync();
                return;
            }

            if (_ytzThemeBusy || !await EnsureYtzRobloxClosedAsync("Restore Vanilla Roblox UI")) return; // v1.6

            // Restore also turns Sync off, otherwise the next launch would tint again.
            if (chkYtzClientTheme.Checked)
            {
                bool wasLoading = _strapLoadingUi;
                _strapLoadingUi = true;
                try { chkYtzClientTheme.Checked = false; }
                finally { _strapLoadingUi = wasLoading; }

                _strapSettings.ClientThemeSync = false;
                SaveStrapSettings();
                if (_ytzClientTheme != null) _ytzClientTheme.Enabled = false;
            }

            await RunYtzThemeActionAsync(YtzThemeAction.Restore);
        };
    }

    private YtzThemePreview? _ytzThemePreview;
    private List<(string Name, byte[] Png)>? _ytzPreviewSources;
    private int _ytzPreviewGeneration;

    /// <summary>Re-renders the Before → After strip in the current color (sources read once, off the UI thread).</summary>
    private void RefreshYtzThemePreview(bool reloadSources = false)
    {
        YtzThemePreview? preview = _ytzThemePreview;
        ClientThemeSyncManager? theme = _ytzClientTheme;
        if (preview == null || preview.IsDisposed) return;

        int generation = ++_ytzPreviewGeneration;
        Color primary = StrapPalette.Accent;
        Color highlight = StrapPalette.HighlightFor(primary);
        List<(string Name, byte[] Png)>? cached = reloadSources ? null : _ytzPreviewSources;

        Task.Run(() =>
        {
            List<(string Name, byte[] Png)> sources = cached ?? theme?.ReadPreviewSources() ?? new List<(string, byte[])>();
            var before = new List<Bitmap>();
            var after = new List<Bitmap>();
            foreach ((_, byte[] png) in sources)
            {
                try
                {
                    before.Add(ClientThemeSyncManager.DecodePreview(png));
                    after.Add(ClientThemeSyncManager.TintPreview(png, primary, highlight));
                }
                catch
                {
                    // Skip an unreadable image.
                }
            }

            return (sources, before, after);
        }).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully) return;
            (List<(string Name, byte[] Png)> sources, List<Bitmap> before, List<Bitmap> after) = task.Result;

            if (IsDisposed || preview.IsDisposed || generation != _ytzPreviewGeneration)
            {
                foreach (Bitmap b in before.Concat(after)) b.Dispose();
                return;
            }

            _ytzPreviewSources = sources;
            preview.SetImages(before, after, primary, highlight);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private enum YtzThemeAction
    {
        Apply,
        Restore
    }

    private async Task RunYtzThemeActionAsync(YtzThemeAction action)
    {
        ClientThemeSyncManager? theme = _ytzClientTheme;
        if (theme == null || _ytzThemeBusy) return;

        _ytzThemeBusy = true;
        btnYtzThemeApply.Enabled = btnYtzThemeRestore.Enabled = false;
        pillYtzClientTheme.SetState(action == YtzThemeAction.Apply ? "Tinting Roblox's UI…" : "Restoring vanilla UI…", StrapPalette.Amber);
        lblYtzClientTheme.Text = action == YtzThemeAction.Apply
            ? "Backing up and tinting Roblox's logo and UI textures…"
            : "Restoring the verified vanilla Roblox UI files…";
        lblYtzClientTheme.ForeColor = StrapPalette.Muted;

        try
        {
            ClientThemeResult result = await RunYtzWithLockRetryAsync(
                () => action == YtzThemeAction.Apply ? theme.ApplyNow() : theme.RestoreVanilla(), r => r.Locked); // v1.6: retry on lock

            // v1.1: a running game keeps the pictures it loaded at start, so say so plainly.
            bool running = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").Length > 0;
            string lead = !result.Success ? string.Empty
                : running ? "Done. Roblox is running: close it and start it again to see the change.  "
                : action == YtzThemeAction.Apply ? "Done: Roblox shows your color the next time it starts.  " : "Done.  ";
            lblYtzClientTheme.Text = lead + result.Note;
            lblYtzClientTheme.ForeColor = result.Success ? StrapPalette.Emerald : StrapPalette.Amber;
            _strapTips?.SetToolTip(lblYtzClientTheme, result.Note);
        }
        catch (Exception ex)
        {
            lblYtzClientTheme.Text = "Failed: " + ex.Message;
            lblYtzClientTheme.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _ytzThemeBusy = false;
            btnYtzThemeApply.Enabled = btnYtzThemeRestore.Enabled = true;
            RefreshYtzClientThemeStatus(keepNote: true);
            RefreshYtzHealth(force: true);
            RefreshYtzThemePreview(reloadSources: true);
        }
    }

    private bool _ytzForeignTint;
    private Label lblYtzThemeCounts = null!;

    /// <summary>
    /// v1.2 "Adopt / Reset Old Backup": Roblox's UI was tinted by another YTZStrap copy. Finds that
    /// copy's verified originals and adopts them; else offers to browse for the old copy, or (after
    /// a clear warning) to reset and start from the current files. Never touches a running client.
    /// </summary>
    private async Task RunYtzOrphanFixAsync()
    {
        ClientThemeSyncManager? theme = _ytzClientTheme;
        if (theme == null || _ytzThemeBusy) return;

        _ytzThemeBusy = true;
        btnYtzThemeApply.Enabled = btnYtzThemeRestore.Enabled = false;
        pillYtzClientTheme.SetState("Looking for the old copy's backups…", StrapPalette.Amber);
        string title = AppBrand.Name + " - Roblox Client Color Sync";

        try
        {
            ClientThemeResult? result = null;
            List<ClientThemeOrphan> orphans = await Task.Run(() => theme.FindOrphanedBackups());

            if (orphans.Count > 0)
            {
                ClientThemeOrphan best = orphans[0];
                if (MessageBox.Show(this,
                        "Found the original Roblox files an older YTZStrap copy backed up:\n\n" + best.CopyFolder + "\n" +
                        best.Present + " of " + best.Entries + " files, saved " + best.UpdatedUtc.ToLocalTime().ToString("g") + "\n\n" +
                        "Adopt them? Each one is SHA-256 checked and copied into this copy's backups (the old copy keeps its own). " +
                        "After that, Restore Vanilla and your color work from here.",
                        title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    result = await Task.Run(() => theme.AdoptOrphanedBackup(best.BackupFolder));
                }
            }
            else
            {
                DialogResult answer = MessageBox.Show(this,
                    "Roblox's UI was tinted by another YTZStrap copy, and its original files were not found on this PC " +
                    "(Desktop, Downloads, Documents and next to this app were searched).\n\n" +
                    "Yes: browse for the old YTZStrap folder.\n" +
                    "No: reset. This copy starts from Roblox's current, already tinted files.\n" +
                    "Cancel: change nothing.",
                    title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

                if (answer == DialogResult.Yes)
                {
                    using var dialog = new FolderBrowserDialog
                    {
                        Description = "Pick the old YTZStrap folder (the one with StrapData inside)",
                        UseDescriptionForTitle = true
                    };

                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        string picked = dialog.SelectedPath;
                        List<ClientThemeOrphan> inPicked = await Task.Run(() => theme.FindOrphanedBackups(picked));
                        ClientThemeOrphan? match = inPicked.FirstOrDefault(o => o.BackupFolder.StartsWith(picked, StringComparison.OrdinalIgnoreCase));
                        result = match != null
                            ? await Task.Run(() => theme.AdoptOrphanedBackup(match.BackupFolder))
                            : new ClientThemeResult(false, 0, 0, 0, 0, 1, "No backup for this Roblox version was found in " + picked + ".");
                    }
                }
                else if (answer == DialogResult.No &&
                         MessageBox.Show(this,
                             "Reset without the originals?\n\n" +
                             "Nothing changes in Roblox now. From here on, Restore Vanilla Roblox UI can only return to how Roblox looks today " +
                             "(the old tint), because the true originals are gone. Reinstalling Roblox is the only way back to them.",
                             title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                {
                    result = theme.ResetOrphanedTint();
                }
            }

            if (result != null)
            {
                lblYtzClientTheme.Text = result.Note;
                lblYtzClientTheme.ForeColor = result.Success ? StrapPalette.Emerald : StrapPalette.Amber;
                _strapTips?.SetToolTip(lblYtzClientTheme, result.Note);
            }
        }
        catch (Exception ex)
        {
            lblYtzClientTheme.Text = "Failed: " + ex.Message;
            lblYtzClientTheme.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _ytzThemeBusy = false;
            btnYtzThemeApply.Enabled = btnYtzThemeRestore.Enabled = true;
            RefreshYtzClientThemeStatus(keepNote: true);
            RefreshYtzHealth(force: true);
            RefreshYtzThemePreview(reloadSources: true);
        }
    }

    /// <summary>The pill (and, unless keepNote, the line under it) from the manifest on disk.</summary>
    private void RefreshYtzClientThemeStatus(bool keepNote = false)
    {
        ClientThemeSyncManager? theme = _ytzClientTheme;
        if (theme == null || pillYtzClientTheme == null || _ytzThemeBusy) return;

        Task.Run(theme.GetStatus).ContinueWith(task =>
        {
            if (IsDisposed || !task.IsCompletedSuccessfully || _ytzThemeBusy) return;
            ClientThemeStatus status = task.Result;

            // v1.1: the exact on-disk state, in words ("Active on disk: 742 UI & logo textures tinted (Gold)").
            string active = "Active on disk: " + status.TintedFiles + " UI & logo textures tinted (" + (status.DesignName ?? "Custom") + ")";
            if (status.VersionHash == null) pillYtzClientTheme.SetState("Roblox not found", StrapPalette.Coral);
            else if (status.ForeignTint) pillYtzClientTheme.SetState("Tinted by another YTZStrap copy (no backups here)", StrapPalette.Coral);
            else if (!status.Applied) pillYtzClientTheme.SetState(theme.Enabled ? "Vanilla (your color is applied at the next launch)" : "Vanilla", theme.Enabled ? StrapPalette.Amber : StrapPalette.Muted);
            else if (!theme.Enabled) pillYtzClientTheme.SetState(active + " · sync off", StrapPalette.Amber);
            else if (!status.MatchesCurrentDesign || !status.InPlace) pillYtzClientTheme.SetState(active + " · updates at next launch", StrapPalette.Amber);
            else pillYtzClientTheme.SetState(active, StrapPalette.Accent);
            _strapTips?.SetToolTip(pillYtzClientTheme, (status.ForeignTint ? ClientThemeSyncManager.ForeignTintDetail : status.Note) +
                                                       (status.VersionHash != null ? "  (" + status.VersionHash + ")" : string.Empty));
            if (status.ForeignTint) _strapTips?.SetToolTip(lblYtzClientTheme, ClientThemeSyncManager.ForeignTintDetail);

            // v1.2: the breakdown line, and the Restore button doubles as the orphan fix.
            ClientThemeCounts counts = status.Counts ?? new ClientThemeCounts(0, 0, 0, false);
            string color = status.Applied ? status.DesignName ?? "Custom" : status.ForeignTint ? "another copy's" : "Vanilla";
            // v1.4: compact, so it fits its 416 px column (the v1.3 layout audit found it cut off).
            lblYtzThemeCounts.Text = (counts.Tinted ? string.Empty : "Ready · ") + counts.Pngs.ToString("N0") + " PNGs · " +
                                     counts.Atlases.ToString("N0") + " atlases · " + counts.Fonts + " icon fonts · " + color;
            _strapTips?.SetToolTip(lblYtzThemeCounts,
                "PNGs: " + counts.Pngs.ToString("N0") + " | DDS/TEX Atlases: " + counts.Atlases.ToString("N0") +
                " | Icon fonts: " + counts.Fonts + " | Active Color: " + color);
            _ytzForeignTint = status.ForeignTint;
            btnYtzThemeRestore.Text = status.ForeignTint ? "Adopt / Reset Old Backup" : "Restore Vanilla Roblox UI";
            _strapTips?.SetToolTip(btnYtzThemeRestore, status.ForeignTint
                ? "Finds the originals an older YTZStrap copy backed up and adopts them (SHA-256 checked), so Restore and re-tinting work here. " +
                  "If none can be found you can browse for the old copy, or reset (with a clear warning)."
                : "Puts every original Roblox picture and icon font back (SHA-256 checked) and turns color sync off.");

            if (!keepNote)
            {
                lblYtzClientTheme.Text = status.Note;
                lblYtzClientTheme.ForeColor = StrapPalette.Muted;
                _strapTips?.SetToolTip(lblYtzClientTheme, status.Note);
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // =====================================================================
    // Lifecycle
    // =====================================================================

    /// <summary>Settings to engines (also called from ApplyStrapSettingsToEngines, so imports apply too).</summary>
    private void ApplyYtzPhase10Settings()
    {
        if (_ytzClientTheme != null)
        {
            _ytzClientTheme.Enabled = _strapSettings.ClientThemeSync;
            _ytzClientTheme.SetDesign(StrapPalette.Accent);
        }

        if (_ytzBrander != null) _ytzBrander.Enabled = _strapSettings.BrandRobloxWindow;
        ApplyYtzAppIcons();
    }

    private void StartYtzPhase10(string dataFolder)
    {
        _ytzClientTheme = new ClientThemeSyncManager(dataFolder, _strapMods)
        {
            Enabled = _strapSettings.ClientThemeSync,
            SafeModeCheck = () => _strapEngine?.SafeModeActive == true
        };
        _ytzClientTheme.SetDesign(StrapPalette.Accent);
        _ytzClientTheme.AttachPreLaunchHook(); // After the FastFlag, Mods and skybox hooks.

        _ytzBrander = new RobloxWindowBrander
        {
            Enabled = _strapSettings.BrandRobloxWindow,
            ResolveAccountName = pid =>
            {
                string? alias = _processes.GetAliasForPid(pid);
                if (string.IsNullOrEmpty(alias)) return null;
                return YtzPrivacy ? "YTZ***" : alias; // Streamer Privacy Mode: nothing of the name shows.
            }
        };
        _ytzBrander.SetAccent(StrapPalette.Accent);

        // Off the UI thread: a slow or hung Roblox window never stalls the app. Under
        // --no-background-tune Tick returns at once, so live clients are never touched.
        _ytzBrandTimer = new System.Threading.Timer(_ => _ytzBrander?.Tick(), null, YtzBrandIntervalMs, YtzBrandIntervalMs);

        _ytzDesignDebounce = new System.Windows.Forms.Timer(components) { Interval = 1500 };
        _ytzDesignDebounce.Tick += async (_, _) =>
        {
            _ytzDesignDebounce.Stop();
            if (_strapSettings.ClientThemeSync && !LiveClientGuard.BackgroundTuneDisabled)
            {
                await RunYtzThemeActionAsync(YtzThemeAction.Apply);
            }
        };

        LoadYtzPhase10Ui();
        ApplyYtzAppIcons();
        RefreshYtzClientThemeStatus();
        RefreshYtzThemePreview(reloadSources: true);
        StartYtzThemeWarmUp(); // v1.1
    }

    /// <summary>
    /// v1.1: the first full tint pass now covers ~1,500 files, so it runs once in the background
    /// at startup (when Sync is on and no Roblox client is running) instead of delaying the first
    /// launch. Never under --no-background-tune or --layout-audit, and never while a client runs.
    /// </summary>
    private void StartYtzThemeWarmUp()
    {
        ClientThemeSyncManager? theme = _ytzClientTheme;
        if (theme == null || !_strapSettings.ClientThemeSync || LiveClientGuard.BackgroundTuneDisabled) return;

        Task.Run(() =>
        {
            try
            {
                if (System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").Length > 0) return null;
                ClientThemeStatus status = theme.GetStatus();
                if (status.VersionHash == null || status.Applied && status.MatchesCurrentDesign && status.InPlace) return null;
                return (ClientThemeResult?)theme.EnsureForLaunch("startup warm-up");
            }
            catch
            {
                return null;
            }
        }).ContinueWith(task =>
        {
            if (IsDisposed || !task.IsCompletedSuccessfully || task.Result == null) return;
            RefreshYtzClientThemeStatus();
            RefreshYtzThemePreview(reloadSources: true);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void LoadYtzPhase10Ui()
    {
        if (chkYtzBrandWindow == null) return;

        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            chkYtzBrandWindow.Checked = _strapSettings.BrandRobloxWindow;
            chkYtzClientTheme.Checked = _strapSettings.ClientThemeSync;
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }
    }

    private void ReloadYtzPhase10AfterImport()
    {
        ApplyYtzPhase10Settings();
        LoadYtzPhase10Ui();
        _ytzBrander?.SetAccent(StrapPalette.Accent);
        UpdateStrapSwatches();
        RefreshYtzClientThemeStatus();
    }

    private void StopYtzPhase10()
    {
        try
        {
            _ytzDesignDebounce?.Stop();
            _ytzBrandTimer?.Dispose();
            _ytzBrandTimer = null;
            _ytzBrander?.Dispose(); // Original titles and icons back (our icon handles die with us).
            _ytzClientTheme?.Dispose();
        }
        catch
        {
            // Closing is never blocked.
        }
    }

    /// <summary>One brander pass now (after a toggle), off the UI thread.</summary>
    private void KickYtzBrander()
    {
        RobloxWindowBrander? brander = _ytzBrander;
        if (brander != null) Task.Run(brander.Tick);
    }

    // =====================================================================
    // Color design changes
    // =====================================================================

    /// <summary>After the user picks a color design: icons, branded windows and the Roblox tint.</summary>
    private void OnYtzDesignChanged()
    {
        ApplyYtzAppIcons();
        _ytzBrander?.SetAccent(StrapPalette.Accent);
        KickYtzBrander();
        _ytzClientTheme?.SetDesign(StrapPalette.Accent);

        // Re-tint once the user stops clicking through designs (a full pass reads ~hundreds of files).
        if (_ytzDesignDebounce != null && _strapSettings.ClientThemeSync)
        {
            _ytzDesignDebounce.Stop();
            _ytzDesignDebounce.Start();
        }

        RefreshYtzClientThemeStatus();
    }

    /// <summary>The window and tray icons: the YTZ monogram in the active color design.</summary>
    private void ApplyYtzAppIcons()
    {
        try
        {
            Icon form = YtzEmblem.CreateIcon(32, StrapPalette.Accent);
            Icon tray = YtzEmblem.CreateIcon(32, StrapPalette.Accent);

            Icon = form;
            trayIcon.Icon = tray;

            _ytzFormIcon?.Dispose();
            _ytzTrayIcon?.Dispose();
            _ytzFormIcon = form;
            _ytzTrayIcon = tray;
        }
        catch
        {
            // The previous icons stay.
        }
    }
}
