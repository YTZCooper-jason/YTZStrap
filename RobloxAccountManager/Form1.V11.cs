namespace RobloxAccountManager;

/// <summary>
/// v1.1: beginner-friendly settings across the whole app. Nothing here changes what a setting
/// does; it changes how it reads:
/// - Plain-English names and one-line helper text for settings (strap pages before the layout
///   snapshot, so the layout pass places them; classic pages after Form1_Load, which sets some
///   of their captions itself).
/// - [Recommended] / [Beginner Safe] / [Advanced] tags on check boxes and card titles.
/// - 1-click Beginner Presets: a strip at the top of Settings and a menu on Solo Home.
/// A helper line is only added where it fits under its setting without touching anything, so
/// the zero-overlap, zero-scrollbar layout is kept.
/// </summary>
public partial class Form1
{
    private StrapCard? pnlYtzPresets;
    private Label? lblYtzPresetNote;
    private StrapButton? btnYtzSoloPresets;

    private enum YtzPreset
    {
        BalancedSafe,
        MaxFps,
        AfkFarm
    }

    // =====================================================================
    // Build (BuildStrapShell, before the layout snapshot)
    // =====================================================================

    private void BuildYtzV11()
    {
        ApplyYtzPlainEnglishStrap();
        BuildYtzPresetStrip();
        BuildYtzSoloPresetButton();
        Shown += (_, _) =>
        {
            ApplyYtzPlainEnglishClassic();
            StartYtzLayoutAuditIfRequested(); // v1.1: --layout-audit=<folder>
        };
    }

