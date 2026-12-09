using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// Phase 5 (YTZStrap) power features, built on the existing launch pipeline:
/// - Quick-Join bar (Launcher page): paste a VIP/private server link, a share link or a
///   PlaceId + JobId and launch the selected account, or a whole group, straight into it.
/// - Groups &amp; Staggered Launch card (Accounts page): tag accounts (Main / Farm / Alt...) and
///   launch a group with a short configurable stagger.
/// - Live telemetry strip (Performance &amp; System page): RobloxPlayerBeta count, combined RAM
///   and CPU, and the ESTIMATED texture memory the potato set saves.
/// - YTZStrap account rows (dark rows, emerald selection, IN-GAME / ONLINE / OFFLINE badges).
/// Every launch goes through LaunchSingleWithUiAsync / LaunchTargetAndTrackAsync, so tracking,
/// Auto-Rejoin (and its 75-second stale-log check), the tracker id and the graphics profiles
/// work exactly as for the classic buttons.
/// </summary>
public partial class Form1
{
    private const int YtzStaggerMinSeconds = 2;
    private const int YtzStaggerMaxSeconds = 30;
    private const int YtzStaggerDefaultSeconds = 3;
    private const int YtzMaxTagLength = 32;

    private StrapCard pnlYtzQuickJoin = null!;
    private Label lblYtzQuickJoin = null!;
    private Label lblYtzTagCaption = null!;
    private Label lblYtzGroupCaption = null!;
    private Label lblYtzStaggerCaption = null!;
    private Label lblYtzStaggerUnit = null!;
    private TextBox txtYtzQuickJoin = null!;
    private StrapPill pillYtzQuickJoin = null!;
    private StrapButton btnYtzJoinSelected = null!;
    private StrapButton btnYtzJoinGroup = null!;

    private StrapCard pnlYtzGroups = null!;
    private ComboBox cmbYtzTag = null!;
    private StrapButton btnYtzAssignTag = null!;
    private StrapButton btnYtzClearTag = null!;
    private Label lblYtzSelectedTag = null!;
    private ComboBox cmbYtzLaunchGroup = null!;
    private NumericUpDown nudYtzStagger = null!;
    private StrapButton btnYtzStaggerLaunch = null!;
    private StrapButton btnYtzStopStagger = null!;
    private Label lblYtzGroupInfo = null!;

    private StrapCard? pnlYtzTelemetry;
    private Label? lblYtzTelClients;
    private Label? lblYtzTelRam;
    private Label? lblYtzTelCpu;
    private Label? lblYtzTelPotato;

    private bool _ytzBuilt;
    private CancellationTokenSource? _ytzStaggerCts;

    private sealed record YtzGroupItem(string Text, string? Tag, bool AllAccounts)
    {
        public override string ToString() => Text;
    }

    // =====================================================================
    // Build
    // =====================================================================

    /// <summary>Called from BuildStrapShell after the strap pages exist.</summary>
    private void BuildYtzFeatures()
    {
        BuildYtzQuickJoinBar();
        BuildYtzGroupsCard();

        // Taller rows for the status badges.
        lstAccounts.ItemHeight = Math.Max(lstAccounts.ItemHeight, S(26));

        lstAccounts.SelectedIndexChanged += (_, _) => UpdateYtzSelectedTag();
        tabMain.SelectedIndexChanged += (_, _) =>
        {
            if (tabMain.SelectedTab == tabAccounts || tabMain.SelectedTab == tabLauncher)
            {
                RefreshYtzGroupLists();
            }
        };

        _ytzBuilt = true;
        RefreshYtzGroupLists();
    }

    private IEnumerable<Control> YtzChromeRoots()
    {
        if (!_ytzBuilt) yield break;
        yield return pnlYtzQuickJoin;
        yield return pnlYtzGroups;
    }

