## What's new in v2.2

### One clean version on disk after every update or install
- **Update swapper:** as soon as the previous YTZStrap.exe exits, the verified `Updates\YTZStrap-update.exe` replaces `%LocalAppData%\YTZStrap\YTZStrap.exe`, the previous version's `YTZStrap.exe.old` is deleted at once, and the `Updates\` staging folder is emptied before the new version starts.
- **Startup sweep:** the moment the new version starts, a fast clean-up pass (with a brief retry while Windows Defender lets go of a file) deletes any `*.old` file in `%LocalAppData%\YTZStrap\`, leftover files in `Updates\`, and older `YTZStrap-v*.Installer.exe` files in your Downloads folder whose version is lower than the one running. A newer update you chose to launch later is kept, and no other folder is touched.
- **Installer:** installing from a downloaded `YTZStrap-vX.Y.Installer.exe` renames the previous `YTZStrap.exe` aside, puts the new one in place and deletes the old one immediately (if the move fails, the previous version is put back). Older installers in Downloads are removed too.

### Windows Optimization: native, idempotent, crash-proof
- **No more PowerShell.** Optimize and Restore now start `YTZStrap.exe` itself with Administrator rights through Windows' own UAC prompt (`--win-opt-apply` / `--win-opt-restore` with the backup file). That small, window-less mode writes the registry with .NET's `Microsoft.Win32.Registry` and runs `powercfg.exe` directly. This removes the Windows Defender behavior-monitoring locks (`DELETE_PENDING` / access denied) that the elevated PowerShell script triggered, and the silent crash on repeated clicks.
- **Safe to press again and again.** Every step of Apply and Restore (power plan lookup and creation, each registry group, the status pill refresh) is guarded. A second Apply keeps your saved originals, reuses an existing Ultimate Performance plan instead of creating a duplicate, and never closes the main window.
- **Locked down.** The elevated mode only accepts `windows_system_backup.json` and only writes the documented values of the six tweaks, whatever the file contains.
- With all six optimizations active, the button reads **Re-Apply Windows Optimization (Admin)**.

### YTZStrap always opens when you click it
- Starting `YTZStrap.exe` while it is already running (minimized, hidden in the tray or behind other windows) now restores that window and brings it to the front.
- If the running instance is frozen and doesn't answer within 1.5 seconds, it is closed cleanly and the new start opens normally.

### Safety
- Everything stays on disk and in standard Windows settings. Roblox's files, memory, network packets and physics are never touched, and running Roblox clients are never changed by automated checks.
