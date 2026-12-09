## What's new in v2.4

### Repair Wizard
- A new **Repair Wizard** page next to the Health Dashboard (sidebar **Health Dashboard**, then **Repair Wizard** at the top right), in both Solo Strap and Multi-Alt.
- Shows the current **Health Score** and band, and every **active issue** from the Health Dashboard, most costly first, with its **severity**, **description**, **recommended fix** and **repair availability**:
  - **Safe · 1-click:** uses only YTZStrap's own settings and files.
  - **Needs approval (UAC):** changes Windows, so it always asks first.
  - **Manual:** needs you (for example a network cable or closing programs). The wizard shows the recommended fix.
- **Fix Selected Issue** repairs the highlighted issue (double-clicking a row does the same). **Fix All Safe Issues** runs every safe repair. **Re-check** samples everything again.

### Supported repairs
All of them reuse YTZStrap features that already existed:
- **Power plan and missing Windows settings:** re-applies **Windows Optimization**. As before, you see the consent dialog, your settings are backed up, and Windows' UAC prompt appears. Restore stays one click. This repair only runs when you ask for it.
- **Timer resolution, client priority and EcoQoS:** re-applies **Solo Game Boost** (1 ms timer, High priority, no power throttling for your Main client). If Solo Game Boost is off, only a manual fix turns it on.
- **Theme sync:** rebuilds the Roblox UI tint in YTZStrap's isolated client. The originals stay backed up.
- **Isolated client:** rebuilds YTZStrap's own client copy for the installed Roblox version. Stock Roblox is only read.
- **DNS:** not repaired. YTZStrap only benchmarks resolvers and never changes which DNS Windows uses. Compare them on Low Latency & Network.
- Nothing ever touches Roblox's memory, network traffic, security or program code.

### Auto Heal (optional, off by default)
- **Automatically Repair Safe Issues** checks health once a minute and repairs a safe issue **once** when it appears.
- The same issue is not repaired automatically again for 24 hours, even if the repair failed, so it can never loop.
- Auto Heal never changes Windows settings and never switches on a setting you turned off. Theme and isolated-client repairs wait until Roblox is closed.
- It never runs during automated checks (`--no-background-tune` / `--layout-audit`).

### Repair History
- Every repair is recorded with its **date and time**, **issue**, **action taken**, **result** and **notes**. Repairs made by Auto Heal are marked.
- Stored only on this PC in `StrapData\repair_history.json` (the newest 200). Personal paths and names are replaced with placeholders such as `%LOCALAPPDATA%`.
- No telemetry and no cloud sync.
