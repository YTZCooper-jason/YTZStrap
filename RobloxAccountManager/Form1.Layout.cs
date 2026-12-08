namespace RobloxAccountManager;

/// <summary>
/// Phase 5 layout pass (YTZStrap): arranges every page from the controls' REAL scaled bounds,
/// so nothing depends on how the Designer pages were scaled (they scale by font metrics, which
/// differs from the DPI factor the Strap pages use at 125% and up).
///
/// - A snapshot of every page's natural bounds is taken once, after the shell is built. Each
///   pass lays pages out from that snapshot, so repeated passes (resizing, page switches) never
///   drift.
/// - Classic pages (Launcher, Accounts, Settings, Games, Servers): their group boxes form columns
///   that stretch to one right margin with uniform 12 px gutters; grids and lists take the spare
///   height; the Quick-Join bar and the Groups &amp; Staggered Launch card are placed against the
///   actual neighbouring boxes.
/// - Strap pages: cards are grouped into rows, stacked with uniform 12 px gaps, stretched to a
///   common right margin, and the last row grows to the bottom when it holds a grid or editor.
/// - After each container: labels/checkboxes that overlap the next control on their row are
///   shortened (or the next control moves right), and nothing pokes outside its parent.
/// Every control keeps its handlers and state; only bounds change.
/// </summary>
public partial class Form1
{
    private enum YtzFit
    {
        /// <summary>Scale every child's X and width by the box's width ratio.</summary>
        Proportional,

        /// <summary>
        /// For form-like boxes (label + field rows): fields that end at the right edge stretch,
        /// right-aligned check boxes stay right-aligned, buttons scale (at most 1.4x wide), and
        /// rows spread a little when the box gets taller.
        /// </summary>
        Form
    }

    private readonly Dictionary<Control, Rectangle> _ytzOrig = new();
    private readonly Dictionary<TabPage, Size> _ytzArrangedFor = new();
    private bool _ytzLayoutReady;
    private bool _ytzArranging;

    private int YtzMargin => S(12);
    private int YtzGap => S(12);
    private int YtzStrapMargin => S(16);

    // =====================================================================
    // Snapshot and triggers
    // =====================================================================

    /// <summary>Called by BuildStrapShell after every page exists, before the window is sized.</summary>
    private void InitializeYtzLayout()
    {
        foreach (TabPage page in tabMain.TabPages)
        {
            SnapYtzTree(page);
        }

        _ytzLayoutReady = true;

        // Natural pass: tidy, uniform spacing, no stretching. SizeStrapWindowToContent then
        // sizes the window from these extents.
        foreach (TabPage page in tabMain.TabPages)
        {
            ArrangeYtzPage(page, null);
        }

        pnlStrapPageHost.Resize += (_, _) => ArrangeYtzVisiblePage();
        tabMain.SelectedIndexChanged += (_, _) => ArrangeYtzVisiblePage();

        DpiChanged += (_, e) =>
        {
            // WinForms has rescaled the controls; rescale the snapshot the same way.
            float f = e.DeviceDpiNew / (float)Math.Max(1, e.DeviceDpiOld);
            foreach (Control c in _ytzOrig.Keys.ToList())
            {
                Rectangle r = _ytzOrig[c];
                _ytzOrig[c] = new Rectangle((int)Math.Round(r.X * f), (int)Math.Round(r.Y * f),
                    (int)Math.Round(r.Width * f), (int)Math.Round(r.Height * f));
            }

            _ytzArrangedFor.Clear();
            BeginInvoke(new Action(ArrangeYtzVisiblePage));
        };
    }

    /// <summary>Fill pass for every page (end of BuildStrapShell and after Form1_Load).</summary>
    private void ArrangeYtzAllPages()
    {
        if (!_ytzLayoutReady) return;
        _ytzArrangedFor.Clear();

        foreach (TabPage page in tabMain.TabPages)
        {
            ArrangeYtzPageFill(page);
        }
    }

    private void ArrangeYtzVisiblePage()
    {
        if (!_ytzLayoutReady || tabMain.SelectedTab is not TabPage page) return;
        ArrangeYtzPageFill(page);
    }

