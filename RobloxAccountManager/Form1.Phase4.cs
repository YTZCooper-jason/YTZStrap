using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>
/// Phase 4 (Strap Launcher): allowlist badge, Saved Flag Packs, Dry-Run preview, Safe Mode
/// launch and Config Backup export/import. UI built in Form1.Strap.cs (Engine and About pages).
/// </summary>
public partial class Form1
{
    // ---------- Engine page: allowlist + Flag Packs ----------

    private StrapPill pillStrapAllowlist = null!;
    private ComboBox cmbStrapFlagPack = null!;
    private StrapButton btnStrapPackLoad = null!;
    private StrapButton btnStrapPackMerge = null!;
    private StrapButton btnStrapPackSave = null!;
    private StrapButton btnStrapPackDelete = null!;
    private StrapButton btnStrapDryRun = null!;
    private StrapButton btnStrapSafeLaunch = null!;
    private System.Windows.Forms.Timer? _strapAllowlistTimer;
    private FlagPackManager? _strapFlagPacks;
    private bool _strapSafeLaunchRunning;

    // How long {} stays after a Safe Mode launch (Roblox reads the file while the client starts).
    private static readonly TimeSpan StrapSafeModeHold = TimeSpan.FromSeconds(60);

    // ---------- About page: Config Backup ----------

    private StrapButton btnStrapExportConfig = null!;
    private StrapButton btnStrapImportConfig = null!;
    private Label lblStrapBackupStatus = null!;

    private static readonly JsonSerializerOptions StrapIndentedJson = new() { WriteIndented = true };

    private static string StrapDataFolder =>
        Path.Combine(AppContext.BaseDirectory, FlagWatchdogEngine.StrapDataFolderName);

    private FlagPackManager StrapFlagPacks
    {
        get
        {
            if (_strapFlagPacks == null)
            {
                _strapFlagPacks = new FlagPackManager(StrapDataFolder);
                _strapFlagPacks.EnsureBuiltIns();
            }

            return _strapFlagPacks;
        }
    }

    // =====================================================================
    // Flag Packs row (Engine page)
    // =====================================================================

    private void BuildStrapFlagPackRow(Control editor, int y)
    {
        AddStrapLabel(editor, "Flag pack", 16, y + 8, 70, muted: true);
        cmbStrapFlagPack = AddStrapCombo(editor, 88, y + 4, 232);
        cmbStrapFlagPack.DropDown += (_, _) => RefreshStrapFlagPackList();
        cmbStrapFlagPack.SelectedIndexChanged += (_, _) => UpdateStrapPackButtons();

        btnStrapPackLoad = AddStrapButton(editor, "Load", 330, y, 76);
        btnStrapPackMerge = AddStrapButton(editor, "Merge", 414, y, 80, StrapButton.ButtonKind.Secondary);
        btnStrapPackSave = AddStrapButton(editor, "Save As…", 502, y, 96, StrapButton.ButtonKind.Secondary);
        btnStrapPackDelete = AddStrapButton(editor, "Delete", 606, y, 80, StrapButton.ButtonKind.Danger);
        btnStrapDryRun = AddStrapButton(editor, "Dry-Run Preview", 694, y, 150, StrapButton.ButtonKind.Secondary);
        StrapButton folder = AddStrapButton(editor, "Folder", 852, y, 84, StrapButton.ButtonKind.Secondary);

        btnStrapPackLoad.Click += (_, _) => LoadStrapFlagPack(merge: false);
        btnStrapPackMerge.Click += (_, _) => LoadStrapFlagPack(merge: true);
        btnStrapPackSave.Click += (_, _) => SaveStrapFlagPack();
        btnStrapPackDelete.Click += (_, _) => DeleteStrapFlagPack();
        btnStrapDryRun.Click += (_, _) => ShowStrapDryRun();
        folder.Click += (_, _) => OpenStrapFolder(StrapFlagPacks.Folder);

        _strapTips?.SetToolTip(btnStrapPackLoad, "Replaces the profile being edited with the pack (your FPS cap is kept), then validates, saves and syncs.");
        _strapTips?.SetToolTip(btnStrapPackMerge, "Adds the pack's flags to the profile being edited (the pack wins on conflicts), then validates, saves and syncs.");
        _strapTips?.SetToolTip(btnStrapPackSave, "Saves the JSON in the editor as a named pack in StrapData\\FlagPacks\\.");
        _strapTips?.SetToolTip(btnStrapPackDelete, "Deletes the selected custom pack. Built-in packs cannot be deleted.");
        _strapTips?.SetToolTip(btnStrapDryRun, "Shows the exact ClientAppSettings.json that will be written before the next launch, without writing it.");
        _strapTips?.SetToolTip(pillStrapAllowlist,
            "Roblox only honours allowlisted FastFlags (disk-based ClientAppSettings.json only). Others are ignored by the client.");
    }

