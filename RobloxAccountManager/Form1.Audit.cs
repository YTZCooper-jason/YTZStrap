using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v1.1: --layout-audit=&lt;folder&gt;. Opens every page of both app modes at the default window
/// size, saves a screenshot of each and checks it:
/// - scrollbars: the page (or the window) would need to scroll;
/// - clipping: a visible control reaches outside its parent's client area;
/// - overlap: two visible sibling controls intersect;
/// - cut text: a label, check box or button whose single-line text is wider than the control.
/// The report (layout_audit.txt) and the PNGs go to the folder; then the app closes. The run is
/// read only for Roblox: it implies --no-background-tune, and the FastFlag watchdog, protocol
/// registration and the Roblox UI tint stay idle.
/// </summary>
public partial class Form1
{
    private bool _ytzAuditStarted;

    private void StartYtzLayoutAuditIfRequested()
    {
        string? folder = StartupOptions.LayoutAuditFolder;
        if (folder == null || _ytzAuditStarted) return;
        _ytzAuditStarted = true;
        BeginInvoke(new Action(async () => await RunYtzLayoutAuditAsync(folder)));
    }

    private async Task RunYtzLayoutAuditAsync(string folder)
    {
        var report = new StringBuilder();
        int problems = 0;

        try
        {
            Directory.CreateDirectory(folder);
            WindowState = FormWindowState.Normal;
            report.AppendLine(AppBrand.WindowTitle + " layout audit  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("Window " + Width + " x " + Height + " (client " + ClientSize.Width + " x " + ClientSize.Height + "), DPI " + DeviceDpi);
            // v3.0: start-up settings initialization check (the saved values must be the ones in effect).
            bool methodOk = LaunchMethods.Parse(_strapSettings.LaunchMethod) == RobloxLauncher.Method;
            bool privacyOk = _strapSettings.PrivacyModeOn == PrivacyMode.Active;
            report.AppendLine((methodOk && privacyOk ? "PASS  " : "FAIL  ") + "settings in effect: launch method " + RobloxLauncher.Method + " (saved " + LaunchMethods.Parse(_strapSettings.LaunchMethod) +
                              "), RobloxPlayerBeta tuning " + RobloxLauncher.PlayerBetaTuning + ", Privacy Mode " + PrivacyMode.Active + " (saved " + _strapSettings.PrivacyModeOn + ")");
            if (!methodOk || !privacyOk) problems++;
            report.AppendLine();

            foreach (string mode in new[] { AppModeSolo, AppModeMultiAlt })
            {
                SetStrapAppMode(mode);
                await Task.Delay(400);

                // The sidebar: every visible nav button's text fits (glyph area + padding ~ 52 px).
                foreach (StrapNavButton nav in _strapNavButtons.Where(b => b.Visible))
                {
                    int need = TextRenderer.MeasureText(nav.Text, StrapFonts.NavActive).Width + S(52);
                    if (need > nav.Width)
                    {
                        report.AppendLine("FAIL  sidebar: \"" + nav.Text + "\" needs " + need + " px, has " + nav.Width);
                        problems++;
                    }
                }

                for (int s = 0; s < _strapSections.Count; s++)
                {
                    if (!IsStrapSectionShown(s)) continue;

                    for (int p = 0; p < _strapSections[s].Pages.Count; p++)
                    {
                        NavigateStrapPage(s, p);
                        await Task.Delay(350);
                        Application.DoEvents();

                        TabPage page = _strapSections[s].Pages[p].Page;
                        if (page == tabYtzHealth) await WaitForYtzHealthSampleAsync(); // v2.3: audit real values, not "Checking…"
                        if (page == tabYtzRepair) await WaitForYtzRepairSampleAsync(); // v2.4
                        if (page == tabYtzDiagnostics) await WaitForYtzDiagnosticsSampleAsync(); // v2.5
                        if (page == tabYtzMaintenance) await WaitForYtzMaintenanceSampleAsync(); // v2.5
                        if (page == tabYtzHistory) await WaitForYtzHistorySampleAsync(); // v2.6
                        if (page == tabYtzGaming || page == tabYtzGpuProfiles) await WaitForYtzGamingSampleAsync(); // v2.7
                        await WaitForYtzV28PageAsync(page); // v2.8: Intelligence, Graphics, Launch Method
                        await WaitForYtzV29PageAsync(page); // v2.9: Compatibility, Insights
                        await WaitForYtzV30PageAsync(page); // v3.0: Launches, Audit, Network, Data, Changes
                        string name = (mode == AppModeSolo ? "Solo" : "MultiAlt") + " - " + _strapSections[s].Title + " - " + _strapSections[s].Pages[p].Label;
                        List<string> found = AuditYtzPage(page);
                        if (page == tabYtzWinOpt) found.AddRange(AuditYtzWinOptButtonLabels()); // v2.2: both labels fit
                        found.AddRange(AuditYtzSubNav()); // v2.8: every sub-navigation label in full

                        string file = Path.Combine(folder, SafeYtzFileName(name) + ".png");
                        using (var shot = new Bitmap(Width, Height))
                        {
                            DrawToBitmap(shot, new Rectangle(0, 0, Width, Height));
                            shot.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                        }

                        report.AppendLine((found.Count == 0 ? "PASS  " : "FAIL  ") + name);
                        foreach (string line in found) report.AppendLine("      " + line);
                        problems += found.Count;
                    }
                }
            }

            // v1.4: the boot splash and the HUD overlay (demo data; nothing is launched).
            await CaptureYtzAuditWindowsAsync(folder, report);

            // v1.5: the update banner (every page re-checked while it is up), the update window and
            // the installer (demo data; nothing is downloaded or installed).
            problems += await AuditYtzV15WindowsAsync(folder, report);

            // v1.6: the Sniper Filters, Squad Routines and What's New dialogs (nothing is saved).
            problems += await AuditYtzV16WindowsAsync(folder, report);

            // Read only: what the Roblox UI tint would cover on this PC (nothing is written).
            if (_ytzClientTheme != null)
            {
                ClientThemeScan scan = await Task.Run(_ytzClientTheme.Scan);
                report.AppendLine();
                report.AppendLine("Roblox UI tint coverage (read-only scan): " + scan.Note);
                foreach (ClientThemeCategory category in scan.Categories) report.AppendLine("      " + category.Files.ToString().PadLeft(5) + "  " + category.Name);
                report.AppendLine("      Folders: " + string.Join(", ", ClientThemeSyncManager.CoveredFolders));
                report.AppendLine("      Status: " + _ytzClientTheme.GetStatus().Note);
            }

            report.AppendLine();
            report.AppendLine(problems == 0 ? "RESULT: 0 problems (no scrollbars, clipping, overlaps or cut text)." : "RESULT: " + problems + " problem(s).");
        }
        catch (Exception ex)
        {
            report.AppendLine("AUDIT ERROR: " + ex);
        }

        try
        {
            File.WriteAllText(Path.Combine(folder, "layout_audit.txt"), report.ToString(), new UTF8Encoding(false));
        }
        catch
        {
            // Nowhere to report.
        }

        Close();
    }

    private async Task CaptureYtzAuditWindowsAsync(string folder, StringBuilder report)
    {
        try
        {
            using (var splash = new BootstrapSplashForm("Layout audit  ·  demo", standalone: true))
            {
                splash.Show();
                splash.SetStep(2, BootstrapLauncher.StepSkyFlags);
                await Task.Delay(900);
                // 24-bit targets: GDI+ maps RGB(13,11,12) to "transparent" when it hands out an HDC for a
                // 32-bit ARGB bitmap, which would show as false holes in dark pictures.
                using var shot = new Bitmap(splash.Width, splash.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(splash.Location, Point.Empty, splash.Size); // what is really on screen
                shot.Save(Path.Combine(folder, "Window - Boot splash.png"), System.Drawing.Imaging.ImageFormat.Png);
                splash.Close();
            }

            using (var hud = new HudOverlayForm(() => new HudSnapshot(true, "YTZ_Main", "Sydney, AU", new TimeSpan(1, 23, 45), "18 ms (Sydney, AU)", StrapPalette.Emerald, "Demo",
                       "BOOST ON", true, "≥ 42 min old · Older server")))
            {
                hud.Show();
                await Task.Delay(300);
                Application.DoEvents();
                using var shot = new Bitmap(hud.Width, hud.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                hud.DrawToBitmap(shot, new Rectangle(0, 0, hud.Width, hud.Height));
                shot.Save(Path.Combine(folder, "Window - HUD overlay.png"), System.Drawing.Imaging.ImageFormat.Png);
                hud.Close();
            }

            report.AppendLine("Captured: Window - Boot splash.png, Window - HUD overlay.png");
        }
        catch (Exception ex)
        {
            report.AppendLine("Window capture failed: " + ex.Message);
        }
    }

    private async Task<int> AuditYtzV16WindowsAsync(string folder, StringBuilder report)
    {
        int problems = 0;
        report.AppendLine();
        report.AppendLine("v1.6 dialogs (demo data; nothing is saved):");

        async Task<int> Check(Form form, string name)
        {
            try
            {
                form.StartPosition = FormStartPosition.CenterScreen;
                form.Show(this);
                await Task.Delay(500);
                return AuditYtzWindow(form, name, folder, report);
            }
            catch (Exception ex)
            {
                report.AppendLine("FAIL  " + name + ": " + ex.Message);
                return 1;
            }
            finally
            {
                form.Close();
                form.Dispose();
            }
        }

        var filters = new SniperFilters(8, 30, SniperFilters.RegionChoices.Count > 1 ? SniperFilters.RegionChoices[1].Name : SniperFilters.AnyRegion, true);
        problems += await Check(new SniperFiltersDialog(filters, () => { }), "Window - Sniper Filters");
        problems += await Check(new SquadRoutinesDialog(SquadRoutineManager.Templates(), new[] { "Farm", "Main" }, DescribeYtzRoutineGroup), "Window - Squad Routines");
        problems += await Check(new WhatsNewDialog(AppBrand.Version), "Window - What's New");
        problems += await Check(new WhatsNewDialog(AppBrand.Version, welcome: true), "Window - Welcome"); // v2.6 first run
        problems += await Check(YtzDemoVerificationDialog(), "Window - Performance Verification"); // v2.8 (demo values)

        // v1.9: the Per-Game Profiles editor, on an empty scratch manager (nothing is read or saved).
        var demoProfiles = new GameProfileManager(Path.Combine(folder, "demo-game-profiles"));
        problems += await Check(new GameProfilesDialog(demoProfiles, new[] { "Competitive", "Grind" }, new[] { "Vanilla", "Sunset" },
            new[] { ("Demo Obby", 1818L) }, (_, _) => { }), "Window - Per-Game Profiles (v1.9)");
        problems += await Check(new WindowsOptimizationConsentDialog(), "Window - Windows Optimization Consent (v2.1-v2.2)"); // shown only, never accepted
        problems += await AuditYtzV30WindowsAsync(Check); // v3.0: Learn More, Privacy Mode, Preview Uninstall, Transparency Wizard
        return problems;
    }

    private async Task<int> AuditYtzV15WindowsAsync(string folder, StringBuilder report)
    {
        int problems = 0;
        report.AppendLine();
        report.AppendLine("v1.5 update banner, update window and installer (demo data; nothing is downloaded or installed):");

        try
        {
            // ---- 1. The banner (in the page header): no page may change size or scroll while it is up ----
            var demo = new UpdateCheckResult(true, true, UpdateManager.DefaultGitHubRepo, AppBrand.Version, NextVersionHint(), "v" + NextVersionHint(),
                AppBrand.Name + " v" + NextVersionHint(),
                "## What's new\n- **Faster launches** with the new bootstrapper cache\n- Gold update banner and a [progress window](https://example.invalid)\n" +
                "  - nested detail line\n\n## Fixes\n* Cut-off labels on the Launcher page\n* `ClientAppSettings.json` is restored on uninstall\n\n---\nThanks for using YTZStrap!",
                UpdateManager.ReleasesPageUrl(UpdateManager.DefaultGitHubRepo), DateTimeOffset.Now,
                UpdateManager.ReleaseInstallerName(NextVersionHint()), "https://github.com/" + UpdateManager.DefaultGitHubRepo + "/releases/download/demo.exe",
                50_331_648, null, "demo");

            Size sizeBefore = Size;
            Size minimumBefore = MinimumSize;
            _ytzBannerDismissed = null;
            _ytzLastUpdate = demo;
            lblYtzLatestVersion.Text = "v" + NextVersionHint() + "  ·  " + DateTimeOffset.Now.ToString("d MMM yyyy") + "  ·  newer (demo)";
            ShowYtzUpdateBanner(NextVersionHint());
            SetYtzUpdateStatus("New Update Available: " + AppBrand.Name + " v" + NextVersionHint() + " is ready. Press View & Update to see what's new.",
                StrapPalette.DefaultAccent, emphasis: true);
            RefreshYtzUpdatesPage();
            await Task.Delay(400);
            bool unchanged = Size == sizeBefore && pnlStrapPageHost.ClientSize.Height > 0;
            report.AppendLine((unchanged ? "PASS  " : "FAIL  ") + "banner shown in the page header: window stays " + Width + " x " + Height);
            if (!unchanged) problems++;

            foreach (string mode in new[] { AppModeSolo, AppModeMultiAlt })
            {
                SetStrapAppMode(mode);
                await Task.Delay(300);

                for (int s = 0; s < _strapSections.Count; s++)
                {
                    if (!IsStrapSectionShown(s)) continue;

                    for (int p = 0; p < _strapSections[s].Pages.Count; p++)
                    {
                        NavigateStrapPage(s, p);
                        await Task.Delay(120);
                        Application.DoEvents();

                        TabPage page = _strapSections[s].Pages[p].Page;
                        string name = (mode == AppModeSolo ? "Solo" : "MultiAlt") + " - " + _strapSections[s].Title + " - " + _strapSections[s].Pages[p].Label;
                        List<string> found = AuditYtzPage(page);
                        if (found.Count == 0) continue;

                        report.AppendLine("FAIL  with banner: " + name);
                        foreach (string line in found) report.AppendLine("      " + line);
                        problems += found.Count;
                    }

                    if (_strapSections[s].Pages.Any(x => x.Page == tabStrapUpdates))
                    {
                        NavigateStrapPage(s, _strapSections[s].Pages.FindIndex(x => x.Page == tabStrapUpdates));
                        await Task.Delay(250);
                        Application.DoEvents();

                        var banner = new List<string>();
                        if (pnlYtzUpdateBanner != null) AuditYtzChildren(pnlYtzUpdateBanner, banner, "pnlYtzUpdateBanner");
                        string shotName = "Window - Update banner (" + (mode == AppModeSolo ? "Solo" : "MultiAlt") + ", About - Updates & Install)";
                        // From the screen: DrawToBitmap paints sibling controls in reverse z-order,
                        // which would hide the banner under the page title it covers.
                        Activate();
                        Refresh();
                        using (var shot = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                        {
                            using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(Location, Point.Empty, Size);
                            shot.Save(Path.Combine(folder, SafeYtzFileName(shotName) + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        }

                        report.AppendLine((banner.Count == 0 ? "PASS  " : "FAIL  ") + shotName);
                        foreach (string line in banner) report.AppendLine("      " + line);
                        problems += banner.Count;
                    }
                }
            }

            HideYtzUpdateBanner();
            _ytzLastUpdate = null;
            SetYtzUpdateStatus(string.Empty, StrapPalette.Muted);
            RefreshYtzUpdatesPage();
            await Task.Delay(200);
            bool restored = Size == sizeBefore && MinimumSize == minimumBefore;
            report.AppendLine((restored ? "PASS  " : "FAIL  ") + "banner hidden: window back to " + Width + " x " + Height);
            if (!restored) problems++;

            // ---- 2. The update window: review, progress, ready ----

            using (UpdateProgressForm form = UpdateProgressForm.Create(demo, null))
            {
                form.StartPosition = FormStartPosition.CenterScreen;
                form.Show(this);
                await Task.Delay(500);
                problems += AuditYtzWindow(form, "Window - Update 1 Review", folder, report);

                form.DemoProgress(23_488_102, 50_331_648, 5.6 * 1048576);
                await Task.Delay(900);
                problems += AuditYtzWindow(form, "Window - Update 2 Progress", folder, report);

                form.DemoReady(Path.Combine(UpdateManager.StagingFolder, UpdateManager.StagedExeName), 50_331_648);
                await Task.Delay(400);
                problems += AuditYtzWindow(form, "Window - Update 3 Ready", folder, report);
                form.Close();
            }

            // ---- 3. The installer: options, progress, complete ----
            using (InstallerDialog installer = InstallerDialog.CreateForAudit(hasData: true))
            {
                installer.StartPosition = FormStartPosition.CenterScreen;
                installer.Show(this);
                await Task.Delay(500);
                problems += AuditYtzWindow(installer, "Window - Installer 1 Options", folder, report);

                installer.DemoProgress(1, "Copying " + AppBrand.ExeName + "  ·  62%", 0.40f);
                await Task.Delay(900);
                problems += AuditYtzWindow(installer, "Window - Installer 2 Progress", folder, report);

                installer.DemoComplete();
                await Task.Delay(400);
                problems += AuditYtzWindow(installer, "Window - Installer 3 Complete", folder, report);
                installer.Close();
            }
        }
        catch (Exception ex)
        {
            report.AppendLine("FAIL  v1.5 window audit: " + ex.Message);
            problems++;
        }

        return problems;
    }

    /// <summary>v1.5: a dialog's controls get the page checks; the screenshot is what is on screen.</summary>
    private int AuditYtzWindow(Form form, string name, string folder, StringBuilder report)
    {
        Application.DoEvents();
        form.BringToFront();
        form.Refresh();

        var found = new List<string>();
        AuditYtzChildren(form, found, name);

        using var shot = new Bitmap(form.Width, form.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(form.Location, Point.Empty, form.Size);
        shot.Save(Path.Combine(folder, SafeYtzFileName(name) + ".png"), System.Drawing.Imaging.ImageFormat.Png);

        report.AppendLine((found.Count == 0 ? "PASS  " : "FAIL  ") + name);
        foreach (string line in found) report.AppendLine("      " + line);
        return found.Count;
    }

    private static string SafeYtzFileName(string name)
    {
        var sb = new StringBuilder();
        foreach (char ch in name) sb.Append(Path.GetInvalidFileNameChars().Contains(ch) || ch == '&' ? '_' : ch);
        return sb.ToString();
    }

    private List<string> AuditYtzPage(TabPage page)
    {
        var found = new List<string>();

        if (page.VerticalScroll.Visible || page.HorizontalScroll.Visible) found.Add("scrollbar on the page");
        if (page.DisplayRectangle.Height > page.ClientSize.Height + 1 || page.DisplayRectangle.Width > page.ClientSize.Width + 1)
        {
            found.Add("page content larger than the page (" + page.DisplayRectangle.Size + " > " + page.ClientSize + ")");
        }

        AuditYtzChildren(page, found, page.Name);
        return found;
    }

    private void AuditYtzChildren(Control parent, List<string> found, string path)
    {
        List<Control> kids = parent.Controls.Cast<Control>().Where(c => c.Visible && c.Dock == DockStyle.None && c.Width > 0 && c.Height > 0).ToList();
        Size area = parent.ClientSize;

        foreach (Control c in kids)
        {
            string id = path + "/" + YtzAuditName(c);

            // Clipped by the parent.
            if (parent is not TabPage || parent.Parent == tabMain)
            {
                if (c.Left < 0 || c.Top < 0 || c.Right > area.Width + 1 || c.Bottom > area.Height + 1)
                {
                    found.Add("clipped: " + id + " " + c.Bounds + " outside " + area);
                }
            }

            // Text wider than its control (single-line controls only).
            string text = c.Text ?? string.Empty;
            if (text.Length > 0 && !text.Contains('\n') && c is Label or CheckBox or ButtonBase && c is not RadioButton)
            {
                // Labels tall enough for several lines word-wrap: they need lines x width.
                int lines = c is Label ? Math.Max(1, c.Height / Math.Max(1, c.Font.Height)) : 1;
                int need = c is StrapCheckBox strap
                    ? strap.NeededWidth()
                    : TextRenderer.MeasureText(text, c.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width +
                      (c is CheckBox ? S(22) : c is ButtonBase ? S(12) : 0);
                int has = lines > 1 ? (int)(c.Width * lines * 0.92) : c.Width + S(2);
                if (need > has) found.Add("cut text: " + id + " needs " + need + " px, has " + c.Width + (lines > 1 ? " x " + lines + " lines" : string.Empty) + " (\"" + Shorten(text) + "\")");
            }
        }

        // Overlapping siblings.
        for (int i = 0; i < kids.Count; i++)
        {
            for (int j = i + 1; j < kids.Count; j++)
            {
                Rectangle x = Rectangle.Intersect(kids[i].Bounds, kids[j].Bounds);
                if (x.Width > 1 && x.Height > 1)
                {
                    found.Add("overlap: " + path + "/" + YtzAuditName(kids[i]) + " and " + YtzAuditName(kids[j]) + " (" + x.Width + " x " + x.Height + ")");
                }
            }
        }

        foreach (Control c in kids)
        {
            if (c.Controls.Count > 0 && c is not DataGridView and not NumericUpDown and not ComboBox and not TextBox)
            {
                AuditYtzChildren(c, found, path + "/" + YtzAuditName(c));
            }
        }
    }

    private static string YtzAuditName(Control c)
    {
        if (!string.IsNullOrEmpty(c.Name)) return c.Name;
        if (c is StrapCard card && card.Title.Length > 0) return "[" + card.Title + "]";
        string text = c.Text ?? string.Empty;
        return c.GetType().Name + (text.Length > 0 ? "(\"" + Shorten(text) + "\")" : string.Empty);
    }

    private static string Shorten(string text) => text.Length <= 48 ? text : text[..45] + "...";
}

