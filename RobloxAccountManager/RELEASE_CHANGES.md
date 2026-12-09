## What's new in v2.6

v2.6 is a quality release: it improves what is already in YTZStrap instead of adding major new systems.

### History: Day, Week and Month
- A new **History** page in **Health & Diagnostics**, in both Solo Strap and Multi-Alt.
- Pick **Day**, **Week** or **Month** to see:
  - the average, best and worst score, the change over the period, and the number of score points;
  - a health score graph with the Excellent / Good / Needs Attention lines;
  - repairs in the period (succeeded, failed, by Auto Heal, most repaired issue), and repair activity per hour or per day.
- Built only from what YTZStrap already stores on this PC: the live last hour, saved snapshots, maintenance runs and the repair history. No new storage, and nothing is uploaded.
- **Where This Comes From** shows how many points each source gave, and **Save Snapshot Now** adds today's score.

### Clearer recommendations
- Each recommendation now says **how many score points its issue costs**, and whether the issue keeps coming back.
- Severity follows the issue's own health level and goes **up one step when an issue keeps recurring**. Wi-Fi alone stays informational, because it is your choice.
- Recommendations are **grouped by area** (Overall, System, Network, YTZStrap, Repairs) and ordered by severity, then by impact.
- The tooltips and the diagnostic package show the area, severity and impact of each one.

### Performance
- **Lighter health checks.** Each check now reads the network adapter once instead of three times. A typical refresh went from about 65 ms to about 41 ms.
- **Fewer background checks.** While no health page is open, the slower checks (power plan, theme, isolated client) run every 5 minutes instead of every minute, so the once-a-minute health check starts powercfg 12 times an hour instead of 60.
- **Snapshots are read once.** The Maintenance and History pages no longer re-read every snapshot file on each refresh: listing 30 snapshots went from about 50 ms to under 1 ms, and a diagnostic package builds about 10x faster.
- **Steadier grids.** The Repair Wizard and Maintenance grids only rebuild when their rows actually change, so scrolling, selection and tooltips stay put between refreshes.

### Reliability
- **Damaged files are kept.** A damaged settings file or repair history is no longer silently overwritten. A copy is kept as `.damaged`, and a damaged settings file is reported in the status bar.
- **Settings are checked on load.** Empty values come back as their defaults. The maintenance schedule, tasks, last run and log are made valid.
- **Repair history is cleaned on load.** Entries without a time or dated in the future are dropped, and the newest 200 are kept in order.
- **Snapshots are safer.** They are written to a temporary file first, so a crash never leaves half a file. Hand-edited snapshots with missing parts still load, with their score and band made consistent.

### Accessibility
- **Visible keyboard focus.** Every button shows a clear focus ring, including the gold buttons, where it used to be invisible. Choice bars show a stronger focus border.
- **Home / End** jump to the first and last choice on choice bars.
- **Screen readers** announce buttons, sidebar pages, choice bars (with the selected choice), sliders and graphs correctly.

### Onboarding and polish
- **New installs** see a short **Welcome** once: where to start, the two modes, faster games, health, customization, help tooltips and privacy.
- The unused "Strap-managed Roblox updates (coming soon)" setting was removed. Older settings files still load.
- A shorter Health & Diagnostics subtitle fits beside its five pages, and the recommendation columns are rebalanced so titles fit.