    /// <summary>Strap pages: names, helper lines and tags.</summary>
    private void ApplyYtzPlainEnglishStrap()
    {
        // ---- Sidebar sections: plain-English subtitles under the page title ----
        foreach (StrapSection section in _strapSections)
        {
            section.Subtitle = section.Title switch
            {
                "Accounts & Launcher" => "Start Roblox with your accounts, and manage accounts, games and servers",
                "Engine & FastFlags" => "Roblox performance settings (FastFlags) that YTZStrap keeps in place for you",
                "Performance" => "Give your main game more CPU, and make alt accounts use less",
                "Automation" => "Rejoin after disconnects, restart frozen games and stop idle kicks",
                "Appearance" => "Colors, Roblox's in-game color, window names and how the app behaves",
                "Mods, Sky & Audio" => "Your own Roblox files, skyboxes, sounds, loading screen and safe restores", // v1.4
                "Sessions & Discord" => "Where you are playing, Discord status and alerts",
                "Home & Launch" => "Pick an account and a game, then press Launch",
                "Presets" => "1-click setups: low latency, potato alts, maximum graphics, AFK grind and more", // v2.0
                "Windows Optimization" => "Tune Windows itself for lower latency and smoother frames: backed up and restorable in one click", // v2.1
                "Health Dashboard" => "A live 0-100 health score for Windows, Roblox, the network and YTZStrap, plus safe one-click repairs", // v2.3 / v2.4
                _ => section.Subtitle
            };
        }

        // ---- Card titles, subtitles and tags ----
        foreach (StrapCard card in YtzAllCards())
        {
            (string Title, string Subtitle, StrapBadge Badge)? text = card.Title switch
            {
                "Active Profile" => ("Active Profile", "Auto picks the right settings: Main for one game, Multi-Alt for 2 or more", StrapBadge.None),
                "FastFlag Editor" => ("FastFlag Editor", "For experts: edit the raw settings. Broken settings are blocked before they reach Roblox", StrapBadge.Advanced),
                "Render & FPS Quick-Tuner" => ("Render & FPS Quick-Tuner", "Pick graphics and FPS options with buttons instead of code", StrapBadge.None),
                "Per-Group / Per-Place Flag Packs" => ("Per-Game Setting Packs", "Extra settings that only load for one game or account group", StrapBadge.Advanced),
                "Roblox Client Health & Version" => ("Roblox Health Check", "Checks that your settings and mods survived the last Roblox update", StrapBadge.None),
                "Custom Skybox" => ("Custom Skybox", "Change the sky in every game. One click restores Roblox's own sky", StrapBadge.BeginnerSafe),
                "Cursor Mod Slots" => ("Cursor Swaps", "Swap the mouse cursor. Sounds are on the Sound Studio page. Originals are kept safe", StrapBadge.BeginnerSafe),
                "Sound Pack Studio" => ("Sound Pack Studio", "Swap footsteps, jump, splash, UI click and more. Originals are kept safe", StrapBadge.BeginnerSafe),
                "Roblox Loading Screen" => ("Roblox Loading Screen", "The picture behind Roblox's loading screen. One click restores the original", StrapBadge.BeginnerSafe),
                "Mods Folder" => ("Mods Folder", "Your own Roblox files (fonts, sounds, textures), copied in before every launch", StrapBadge.None),
                "Multi-Alt Potato Texture Stripper" => ("Potato Textures for Alts", "Plain textures for alt accounts: much less memory and less lag", StrapBadge.None),
                "Vanilla Backup & Restore" => ("Auto-Backup & Restore", "Roblox's original files are backed up automatically before anything is changed", StrapBadge.Recommended),
                "Process Priority" => ("CPU Priority", string.Empty, StrapBadge.None),
                "CPU Affinity & RAM" => ("CPU Cores & Memory", string.Empty, StrapBadge.Advanced),
                "Window Grid & Audio" => ("Window Tiling & Sound", "Arrange Roblox windows in a grid and mute background alts", StrapBadge.Recommended),
                "Auto-Rejoin" => ("Auto-Rejoin", "Puts you back in the game when Roblox disconnects", StrapBadge.None),
                "Client Watchdog" => ("Frozen Game Watchdog", "Spots frozen or silently disconnected games and restarts them", StrapBadge.None),
                "Macro & Anti-AFK" => ("Anti-AFK", "Presses a key now and then so Roblox doesn't kick you for being idle", StrapBadge.None),
                "Recent Watchdog & Session Events" => ("Recent Events", "Games started, disconnects and automatic recoveries (latest 200)", StrapBadge.None),
                "Scheduled Memory-Leak Refresh (Auto-Cycle)" => ("Scheduled Alt Refresh", "Restarts farm alts one at a time so they don't slow down over hours", StrapBadge.Advanced),
                "Discord Webhook Alerts" => ("Discord Alerts", "Sends a message to your Discord channel when a game drops or recovers", StrapBadge.None),
                "Bootstrapper" => ("Bootstrapper", "How Roblox starts, and the Play button on Roblox.com", StrapBadge.None),
                "Mod Files" => ("Mod Files", "Every file your Mods folder copies into Roblox", StrapBadge.None),
                "Groups & Staggered Launch" => ("Groups & Staggered Launch", "Tag accounts, then start a group a few seconds apart (easier on your PC)", StrapBadge.None),
                "Quick-Join VIP / Share Link" => ("Quick-Join a Link", "Paste a private server, share or game link and press Join", StrapBadge.None),
                "Current Session & Server Region" => ("Current Session", "The game and server region you are in (stays on your PC)", StrapBadge.None),
                "Active FastFlag & Mod Profile" => ("What Your Next Launch Uses", "The settings and mods YTZStrap applies when you press Launch", StrapBadge.None),
                _ => null
            };

            if (text == null) continue;
            card.Title = text.Value.Title;
            // A new subtitle only where the card has (or has room for) one.
            if (text.Value.Subtitle.Length > 0 && CanYtzTakeSubtitle(card)) card.Subtitle = text.Value.Subtitle;
            card.TitleBadge = text.Value.Badge;
            if (text.Value.Badge != StrapBadge.None) _strapTips?.SetToolTip(card, StrapBadges.Tooltip(text.Value.Badge));
            card.Invalidate();
        }

        // ---- Strap check boxes: name, tag, tooltip, helper line ----
        YtzSetting(chkStrapWatchdog, "Auto-sync", StrapBadge.None,
            "Keeps your FastFlag settings in Roblox's settings file, even after Roblox or an update overwrites it.");
        YtzSetting(chkStrapStrict, "Strict Allowlist", StrapBadge.Recommended,
            "Only writes the FastFlags Roblox officially allows, so nothing unsupported reaches the game.");
        YtzSetting(chkStrapNativeFps, "Sync FPS menu", StrapBadge.None,
            "Sets Roblox's own Maximum Frame Rate menu to match your FPS cap before each launch.");
        if (chkStrapWatchdog.Parent != null)
        {
            // Three tags would not fit at the old widths: same row, re-spaced.
            chkStrapWatchdog.SetBounds(S(16), chkStrapWatchdog.Top, S(88), chkStrapWatchdog.Height);
            chkStrapStrict.SetBounds(S(106), chkStrapStrict.Top, S(220), chkStrapStrict.Height);
            chkStrapNativeFps.SetBounds(S(328), chkStrapNativeFps.Top, S(126), chkStrapNativeFps.Height);
        }

        YtzSetting(chkStrapTuner, "Smart CPU priority", StrapBadge.Recommended,
            "Gives your main game more CPU and lowers alt accounts, automatically.");
        YtzSetting(chkStrapMainNoThrottle, "Full speed for my main game", StrapBadge.Recommended,
            "Stops Windows from slowing your main Roblox window down to save power.");
        YtzSetting(chkStrapReserveCores, "Keep alts off the first", StrapBadge.None,
            "Leaves the first CPU cores free for Windows and your main game.");
        YtzSetting(chkStrapPeriodicTrim, "Free alt RAM every", StrapBadge.None,
            "Background Alt Power Saver: regularly frees memory that alt accounts are not using.");

        YtzSetting(chkStrapAutoRejoin, "Auto-Rejoin when a game disconnects", StrapBadge.Recommended,
            "Puts every account you started back into its game when Roblox disconnects it.");
        YtzSetting(chkStrapClientWatchdog, "Restart frozen games (stuck at 0% CPU for " + ProcessHelper.WatchdogFrozenSeconds + " s)", StrapBadge.None, null);
        YtzSetting(chkStrapStaleLog, "Restart silent games (no activity for " + ProcessHelper.WatchdogStaleLogSeconds + " s)", StrapBadge.None, null);

        YtzSetting(chkStrapDark, "Dark mode for every page", StrapBadge.BeginnerSafe, null);
        YtzSetting(chkStrapTray, "Minimize to the tray (near the clock)", StrapBadge.BeginnerSafe,
            "Minimizing hides YTZStrap next to the clock instead of the taskbar; it keeps working.");
        YtzSetting(chkStrapRememberSection, "Reopen the page I used last", StrapBadge.None, null);
        YtzSetting(chkStrapBootSplash, "Show a loading window while Roblox starts", StrapBadge.BeginnerSafe, null);
        YtzSetting(chkStrapP2Bootstrapper, "Use " + AppBrand.Name + " for Play on Roblox.com", StrapBadge.None, null);
        YtzSetting(chkStrapP2AutoUpdate, "Let " + AppBrand.Name + " manage Roblox updates (coming soon)", StrapBadge.None, null);

        YtzSetting(chkStrapModsEnabled, "Use my Mods folder in Roblox (every launch)", StrapBadge.Recommended,
            "Copies your own files from StrapData\\Mods into Roblox right before it starts. Originals are backed up first.");
        YtzSetting(chkStrapPotato, "Potato textures for alt accounts (Multi-Alt)", StrapBadge.None,
            "Alt accounts load plain 1x1 textures: much less RAM and video memory, your main game looks normal.");

        if (chkYtzAutoMute != null)
        {
            YtzSetting(chkYtzAutoMute, "Mute background alts", StrapBadge.BeginnerSafe,
                "Only your main game and the window you are using make sound.");
        }

        if (chkYtzPrivacy != null)
        {
            YtzSetting(chkYtzPrivacy, "Streamer Privacy Mode (hides names, server IDs & IPs)", StrapBadge.None, null);
        }

        if (chkYtzMacroOn != null) YtzSetting(chkYtzMacroOn, "Anti-AFK on", StrapBadge.None, null);
        if (chkYtzAutoCycle != null) YtzSetting(chkYtzAutoCycle, "Refresh farm alts", StrapBadge.None, null);

        YtzSetting(chkStrapP2RichPresence, "Show what I'm playing on Discord", StrapBadge.None, null);
        YtzSetting(chkStrapDiscordRegion, "Show the server region on Discord (city / country)", StrapBadge.None, null);
        YtzSetting(chkStrapOnlineRegion, "Look up unknown server locations online (ipinfo.io, then cached)", StrapBadge.None, null);

        // ---- Helper lines where there is room (one line, muted, under the setting) ----
        foreach ((CheckBox? check, string help) in new (CheckBox?, string)[]
                 {
                     (chkStrapAutoRejoin, "Puts you back in your game automatically after a disconnect."),
                     (chkStrapModsEnabled, "Your own fonts, sounds and textures, copied into Roblox before every launch."),
                     (chkStrapPotato, "Alts get plain textures: less RAM & lag. Your main game always looks normal."),
                     (chkStrapTuner, "Gives your main game more CPU and lowers alt accounts automatically."),
                     (chkStrapDark, "Easier on the eyes; switch back any time."),
                     (chkStrapBootSplash, "A small progress window while Roblox gets ready."),
                     (chkYtzMacroOn, "Moves your character every few minutes so Roblox doesn't kick you for being idle."),
                     (chkYtzAutoMute, "Only your main game and the window you use make sound."),
                     (chkStrapP2RichPresence, "Your Discord profile shows the game you're in."),
                     (chkStrapClientWatchdog, "Frozen games are closed and Auto-Rejoin starts them again.")
                 })
        {
            if (check != null) TryAddYtzHelper(check, help);
        }
    }

