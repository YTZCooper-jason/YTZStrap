## What's new in v2.3

### Health Dashboard
- A new **Health Dashboard** item in the sidebar, in both modes (Solo Strap: under Windows Optimization; Multi-Alt: under Windows Optimization).
- A live **Health Score from 0 to 100**, with its band in the theme's status colours: **90-100 Excellent**, **75-89 Good**, **50-74 Needs Attention**, **0-49 Poor**.
- Four sections, each row with a colour-coded status dot:
  - **System Health:** current power plan, Windows Game Mode, timer resolution, available and total RAM, Windows uptime.
  - **Process Health:** Roblox process detected, Main protected client detected, the Main client's priority, its EcoQoS (power throttling) state, and Solo Boost status.
  - **Network Health:** active DNS profile (provider name only, never an address), live game ping, and connection type and speed.
  - **YTZStrap Status:** active FastFlag profile and preset, Roblox UI theme sync, the isolated client, the last Windows Optimization time (with how many of the six are active), and the current version.
- Hover any row for the details and the recommended fix. The Network card shows the top fix for the biggest issue, and **Refresh Now** re-checks everything immediately.

### How the score works
- Each check has a weight. Good counts fully, a warning counts half, and a critical problem counts nothing.
- Checks that don't apply right now (no game running, a feature switched off) are left out, so they never lower the score.

### Light and safe
- Everything is read-only: registry reads, Windows memory and timer queries, and query-only process reads. Nothing is changed.
- During automated checks (`--no-background-tune` / `--layout-audit`), no Roblox process is opened.
- The dashboard only polls while it is on screen (every 3 seconds). Slower checks, such as the power plan, the theme manifest and the isolated client, are cached for a minute.
- It reuses YTZStrap's existing services (Solo Game Boost, Windows Optimization, Low Latency & Network, Client Theme Sync and the isolated client manager) rather than repeating their logic.
- Built as a foundation for Auto Heal, a Repair Wizard, Diagnostics Export, Historical Tracking and Performance Graphs.
