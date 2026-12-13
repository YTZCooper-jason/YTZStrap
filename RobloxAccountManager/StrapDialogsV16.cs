// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace RobloxAccountManager;

/// <summary>v1.6: shared bits for the new dialogs (laid out in 96-DPI units, scaled by StrapDialogBase).</summary>
internal static class StrapDialogV16
{
    public static ComboBox Combo(Control parent, int x, int y, int width, IEnumerable<string> items)
    {
        var combo = new ComboBox
        {
            Location = new Point(x, y),
            Width = width,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = StrapFonts.Body,
            FlatStyle = FlatStyle.Flat,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text
        };
        combo.Items.AddRange(items.Cast<object>().ToArray());
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        parent.Controls.Add(combo);
        return combo;
    }

    public static CheckBox Check(Control parent, string text, int x, int y, int width)
    {
        var check = new StrapCheckBox
        {
            Text = text,
            Font = StrapFonts.Body,
            Location = new Point(x, y),
            Size = new Size(width, 24),
            AutoEllipsis = true,
            UseStrapColors = true,
            ForeColor = StrapPalette.Text,
            BackColor = Color.Transparent
        };
        parent.Controls.Add(check);
        return check;
    }

    public static NumericUpDown Number(Control parent, int x, int y, int width, int min, int max, int value)
    {
        var n = new NumericUpDown
        {
            Location = new Point(x, y),
            Width = width,
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Font = StrapFonts.Body,
            TextAlign = HorizontalAlignment.Center,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text,
            BorderStyle = BorderStyle.FixedSingle
        };
        parent.Controls.Add(n);
        return n;
    }
}

/// <summary>v1.6: Smart Server Sniper filters (Solo Home "Filters…" and the Server Browser).</summary>
public sealed class SniperFiltersDialog : StrapDialogBase
{
    private readonly NumericUpDown _min;
    private readonly NumericUpDown _max;
    private readonly ComboBox _region;
    private readonly CheckBox _exclude;
    private readonly Label _note;