    /// <summary>A card can take a subtitle when nothing sits in the subtitle band (y 32..52).</summary>
    private bool CanYtzTakeSubtitle(StrapCard card) =>
        card.Subtitle.Length > 0 || card.Controls.Cast<Control>().All(c => c.Top >= S(52) || c.Right <= S(16));

    private IEnumerable<StrapCard> YtzAllCards()
    {
        var stack = new Stack<Control>(tabMain.TabPages.Cast<Control>());
        while (stack.Count > 0)
        {
            Control c = stack.Pop();
            if (c is StrapCard card) yield return card;
            foreach (Control child in c.Controls) stack.Push(child);
        }
    }

    /// <summary>Name, tag and tooltip of one setting (the old tooltip is kept after the plain-English line).</summary>
    private void YtzSetting(CheckBox? check, string text, StrapBadge badge, string? plain)
    {
        if (check == null) return;
        check.Text = text;
        if (check is StrapCheckBox strap) strap.Badge = badge;

        string old = _strapTips?.GetToolTip(check) ?? string.Empty;
        string tip = (plain ?? string.Empty) +
                     (badge != StrapBadge.None ? (plain != null ? "\n" : string.Empty) + StrapBadges.Tooltip(badge) : string.Empty);
        if (old.Length > 0 && !old.Equals(tip, StringComparison.Ordinal)) tip = tip.Length > 0 ? tip + "\n\nDetails: " + old : old;
        if (tip.Length > 0) _strapTips?.SetToolTip(check, tip);
    }

