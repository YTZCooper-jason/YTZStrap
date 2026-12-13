using System.Diagnostics;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>Phase 7: the app modes a sidebar section is shown in.</summary>
[Flags]
public enum StrapAppModes
{
    Solo = 1,
    MultiAlt = 2,
    Both = Solo | MultiAlt
}

/// <summary>
/// Phase 7 (YTZStrap v7.0): Dual-Mode Experience.
///
/// - Solo Strap: a clean single-account launcher. The sidebar shows Home &amp; Launch, Engine &amp;
///   FastFlags, Mods &amp; Textures, Sessions &amp; Discord, Appearance &amp; Behavior and About. FastFlags
///   and Mods are locked to Single-Account Main, the Potato Stripper card is hidden and Auto-Mute
///   Background Alts is suspended.
/// - Multi-Alt Manager: every page and tool, exactly as before.
///
/// The mode lives in StrapData\strap_settings.json (StrapSettings.AppMode); --solo / --multialt
/// override it at startup. Switching never touches accounts, games or any other setting: the
/// saved FastFlag profile mode, Potato Stripper and Auto-Mute choices come back in Multi-Alt.
/// </summary>
public partial class Form1
{
    public const string AppModeSolo = "Solo";
    public const string AppModeMultiAlt = "MultiAlt";

    private const string HomeGlyph = "";
    private const string StrapProfileCardSubtitle = "Auto picks the right settings: Main for one game, Multi-Alt for 2 or more";
    private const string StrapSoloNoAccount = "Default Roblox client (no account)";
    private const string StrapSoloAppHome = "Roblox app (home screen)";

    private StrapSegmented segStrapAppMode = null!;
    private StrapCard cardStrapPotato = null!;
    private StrapCard cardStrapProfile = null!;

    private TabPage tabStrapSoloHome = null!;
    private ComboBox cmbStrapSoloAccount = null!;
    private ComboBox cmbStrapSoloGame = null!;
    private StrapPill pillStrapSoloAccount = null!;
    private StrapButton btnStrapSoloLaunch = null!;
    private Label lblStrapSoloNote = null!;
    private TextBox txtStrapSoloJoin = null!;
    private StrapPill pillStrapSoloJoin = null!;
    private StrapButton btnStrapSoloJoin = null!;
    private StrapPill pillStrapSoloSession = null!;
    private Label lblStrapSoloGameValue = null!;
    private Label lblStrapSoloRegion = null!;
    private Label lblStrapSoloServer = null!;
    private Label lblStrapSoloConnected = null!;
    private Label lblStrapSoloFlags = null!;
    private Label lblStrapSoloFps = null!;
    private Label lblStrapSoloMods = null!;
    private Label lblStrapSoloLock = null!;

    // Parallel to the combo items (index 0 = no account / app home).
    private readonly List<string> _strapSoloAliases = new();
    private readonly List<SavedGame?> _strapSoloGames = new();
    private bool _strapSoloFilling;
    private DateTime _strapSoloModsCheckedUtc = DateTime.MinValue;
    private string _strapSoloModsText = "--";

    private bool IsStrapSoloMode =>
        string.Equals(_strapSettings?.AppMode, AppModeSolo, StringComparison.OrdinalIgnoreCase);

    private bool IsStrapSectionShown(int index)
    {
        if (index < 0 || index >= _strapSections.Count) return false;
        return _strapSections[index].Modes.HasFlag(IsStrapSoloMode ? StrapAppModes.Solo : StrapAppModes.MultiAlt);
    }

    /// <summary>Home &amp; Launch in Solo Strap, Accounts &amp; Launcher in Multi-Alt Manager.</summary>
    private int StrapModeHomeSection
    {
        get
        {
            StrapAppModes mode = IsStrapSoloMode ? StrapAppModes.Solo : StrapAppModes.MultiAlt;
            for (int i = 0; i < _strapSections.Count; i++)
            {
                if (!_strapSections[i].Modes.HasFlag(mode) || _strapSections[i].PinBottom) continue;
                if (!IsStrapSoloMode || _strapSections[i].SoloOrder == 0) return i;
            }

            return 0;
        }
    }

    private bool IsYtzModeHidden(Control c) => IsStrapSoloMode && c == cardStrapPotato;

    // =====================================================================
    // Mode: resolve, switch, apply
    // =====================================================================

