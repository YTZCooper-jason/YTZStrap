// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>
/// v1.6 glue: Squad Routines (Solo Home, Launcher Quick-Join bar, tray), the Smart Server Sniper
/// filters, the Account Status pills (Accounts list rows + Solo Home), .ytzpack export / import
/// (Appearance and Mods pages), and the post-update What's New dialog.
/// </summary>
public partial class Form1
{
    private SquadRoutineManager? _ytzRoutineStore;
    private List<SquadRoutine> _ytzRoutines = new();
    private bool _ytzRoutineBusy;
    private AccountStatusManager? _ytzStatus;
    private bool _ytzStatusBusy;
    private bool _ytzFreshInstall;
    private StrapPillRow? pillsYtzSoloStatus;
    private StrapButton? btnYtzLauncherRoutines;
    private ToolStripMenuItem? _ytzTrayRoutines;
    private readonly ToolTip _ytzAccountTip = new() { InitialDelay = 500, ReshowDelay = 200, AutoPopDelay = 12000 };
    private int _ytzAccountTipIndex = -1;

    // =====================================================================
    // Start / stop / pages
    // =====================================================================

    private void StartYtzV16Extras(string dataFolder)
    {
        _ytzFreshInstall = !_strapSettings.FirstRunDone;
        _ytzRoutineStore = new SquadRoutineManager(dataFolder);
        _ytzRoutines = _ytzRoutineStore.Load();
        _ytzStatus = new AccountStatusManager(dataFolder);
        ServerHopper.HistoryClearedUtc = _strapSettings.HopHistoryClearedUtc;
        BuildYtzTrayRoutines();
        StartYtzV17(); // v1.7: the YTZ monogram follows every accent change

        if (StartupOptions.LayoutAuditFolder != null) return; // An audit shows no popups.
        ScheduleYtzWhatsNew();
    }

    private void StopYtzV16Extras()
    {
        StopYtzV17();
        _ytzAccountTip.Dispose();
    }

    private void BuildYtzV16Extras()
    {
        BuildYtzSoloV16Row();
        BuildYtzLauncherRoutinesButton();
        BuildYtzAccountListHooks();
        BuildYtzPackButtons();
    }

    private void RefreshYtzV16Extras(TabPage? page)
    {
        if (page == tabStrapSoloHome) RefreshYtzSoloStatusPills(autoRefresh: true);
        else if (page == tabAccounts) lstAccounts.Invalidate();
    }

    // =====================================================================
    // Solo Home: Filters… / Routines ▾ / status pills
    // =====================================================================

    private void BuildYtzSoloV16Row()
    {
        if (btnStrapSoloLaunch?.Parent is not StrapCard launch) return;

        StrapButton filters = AddStrapButton(launch, "Filters…", 510, 92, 112, StrapButton.ButtonKind.Secondary);
        StrapButton routines = AddStrapButton(launch, "Routines ▾", 630, 92, 122, StrapButton.ButtonKind.Secondary);
        filters.Click += (_, _) => ShowYtzSniperFilters();
        routines.Click += (_, _) => ShowYtzRoutinesMenu(routines);
        _strapTips?.SetToolTip(filters, "Smart Server Sniper filters for Hop, Join Smallest and Snipe: player count, preferred region, skip servers visited in the last 24 h.");
        _strapTips?.SetToolTip(routines, "1-Click Squad Routines: launch a group, tile the windows, mute the alts and start Anti-AFK.");

        // v1.6 Account Status pills.
        // They sit in the card header, right of the subtitle (the note line keeps its full width).
        pillsYtzSoloStatus = new StrapPillRow { Location = new Point(S(500), S(14)), Size = new Size(S(248), S(24)) };
        launch.Controls.Add(pillsYtzSoloStatus);
        StrapButton refresh = AddStrapButton(launch, "↻", 906, 12, 30, StrapButton.ButtonKind.Secondary);
        refresh.Height = S(26);
        refresh.Click += async (_, _) =>
        {
            SavedAccount? account = StrapSoloAccount;
            if (account != null) await RefreshYtzAccountStatusAsync(new[] { account });
        };
        _strapTips?.SetToolTip(refresh, "Refresh the account status (asks Roblox: is the cookie accepted, account created date, Premium).");
        _strapTips?.SetToolTip(pillsYtzSoloStatus,
            "Cookie Health · Account created · Premium · Last played. Expiring Soon is an estimate: the cookie has been in use for over 300 days.");
    }