    public SniperFiltersDialog(SniperFilters current, Action clearHistory)
        : base("Smart Server Sniper Filters", new Size(440, 318))
    {
        AddLabel("Player count (0 = no limit)", 20, 16, 400, 20, muted: true);
        AddLabel("Min", 20, 46, 40);
        _min = StrapDialogV16.Number(this, 64, 42, 70, 0, 200, current.MinPlayers);
        AddLabel("Max", 156, 46, 40);
        _max = StrapDialogV16.Number(this, 200, 42, 70, 0, 200, current.MaxPlayers);
        AddLabel("e.g. 1–3 for a quiet server", 282, 46, 140, 20, muted: true, StrapFonts.Small);

        AddLabel("Preferred region", 20, 84, 400, 20, muted: true);
        _region = StrapDialogV16.Combo(this, 20, 106, 400, SniperFilters.RegionChoices.Select(r => r.Name));
        _region.SelectedItem = SniperFilters.RegionChoices.Select(r => r.Name)
            .FirstOrDefault(n => string.Equals(n, current.Region, StringComparison.OrdinalIgnoreCase)) ?? SniperFilters.AnyRegion;

        _exclude = StrapDialogV16.Check(this, "Exclude servers visited in the last 24 hours", 20, 146, 400);
        _exclude.Checked = current.ExcludeVisited;

        StrapButton clear = AddButton("Clear Hop History", 20, 182, 170, StrapButton.ButtonKind.Secondary);
        _note = AddLabel(string.Empty, 200, 190, 220, 20, muted: true, StrapFonts.Small);

        AddLabel("A preferred region makes Hop check server addresses with your account (up to " + ServerHopper.MaxProbes +
                 " servers, about 40 s). Any region joins right away.", 20, 224, 400, 36, muted: true, StrapFonts.Small);

        StrapButton save = AddButton("Save", 210, 270, 100);
        StrapButton cancel = AddButton("Cancel", 320, 270, 100, StrapButton.ButtonKind.Secondary);

        clear.Click += (_, _) =>
        {
            clearHistory();
            _note.Text = "Hop history cleared.";
            _note.ForeColor = StrapPalette.Emerald;
        };
        save.Click += (_, _) =>
        {
            if (_max.Value > 0 && _min.Value > _max.Value)
            {
                _note.Text = "Min is above Max.";
                _note.ForeColor = StrapPalette.Coral;
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
    }

    public SniperFilters Result =>
        new((int)_min.Value, (int)_max.Value, _region.SelectedItem as string ?? SniperFilters.AnyRegion, _exclude.Checked);
}

/// <summary>v1.6: create, edit and run 1-Click Multi-Alt Squad Routines.</summary>
public sealed class SquadRoutinesDialog : StrapDialogBase
{
    private readonly List<SquadRoutine> _routines;
    private readonly Func<string, string> _describeGroup;
    private readonly ListBox _list;
    private readonly TextBox _name;
    private readonly ComboBox _group;
    private readonly ComboBox _layout;
    private readonly TextBox _target;
    private readonly CheckBox _mute;
    private readonly CheckBox _afk;
    private readonly Label _groupInfo;
    private readonly Label _error;
    private bool _loading;

    public SquadRoutinesDialog(IEnumerable<SquadRoutine> routines, IEnumerable<string> tags, Func<string, string> describeGroup)
        : base("Squad Routines", new Size(780, 466))
    {
        _routines = routines.Select(r => r.Clone()).ToList();
        _describeGroup = describeGroup;

        _list = new ListBox
        {
            Location = new Point(20, 20),
            Size = new Size(260, 380),
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 44,
            BackColor = StrapPalette.Surface,
            ForeColor = StrapPalette.Text,
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false
        };
        _list.DrawItem += DrawRoutine;
        Controls.Add(_list);

        StrapButton add = AddButton("New", 20, 412, 80, StrapButton.ButtonKind.Secondary);
        StrapButton copy = AddButton("Duplicate", 106, 412, 96, StrapButton.ButtonKind.Secondary);
        StrapButton delete = AddButton("Delete", 208, 412, 72, StrapButton.ButtonKind.Danger);

        AddLabel("Routine name", 300, 18, 460, 20, muted: true);
        _name = new TextBox { Location = new Point(300, 40), Width = 460, Font = StrapFonts.Body, MaxLength = 80 };
        StyleInput(_name);
        Controls.Add(_name);

        AddLabel("Account group", 300, 76, 220, 20, muted: true);
        _group = StrapDialogV16.Combo(this, 300, 98, 220,
            SquadRoutineManager.BaseGroups.Concat(tags.Where(t => t.Length > 0).Select(t => "Tag:" + t)).Distinct(StringComparer.OrdinalIgnoreCase));
        AddLabel("Window layout", 540, 76, 220, 20, muted: true);
        _layout = StrapDialogV16.Combo(this, 540, 98, 220, SquadRoutineManager.Layouts.Select(SquadRoutineManager.LayoutName));

        AddLabel("PlaceId or VIP / share link (empty: the Launcher's PlaceId)", 300, 136, 460, 20, muted: true);
        _target = new TextBox { Location = new Point(300, 158), Width = 460, Font = StrapFonts.Body, MaxLength = 600 };
        StyleInput(_target);
        Controls.Add(_target);

        _mute = StrapDialogV16.Check(this, "Auto-Mute Background Alts", 300, 196, 460);
        _afk = StrapDialogV16.Check(this, "Auto-Start the Anti-AFK loop", 300, 226, 460);

        _groupInfo = AddLabel(string.Empty, 300, 262, 460, 40, muted: true, StrapFonts.Small);
        _groupInfo.AutoEllipsis = false;
        _error = AddLabel(string.Empty, 300, 310, 460, 36, font: StrapFonts.Small);
        _error.ForeColor = StrapPalette.Coral;
        _error.AutoEllipsis = false;
        AddLabel("Runs: launch the group (staggered, cooldown-safe) → wait for the windows → tile → mute → Anti-AFK.",
            300, 356, 460, 36, muted: true, StrapFonts.Small).AutoEllipsis = false;

        StrapButton save = AddButton("Save", 300, 412, 100);
        StrapButton run = AddButton("▶ Save & Run", 408, 412, 150, StrapButton.ButtonKind.Success);
        StrapButton close = AddButton("Close", 660, 412, 100, StrapButton.ButtonKind.Secondary);

        _list.SelectedIndexChanged += (_, _) => LoadSelected();
        _group.SelectedIndexChanged += (_, _) => _groupInfo.Text = _describeGroup(_group.SelectedItem as string ?? string.Empty);
        add.Click += (_, _) => AddRoutine(new SquadRoutine { Name = "New Routine " + (_routines.Count + 1) });
        copy.Click += (_, _) =>
        {
            if (Selected is not { } r) return;
            SquadRoutine c = r.Clone();
            c.Id = Guid.NewGuid().ToString("N");
            c.BuiltIn = false;
            c.Name = (r.Name.Length > 70 ? r.Name[..70] : r.Name) + " (copy)";
            AddRoutine(c);
        };
        delete.Click += (_, _) =>
        {
            if (Selected is not { } r) return;
            if (MessageBox.Show(this, "Delete the routine \"" + r.Name + "\"?", "Squad Routines", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int i = _list.SelectedIndex;
            _routines.Remove(r);
            Changed = true;
            FillList(Math.Min(i, _routines.Count - 1));
        };
        save.Click += (_, _) => StoreEditor();
        run.Click += (_, _) =>
        {
            if (!StoreEditor() || Selected == null) return;
            RunRequested = Selected.Clone();
            DialogResult = DialogResult.OK;
            Close();
        };
        close.Click += (_, _) =>
        {
            DialogResult = Changed ? DialogResult.OK : DialogResult.Cancel;
            Close();
        };

        FillList(0);
    }

    /// <summary>The edited list (save it when Changed).</summary>
    public IReadOnlyList<SquadRoutine> Routines => _routines;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Changed { get; private set; }

    /// <summary>The routine to run after the dialog closes ("Save &amp; Run"), else null.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SquadRoutine? RunRequested { get; private set; }

    private SquadRoutine? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _routines.Count ? _routines[_list.SelectedIndex] : null;

    private void AddRoutine(SquadRoutine routine)
    {
        if (_routines.Count >= SquadRoutineManager.MaxRoutines)
        {
            _error.ForeColor = StrapPalette.Coral; _error.Text = "At most " + SquadRoutineManager.MaxRoutines + " routines.";
            return;
        }

        _routines.Add(routine);
        Changed = true;
        FillList(_routines.Count - 1);
        _name.Focus();
        _name.SelectAll();
    }

    private void FillList(int select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (SquadRoutine r in _routines) _list.Items.Add(r.Name);
        _list.EndUpdate();
        if (_routines.Count > 0) _list.SelectedIndex = Math.Clamp(select, 0, _routines.Count - 1);
        else LoadSelected();
    }

    private void LoadSelected()
    {
        _loading = true;
        try
        {
            SquadRoutine? r = Selected;
            bool any = r != null;
            foreach (Control c in new Control[] { _name, _group, _layout, _target, _mute, _afk }) c.Enabled = any;
            _error.Text = string.Empty;
            if (r == null)
            {
                _groupInfo.Text = "No routines: press New.";
                return;
            }

            _name.Text = r.Name;
            if (!_group.Items.Contains(r.AccountGroup)) _group.Items.Add(r.AccountGroup);
            _group.SelectedItem = r.AccountGroup;
            _layout.SelectedIndex = Math.Max(0, SquadRoutineManager.Layouts.ToList().IndexOf(r.Layout));
            _target.Text = r.Target;
            _mute.Checked = r.AutoMuteAlts;
            _afk.Checked = r.AntiAfk;
            _groupInfo.Text = _describeGroup(r.AccountGroup);
        }
        finally
        {
            _loading = false;
        }
    }

    private bool StoreEditor()
    {
        if (_loading || Selected is not { } r) return false;

        string name = _name.Text.Trim();
        if (name.Length == 0)
        {
            _error.ForeColor = StrapPalette.Coral; _error.Text = "Give the routine a name.";
            return false;
        }

        string target = _target.Text.Trim();
        if (target.Length > 0)
        {
            QuickJoinInput parsed = QuickJoinParser.Parse(target);
            if (parsed.Kind is QuickJoinKind.Invalid or QuickJoinKind.Empty)
            {
                _error.ForeColor = StrapPalette.Coral; _error.Text = parsed.Message;
                return false;
            }
        }

        r.Name = name;
        r.AccountGroup = _group.SelectedItem as string ?? SquadRoutineManager.GroupFarm;
        r.Layout = SquadRoutineManager.Layouts[Math.Max(0, _layout.SelectedIndex)];
        r.Target = target;
        r.AutoMuteAlts = _mute.Checked;
        r.AntiAfk = _afk.Checked;
        Changed = true;
        _error.ForeColor = StrapPalette.Emerald;
        _error.Text = "Saved.";
        int i = _list.SelectedIndex;
        _list.Items[i] = r.Name;
        _list.Invalidate();
        _error.ForeColor = StrapPalette.Emerald;
        return true;
    }

    private void DrawRoutine(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _routines.Count) return;
        SquadRoutine r = _routines[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? StrapPalette.Hover : StrapPalette.Surface)) e.Graphics.FillRectangle(back, e.Bounds);
        if (selected)
        {
            using var bar = new SolidBrush(StrapPalette.Accent);
            e.Graphics.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 4, Math.Max(3, e.Bounds.Height / 14), e.Bounds.Height - 8);
        }

        int pad = e.Bounds.Height / 5;
        var title = new Rectangle(e.Bounds.X + pad + 4, e.Bounds.Y + pad / 2, e.Bounds.Width - pad * 2 - 4, e.Bounds.Height / 2);
        var sub = new Rectangle(title.X, e.Bounds.Y + e.Bounds.Height / 2, title.Width, e.Bounds.Height / 2 - 2);
        TextRenderer.DrawText(e.Graphics, r.Name, StrapFonts.BodySemibold, title, StrapPalette.Text,
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, r.Describe(), StrapFonts.Small, sub, StrapPalette.Muted,
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _list.ItemHeight = (int)Math.Round(44 * DeviceDpi / 96f);
    }
}

/// <summary>
/// v1.6: "What's New in YTZStrap vX.Y", shown once after an upgrade (LastSeenVersion older than
/// the running version). Obsidian Black &amp; Gold, with a "Don't show again for this version" button.
/// </summary>
public sealed class WhatsNewDialog : StrapDialogBase
{
    public static readonly IReadOnlyList<(string Title, string Text)> Highlights = new[]
    {
        // v2.9 highlights: Performance Intelligence Refinement & Launch Compatibility (with the v2.8 essentials).
        ("RobloxPlayerBeta Launch", "Appearance > Launch Method: a third method that starts RobloxPlayerBeta.exe directly, for FPS counters, overlays and scripts."),
        ("Launch Compatibility", "Appearance > Compatibility: validation with repairs, detected Roblox processes and tools, and the recommended method."),
        ("Compatibility Matrix", "Compare Enhanced, RobloxPlayerBeta and Standard feature by feature before you switch. v2.8 Standard is migrated."),
        ("Graphics Assignment", "Windows & Gaming > Graphics: Current GPU, Recommended GPU, Expected Impact, and validation by measurement."),
        ("Insights & Trends", "Windows & Gaming > Insights: trends of your scores, why you are limited, confidence, and NVIDIA / AMD / Intel tips."),
        ("Transparency", "About > Transparency: launch methods, backups, data, cookies, diagnostics and reports, in plain words."),
        ("Performance Intelligence (v2.8)", "Limiter detection, one-click fixes, verification history and the Graphics Preference Manager, all restorable.")
    };

    /// <summary>
    /// v2.6: the first-run Welcome (a new install has no "what's new"): where to start, in the same
    /// dialog. Works in both modes, so it names sidebar sections both modes share.
    /// </summary>
    public static readonly IReadOnlyList<(string Title, string Text)> WelcomeItems = new[]
    {
        ("Start Here", "Solo Strap: pick an account and a game on Home & Launch, then Launch. Multi-Alt: add accounts first."),
        ("Two Modes", "Switch between Solo Strap and Multi-Alt at the top of the sidebar at any time. Settings are kept."),
        ("Faster Games", "Presets and Windows & Gaming tune Roblox, Windows and your GPU. Every change is backed up and can be undone."),
        ("Health & Diagnostics", "A live health score with safe one-click repairs, history, maintenance and recommendations."),
        ("Make It Yours", "Appearance and Mods, Sky & Audio change how Roblox looks and sounds in " + AppBrand.Name + "'s own client copy."),
        ("Hover for Help", "Settings explain themselves when you hover over them. Badges mark the recommended and beginner-safe ones."),
        ("Private by Design", "Everything stays on this PC: no telemetry, nothing uploaded. Updates come only from GitHub Releases.")
    };

    public WhatsNewDialog(string version) : this(version, welcome: false)
    {
    }

    public WhatsNewDialog(string version, bool welcome)
        : base((welcome ? "Welcome to " : "What's New in ") + AppBrand.Name + " v" + version, new Size(580, 584))
    {
        BackColor = StrapPalette.Base;

        var header = new Panel { Location = new Point(0, 0), Size = new Size(580, 84), BackColor = StrapPalette.Surface };
        header.Paint += (_, e) =>
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var gold = new LinearGradientBrush(new Rectangle(0, 0, header.Width, 4), StrapPalette.HighlightFor(StrapPalette.DefaultAccent), StrapPalette.DefaultAccent, 0f))
            {
                g.FillRectangle(gold, 0, 0, header.Width, Math.Max(3, header.Height / 20));
            }

            using var rule = new Pen(StrapPalette.Border);
            g.DrawLine(rule, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        Controls.Add(header);

        var title = new Label
        {
            Text = (welcome ? "Welcome to " : "What's New in ") + AppBrand.Name + " v" + version,
            Font = StrapFonts.AppTitle,
            ForeColor = StrapPalette.DefaultAccent,
            BackColor = Color.Transparent,
            Location = new Point(28, 18),
            Size = new Size(524, 32),
            AutoEllipsis = true,
            UseMnemonic = false
        };
        header.Controls.Add(title);
        var credit = new Label
        {
            Text = AppBrand.Credit + "  ·  Obsidian Black & Gold",
            Font = StrapFonts.Small,
            ForeColor = StrapPalette.Muted,
            BackColor = Color.Transparent,
            Location = new Point(28, 52),
            Size = new Size(524, 20),
            AutoEllipsis = true,
            UseMnemonic = false
        };
        header.Controls.Add(credit);

        int y = 100;
        foreach ((string head, string text) in welcome ? WelcomeItems : Highlights)
        {
            var mark = new Label
            {
                Text = "◆",
                Font = StrapFonts.BodySemibold,
                ForeColor = StrapPalette.DefaultAccent,
                BackColor = Color.Transparent,
                Location = new Point(28, y),
                Size = new Size(20, 22)
            };
            Controls.Add(mark);
            AddLabel(head, 52, y, 500, 22, font: StrapFonts.BodySemibold).UseMnemonic = false;
            Label body = AddLabel(text, 52, y + 22, 500, 34, muted: true, StrapFonts.Small);
            body.AutoEllipsis = false;
            body.UseMnemonic = false;
            y += 60;
        }

        if (welcome)
        {
            // Shown once on a new install: one clear way out.
            StrapButton start = AddButton("Get Started", 402, 532, 150);
            start.Click += (_, _) =>
            {
                DontShowAgain = true;
                DialogResult = DialogResult.OK;
                Close();
            };
            AcceptButton = null;
            return;
        }

        StrapButton dontShow = AddButton("Don't show again for this version", 28, 532, 300);
        StrapButton close = AddButton("Close", 452, 532, 100, StrapButton.ButtonKind.Secondary);
        dontShow.Click += (_, _) =>
        {
            DontShowAgain = true;
            DialogResult = DialogResult.OK;
            Close();
        };
        close.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        AcceptButton = null;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool DontShowAgain { get; private set; }
}
