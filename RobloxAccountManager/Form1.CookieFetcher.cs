// === FILE START ===
using System.Security.Cryptography;
using Microsoft.Web.WebView2.Core;

namespace RobloxAccountManager;

/// <summary>
/// v2.6 Cookie Fetcher tab: an embedded WebView2 browser in which you sign in to Roblox. The
/// .ROBLOSECURITY cookie is captured automatically after each page load (or with Grab Cookie
/// Now), encrypted with DPAPI and saved as an account. The browser then wipes its session, so
/// the next sign-in starts clean.
/// The browser uses its own temporary profile in %TEMP%\RobloxAccountManager_WebView_{Guid},
/// separate from Edge and from any other run of this manager. DisposeCookieFetcher deletes it
/// on exit; leftovers from a crashed run are removed the next time the app starts.
/// Form1.cs calls InitializeCookieFetcher() in Form1_Load and DisposeCookieFetcher() in
/// Form1_FormClosed.
/// </summary>
public partial class Form1
{
    private const string FetcherLoginUrl = "https://www.roblox.com/login";
    private const string FetcherCookieUrl = "https://www.roblox.com";
    private const string FetcherCookieName = ".ROBLOSECURITY";
    private const string FetcherProfilePrefix = "RobloxAccountManager_WebView_";

    // Profile folders older than this are left over from a run that did not exit cleanly.
    private static readonly TimeSpan FetcherStaleProfileAge = TimeSpan.FromHours(12);

    private string? _fetcherProfileDir;
    private bool _fetcherWired;
    private bool _fetcherInitializing;
    private bool _fetcherReady;
    private bool _fetcherCapturing;
    private bool _fetcherAutoStartTried;
    private bool _fetcherDisposed;
    private bool _fetcherStatusIsError;

    // =====================================================================
    // Startup and shutdown
    // =====================================================================

    /// <summary>
    /// Wires the Cookie Fetcher buttons and events, themes the tab and removes stale temporary
    /// profiles. The browser itself starts on the first click of Load Roblox Login, or the
    /// first time the Cookie Fetcher tab is opened.
    /// </summary>
    private void InitializeCookieFetcher()
    {
        if (_fetcherWired)
        {
            return;
        }

        _fetcherWired = true;

        btnFetcherStart.Click += btnFetcherStart_Click;
        btnFetcherGrab.Click += btnFetcherGrab_Click;
        btnFetcherClear.Click += btnFetcherClear_Click;
        webViewCookieFetcher.NavigationCompleted += webViewCookieFetcher_NavigationCompleted;
        tabMain.SelectedIndexChanged += cookieFetcher_TabChanged;
        chkDarkMode.CheckedChanged += cookieFetcher_DarkModeChanged;

        btnFetcherGrab.Enabled = false;

        ApplyCookieFetcherTheme(chkDarkMode.Checked);
        DeleteStaleFetcherProfiles();
    }

    /// <summary>
    /// Unwires the events, closes the embedded browser and deletes its temporary profile folder.
    /// Never throws.
    /// </summary>
    private void DisposeCookieFetcher()
    {
        if (_fetcherDisposed)
        {
            return;
        }

        _fetcherDisposed = true;
        _fetcherReady = false;

        try
        {
            if (_fetcherWired)
            {
                btnFetcherStart.Click -= btnFetcherStart_Click;
                btnFetcherGrab.Click -= btnFetcherGrab_Click;
                btnFetcherClear.Click -= btnFetcherClear_Click;
                webViewCookieFetcher.NavigationCompleted -= webViewCookieFetcher_NavigationCompleted;
                tabMain.SelectedIndexChanged -= cookieFetcher_TabChanged;
                chkDarkMode.CheckedChanged -= cookieFetcher_DarkModeChanged;

                if (webViewCookieFetcher.CoreWebView2 != null)
                {
                    webViewCookieFetcher.CoreWebView2.NewWindowRequested -= cookieFetcher_NewWindowRequested;
                }
            }
        }
        catch (Exception)
        {
            // The browser is already gone.
        }

        try
        {
            // Disposing the control ends its browser processes, which releases the profile files.
            webViewCookieFetcher.Dispose();
        }
        catch (Exception)
        {
            // Nothing else to release.
        }

        string? dir = _fetcherProfileDir;
        _fetcherProfileDir = null;

        if (dir != null)
        {
            DeleteFetcherProfileDir(dir, retries: 10, delayMs: 150);
        }
    }