    private void RefreshYtzSoloStatusPills(bool autoRefresh)
    {
        if (pillsYtzSoloStatus == null) return;
        SavedAccount? account = StrapSoloAccount;
        if (account == null)
        {
            pillsYtzSoloStatus.SetPills(Array.Empty<(string, Color)>()); // the Play-as pill already says DEFAULT CLIENT
            return;
        }

        pillsYtzSoloStatus.SetPills(YtzStatusPills(account, includeLastPlayed: true));

        if (autoRefresh && !_ytzStatusBusy && _ytzStatus != null && _ytzStatus.IsStale(account) &&
            StartupOptions.LayoutAuditFolder == null && !string.IsNullOrEmpty(account.EncryptedCookie))
        {
            _ = RefreshYtzAccountStatusAsync(new[] { account }, quiet: true);
        }
    }

    // =====================================================================
    // Account Status pills
    // =====================================================================

    private List<(string Text, Color Color)> YtzStatusPills(SavedAccount account, bool includeLastPlayed)
    {
        var pills = new List<(string, Color)>();
        if (_ytzStatus == null) return pills;

        bool quarantined = false;
        try
        {
            string cookie = string.IsNullOrEmpty(account.EncryptedCookie) ? string.Empty : StorageManager.DecryptToken(account.EncryptedCookie);
            quarantined = cookie.Length > 0 && RobloxLauncher.IsCookieQuarantined(cookie);
        }
        catch
        {
            // Unreadable cookie: shown as unchecked.
        }

        pills.Add(AccountStatusManager.HealthPill(_ytzStatus.Health(account, _expiredAliases.Contains(account.Alias), quarantined)));

        AccountStatusEntry? e = _ytzStatus.Get(account.Alias);
        if (e?.CreatedUtc is DateTime created)
        {
            int years = (int)((DateTime.UtcNow - created).TotalDays / 365.25);
            pills.Add((created.Year.ToString(CultureInfo.InvariantCulture) + (years >= 1 ? " · " + years + "Y" : string.Empty), StrapPalette.Blue));
        }

        if (e?.Premium == true) pills.Add(("PREMIUM", StrapPalette.DefaultAccent));

        if (includeLastPlayed)
        {
            string? last = YtzLastPlayed(account.Alias);
            if (last != null) pills.Add(("▶ " + (last.Length > 22 ? last[..21] + "…" : last), StrapPalette.Muted));
        }

        return pills;
    }

