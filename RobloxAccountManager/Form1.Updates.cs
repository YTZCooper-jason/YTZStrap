// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;

namespace RobloxAccountManager;

/// <summary>
/// v1.3, reworked in v1.5: the About section's "Updates &amp; Install" and "License" pages, and
/// the update banner.
/// - Updates: the GitHub repository (YTZCooper-jason/YTZStrap unless the user sets another),
///   a start-up check and Check for Updates. A newer release never downloads or restarts
///   anything on its own: it shows the gold "New Update Available" banner across the top of
///   the window and a gold rim on this page; only "View &amp; Update" opens UpdateProgressForm.
/// - Installation: install a portable copy, re-create shortcuts, open the folder, and the
///   1-click Uninstall YTZStrap (InstallManager; Roblox is restored to vanilla first).
/// - License: the GPL-3.0 notice and the author credit that forks must keep.
/// </summary>
public partial class Form1
{
    private TabPage tabStrapUpdates = null!;
    private TabPage tabStrapLicense = null!;

    private StrapCard cardYtzUpdater = null!;
    private TextBox txtYtzUpdateRepo = null!;
    private CheckBox chkYtzUpdateOnStart = null!;
    private StrapButton btnYtzCheckUpdates = null!;
    private StrapButton btnYtzInstallUpdate = null!;
    private StrapButton btnYtzReleasesPage = null!;
    private Label lblYtzLatestVersion = null!;
    private Label lblYtzUpdateStatus = null!;

    private Label lblYtzInstallState = null!;
    private StrapButton btnYtzInstall = null!;
    private StrapButton btnYtzSourceCode = null!;

    private UpdateCheckResult? _ytzLastUpdate;
    private bool _ytzUpdateChecking;

    // ---- v1.5 update banner ----
    private Panel? pnlYtzUpdateBanner;
    private Label? lblYtzBannerText;
    private StrapButton? btnYtzBannerView;
    private StrapButton? btnYtzBannerLater;
    private string? _ytzBannerVersion;
    private string? _ytzBannerDismissed;

    private void BuildYtzUpdatePages()
    {
        BuildYtzUpdatesPage();
        BuildYtzLicensePage();
    }

    private string YtzUpdateRepository => UpdateManager.EffectiveRepository(_strapSettings.UpdateRepository);

    // =====================================================================
    // Updates & Install
    // =====================================================================