    // =====================================================================
    // Browser start
    // =====================================================================

    private async void btnFetcherStart_Click(object? sender, EventArgs e)
    {
        await StartCookieFetcherAsync();
    }

    /// <summary>
    /// Starts the browser the first time the Cookie Fetcher tab is opened.
    /// </summary>
    private async void cookieFetcher_TabChanged(object? sender, EventArgs e)
    {
        if (_fetcherAutoStartTried || _fetcherReady || _fetcherDisposed ||
            tabMain.SelectedTab != tabCookieFetcher)
        {
            return;
        }

        _fetcherAutoStartTried = true;
        await StartCookieFetcherAsync();
    }

    /// <summary>
    /// Creates the isolated browser profile on first use, clears its cookies and opens the
    /// Roblox login page. When the browser is already running it just reloads the login page.
    /// Without the WebView2 Runtime it shows how to install it instead of crashing. Never throws.
    /// </summary>
    private async Task StartCookieFetcherAsync()
    {
        if (_fetcherInitializing || _fetcherDisposed || IsDisposed || _killing)
        {
            return;
        }

        if (_fetcherReady && webViewCookieFetcher.CoreWebView2 != null)
        {
            SetFetcherStatus("Sign in to Roblox below. The cookie is captured automatically once you are logged in.");
            webViewCookieFetcher.CoreWebView2.Navigate(FetcherLoginUrl);
            return;
        }

        _fetcherAutoStartTried = true;
        _fetcherInitializing = true;
        btnFetcherStart.Enabled = false;
        btnFetcherGrab.Enabled = false;
        btnFetcherClear.Enabled = false;
        SetFetcherStatus("Starting the secure login browser...");

        string? createdDir = null;

        try
        {
            createdDir = Path.Combine(Path.GetTempPath(), FetcherProfilePrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(createdDir);
            _fetcherProfileDir = createdDir;

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, createdDir);

            if (_fetcherDisposed || IsDisposed)
            {
                return;
            }

            await webViewCookieFetcher.EnsureCoreWebView2Async(env);

            if (_fetcherDisposed || IsDisposed)
            {
                return;
            }

            CoreWebView2? core = webViewCookieFetcher.CoreWebView2;
            if (core == null)
            {
                return;
            }

            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NewWindowRequested += cookieFetcher_NewWindowRequested;

            // A fresh profile has no cookies, but make sure nothing carries over.
            core.CookieManager.DeleteAllCookies();

            _fetcherReady = true;
            ApplyCookieFetcherTheme(chkDarkMode.Checked);

            SetFetcherStatus("Sign in to Roblox below. The cookie is captured automatically once you are logged in.");
            core.Navigate(FetcherLoginUrl);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ForgetFailedFetcherProfile(createdDir);
            SetFetcherStatus(
                "The Microsoft Edge WebView2 Runtime is not installed. Install it from " +
                "https://go.microsoft.com/fwlink/p/?LinkId=2124703, then click 'Load Roblox Login' again.",
                isError: true);
        }
        catch (Exception ex)
        {
            ForgetFailedFetcherProfile(createdDir);
            SetFetcherStatus("Could not start the login browser: " + ex.Message, isError: true);
        }
        finally
        {
            _fetcherInitializing = false;

            if (!_fetcherDisposed && !IsDisposed)
            {
                btnFetcherStart.Enabled = true;
                btnFetcherClear.Enabled = true;
                btnFetcherGrab.Enabled = _fetcherReady;
            }
        }
    }

    /// <summary>
    /// Keeps pop-ups (for example "Log in with another device") inside the same isolated browser,
    /// so the session never leaks into a normal browser window.
    /// </summary>
    private void cookieFetcher_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;

