// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.8 / v2.9 "Launch Method" page (Appearance > Launch Method): YTZStrap Enhanced Launch, the
/// RobloxPlayerBeta Launch or the Standard Roblox Launch, what each one does, its impact, the
/// Launch Compatibility Matrix (feature differences before switching), the recommended method and
/// the way back to the default. Display only.
/// </summary>
public sealed class LaunchMethodControl : GamingDashboardBase
{
    // v3.0: the matrix gained the Experience row and three rows; Restore became the RobloxPlayerBeta
    // Launch Mode card (its facts are in the Restore Default tooltip).
    private const int RowAHeight = 180;
    private const int RowBHeight = 286;
    private const int RowCHeight = 110;
    private const double FeatureShare = 0.25;
    private const int MatrixPitch = 20;
    private const int ExperienceHeight = 36;

    private readonly StrapCard _methodCard;
    private readonly StrapCard _compatCard;
    private readonly StrapCard _recommendCard;
    private readonly StrapCard _modeCard;

    private readonly StrapSegmented _segMethod;
    private readonly StrapSegmented _segMode;
    private readonly Label[] _modeLines;
    private readonly string[] _modeText =
    {
        "Compatibility: Roblox runs as it started (no branding, tuning or edits)",
        "+ Tuning: keeps tuning; still no branding or Fullscreen edit"
    };
    private readonly Row[] _methodRows;
    private readonly Row[] _recommendRows;
    private readonly StrapButton _btnValidate;
    private readonly StrapButton _btnRestore;
    private readonly StrapButton _btnRegister; // v3.0 handler ownership: shown only when another copy owns roblox-player:
    private string _currentText = string.Empty;
    private Color? _currentColor;
    private string _currentTip = string.Empty;
    private readonly Label[][] _compat;
    private readonly Label[] _compatHeader;
    private readonly string[] _headerText = { "Feature", "Enhanced", "RobloxPlayerBeta", "Standard" };
    private bool _loading;

    public event EventHandler<string>? MethodSelected;
    public event EventHandler? ValidateRequested;
    public event EventHandler? RestoreDefaultRequested;

    /// <summary>v3.0: [Register This Version]: make roblox-player: links open this copy.</summary>
    public event EventHandler? RegisterHandlerRequested;

    /// <summary>v3.0: LaunchMethods.ModeCompatibility or ModeTuning.</summary>
    public event EventHandler<string>? PlayerBetaModeSelected;

    public LaunchMethodControl()
    {
        _methodCard = AddCard("Launch Method", "Choose how Roblox starts. Changes nothing in Roblox or Windows until the next launch");
        _compatCard = AddCard("Launch Compatibility Matrix", string.Empty);
        _recommendCard = AddCard("Recommended for This PC", string.Empty);
        _modeCard = AddCard("RobloxPlayerBeta Launch Mode", string.Empty);

        _segMode = new StrapSegmented { Name = "segPlayerBetaMode", TabIndex = 3 };
        _segMode.SetItems(LaunchMethods.PlayerBetaModes.Select(LaunchMethods.ModeChoiceName), 0);
        _segMode.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            PlayerBetaModeSelected?.Invoke(this, LaunchMethods.PlayerBetaModes[Math.Clamp(_segMode.SelectedIndex, 0, LaunchMethods.PlayerBetaModes.Count - 1)]);
        };
        Tips.SetToolTip(_segMode, "Only for the RobloxPlayerBeta Launch.\nCompatibility Mode: " + LaunchMethods.ModeSummary(false) +
                                  "\nCompatibility + Tuning: " + LaunchMethods.ModeSummary(true));
        _modeCard.Controls.Add(_segMode);
        _modeLines = _modeText.Select((text, i) =>
        {
            Label l = NewLabel(text, StrapFonts.Small, "dynamic");
            Tips.SetToolTip(l, string.Join("\n", LaunchMethods.Differences(LaunchMethods.PlayerBeta, i == 1)));
            _modeCard.Controls.Add(l);
            return l;
        }).ToArray();