    /// <summary>
    /// A muted one-line helper under a check box, indented past the box, only when the band below
    /// it is empty inside its parent (so nothing ever overlaps or gets clipped).
    /// </summary>
    private bool TryAddYtzHelper(CheckBox check, string text)
    {
        Control? parent = check.Parent;
        if (parent == null) return false;

        int x = check.Left + S(22);
        int y = check.Bottom - S(1);
        int width = Math.Max(S(40), Math.Min(parent.ClientSize.Width - S(16), Math.Max(check.Right, check.Left + S(300))) - x);
        int height = StrapFonts.Small.Height + S(2);
        var band = new Rectangle(x, y, width, height + S(2));

        if (band.Bottom > parent.ClientSize.Height - S(6)) return false;
        if (parent.Controls.Cast<Control>().Any(c => c != check && c.Bounds.IntersectsWith(band))) return false;

        int needed = TextRenderer.MeasureText(text, StrapFonts.Small, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        if (needed > width)
        {
            // Wider than the setting: use the free room to the right, else give up.
            int room = parent.ClientSize.Width - S(16) - x;
            var wide = new Rectangle(x, y, room, band.Height);
            if (needed > room || parent.Controls.Cast<Control>().Any(c => c != check && c.Bounds.IntersectsWith(wide))) return false;
            width = room;
        }

        var label = new Label
        {
            Text = text,
            Font = StrapFonts.Small,
            ForeColor = StrapPalette.Muted,
            BackColor = Color.Transparent,
            Location = new Point(x, y),
            Size = new Size(width, height),
            AutoEllipsis = true,
            UseMnemonic = false,
            Tag = "muted"
        };
        parent.Controls.Add(label);
        return true;
    }

    // =====================================================================
    // Classic pages (after Form1_Load set its own captions)
    // =====================================================================

    private bool _ytzClassicDone;

    private void ApplyYtzPlainEnglishClassic()
    {
        if (_ytzClassicDone) return;
        _ytzClassicDone = true;

        void Say(Control? c, string text, StrapBadge badge = StrapBadge.None, string? tip = null)
        {
            if (c == null) return;
            c.Text = text;
            if (c is StrapCheckBox strap) strap.Badge = badge;
            if (tip != null || badge != StrapBadge.None)
            {
                string full = (tip ?? string.Empty) + (badge != StrapBadge.None ? (tip != null ? "\n" : string.Empty) + StrapBadges.Tooltip(badge) : string.Empty);
                _strapTips?.SetToolTip(c, full);
            }
        }

        // Launcher
        Say(chkAutoRejoin, "Auto-Rejoin on Disconnect", StrapBadge.Recommended, "Puts each account back in its game when Roblox disconnects it.");
        Say(chkAutoMinimize, "Minimize alt windows after 10 s", StrapBadge.None, "New alt windows are minimized 10 seconds after they open.");
        Say(lblServerMode, "Server type");
        Say(chkAutoTrim, "Background Alt Power Saver (lowers CPU & RAM on inactive windows)", StrapBadge.None,
            "Every few seconds, alt windows you are not using get Windows Efficiency Mode, a memory cap and fewer CPU cores. Your main game is never slowed.");
        Say(btnTrimRam, "Power-Save Alts Now", StrapBadge.None, "Runs the Background Alt Power Saver once, right now.");
        Say(btnShrinkAlts, "Shrink Alt Windows", StrapBadge.None, "Makes alt windows tiny (220 x 160) so they use less video memory.");
        Say(btnTile, "Tile Windows", StrapBadge.None, "Arranges every Roblox window in a neat grid.");
        Say(lblRollingRestart, "Restart alts every (hours, 0 = off):");
        Say(chkExcludeMainRestart, "Never auto-restart my Main account");

        // Settings
        Say(chkAntiAfk, "Anti-AFK (stops idle kicks)", StrapBadge.Recommended, "Moves your character every few minutes so Roblox doesn't kick you for being idle.");
        Say(lblAntiAfkInterval, "Every (minutes, randomized):");
        Say(chkPotato, "Low-Lag Graphics (lowest quality, muted)", StrapBadge.None, "Lowest graphics quality and muted sound for alt accounts.");
        Say(chkKillSwitch, "Emergency Stop Key", StrapBadge.Advanced, "One key press closes every Roblox window and this app.");
        Say(chkAutoUpdateClient, "Auto-update Roblox when outdated", StrapBadge.Recommended, "When a game is kicked for an old Roblox version, Roblox is updated once before Auto-Rejoin tries again.");
        Say(chkEnableFollowMain, "Alts follow my Main into the same game");
        Say(chkEnableCoffeeBreaks, "Random short breaks for alts (15–30 min)");
        Say(chkAutoPruneLogs, "Delete old Roblox logs (older than 48 h)", StrapBadge.BeginnerSafe);
        Say(chkAutoDailyBackup, "Daily encrypted account backup (keeps 5)", StrapBadge.Recommended);
        Say(chkEnableSessionSchedule, "Play hours (start/stop):", StrapBadge.None, "Alts only play between these hours each day.");
        Say(lblDiscordHeartbeat, "Discord status ping every (hours, 0 = off):");
        Say(chkWebhookAlerts, "Discord alerts when a game drops");
        Say(lblLaunchDelay, "Wait between launches (seconds, + random):");
        Say(lblStealthSummary, "Always on: stable device IDs, natural timing, paced requests, cookie quarantine and windowed start.");

        // Automation & Stats
        Say(chkAutoThrottleHighRam, "Pause launches when PC memory is almost full (92%)", StrapBadge.Recommended);
        Say(chkSendAltsToSecondaryMonitor, "Put shrunk / tiled alt windows on my second screen");
        Say(chkSpreadAcrossServers, "Spread group launches across different servers");

        // Accounts
        Say(lblToken, ".ROBLOSECURITY cookie");
        Say(btnCheckCookies, "Check Which Accounts Still Work", StrapBadge.None, "Checks every saved login cookie and marks the ones that expired.");

        ArrangeYtzAllPages(); // New caption widths: lay the pages out (no overlaps) again.
    }

    // =====================================================================
    // Beginner Presets
    // =====================================================================

    /// <summary>The 3-button strip at the top of Settings (tabSettings, Multi-Alt).</summary>
    private void BuildYtzPresetStrip()
    {
        // One compact row (44 px): the Settings page is the tallest page, so every pixel counts.
        pnlYtzPresets = NewStrapCard(tabSettings, string.Empty, string.Empty, new Rectangle(S(12), S(12), S(968), S(44)));
        pnlYtzPresets.Name = "pnlYtzPresets";

        // One line: the title doubles as the result line ("✓ Balanced & Safe applied").
        lblYtzPresetNote = AddStrapLabel(pnlYtzPresets, "Beginner Presets", 14, 11, 214, muted: false, StrapFonts.BodySemibold);
        lblYtzPresetNote.Tag = "dynamic";
        lblYtzPresetNote.UseMnemonic = false; // "Balanced & Safe"
        _strapTips?.SetToolTip(lblYtzPresetNote,
            "One click sets everything up; every setting stays yours to change afterwards.\n\n" +
            "Always on, whatever you pick: stable device IDs, natural timing, paced web requests, cookie quarantine and windowed start.");

        StrapButton safe = AddStrapButton(pnlYtzPresets, "Balanced & Safe (Recommended)", 236, 5, 250);
        StrapButton fps = AddStrapButton(pnlYtzPresets, "Maximum FPS / Low Lag", 496, 5, 220, StrapButton.ButtonKind.Secondary);
        StrapButton afk = AddStrapButton(pnlYtzPresets, "AFK Farm Ready", 726, 5, 228, StrapButton.ButtonKind.Secondary);
        safe.Click += (_, _) => ApplyYtzPreset(YtzPreset.BalancedSafe);
        fps.Click += (_, _) => ApplyYtzPreset(YtzPreset.MaxFps);
        afk.Click += (_, _) => ApplyYtzPreset(YtzPreset.AfkFarm);

        _strapTips?.SetToolTip(safe, YtzPresetDescription(YtzPreset.BalancedSafe));
        _strapTips?.SetToolTip(fps, YtzPresetDescription(YtzPreset.MaxFps));
        _strapTips?.SetToolTip(afk, YtzPresetDescription(YtzPreset.AfkFarm));
    }

    /// <summary>Solo Home: "Beginner Presets" in the Launch card's title row (a menu of the same 3).</summary>
    private void BuildYtzSoloPresetButton()
    {
        if (tabStrapSoloHome == null) return;
        StrapCard? launch = tabStrapSoloHome.Controls.OfType<StrapCard>().FirstOrDefault(c => c.Title == "Launch Roblox");
        if (launch == null) return;

        btnYtzSoloPresets = AddStrapButton(launch, "★  Beginner Presets", 760, 12, 176, StrapButton.ButtonKind.Secondary);
        btnYtzSoloPresets.Height = S(32);
        _strapTips?.SetToolTip(btnYtzSoloPresets, "1-click setups: Balanced & Safe, Maximum FPS, or AFK Farm Ready.");
        btnYtzSoloPresets.Click += (_, _) =>
        {
            var menu = new ContextMenuStrip();
            foreach ((YtzPreset preset, string label) in new[]
                     {
                         (YtzPreset.BalancedSafe, "Balanced & Safe (Recommended)"),
                         (YtzPreset.MaxFps, "Maximum FPS / Low Lag"),
                         (YtzPreset.AfkFarm, "AFK Farm Ready")
                     })
            {
                var item = new ToolStripMenuItem(label) { ToolTipText = YtzPresetDescription(preset) };
                item.Click += (_, _) => ApplyYtzPreset(preset);
                menu.Items.Add(item);
            }

            AddYtzV20PresetMenuItems(menu); // v2.0: Competitive Pro & co., and the Presets page

            ThemeManager.ApplyMenuTheme(menu, true);
            menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(btnYtzSoloPresets, new Point(0, btnYtzSoloPresets.Height));
        };
    }

    private static string YtzPresetDescription(YtzPreset preset) => preset switch
    {
        YtzPreset.BalancedSafe =>
            "Balanced & Safe (Recommended): Gold color in Roblox's menus, Roblox windows named " + AppBrand.Name +
            ", Strict Allowlist, FastFlag auto-sync, Mods on, Smart CPU priority, normal textures and Roblox's own sky.",
        YtzPreset.MaxFps =>
            "Maximum FPS / Low Lag: Potato textures for alts, the Void Black sky (nothing to draw), " +
            "and the Background Alt Power Saver with regular RAM clean-up.",
        _ =>
            "AFK Farm Ready: the Anti-AFK jump loop (on now), Auto-Rejoin after disconnects, and muted background alts."
    };

    /// <summary>
    /// Sets the controls (so every setting saves and applies through its own handler, exactly as a
    /// click would). Nothing is written to Roblox's files here: the next launch's pre-launch
    /// hooks apply the textures, sky and color, so a running game is never touched.
    /// </summary>
    private void ApplyYtzPreset(YtzPreset preset)
    {
        var done = new List<string>();

        void Check(CheckBox? box, bool value, string what)
        {
            if (box == null) return;
            if (box.Checked != value) box.Checked = value;
            done.Add(what);
        }

        try
        {
            switch (preset)
            {
                case YtzPreset.BalancedSafe:
                    if (StrapPalette.Accent.ToArgb() != StrapPalette.DefaultAccent.ToArgb()) SetStrapAccent(StrapPalette.DefaultAccent);
                    done.Add("Gold color");
                    SetYtzClientThemeSyncQuietly(true);
                    done.Add("Roblox UI color sync");
                    Check(chkYtzBrandWindow, true, AppBrand.Name + " window names");
                    Check(chkStrapStrict, true, "Strict Allowlist");
                    Check(chkStrapWatchdog, true, "FastFlag auto-sync");
                    Check(chkStrapModsEnabled, true, "Mods");
                    Check(chkStrapTuner, true, "Smart CPU priority");
                    Check(chkStrapPotato, false, "normal textures");
                    SelectYtzSkyQuietly(SkyboxManager.VanillaPreset);
                    done.Add("Roblox's own sky");
                    break;

                case YtzPreset.MaxFps:
                    Check(chkStrapPotato, true, "Potato textures (alts)");
                    SelectYtzSkyQuietly("Pure Void Black");
                    done.Add("Void Black sky");
                    Check(chkAutoTrim, true, "Background Alt Power Saver");
                    Check(chkStrapPeriodicTrim, true, "regular RAM clean-up");
                    break;

                case YtzPreset.AfkFarm:
                    if (segYtzMacroAction != null && segYtzMacroAction.SelectedIndex != (int)AfkAction.Jump)
                    {
                        segYtzMacroAction.SelectedIndex = (int)AfkAction.Jump; // saves through YtzMacroSettingsChanged
                    }

                    Check(chkYtzMacroOn, true, "Anti-AFK jump loop");
                    Check(chkAutoRejoin, true, "Auto-Rejoin");
                    Check(chkYtzAutoMute, true, "muted background alts");
                    break;
            }

            SaveStrapSettings();
            string name = preset switch
            {
                YtzPreset.BalancedSafe => "Balanced & Safe",
                YtzPreset.MaxFps => "Maximum FPS / Low Lag",
                _ => "AFK Farm Ready"
            };
            string note = "✓ " + name + ": " + string.Join(", ", done) + ".";
            if (preset != YtzPreset.AfkFarm) note += " Roblox picks it up at the next launch.";
            if (preset == YtzPreset.MaxFps && IsStrapSoloMode) note += " (Potato textures apply to alts in Multi-Alt mode.)";

            lblStatus.Text = note;
            if (lblYtzPresetNote != null)
            {
                lblYtzPresetNote.Text = "✓ " + (preset == YtzPreset.BalancedSafe ? "Balanced & Safe" : preset == YtzPreset.MaxFps ? "Max FPS" : "AFK Farm") + " applied";
                lblYtzPresetNote.ForeColor = StrapPalette.Emerald;
                _strapTips?.SetToolTip(lblYtzPresetNote, note);
            }

            RefreshYtzClientThemeStatus();
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Preset not fully applied: " + ex.Message;
        }
    }

    /// <summary>Turns color sync on or off without an immediate disk pass (the next launch applies it).</summary>
    private void SetYtzClientThemeSyncQuietly(bool on)
    {
        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            if (chkYtzClientTheme != null) chkYtzClientTheme.Checked = on;
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }

        _strapSettings.ClientThemeSync = on;
        if (_ytzClientTheme != null) _ytzClientTheme.Enabled = on;
    }