    private void RefreshStrapFlagPackList(string? select = null)
    {
        if (cmbStrapFlagPack == null) return;

        string? current = select ?? cmbStrapFlagPack.SelectedItem as string;
        IReadOnlyList<string> packs = StrapFlagPacks.List();

        cmbStrapFlagPack.BeginUpdate();
        try
        {
            cmbStrapFlagPack.Items.Clear();
            foreach (string pack in packs)
            {
                cmbStrapFlagPack.Items.Add(pack);
            }

            int index = current == null ? -1 : packs.ToList().FindIndex(p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
            cmbStrapFlagPack.SelectedIndex = index >= 0 ? index : packs.Count > 0 ? 0 : -1;
        }
        finally
        {
            cmbStrapFlagPack.EndUpdate();
        }

        UpdateStrapPackButtons();
    }

    private void UpdateStrapPackButtons()
    {
        string? name = cmbStrapFlagPack.SelectedItem as string;
        bool has = name != null;

        btnStrapPackLoad.Enabled = has;
        btnStrapPackMerge.Enabled = has;
        btnStrapPackDelete.Enabled = has && !FlagPackManager.IsBuiltIn(name!);
    }

    private void LoadStrapFlagPack(bool merge)
    {
        if (_strapEngine == null) return;

        if (cmbStrapFlagPack.SelectedItem is not string name)
        {
            SetStrapValidation("Pick a flag pack first.", StrapPalette.Amber);
            return;
        }

        if (!StrapFlagPacks.TryLoad(name, out JsonObject? pack, out string error) || pack == null)
        {
            SetStrapValidation(error, StrapPalette.Coral);
            return;
        }

        FlagProfileKind kind = StrapEditingKind;
        JsonObject result;

        if (merge)
        {
            if (!FlagWatchdogEngine.ValidateFlagsJson(txtStrapFlagsJson.Text, out JsonObject? current, out List<string> errors, out _) ||
                current == null)
            {
                SetStrapValidation("Fix the editor JSON before merging: " + string.Join("  ", errors.Take(2)), StrapPalette.Coral);
                return;
            }

            result = FlagPackManager.Merge(current, pack);
        }
        else
        {
            string question = "Replace every flag of " + kind + " with the pack '" + name + "'?" +
                              (_strapJsonDirty ? "\n\nYour unsaved editor changes are discarded." : string.Empty) +
                              "\n\nTip: Save As… first to keep the current flags as a pack.";
            if (MessageBox.Show(question, "Load Flag Pack", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            result = (JsonObject)pack.DeepClone();

            // Keep the profile's FPS cap when the pack has none.
            if (!result.ContainsKey(FlagWatchdogEngine.FpsFlagName))
            {
                result[FlagWatchdogEngine.FpsFlagName] = _strapEngine.GetProfile(kind).FpsCap;
            }
        }

        txtStrapFlagsJson.Text = result.ToJsonString(StrapIndentedJson).Replace("\r\n", "\n").Replace("\n", "\r\n");
        BtnStrapValidateApply_Click(btnStrapPackLoad, EventArgs.Empty); // Validate, save and sync in the same click.
        lblStatus.Text = (merge ? "Merged" : "Loaded") + " flag pack '" + name + "' into " + kind + ".";
    }

    private void SaveStrapFlagPack()
    {
        if (!FlagWatchdogEngine.ValidateFlagsJson(txtStrapFlagsJson.Text, out _, out List<string> errors, out _))
        {
            SetStrapValidation("Fix the editor JSON before saving a pack: " + string.Join("  ", errors.Take(2)), StrapPalette.Coral);
            return;
        }

        string suggestion = cmbStrapFlagPack.SelectedItem is string selected && !FlagPackManager.IsBuiltIn(selected)
            ? selected
            : "My Pack";

        string? name = StrapTextPrompt.Ask(this, "Save Flag Pack",
            "Save the editor JSON (" + StrapEditingKind + ") as a pack named:", suggestion,
            value =>
            {
                string? clean = FlagPackManager.NormalizeName(value, out string problem);
                if (clean == null) return problem;
                return FlagPackManager.IsBuiltIn(clean) ? "'" + clean + "' is a built-in pack. Choose another name." : null;
            });

        if (name == null) return;

        bool overwrite = false;
        if (StrapFlagPacks.Exists(name))
        {
            if (MessageBox.Show("A pack named '" + name + "' already exists. Replace it?", "Save Flag Pack",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            overwrite = true;
        }

        if (!StrapFlagPacks.TrySave(name, txtStrapFlagsJson.Text, overwrite, out string saved, out string error))
        {
            SetStrapValidation(error, StrapPalette.Coral);
            return;
        }

        RefreshStrapFlagPackList(saved);
        lblStatus.Text = "Saved flag pack '" + saved + "' to " + StrapFlagPacks.Folder + ".";
        SetStrapValidation("Saved flag pack '" + saved + "'.", StrapPalette.Emerald);
    }

    private void DeleteStrapFlagPack()
    {
        if (cmbStrapFlagPack.SelectedItem is not string name) return;

        if (FlagPackManager.IsBuiltIn(name))
        {
            SetStrapValidation("Built-in packs cannot be deleted.", StrapPalette.Amber);
            return;
        }

        if (MessageBox.Show("Delete the flag pack '" + name + "'?", "Delete Flag Pack",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        if (!StrapFlagPacks.TryDelete(name, out string error))
        {
            SetStrapValidation(error, StrapPalette.Coral);
            return;
        }

        RefreshStrapFlagPackList();
        lblStatus.Text = "Deleted flag pack '" + name + "'.";
    }

    // =====================================================================
    // Allowlist badge
    // =====================================================================

    private void QueueStrapAllowlistBadge()
    {
        if (_strapAllowlistTimer == null)
        {
            _strapAllowlistTimer = new System.Windows.Forms.Timer(components) { Interval = 300 };
            _strapAllowlistTimer.Tick += (_, _) =>
            {
                _strapAllowlistTimer.Stop();
                UpdateStrapAllowlistBadge();
            };
        }

        _strapAllowlistTimer.Stop();
        _strapAllowlistTimer.Start();
    }

    private void UpdateStrapAllowlistBadge()
    {
        if (pillStrapAllowlist == null || txtStrapFlagsJson == null) return;

        JsonObject? flags = null;
        try
        {
            flags = string.IsNullOrWhiteSpace(txtStrapFlagsJson.Text)
                ? new JsonObject()
                : JsonNode.Parse(txtStrapFlagsJson.Text) as JsonObject;
        }
        catch (JsonException)
        {
            flags = null;
        }

        if (flags == null)
        {
            pillStrapAllowlist.SetState("JSON ERROR", StrapPalette.Coral);
            _strapTips?.SetToolTip(pillStrapAllowlist, "The editor does not contain one JSON object.");
            return;
        }

        FlagAllowlistReport report = FlagWatchdogEngine.AnalyzeAllowlist(flags.Select(p => p.Key));
        pillStrapAllowlist.SetState(report.Active.Count + " ALLOWLISTED · " + report.Ignored.Count + " IGNORED",
            report.Ignored.Count == 0 ? StrapPalette.Emerald : StrapPalette.Amber);

        string tip = report.Active.Count + " Allowlisted (Active): honoured by Roblox.\n" +
                     report.Ignored.Count + " Non-Allowlisted (Ignored by Roblox)" +
                     (_strapSettings.StrictAllowlist ? ", not written while Strict allowlist is on" : ", written but ignored") + ".";
        if (report.Ignored.Count > 0)
        {
            tip += "\n\nIgnored:\n" + string.Join("\n", report.Ignored.Take(12).Select(i => "• " + i.Name + " (" + i.Category + ")")) +
                   (report.Ignored.Count > 12 ? "\n… and " + (report.Ignored.Count - 12) + " more (see Dry-Run Preview)" : string.Empty);
        }

        _strapTips?.SetToolTip(pillStrapAllowlist, tip);
    }

    // =====================================================================
    // Dry-Run Preview
    // =====================================================================

    private void ShowStrapDryRun()
    {
        if (_strapEngine == null) return;

        FlagProfileKind kind = StrapEditingKind;
        JsonObject? editorFlags = null;
        string source = "the saved " + kind + " profile";

        if (_strapJsonDirty)
        {
            if (!FlagWatchdogEngine.ValidateFlagsJson(txtStrapFlagsJson.Text, out editorFlags, out List<string> errors, out _) ||
                editorFlags == null)
            {
                SetStrapValidation("Fix the editor JSON to preview it: " + string.Join("  ", errors.Take(2)), StrapPalette.Coral);
                return;
            }

            source = "the unsaved editor JSON for " + kind + " (press Validate & Apply Now to save it)";
        }

        FlagDryRunResult dryRun = _strapEngine.BuildDryRun(kind, editorFlags);
        JsonObject flags = editorFlags ?? _strapEngine.GetProfile(kind).Flags;
        FlagAllowlistReport report = FlagWatchdogEngine.AnalyzeAllowlist(flags.Select(p => p.Key));

        StrapJsonPreviewForm.ShowPreview(this, dryRun, report, source);
    }

    // =====================================================================
    // Safe Mode launch
    // =====================================================================

    private async Task LaunchStrapSafeModeAsync()
    {
        if (_strapEngine == null) return;

        if (_launchRunning || _strapSafeLaunchRunning)
        {
            lblStatus.Text = "A launch is already running.";
            return;
        }

        SavedAccount? account = GetSelectedAccount();
        if (account == null)
        {
            MessageBox.Show("Select an account on the Accounts page first.", "Launch in Safe Mode",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!TryBuildLaunchTarget(out LaunchTarget target)) return;

        int running = _processes.LastRobloxProcessCount;
        if (running > 0 && _strapMods != null && _strapSettings.ModsEnabled)
        {
            DialogResult answer = MessageBox.Show(
                running + " Roblox client(s) are already running. They share Roblox's content folder, so textures they load " +
                "from now on are vanilla until the next normal launch re-applies your mods.\n\nLaunch '" + account.Alias +
                "' in Safe Mode anyway?",
                "Launch in Safe Mode", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
        }

        FlagWatchdogEngine engine = _strapEngine;
        AssetModManager? mods = _strapMods;

        _strapSafeLaunchRunning = true;
        _launchRunning = true;
        SetLaunchButtonsEnabled(false);
        btnStrapSafeLaunch.Enabled = false;
        btnStrapSafeLaunch.Text = "Safe Mode…";
        lblStatus.Text = "Safe Mode: launching '" + account.Alias + "' with no FastFlags and vanilla mods...";

        try
        {
            if (mods != null) mods.SafeModeArmed = true;
            FlagSyncResult armed = await Task.Run(() => engine.ArmSafeMode());
            if (!armed.Success)
            {
                lblStatus.Text = "Safe Mode: " + armed.Note;
            }

            await LaunchTargetAndTrackAsync(account, target, false, 0, chkAutoMinimize.Checked);

            lblStatus.Text = "Launched '" + account.Alias + "' in Safe Mode (no FastFlags, vanilla mods). " +
                             "Your profiles and mods are used again from the next normal launch.";
            SetStrapValidation("Safe Mode launch done: ClientAppSettings.json is {} for " + (int)StrapSafeModeHold.TotalSeconds +
                               " s, then your profile is written again. Nothing saved was changed.", StrapPalette.Emerald);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Safe Mode launch failed.";
            string message = RobloxLauncher.DescribeLaunchError(ex, out string title);
            MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            engine.ReleaseSafeMode(StrapSafeModeHold);
            if (mods != null) mods.SafeModeArmed = false;

            _launchRunning = false;
            _strapSafeLaunchRunning = false;

            if (!IsDisposed)
            {
                SetLaunchButtonsEnabled(true);
                btnStrapSafeLaunch.Enabled = true;
                btnStrapSafeLaunch.Text = "Launch in Safe Mode";
                RefreshStrapEnginePage();
            }
        }
    }

    // =====================================================================
    // Config Backup (About page)
    // =====================================================================

    private async Task ExportStrapConfigAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export Config Backup",
            Filter = "Strap config backup (*.zip)|*.zip",
            FileName = "StrapConfig-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip",
            OverwritePrompt = true,
            AddExtension = true,
            DefaultExt = "zip"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        // Everything in memory goes to disk first, so the backup is current.
        SaveStrapSettings();
        _strapEngine?.SaveProfiles();

        string path = dialog.FileName;
        SetStrapBackupBusy(true, "Exporting...");
        StrapBackupResult result;
        try
        {
            result = await Task.Run(() => StrapConfigBackup.Export(StrapDataFolder, path, StrapAppVersion));
        }
        finally
        {
            SetStrapBackupBusy(false, null);
        }

        SetStrapBackupStatus(result.Success ? result.Note + " Saved to " + path : result.Note,
            result.Success ? StrapPalette.Emerald : StrapPalette.Coral);
        lblStatus.Text = result.Success ? "Config backup exported." : "Config backup export failed.";
    }

    private async Task ImportStrapConfigAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import Config Backup",
            Filter = "Strap config backup (*.zip)|*.zip",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        if (MessageBox.Show(
                "Import replaces your Strap settings, FastFlag profiles, Flag Packs and Mods / Mods-Potato files with the copies in the backup " +
                "(files that are not in the backup are kept).\n\nYour current config is saved to StrapData\\ConfigBackups\\ first. " +
                "Accounts and cookies are never part of a backup.\n\nImport now?",
                "Import Config Backup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        SaveStrapSettings();
        _strapEngine?.SaveProfiles();

        string path = dialog.FileName;
        SetStrapBackupBusy(true, "Importing...");
        StrapBackupResult result;
        try
        {
            result = await Task.Run(() => StrapConfigBackup.Import(path, StrapDataFolder, StrapAppVersion));
        }
        finally
        {
            SetStrapBackupBusy(false, null);
        }

        if (!result.Success)
        {
            SetStrapBackupStatus(result.Note, StrapPalette.Coral);
            lblStatus.Text = "Config backup import failed.";
            return;
        }

        ReloadStrapConfigAfterImport();

        SetStrapBackupStatus(result.Note + " Previous config saved to " +
                             (result.SafetyBackup != null ? Path.GetFileName(result.SafetyBackup) : "--") + ".",
            StrapPalette.Emerald);
        lblStatus.Text = "Config backup imported and applied.";
    }

    /// <summary>Re-reads every imported file and puts it into the engines and the UI.</summary>
    private void ReloadStrapConfigAfterImport()
    {
        if (string.IsNullOrEmpty(_strapSettingsPath)) return;

        _strapSettings = StrapSettings.Load(_strapSettingsPath);
        _strapEngine?.ReloadProfiles();
        _strapJsonDirty = false;

        ApplyStrapSettingsToEngines();
        LoadStrapSettingsIntoUi();

        // Phase 8: macro loop settings, webhook events and privacy may have changed.
        LoadYtzMacroSettings();
        LoadYtzWebhookCard();

        // Phase 9: pins, pack bindings (in flag_profiles.json), skybox choice, Auto-Cycle, render tuner.
        ReloadYtzPhase9AfterImport();
        ReloadYtzPhase10AfterImport(); // Phase 10: window branding, client theme sync, color design.
        SetYtzPrivacy(_strapSettings.StreamerPrivacy);

        // Phase 7: an imported config may carry the other app mode.
        ApplyStrapModeLocks();
        ApplyStrapAppModeUi();
        if (!IsStrapSectionShown(_strapActiveSection)) NavigateStrapSection(StrapModeHomeSection);

        // The protocol switch may have changed either way.
        try
        {
            if (!_strapSettings.Phase2Bootstrapper && BootstrapLauncher.IsProtocolRegistered())
            {
                BootstrapLauncher.UnregisterProtocol(out _);
            }
        }
        catch
        {
            // Registry access is best effort.
        }

        EnsureStrapProtocolRegistration(quiet: true);

        // The tracker keeps the region table in memory: start a fresh one on the imported file.
        ServerTracker? old = _strapServerTracker;
        _strapServerTracker = new ServerTracker(StrapDataFolder) { OnlineRegionLookup = _strapSettings.OnlineRegionLookup };
        old?.Dispose();

        _strapMods?.EnsureFolders();
        _strapFlagPacks = null;
        RefreshStrapFlagPackList();

        ReapplyStrapChrome();
        ApplyStrapDensity();
        UpdateStrapLegacyPerfButtons();
        RefreshStrapSidebar();
        _strapEngine?.RequestSync();
    }

    private void SetStrapBackupBusy(bool busy, string? text)
    {
        if (IsDisposed) return;

        btnStrapExportConfig.Enabled = !busy;
        btnStrapImportConfig.Enabled = !busy;
        if (text != null) SetStrapBackupStatus(text, StrapPalette.Muted);
    }

    private void SetStrapBackupStatus(string text, Color color)
    {
        if (IsDisposed) return;

        lblStrapBackupStatus.Text = text;
        lblStrapBackupStatus.ForeColor = color;
    }

    private void OpenStrapSafetyBackups()
    {
        string folder = Path.Combine(StrapDataFolder, StrapConfigBackup.SafetyFolderName);
        OpenStrapFolder(folder);
    }
}