        if (_fetcherReady && webViewCookieFetcher.CoreWebView2 != null &&
            Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            webViewCookieFetcher.CoreWebView2.Navigate(uri.AbsoluteUri);
        }
    }

    // =====================================================================
    // Cookie capture
    // =====================================================================

    /// <summary>
    /// After every finished page load on roblox.com, checks quietly for the login cookie.
    /// </summary>
    private async void webViewCookieFetcher_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!_fetcherReady || _fetcherCapturing || _fetcherDisposed || IsDisposed)
        {
            return;
        }

        string source = webViewCookieFetcher.CoreWebView2?.Source ?? string.Empty;

        if (!Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) || !IsRobloxHost(uri.Host))
        {
            return;
        }

        await CaptureFetcherCookieAsync(manual: false);
    }

    private async void btnFetcherGrab_Click(object? sender, EventArgs e)
    {
        await CaptureFetcherCookieAsync(manual: true);
    }

    /// <summary>
    /// Reads .ROBLOSECURITY from the embedded browser. When it is there, the alias comes from
    /// the Account Alias box, or else from the Roblox username of the cookie. The cookie is
    /// encrypted and saved as a new account (or replaces the cookie of the account with that
    /// alias), its quarantine is lifted, the lists are refreshed, and the browser session is
    /// wiped. manual = true (Grab Cookie Now) also says when no cookie was found yet.
    /// The cookie is never shown on screen. Never throws.
    /// </summary>
    private async Task CaptureFetcherCookieAsync(bool manual)
    {
        if (_fetcherDisposed || IsDisposed || _killing)
        {
            return;
        }

        if (!_fetcherReady || webViewCookieFetcher.CoreWebView2 == null)
        {
            if (manual)
            {
                SetFetcherStatus("Click 'Load Roblox Login' and sign in first.", isError: true);
            }

            return;
        }

        if (_fetcherCapturing)
        {
            return;
        }

        _fetcherCapturing = true;
        btnFetcherGrab.Enabled = false;
        btnFetcherClear.Enabled = false;

        try
        {
            string? cookie = await ReadFetcherCookieAsync();

            if (_fetcherDisposed || IsDisposed)
            {
                return;
            }

            if (string.IsNullOrEmpty(cookie))
            {
                if (manual)
                {
                    SetFetcherStatus(
                        "No .ROBLOSECURITY cookie yet. Finish signing in (including any 2-step check), " +
                        "then click 'Grab Cookie Now'.",
                        isError: true);
                }

                return;
            }

            string alias = (txtFetcherAlias.Text ?? string.Empty).Trim();

            if (alias.Length == 0)
            {
                SetFetcherStatus("Cookie captured. Looking up the Roblox username for the alias...");

                string? username = await LookUpFetcherUsernameAsync(cookie);

                if (_fetcherDisposed || IsDisposed || username == null)
                {
                    // LookUpFetcherUsernameAsync already explained why.
                    return;
                }

                alias = username.Trim();
            }

            if (!SaveFetchedAccount(alias, cookie, out bool isNew))
            {
                return;
            }

            await WipeFetcherSessionAsync(navigateToLogin: false);

            if (_fetcherDisposed || IsDisposed)
            {
                return;
            }

            txtFetcherAlias.Clear();

            string what = isNew ? "Added new account" : "Updated the cookie of";
            SetFetcherStatus(
                $"{what} '{alias}'. The browser session was wiped. Click 'Load Roblox Login' for the next account.");
            lblStatus.Text = $"Cookie Fetcher: {what.ToLowerInvariant()} '{alias}'.";
        }
        catch (Exception ex)
        {
            if (!_fetcherDisposed && !IsDisposed)
            {
                SetFetcherStatus("Cookie capture failed: " + ex.Message, isError: true);
            }
        }
        finally
        {
            _fetcherCapturing = false;

            if (!_fetcherDisposed && !IsDisposed)
            {
                btnFetcherGrab.Enabled = _fetcherReady;
                btnFetcherClear.Enabled = true;
            }
        }
    }

    /// <summary>
    /// The non-empty value of the .ROBLOSECURITY cookie for www.roblox.com, or null.
    /// </summary>
    private async Task<string?> ReadFetcherCookieAsync()
    {
        CoreWebView2? core = webViewCookieFetcher.CoreWebView2;
        if (core == null)
        {
            return null;
        }

        List<CoreWebView2Cookie> cookies = await core.CookieManager.GetCookiesAsync(FetcherCookieUrl);

        foreach (CoreWebView2Cookie item in cookies)
        {
            if (string.Equals(item.Name, FetcherCookieName, StringComparison.Ordinal))
            {
                string value = (item.Value ?? string.Empty).Trim();
                if (value.Length > 0)
                {
                    return value;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The Roblox username of the cookie (RobloxLauncher.CheckCookieHealthAsync), used as the
    /// alias when the Account Alias box is blank. Returns null and explains why in the status
    /// label when Roblox rejects the cookie or cannot be reached; the browser session is kept so
    /// you can type an alias and click Grab Cookie Now.
    /// </summary>
    private async Task<string?> LookUpFetcherUsernameAsync(string cookie)
    {
        try
        {
            var (isValid, username) = await RobloxLauncher.CheckCookieHealthAsync(cookie);

            if (isValid && !string.IsNullOrWhiteSpace(username))
            {
                return username;
            }

            SetFetcherStatus(
                "Roblox did not accept this login cookie. Click 'Clear / Reset Session' and sign in again.",
                isError: true);
            return null;
        }
        catch (HttpRequestException ex)
        {
            string reason = RobloxLauncher.IsGlobalCooldownActive
                ? "Roblox is rate-limiting requests (Global Cooldown)"
                : ex.Message;

            SetFetcherStatus(
                $"Could not look up the username ({reason}). Type an Account Alias and click 'Grab Cookie Now'.",
                isError: true);
            return null;
        }
        catch (TaskCanceledException)
        {
            SetFetcherStatus(
                "Looking up the username timed out. Type an Account Alias and click 'Grab Cookie Now'.",
                isError: true);
            return null;
        }
    }

    /// <summary>
    /// Encrypts the cookie and adds it as a new account, or replaces the cookie of the saved
    /// account with the same alias (case-insensitive; its Main flag, group tag and custom
    /// targets are kept). Saves accounts.json, rolls back if that fails, lifts the cookie's
    /// quarantine and refreshes the account list, Group Filter and dashboard.
    /// </summary>
    private bool SaveFetchedAccount(string alias, string cookie, out bool isNew)
    {
        isNew = false;

        if (string.IsNullOrWhiteSpace(alias))
        {
            SetFetcherStatus("The alias is empty. Type an Account Alias and click 'Grab Cookie Now'.", isError: true);
            return false;
        }

        string encrypted;
        try
        {
            encrypted = StorageManager.EncryptToken(cookie);
        }
        catch (CryptographicException ex)
        {
            SetFetcherStatus("Encrypting the cookie failed: " + ex.Message, isError: true);
            return false;
        }

        SavedAccount? existing = _accounts.FirstOrDefault(a => a != null &&
            string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase));

        string? oldCookie = existing?.EncryptedCookie;
        SavedAccount target;

        if (existing != null)
        {
            existing.EncryptedCookie = encrypted;
            target = existing;
        }
        else
        {
            target = new SavedAccount
            {
                Alias = alias,
                EncryptedCookie = encrypted,
                IsMain = false
            };

            _accounts.Add(target);
            isNew = true;
        }

        // SaveAccountsToDisk shows its own message box when accounts.json cannot be written.
        if (!SaveAccountsToDisk())
        {
            if (existing != null)
            {
                existing.EncryptedCookie = oldCookie ?? string.Empty;
            }
            else
            {
                _accounts.Remove(target);
            }

            isNew = false;
            SetFetcherStatus("The account could not be saved. The browser session was kept so you can try again.", isError: true);
            return false;
        }

        // A new cookie has not been checked yet, so an old [EXPIRED] mark no longer applies.
        _expiredAliases.Remove(target.Alias);

        RefreshList(target.Alias);
        OnAccountCookieSaved(cookie);
        UpdateSelectedInfo();
        UpdateDashboard();

        return true;
    }

    // =====================================================================
    // Clear / Reset Session
    // =====================================================================

    private async void btnFetcherClear_Click(object? sender, EventArgs e)
    {
        if (_fetcherCapturing || _fetcherInitializing || _fetcherDisposed || IsDisposed)
        {
            return;
        }

        txtFetcherAlias.Clear();

        if (!_fetcherReady || webViewCookieFetcher.CoreWebView2 == null)
        {
            await StartCookieFetcherAsync();
            return;
        }

        btnFetcherClear.Enabled = false;

        try
        {
            await WipeFetcherSessionAsync(navigateToLogin: true);

            if (!_fetcherDisposed && !IsDisposed)
            {
                SetFetcherStatus("Session cleared. Sign in to Roblox below to capture another account.");
            }
        }
        catch (Exception ex)
        {
            if (!_fetcherDisposed && !IsDisposed)
            {
                SetFetcherStatus("Could not clear the session: " + ex.Message, isError: true);
            }
        }
        finally
        {
            if (!_fetcherDisposed && !IsDisposed)
            {
                btnFetcherClear.Enabled = true;
            }
        }
    }

    /// <summary>
    /// Deletes every cookie and the rest of the browsing data (cache, storage, history) of the
    /// isolated profile, then opens about:blank or the Roblox login page.
    /// </summary>
    private async Task WipeFetcherSessionAsync(bool navigateToLogin)
    {
        CoreWebView2? core = webViewCookieFetcher.CoreWebView2;
        if (core == null)
        {
            return;
        }

        core.CookieManager.DeleteAllCookies();

        try
        {
            await core.Profile.ClearBrowsingDataAsync();
        }
        catch (Exception)
        {
            // Older WebView2 Runtimes cannot clear browsing data; the cookies are already gone.
        }

        if (_fetcherDisposed || IsDisposed)
        {
            return;
        }

        core.Navigate(navigateToLogin ? FetcherLoginUrl : "about:blank");
    }

    // =====================================================================
    // Theme and status text
    // =====================================================================

    private void cookieFetcher_DarkModeChanged(object? sender, EventArgs e)
    {
        ApplyCookieFetcherTheme(chkDarkMode.Checked);
    }

    /// <summary>
    /// Applies ThemeManager colors to the Cookie Fetcher tab and its controls, and matches the
    /// browser's background (shown before a page loads) to the theme.
    /// </summary>
    private void ApplyCookieFetcherTheme(bool dark)
    {
        if (_fetcherDisposed || IsDisposed)
        {
            return;
        }

        ThemeManager.ApplyTheme(tabCookieFetcher, dark);

        try
        {
            webViewCookieFetcher.DefaultBackgroundColor = dark ? ThemeManager.DarkBack : Color.White;
        }
        catch (Exception)
        {
            // The browser is closing.
        }

        ApplyFetcherStatusColor();
    }

    private void SetFetcherStatus(string text, bool isError = false)
    {
        if (_fetcherDisposed || IsDisposed)
        {
            return;
        }

        _fetcherStatusIsError = isError;
        lblFetcherStatus.Text = text;
        ApplyFetcherStatusColor();
    }

    private void ApplyFetcherStatusColor()
    {
        if (_fetcherStatusIsError)
        {
            lblFetcherStatus.ForeColor = ThemeManager.ErrorText;
        }
        else if (chkDarkMode.Checked)
        {
            lblFetcherStatus.ForeColor = ThemeManager.DarkText;
        }
        else
        {
            lblFetcherStatus.ResetForeColor();
        }
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static bool IsRobloxHost(string host)
    {
        return string.Equals(host, "roblox.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// After a failed start: deletes the half-made profile folder so the next try makes a new one.
    /// </summary>
    private void ForgetFailedFetcherProfile(string? dir)
    {
        if (dir == null)
        {
            return;
        }

        if (string.Equals(_fetcherProfileDir, dir, StringComparison.OrdinalIgnoreCase) && !_fetcherReady)
        {
            _fetcherProfileDir = null;
        }

        DeleteFetcherProfileDir(dir, retries: 1, delayMs: 0);
    }

    /// <summary>
    /// Deletes a profile folder, retrying while the browser processes still hold its files.
    /// Never throws.
    /// </summary>
    private static void DeleteFetcherProfileDir(string dir, int retries, int delayMs)
    {
        for (int attempt = 0; attempt < Math.Max(1, retries); attempt++)
        {
            try
            {
                if (!Directory.Exists(dir))
                {
                    return;
                }

                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException)
            {
                // Still locked.
            }
            catch (UnauthorizedAccessException)
            {
                // Still locked, or read-only.
            }

            if (delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }
        }
    }

    /// <summary>
    /// Removes temporary profiles from earlier runs that did not exit cleanly (older than
    /// 12 hours, so a profile another running copy is using is never touched). Never throws.
    /// </summary>
    private static void DeleteStaleFetcherProfiles()
    {
        try
        {
            DateTime cutoff = DateTime.UtcNow - FetcherStaleProfileAge;

            foreach (string dir in Directory.EnumerateDirectories(Path.GetTempPath(), FetcherProfilePrefix + "*"))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                    {
                        DeleteFetcherProfileDir(dir, retries: 1, delayMs: 0);
                    }
                }
                catch (Exception)
                {
                    // Skip this folder.
                }
            }
        }
        catch (Exception)
        {
            // The temp folder cannot be listed.
        }
    }
}
// === FILE END ===