    private void BuildYtzUpdatesPage()
    {
        tabStrapUpdates = NewStrapPage("tabStrapUpdates", "Updates & Install");

        // ---- Updates ----
        cardYtzUpdater = NewStrapCard(tabStrapUpdates, "Updates",
            "Checks GitHub Releases for a newer " + AppBrand.Name + ". Nothing downloads or restarts until you choose View & Update.",
            new Rectangle(S(16), S(16), S(952), S(316)));
        StrapCard updater = cardYtzUpdater;

        AddStrapLabel(updater, "GitHub repository", 16, 70, 140, muted: true);
        txtYtzUpdateRepo = new TextBox
        {
            Location = new Point(S(160), S(66)),
            Width = S(420),
            Font = StrapFonts.Body,
            MaxLength = 200,
            PlaceholderText = UpdateManager.DefaultGitHubRepo + "  (default)"
        };
        StyleStrapInput(txtYtzUpdateRepo);
        updater.Controls.Add(txtYtzUpdateRepo);

        StrapButton save = AddStrapButton(updater, "Save", 592, 62, 100, StrapButton.ButtonKind.Secondary);
        btnYtzCheckUpdates = AddStrapButton(updater, "Check for Updates", 702, 62, 230);

        chkYtzUpdateOnStart = AddStrapCheck(updater,
            "Check for updates when " + AppBrand.Name + " starts (shows a banner; never downloads on its own)", 16, 110, 900);

        string[] keys = { "Installed version", "Latest release" };
        for (int i = 0; i < keys.Length; i++)
        {
            AddStrapLabel(updater, keys[i], 16, 148 + i * 28, 140, muted: true);
        }

        Label installed = AddStrapLabel(updater, AppBrand.WindowTitle + "  ·  " + Path.GetFileName(UpdateManager.ExecutablePath) + "  ·  " + (InstallManager.IsRunningInstalled ? "installed copy" : "portable copy"), 160, 148, 772);
        _strapTips?.SetToolTip(installed, UpdateManager.ExecutablePath);
        lblYtzLatestVersion = AddStrapLabel(updater, "Not checked yet", 160, 176, 772);
        lblYtzLatestVersion.Tag = "dynamic";

        lblYtzUpdateStatus = AddStrapLabel(updater, string.Empty, 16, 210, 916, muted: true, StrapFonts.Small, height: 36);
        lblYtzUpdateStatus.Tag = "dynamic";
        lblYtzUpdateStatus.UseMnemonic = false; // "View & Update", not "View  Update".

        btnYtzInstallUpdate = AddStrapButton(updater, "View & Update", 16, 258, 170);
        btnYtzReleasesPage = AddStrapButton(updater, "Open Releases Page", 196, 258, 180, StrapButton.ButtonKind.Secondary);
        AddStrapLabel(updater,
            "To publish: tag a GitHub release v" + NextVersionHint() + " and attach " + UpdateManager.ReleaseInstallerName(NextVersionHint()) +
            " (from dotnet publish -c Release).",
            392, 258, 540, muted: true, StrapFonts.Small, height: 36);
        btnYtzInstallUpdate.Enabled = false;

        save.Click += (_, _) => SaveYtzUpdateRepository(showStatus: true);
        txtYtzUpdateRepo.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            SaveYtzUpdateRepository(showStatus: true);
        };
        btnYtzCheckUpdates.Click += async (_, _) => await CheckYtzUpdatesAsync(manual: true);
        btnYtzInstallUpdate.Click += (_, _) => OpenYtzUpdateWindow();
        btnYtzReleasesPage.Click += (_, _) => UpdateManager.OpenUrl(UpdateManager.ReleasesPageUrl(YtzUpdateRepository));
        chkYtzUpdateOnStart.CheckedChanged += (_, _) =>
        {
            if (_strapLoadingUi) return;
            _strapSettings.CheckUpdatesOnStartup = chkYtzUpdateOnStart.Checked;
            SaveStrapSettings();
        };

        _strapTips?.SetToolTip(txtYtzUpdateRepo,
            "Where updates come from. Leave it empty for the official " + UpdateManager.DefaultGitHubRepo + ". Drafts and pre-releases are skipped.");
        _strapTips?.SetToolTip(btnYtzInstallUpdate,
            "Opens the update window: release notes, then download with progress, SHA-256 verification, and Launch Now or Launch Later.");

        // ---- Installation ----
        StrapCard install = NewStrapCard(tabStrapUpdates, "Installation",
            "Per-user install in %LocalAppData%\\" + AppBrand.Name + " with Start Menu and Desktop shortcuts (no admin needed).",
            new Rectangle(S(16), S(344), S(952), S(196)));

        lblYtzInstallState = AddStrapLabel(install, InstallManager.DescribeInstallState(), 16, 66, 916);
        lblYtzInstallState.Tag = "dynamic";
        AddStrapLabel(install,
            "Uninstall first puts Roblox back to vanilla (mods, skybox, UI tint and FastFlags), gives roblox-player: back to Roblox, " +
            "then removes the shortcuts, the Apps && features entry and " + AppBrand.ExeName + ". Your accounts are kept unless you choose otherwise.",
            16, 94, 916, muted: true, StrapFonts.Small, height: 36);

        btnYtzInstall = AddStrapButton(install, "Install " + AppBrand.Name, 16, 140, 180);
        StrapButton openFolder = AddStrapButton(install, "Open Folder", 206, 140, 150, StrapButton.ButtonKind.Secondary);
        StrapButton shortcuts = AddStrapButton(install, "Re-create Shortcuts", 366, 140, 180, StrapButton.ButtonKind.Secondary);
        StrapButton uninstall = AddStrapButton(install, "Uninstall " + AppBrand.Name, 742, 140, 190, StrapButton.ButtonKind.Danger);

