// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v1.9: the isolated YTZStrap client (one-time stock clean-up, background sync, Client Health
/// button), Per-Game Profiles (the launch hook and the editor) and Join Friend / Player.
/// </summary>
public partial class Form1
{
    private StrapButton btnYtzCleanStock = null!;
    private GameProfileManager? _ytzGameProfiles;
    private bool _ytzCleanStockRunning;

    // =====================================================================
    // Start-up
    // =====================================================================

    /// <summary>Called first thing in StartYtzPhase9, so the profile hook runs before the Skybox and UI-theme hooks.</summary>
    private void StartYtzGameProfiles(string dataFolder)
    {
        ProcessTuner.ProtectedMainStateFolder = dataFolder;
        RobloxLauncher.SoloMainLaunches = IsStrapSoloMode;

        _ytzGameProfiles = new GameProfileManager(dataFolder);
        InputCoordinator.ClientLaunching += ApplyYtzGameProfileForLaunch;

        Shown += (_, _) => BeginInvoke(new Action(() => _ = StartYtzIsolatedClientAsync(dataFolder)));
    }

    /// <summary>
    /// After the window shows: the one-time stock clean-up offer (v1.8 modded the stock folder),
    /// then the isolated client is cloned / refreshed in the background so the first launch is quick.
    /// Read only for Roblox under --no-background-tune / --layout-audit (no prompt, no clean-up).
    /// </summary>
    private async Task StartYtzIsolatedClientAsync(string dataFolder)
    {
        if (IsDisposed) return;

        if (!LiveClientGuard.BackgroundTuneDisabled && StartupOptions.LayoutAuditFolder == null &&
            IsolatedClientManager.StockCleanupPending(dataFolder))
        {
            List<string> leftovers = await Task.Run(() => IsolatedClientManager.DetectStockLeftovers(dataFolder));
            if (IsDisposed) return;

            if (leftovers.Count == 0)
            {
                IsolatedClientManager.MarkStockCleanup(dataFolder, "Done", "nothing to clean");
            }
            else
            {
                await CleanYtzStockRobloxAsync(ask: true, leftovers);
            }
        }

        if (LiveClientGuard.BackgroundTuneDisabled || IsDisposed) return;

        IsolatedSyncResult sync = await Task.Run(IsolatedClientManager.EnsureSynced);
        if (IsDisposed) return;
        if (!sync.Success) lblStatus.Text = sync.Note;
        RefreshYtzHealth(force: true);
    }

    /// <summary>
    /// Restores the stock Roblox folder to vanilla from the verified ModsBackup copies (files an
    /// older YTZStrap changed there), then rebuilds the isolated copy from the clean stock files.
    /// </summary>
    private async Task CleanYtzStockRobloxAsync(bool ask, List<string>? leftovers = null)
    {
        if (_ytzCleanStockRunning || IsDisposed) return;

        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            lblYtzHealthStatus.Text = "Stock clean-up skipped: " + LiveClientGuard.SkippedNote + ".";
            return;
        }

        string dataFolder = StrapDataFolder;
        leftovers ??= await Task.Run(() => IsolatedClientManager.DetectStockLeftovers(dataFolder));
        if (IsDisposed) return;

        if (leftovers.Count == 0)
        {
            IsolatedClientManager.MarkStockCleanup(dataFolder, "Done", "nothing to clean");
            lblYtzHealthStatus.Text = "Stock Roblox is already vanilla: YTZStrap mods only its own client copy.";
            lblYtzHealthStatus.ForeColor = StrapPalette.Emerald;
            return;
        }