    /// <summary>
    /// --solo / --multialt win (and are saved). Otherwise the saved mode. On the first start with
    /// Phase 7 there is none: Solo Strap with 0 or 1 saved account, Multi-Alt Manager with more.
    /// </summary>
    private void ResolveStrapAppMode()
    {
        string? mode = StartupOptions.AppMode;

        if (mode == null)
        {
            if (string.Equals(_strapSettings.AppMode, AppModeSolo, StringComparison.OrdinalIgnoreCase)) mode = AppModeSolo;
            else if (string.Equals(_strapSettings.AppMode, AppModeMultiAlt, StringComparison.OrdinalIgnoreCase)) mode = AppModeMultiAlt;
            // v2.0: Solo Strap is the default on a fresh install; a saved mode (above) always wins,
            // so existing Multi-Alt users keep theirs.
            else mode = AppModeSolo;
        }

        if (_strapSettings.AppMode != mode)
        {
            _strapSettings.AppMode = mode;
            SaveStrapSettings();
        }
    }

    private void SegStrapAppMode_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || !_strapBuilt) return;
        SetStrapAppMode(segStrapAppMode.SelectedIndex == 0 ? AppModeSolo : AppModeMultiAlt);
    }

    /// <summary>Switches the mode live (no restart) and opens the mode's home page.</summary>
    private void SetStrapAppMode(string mode)
    {
        if (string.Equals(_strapSettings.AppMode, mode, StringComparison.OrdinalIgnoreCase))
        {
            ApplyStrapAppModeUi();
            return;
        }

        _strapSettings.AppMode = mode;
        SaveStrapSettings();

        ApplyStrapModeLocks();
        ApplyStrapAppModeUi();
        NavigateStrapSection(StrapModeHomeSection);
        RefreshStrapSidebar();

        lblStatus.Text = IsStrapSoloMode
            ? "Solo Strap: FastFlags and Mods locked to Single-Account Main. Your accounts and multi-alt settings are kept."
            : "Multi-Alt Manager: every multi-account tool is back, with your saved profile, Potato and Auto-Mute choices.";
    }

    /// <summary>
    /// The engine side of the mode: FastFlag profile, Potato Stripper and Auto-Mute. Solo locks;
    /// Multi-Alt restores the saved choices. Settings on disk are never changed here.
    /// </summary>
    private void ApplyStrapModeLocks()
    {
        bool solo = IsStrapSoloMode;

        // v1.9: every client a Solo launch starts is the protected Main client.
        RobloxLauncher.SoloMainLaunches = solo;

        if (_strapEngine != null)
        {
            _strapEngine.ProfileOverride = solo
                ? FlagProfileOverride.ForceMain
                : Enum.TryParse(_strapSettings.ProfileOverride, out FlagProfileOverride saved) ? saved : FlagProfileOverride.Auto;
        }

        if (_strapMods != null) _strapMods.PotatoEnabled = _strapSettings.PotatoStripperEnabled && !solo;
        if (_ytzMuter != null) _ytzMuter.Enabled = _strapSettings.AutoMuteBackgroundAlts && !solo;
    }

    /// <summary>The UI side of the mode: switcher, sidebar, Engine lock note, Mods page, Solo Home.</summary>
    private void ApplyStrapAppModeUi()
    {
        if (!_strapBuilt && segStrapAppMode == null) return;

        bool solo = IsStrapSoloMode;
        segStrapAppMode.SetSelectedSilently(solo ? 0 : 1);
        _strapTips?.SetToolTip(pillStrapMode, solo ? "Solo Strap: always Single-Account Main." : string.Empty);

        if (_strapEngine != null && segStrapProfileMode != null)
        {
            segStrapProfileMode.SetSelectedSilently((int)_strapEngine.ProfileOverride);
            segStrapProfileMode.Enabled = !solo;
            cardStrapProfile.Subtitle = solo
                ? "Solo Strap: always your best single-game settings (switch to Multi-Alt to change)"
                : StrapProfileCardSubtitle;
            cardStrapProfile.Invalidate();
        }

        // The Potato Stripper card is multi-alt only; the Mods Folder card takes its row.
        if (cardStrapPotato != null)
        {
            cardStrapPotato.Visible = !solo;
            _ytzArrangedFor.Remove(tabStrapMods);
            if (_ytzLayoutReady) ArrangeYtzPageFill(tabStrapMods);
        }

        LayoutStrapPinnedNav();
        SyncStrapNavFromTab();

        if (solo)
        {
            FillStrapSoloCombos();
            RefreshStrapSoloHome();
        }
    }

    // =====================================================================
    // Page: Home & Launch (Solo Strap)
    // =====================================================================

    private void BuildStrapSoloHomePage()
    {
        tabStrapSoloHome = NewStrapPage("tabStrapSoloHome", "Home & Launch");

        // ---- Launch ----
        StrapCard launch = NewStrapCard(tabStrapSoloHome, "Launch Roblox",
            "Your Main account, or the default Roblox client when no account is added",
            new Rectangle(S(16), S(12), S(952), S(220)));

        AddStrapLabel(launch, "Play as", 16, 62, 100, muted: true);
        cmbStrapSoloAccount = AddStrapCombo(launch, 120, 58, 380, StrapSoloNoAccount);
        pillStrapSoloAccount = new StrapPill { Location = new Point(S(516), S(60)), Height = S(22) };
        pillStrapSoloAccount.SetState("DEFAULT CLIENT", StrapPalette.Blue);
        launch.Controls.Add(pillStrapSoloAccount);
        StrapButton manage = AddStrapButton(launch, "Accounts ▾", 760, 54, 176, StrapButton.ButtonKind.Secondary); // v1.4: Quick Account Switcher

        AddStrapLabel(launch, "Game", 16, 100, 100, muted: true);
        cmbStrapSoloGame = AddStrapCombo(launch, 120, 96, 380, StrapSoloAppHome);
        StrapButton games = AddStrapButton(launch, "Saved Games", 760, 92, 176, StrapButton.ButtonKind.Secondary);

        btnStrapSoloLaunch = AddStrapButton(launch, "▶  Launch Roblox", 16, 136, 920, StrapButton.ButtonKind.Success);
        btnStrapSoloLaunch.Height = S(46);
        btnStrapSoloLaunch.Font = StrapFonts.AppTitle;

        lblStrapSoloNote = AddStrapLabel(launch, string.Empty, 16, 190, 920, muted: true, StrapFonts.Small);
        lblStrapSoloNote.Tag = "dynamic";
        BuildYtzSoloHopRow(launch); // v1.4: Hop to New Server, Join Smallest, Snipe Region.

        cmbStrapSoloAccount.SelectedIndexChanged += StrapSoloAccount_Changed;
        cmbStrapSoloAccount.DropDown += (_, _) => FillStrapSoloCombos();
        cmbStrapSoloGame.SelectedIndexChanged += StrapSoloGame_Changed;
        cmbStrapSoloGame.DropDown += (_, _) => FillStrapSoloCombos();
        btnStrapSoloLaunch.Click += BtnStrapSoloLaunch_Click;
        manage.Click += (_, _) => ShowYtzAccountMenu(manage); // v1.4: switch account, Fast Cookie Importer, Manage
        games.Click += (_, _) => NavigateStrapPage(0, 2);

        // Accounts or games added elsewhere show up whenever Home opens.
        tabMain.SelectedIndexChanged += (_, _) =>
        {
            if (tabMain.SelectedTab == tabStrapSoloHome && _strapEngine != null) FillStrapSoloCombos();
        };

        _strapTips?.SetToolTip(cmbStrapSoloAccount,
            "Pick your Main account (it becomes Main for the whole app), or the default Roblox client, which plays as whoever is signed in to the Roblox app or website.");
        _strapTips?.SetToolTip(manage, "Switch the Play-as account in one click, import cookies (Fast Cookie Importer), or manage accounts.");
        _strapTips?.SetToolTip(btnStrapSoloLaunch,
            "Applies the Single-Account Main FastFlags and Mods, then starts Roblox.");

        // ---- Quick-Join ----
        StrapCard join = NewStrapCard(tabStrapSoloHome, "Quick-Join VIP / Share Link",
            "Private server link, share link, PlaceId + JobId, or a game link",
            new Rectangle(S(16), S(244), S(952), S(170))); // Phase 9: taller for Pinned Experiences.

        txtStrapSoloJoin = new TextBox
        {
            Location = new Point(S(16), S(62)),
            Width = S(620),
            Font = StrapFonts.Body,
            PlaceholderText = "https://www.roblox.com/share?code=…  or  …privateServerLinkCode=…"
        };
        StyleStrapInput(txtStrapSoloJoin);
        join.Controls.Add(txtStrapSoloJoin);

        pillStrapSoloJoin = new StrapPill { Location = new Point(S(648), S(64)), Height = S(22) };
        pillStrapSoloJoin.SetState("EMPTY", StrapPalette.Muted);
        join.Controls.Add(pillStrapSoloJoin);

        btnStrapSoloJoin = AddStrapButton(join, "Join", 800, 58, 136);

        txtStrapSoloJoin.TextChanged += (_, _) => UpdateStrapSoloJoinPill();
        txtStrapSoloJoin.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            BtnStrapSoloJoin_Click(btnStrapSoloJoin, EventArgs.Empty);
        };
        btnStrapSoloJoin.Click += BtnStrapSoloJoin_Click;

        BuildYtzPinnedRow(join, 104); // Phase 9: Pinned Experiences chips + "+ Pin".

        // ---- Current session ----
        StrapCard session = NewStrapCard(tabStrapSoloHome, "Current Session & Server Region",
            "Local only: never sent anywhere",
            new Rectangle(S(16), S(426), S(470), S(236)));

        pillStrapSoloSession = new StrapPill { Location = new Point(S(16), S(60)), Height = S(22) };
        pillStrapSoloSession.SetState("NO SESSION", StrapPalette.Muted);
        session.Controls.Add(pillStrapSoloSession);

        string[] sessionKeys = { "Game", "Region", "Server", "Connected" };
        for (int i = 0; i < sessionKeys.Length; i++)
        {
            AddStrapLabel(session, sessionKeys[i], 16, 96 + i * 26, 96, muted: true);
        }

        lblStrapSoloGameValue = AddStrapLabel(session, "--", 116, 96, 338);
        lblStrapSoloRegion = AddStrapLabel(session, "--", 116, 122, 338);
        lblStrapSoloServer = AddStrapLabel(session, "--", 116, 148, 338);
        lblStrapSoloConnected = AddStrapLabel(session, "--", 116, 174, 338);
        foreach (Label l in new[] { lblStrapSoloGameValue, lblStrapSoloRegion, lblStrapSoloServer, lblStrapSoloConnected })
        {
            l.Tag = "dynamic";
        }

        BuildYtzSoloAfkToggle(session); // Phase 8: Anti-AFK quick toggle.

        // ---- Profile summary ----
        StrapCard profile = NewStrapCard(tabStrapSoloHome, "Active FastFlag & Mod Profile",
            "What the next launch applies",
            new Rectangle(S(498), S(426), S(470), S(236)));

        // v2.0: the last row is the Solo Game Boost switch and its live status (the app mode is
        // already shown by the sidebar switcher).
        string[] profileKeys = { "FastFlags", "FPS cap", "Mods", "Game Boost" };
        for (int i = 0; i < profileKeys.Length; i++)
        {
            AddStrapLabel(profile, profileKeys[i], 16, 62 + i * 26, 96, muted: true);
        }

        lblStrapSoloFlags = AddStrapLabel(profile, "--", 116, 62, 338);
        lblStrapSoloFps = AddStrapLabel(profile, "--", 116, 88, 338);
        lblStrapSoloMods = AddStrapLabel(profile, "--", 116, 114, 338);
        chkYtzSoloBoost = AddStrapCheck(profile, "On", 116, 140, 64);
        lblStrapSoloLock = AddStrapLabel(profile, "--", 186, 140, 268);
        foreach (Label l in new[] { lblStrapSoloFlags, lblStrapSoloFps, lblStrapSoloMods, lblStrapSoloLock })
        {
            l.Tag = "dynamic";
        }

        StrapButton toEngine = AddStrapButton(profile, "Engine & FastFlags", 16, 180, 214, StrapButton.ButtonKind.Secondary);
        StrapButton toMods = AddStrapButton(profile, "Mods & Textures", 240, 180, 214, StrapButton.ButtonKind.Secondary);
        toEngine.Click += (_, _) => NavigateStrapSection(_strapSections.FindIndex(s => s.Pages.Any(p => p.Page == tabStrapEngine)));
        toMods.Click += (_, _) => NavigateStrapSection(_strapSections.FindIndex(s => s.Pages.Any(p => p.Page == tabStrapMods)));
    }

    // =====================================================================
    // Solo Home: choices
    // =====================================================================

    private SavedAccount? StrapSoloAccount
    {
        get
        {
            int i = cmbStrapSoloAccount?.SelectedIndex ?? -1;
            if (i <= 0 || i >= _strapSoloAliases.Count) return null;
            string alias = _strapSoloAliases[i];
            return _accounts.FirstOrDefault(a => string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase));
        }
    }

    private SavedGame? StrapSoloGame
    {
        get
        {
            int i = cmbStrapSoloGame?.SelectedIndex ?? -1;
            return i > 0 && i < _strapSoloGames.Count ? _strapSoloGames[i] : null;
        }
    }

    /// <summary>
    /// Refills both combos from the saved accounts and games and selects the remembered choice:
    /// the chosen alias (or the default client), else the Main account, else the only account.
    /// </summary>
    private void FillStrapSoloCombos()
    {
        if (cmbStrapSoloAccount == null || _strapSoloFilling) return;

        _strapSoloFilling = true;
        try
        {
            // Accounts: Main first.
            var accounts = _accounts.OrderByDescending(a => a.IsMain).ThenBy(a => a.Alias, StringComparer.OrdinalIgnoreCase).ToList();
            _strapSoloAliases.Clear();
            _strapSoloAliases.Add(string.Empty);
            cmbStrapSoloAccount.BeginUpdate();
            cmbStrapSoloAccount.Items.Clear();
            cmbStrapSoloAccount.Items.Add(StrapSoloNoAccount);
            foreach (SavedAccount a in accounts)
            {
                _strapSoloAliases.Add(a.Alias);
                cmbStrapSoloAccount.Items.Add(YtzName(a.Alias) + (a.IsMain ? "   (Main)" : string.Empty));
            }
            cmbStrapSoloAccount.EndUpdate();

            string wanted;
            if (_strapSettings.SoloAccountChosen)
            {
                wanted = _strapSettings.SoloAccountAlias;
            }
            else
            {
                SavedAccount? main = _accounts.FirstOrDefault(a => a.IsMain) ?? (_accounts.Count == 1 ? _accounts[0] : null);
                wanted = main?.Alias ?? string.Empty;
            }

            int index = _strapSoloAliases.FindIndex(a => string.Equals(a, wanted, StringComparison.OrdinalIgnoreCase));
            cmbStrapSoloAccount.SelectedIndex = Math.Max(0, index);

            // Games: the app home first, then the saved games.
            _strapSoloGames.Clear();
            _strapSoloGames.Add(null);
            cmbStrapSoloGame.BeginUpdate();
            cmbStrapSoloGame.Items.Clear();
            cmbStrapSoloGame.Items.Add(StrapSoloAppHome);
            foreach (SavedGame g in _games.Where(g => g.PlaceId > 0))
            {
                _strapSoloGames.Add(g);
                cmbStrapSoloGame.Items.Add((string.IsNullOrWhiteSpace(g.Name) ? "Place " + g.PlaceId : g.Name) + "   (" + g.PlaceId + ")");
            }
            cmbStrapSoloGame.EndUpdate();

            int gameIndex = _strapSoloGames.FindIndex(g => g != null && g.PlaceId == _strapSettings.SoloPlaceId);
            cmbStrapSoloGame.SelectedIndex = _strapSettings.SoloPlaceId > 0 && gameIndex > 0 ? gameIndex : 0;
        }
        finally
        {
            _strapSoloFilling = false;
        }

        UpdateStrapSoloAccountUi();
    }

    private void StrapSoloAccount_Changed(object? sender, EventArgs e)
    {
        if (_strapSoloFilling) return;

        SavedAccount? account = StrapSoloAccount;
        _strapSettings.SoloAccountChosen = true;
        _strapSettings.SoloAccountAlias = account?.Alias ?? string.Empty;
        SaveStrapSettings();

        // Picking an account makes it the Main account (one Main at a time, as Set Main does).
        if (account != null && !account.IsMain)
        {
            foreach (SavedAccount a in _accounts) a.IsMain = false;
            account.IsMain = true;

            if (SaveAccountsToDisk())
            {
                RefreshList(account.Alias);
                lblStatus.Text = $"'{account.Alias}' is now your Main Account.";
            }

            FillStrapSoloCombos();
            return;
        }

        UpdateStrapSoloAccountUi();
    }

    private void StrapSoloGame_Changed(object? sender, EventArgs e)
    {
        if (_strapSoloFilling) return;

        _strapSettings.SoloPlaceId = StrapSoloGame?.PlaceId ?? 0;
        SaveStrapSettings();
        UpdateStrapSoloAccountUi();
        UpdateStrapSoloJoinPill();
    }

    private void UpdateStrapSoloAccountUi()
    {
        if (pillStrapSoloAccount == null) return;

        SavedAccount? account = StrapSoloAccount;
        SavedGame? game = StrapSoloGame;

        if (account == null)
        {
            pillStrapSoloAccount.SetState("DEFAULT CLIENT", StrapPalette.Blue);
            lblStrapSoloNote.Text = game == null
                ? "Opens the Roblox app signed in as whoever uses it, with your Main FastFlags and Mods (like Bloxstrap)."
                : "Opens " + DescribeStrapSoloGame(game) + " on Roblox.com: click Play there (it goes through " + AppBrand.Name + " when \"Handle Play on Roblox.com\" is on).";
        }
        else
        {
            bool cookie = !string.IsNullOrEmpty(account.EncryptedCookie);
            pillStrapSoloAccount.SetState(cookie ? "MAIN ACCOUNT" : "NO COOKIE", cookie ? StrapPalette.Emerald : StrapPalette.Amber);
            lblStrapSoloNote.Text = game == null
                ? "Pick a game to join as " + YtzName(account.Alias) + ". With the app home selected, the Roblox app opens signed in as whoever uses it."
                : "Joins " + DescribeStrapSoloGame(game) + " as " + YtzName(account.Alias) + " through the bootstrapper.";
        }
    }

    private static string DescribeStrapSoloGame(SavedGame game) =>
        string.IsNullOrWhiteSpace(game.Name) ? "place " + game.PlaceId : game.Name;

    // =====================================================================
    // Solo Home: launch
    // =====================================================================

    private bool StrapSoloBusy => _launchRunning || _groupActionRunning || _killing || IsDisposed;

    private async void BtnStrapSoloLaunch_Click(object? sender, EventArgs e)
    {
        if (StrapSoloBusy) return;

        SavedAccount? account = StrapSoloAccount;
        SavedGame? game = StrapSoloGame;

        if (account != null && game != null)
        {
            if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
            {
                lblStatus.Text = $"'{account.Alias}' is quarantined ({FarmAutomationManager.QuarantinedReasonText}).";
                return;
            }

            await LaunchSingleWithUiAsync(account, StrapSoloTargetFor(game));
            RefreshStrapSoloHome();
            return;
        }

        if (game != null)
        {
            OpenStrapUrl("https://www.roblox.com/games/" + game.PlaceId.ToString(CultureInfo.InvariantCulture));
            lblStatus.Text = "Opened " + DescribeStrapSoloGame(game) + " on Roblox.com: click Play there.";
            return;
        }

        StartStrapDefaultClient();
    }

    /// <summary>A saved game's private server or JobId when it has one, otherwise its public server.</summary>
    private static LaunchTarget StrapSoloTargetFor(SavedGame game)
    {
        if (!string.IsNullOrWhiteSpace(game.PrivateLink) &&
            QuickJoinParser.Parse(game.PrivateLink, game.PlaceId).ToTarget() is LaunchTarget privateTarget)
        {
            return privateTarget;
        }

        if (!string.IsNullOrWhiteSpace(game.JobId))
        {
            return LaunchTarget.ForJob(game.PlaceId, game.JobId.Trim());
        }

        return LaunchTarget.Public(game.PlaceId);
    }

    /// <summary>
    /// Bloxstrap-style default client: the pre-launch hooks write the Main FastFlags and Mods,
    /// then RobloxPlayerBeta starts the Roblox app (--app). Falls back to the registered
    /// roblox-player: handler when the player is not found.
    /// </summary>
    private async void StartStrapDefaultClient()
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            lblStatus.Text = LiveClientGuard.LaunchBlockedNote; // v1.8
            return;
        }

        try
        {
            // v2.9 Launch Method: the Standard Roblox Launch opens the Roblox app through Roblox's own
            // launcher; the RobloxPlayerBeta Launch starts Roblox's own client as installed.
            if (LaunchMethods.IsStandard(RobloxLauncher.Method))
            {
                InputCoordinator.NotifyClientLaunching(10);
                bool opened = BootstrapLauncher.OpenWithRobloxLauncher("roblox-player:1+launchmode:app", out string launcherNote);
                if (opened) RobloxLauncher.NoteLaunch(LaunchMethods.Standard, null);
                else LaunchMonitor.FailWithoutAttempt(LaunchMethods.Standard, "Roblox's launcher could not be started"); // v3.0
                lblStatus.Text = opened
                    ? "Started Roblox through Roblox's own launcher (Standard Roblox Launch: " + launcherNote + ")."
                    : "Roblox could not be started: " + launcherNote;
                return;
            }

            bool standard = RobloxLauncher.StandardLaunch;

            // v1.9: the isolated YTZStrap client, cloned / refreshed on a worker first.
            lblStatus.Text = standard ? "Starting Roblox's own client (RobloxPlayerBeta Launch)…" : "Preparing the YTZStrap client…";
            string? player = standard
                ? await Task.Run(RobloxLauncher.FindVanillaRobloxPlayerBetaPath)
                : (await Task.Run(IsolatedClientManager.EnsureSynced)).PlayerPath;
            if (IsDisposed) return;

            RobloxLauncher.SetPlaceContext(0); // Main context: the Main FastFlags and no place pack.
            InputCoordinator.NotifyClientLaunching(10);

            if (player != null)
            {
                using Process? started = Process.Start(new ProcessStartInfo
                {
                    FileName = player,
                    Arguments = "--app",
                    WorkingDirectory = Path.GetDirectoryName(player) ?? string.Empty,
                    UseShellExecute = false
                });

                // v1.9: a cookie-less Solo launch is the protected Main client too.
                if (started != null && IsStrapSoloMode) ProcessTuner.ProtectMainPid(started.Id, "Solo default client");
                RobloxLauncher.NoteLaunch(standard ? LaunchMethods.PlayerBeta : LaunchMethods.Enhanced, started?.Id);

                lblStatus.Text = standard
                    ? "Started RobloxPlayerBeta.exe (RobloxPlayerBeta Launch: no " + AppBrand.Name + " FastFlags or mods)."
                    : "Started the Roblox app with the Single-Account Main FastFlags and Mods.";
                return;
            }

            if (BootstrapLauncher.ForwardToRoblox("roblox-player:1+launchmode:app", out string note))
            {
                LaunchMonitor.Started(RobloxLauncher.Method, null); // v3.0: handed to Roblox's handler
                lblStatus.Text = "Started Roblox: " + note + ".";
                return;
            }

            MessageBox.Show(note, AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not start Roblox.";
            LaunchMonitor.FailWithoutAttempt(RobloxLauncher.Method, "Could not start Roblox: " + ex.GetType().Name); // v3.0
            MessageBox.Show("Could not start Roblox: " + ex.Message, AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // =====================================================================
    // Solo Home: Quick-Join
    // =====================================================================

    private long StrapSoloFallbackPlaceId => StrapSoloGame?.PlaceId ?? 0;

    private void UpdateStrapSoloJoinPill()
    {
        if (pillStrapSoloJoin == null) return;

        if (YtzShowPlayerPill(txtStrapSoloJoin, pillStrapSoloJoin)) return; // v1.9: @username

        QuickJoinInput parsed = QuickJoinParser.Parse(txtStrapSoloJoin.Text, StrapSoloFallbackPlaceId);
        (string text, Color color) = parsed.Kind switch
        {
            QuickJoinKind.ShareLink => ("SHARE LINK", StrapPalette.Blue),
            QuickJoinKind.PrivateServer => ("VIP SERVER", StrapPalette.Emerald),
            QuickJoinKind.JobId => ("JOBID", StrapPalette.Emerald),
            QuickJoinKind.PublicPlace => ("PUBLIC", StrapPalette.Amber),
            QuickJoinKind.Invalid => ("NOT RECOGNISED", StrapPalette.Coral),
            _ => ("EMPTY", StrapPalette.Muted)
        };

        pillStrapSoloJoin.SetState(text, color);
        _strapTips?.SetToolTip(pillStrapSoloJoin, parsed.Message);
    }

    private async void BtnStrapSoloJoin_Click(object? sender, EventArgs e)
    {
        if (StrapSoloBusy) return;

        SavedAccount? account = StrapSoloAccount;

        if (account != null)
        {
            if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
            {
                lblStatus.Text = $"Quick-Join: '{account.Alias}' is quarantined ({FarmAutomationManager.QuarantinedReasonText}).";
                return;
            }

            LaunchTarget? target = await ResolveYtzQuickJoinAsync(account, txtStrapSoloJoin, pillStrapSoloJoin, StrapSoloFallbackPlaceId);
            if (target == null || StrapSoloBusy) return;

            await LaunchSingleWithUiAsync(account, target);
            RefreshStrapSoloHome();
            return;
        }

        // v1.9: Join a player without an account: the player's server when Roblox shares it,
        // otherwise their profile (where Join is one click).
        if (PlayerJoiner.ParsePlayerReference(txtStrapSoloJoin.Text, requirePrefix: true) != null)
        {
            await JoinYtzPlayerWithoutAccountAsync(txtStrapSoloJoin, pillStrapSoloJoin);
            return;
        }

        // No account: hand the server to Roblox.com in the browser, where Play joins it.
        QuickJoinInput parsed = QuickJoinParser.Parse(txtStrapSoloJoin.Text, StrapSoloFallbackPlaceId);
        string? url = parsed.Kind switch
        {
            QuickJoinKind.ShareLink => txtStrapSoloJoin.Text.Trim(),
            QuickJoinKind.PrivateServer when parsed.PlaceId > 0 =>
                "https://www.roblox.com/games/" + parsed.PlaceId.ToString(CultureInfo.InvariantCulture) +
                "?privateServerLinkCode=" + Uri.EscapeDataString(parsed.LinkCode ?? string.Empty),
            QuickJoinKind.JobId when parsed.PlaceId > 0 =>
                "https://www.roblox.com/games/start?placeId=" + parsed.PlaceId.ToString(CultureInfo.InvariantCulture) +
                "&gameInstanceId=" + Uri.EscapeDataString(parsed.JobId ?? string.Empty),
            QuickJoinKind.PublicPlace when parsed.PlaceId > 0 =>
                "https://www.roblox.com/games/" + parsed.PlaceId.ToString(CultureInfo.InvariantCulture),
            _ => null
        };

        if (url == null)
        {
            MessageBox.Show(parsed.Message, "Quick-Join", MessageBoxButtons.OK, MessageBoxIcon.Information);
            txtStrapSoloJoin.Focus();
            return;
        }

        if (parsed.Kind == QuickJoinKind.ShareLink && !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url.TrimStart('/');
        }

        OpenStrapUrl(url);
        lblStatus.Text = "Quick-Join: opened on Roblox.com in your browser (signed in there). Click Play / Join if it asks.";
    }

    // =====================================================================
    // Solo Home: live status
    // =====================================================================

    private void RefreshStrapSoloHome()
    {
        if (tabStrapSoloHome == null || lblStrapSoloGameValue == null) return;

        bool busy = StrapSoloBusy;
        btnStrapSoloLaunch.Enabled = !busy;
        btnStrapSoloJoin.Enabled = !busy;

        // ---- Session ----
        ServerSession? session = PickStrapPrimarySession() ?? _strapServerTracker?.Sessions.FirstOrDefault();
        if (session == null)
        {
            pillStrapSoloSession.SetState("NO SESSION", StrapPalette.Muted);
            lblStrapSoloGameValue.Text = "Not in a game";
            lblStrapSoloRegion.Text = "--";
            lblStrapSoloServer.Text = "--";
            lblStrapSoloConnected.Text = "--";
        }
        else
        {
            pillStrapSoloSession.SetState(session.InGame ? "IN GAME" : "CONNECTING", session.InGame ? StrapPalette.Emerald : StrapPalette.Amber);
            lblStrapSoloGameValue.Text = session.CurrentGameName;
            lblStrapSoloRegion.Text = IsStrapRegionKnown(session.ServerRegion)
                ? session.ServerRegion + (session.RegionGroup.Length > 0 ? "  ·  " + session.RegionGroup : string.Empty)
                : session.ServerRegion;
            lblStrapSoloRegion.Text += YtzLivePingSuffix(session); // v2.0: live ping
            lblStrapSoloServer.Text = session.ServerIp.Length > 0 ? YtzSecret(session.ServerIp) : "--";
            lblStrapSoloConnected.Text = session.ConnectedAt.ToString("HH:mm:ss") + "  (" +
                                         ProcessHelper.FormatUptime(DateTime.Now - session.ConnectedAt) + ")" +
                                         YtzServerAgeSuffix(session); // v2.0: server age
        }

        // ---- Profile ----
        FlagWatchdogEngine? engine = _strapEngine;
        if (engine != null)
        {
            FlagProfileKind kind = engine.ResolveActiveProfile(1);
            string name = kind == FlagProfileKind.SingleAccountMain ? "Single-Account Main" : "Multi-Alt Potato";
            lblStrapSoloFlags.Text = name + (engine.LastFlagCount > 0 ? "  ·  " + engine.LastFlagCount + " flags" : string.Empty) +
                                     (engine.Enabled ? "  ·  watchdog on" : string.Empty);
            lblStrapSoloFps.Text = engine.GetProfile(kind).FpsCap + " FPS";
        }

        if (_strapMods != null && DateTime.UtcNow - _strapSoloModsCheckedUtc > TimeSpan.FromSeconds(5) && !_strapModsBusy)
        {
            // v1.9: the status walks the Mods folder and hashes files; off the UI thread so the
            // cursor never hitches while Solo Home refreshes.
            _strapSoloModsCheckedUtc = DateTime.UtcNow;
            AssetModManager mods = _strapMods;
            Task.Run(() =>
            {
                try
                {
                    ModStatus status = mods.GetStatus();
                    return (mods.ModsEnabled ? "On" : "Off") + "  ·  " + status.ModFileCount +
                           " mod file(s)  ·  applied: " + status.AppliedProfile;
                }
                catch (Exception ex)
                {
                    return "Status unavailable (" + ex.Message + ")";
                }
            }).ContinueWith(task =>
            {
                if (IsDisposed || !task.IsCompletedSuccessfully) return;
                _strapSoloModsText = task.Result;
                lblStrapSoloMods.Text = _strapSoloModsText;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        lblStrapSoloMods.Text = _strapSoloModsText;
        RefreshYtzSoloBoostRow(); // v2.0
    }
}