        _segMethod = new StrapSegmented { Name = "segLaunchMethod", TabIndex = 0 };
        _segMethod.SetItems(LaunchMethods.All.Select(LaunchMethods.ChoiceName), 0);
        _segMethod.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            MethodSelected?.Invoke(this, LaunchMethods.All[Math.Clamp(_segMethod.SelectedIndex, 0, LaunchMethods.All.Count - 1)]);
        };
        Tips.SetToolTip(_segMethod, string.Join("\n", LaunchMethods.All.Select(m => LaunchMethods.DisplayName(m) + ": " + LaunchMethods.Summary(m))));
        _methodCard.Controls.Add(_segMethod);

        _methodRows = new[] { "Current Launch Method", "What It Does", "Impact" }.Select(n => AddRow(_methodCard, n)).ToArray();
        _recommendRows = new[] { "Recommended", "Reason" }.Select(n => AddRow(_recommendCard, n)).ToArray();

        _btnValidate = new StrapButton { Name = "btnLaunchValidate", Text = "Validate", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 1 };
        _btnValidate.Click += (_, _) => ValidateRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnValidate, "Checks the Roblox installation, the launch target and path, browser links, third-party tools and running clients. Starts nothing.");
        _btnRestore = new StrapButton { Name = "btnLaunchRestore", Text = "Restore Default", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 2 };
        _btnRestore.Click += (_, _) => RestoreDefaultRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnRestore, "Back to " + LaunchMethods.DisplayName(LaunchMethods.Enhanced) + ", the behavior of every earlier version.\n" +
                                     "Saved in StrapData\\" + StrapSettings.FileName + "; backed up by Config Backup (Engine & FastFlags).");
        _methodCard.Controls.Add(_btnValidate);
        _methodCard.Controls.Add(_btnRestore);
        _btnRegister = new StrapButton { Name = "btnLaunchRegisterHandler", Text = "Register This Version", Kind = StrapButton.ButtonKind.Primary, TabIndex = 4, Visible = false };
        _btnRegister.Click += (_, _) => RegisterHandlerRequested?.Invoke(this, EventArgs.Empty);
        _methodCard.Controls.Add(_btnRegister);

        _compatHeader = _headerText.Select(t =>
        {
            Label l = NewLabel(t, StrapFonts.Small, "muted");
            _compatCard.Controls.Add(l);
            return l;
        }).ToArray();
        _compat = LaunchMethods.Compatibility.Select(f =>
        {
            bool experience = f == LaunchMethods.Compatibility[0]; // v3.0: two lines, wraps
            Font valueFont = experience ? StrapFonts.Small : StrapFonts.BodySemibold;
            Label[] row =
            {
                NewLabel(f.Feature, experience ? StrapFonts.BodySemibold : StrapFonts.Body, "text"),
                NewLabel(f.Enhanced, valueFont, "dynamic"),
                NewLabel(f.PlayerBeta, valueFont, "dynamic"),
                NewLabel(f.Standard, valueFont, "dynamic")
            };
            row[1].ForeColor = SupportColor(f.EnhancedSupport);
            row[2].ForeColor = SupportColor(f.PlayerBetaSupport);
            row[3].ForeColor = SupportColor(f.StandardSupport);
            Tips.SetToolTip(row[0], f.Feature + "\nEnhanced: " + f.Enhanced + "\nRobloxPlayerBeta: " + f.PlayerBeta + "\nStandard: " + f.Standard);
            foreach (Label l in row) _compatCard.Controls.Add(l);
            return row;
        }).ToArray();

        LayoutPage();
    }

    private static Color SupportColor(FeatureSupport s) => s switch
    {
        FeatureSupport.Full => StrapPalette.Emerald,
        FeatureSupport.Partial => StrapPalette.Blue,
        _ => StrapPalette.Amber
    };

    public void ShowMethod(string method, LaunchMethodValidation validation, LaunchRecommendation recommendation, string migrationNote, string playerBetaMode)
    {
        bool tuning = LaunchMethods.IsTuningMode(playerBetaMode);
        _loading = true;
        try
        {
            _segMethod.SetSelectedSilently(LaunchMethods.IndexOf(method));
            _segMode.SetSelectedSilently(tuning ? 1 : 0);
        }
        finally
        {
            _loading = false;
        }

        bool enhanced = LaunchMethods.IsEnhanced(method);
        bool playerBeta = LaunchMethods.IsPlayerBeta(method);
        string differences = "What differs from a normal Roblox start:\n" + string.Join("\n", LaunchMethods.Differences(method, tuning));
        _currentText = LaunchMethods.DisplayName(method) + (enhanced ? "  ·  default" : migrationNote.Length > 0 ? "  ·  migrated" : string.Empty) +
                       (playerBeta ? "  ·  " + LaunchMethods.ModeName(method, tuning) : string.Empty) + "  ·  " + validation.Status.ToLowerInvariant();
        _currentColor = !validation.Ready ? StrapPalette.Coral : enhanced ? StrapPalette.Emerald : StrapPalette.Blue;
        _currentTip = (migrationNote.Length > 0 ? "Migrated from " + migrationNote + ".\n" : string.Empty) + "Validation: " + validation.Status + " · " + validation.Detail;
        SetRow(_methodRows[0], _currentText, _currentColor, _currentTip);
        SetRow(_methodRows[1], LaunchMethods.Summary(method), null, LaunchMethods.Summary(method) + "\n\n" + differences);
        SetRow(_methodRows[2], LaunchMethods.Impact(method, tuning), enhanced ? StrapPalette.Emerald : StrapPalette.Blue, differences);

        SetRow(_recommendRows[0], LaunchMethods.DisplayName(recommendation.Recommended) + (recommendation.Differs ? "  ·  differs from current" : "  ·  current"),
            recommendation.Differs ? StrapPalette.Amber : StrapPalette.Emerald, recommendation.Reason + "\n" + recommendation.Detail);
        SetRow(_recommendRows[1], recommendation.Reason, recommendation.Differs ? StrapPalette.Amber : null, recommendation.Reason + "\n" + recommendation.Detail);
        _btnRestore.Enabled = !enhanced;

        // v3.0 RobloxPlayerBeta Launch Mode: the active line is bright; it applies only to that method.
        for (int i = 0; i < _modeLines.Length; i++) _modeLines[i].ForeColor = (i == 1) == tuning ? (playerBeta ? StrapPalette.Text : StrapPalette.Muted) : StrapPalette.Muted;

        // The matrix colors (set again here: a theme change repaints the labels' text color).
        for (int i = 0; i < _compat.Length; i++)
        {
            LaunchFeature f = LaunchMethods.Compatibility[i];
            _compat[i][1].ForeColor = SupportColor(f.EnhancedSupport);
            _compat[i][2].ForeColor = SupportColor(f.PlayerBetaSupport);
            _compat[i][3].ForeColor = SupportColor(f.StandardSupport);
        }

        for (int i = 1; i < _compatHeader.Length; i++)
        {
            bool current = LaunchMethods.IndexOf(method) == i - 1;
            _compatHeader[i].ForeColor = current ? StrapPalette.Text : StrapPalette.Muted;
            _compatHeader[i].Font = current ? StrapFonts.BodySemibold : StrapFonts.Small;
        }

        LayoutPage();
    }

    /// <summary>
    /// v3.0 launch validation and handler ownership (call after ShowMethod): a Launch Method
    /// Mismatch turns the Current row coral; another copy or version owning roblox-player: shows
    /// [Register This Version] with every warning in its tooltip.
    /// </summary>
    public void ShowLaunchChecks(LaunchMethodMismatch? mismatch, HandlerOwnership handler)
    {
        string text = _currentText;
        Color? color = _currentColor;
        string tip = _currentTip;
        if (mismatch != null)
        {
            text = LaunchMethodMismatch.Title + "  ·  expected " + mismatch.Expected + ", actual " + mismatch.Actual;
            color = StrapPalette.Coral;
            tip = mismatch.Text + "\n\nLaunch of " + mismatch.Record.StartedUtc.ToLocalTime().ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture) + ": " +
                  (mismatch.Record.ExeName.Length > 0 ? mismatch.Record.ExeName + " in " + mismatch.Record.ExeFolder : "executable not recorded") + "\n\n" + tip;
        }
        else if (handler.Warn)
        {
            text += "  ·  ⚠ browser links: " + handler.Status.ToLowerInvariant();
            color = StrapPalette.Amber;
        }

        tip += "\n\nBrowser links (roblox-player:): " + handler.Status + "\n" + handler.Detail;
        SetRow(_methodRows[0], text, color, tip);

        _btnRegister.Visible = handler.Warn;
        Tips.SetToolTip(_btnRegister, string.Join("\n", handler.Warnings) +
                                      "\n\nMakes Play on Roblox.com open this copy (" + AppBrand.DisplayVersion + ") with this copy's launch method and settings. " +
                                      "Reversible: turning the bootstrapper off (Appearance) gives the links back to Roblox.");
        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_compat == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int half = (width - gap) / 2;

            int y = 0;
            _methodCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _compatCard.SetBounds(0, y, width, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _recommendCard.SetBounds(0, y, half, S(RowCHeight));
            _modeCard.SetBounds(half + gap, y, width - half - gap, S(RowCHeight));

            int registerWidth = TextRenderer.MeasureText(_btnRegister.Text, _btnRegister.Font).Width + S(36);
            int segRoom = _methodCard.Width - S(32) - (_btnRegister.Visible ? registerWidth + S(12) : 0);
            int segWidth = Math.Min(_segMethod.PreferredContentWidth(), segRoom);
            _segMethod.SetBounds(S(16), _methodCard.ContentTop, segWidth, S(32));
            _btnRegister.SetBounds(_methodCard.Width - S(16) - registerWidth, _methodCard.ContentTop, registerWidth, S(32));

            int buttonsTop = _methodCard.Height - S(14) - S(32);
            int restoreWidth = TextRenderer.MeasureText(_btnRestore.Text, _btnRestore.Font).Width + S(36);
            int validateWidth = Math.Max(S(110), TextRenderer.MeasureText(_btnValidate.Text, _btnValidate.Font).Width + S(36));
            _btnRestore.SetBounds(_methodCard.Width - S(16) - restoreWidth, buttonsTop, restoreWidth, S(32));
            _btnValidate.SetBounds(_btnRestore.Left - S(10) - validateWidth, buttonsTop, validateWidth, S(32));

            // Rows below the choice, left of the buttons on the last row.
            int rowsTop = _methodCard.ContentTop + S(38);
            int inner = _methodCard.Width - S(28);
            int nameWidth = (int)(inner * 0.22);
            for (int i = 0; i < _methodRows.Length; i++)
            {
                int ry = rowsTop + i * S(26);
                int valueRight = ry + S(26) > buttonsTop ? _btnValidate.Left - S(12) : S(14) + inner;
                _methodRows[i].Name.SetBounds(S(14), ry, nameWidth - S(6), S(26));
                Fit(_methodRows[i].Name, _methodRows[i].NameText);
                _methodRows[i].Value.SetBounds(S(14) + nameWidth, ry, valueRight - S(14) - nameWidth, S(26));
                Fit(_methodRows[i].Value, _methodRows[i].ValueText);
            }

            // Matrix: feature, then one column per method.
            int cInner = _compatCard.Width - S(32);
            int featureWidth = (int)(cInner * FeatureShare), methodWidth = (cInner - featureWidth) / 3;
            int cTop = _compatCard.ContentTop - S(4);
            void Place(Label[] row, int ry, int height)
            {
                row[0].SetBounds(S(16), ry, featureWidth - S(8), height);
                for (int k = 1; k < row.Length; k++) row[k].SetBounds(S(16) + featureWidth + (k - 1) * methodWidth, ry, methodWidth - S(8), height);
            }

            Place(_compatHeader, cTop, S(20));
            for (int k = 0; k < _compatHeader.Length; k++) Fit(_compatHeader[k], _headerText[k]);
            int ry0 = cTop + S(22);
            for (int i = 0; i < _compat.Length; i++)
            {
                LaunchFeature f = LaunchMethods.Compatibility[i];
                if (i == 0)
                {
                    // v3.0 Experience: two wrapped lines, never cut.
                    Place(_compat[0], ry0, S(ExperienceHeight));
                    Fit(_compat[0][0], f.Feature);
                    _compat[0][1].Text = f.Enhanced;
                    _compat[0][2].Text = f.PlayerBeta;
                    _compat[0][3].Text = f.Standard;
                    continue;
                }

                Place(_compat[i], ry0 + S(ExperienceHeight + 2) + (i - 1) * S(MatrixPitch), S(MatrixPitch));
                Fit(_compat[i][0], f.Feature);
                Fit(_compat[i][1], f.Enhanced);
                Fit(_compat[i][2], f.PlayerBeta);
                Fit(_compat[i][3], f.Standard);
            }

            LayoutRows(_recommendCard, _recommendRows, 24, 0.24);

            // v3.0 RobloxPlayerBeta Launch Mode: the choice and one line per mode.
            int mInner = _modeCard.Width - S(32);
            _segMode.SetBounds(S(16), _modeCard.ContentTop - S(4), Math.Min(_segMode.PreferredContentWidth(), mInner), S(28));
            int lineTop = _modeCard.ContentTop + S(28);
            int lineH = StrapFonts.Small.Height + S(2);
            for (int i = 0; i < _modeLines.Length; i++)
            {
                _modeLines[i].SetBounds(S(16), lineTop + i * lineH, mInner, lineH);
                Fit(_modeLines[i], _modeText[i]);
            }
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

/// <summary>
/// v2.9 "Compatibility" page (Appearance > Compatibility): Launch Validation (every check with its
/// repair), the Compatibility Fallback recommendation, the detected Roblox processes (process name,
/// launch method, expected compatibility) and the detected third-party tools. Display only.
/// </summary>
public sealed class LaunchCompatibilityControl : GamingDashboardBase
{
    private const int RowAHeight = 232;
    private const int RowBHeight = 172;
    private const int RowCHeight = 172;
    private const int CheckRows = 6;
    private const int ProcessRows = 3;
    private const int ToolRows = 4;
    private const int RepairRows = 4;

    private readonly StrapCard _validationCard;
    private readonly StrapCard _recommendCard;
    private readonly StrapCard _processCard;
    private readonly StrapCard _toolsCard;
    private readonly StrapCard _repairCard;

    private readonly (Label Dot, Label Name, Label Result)[] _checks = new (Label, Label, Label)[CheckRows];
    private readonly string[] _checkName = new string[CheckRows];
    private readonly string[] _checkResult = new string[CheckRows];
    private static readonly string[] RecommendCaptions = { "Recommended Launch Method", "Current Launch Method", "Reason For Recommendation" };
    private readonly (Label Caption, Label Value)[] _recommend;
    private readonly string[] _recommendText = { "--", "--", "--", string.Empty };
    private readonly Label _lblRecommendDetail;
    private readonly Label[] _processHeader;
    private readonly string[] _processHeaderText = { "Detected Process Name", "Detected Launch Method", "Expected Compatibility" };
    private readonly Label[][] _processes;
    private readonly string[][] _processText;
    private readonly Row[] _toolRows;
    private readonly Row[] _repairRows;
    private readonly StrapButton _btnValidate;
    private readonly StrapButton _btnUseRecommended;
    private string? _recommended;

    public event EventHandler? ValidateRequested;
    public event EventHandler<string>? UseRecommendedRequested;

    public LaunchCompatibilityControl()
    {
        _validationCard = AddCard("Launch Validation", "Installation, target, path, links, tools and clients. Starts nothing");
        _recommendCard = AddCard("Compatibility Recommendation", "Compatibility comes first");
        _processCard = AddCard("Detected Roblox Processes", "RobloxPlayerBeta.exe, Roblox Game Client and other safely detectable identities");
        _toolsCard = AddCard("Third-Party Tools", "Known FPS counters, monitors, overlays and scripts (names only)");
        _repairCard = AddCard("Repair Recommendations", "What to do for each problem found");

        for (int i = 0; i < CheckRows; i++)
        {
            _checks[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "muted"), NewLabel(string.Empty, StrapFonts.BodySemibold, "dynamic"));
            _checkName[i] = _checkResult[i] = string.Empty;
            _validationCard.Controls.Add(_checks[i].Dot);
            _validationCard.Controls.Add(_checks[i].Name);
            _validationCard.Controls.Add(_checks[i].Result);
        }

        _btnValidate = new StrapButton { Name = "btnCompatValidate", Text = "Validate", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 0 };
        _btnValidate.Click += (_, _) => ValidateRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnValidate, "Runs every launch check again and reads the running Roblox clients and tools. Starts and changes nothing.");
        _validationCard.Controls.Add(_btnValidate);

        _recommend = RecommendCaptions.Select((c, i) =>
        {
            (Label Caption, Label Value) pair = (NewLabel(c, StrapFonts.Small, "muted"), NewLabel("--", i == 2 ? StrapFonts.Body : StrapFonts.BodySemibold, "dynamic"));
            _recommendCard.Controls.Add(pair.Caption);
            _recommendCard.Controls.Add(pair.Value);
            return pair;
        }).ToArray();
        _lblRecommendDetail = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _recommendCard.Controls.Add(_lblRecommendDetail);
        _btnUseRecommended = new StrapButton { Name = "btnCompatUseRecommended", Text = "Use Recommended", Kind = StrapButton.ButtonKind.Primary, TabIndex = 1, Enabled = false };
        _btnUseRecommended.Click += (_, _) =>
        {
            if (_recommended != null) UseRecommendedRequested?.Invoke(this, _recommended);
        };
        Tips.SetToolTip(_btnUseRecommended, "Switches to the recommended launch method (you are asked first). Restore Default switches back.");
        _recommendCard.Controls.Add(_btnUseRecommended);

        _processHeader = _processHeaderText.Select(t =>
        {
            Label l = NewLabel(t, StrapFonts.Small, "muted");
            _processCard.Controls.Add(l);
            return l;
        }).ToArray();
        _processes = new Label[ProcessRows][];
        _processText = new string[ProcessRows][];
        for (int i = 0; i < ProcessRows; i++)
        {
            _processes[i] = new[] { NewLabel(string.Empty, StrapFonts.BodySemibold, "text"), NewLabel(string.Empty, StrapFonts.Body, "text"), NewLabel(string.Empty, StrapFonts.BodySemibold, "dynamic") };
            _processText[i] = new[] { string.Empty, string.Empty, string.Empty };
            foreach (Label l in _processes[i]) _processCard.Controls.Add(l);
        }

        _toolRows = Enumerable.Range(0, ToolRows).Select(_ => AddRow(_toolsCard, string.Empty)).ToArray();
        _repairRows = Enumerable.Range(0, RepairRows).Select(_ => AddRow(_repairCard, string.Empty)).ToArray();

        LayoutPage();
    }

    public void ShowState(LaunchValidationReport report, LaunchRecommendation recommendation, IReadOnlyList<RobloxProcessInfo> clients, IReadOnlyList<ThirdPartyTool> tools, bool processesRead)
    {
        if (IsDisposed) return;

        for (int i = 0; i < CheckRows; i++)
        {
            LaunchCheck? c = i < report.Checks.Count ? report.Checks[i] : null;
            _checkName[i] = c?.Name ?? string.Empty;
            _checkResult[i] = c?.Result ?? string.Empty;
            _checks[i].Dot.Text = c == null ? string.Empty : "●";
            _checks[i].Dot.ForeColor = c == null ? StrapPalette.Muted : c.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(c.Level);
            _checks[i].Result.ForeColor = c == null || c.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : c.Level == HealthLevel.Good ? StrapPalette.Text : LevelColor(c.Level);
            Tips.SetToolTip(_checks[i].Result, c == null ? string.Empty : c.Result + (c.Repair.Length > 0 && c.Level != HealthLevel.Good ? "\nRepair: " + c.Repair : string.Empty));
        }

        _validationCard.Subtitle = report.Summary.Status + " · " + LaunchMethods.DisplayName(report.Method);

        _recommended = recommendation.Differs ? recommendation.Recommended : null;
        _btnUseRecommended.Enabled = recommendation.Differs;
        _btnUseRecommended.Text = recommendation.Differs ? "Use Recommended" : "In Use";
        _recommendText[0] = LaunchMethods.DisplayName(recommendation.Recommended) + (recommendation.Recommended == LaunchMethods.Enhanced ? " (Recommended)" : string.Empty);
        _recommendText[1] = LaunchMethods.DisplayName(recommendation.Current) + (recommendation.Differs ? "  ·  differs" : "  ·  matches");
        _recommendText[2] = recommendation.Reason;
        _recommendText[3] = recommendation.Detail;
        _recommend[0].Value.ForeColor = recommendation.Differs ? StrapPalette.Amber : StrapPalette.Emerald;
        _recommend[1].Value.ForeColor = StrapPalette.Text;
        _recommend[2].Value.ForeColor = recommendation.Differs ? StrapPalette.Amber : StrapPalette.Text;
        foreach (var pair in _recommend) Tips.SetToolTip(pair.Value, recommendation.Reason + "\n" + recommendation.Detail);
        Tips.SetToolTip(_lblRecommendDetail, recommendation.Reason + "\n" + recommendation.Detail);

        for (int i = 0; i < ProcessRows; i++)
        {
            RobloxProcessInfo? p = i < clients.Count ? clients[i] : null;
            _processText[i][0] = p == null ? (i == 0 ? (processesRead ? "No Roblox client running" : "Not read in this mode") : string.Empty) : p.ProcessName + ".exe";
            _processText[i][1] = p?.MethodText ?? string.Empty;
            _processText[i][2] = p?.Compatibility ?? string.Empty;
            _processes[i][0].ForeColor = p == null ? StrapPalette.Muted : StrapPalette.Text;
            _processes[i][2].ForeColor = p == null ? StrapPalette.Muted : LevelColor(p.Level);
            Tips.SetToolTip(_processes[i][2], p == null ? string.Empty : "Process " + p.Pid + ": " + p.Compatibility);
        }

        _processCard.Subtitle = clients.Count > ProcessRows ? clients.Count + " clients running · first " + ProcessRows + " shown"
            : "RobloxPlayerBeta.exe, Roblox Game Client and other safely detectable identities";

        for (int i = 0; i < ToolRows; i++)
        {
            ThirdPartyTool? t = i < tools.Count ? tools[i] : null;
            _toolRows[i].NameText = t?.Name ?? (i == 0 ? "None detected" : string.Empty);
            SetRow(_toolRows[i], t == null ? string.Empty : t.Kind + (t.NeedsPlayerBetaName ? " · finds RobloxPlayerBeta.exe" : " · any client"),
                t == null ? StrapPalette.Muted : t.NeedsPlayerBetaName ? StrapPalette.Blue : null);
        }

        if (tools.Count > ToolRows) _toolRows[ToolRows - 1].NameText = "+" + (tools.Count - ToolRows + 1) + " more";

        IReadOnlyList<LaunchCheck> repairs = report.Repairs;
        for (int i = 0; i < RepairRows; i++)
        {
            LaunchCheck? r = i < repairs.Count ? repairs[i] : null;
            _repairRows[i].NameText = r?.Name ?? (i == 0 ? "Nothing to repair" : string.Empty);
            SetRow(_repairRows[i], r?.Repair ?? string.Empty, r == null ? StrapPalette.Muted : LevelColor(r.Level), r == null ? null : r.Result + "\n" + r.Repair);
        }

        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_repairRows == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int half = (width - gap) / 2;
            int left = (width - gap) * 505 / 940;

            int y = 0;
            _validationCard.SetBounds(0, y, left, S(RowAHeight));
            _recommendCard.SetBounds(left + gap, y, width - left - gap, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _processCard.SetBounds(0, y, width, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _toolsCard.SetBounds(0, y, half, S(RowCHeight));
            _repairCard.SetBounds(half + gap, y, width - half - gap, S(RowCHeight));

            // Validation: the button in the title row; one row per check.
            int vb = Math.Max(S(100), TextRenderer.MeasureText(_btnValidate.Text, _btnValidate.Font).Width + S(32));
            _btnValidate.SetBounds(_validationCard.Width - S(16) - vb, S(12), vb, S(30));
            int top = _validationCard.ContentTop - S(2);
            int nameWidth = (int)((_validationCard.Width - S(46)) * 0.34);
            for (int i = 0; i < CheckRows; i++)
            {
                int ry = top + i * S(27);
                _checks[i].Dot.SetBounds(S(12), ry, S(16), S(25));
                _checks[i].Name.SetBounds(S(30), ry, nameWidth - S(4), S(25));
                Fit(_checks[i].Name, _checkName[i]);
                _checks[i].Result.SetBounds(S(30) + nameWidth, ry, _validationCard.Width - S(44) - nameWidth, S(25));
                Fit(_checks[i].Result, _checkResult[i]);
            }

            // Recommendation: the button in the title row; each caption above its value, then the detail line.
            int ub = Math.Max(S(150), TextRenderer.MeasureText("Use Recommended", _btnUseRecommended.Font).Width + S(32));
            _btnUseRecommended.SetBounds(_recommendCard.Width - S(16) - ub, S(12), ub, S(30));
            int rInner = _recommendCard.Width - S(32);
            int ryTop = _recommendCard.ContentTop - S(2);
            int capH = StrapFonts.Small.Height + S(2);
            for (int i = 0; i < _recommend.Length; i++)
            {
                int ry = ryTop + i * S(46);
                _recommend[i].Caption.SetBounds(S(16), ry, rInner, capH);
                Fit(_recommend[i].Caption, RecommendCaptions[i]);
                _recommend[i].Value.SetBounds(S(16), ry + capH, rInner, S(24));
                Fit(_recommend[i].Value, _recommendText[i]);
            }

            _lblRecommendDetail.SetBounds(S(16), ryTop + 3 * S(46) - S(2), rInner, StrapFonts.Small.Height + S(4));
            Fit(_lblRecommendDetail, _recommendText[3]);

            // Processes: a header and one row per client.
            int pInner = _processCard.Width - S(32);
            int[] share = { 26, 30, 44 };
            int pTop = _processCard.ContentTop - S(4);
            int x = S(16);
            for (int k = 0; k < 3; k++)
            {
                int w = pInner * share[k] / 100;
                _processHeader[k].SetBounds(x, pTop, w - S(8), S(20));
                Fit(_processHeader[k], _processHeaderText[k]);
                for (int i = 0; i < ProcessRows; i++)
                {
                    _processes[i][k].SetBounds(x, pTop + S(22) + i * S(26), w - S(8), S(24));
                    Fit(_processes[i][k], _processText[i][k]);
                }

                x += w;
            }

            LayoutRows(_toolsCard, _toolRows, 26, 0.42);
            LayoutRows(_repairCard, _repairRows, 26, 0.32);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}