    /// <summary>Chooses a skybox; the skybox pre-launch hook writes it before the next launch.</summary>
    private void SelectYtzSkyQuietly(string preset)
    {
        _strapSettings.SelectedSkybox = preset;
        if (_ytzSky != null) _ytzSky.SelectedPreset = preset;
        try
        {
            FillYtzSkyList(preset);
        }
        catch
        {
            // The list refreshes when the page opens.
        }
    }
}

/// <summary>
/// v1.1: the Before → After strip on the Roblox Client Color Sync card: Roblox's own Tilt logo
/// and TopBar icons as they are, then in the current color (tinted in memory, never written).
/// Draws a vector stand-in when Roblox is not installed.
/// </summary>
public sealed class YtzThemePreview : StrapControlBase
{
    private readonly List<Bitmap> _before = new();
    private readonly List<Bitmap> _after = new();
    private Color _primary = StrapPalette.DefaultAccent;
    private Color _highlight = StrapPalette.HighlightFor(StrapPalette.DefaultAccent);

    public void SetImages(List<Bitmap> before, List<Bitmap> after, Color primary, Color highlight)
    {
        foreach (Bitmap b in _before.Concat(_after)) b.Dispose();
        _before.Clear();
        _after.Clear();
        _before.AddRange(before);
        _after.AddRange(after);
        _primary = primary;
        _highlight = highlight;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;

        int arrow = S(34);
        int tileW = (Width - arrow) / 2;
        var left = new Rectangle(0, 0, tileW, Height - 1);
        var right = new Rectangle(tileW + arrow, 0, Width - tileW - arrow - 1, Height - 1);

        DrawTile(g, left, "Before", _before, tinted: false);
        DrawTile(g, right, "After", _after, tinted: true);

        // The arrow.
        using var pen = new Pen(StrapPalette.Accent, Math.Max(1.5f, S(2)))
        {
            EndCap = System.Drawing.Drawing2D.LineCap.ArrowAnchor
        };
        int y = Height / 2;
        g.DrawLine(pen, left.Right + S(7), y, right.Left - S(7), y);
    }

