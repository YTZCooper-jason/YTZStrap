## What's new

### Fixed
- **No more crash when an update restarts YTZStrap.** Clicking "Launch YTZStrap vX.Y Now" could end with a `FileNotFoundException` for `System.Text.Encoding.CodePages`, because the running program file was replaced while it was still open. YTZStrap now closes first; a small hidden helper then waits for it to exit, checks the update's SHA-256 again, swaps the file (with retries if Windows still holds it) and starts the new version.
- The release-notes viewer in the update window is now a plain text box, so closing it can no longer trigger the same crash.
- If the swap cannot finish (for example antivirus keeps the file locked), the previous version starts again and the update stays ready to retry. Details are written to `Updates\update-swap.log`.
- **Less black-screen flicker when launching or Alt-Tabbing Roblox:**
  - The Session HUD no longer re-applies "always on top" every second. It is set once when the HUD opens, and the HUD only repaints when what it shows changes.
  - The Play-on-Roblox.com splash leaves the always-on-top layer as soon as Roblox starts and closes the moment Roblox's window appears.
  - Roblox window branding (title and icon) waits until a client has been running for 20 seconds. It sends the title at most 3 times and the icon once per color design, never repeats an identical change, and never waits on a busy game window.
- **YTZStrap no longer pulls itself in front of other windows:** sub-tabs, buttons and sliders only take keyboard focus when YTZStrap is already the active window.

### Improved
- Every release now ships with these ready-to-paste release notes, including the file's SHA-256.

### From v1.7
- Self-healing Roblox UI theme when switching colors (e.g. Teal to Gold), full vanilla restore on uninstall, the YTZ logo following your color design, and `StrapData\crash.log` (personal paths removed).

> Updating from v1.7: v1.7's updater uses its old swap one last time, so an error box may appear as v1.7 closes. Close it: v1.8 is already installed and starting. Every update after v1.8 uses the new helper.