    private void BuildYtzQuickJoinBar()
    {
        pnlYtzQuickJoin = NewStrapCard(tabLauncher, string.Empty, string.Empty,
            new Rectangle(S(12), S(600), S(968), S(52)));
        pnlYtzQuickJoin.Name = "pnlYtzQuickJoin";

        lblYtzQuickJoin = AddStrapLabel(pnlYtzQuickJoin, "Quick-Join", 16, 16, 84, muted: false, StrapFonts.BodySemibold);

        txtYtzQuickJoin = new TextBox
        {
            Location = new Point(S(102), S(14)),
            Width = S(424),
            Font = StrapFonts.Body,
            PlaceholderText = "Paste a VIP / private server link, share link, or PlaceId + JobId"
        };
        StyleStrapInput(txtYtzQuickJoin);
        pnlYtzQuickJoin.Controls.Add(txtYtzQuickJoin);

        pillYtzQuickJoin = new StrapPill { Location = new Point(S(536), S(15)), Height = S(22) };
        pillYtzQuickJoin.SetState("EMPTY", StrapPalette.Muted);
        pnlYtzQuickJoin.Controls.Add(pillYtzQuickJoin);

        btnYtzJoinSelected = AddStrapButton(pnlYtzQuickJoin, "Join Selected", 676, 9, 136);
        btnYtzJoinGroup = AddStrapButton(pnlYtzQuickJoin, "Join Group", 820, 9, 132, StrapButton.ButtonKind.Secondary);

        _strapTips?.SetToolTip(txtYtzQuickJoin,
            "roblox.com/share?code=...&type=Server, any link with privateServerLinkCode=..., " +
            "games/start?placeId=..&gameInstanceId=.., \"<PlaceId> <JobId>\", or a PlaceId.");
        _strapTips?.SetToolTip(btnYtzJoinSelected, "Launch the account selected on the Accounts page into this server.");
        _strapTips?.SetToolTip(btnYtzJoinGroup,
            "Launch every offline account of the group chosen in Groups & Staggered Launch (Accounts page) into this server, with its stagger.");

        txtYtzQuickJoin.TextChanged += (_, _) => UpdateYtzQuickJoinPill();
        txtYtzQuickJoin.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (btnYtzJoinSelected.Enabled) BtnYtzJoinSelected_Click(btnYtzJoinSelected, EventArgs.Empty);
            }
        };
        btnYtzJoinSelected.Click += BtnYtzJoinSelected_Click;
        btnYtzJoinGroup.Click += BtnYtzJoinGroup_Click;
    }

    private void BuildYtzGroupsCard()
    {
        pnlYtzGroups = NewStrapCard(tabAccounts, "Groups & Staggered Launch", "Tag accounts, then launch a group with a CPU-friendly stagger",
            new Rectangle(S(592), S(180), S(388), S(282)));
        pnlYtzGroups.Name = "pnlYtzGroups";

        lblYtzTagCaption = AddStrapLabel(pnlYtzGroups, "Tag", 16, 66, 56);
        cmbYtzTag = AddStrapCombo(pnlYtzGroups, 76, 62, 154);
        cmbYtzTag.DropDownStyle = ComboBoxStyle.DropDown;
        cmbYtzTag.MaxLength = YtzMaxTagLength;
        btnYtzAssignTag = AddStrapButton(pnlYtzGroups, "Assign to Selected", 238, 58, 134);

        lblYtzSelectedTag = AddStrapLabel(pnlYtzGroups, string.Empty, 16, 104, 214, muted: true, StrapFonts.Small);
        lblYtzSelectedTag.Tag = "dynamic";
        lblYtzSelectedTag.ForeColor = StrapPalette.Muted;
        btnYtzClearTag = AddStrapButton(pnlYtzGroups, "Clear Tag", 238, 98, 134, StrapButton.ButtonKind.Secondary);

        lblYtzGroupCaption = AddStrapLabel(pnlYtzGroups, "Group", 16, 150, 56);
        cmbYtzLaunchGroup = AddStrapCombo(pnlYtzGroups, 76, 146, 296);

        lblYtzStaggerCaption = AddStrapLabel(pnlYtzGroups, "Stagger", 16, 188, 56);
        nudYtzStagger = AddStrapNumeric(pnlYtzGroups, 76, 184, 58, YtzStaggerMinSeconds, YtzStaggerMaxSeconds, YtzStaggerDefaultSeconds);
        lblYtzStaggerUnit = AddStrapLabel(pnlYtzGroups, "seconds between launches", 142, 188, 230, muted: true);

        btnYtzStaggerLaunch = AddStrapButton(pnlYtzGroups, "Staggered Launch", 16, 222, 176);
        btnYtzStopStagger = AddStrapButton(pnlYtzGroups, "Stop", 200, 222, 172, StrapButton.ButtonKind.Danger);
        btnYtzStopStagger.Enabled = false;

        lblYtzGroupInfo = AddStrapLabel(pnlYtzGroups, "Uses the Launcher page's target and each account's own overrides.",
            16, 260, 356, muted: true, StrapFonts.Small, height: 34);
        lblYtzGroupInfo.Tag = "dynamic";
        lblYtzGroupInfo.ForeColor = StrapPalette.Muted;

        _strapTips?.SetToolTip(btnYtzStaggerLaunch,
            "Launches every offline account in the group, one at a time, waiting the stagger between them. " +
            "Roblox web requests are still spaced 2.5-4.5 s apart, so very short staggers stretch a little.");

        btnYtzAssignTag.Click += (_, _) => AssignYtzTag(cmbYtzTag.Text);
        btnYtzClearTag.Click += (_, _) => AssignYtzTag(string.Empty);
        btnYtzStaggerLaunch.Click += BtnYtzStaggerLaunch_Click;
        btnYtzStopStagger.Click += (_, _) => _ytzStaggerCts?.Cancel();
    }

    // =====================================================================
    // Card layouts (relative to the card's real size; called by Form1.Layout.cs)
    // =====================================================================

    /// <summary>
    /// One row: "Quick-Join" caption, the link box (takes the spare width), a fixed slot for the
    /// detection pill (so the box never jumps when the pill text changes), then Join Selected and
    /// Join Group on the right. Everything is vertically centred in the card.
    /// </summary>
    private void LayoutYtzQuickJoin(Rectangle bounds)
    {
        if (!_ytzBuilt) return;

        pnlYtzQuickJoin.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);

        int pad = S(14), gap = S(10), h = bounds.Height;
        int buttonHeight = S(34);
        int by = (h - buttonHeight) / 2;

        int captionWidth = TextRenderer.MeasureText("Quick-Join", lblYtzQuickJoin.Font).Width + S(4);
        lblYtzQuickJoin.SetBounds(pad, (h - lblYtzQuickJoin.Height) / 2, captionWidth, lblYtzQuickJoin.Height);

        btnYtzJoinGroup.SetBounds(bounds.Width - pad - S(128), by, S(128), buttonHeight);
        btnYtzJoinSelected.SetBounds(btnYtzJoinGroup.Left - S(8) - S(136), by, S(136), buttonHeight);
        int leftOfButtons = btnYtzJoinSelected.Left;
        if (btnYtzLauncherRoutines != null) // v1.6: Squad Routines
        {
            btnYtzLauncherRoutines.SetBounds(btnYtzJoinSelected.Left - S(8) - S(116), by, S(116), buttonHeight);
            leftOfButtons = btnYtzLauncherRoutines.Left;
        }

        // Wide enough for the longest state ("NOT RECOGNISED" / "SHARE FAILED").
        int pillSlot = TextRenderer.MeasureText("NOT RECOGNISED", StrapFonts.Pill).Width + S(34);
        int pillLeft = leftOfButtons - gap - pillSlot;
        pillYtzQuickJoin.Location = new Point(pillLeft, (h - pillYtzQuickJoin.Height) / 2);

        int boxLeft = lblYtzQuickJoin.Right + gap;
        txtYtzQuickJoin.SetBounds(boxLeft, (h - txtYtzQuickJoin.Height) / 2, Math.Max(S(120), pillLeft - gap - boxLeft), txtYtzQuickJoin.Height);
    }

    /// <summary>The card's natural size (96-DPI design 380 x 306, scaled).</summary>
    private Size YtzGroupsNaturalSize => new(S(380), S(306));

    /// <summary>
    /// Rows: Tag [combo] [Assign] / selection note [Clear Tag] / Group [combo] /
    /// Stagger [n] seconds / [Staggered Launch][Stop] / info. Columns follow the card width;
    /// spare height is shared between the row gaps (at most 18 px extra each), the rest stays below.
    /// </summary>
    private void LayoutYtzGroupsCard(Rectangle bounds)
    {
        if (!_ytzBuilt) return;

        pnlYtzGroups.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);

        int pad = S(16), w = bounds.Width, rowH = S(34);
        int captionW = Math.Max(TextRenderer.MeasureText("Stagger", lblYtzStaggerCaption.Font).Width,
                                TextRenderer.MeasureText("Group", lblYtzGroupCaption.Font).Width) + S(8);
        int fieldX = pad + captionW;
        int buttonW = Math.Max(S(134), (w - 2 * pad) * 36 / 100);
        int buttonX = w - pad - buttonW;

        int top = pnlYtzGroups.ContentTop;
        int natural = YtzGroupsNaturalSize.Height;
        int rowGap = S(6) + Math.Min(S(18), Math.Max(0, bounds.Height - natural) / 5);

        int Row(int index) => top + index * (rowH + rowGap);
        int Mid(int index, int controlHeight) => Row(index) + (rowH - controlHeight) / 2;

        // Row 0: Tag.
        lblYtzTagCaption.SetBounds(pad, Mid(0, lblYtzTagCaption.Height), captionW, lblYtzTagCaption.Height);
        cmbYtzTag.SetBounds(fieldX, Mid(0, cmbYtzTag.Height), buttonX - S(8) - fieldX, cmbYtzTag.Height);
        btnYtzAssignTag.SetBounds(buttonX, Row(0), buttonW, rowH);

        // Row 1: selection note + Clear Tag.
        lblYtzSelectedTag.SetBounds(pad, Mid(1, lblYtzSelectedTag.Height), buttonX - S(8) - pad, lblYtzSelectedTag.Height);
        btnYtzClearTag.SetBounds(buttonX, Row(1), buttonW, rowH);

        // Row 2: launch group.
        lblYtzGroupCaption.SetBounds(pad, Mid(2, lblYtzGroupCaption.Height), captionW, lblYtzGroupCaption.Height);
        cmbYtzLaunchGroup.SetBounds(fieldX, Mid(2, cmbYtzLaunchGroup.Height), w - pad - fieldX, cmbYtzLaunchGroup.Height);

        // Row 3: stagger.
        lblYtzStaggerCaption.SetBounds(pad, Mid(3, lblYtzStaggerCaption.Height), captionW, lblYtzStaggerCaption.Height);
        nudYtzStagger.SetBounds(fieldX, Mid(3, nudYtzStagger.Height), S(60), nudYtzStagger.Height);
        lblYtzStaggerUnit.SetBounds(nudYtzStagger.Right + S(8), Mid(3, lblYtzStaggerUnit.Height),
            w - pad - nudYtzStagger.Right - S(8), lblYtzStaggerUnit.Height);

        // Row 4: launch / stop, half and half.
        int half = (w - 2 * pad - S(8)) / 2;
        btnYtzStaggerLaunch.SetBounds(pad, Row(4), half, rowH);
        btnYtzStopStagger.SetBounds(pad + half + S(8), Row(4), w - 2 * pad - half - S(8), rowH);

        // Row 5: two-line info.
        lblYtzGroupInfo.SetBounds(pad, Row(5) + S(2), w - 2 * pad, S(34));
    }

    // =====================================================================
    // Groups
    // =====================================================================

    private void RefreshYtzGroupLists()
    {
        if (!_ytzBuilt) return;

        List<string> tags = _accounts
            .Select(a => (a.GroupTag ?? string.Empty).Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Tag suggestions: the tags in use plus Main / Farm / Alt.
        string typed = cmbYtzTag.Text;
        cmbYtzTag.BeginUpdate();
        cmbYtzTag.Items.Clear();
        foreach (string tag in tags.Concat(new[] { "Main", "Farm", "Alt" }).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cmbYtzTag.Items.Add(tag);
        }
        cmbYtzTag.EndUpdate();
        cmbYtzTag.Text = typed;

        // Launch groups.
        string? oldTag = (cmbYtzLaunchGroup.SelectedItem as YtzGroupItem)?.Tag;
        bool oldAll = (cmbYtzLaunchGroup.SelectedItem as YtzGroupItem)?.AllAccounts ?? false;
        int oldIndex = cmbYtzLaunchGroup.SelectedIndex;

        cmbYtzLaunchGroup.BeginUpdate();
        cmbYtzLaunchGroup.Items.Clear();
        cmbYtzLaunchGroup.Items.Add(new YtzGroupItem("All alts (not Main)", null, false));
        cmbYtzLaunchGroup.Items.Add(new YtzGroupItem("All accounts", null, true));

        foreach (string tag in tags)
        {
            int count = _accounts.Count(a => string.Equals(a.GroupTag?.Trim(), tag, StringComparison.OrdinalIgnoreCase));
            cmbYtzLaunchGroup.Items.Add(new YtzGroupItem($"Tag: {tag}  ({count})", tag, false));
        }

        int select = 0;
        if (oldTag != null)
        {
            for (int i = 2; i < cmbYtzLaunchGroup.Items.Count; i++)
            {
                if (cmbYtzLaunchGroup.Items[i] is YtzGroupItem item &&
                    string.Equals(item.Tag, oldTag, StringComparison.OrdinalIgnoreCase))
                {
                    select = i;
                    break;
                }
            }
        }
        else if (oldAll || oldIndex == 1)
        {
            select = 1;
        }

        cmbYtzLaunchGroup.SelectedIndex = select;
        cmbYtzLaunchGroup.EndUpdate();

        UpdateYtzSelectedTag();
    }

    private void UpdateYtzSelectedTag()
    {
        if (!_ytzBuilt) return;

        SavedAccount? account = GetSelectedAccount();
        lblYtzSelectedTag.Text = account == null
            ? "Select an account in the list."
            : string.IsNullOrWhiteSpace(account.GroupTag)
                ? $"'{account.Alias}' has no tag."
                : $"'{account.Alias}' is tagged {account.GroupTag}.";

        btnYtzAssignTag.Enabled = account != null;
        btnYtzClearTag.Enabled = account != null && !string.IsNullOrWhiteSpace(account.GroupTag);
    }

    private void AssignYtzTag(string rawTag)
    {
        SavedAccount? account = GetSelectedAccount();
        if (account == null)
        {
            lblStatus.Text = "Select an account first, then assign a tag.";
            return;
        }

        string tag = (rawTag ?? string.Empty).Trim();
        if (tag.Length > YtzMaxTagLength) tag = tag[..YtzMaxTagLength];

        if (string.Equals(account.GroupTag ?? string.Empty, tag, StringComparison.Ordinal))
        {
            return;
        }

        string old = account.GroupTag ?? string.Empty;
        account.GroupTag = tag;

        if (!SaveAccountsToDisk())
        {
            account.GroupTag = old; // Nothing changed on disk; keep memory the same.
            return;
        }

        // The editor shows this account: keep its Group Tag box in step.
        if (ReferenceEquals(_editingAccount, account))
        {
            txtGroupTag.Text = tag;
        }

        RefreshList(account.Alias);
        RefreshYtzGroupLists();

        lblStatus.Text = tag.Length == 0
            ? $"Removed the group tag from '{account.Alias}'."
            : $"Tagged '{account.Alias}' as {tag}.";
    }

    private List<SavedAccount> GetYtzGroupAccounts(out string description)
    {
        var item = cmbYtzLaunchGroup.SelectedItem as YtzGroupItem;

        if (item?.Tag is { } tag)
        {
            description = $"tag '{tag}'";
            return _accounts.Where(a => string.Equals(a.GroupTag?.Trim(), tag, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (item?.AllAccounts == true)
        {
            description = "all accounts";
            return _accounts.ToList();
        }

        description = "all alts";
        return _accounts.Where(a => !a.IsMain).ToList();
    }

    private async void BtnYtzStaggerLaunch_Click(object? sender, EventArgs e)
    {
        if (_launchRunning || _groupActionRunning || _killing || IsDisposed) return;
        if (!TryBuildLaunchTarget(out LaunchTarget baseTarget)) return;

        List<SavedAccount> group = GetYtzGroupAccounts(out string description);
        await LaunchYtzStaggeredAsync(group, baseTarget, applyOverrides: true, description);
    }

    /// <summary>
    /// Phase 5: launches the offline accounts of a group one after another with the chosen
    /// stagger. Honours the Global Cooldown, the RAM Auto-Throttle, quarantined cookies and
    /// closing the app; Stop ends it between launches. Uses the same flags as Launch Group, so
    /// it never overlaps another batch.
    /// </summary>
    private async Task LaunchYtzStaggeredAsync(List<SavedAccount> group, LaunchTarget baseTarget, bool applyOverrides, string description)
    {
        if (_launchRunning || _groupActionRunning || _killing || IsDisposed) return;

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return;
        }

        if (_farmManager != null && _farmManager.IsRamThrottled)
        {
            lblStatus.Text = "Staggered launch on hold: system RAM is above 92% (Auto-Throttle High RAM).";
            return;
        }

        List<SavedAccount> batch = group
            .Where(a => !_processes.IsAccountRunning(a.Alias) && !_processes.HasPendingLaunch(a.Alias))
            .Select(a => a.Clone())
            .ToList();
        int alreadyRunning = group.Count - batch.Count;

        if (batch.Count == 0)
        {
            lblStatus.Text = group.Count == 0
                ? $"Staggered launch: no accounts in {description}."
                : $"Staggered launch: every account in {description} is already running.";
            return;
        }

        int staggerSeconds = (int)nudYtzStagger.Value;
        bool autoMinimize = chkAutoMinimize.Checked;

        _ytzStaggerCts?.Dispose();
        _ytzStaggerCts = CancellationTokenSource.CreateLinkedTokenSource(_launchCts.Token);
        CancellationToken token = _ytzStaggerCts.Token;

        _groupActionRunning = true;
        _launchRunning = true;
        SetYtzBatchUi(running: true);

        var failures = new List<string>();
        int launched = 0;
        int skipped = 0;
        string? stopReason = null;

        try
        {
            await UpdateClientIfMismatchAsync();

            for (int i = 0; i < batch.Count; i++)
            {
                if (token.IsCancellationRequested || _killing || IsDisposed) { stopReason = "stopped"; break; }
                if (RobloxLauncher.IsGlobalCooldownActive) { stopReason = "the Global Cooldown started"; break; }
                if (_farmManager != null && _farmManager.IsRamThrottled) { stopReason = "system RAM went above 92%"; break; }

                SavedAccount account = batch[i];

                if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
                {
                    skipped++;
                    failures.Add($"{account.Alias}: {FarmAutomationManager.QuarantinedReasonText}");
                    continue;
                }

                lblStatus.Text = $"Staggered launch ({description}): {i + 1} of {batch.Count}: {account.Alias}...";
                lblYtzGroupInfo.Text = $"Launching {i + 1} of {batch.Count}: {account.Alias}";

                try
                {
                    string targetError = string.Empty;
                    LaunchTarget? target = applyOverrides
                        ? ResolveAccountTarget(account, baseTarget, out targetError)
                        : baseTarget;

                    if (target == null)
                    {
                        failures.Add($"{account.Alias}: {targetError}");
                        continue;
                    }

                    await LaunchTargetAndTrackAsync(account, target, false, 0, autoMinimize);
                    launched++;
                }
                catch (Exception ex)
                {
                    string message = RobloxLauncher.DescribeLaunchError(ex, out string title);
                    failures.Add($"{account.Alias} ({title}): {message.Split('\n')[0]}");

                    if (RobloxLauncher.IsGlobalCooldownActive) { stopReason = "the Global Cooldown started"; break; }
                }

                if (i < batch.Count - 1)
                {
                    lblYtzGroupInfo.Text = $"{i + 1} of {batch.Count} done. Next in {staggerSeconds} s...";

                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(staggerSeconds), token);
                    }
                    catch (OperationCanceledException)
                    {
                        stopReason = "stopped";
                        break;
                    }
                }
            }
        }
        finally
        {
            _launchRunning = false;
            _groupActionRunning = false;

            if (!IsDisposed)
            {
                SetYtzBatchUi(running: false);
            }
        }

        if (IsDisposed || _launchCts.IsCancellationRequested) return;

        string runningNote = alreadyRunning > 0 ? $", {alreadyRunning} already running" : string.Empty;
        string skippedNote = skipped > 0 ? $", {skipped} quarantined" : string.Empty;
        int failed = failures.Count - skipped;

        string summary = stopReason != null
            ? $"Staggered launch ({description}) {(stopReason == "stopped" ? "stopped" : "stopped because " + stopReason)}: {launched} of {batch.Count} launched{runningNote}{skippedNote}."
            : failed <= 0
                ? $"Staggered launch complete ({description}): {launched} of {batch.Count} launched{runningNote}{skippedNote}."
                : $"Staggered launch finished ({description}): {launched} of {batch.Count} launched, {failed} failed{runningNote}{skippedNote}.";

        lblStatus.Text = summary;
        lblYtzGroupInfo.Text = $"Last run: {launched} of {batch.Count} launched" + (failed > 0 ? $", {failed} failed." : ".");

        // Phase 8: rich Discord webhook alert.
        YtzHookGroupDone(description, launched, batch.Count, failed, skipped, alreadyRunning, stopReason, failures);
        if (launched > 0 && stopReason == null) _ = AutoTileYtzAfterGroupLaunchAsync(); // v2.0: Potato Mode for All Alts

        if (failed > 0)
        {
            MessageBox.Show(
                $"{launched} of {batch.Count} account(s) launched ({description}).\n\n" +
                "The following account(s) were not launched:\n\n" + string.Join("\n", failures),
                "Staggered Launch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SetYtzBatchUi(bool running)
    {
        SetLaunchButtonsEnabled(!running);
        btnLaunchGroup.Enabled = !running;
        btnCloseGroup.Enabled = !running;
        btnYtzStaggerLaunch.Enabled = !running;
        btnYtzJoinSelected.Enabled = !running;
        btnYtzJoinGroup.Enabled = !running;
        btnYtzStopStagger.Enabled = running;
    }

    // =====================================================================
    // Quick-Join
    // =====================================================================

    private long LauncherFallbackPlaceId()
    {
        return long.TryParse(txtPlaceId.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0 ? id : 0;
    }

    private void UpdateYtzQuickJoinPill()
    {
        if (YtzShowPlayerPill(txtYtzQuickJoin, pillYtzQuickJoin)) return; // v1.9: @username

        QuickJoinInput parsed = QuickJoinParser.Parse(txtYtzQuickJoin.Text, LauncherFallbackPlaceId());

        (string text, Color color) = parsed.Kind switch
        {
            QuickJoinKind.ShareLink => ("SHARE LINK", StrapPalette.Blue),
            QuickJoinKind.PrivateServer => ("VIP SERVER", StrapPalette.Emerald),
            QuickJoinKind.JobId => ("JOBID", StrapPalette.Emerald),
            QuickJoinKind.PublicPlace => ("PUBLIC", StrapPalette.Amber),
            QuickJoinKind.Invalid => ("NOT RECOGNISED", StrapPalette.Coral),
            _ => ("EMPTY", StrapPalette.Muted)
        };

        pillYtzQuickJoin.SetState(text, color);
        _strapTips?.SetToolTip(pillYtzQuickJoin, parsed.Message);
    }

    /// <summary>
    /// Parses the Quick-Join box into a launch target. A share link is resolved with
    /// cookieAccount's cookie. Shows the problem and returns null when it cannot.
    /// </summary>
    private async Task<LaunchTarget?> ResolveYtzQuickJoinAsync(SavedAccount cookieAccount,
        TextBox? box = null, StrapPill? pill = null, long? fallbackPlaceId = null)
    {
        // Phase 7: the Solo Home page passes its own Quick-Join box and pill.
        box ??= txtYtzQuickJoin;
        pill ??= pillYtzQuickJoin;

        // v1.9: "@username" / "user:123" / a profile link joins that player.
        if (PlayerJoiner.ParsePlayerReference(box.Text, requirePrefix: true) is string playerRef)
        {
            return await ResolveYtzPlayerJoinAsync(cookieAccount, playerRef, pill);
        }

        QuickJoinInput parsed = QuickJoinParser.Parse(box.Text, fallbackPlaceId ?? LauncherFallbackPlaceId());

        if (parsed.Kind is QuickJoinKind.Empty or QuickJoinKind.Invalid)
        {
            MessageBox.Show(parsed.Message, "Quick-Join", MessageBoxButtons.OK, MessageBoxIcon.Information);
            box.Focus();
            return null;
        }

        if (parsed.Kind != QuickJoinKind.ShareLink)
        {
            return parsed.ToTarget();
        }

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return null;
        }

        string cookie;
        try
        {
            cookie = StorageManager.DecryptToken(cookieAccount.EncryptedCookie) ?? string.Empty;
        }
        catch
        {
            cookie = string.Empty;
        }

        if (cookie.Length == 0)
        {
            MessageBox.Show($"'{cookieAccount.Alias}' has no readable cookie, so the share link cannot be resolved.",
                "Quick-Join", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        pill.SetState("RESOLVING", StrapPalette.Blue);
        lblStatus.Text = $"Quick-Join: resolving the share link with '{cookieAccount.Alias}'...";
        btnYtzJoinSelected.Enabled = false;
        btnYtzJoinGroup.Enabled = false;

        try
        {
            ResolvedShareLink link = await RobloxLauncher.ResolveShareLinkAsync(cookie, parsed.ShareCode ?? string.Empty, _launchCts.Token);
            pill.SetState("VIP SERVER", StrapPalette.Emerald);
            _strapTips?.SetToolTip(pill, $"Share link resolved: private server of place {link.PlaceId}.");
            return LaunchTarget.Private(link.PlaceId, link.LinkCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_launchCts.IsCancellationRequested)
        {
            pill.SetState("SHARE FAILED", StrapPalette.Coral);
            string message = ex is HttpRequestException or InvalidCookieException
                ? ex.Message
                : RobloxLauncher.DescribeLaunchError(ex, out _);
            lblStatus.Text = "Quick-Join: the share link could not be resolved.";
            MessageBox.Show(message + "\n\nTip: open the link in a browser and paste the address with privateServerLinkCode=... instead.",
                "Quick-Join", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
        finally
        {
            if (!IsDisposed && !_launchRunning)
            {
                btnYtzJoinSelected.Enabled = true;
                btnYtzJoinGroup.Enabled = true;
            }
        }
    }

    private async void BtnYtzJoinSelected_Click(object? sender, EventArgs e)
    {
        if (_launchRunning || _groupActionRunning || _killing || IsDisposed) return;

        SavedAccount? account = GetSelectedAccount();
        if (account == null)
        {
            MessageBox.Show("Select an account on the Accounts page first.", "Quick-Join",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
        {
            lblStatus.Text = $"Quick-Join: '{account.Alias}' is quarantined ({FarmAutomationManager.QuarantinedReasonText}).";
            return;
        }

        LaunchTarget? target = await ResolveYtzQuickJoinAsync(account);
        if (target == null || IsDisposed || _launchRunning) return;

        await LaunchSingleWithUiAsync(account, target);
    }

    private async void BtnYtzJoinGroup_Click(object? sender, EventArgs e)
    {
        if (_launchRunning || _groupActionRunning || _killing || IsDisposed) return;

        List<SavedAccount> group = GetYtzGroupAccounts(out string description);
        SavedAccount? first = group.FirstOrDefault(a => _farmManager == null || !_farmManager.IsAccountQuarantined(a.Alias));

        if (first == null)
        {
            lblStatus.Text = $"Quick-Join: no usable accounts in {description} (choose the group on the Accounts page).";
            return;
        }

        LaunchTarget? target = await ResolveYtzQuickJoinAsync(first);
        if (target == null || IsDisposed) return;

        // The exact server for everyone: per-account overrides are ignored on purpose.
        await LaunchYtzStaggeredAsync(group, target, applyOverrides: false, description);
    }

    // =====================================================================
    // Telemetry strip (Performance & System)
    // =====================================================================

    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _ytzCpuSamples = new();
    private DateTime _ytzTelemetryAt = DateTime.MinValue;
    private DateTime _ytzPotatoAt = DateTime.MinValue;
    private string _ytzPotatoText = "Potato textures: --";
    private Color _ytzPotatoColor = StrapPalette.Muted;

    private void BuildYtzTelemetryStrip(Control parent, Rectangle bounds)
    {
        pnlYtzTelemetry = NewStrapCard(parent, string.Empty, string.Empty, bounds);
        pnlYtzTelemetry.Name = "pnlYtzTelemetry";

        Label Make(int x, int width)
        {
            Label label = AddStrapLabel(pnlYtzTelemetry, "--", x, 9, width, muted: false, StrapFonts.BodySemibold);
            label.Tag = "dynamic";
            return label;
        }

        lblYtzTelClients = Make(16, 170);
        lblYtzTelRam = Make(194, 190);
        lblYtzTelCpu = Make(392, 150);
        lblYtzTelPotato = Make(550, 386);
        lblYtzTelPotato.Font = StrapFonts.Body;

        _strapTips?.SetToolTip(lblYtzTelPotato,
            "Estimate only: vanilla texture size (width x height x 4 bytes + mipmaps) of every image the potato set replaces, " +
            "times the running clients while the Multi-Alt Potato profile is applied. Real savings depend on what each game loads.");

        RefreshYtzTelemetry(force: true);
    }

    /// <summary>Samples RobloxPlayerBeta (at most every 1.5 s) and updates the strip. Never throws.</summary>
    private void RefreshYtzTelemetry(bool force = false)
    {
        if (pnlYtzTelemetry == null || lblYtzTelClients == null || lblYtzTelRam == null ||
            lblYtzTelCpu == null || lblYtzTelPotato == null)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (!force && (now - _ytzTelemetryAt).TotalMilliseconds < 1500) return;
        _ytzTelemetryAt = now;

        int count = 0;
        long ramBytes = 0;
        double cpuSeconds = 0;
        double wallSeconds = 0;
        var seen = new HashSet<int>();

        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("RobloxPlayerBeta");
        }
        catch
        {
            processes = Array.Empty<Process>();
        }

        foreach (Process process in processes)
        {
            try
            {
                if (process.HasExited) continue;

                process.Refresh();
                count++;
                ramBytes += process.WorkingSet64;

                TimeSpan cpu = process.TotalProcessorTime;
                seen.Add(process.Id);

                if (_ytzCpuSamples.TryGetValue(process.Id, out var previous))
                {
                    double wall = (now - previous.At).TotalSeconds;
                    if (wall > 0.2)
                    {
                        cpuSeconds += Math.Max(0, (cpu - previous.Cpu).TotalSeconds);
                        wallSeconds = Math.Max(wallSeconds, wall);
                    }
                }

                _ytzCpuSamples[process.Id] = (cpu, now);
            }
            catch
            {
                // Exited or access denied: skip it.
            }
            finally
            {
                process.Dispose();
            }
        }

        foreach (int pid in _ytzCpuSamples.Keys.Where(p => !seen.Contains(p)).ToList())
        {
            _ytzCpuSamples.Remove(pid);
        }

        double cpuPercent = wallSeconds > 0
            ? Math.Clamp(cpuSeconds / (wallSeconds * Environment.ProcessorCount) * 100.0, 0, 100)
            : 0;

        lblYtzTelClients.Text = $"● {count} client{(count == 1 ? string.Empty : "s")} running";
        lblYtzTelClients.ForeColor = count > 0 ? StrapPalette.Emerald : StrapPalette.Muted;

        lblYtzTelRam.Text = $"RAM {(ramBytes / 1048576.0).ToString("N0", CultureInfo.CurrentCulture)} MB";
        lblYtzTelRam.ForeColor = StrapPalette.Text;

        lblYtzTelCpu.Text = count == 0 ? "CPU 0%" : wallSeconds > 0 ? $"CPU {cpuPercent:0}%" : "CPU ...";
        lblYtzTelCpu.ForeColor = cpuPercent >= 80 ? StrapPalette.Coral : cpuPercent >= 50 ? StrapPalette.Amber : StrapPalette.Text;

        if (force || (now - _ytzPotatoAt).TotalSeconds >= 10 || _ytzPotatoText.EndsWith("...", StringComparison.Ordinal))
        {
            _ytzPotatoAt = now;
            UpdateYtzPotatoEstimate(count);
        }

        lblYtzTelPotato.Text = _ytzPotatoText;
        lblYtzTelPotato.ForeColor = _ytzPotatoColor;
    }

    private void UpdateYtzPotatoEstimate(int clients)
    {
        AssetModManager? mods = _strapMods;
        if (mods == null)
        {
            _ytzPotatoText = "Potato textures: --";
            _ytzPotatoColor = StrapPalette.Muted;
            return;
        }

        ModStatus status = mods.GetStatus();
        bool applied = status.AppliedProfile.Contains("Potato", StringComparison.OrdinalIgnoreCase);

        if (status.PotatoFileCount == 0)
        {
            _ytzPotatoText = "Potato textures: not generated";
            _ytzPotatoColor = StrapPalette.Muted;
            return;
        }

        long perClient = mods.GetPotatoSavingsEstimatePerClient();
        if (perClient < 0)
        {
            _ytzPotatoText = "Potato textures: estimating...";
            _ytzPotatoColor = StrapPalette.Muted;
            return;
        }

        double perClientMb = perClient / 1048576.0;

        if (applied)
        {
            double totalMb = perClientMb * Math.Max(0, clients);
            _ytzPotatoText = clients > 0
                ? $"Potato ON: ~{totalMb:N0} MB RAM/VRAM saved (est., {clients} x {perClientMb:N0} MB)"
                : $"Potato ON: ~{perClientMb:N0} MB saved per client (est.)";
            _ytzPotatoColor = StrapPalette.Emerald;
        }
        else
        {
            _ytzPotatoText = $"Potato off: would save ~{perClientMb:N0} MB per client (est.)";
            _ytzPotatoColor = StrapPalette.Muted;
        }
    }

    // =====================================================================
    // Accounts list rows
    // =====================================================================

    /// <summary>
    /// Phase 5: the YTZStrap account row (Dark Mode): alternating dark rows, an emerald-tinted
    /// selection with a 3px emerald edge, a status dot, the usual display text and a status
    /// badge on the right: IN-GAME (joined a server), ONLINE (client running, no server seen
    /// yet), LAUNCHING, EXPIRED (cookie) or OFFLINE.
    /// </summary>
    private void DrawYtzAccountRow(DrawItemEventArgs e)
    {
        Graphics g = e.Graphics;
        Rectangle bounds = e.Bounds;
        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

        Color back = selected
            ? ThemeManager.GridSelectionDark
            : (e.Index % 2 == 1 ? ThemeManager.GridRowAltDark : lstAccounts.BackColor);

        using (var fill = new SolidBrush(back))
        {
            g.FillRectangle(fill, bounds);
        }

        if (e.Index < 0 || e.Index >= _accounts.Count) return;

        SavedAccount account = _accounts[e.Index];
        bool running = _processes.IsAccountRunning(account.Alias);
        bool pending = !running && _processes.HasPendingLaunch(account.Alias);
        bool expired = _expiredAliases.Contains(account.Alias);
        bool inGame = running && _strapServerTracker?.FindByAlias(account.Alias) != null;

        (string badge, Color badgeColor) =
            inGame ? ("IN-GAME", StrapPalette.Emerald)
            : running ? ("ONLINE", StrapPalette.Blue)
            : pending ? ("LAUNCHING", StrapPalette.Amber)
            : expired ? ("EXPIRED", StrapPalette.Coral)
            : ("OFFLINE", StrapPalette.Muted);

        if (selected)
        {
            using var bar = new SolidBrush(StrapPalette.Accent);
            g.FillRectangle(bar, bounds.Left, bounds.Top + 2, 3, bounds.Height - 4);
        }

        SmoothingMode oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int dot = Math.Max(8, bounds.Height / 3);
        using (var brush = new SolidBrush(running ? badgeColor : Color.FromArgb(90, StrapPalette.Muted)))
        {
            g.FillEllipse(brush, bounds.Left + 10, bounds.Top + (bounds.Height - dot) / 2, dot, dot);
        }

        // Badge on the right.
        Font badgeFont = StrapFonts.Pill;
        Size badgeText = TextRenderer.MeasureText(g, badge, badgeFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        int badgeHeight = Math.Min(bounds.Height - 4, badgeText.Height + 6);
        int badgeWidth = badgeText.Width + 14;
        var pill = new Rectangle(bounds.Right - badgeWidth - 8, bounds.Top + (bounds.Height - badgeHeight) / 2, badgeWidth, badgeHeight);

        using (GraphicsPath path = StrapUi.RoundedRect(new RectangleF(pill.X, pill.Y, pill.Width, pill.Height), pill.Height / 2f))
        using (var pillFill = new SolidBrush(StrapPalette.Blend(back, badgeColor, 0.20f)))
        using (var pillPen = new Pen(StrapPalette.Blend(back, badgeColor, 0.55f), 1))
        {
            g.FillPath(pillFill, path);
            g.DrawPath(pillPen, path);
        }

        g.SmoothingMode = oldMode;

        TextRenderer.DrawText(g, badge, badgeFont, pill, badgeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        int textLeft = bounds.Left + 10 + dot + 8;
        int textRight = DrawYtzAccountStatusPills(g, account, back, bounds, pill.Left - 2, textLeft); // v1.6: status pills
        var textBounds = new Rectangle(textLeft, bounds.Top, Math.Max(0, textRight - textLeft - 6), bounds.Height);
        Color textColor = expired ? StrapPalette.Coral : selected ? Color.White : StrapPalette.Text;
        Font font = account.IsMain ? StrapFonts.BodySemibold : (e.Font ?? lstAccounts.Font);

        TextRenderer.DrawText(g, GetAccountDisplayText(account), font, textBounds, textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}
