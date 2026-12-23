using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Diagnostics;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shell;
using Supplier = Syno.TinyTorrent.Subtitles.Supplier;

namespace Syno.TinyTorrent;

public partial class App : Application
{
    static App()
    {
        // SEM_FAILCRITICALERRORS returns an error instead of asking for a disk,
        // so an empty card reader cannot open "No disk" dialogs.
        // SEM_NOGPFAULTERRORBOX prevents Windows Error Reporting on a crash.
        SetErrorMode(GetErrorMode() | 0x0001 | 0x0002);
    }

    // The product's GitHub repository, as its owner and name, and its page.
    internal const string Repository = "SynoSoftware/TinyTorrent2";
    internal const string RepositoryPage = "https://github.com/" + Repository;

    internal static Version Version { get; } =
        typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
    internal static string UserAgent { get; } =
        "TinyTorrent/" + Version + " (+" + RepositoryPage + ")";
    private Mutex? _instance;
    private MainWindow? _window;

    // Fatal CLR callbacks may run off the UI thread.
    private IntPtr _windowHandle;
    private Strings? _strings;
    private int _reportingFailure;

    // Holds ui-error.log. It stays the same when the engine keeps its data in
    // another folder, so a failure before the engine answers is logged too.
    internal static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TinyTorrent"
    );

    public App()
    {
        // Unknown UI failures cannot safely be marked as handled.
        UnhandledException += (_, args) => ReportFatal(args.Exception, "WinUI", args.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ReportFatal(
                args.ExceptionObject as Exception
                    ?? new Exception("Unhandled non-Exception object."),
                ".NET"
            );
        TaskScheduler.UnobservedTaskException += (_, args) =>
            ExceptionLog.Write(LogDirectory, args.Exception, "Unobserved task");
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources["SegoeFont"] = Syno.Segoe.Font;
        Resources["FlagsFont"] = Syno.Flags.Font;
        Resources["TinyTorrentDownloadGlyph"] = Syno.Segoe.ArrowDown;
        Resources["TinyTorrentUploadGlyph"] = Syno.Segoe.ArrowUp;
        Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID("Syno.TinyTorrent"));
        // The engine owns startup isolation; only its window starts here.
        var fromEngine = Environment.GetCommandLineArgs().Contains("--engine");
#if CAPTURE
        // The review script waits for the window it started.
        fromEngine |= MainWindow.IsCaptureReview;
#endif
        if (!fromEngine)
        {
            var text = await Task.Run(() => new Strings());
#if DEBUG
            // The engine started here would pass the window to another build's
            // engine, so that build stops first, as for a window started here.
            await Task.Run(StopOtherWindow);
            await EngineProcess.StopOther();
#endif
            try
            {
                EngineProcess.Start(text);
                Exit();
                return;
            }
            // Without an engine this window opens and shows why it cannot
            // connect, as it does when its engine stops.
            catch (Exception error) when (error is FileNotFoundException or Win32Exception)
            {
                System.Diagnostics.Debug.WriteLine($"The engine did not start: {error.Message}");
            }
        }
        _instance = new Mutex(false, "Local\\TinyTorrent.Window." + EngineProcess.LogonSid);
        var owned = Acquire(_instance, 0);
#if CAPTURE
        if (!owned && MainWindow.IsCaptureReview)
        {
            _instance.Dispose();
            Exit();
            return;
        }
#endif
#if DEBUG
        // Every TinyTorrent in a logon session shares this lock, so a development
        // launch would hand off to another build's window. A window started from
        // another path is stopped so this launch takes the lock; a window from
        // this path is shown as usual.
        if (!owned && await Task.Run(StopOtherWindow))
            owned = Acquire(_instance, 0);
#endif
        if (!owned)
        {
            try
            {
                var text = await Task.Run(() => new Strings());
                try
                {
                    await PipeClient.ForwardOpen(text);
                }
                // The window that holds the lock shows the engine's state, so it
                // comes to the front instead.
                catch (Exception error)
                {
                    System.Diagnostics.Debug.WriteLine($"Forwarding Open to the engine failed: {error.Message}");
                    ShowOtherWindow();
                }
            }
            finally
            {
                _instance.Dispose();
                Exit();
            }
            return;
        }

        _strings = await Task.Run(() => new Strings(Supplier.AllLanguages));
        _window = new MainWindow(_strings);
        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
#if CAPTURE
        if (MainWindow.IsCaptureReview)
        {
            _window.ShowCaptureReview();
            return;
        }
#endif
        _window.Activate();

        static bool Acquire(Mutex instance, int timeout)
        {
            try
            {
                return instance.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Runs one step of a close that can no longer be undone. A failure goes to
    /// the error log, so the steps after it and <see cref="End"/> still run.
    /// </summary>
    internal static async Task Attempt(string step, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception error)
        {
            ExceptionLog.Write(LogDirectory, error, step);
        }
    }

    // Ends the process once everything is saved. Closing the window instead
    // runs WinUI's teardown, which saves nothing, can take many seconds and
    // keeps the engine's Exit waiting.
    internal static void End()
    {
        // The clipboard reads what the person copied from this process, unless
        // the data is written to it first. A refusal only loses the copy.
        _ = OleFlushClipboard();
        TerminateProcess(GetCurrentProcess(), 0);
    }

#if DEBUG
    // Returns whether it stopped a window started from another path.
    private static bool StopOtherWindow()
    {
        using var current = Process.GetCurrentProcess();
        var window = current.MainModule!.FileName;
        var stopped = false;
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                try
                {
                    // A window running as administrator hides its path, so it
                    // keeps the lock. Paths compare as launched, which matches
                    // because a build's processes start each other from one folder.
                    if (
                        process.Id == current.Id
                        || process.SessionId != current.SessionId
                        || process.MainModule?.FileName is not { } path
                        || string.Equals(path, window, StringComparison.OrdinalIgnoreCase)
                    )
                        continue;
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (AggregateException) { }
                    stopped |= process.WaitForExit(5000);
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                { }
            }
        }
        return stopped;
    }
#endif

    private void ReportFatal(Exception error, string source, string? message = null)
    {
        // WinUI and the CLR can report the same fatal exception.
        if (Interlocked.Exchange(ref _reportingFailure, 1) != 0)
            return;
        var report = ExceptionLog.Write(LogDirectory, error, source, message);
#if CAPTURE
        if (MainWindow.IsCaptureReview)
            return;
#endif
        try
        {
            CrashDialog.Show(report, _strings, _windowHandle);
        }
        // The dialog shows without an owner when it cannot show over the
        // window; the report is already in the log if that fails too.
        catch (Exception failure) when (_windowHandle != IntPtr.Zero)
        {
            System.Diagnostics.Debug.WriteLine($"Could not show the fatal error: {failure}");
            try
            {
                CrashDialog.Show(report, _strings, IntPtr.Zero);
            }
            catch (Exception again)
            {
                System.Diagnostics.Debug.WriteLine($"Could not show the fatal error: {again}");
            }
        }
        catch (Exception failure)
        {
            System.Diagnostics.Debug.WriteLine($"Could not show the fatal error: {failure}");
        }
    }

    // Brings the window that holds the instance lock to the front.
    private static void ShowOtherWindow()
    {
        using var current = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                try
                {
                    var window = process.MainWindowHandle;
                    if (
                        process.Id == current.Id
                        || process.SessionId != current.SessionId
                        || window == IntPtr.Zero
                    )
                        continue;
                    if (IsIconic(window))
                        ShowWindow(window, 9); // SW_RESTORE
                    SetForegroundWindow(window);
                    return;
                }
                catch (InvalidOperationException) { }
            }
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetErrorMode();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int OleFlushClipboard();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