        if (ask)
        {
            DialogResult answer = MessageBox.Show(this,
                "YTZStrap v1.9 mods only its own isolated client (%LocalAppData%\\YTZStrap\\Client), so the stock Roblox " +
                "launcher, the website Play button and Roblox's own updates always see vanilla files.\n\n" +
                "An older YTZStrap version changed the stock Roblox folder: " + string.Join(", ", leftovers) + ".\n\n" +
                "Restore those files from their SHA-256-verified backups now?\n" +
                "(Your FastFlags, Mods, skybox and theme stay on in the YTZStrap client.)",
                AppBrand.Name + " v1.9: clean stock Roblox", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (answer != DialogResult.Yes)
            {
                IsolatedClientManager.MarkStockCleanup(dataFolder, "Declined", "kept for now (Client Health > Clean Stock Roblox)");
                lblStatus.Text = "Stock Roblox left as it is: Client Health > Clean Stock Roblox restores it any time.";
                return;
            }
        }

        if (IsolatedClientManager.StockClientRunning())
        {
            lblYtzHealthStatus.Text = "Close the Roblox client started by Roblox's own launcher first: its files are in use.";
            lblYtzHealthStatus.ForeColor = StrapPalette.Amber;
            return;
        }

        _ytzCleanStockRunning = true;
        btnYtzCleanStock.Enabled = false;
        lblYtzHealthStatus.Text = "Restoring stock Roblox from the verified backups…";
        lblYtzHealthStatus.ForeColor = StrapPalette.Muted;

        try
        {
            StockCleanupResult result = await Task.Run(() => IsolatedClientManager.RestoreStockToVanilla(dataFolder));
            bool ok = result.Success;
            string note = result.Note;
            if (IsDisposed) return;

            lblYtzHealthStatus.Text = note;
            lblYtzHealthStatus.ForeColor = ok ? StrapPalette.Emerald : StrapPalette.Amber;
            lblStatus.Text = ok ? "Stock Roblox restored to vanilla; YTZStrap now mods only its own client." : note;
            RefreshYtzHealth(force: true);
        }
        catch (Exception ex)
        {
            lblYtzHealthStatus.Text = "Stock clean-up failed: " + ex.Message;
            lblYtzHealthStatus.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _ytzCleanStockRunning = false;
            if (!IsDisposed) btnYtzCleanStock.Enabled = true;
        }
    }

    // =====================================================================
    // Per-Game Profiles
    // =====================================================================

    /// <summary>
    /// ClientLaunching (runs before the Skybox and UI-theme hooks): the profile of the launching
    /// game picks the sky and the theme color; any other game gets the saved choices back. The Flag
    /// Pack is a per-place binding the engine resolves itself.
    /// </summary>
    private void ApplyYtzGameProfileForLaunch()
    {
        GameProfile? profile = _ytzGameProfiles?.Find(RobloxLauncher.CurrentLaunch?.PlaceId ?? 0);

        if (_ytzSky != null)
        {
            string preset = profile != null && profile.Skybox.Length > 0 && _ytzSky.Exists(profile.Skybox)
                ? profile.Skybox
                : _strapSettings.SelectedSkybox;
            if (!string.Equals(_ytzSky.SelectedPreset, preset, StringComparison.OrdinalIgnoreCase)) _ytzSky.SelectedPreset = preset;
        }

        _ytzClientTheme?.SetDesign(profile?.ThemeColor ?? StrapPalette.Accent);
    }

    private void ShowYtzGameProfiles()
    {
        if (_ytzGameProfiles == null) return;

        IEnumerable<string> packs = new FlagPackManager(StrapDataFolder).List();
        IEnumerable<string> skies = _ytzSky?.ListPresets() ?? Array.Empty<string>();
        IEnumerable<(string, long)> games = _games.Select(g => (g.Name, g.PlaceId));

        using var dialog = new GameProfilesDialog(_ytzGameProfiles, packs, skies, games, (profile, placeId) =>
        {
            if (_strapEngine == null) return;
            string key = placeId.ToString(CultureInfo.InvariantCulture);
            var existing = _strapEngine.GetPackBindings()
                .FirstOrDefault(b => b.Scope == FlagWatchdogEngine.FlagPackBinding.PlaceScope && b.Key == key);

            if (profile != null && profile.FlagPack.Length > 0)
            {
                if (!_strapEngine.SetPackBinding(FlagWatchdogEngine.FlagPackBinding.PlaceScope, key, profile.FlagPack, out string error))
                {
                    lblStatus.Text = "Game profile saved, but the Flag Pack could not be bound: " + error;
                }
            }
            else if (existing != null)
            {
                _strapEngine.RemovePackBinding(existing);
            }

            RefreshYtzBindings();
        });

        dialog.ShowDialog(this);
    }

    // =====================================================================
    // Join Friend / Player
    // =====================================================================

    /// <summary>"@username" in a Quick-Join box: the pill says PLAYER. Returns true when it handled the pill.</summary>
    private bool YtzShowPlayerPill(TextBox box, StrapPill pill)
    {
        string? reference = PlayerJoiner.ParsePlayerReference(box.Text, requirePrefix: true);
        if (reference == null) return false;

        pill.SetState("PLAYER", StrapPalette.Blue);
        _strapTips?.SetToolTip(pill, "Joins " + reference + "'s server (Roblox Users + Presence APIs), or Roblox's follow join.");
        return true;
    }