        btnYtzInstall.Visible = !InstallManager.IsRunningInstalled;
        btnYtzInstall.Click += (_, _) => InstallYtzFromApp();
        openFolder.Click += (_, _) => OpenYtzFolder(InstallManager.CurrentFolder);
        shortcuts.Click += (_, _) => lblStatus.Text = InstallManager.RecreateShortcuts();
        uninstall.Click += (_, _) => UninstallYtzFromApp();
    }

    private static string NextVersionHint()
    {
        Version current = UpdateManager.CurrentVersion;
        return current.Major + "." + (current.Minor + 1);
    }

    private void LoadYtzUpdateSettingsIntoUi()
    {
        if (txtYtzUpdateRepo == null) return;

        bool loading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            txtYtzUpdateRepo.Text = YtzUpdateRepository;
            chkYtzUpdateOnStart.Checked = _strapSettings.CheckUpdatesOnStartup;
        }
        finally
        {
            _strapLoadingUi = loading;
        }

        RefreshYtzUpdatesPage();
    }

    /// <summary>Saves the slug when it is valid (empty = the official repository). Returns false when it is not a GitHub repository.</summary>
    private bool SaveYtzUpdateRepository(bool showStatus)
    {
        string text = txtYtzUpdateRepo.Text.Trim();
        string? repo = text.Length == 0 ? UpdateManager.DefaultGitHubRepo : UpdateManager.NormalizeRepository(text);

        if (repo == null)
        {
            SetYtzUpdateStatus("That is not a GitHub repository. Use owner/repo, for example " + UpdateManager.DefaultGitHubRepo + ".", StrapPalette.Coral);
            return false;
        }

        if (!string.Equals(YtzUpdateRepository, repo, StringComparison.OrdinalIgnoreCase))
        {
            _strapSettings.SkippedUpdateVersion = string.Empty;
            _ytzLastUpdate = null;
        }

        _strapSettings.UpdateRepository = repo;
        SaveStrapSettings();
        txtYtzUpdateRepo.Text = repo;

        if (showStatus)
        {
            SetYtzUpdateStatus(string.Equals(repo, UpdateManager.DefaultGitHubRepo, StringComparison.OrdinalIgnoreCase)
                ? "Saved: updates come from the official github.com/" + repo + "."
                : "Saved: updates come from github.com/" + repo + ".", StrapPalette.Emerald);
        }

        RefreshYtzUpdatesPage();
        return true;
    }

    private void SetYtzUpdateStatus(string text, Color color, bool emphasis = false)
    {
        if (lblYtzUpdateStatus == null || lblYtzUpdateStatus.IsDisposed) return;
        lblYtzUpdateStatus.Text = text;
        lblYtzUpdateStatus.ForeColor = color;
        lblYtzUpdateStatus.Font = emphasis ? StrapFonts.BodySemibold : StrapFonts.Small;
    }

    private void RefreshYtzUpdatesPage()
    {
        if (lblYtzInstallState == null) return;

        StagedUpdate? staged = UpdateManager.FindStaged();
        bool available = _ytzLastUpdate is { UpdateAvailable: true, AssetUrl: not null } || staged != null;

        btnYtzCheckUpdates.Enabled = !_ytzUpdateChecking;
        btnYtzInstallUpdate.Enabled = available && !_ytzUpdateChecking;
        cardYtzUpdater.Highlight = available ? StrapPalette.DefaultAccent : Color.Empty;

        if (_ytzLastUpdate == null && staged == null)
        {
            lblYtzLatestVersion.Text = "Not checked yet";
        }

        if (lblYtzUpdateStatus.Text.Length == 0)
        {
            SetYtzUpdateStatus("Updates come from github.com/" + YtzUpdateRepository + ". Press Check for Updates to look for a newer release.", StrapPalette.Muted);
        }

        lblYtzInstallState.Text = InstallManager.DescribeInstallState();
        btnYtzInstall.Visible = !InstallManager.IsRunningInstalled;
    }

    /// <summary>Runs the GitHub check. manual: from the button (always reports). Never downloads anything.</summary>
    private async Task CheckYtzUpdatesAsync(bool manual)
    {
        if (_ytzUpdateChecking) return;

        if (manual && txtYtzUpdateRepo != null && !string.Equals(txtYtzUpdateRepo.Text.Trim(), YtzUpdateRepository, StringComparison.OrdinalIgnoreCase))
        {
            if (!SaveYtzUpdateRepository(showStatus: false)) return;
        }

        _ytzUpdateChecking = true;
        if (manual) SetYtzUpdateStatus("Checking GitHub Releases (github.com/" + YtzUpdateRepository + ")...", StrapPalette.Text);
        RefreshYtzUpdatesPage();

        UpdateCheckResult result;
        try
        {
            // v3.0 Privacy Mode refuses the automatic check; a check you start yourself goes through.
            using IDisposable? allowed = manual ? PrivacyMode.AllowManualUpdateCheck() : null;
            result = await UpdateManager.CheckAsync(_strapSettings.UpdateRepository);
        }
        finally
        {
            _ytzUpdateChecking = false;
        }

        if (IsDisposed) return;

        _ytzLastUpdate = result;
        bool offer = result is { UpdateAvailable: true, AssetUrl: not null };

        if (result.Success)
        {
            lblYtzLatestVersion.Text = "v" + result.LatestVersion +
                                       (result.PublishedAt is DateTimeOffset at ? "  ·  " + at.ToLocalTime().ToString("d MMM yyyy") : string.Empty) +
                                       (result.UpdateAvailable ? "  ·  newer" : "  ·  up to date");
            if (offer)
            {
                SetYtzUpdateStatus("New Update Available: " + AppBrand.Name + " v" + result.LatestVersion + " is ready. Press View & Update to see what's new.",
                    StrapPalette.DefaultAccent, emphasis: true);
            }
            else
            {
                SetYtzUpdateStatus(result.Message, result.UpdateAvailable ? StrapPalette.Amber : StrapPalette.Emerald);
            }
        }
        else
        {
            lblYtzLatestVersion.Text = "Unknown";
            SetYtzUpdateStatus(result.Message, manual ? StrapPalette.Coral : StrapPalette.Muted);
        }

        RefreshYtzUpdatesPage();

        if (!offer) return;

        // The start-up check stays quiet about a version the user chose to skip.
        if (!manual && string.Equals(_strapSettings.SkippedUpdateVersion, result.LatestVersion, StringComparison.Ordinal)) return;

        if (manual) _ytzBannerDismissed = null;
        ShowYtzUpdateBanner(result.LatestVersion!);

        if (!manual && (_hiddenInTray || !Visible || WindowState == FormWindowState.Minimized))
        {
            try
            {
                trayIcon.ShowBalloonTip(8000, AppBrand.Name + " update",
                    "New Update Available: " + AppBrand.Name + " v" + result.LatestVersion + " is ready. Open " + AppBrand.Name + " to view and update.", ToolTipIcon.Info);
            }
            catch
            {
                // Balloons are best effort.
            }
        }
    }

    /// <summary>"View &amp; Update" (banner or About page): the only way an update is downloaded or launched.</summary>
    private void OpenYtzUpdateWindow()
    {
        StagedUpdate? staged = UpdateManager.FindStaged();
        UpdateCheckResult? release = _ytzLastUpdate is { UpdateAvailable: true, AssetUrl: not null } r ? r : null;

        // A release newer than the staged one wins; the staged one is used when it is the newest.
        if (release != null && staged != null &&
            UpdateManager.ParseVersion(staged.Version) < UpdateManager.ParseVersion(release.LatestVersion))
        {
            staged = null;
        }

        if (release == null && staged == null)
        {
            SetYtzUpdateStatus("No update is waiting. Press Check for Updates.", StrapPalette.Muted);
            HideYtzUpdateBanner();
            return;
        }

        (UpdateProgressForm.Outcome outcome, string? message) = UpdateProgressForm.Show(this, release, staged);
        string version = release?.LatestVersion ?? staged?.Version ?? string.Empty;

        switch (outcome)
        {
            case UpdateProgressForm.Outcome.Launched:
                // The new exe is in place and starting; it waits for this process to exit.
                lblStatus.Text = message ?? "Starting " + AppBrand.Name + " v" + version + "...";
                trayIcon.Visible = false;
                Close();
                return;

            case UpdateProgressForm.Outcome.Staged:
                SetYtzUpdateStatus(AppBrand.Name + " v" + version + " is downloaded, verified and staged. Launch it from View & Update when you are ready.",
                    StrapPalette.DefaultAccent, emphasis: true);
                _ytzBannerDismissed = null;
                ShowYtzUpdateBanner(version);
                break;

            case UpdateProgressForm.Outcome.Skipped:
                _strapSettings.SkippedUpdateVersion = version;
                SaveStrapSettings();
                if (staged != null) UpdateManager.DiscardStaged();
                _ytzLastUpdate = null;
                HideYtzUpdateBanner();
                SetYtzUpdateStatus("v" + version + " skipped: the start-up check will not offer it again.", StrapPalette.Muted);
                break;
        }

        if (!string.IsNullOrEmpty(message) && outcome != UpdateProgressForm.Outcome.Launched) lblStatus.Text = message;
        RefreshYtzUpdatesPage();
    }

    /// <summary>Start-up: a staged update shows the banner at once; the GitHub check runs a few seconds later (never during automated runs).</summary>
    private void StartYtzUpdateCheckOnStartup()
    {
        LoadYtzUpdateSettingsIntoUi();

        if (StartupOptions.NoBackgroundTune || StartupOptions.LayoutAuditFolder != null) return;

        StagedUpdate? staged = UpdateManager.FindStaged();
        if (staged != null && !string.Equals(_strapSettings.SkippedUpdateVersion, staged.Version, StringComparison.Ordinal))
        {
            lblYtzLatestVersion.Text = "v" + staged.Version + "  ·  downloaded and staged";
            SetYtzUpdateStatus(AppBrand.Name + " v" + staged.Version + " is downloaded and verified. Press View & Update to launch it.",
                StrapPalette.DefaultAccent, emphasis: true);
            ShowYtzUpdateBanner(staged.Version);
            RefreshYtzUpdatesPage();
        }

        if (!_strapSettings.CheckUpdatesOnStartup) return;

        var timer = new System.Windows.Forms.Timer(components) { Interval = 6000 };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!IsDisposed) await CheckYtzUpdatesAsync(manual: false);
        };
        timer.Start();
    }

    // =====================================================================
    // v1.5: the gold "New Update Available" banner across the top of the window
    // =====================================================================

    /// <summary>The page header's color: gold-tinted while the update banner is up.</summary>
    private Color YtzHeaderBackColor => pnlYtzUpdateBanner is { Visible: true } ? YtzBannerBackColor : StrapPalette.Base;

    private static Color YtzBannerBackColor => StrapPalette.Blend(StrapPalette.Base, StrapPalette.DefaultAccent, 0.13f);

    /// <summary>
    /// The banner lives in the page header row (where the page title is), so showing it never
    /// changes the size of the pages: no page gets a scrollbar, whatever the screen size. The
    /// whole header turns gold-tinted and the sub-page switcher stays usable on the right.
    /// </summary>
    private void BuildYtzUpdateBanner()
    {
        if (pnlYtzUpdateBanner != null || pnlStrapHeader == null) return;

        Color gold = StrapPalette.DefaultAccent;
        var banner = new Panel
        {
            Name = "pnlYtzUpdateBanner",
            BackColor = YtzBannerBackColor,
            Visible = false
        };
        StrapUi.EnableDoubleBuffering(banner);
        banner.Paint += (_, pe) =>
        {
            Graphics g = pe.Graphics;
            StrapUi.HighQuality(g);
            using (var bar = new SolidBrush(gold)) g.FillRectangle(bar, 0, 0, S(4), banner.Height);

            // An up-arrow badge.
            var circle = new RectangleF(S(18), (banner.Height - S(24)) / 2f, S(24), S(24));
            using (var fill = new SolidBrush(gold)) g.FillEllipse(fill, circle);
            using var pen = new Pen(StrapPalette.Obsidian, S(2)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            float cx = circle.X + circle.Width / 2f, top = circle.Y + S(6), bottom = circle.Bottom - S(6);
            g.DrawLine(pen, cx, bottom, cx, top);
            g.DrawLine(pen, cx - S(5), top + S(5), cx, top);
            g.DrawLine(pen, cx + S(5), top + S(5), cx, top);
        };

        lblYtzBannerText = new Label
        {
            AutoSize = false,
            Font = StrapFonts.BodySemibold,
            ForeColor = StrapPalette.HighlightFor(gold),
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
            AutoEllipsis = true,
            Tag = "dynamic"
        };
        btnYtzBannerView = new StrapButton { Name = "btnYtzBannerView", Text = "View & Update", Kind = StrapButton.ButtonKind.Primary, Size = new Size(S(128), S(30)) };
        btnYtzBannerLater = new StrapButton { Name = "btnYtzBannerLater", Text = "Later", Kind = StrapButton.ButtonKind.Secondary, Size = new Size(S(72), S(30)) };
        btnYtzBannerView.Click += (_, _) => OpenYtzUpdateWindow();
        btnYtzBannerLater.Click += (_, _) =>
        {
            _ytzBannerDismissed = _ytzBannerVersion;
            HideYtzUpdateBanner();
            lblStatus.Text = "Update banner hidden. The update stays on About > Updates & Install.";
        };

        banner.Controls.Add(lblYtzBannerText);
        banner.Controls.Add(btnYtzBannerView);
        banner.Controls.Add(btnYtzBannerLater);

        pnlStrapHeader.Controls.Add(banner);
        banner.BringToFront(); // Over the page title; the sub-page switcher is never covered.
        pnlYtzUpdateBanner = banner;
        _strapTips?.SetToolTip(btnYtzBannerView, "Release notes, then download with progress and SHA-256 verification. Nothing changes until you choose Launch.");
    }

    private void LayoutYtzUpdateBanner()
    {
        if (pnlYtzUpdateBanner == null || lblYtzBannerText == null || btnYtzBannerView == null || btnYtzBannerLater == null) return;
        if (pnlStrapHeader == null || segStrapSubNav == null) return;

        int width = segStrapSubNav.Visible ? segStrapSubNav.Left - S(16) : pnlStrapHeader.Width;
        int height = pnlStrapHeader.Height - 1; // The header's bottom border stays visible.
        pnlYtzUpdateBanner.SetBounds(0, 0, Math.Max(S(120), width), height);

        // The longest wording that fits next to the buttons.
        string version = _ytzBannerVersion ?? "?";
        int left = S(52);
        int buttons = btnYtzBannerView.Width + S(8) + btnYtzBannerLater.Width;
        int room = Math.Max(S(60), pnlYtzUpdateBanner.Width - left - buttons - S(24));
        string[] wordings =
        {
            "New Update Available: " + AppBrand.Name + " v" + version + " is ready —",
            "Update Available: " + AppBrand.Name + " v" + version + " —",
            AppBrand.Name + " v" + version + " is ready —",
            "v" + version + " is ready —"
        };

        string text = wordings[^1];
        int textWidth = 0;
        foreach (string candidate in wordings)
        {
            textWidth = TextRenderer.MeasureText(candidate, lblYtzBannerText.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(4);
            text = candidate;
            if (textWidth <= room) break;
        }

        textWidth = Math.Min(textWidth, room);
        lblYtzBannerText.Text = text;
        lblYtzBannerText.SetBounds(left, 0, textWidth, height);
        _strapTips?.SetToolTip(lblYtzBannerText, text == wordings[0] ? null : wordings[0].TrimEnd(' ', '—')); // Only when shortened.
        btnYtzBannerView.Location = new Point(left + textWidth + S(8), (height - btnYtzBannerView.Height) / 2);
        btnYtzBannerLater.Location = new Point(btnYtzBannerView.Right + S(8), (height - btnYtzBannerLater.Height) / 2);
    }

    /// <summary>Shows the gold banner (unless "Later" hid it for this version).</summary>
    private void ShowYtzUpdateBanner(string version)
    {
        BuildYtzUpdateBanner();
        if (pnlYtzUpdateBanner == null) return;
        if (string.Equals(_ytzBannerDismissed, version, StringComparison.Ordinal)) return;

        _ytzBannerVersion = version;
        pnlYtzUpdateBanner.BackColor = YtzBannerBackColor;
        pnlYtzUpdateBanner.Visible = true;
        pnlYtzUpdateBanner.BringToFront();
        pnlStrapHeader.BackColor = YtzHeaderBackColor;
        LayoutYtzUpdateBanner();
        pnlStrapHeader.Invalidate(true);
    }

    private void HideYtzUpdateBanner()
    {
        if (pnlYtzUpdateBanner == null || !pnlYtzUpdateBanner.Visible) return;

        pnlYtzUpdateBanner.Visible = false;
        pnlStrapHeader.BackColor = YtzHeaderBackColor;
        pnlStrapHeader.Invalidate(true);
    }

    // =====================================================================
    // Install / uninstall from the app
    // =====================================================================

    private void InstallYtzFromApp()
    {
        if (InstallManager.IsRunningInstalled) return;

        InstallerDialog.Outcome outcome = InstallerDialog.Run(InstallManager.CurrentFolderHasData, this);
        RefreshYtzUpdatesPage();
        if (outcome != InstallerDialog.Outcome.Installed) return;

        // "Launch YTZStrap vX.Y": the installed copy is starting and waits for this process to exit.
        trayIcon.Visible = false;
        Close();
    }

    private void UninstallYtzFromApp()
    {
        bool? deleteData = UninstallDialog.Ask(this);
        if (deleteData == null) return;

        if (!InstallManager.StartUninstaller(deleteData.Value, out string message))
        {
            lblStatus.Text = message;
            MessageBox.Show(this, message, AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // The uninstaller waits for this process to exit, so nothing re-applies mods or
        // FastFlags while Roblox is being restored.
        lblStatus.Text = message;
        trayIcon.Visible = false;
        Close();
    }

    private void OpenYtzFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not open the folder: " + ex.Message;
        }
    }

    // =====================================================================
    // License
    // =====================================================================

    private void BuildYtzLicensePage()
    {
        tabStrapLicense = NewStrapPage("tabStrapLicense", "License");

        StrapCard card = NewStrapCard(tabStrapLicense, "License & Credit",
            AppBrand.LicenseName + " (" + AppBrand.License + ")",
            new Rectangle(S(16), S(16), S(952), S(452)));

        Label credit = AddStrapLabel(card, AppBrand.Name + "  ·  " + AppBrand.Credit, 16, 64, 916, muted: false, StrapFonts.CardTitle);
        credit.Tag = "dynamic";
        credit.ForeColor = StrapPalette.Accent;
        StrapPalette.AccentChanged += (_, _) =>
        {
            if (!credit.IsDisposed) credit.ForeColor = StrapPalette.Accent;
        };

        AddStrapLabel(card, AppBrand.LicenseNotice.Replace("&", "&&"), 16, 98, 916, muted: false, StrapFonts.Body, height: 290);

        StrapButton gpl = AddStrapButton(card, "Read the GPL-3.0", 16, 398, 180, StrapButton.ButtonKind.Secondary);
        btnYtzSourceCode = AddStrapButton(card, "Source Code on GitHub", 206, 398, 200, StrapButton.ButtonKind.Secondary);
        AddStrapLabel(card, "github.com/" + UpdateManager.DefaultGitHubRepo + " (or the repository set on Updates && Install).", 418, 406, 514, muted: true, StrapFonts.Small);

        gpl.Click += (_, _) => UpdateManager.OpenUrl(AppBrand.LicenseUrl);
        btnYtzSourceCode.Click += (_, _) => UpdateManager.OpenUrl(UpdateManager.RepositoryUrl(YtzUpdateRepository));
    }
}