    private void DrawTile(Graphics g, Rectangle bounds, string caption, List<Bitmap> images, bool tinted)
    {
        // Roblox's dark menu background.
        using (System.Drawing.Drawing2D.GraphicsPath path = StrapUi.RoundedRect(bounds, S(6)))
        using (var fill = new SolidBrush(ColorTranslator.FromHtml("#1B1D21")))
        using (var border = new Pen(tinted ? Color.FromArgb(150, _primary) : StrapPalette.Border, 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        TextRenderer.DrawText(g, caption, StrapFonts.Pill, new Rectangle(bounds.X + S(8), bounds.Y + S(3), bounds.Width - S(16), S(14)),
            tinted ? StrapPalette.Blend(_primary, Color.White, 0.2f) : StrapPalette.Muted, TextFormatFlags.Left | TextFormatFlags.NoPrefix);

        int top = bounds.Y + S(18);
        int size = Math.Max(S(12), bounds.Height - S(22));

        if (images.Count == 0)
        {
            DrawStandIn(g, new Rectangle(bounds.X + S(10), top, bounds.Width - S(20), size), tinted);
            return;
        }

        // The Tilt logo larger, the TopBar icons after it.
        int x = bounds.X + S(10);
        for (int i = 0; i < images.Count; i++)
        {
            int s = i == 0 ? size : (int)(size * 0.72f);
            if (x + s > bounds.Right - S(6)) break;
            int y = top + (size - s) / 2;
            g.DrawImage(images[i], new Rectangle(x, y, s, s));
            x += s + S(8);
        }
    }

    /// <summary>A Tilt-like logo and three bar icons when Roblox's own images are not available.</summary>
    private void DrawStandIn(Graphics g, Rectangle area, bool tinted)
    {
        Color main = tinted ? _highlight : Color.White;
        Color accent = tinted ? _primary : ColorTranslator.FromHtml("#00A2FF");
        int s = area.Height;

        var state = g.Save();
        g.TranslateTransform(area.X + s / 2f, area.Y + s / 2f);
        g.RotateTransform(-15f);
        using (var brush = new SolidBrush(main))
        {
            g.FillRectangle(brush, -s * 0.36f, -s * 0.36f, s * 0.72f, s * 0.72f);
        }

        using (var hole = new SolidBrush(ColorTranslator.FromHtml("#1B1D21")))
        {
            g.FillRectangle(hole, -s * 0.11f, -s * 0.11f, s * 0.22f, s * 0.22f);
        }

        g.Restore(state);

        using var bar = new SolidBrush(accent);
        using var white = new SolidBrush(main);
        int x = area.X + s + S(10);
        for (int i = 0; i < 3 && x + S(20) < area.Right; i++)
        {
            g.FillEllipse(i == 0 ? bar : white, x, area.Y + s / 2f - S(9), S(18), S(18));
            x += S(28);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (Bitmap b in _before.Concat(_after)) b.Dispose();
            _before.Clear();
            _after.Clear();
        }

        base.Dispose(disposing);
    }
}
