// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// v2.2: one YTZStrap window per Windows session, so clicking YTZStrap.exe always shows it.
/// <list type="bullet">
/// <item>The first instance owns the named mutex Local\YTZStrap.SingleInstance, records its process
/// id in %TEMP%\YTZStrap.instance and listens on a named "show" event.</item>
/// <item>A second start signals that event and waits up to 1.5 s for the "ack" event. The running
/// instance answers from its UI thread after restoring its window (from the tray too:
/// ShowWindow(SW_RESTORE) + SetForegroundWindow), and the second start simply exits.</item>
/// <item>No answer within 1.5 s means the running instance's UI thread is hung (an instance that is
/// still starting up answers at once, and one younger than 15 s is never treated as hung): it is
/// terminated and this start goes on normally.</item>
/// </list>
/// Only named kernel objects and standard window calls are used; no other process is read or changed
/// except the hung YTZStrap instance being closed.
/// </summary>
internal static class SingleInstance
{
    private const string MutexName = @"Local\YTZStrap.SingleInstance";
    private const string ShowEventName = @"Local\YTZStrap.SingleInstance.Show";
    private const string AckEventName = @"Local\YTZStrap.SingleInstance.Ack";
    private const int AnswerTimeoutMs = 1500;
    private const int StartupGraceSeconds = 15;
    private const int KillWaitMs = 3000;

    private static Mutex? _mutex;
    private static bool _owned;
    private static EventWaitHandle? _show;
    private static EventWaitHandle? _ack;
    private static ManualResetEvent? _stop;
    private static volatile Form1? _form;

    private static string PidFile => Path.Combine(Path.GetTempPath(), "YTZStrap.instance");

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SwRestore = 9;

    /// <summary>
    /// True: this process is the one YTZStrap instance (start the app). False: the running
    /// instance was brought to the front, so this start must exit. Never throws.
    /// </summary>
    public static bool Claim()
    {
        try
        {
            if (TryOwn()) return true;

            int pid = ReadPid();
            if (pid > 0)
            {
                try
                {
                    AllowSetForegroundWindow(pid);
                }
                catch
                {
                    // Only lets the other instance take the foreground; harmless when it fails.
                }
            }

            if (AskRunningInstanceToShow()) return false;

            // No answer within 1.5 s.
            using Process? running = OtherInstance(pid);
            if (running == null)
            {
                // The owner is gone (or unknown): take over when the mutex is free, else start anyway.
                TryOwn(waitMs: 500);
                return true;
            }

            if (IsStillStarting(running)) return false; // It shows its own window in a moment.

            try
            {
                running.Kill(entireProcessTree: false);
                running.WaitForExit(KillWaitMs);
            }
            catch
            {
                // Could not close it (for example elevated): this start goes on regardless.
            }

            TryOwn(waitMs: KillWaitMs);
            return true;
        }
        catch
        {
            return true; // Never keep YTZStrap from starting.
        }
    }

    /// <summary>Program.Main: the form the "show" requests restore.</summary>
    public static void Attach(Form1 form) => _form = form;

    /// <summary>Program.Main exit: stop listening and let the next start own the mutex.</summary>
    public static void Release()
    {
        try
        {
            _stop?.Set();
            _form = null;
            if (_owned && _mutex != null)
            {
                try
                {
                    if (ReadPid() == Environment.ProcessId) File.Delete(PidFile);
                }
                catch
                {
                    // Overwritten by the next instance.
                }

                _mutex.ReleaseMutex();
            }
        }
        catch
        {
            // Closing the handle below is enough.
        }
        finally
        {
            _owned = false;
            _mutex?.Dispose();
            _mutex = null;
        }
    }

    private static bool TryOwn(int waitMs = 0)
    {
        try
        {
            _mutex ??= new Mutex(false, MutexName);
            try
            {
                _owned = _mutex.WaitOne(waitMs, false);
            }
            catch (AbandonedMutexException)
            {
                _owned = true; // The previous owner died: ownership passes to us.
            }
        }
        catch
        {
            _owned = false;
        }

        if (_owned) StartListening();
        return _owned;
    }

    private static void StartListening()
    {
        try
        {
            File.WriteAllText(PidFile, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
            // Without it a hung instance cannot be identified; showing still works.
        }

        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _ack = new EventWaitHandle(false, EventResetMode.AutoReset, AckEventName);
        _stop = new ManualResetEvent(false);

        var thread = new Thread(Listen) { IsBackground = true, Name = "YTZStrap single instance" };
        thread.Start();
    }

    private static void Listen()
    {
        EventWaitHandle show = _show!, ack = _ack!;
        ManualResetEvent stop = _stop!;
        var handles = new WaitHandle[] { show, stop };

        while (true)
        {
            int signaled;
            try
            {
                signaled = WaitHandle.WaitAny(handles);
            }
            catch
            {
                return;
            }

            if (signaled != 0) return;

            Form1? form = _form;
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
            {
                ack.Set(); // Still starting: the window appears on its own.
                continue;
            }

            try
            {
                // Runs on the UI thread: a hung UI thread never answers, which is the signal.
                form.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        form.ShowFromSecondInstance();
                        ShowWindow(form.Handle, SwRestore);
                        SetForegroundWindow(form.Handle);
                    }
                    catch
                    {
                        // Shown as far as possible.
                    }
                    finally
                    {
                        ack.Set();
                    }
                }));
            }
            catch
            {
                ack.Set(); // The window is closing.
            }
        }
    }

    private static bool AskRunningInstanceToShow()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ShowEventName, out EventWaitHandle? show) ||
                !EventWaitHandle.TryOpenExisting(AckEventName, out EventWaitHandle? ack))
            {
                return false;
            }

            using (show)
            using (ack)
            {
                ack.Reset();
                show.Set();
                return ack.WaitOne(AnswerTimeoutMs);
            }
        }
        catch
        {
            return false;
        }
    }

    private static int ReadPid()
    {
        try
        {
            return File.Exists(PidFile) && int.TryParse(File.ReadAllText(PidFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ? pid : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>The recorded owner, only when it is still a YTZStrap process other than this one.</summary>
    private static Process? OtherInstance(int pid)
    {
        if (pid <= 0 || pid == Environment.ProcessId) return null;

        try
        {
            Process process = Process.GetProcessById(pid);
            using Process self = Process.GetCurrentProcess();
            if (!process.HasExited && string.Equals(process.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return process;
            }

            process.Dispose();
        }
        catch
        {
            // Gone.
        }

        return null;
    }

    private static bool IsStillStarting(Process process)
    {
        try
        {
            return DateTime.Now - process.StartTime < TimeSpan.FromSeconds(StartupGraceSeconds);
        }
        catch
        {
            return false;
        }
    }
}
