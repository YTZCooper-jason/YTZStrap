## What's new in v2.5

The sidebar section is now **Health & Diagnostics**, with four pages: **Health Dashboard**, **Repair Wizard**, **Diagnostics** and **Maintenance**. All four work the same in Solo Strap and Multi-Alt.

### Diagnostics & Analytics Center
- **Current Health:** the score, its band, the number of active issues, and **Export Diagnostic Package**.
- **Health History:** the current, best, worst and average score, and the **last-hour trend** (for example ↑ +6).
- **Health Score Over Time:** the last 60 minutes as a line graph, with the Excellent / Good / Needs Attention thresholds marked.
- **Repair Activity Over Time:** repairs per hour over the last 24 hours, with successful and failed repairs shown in separate colours.
- **Recent Issues**, **Recent Repairs**, and **Repair Analytics**: most common issue, most successful repair, and Auto Heal, manual, failed and total repairs.

### Maintenance Suite
- **Scheduled Maintenance:** choose **Disabled**, **Run at Startup**, **Daily** or **Weekly**, and the tasks to run:
  - **Health Scan:** a fresh, full health check.
  - **Diagnostics Refresh:** recomputes history, analytics and recommendations.
  - **Safe Repairs:** the same safe repairs and limits as Auto Heal.
  - **Save Report:** a privacy-scrubbed report in `StrapData\Reports` (the newest 10 are kept).
- **Run Maintenance Now** runs the selected tasks once.
- Each scheduled time runs once:
  - A failed run is not retried in a loop.
  - A missed daily or weekly run happens once at the next start.
  - Safe repairs still run at most once per issue a day and never change Windows settings.
- The **Next Scheduled Maintenance** and **Recent Maintenance Activity** cards show when the next run is due and what the last runs did.

### Smart Recommendations
- Recommendations come from your health and repair history: the most common issue, the most failed repair, how often repairs ran this week, the health trend and the average score.
- Each one shows the **recommendation**, its **reason**, **severity** and a **suggested action**. Examples: *Run Windows Optimization*, *Review Theme Sync*, *Investigate Network Health*, *Rebuild Isolated Client*.
- The **Recommendation Summary** card shows the top item and the counts by severity.
- Recommendations come from built-in rules on this PC: no AI service and no cloud.

### Health Snapshots
- **Save Snapshot** stores the score, band, active issues, a diagnostics summary and repair statistics in `StrapData\Snapshots` (the newest 30 are kept).
- **Load Snapshot** picks a baseline. **Compare** shows the score, issue count and repair count differences since then, with an *Improved* / *Declined* verdict and the resolved and new issues.
- Snapshots contain no names, paths or addresses.

### Export Diagnostic Package
- Saves `YTZStrap-Diagnostic-Package-YYYYMMDD-HHMMSS.zip` wherever you choose. It contains:
  - the Diagnostic Report
  - a Health Summary
  - a Repair History Summary
  - an Analytics Summary (with recommendations)
  - Snapshot Information
- User names, machine names, file paths, IP addresses and other personal information are removed. Nothing is uploaded.

### Polish
- Long sidebar labels such as "Windows Optimization" are now shown in full, and so is the sidebar credit line, "Built by YTZ / Cooper_jason".
- Tidier status lines and spacing across the health pages, the Repair Wizard and the Diagnostics Center.

### Under the hood
- Everything is built on the existing health monitor, repair history, analytics and Auto Heal timer. There is no second monitor and no duplicate storage.
- The health history keeps one score every 15 seconds for the last hour. A light, read-only health sample runs once a minute.
- During automated checks (`--layout-audit`), no maintenance runs and no files are written. With `--no-background-tune`, no repair runs.