    private string? YtzLastPlayed(string alias)
    {
        try
        {
            return _ytzHistory?.GetEntries()
                .Where(x => string.Equals(x.Account, alias, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(x.Game))
                .OrderByDescending(x => x.TimeUtc)
                .Select(x => x.Game.Trim())
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private void BuildYtzAccountListHooks()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Refresh Account Status (selected)", null, async (_, _) =>
        {
            SavedAccount? a = GetSelectedAccount();
            if (a != null) await RefreshYtzAccountStatusAsync(new[] { a });
        });
        menu.Items.Add("Refresh Account Status (all)", null, async (_, _) => await RefreshYtzAccountStatusAsync(_accounts.ToList()));
        menu.Opening += (_, _) => ThemeManager.ApplyMenuTheme(menu, ThemeManager.IsDark);
        lstAccounts.ContextMenuStrip ??= menu;

        lstAccounts.MouseMove += (_, e) =>
        {
            int index = lstAccounts.IndexFromPoint(e.Location);
            if (index == _ytzAccountTipIndex) return;
            _ytzAccountTipIndex = index;
            if (index < 0 || index >= _accounts.Count)
            {
                _ytzAccountTip.SetToolTip(lstAccounts, string.Empty);
                return;
            }

            SavedAccount account = _accounts[index];
            AccountStatusEntry? s = _ytzStatus?.Get(account.Alias);
            string text = YtzName(account.Alias) + Environment.NewLine +
                          "Cookie: " + YtzStatusPills(account, false).FirstOrDefault().Text.ToLowerInvariant() +
                          (s?.CheckedUtc > DateTime.MinValue ? " (checked " + s.CheckedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + ")" : string.Empty) + Environment.NewLine +
                          "Created: " + (s?.CreatedUtc?.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "unknown") + Environment.NewLine +
                          "Premium: " + (s?.Premium switch { true => "yes", false => "no", _ => "unknown" }) + Environment.NewLine +
                          "Last played: " + (YtzLastPlayed(account.Alias) ?? "--") + Environment.NewLine +
                          "Right-click: Refresh Account Status.";
            _ytzAccountTip.SetToolTip(lstAccounts, text);
        };
        lstAccounts.MouseLeave += (_, _) => _ytzAccountTipIndex = -1;
    }

    /// <summary>
    /// Draws the status pills between the account name and its state badge (dark rows only).
    /// Returns the new right edge for the name; pills that do not fit are skipped.
    /// </summary>
    private int DrawYtzAccountStatusPills(Graphics g, SavedAccount account, Color back, Rectangle bounds, int right, int nameLeft)
    {
        if (_ytzStatus == null) return right;
        const int minName = 120;
        int x = right;
        Font font = StrapFonts.Pill;
        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach ((string text, Color color) in YtzStatusPills(account, includeLastPlayed: false).AsEnumerable().Reverse())
        {
            if (text == "UNCHECKED") continue; // keep unchecked rows quiet
            Size size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            int w = size.Width + 12;
            int h = Math.Min(bounds.Height - 4, size.Height + 6);
            if (x - w - 4 < nameLeft + minName) break;
            var rect = new Rectangle(x - w - 4, bounds.Top + (bounds.Height - h) / 2, w, h);
            using (GraphicsPath path = StrapUi.RoundedRect(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), h / 2f))
            using (var fill = new SolidBrush(StrapPalette.Blend(back, color, 0.18f)))
            using (var pen = new Pen(StrapPalette.Blend(back, color, 0.5f), 1))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }

            TextRenderer.DrawText(g, text, font, rect, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            x = rect.Left;
        }

        g.SmoothingMode = old;
        return x;
    }

    /// <summary>Asks Roblox (read only, through the web gate) for each account's status.</summary>
    private async Task RefreshYtzAccountStatusAsync(IReadOnlyList<SavedAccount> accounts, bool quiet = false)
    {
        if (_ytzStatus == null || _ytzStatusBusy || accounts.Count == 0) return;
        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            if (!quiet) lblStatus.Text = DescribeGlobalCooldown();
            return;
        }