    /// <summary>Resolves "@username" into the player's server with cookieAccount's cookie, or null (the reason is shown).</summary>
    private async Task<LaunchTarget?> ResolveYtzPlayerJoinAsync(SavedAccount cookieAccount, string reference, StrapPill pill)
    {
        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return null;
        }

        string? cookie;
        try
        {
            cookie = StorageManager.DecryptToken(cookieAccount.EncryptedCookie);
        }
        catch
        {
            cookie = null;
        }

        pill.SetState("FINDING", StrapPalette.Blue);
        lblStatus.Text = "Join Player: looking up " + reference + "…";

        try
        {
            PlayerJoinPlan plan = await PlayerJoiner.ResolveAsync(reference, string.IsNullOrEmpty(cookie) ? null : cookie, _launchCts.Token);
            if (IsDisposed) return null;

            lblStatus.Text = plan.Note;
            if (plan.Target == null)
            {
                pill.SetState("NOT IN GAME", StrapPalette.Amber);
                MessageBox.Show(this, plan.Note, "Join Friend / Player", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }

            pill.SetState(plan.Presence?.JobId is { Length: > 0 } ? "SERVER FOUND" : "FOLLOW", StrapPalette.Emerald);
            _strapTips?.SetToolTip(pill, plan.Note);
            return plan.Target;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_launchCts.IsCancellationRequested)
        {
            pill.SetState("NOT FOUND", StrapPalette.Coral);
            string message = ex is InvalidOperationException or HttpRequestException or InvalidCookieException
                ? ex.Message
                : RobloxLauncher.DescribeLaunchError(ex, out _);
            lblStatus.Text = "Join Player: " + message;
            MessageBox.Show(this, message, "Join Friend / Player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
    }

    /// <summary>No account selected: the player's exact server in the browser when Roblox shares it, otherwise their profile.</summary>
    private async Task JoinYtzPlayerWithoutAccountAsync(TextBox box, StrapPill pill)
    {
        string? reference = PlayerJoiner.ParsePlayerReference(box.Text, requirePrefix: true);
        if (reference == null) return;

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return;
        }

        pill.SetState("FINDING", StrapPalette.Blue);
        try
        {
            PlayerJoinPlan plan = await PlayerJoiner.ResolveAsync(reference, null, _launchCts.Token);
            if (IsDisposed) return;

            if (plan.Presence is { InGame: true, PlaceId: > 0 } presence && !string.IsNullOrWhiteSpace(presence.JobId))
            {
                OpenStrapUrl("https://www.roblox.com/games/start?placeId=" + presence.PlaceId.ToString(CultureInfo.InvariantCulture) +
                             "&gameInstanceId=" + Uri.EscapeDataString(presence.JobId!.Trim()));
                pill.SetState("SERVER FOUND", StrapPalette.Emerald);
                lblStatus.Text = plan.Note + " Opened on Roblox.com: it launches the YTZStrap client.";
                return;
            }

            OpenStrapUrl(PlayerJoiner.ProfileUrl(plan.User.UserId));
            pill.SetState(plan.Presence?.InGame == true ? "PROFILE" : "NOT IN GAME", StrapPalette.Amber);
            lblStatus.Text = plan.Note + " Opened their profile.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_launchCts.IsCancellationRequested)
        {
            pill.SetState("NOT FOUND", StrapPalette.Coral);
            lblStatus.Text = "Join Player: " + ex.Message;
        }
    }

    /// <summary>Accounts ▾ > Join Friend / Player…: asks for a username, then joins with the Solo account.</summary>
    private void PromptYtzJoinPlayer()
    {
        string? name = StrapTextPrompt.Ask(this, "Join Friend / Player",
            "Roblox username, UserId or profile link:", string.Empty,
            text => PlayerJoiner.ParsePlayerReference(text, requirePrefix: false) == null
                ? "Enter a Roblox username (3-20 letters, digits or _), a UserId or a roblox.com/users/... link."
                : null);
        if (name == null) return;

        string reference = PlayerJoiner.ParsePlayerReference(name, requirePrefix: false)!;
        txtStrapSoloJoin.Text = (long.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out _) ? "user:" : "@") + reference;
        BtnStrapSoloJoin_Click(btnStrapSoloJoin, EventArgs.Empty);
    }
}