    private void ArrangeYtzPageFill(TabPage page)
    {
        Size size = tabMain.DisplayRectangle.Size;
        if (size.Width < S(200) || size.Height < S(200)) return;
        if (_ytzArrangedFor.TryGetValue(page, out Size done) && done == size) return;

        ArrangeYtzPage(page, size);
        _ytzArrangedFor[page] = size;
    }

    private static bool IsYtzContainer(Control c) =>
        c is GroupBox || c is StrapCard || c.GetType() == typeof(Panel);

    private void SnapYtzTree(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child.Dock == DockStyle.None && !_ytzOrig.ContainsKey(child))
            {
                _ytzOrig[child] = child.Bounds;
            }

            if (IsYtzContainer(child) && child != pnlYtzQuickJoin && child != pnlYtzGroups)
            {
                SnapYtzTree(child);
            }
        }
    }

    private Rectangle YtzOrig(Control c)
    {
        if (!_ytzOrig.TryGetValue(c, out Rectangle r))
        {
            // Added after the snapshot: its current bounds are its natural bounds.
            r = c.Bounds;
            _ytzOrig[c] = r;
        }

        return r;
    }

    // =====================================================================
    // Pages
    // =====================================================================

    private void ArrangeYtzPage(TabPage page, Size? fill)
    {
        if (_ytzArranging) return;
        _ytzArranging = true;

        page.SuspendLayout();
        try
        {
            if (page == tabLauncher) ArrangeYtzLauncher(fill);
            else if (page == tabAccounts) ArrangeYtzAccounts(fill);
            else if (page == tabSettings) ArrangeYtzSettings(fill);
            else if (page == tabGames) ArrangeYtzGames(fill);
            else if (page == tabServers) ArrangeYtzServers(fill);
            else if (page == tabAutomationStats || page == tabCookieFetcher) TidyYtzTree(page);
            else ArrangeYtzStrapPage(page, fill);
        }
        catch (Exception ex)
        {
            // Layout is cosmetic: a failure leaves the page as it was.
            System.Diagnostics.Debug.WriteLine("YTZ layout failed on " + page.Name + ": " + ex);
        }
        finally
        {
            page.ResumeLayout(true);
            _ytzArranging = false;
        }
    }

    private void ArrangeYtzLauncher(Size? fill)
    {
        int m = YtzMargin, g = YtzGap, qh = S(46);
        Rectangle launch = YtzOrig(grpLaunch), session = YtzOrig(grpSession), memory = YtzOrig(grpMemory);
        Rectangle dash = YtzOrig(grpDashboard), macro = YtzOrig(grpMacro);

        (int lw, int rw) = SplitYtzColumns(fill, launch.Width, dash.Width, 2);

        int y = m;
        FitYtz(grpLaunch, new Rectangle(m, y, lw, launch.Height), YtzFit.Proportional);
        y += launch.Height + g;
        FitYtz(grpSession, new Rectangle(m, y, lw, session.Height), YtzFit.Proportional);
        y += session.Height + g;
        FitYtz(grpMemory, new Rectangle(m, y, lw, memory.Height), YtzFit.Proportional);
        int leftBottom = y + memory.Height;

        // The dashboard grid scrolls, so in the natural layout it may start up to a quarter
        // shorter (keeps the page, and the window, from growing for the Quick-Join row); the
        // fill pass gives it every spare pixel back.
        int colBottom = Math.Max(leftBottom, m + dash.Height * 3 / 4 + g + macro.Height);
        if (fill.HasValue) colBottom = Math.Max(colBottom, fill.Value.Height - m - qh - g);

        int rx = m + lw + g;
        int dashHeight = colBottom - m - g - macro.Height;
        FitYtz(grpDashboard, new Rectangle(rx, m, rw, dashHeight), YtzFit.Proportional);
        FitYtz(grpMacro, new Rectangle(rx, m + dashHeight + g, rw, macro.Height), YtzFit.Proportional);

        LayoutYtzQuickJoin(new Rectangle(m, colBottom + g, lw + g + rw, qh));
    }

    private void ArrangeYtzAccounts(Size? fill)
    {
        int m = YtzMargin, g = YtzGap;
        Rectangle saved = YtzOrig(grpSaved), editor = YtzOrig(grpEditor);
        Rectangle cookies = YtzOrig(btnCheckCookies), backup = YtzOrig(grpBackup);

        int natural3 = Math.Max(backup.Width, YtzGroupsNaturalSize.Width);
        int total = saved.Width + editor.Width + natural3;
        double sx = fill.HasValue ? Math.Max(1.0, (fill.Value.Width - 2 * m - 2 * g) / (double)total) : 1.0;

        int w1 = (int)Math.Round(saved.Width * sx);
        int w2 = (int)Math.Round(editor.Width * sx);
        int w3 = fill.HasValue ? fill.Value.Width - 2 * m - 2 * g - w1 - w2 : natural3;

        int rightNatural = m + cookies.Height + g + backup.Height + g + YtzGroupsNaturalSize.Height;
        int colBottom = Math.Max(Math.Max(m + saved.Height, m + editor.Height), rightNatural);
        if (fill.HasValue) colBottom = Math.Max(colBottom, fill.Value.Height - m);

        FitYtz(grpSaved, new Rectangle(m, m, w1, colBottom - m), YtzFit.Proportional);
        FitYtz(grpEditor, new Rectangle(m + w1 + g, m, w2, colBottom - m), YtzFit.Form);

        int x3 = m + w1 + g + w2 + g;
        btnCheckCookies.SetBounds(x3, m, w3, cookies.Height);
        int by = m + cookies.Height + g;
        FitYtz(grpBackup, new Rectangle(x3, by, w3, backup.Height), YtzFit.Proportional);
        int gy = by + backup.Height + g;
        LayoutYtzGroupsCard(new Rectangle(x3, gy, w3, colBottom - gy));
    }

    private void ArrangeYtzSettings(Size? fill)
    {
        int m = YtzMargin, g = YtzGap;
        Control[] left = { grpAntiAfk, grpPerf, grpKill, grpAppearance, grpLaunchSecurity };
        Control[] right = { grpDiscord, grpMacroHotkey, grpClientUpdate, grpMaintenance };

        (int lw, int rw) = SplitYtzColumns(fill, YtzOrig(grpAntiAfk).Width, YtzOrig(grpDiscord).Width, 2);

        // v1.1: the Beginner Presets strip across the top; the two columns start under it.
        int top = m;
        if (pnlYtzPresets != null)
        {
            int ph = YtzOrig(pnlYtzPresets).Height;
            FitYtz(pnlYtzPresets, new Rectangle(m, m, lw + g + rw, ph), YtzFit.Proportional);
            top = m + ph + g;
        }

        int StackColumn(Control[] boxes, int x, int width)
        {
            int y = top;
            foreach (Control box in boxes)
            {
                int h = YtzOrig(box).Height;
                FitYtz(box, new Rectangle(x, y, width, h), YtzFit.Proportional);
                y += h + g;
            }

            return y - g;
        }

        int bottom = Math.Max(StackColumn(left, m, lw), StackColumn(right, m + lw + g, rw));

        Rectangle stealth = YtzOrig(lblStealthSummary);
        if (pnlYtzPresets != null)
        {
            // v1.1: the Beginner Presets strip took this row's height (Settings is the tallest
            // page); the "always on" safety line now lives in the strip's tooltip.
            lblStealthSummary.Visible = false;
            lblStealthSummary.SetBounds(m, m, 1, 1);
        }
        else
        {
            lblStealthSummary.SetBounds(m, bottom + g, lw + g + rw, stealth.Height);
        }
        TidyYtzChildren(tabSettings);
    }

    private void ArrangeYtzGames(Size? fill)
    {
        int m = YtzMargin, g = YtzGap;
        Rectangle games = YtzOrig(grpGames), editor = YtzOrig(grpGameEditor), players = YtzOrig(grpPlayers);

        int lw, rw;
        if (fill.HasValue)
        {
            int avail = fill.Value.Width - 2 * m - g;
            lw = Math.Max(games.Width, (int)Math.Round(avail * 0.36));
            rw = avail - lw;
        }
        else
        {
            lw = games.Width;
            rw = players.Width;
        }

        int colBottom = Math.Max(m + games.Height, m + editor.Height + g + players.Height);
        if (fill.HasValue) colBottom = Math.Max(colBottom, fill.Value.Height - m);

        FitYtz(grpGames, new Rectangle(m, m, lw, colBottom - m), YtzFit.Proportional);

        int rx = m + lw + g;
        FitYtz(grpGameEditor, new Rectangle(rx, m, rw, editor.Height), YtzFit.Form);
        int py = m + editor.Height + g;
        FitYtz(grpPlayers, new Rectangle(rx, py, rw, colBottom - py), YtzFit.Proportional);
    }

    private void ArrangeYtzServers(Size? fill)
    {
        int m = YtzMargin;
        Rectangle servers = YtzOrig(grpServers);
        int w = fill.HasValue ? fill.Value.Width - 2 * m : servers.Width;
        int h = fill.HasValue ? Math.Max(servers.Height, fill.Value.Height - 2 * m) : servers.Height;
        FitYtz(grpServers, new Rectangle(m, m, w, h), YtzFit.Proportional);
    }

    /// <summary>Two (or more) proportional columns that together span the page minus margins.</summary>
    private (int Left, int Right) SplitYtzColumns(Size? fill, int left0, int right0, int columns)
    {
        if (!fill.HasValue) return (left0, right0);

        int avail = fill.Value.Width - 2 * YtzMargin - (columns - 1) * YtzGap;
        double sx = Math.Max(1.0, avail / (double)(left0 + right0));
        int lw = (int)Math.Round(left0 * sx);
        return (lw, Math.Max(right0, avail - lw));
    }

    /// <summary>
    /// Strap pages: rows of cards (same top), uniform gaps, a common right margin, and the last
    /// row grows to the bottom margin (a grid, list or editor in it takes the extra height).
    /// </summary>
    private void ArrangeYtzStrapPage(TabPage page, Size? fill)
    {
        // Phase 7: cards hidden by the app mode (for example the Potato Stripper in Solo Strap)
        // take no space; the rest of their row closes the gap.
        List<Control> items = page.Controls.Cast<Control>()
            .Where(c => c.Dock == DockStyle.None && _ytzOrig.ContainsKey(c) && !IsYtzModeHidden(c))
            .ToList();
        if (items.Count == 0) return;

        List<int> hiddenTops = page.Controls.Cast<Control>()
            .Where(c => c.Dock == DockStyle.None && _ytzOrig.ContainsKey(c) && IsYtzModeHidden(c))
            .Select(c => YtzOrig(c).Top)
            .ToList();

        int left0 = items.Min(c => YtzOrig(c).Left);
        int right0 = items.Max(c => YtzOrig(c).Right);
        int margin = YtzStrapMargin;
        double sx = fill.HasValue ? Math.Max(1.0, (fill.Value.Width - 2 * margin) / (double)(right0 - left0)) : 1.0;

        var rows = new List<List<Control>>();
        foreach (Control c in items.OrderBy(c => YtzOrig(c).Top).ThenBy(c => YtzOrig(c).Left))
        {
            if (rows.Count > 0 && Math.Abs(YtzOrig(rows[^1][0]).Top - YtzOrig(c).Top) <= S(6))
            {
                rows[^1].Add(c);
            }
            else
            {
                rows.Add(new List<Control> { c });
            }
        }

        int y = margin;
        for (int i = 0; i < rows.Count; i++)
        {
            List<Control> row = rows[i];
            int rowHeight = row.Max(c => YtzOrig(c).Height);

            // Phase 6: the last row always reaches the bottom margin (its grids and lists grow;
            // cards without one just get taller), so no page ends in an empty band.
            bool last = i == rows.Count - 1;
            if (fill.HasValue && last)
            {
                rowHeight = Math.Max(rowHeight, fill.Value.Height - margin - y);
            }

            int rowTop = YtzOrig(row[0]).Top;
            Control? rowLast = hiddenTops.Any(t => Math.Abs(t - rowTop) <= S(6))
                ? row.OrderBy(c => YtzOrig(c).Left).Last()
                : null;

            foreach (Control c in row)
            {
                Rectangle o = YtzOrig(c);
                int x = margin + (int)Math.Round((o.Left - left0) * sx);
                int r = margin + (int)Math.Round((o.Right - left0) * sx);
                int proportional = r - x;

                // Cards that end at the page's right edge end exactly on the common margin; so
                // does the last card of a row whose neighbour is hidden (Phase 7).
                if (c == rowLast && IsYtzContainer(c))
                {
                    r = fill.HasValue ? fill.Value.Width - margin : margin + (int)Math.Round((right0 - left0) * sx);
                }
                else if (fill.HasValue && o.Right >= right0 - S(2))
                {
                    r = fill.Value.Width - margin;
                }

                int h = last && fill.HasValue && IsYtzContainer(c) ? rowHeight : o.Height;

                // A card that had to grow much wider than its share (its neighbour is hidden)
                // lays out like a form: fields stretch, buttons stay button-sized.
                YtzFit fit = r - x > proportional * 1.35 ? YtzFit.Form : YtzFit.Proportional;

                if (IsYtzContainer(c)) FitYtz(c, new Rectangle(x, y, r - x, h), fit);
                else c.SetBounds(x, y, r - x, o.Height);
            }

            y += rowHeight + YtzGap;
        }
    }

    // =====================================================================
    // Fitting one container
    // =====================================================================

    private static bool IsYtzGrowableControl(Control c) =>
        c is DataGridView || c is ListBox || c is RichTextBox || (c is TextBox t && t.Multiline) || c is ListView;

    private bool HasYtzGrowable(Control box) =>
        box.Controls.Cast<Control>().Any(c => c.Dock == DockStyle.None && IsYtzGrowableControl(c) && YtzOrig(c).Height >= S(50));

    /// <summary>Lays out box at target from its snapshot (children recursively), then tidies it.</summary>
    private void FitYtz(Control box, Rectangle target, YtzFit mode)
    {
        Rectangle o = YtzOrig(box);
        box.SetBounds(target.X, target.Y, target.Width, target.Height);

        double sx = o.Width > 0 ? target.Width / (double)o.Width : 1.0;
        int dx = target.Width - o.Width;
        List<Control> kids = box.Controls.Cast<Control>().Where(c => c.Dock == DockStyle.None).ToList();

        Control? grow = kids
            .Where(c => IsYtzGrowableControl(c) && YtzOrig(c).Height >= S(50))
            .OrderByDescending(c => YtzOrig(c).Width * YtzOrig(c).Height)
            .FirstOrDefault();
        Rectangle growOrig = grow != null ? YtzOrig(grow) : Rectangle.Empty;

        // A grid or list absorbs the height change both ways (it scrolls); without one the
        // box only ever gets taller.
        int extra = grow != null
            ? Math.Max(S(48) - growOrig.Height, target.Height - o.Height)
            : Math.Max(0, target.Height - o.Height);

        box.SuspendLayout();
        try
        {
            foreach (Control c in kids)
            {
                Rectangle r = YtzOrig(c);
                int x, w;

                if (mode == YtzFit.Proportional)
                {
                    x = (int)Math.Round(r.X * sx);
                    w = (int)Math.Round(r.Right * sx) - x;
                }
                else
                {
                    bool atRight = r.Right >= o.Width - S(30);
                    bool field = c is TextBox || c is ComboBox || c is ListBox || c is DataGridView ||
                                 (c is Label l && !l.AutoSize);

                    if (c is ButtonBase && c is not CheckBox && c is not RadioButton)
                    {
                        x = (int)Math.Round(r.X * sx);
                        w = (int)Math.Round(r.Width * Math.Min(sx, 1.4));
                    }
                    else if (field && atRight)
                    {
                        x = r.X;
                        w = r.Width + dx;
                    }
                    else if (atRight && r.X > o.Width / 2)
                    {
                        x = r.X + dx;
                        w = r.Width;
                    }
                    else
                    {
                        x = r.X;
                        w = r.Width;
                    }
                }

                int y = r.Y, h = r.Height;

                if (grow != null)
                {
                    if (c == grow) h += extra;
                    else if (r.Top >= growOrig.Bottom - 2) y += extra;
                }
                else if (mode == YtzFit.Form && extra > 0)
                {
                    int spread = Math.Min(extra, (int)(o.Height * 0.3));
                    y = r.Y + (int)Math.Round(spread * (r.Y / (double)Math.Max(1, o.Height)));
                }

                // Self-sizing controls keep their own size; only their position follows. (A
                // single-line TextBox reports AutoSize too, but that only fixes its height.)
                if (IsYtzSelfSizing(c))
                {
                    c.Location = new Point(x, y);
                }
                else
                {
                    c.SetBounds(x, y, Math.Max(1, w), Math.Max(1, h));
                }

                if (IsYtzContainer(c) && _ytzOrig.ContainsKey(c) && c != pnlYtzQuickJoin && c != pnlYtzGroups)
                {
                    FitYtz(c, new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h)), YtzFit.Proportional);
                }
            }
        }
        finally
        {
            box.ResumeLayout(true);
        }

        TidyYtzChildren(box);
    }

    // =====================================================================
    // Tidy: no overlaps, nothing outside the parent
    // =====================================================================

    private void TidyYtzTree(Control parent)
    {
        TidyYtzChildren(parent);
        foreach (Control c in parent.Controls)
        {
            if (IsYtzContainer(c)) TidyYtzTree(c);
        }
    }

    private void TidyYtzChildren(Control parent)
    {
        List<Control> kids = parent.Controls.Cast<Control>()
            // While the page is hidden every child reports Visible = false, so all are checked.
            .Where(c => c.Dock == DockStyle.None && (c.Visible || !parent.Visible))
            .OrderBy(c => c.Top).ThenBy(c => c.Left)
            .ToList();

        int inner = parent is GroupBox || parent is StrapCard ? S(6) : 0;
        int maxRight = parent.ClientSize.Width - inner;

        // A hidden tab page keeps a stale size until it is shown, but the fill pass lays it out
        // for the real page area: measure against that, or the right column gets trimmed.
        if (parent is TabPage && parent.Parent == tabMain)
        {
            maxRight = Math.Max(maxRight, tabMain.DisplayRectangle.Width);
        }

        // 1. Overlaps on one row: shorten a label/checkbox, else move the right-hand control.
        for (int i = 0; i < kids.Count; i++)
        {
            for (int j = 0; j < kids.Count; j++)
            {
                if (i == j) continue;
                Control a = kids[i], b = kids[j];
                if (a.Left >= b.Left) continue;

                Rectangle x = Rectangle.Intersect(a.Bounds, b.Bounds);
                if (x.Width <= 0 || x.Height <= 0) continue;

                int room = b.Left - a.Left - S(4);
                if ((a is Label || a is CheckBox) && !IsYtzSelfSizing(a) && YtzTextWidth(a) <= room)
                {
                    a.Width = room;
                }
                else if (b.Right + x.Width + S(4) <= maxRight)
                {
                    b.Left += x.Width + S(4);
                }
                else if (!IsYtzSelfSizing(a))
                {
                    a.Width = Math.Max(S(20), room);
                }
            }
        }

        // 2. Nothing outside the parent's client area.
        foreach (Control c in kids)
        {
            if (c.Right <= maxRight || c.Left >= maxRight) continue;

            if (IsYtzSelfSizing(c)) c.Left = Math.Max(inner, maxRight - c.Width);
            else c.Width = Math.Max(S(20), maxRight - c.Left);
        }
    }

    private static bool IsYtzSelfSizing(Control c) =>
        c is StrapPill || (c.AutoSize && (c is Label || c is ButtonBase));

    /// <summary>Single-line width the control needs for its text (plus a check box's glyph).</summary>
    private int YtzTextWidth(Control c)
    {
        if (c is StrapCheckBox strap) return strap.NeededWidth(); // v1.1: includes its badge
        int text = TextRenderer.MeasureText(c.Text ?? string.Empty, c.Font, Size.Empty, TextFormatFlags.SingleLine).Width;
        return c is CheckBox ? text + S(22) : text;
    }
}