        _ytzStatusBusy = true;
        int done = 0, invalid = 0;
        try
        {
            foreach (SavedAccount account in accounts)
            {
                if (IsDisposed || _launchCts.IsCancellationRequested) break;
                if (string.IsNullOrEmpty(account.EncryptedCookie)) continue;
                if (!quiet) lblStatus.Text = "Account status " + (done + 1) + " of " + accounts.Count + ": " + YtzName(account.Alias) + "…";

                try
                {
                    string cookie = StorageManager.DecryptToken(account.EncryptedCookie);
                    RobloxAccountSnapshot snapshot = await RobloxLauncher.GetAccountSnapshotAsync(cookie, _launchCts.Token);
                    _ytzStatus.Record(account, snapshot);
                    if (snapshot.CookieValid == false)
                    {
                        invalid++;
                        _expiredAliases.Add(account.Alias);
                    }
                    else if (snapshot.CookieValid == true)
                    {
                        _expiredAliases.Remove(account.Alias);
                    }

                    done++;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!quiet) lblStatus.Text = "Account status for " + YtzName(account.Alias) + " failed: " + ex.Message.Split('\n')[0];
                }

                if (!IsDisposed)
                {
                    lstAccounts.Invalidate();
                    RefreshYtzSoloStatusPills(autoRefresh: false);
                }
            }
        }
        finally
        {
            _ytzStatusBusy = false;
        }

        if (!quiet && !IsDisposed)
        {
            lblStatus.Text = "Account status: " + done + " checked" + (invalid > 0 ? ", " + invalid + " cookie(s) refused by Roblox" : string.Empty) + ".";
        }
    }

    /// <summary>The Accounts page's Check Cookie Health also updates the Cookie Health pill.</summary>
    private void NoteYtzCookieChecks(IEnumerable<(SavedAccount Account, bool? Valid)> results)
    {
        if (_ytzStatus == null) return;
        foreach ((SavedAccount account, bool? valid) in results)
        {
            if (valid.HasValue) _ytzStatus.RecordCookieCheck(account, valid.Value);
        }

        lstAccounts.Invalidate();
    }

    // =====================================================================
    // Smart Server Sniper filters
    // =====================================================================

    private SniperFilters YtzSniperFilters =>
        new(Math.Max(0, _strapSettings.SniperMinPlayers), Math.Max(0, _strapSettings.SniperMaxPlayers),
            string.IsNullOrWhiteSpace(_strapSettings.SniperRegion) ? SniperFilters.AnyRegion : _strapSettings.SniperRegion,
            _strapSettings.SniperExcludeVisited);

    private void ShowYtzSniperFilters()
    {
        using var dialog = new SniperFiltersDialog(YtzSniperFilters, ClearYtzHopHistory);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        SniperFilters f = dialog.Result;
        _strapSettings.SniperMinPlayers = f.MinPlayers;
        _strapSettings.SniperMaxPlayers = f.MaxPlayers;
        _strapSettings.SniperRegion = f.Region;
        _strapSettings.SniperExcludeVisited = f.ExcludeVisited;
        SaveStrapSettings();
        lblStatus.Text = "Sniper filters: " + f.Describe() + ".";
    }

    private void ClearYtzHopHistory()
    {
        ServerHopper.ClearHopHistory();
        _strapSettings.HopHistoryClearedUtc = ServerHopper.HistoryClearedUtc;
        SaveStrapSettings();
        lblStatus.Text = "Hop history cleared: every server counts as new again.";
    }

    // =====================================================================
    // Squad Routines
    // =====================================================================

    private void BuildYtzLauncherRoutinesButton()
    {
        if (pnlYtzQuickJoin == null) return;
        btnYtzLauncherRoutines = AddStrapButton(pnlYtzQuickJoin, "Routines ▾", 560, 9, 108, StrapButton.ButtonKind.Secondary);
        btnYtzLauncherRoutines.Click += (_, _) => ShowYtzRoutinesMenu(btnYtzLauncherRoutines);
        _strapTips?.SetToolTip(btnYtzLauncherRoutines, "1-Click Squad Routines: launch a group, tile the windows, mute the alts and start Anti-AFK.");
    }

    private void BuildYtzTrayRoutines()
    {
        if (trayMenu == null || _ytzTrayRoutines != null) return;
        _ytzTrayRoutines = new ToolStripMenuItem("Squad Routines");
        _ytzTrayRoutines.DropDownItems.Add("(loading)");
        int at = Math.Min(2, trayMenu.Items.Count);
        trayMenu.Items.Insert(at, _ytzTrayRoutines);
        trayMenu.Opening += (_, _) => FillYtzRoutineItems(_ytzTrayRoutines.DropDownItems);
    }

    private void ShowYtzRoutinesMenu(Control anchor)
    {
        var menu = new ContextMenuStrip();
        FillYtzRoutineItems(menu.Items);
        ThemeManager.ApplyMenuTheme(menu, ThemeManager.IsDark);
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void FillYtzRoutineItems(ToolStripItemCollection items)
    {
        items.Clear();
        foreach (SquadRoutine routine in _ytzRoutines.ToList())
        {
            SquadRoutine r = routine;
            var item = new ToolStripMenuItem("▶  " + r.Name) { ToolTipText = r.Describe(), Enabled = !_ytzRoutineBusy };
            item.Click += async (_, _) => await RunYtzSquadRoutineAsync(r);
            items.Add(item);
        }

        if (_ytzRoutines.Count > 0) items.Add(new ToolStripSeparator());
        items.Add("Manage Routines…", null, async (_, _) => await ManageYtzRoutinesAsync());
    }

    private string DescribeYtzRoutineGroup(string group)
    {
        List<SavedAccount> accounts = SquadRoutineManager.ResolveGroup(group, _accounts, out string description);
        if (accounts.Count == 0)
        {
            return group == SquadRoutineManager.GroupFarm
                ? "No account is tagged Farm yet: tag your farm alts \"Farm\" on the Accounts page (Groups & Staggered Launch)."
                : "No accounts in " + description + ".";
        }

        string names = string.Join(", ", accounts.Take(6).Select(a => YtzName(a.Alias)));
        return accounts.Count + " account(s) in " + description + ": " + names + (accounts.Count > 6 ? ", …" : string.Empty);
    }

    private async Task ManageYtzRoutinesAsync()
    {
        if (_ytzRoutineStore == null) return;
        IEnumerable<string> tags = _accounts.Select(a => (a.GroupTag ?? string.Empty).Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
        using var dialog = new SquadRoutinesDialog(_ytzRoutines, tags, DescribeYtzRoutineGroup);
        DialogResult result = dialog.ShowDialog(this);
        if (dialog.Changed)
        {
            _ytzRoutines = dialog.Routines.Select(r => r.Clone()).ToList();
            _ytzRoutineStore.Save(_ytzRoutines);
        }

        if (result == DialogResult.OK && dialog.RunRequested != null) await RunYtzSquadRoutineAsync(dialog.RunRequested);
    }

    /// <summary>
    /// Runs a routine: the group's offline accounts are launched with the normal staggered group
    /// launch (cooldown, RAM throttle and quarantine rules apply), then the windows are tiled
    /// once they are up, then Auto-Mute and the Anti-AFK loop are switched on when asked.
    /// </summary>
    private async Task RunYtzSquadRoutineAsync(SquadRoutine routine)
    {
        if (_ytzRoutineBusy) return;
        if (_launchRunning || _groupActionRunning || _killing || IsDisposed)
        {
            lblStatus.Text = "Squad Routine: another launch is running; try again when it is done.";
            return;
        }

        List<SavedAccount> group = SquadRoutineManager.ResolveGroup(routine.AccountGroup, _accounts, out string description)
            .Where(a => !string.IsNullOrEmpty(a.EncryptedCookie)).ToList();
        if (group.Count == 0)
        {
            lblStatus.Text = "Squad Routine \"" + routine.Name + "\": " + DescribeYtzRoutineGroup(routine.AccountGroup);
            return;
        }

        _ytzRoutineBusy = true;
        try
        {
            long fallback = LauncherFallbackPlaceId();
            if (fallback <= 0 && StrapSoloGame is { PlaceId: > 0 } soloGame) fallback = soloGame.PlaceId;

            LaunchTarget? target;
            if (routine.Target.Trim().Length == 0)
            {
                if (fallback <= 0)
                {
                    lblStatus.Text = "Squad Routine \"" + routine.Name + "\": set a PlaceId / VIP link in the routine (or a PlaceId on the Launcher page).";
                    return;
                }

                target = LaunchTarget.Public(fallback);
            }
            else
            {
                using var box = new TextBox { Text = routine.Target.Trim() };
                using var pill = new StrapPill();
                SavedAccount cookieAccount = group.FirstOrDefault(a => _farmManager == null || !_farmManager.IsAccountQuarantined(a.Alias)) ?? group[0];
                target = await ResolveYtzQuickJoinAsync(cookieAccount, box, pill, fallback);
            }

            if (target == null || IsDisposed) return;

            lblStatus.Text = "Squad Routine \"" + routine.Name + "\": launching " + description + "…";
            await LaunchYtzStaggeredAsync(group, target, applyOverrides: false, "routine \"" + routine.Name + "\"");
            if (IsDisposed) return;

            // Wait (at most 90 s) until every launched account has a window, then tile.
            int expected = group.Count(a => _processes.IsAccountRunning(a.Alias) || _processes.HasPendingLaunch(a.Alias));
            DateTime until = DateTime.UtcNow.AddSeconds(90);
            while (expected > 0 && DateTime.UtcNow < until && !IsDisposed)
            {
                int windows = await Task.Run(() => WindowArranger.FindRobloxWindows().Count);
                bool pending = group.Any(a => _processes.HasPendingLaunch(a.Alias));
                if (windows >= expected && !pending) break;
                await Task.Delay(2000);
            }

            if (IsDisposed) return;
            await YtzArrangeAsync(routine.Layout);

            var done = new List<string> { SquadRoutineManager.LayoutName(routine.Layout) };
            if (routine.AutoMuteAlts)
            {
                if (!chkYtzAutoMute.Checked) chkYtzAutoMute.Checked = true;
                done.Add(IsStrapSoloMode ? "auto-mute saved (it runs in Multi-Alt mode)" : "alts muted");
            }

            if (routine.AntiAfk)
            {
                if (!chkAntiAfk.Checked) chkAntiAfk.Checked = true;
                done.Add("Anti-AFK on");
            }

            lblStatus.Text = "Squad Routine \"" + routine.Name + "\" done: " + string.Join(" → ", done) + ".";
        }
        finally
        {
            _ytzRoutineBusy = false;
        }
    }

    // =====================================================================
    // .ytzpack export / import (Appearance and Mods pages)
    // =====================================================================

    private void BuildYtzPackButtons()
    {
        foreach (TabPage page in new[] { tabStrapAppearance, tabStrapMods })
        {
            StrapCard? card = YtzPackHostCard(page);
            if (card == null) continue;
            (int x, int y, int w) = YtzPackButtonSlot(page);
            StrapButton export = AddStrapButton(card, "Export .ytzpack", x, y, w, StrapButton.ButtonKind.Secondary);
            StrapButton import = AddStrapButton(card, "Import & Apply .ytzpack", x + w + 8, y, w + 40);
            export.Click += async (_, _) => await ExportYtzPackAsync();
            import.Click += async (_, _) => await ImportYtzPackAsync();
            _strapTips?.SetToolTip(export,
                "Bundles your color theme, skybox, loading screen, crosshair, font and safe flag pack into one .ytzpack to share. No accounts, cookies, webhooks or file paths go in.");
            _strapTips?.SetToolTip(import, "Opens a .ytzpack from a friend and applies everything in it (each part is checked first; Roblox files are backed up as usual).");
        }
    }

    /// <summary>The card on page that hosts the two .ytzpack buttons (null: none).</summary>
    private StrapCard? YtzPackHostCard(TabPage page)
    {
        // Appearance is full (Live Preview runs to the bottom): the buttons use the free foot of
        // the Bootstrapper card. Mods gets a slim full-width card under its cards (they end at 560).
        if (page == tabStrapAppearance)
        {
            return page.Controls.OfType<StrapCard>().FirstOrDefault(c => c.Title == "Bootstrapper");
        }

        return NewStrapCard(page, "Share Your Setup (.ytzpack)", "No accounts, cookies or webhooks are ever included.",
            new Rectangle(S(16), S(572), S(952), S(90)));
    }

    /// <summary>Where the buttons go in that card (96-DPI design units): x, y, export width.</summary>
    private (int X, int Y, int Width) YtzPackButtonSlot(TabPage page) =>
        page == tabStrapAppearance ? (16, 274, 200) : (508, 29, 190);

    private async Task ExportYtzPackAsync()
    {
        string? name = StrapTextPrompt.Ask(this, "Export .ytzpack", "Name this setup (shown to whoever imports it)", "My " + AppBrand.Name + " Setup",
            text => text.Trim().Length == 0 ? "Enter a name." : null);
        if (name == null) return;

        using var dialog = new SaveFileDialog
        {
            Title = "Export .ytzpack",
            Filter = "YTZStrap pack (*.ytzpack)|*.ytzpack",
            FileName = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim() + YtzPackManager.FileExtension,
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            string sky = _ytzSky?.SelectedPreset ?? SkyboxManager.VanillaPreset;
            JsonObject? flags = null;
            string? packName = cmbStrapFlagPack?.SelectedItem as string;
            if (packName != null && StrapFlagPacks.TryLoad(packName, out JsonObject? loaded, out _)) flags = loaded;

            var sources = new YtzPackSources(
                name,
                StrapPalette.Accent,
                sky,
                _ytzSky == null ? null : Path.Combine(_ytzSky.PacksFolder, sky),
                _ytzLoading?.SelectedPreset,
                _ytzLoading?.CustomImagePath,
                _ytzCrosshair?.Design,
                _ytzFonts?.SelectedPreset,
                _ytzFonts?.CustomFontPath,
                packName,
                flags);

            List<string> contents = await Task.Run(() => YtzPackManager.Export(sources, dialog.FileName));
            lblStatus.Text = "Exported " + Path.GetFileName(dialog.FileName) + ": " + string.Join(", ", contents) + ".";
            MessageBox.Show(this, "Saved " + Path.GetFileName(dialog.FileName) + " with:\n\n• " + string.Join("\n• ", contents) +
                                  "\n\nNo accounts, cookies, webhooks or file paths are inside.", "Export .ytzpack", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The pack was not exported: " + ex.Message, "Export .ytzpack", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task ImportYtzPackAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import & Apply .ytzpack",
            Filter = "YTZStrap pack (*.ytzpack)|*.ytzpack",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string tempRoot = Path.Combine(Path.GetTempPath(), "YTZStrap-packs");
        YtzPackContents pack;
        try
        {
            pack = YtzPackManager.Open(dialog.FileName, tempRoot);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "That pack cannot be used: " + ex.Message, "Import .ytzpack", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        YtzPackManifest m = pack.Manifest;
        string list = m.Contents.Count == 0 ? "(nothing listed)" : "• " + string.Join("\n• ", m.Contents.Select(c => c.Length > 90 ? c[..90] : c));
        if (MessageBox.Show(this, "\"" + m.Name + "\"\n" + m.CreatedWith + " (v" + m.AppVersion + ")\n\n" + list +
                                  "\n\nApply it now? Roblox files are backed up first, as always.",
                "Import & Apply .ytzpack", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            TryDeleteYtzFolder(pack.Folder);
            return;
        }

        var notes = new List<string>();
        try
        {
            // Color theme.
            if (CrosshairDesigner.TryParseColor(m.AccentColor, out Color accent))
            {
                SetStrapAccent(accent);
                notes.Add("theme " + StrapPalette.AccentThemeName(accent));
            }

            // Skybox.
            if (_ytzSky != null && m.Skybox != null)
            {
                string preset = m.Skybox;
                if (m.SkyboxIsCustom && pack.SkyFolder != null)
                {
                    string named = Path.Combine(pack.Folder, FlagPackManager.NormalizeName(m.Skybox, out _) ?? "Shared Sky");
                    Directory.Move(pack.SkyFolder, named);
                    if (_ytzSky.TryImport(named, out string packName, out string skyError)) preset = packName;
                    else
                    {
                        notes.Add("sky skipped (" + skyError + ")");
                        preset = string.Empty;
                    }
                }

                if (preset.Length > 0 && _ytzSky.Exists(preset))
                {
                    SkyboxManager sky = _ytzSky;
                    SkyApplyResult r = await Task.Run(() => sky.Apply(preset, ".ytzpack import"));
                    notes.Add(r.Success ? "sky " + preset : "sky: " + r.Note);
                }
            }

            // Loading screen.
            if (_ytzLoading != null && m.LoadingScreen != null)
            {
                string preset = m.LoadingScreen;
                bool ok = true;
                if (preset == LoadingScreenManager.CustomPreset)
                {
                    ok = pack.LoadingImage != null && _ytzLoading.TryImportImage(pack.LoadingImage, false, out _);
                }

                if (ok && _ytzLoading.ListPresets().Contains(preset))
                {
                    LoadingScreenManager loading = _ytzLoading;
                    LoadingApplyResult r = await Task.Run(() => loading.Apply(preset, ".ytzpack import"));
                    notes.Add(r.Success ? "loading screen " + preset : "loading screen: " + r.Note);
                }
            }

            // Crosshair.
            if (_ytzCrosshair != null && m.Crosshair != null)
            {
                _ytzCrosshair.Design = m.Crosshair;
                CrosshairDesigner cross = _ytzCrosshair;
                DiskSwapResult r = await Task.Run(() => cross.Apply(".ytzpack import"));
                notes.Add(r.Success ? "crosshair " + m.Crosshair.Shape : "crosshair: " + r.Note);
                LoadYtzCrossIntoUi();
            }

            // Font.
            if (_ytzFonts != null && m.Font != null)
            {
                bool ok = true;
                if (m.Font == FontModManager.CustomPreset) ok = pack.FontFile != null && _ytzFonts.TryImport(pack.FontFile, out _);
                if (ok && _ytzFonts.IsAvailable(m.Font))
                {
                    _ytzFonts.SelectedPreset = m.Font;
                    FontModManager fonts = _ytzFonts;
                    DiskSwapResult r = await Task.Run(() => fonts.Apply(".ytzpack import"));
                    notes.Add(r.Success ? "font " + m.Font : "font: " + r.Note);
                }
                else
                {
                    notes.Add("font " + m.Font + " skipped (not installed on this PC)");
                }
            }

            // Safe flag pack: added (allowlisted flags only) and selected; Load puts it in a profile.
            if (pack.FlagFile != null && m.FlagPack != null)
            {
                JsonObject? raw = JsonNode.Parse(await File.ReadAllTextAsync(pack.FlagFile)) as JsonObject;
                if (raw != null)
                {
                    JsonObject safe = YtzPackManager.SafeFlags(raw, out int dropped);
                    if (safe.Count > 0)
                    {
                        if (StrapFlagPacks.TrySave(m.FlagPack, safe.ToJsonString(), overwrite: false, out string saved, out string flagError))
                        {
                            RefreshStrapFlagPackList(saved);
                            notes.Add("flag pack \"" + saved + "\" added (" + safe.Count + " flags" + (dropped > 0 ? ", " + dropped + " non-allowlisted dropped" : string.Empty) + "; Engine page > Load applies it)");
                        }
                        else
                        {
                            notes.Add("flag pack skipped (" + flagError + ")");
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            notes.Add("stopped: " + ex.Message);
        }
        finally
        {
            TryDeleteYtzFolder(pack.Folder);
        }

        RefreshStrapVisiblePage();
        lblStatus.Text = "Applied \"" + m.Name + "\": " + (notes.Count == 0 ? "nothing to apply" : string.Join(", ", notes)) + ".";
    }

    private static void TryDeleteYtzFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch
        {
            // Temp folder.
        }
    }

    // =====================================================================
    // What's New
    // =====================================================================

    private void ScheduleYtzWhatsNew()
    {
        string current = AppBrand.Version;
        if (_ytzFreshInstall)
        {
            // A new install has nothing to compare with: remember this version, and (v2.6) say
            // where to start once instead of showing nothing.
            _strapSettings.LastSeenVersion = current;
            SaveStrapSettings();
            if (StartupOptions.LayoutAuditFolder != null) return;

            var welcomeTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            welcomeTimer.Tick += (_, _) =>
            {
                welcomeTimer.Stop();
                welcomeTimer.Dispose();
                if (IsDisposed || !Visible) return;
                using var welcome = new WhatsNewDialog(current, welcome: true);
                welcome.ShowDialog(this);
                ShowYtzTransparencyWizardOnce(); // v3.0
            };
            welcomeTimer.Start();
            return;
        }

        if (!IsYtzVersionNewer(current, _strapSettings.LastSeenVersion)) return;

        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (IsDisposed || !Visible) return;
            using var dialog = new WhatsNewDialog(current);
            dialog.ShowDialog(this);
            if (dialog.DontShowAgain)
            {
                _strapSettings.LastSeenVersion = current;
                SaveStrapSettings();
            }

            ShowYtzTransparencyWizardOnce(); // v3.0
        };
        timer.Start();
    }

    /// <summary>True when current is newer than lastSeen (an empty lastSeen is an older version).</summary>
    private static bool IsYtzVersionNewer(string current, string? lastSeen)
    {
        if (string.IsNullOrWhiteSpace(lastSeen)) return true;
        return Version.TryParse(current, out Version? a) && Version.TryParse(lastSeen.Trim().TrimStart('v', 'V'), out Version? b)
            ? a > b
            : !string.Equals(current, lastSeen.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
