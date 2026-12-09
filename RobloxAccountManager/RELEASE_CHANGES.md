## What's new in v2.1

### Windows Optimization tab
- A new **Windows Optimization** item in the sidebar, in both modes. In Solo Strap it sits under Presets; in Multi-Alt it sits right under Performance.
- A banner explains that these settings tune **Windows itself**, completely outside Roblox: no Roblox file, memory or network packet is ever altered.
- Six cards, each with a plain-English explanation, the exact change, a live **Optimized / Windows Default** status pill and your current values:
  1. **Windows Network Throttling Disabled:** NetworkThrottlingIndex = 0xffffffff and SystemResponsiveness = 10.
  2. **TCP Nagle Packet Batching Disabled:** TcpNoDelay = 1 and TcpAckFrequency = 1 on active IPv4 adapters. This makes server joins and web / API replies snappier; in-game traffic is UDP.
  3. **MMCSS High GPU & CPU Game Priority:** the Games task gets GPU Priority 8, Priority 6, Scheduling Category High and SFIO Priority High.
  4. **Foreground Input & Frame Quantum Boost:** Win32PrioritySeparation = 38 (0x26).
  5. **Background Game DVR Capture Disabled:** GameDVR_Enabled = 0 and AppCaptureEnabled = 0 (your account).
  6. **High / Ultimate Performance Power Plan:** Ultimate Performance where available, otherwise High Performance.
- Two buttons:
  - **Optimize Windows for Gaming (Admin)**.
  - **Restore Windows Defaults**, enabled whenever a backup exists or a setting is optimized.

### Consent, backup and 1-click restore
- **Consent dialog:** it lists all six exact changes and confirms that Roblox is never modified, that Windows asks for Administrator (UAC) approval, and that every original is backed up. **Accept & Optimize (Admin)** stays disabled until you tick "I understand these changes apply to Windows on my PC and agree to apply them".
- **Backup:** before anything changes, every original value and your active power plan are saved to `StrapData\windows_system_backup.json`, including whether each value existed. An original that is already saved is never overwritten.
- **One elevated helper:** all the changes run in a single Windows PowerShell with Administrator rights, through Windows' own UAC prompt. If you decline UAC, nothing changes.
- **Restore Windows Defaults:**
  - Puts every value back exactly, and removes values that didn't exist before.
  - Re-activates your original power plan, and deletes a power plan YTZStrap had to create.
  - Updates the status pills right away.
- **Uninstalling YTZStrap restores them too.** If that restore can't finish, the backup is kept.
