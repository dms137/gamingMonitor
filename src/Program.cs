namespace GamingMonitor;

using GamingMonitor.Infrastructure;
using GamingMonitor.Ui;
using GamingMonitor.Updating;
using Microsoft.Toolkit.Uwp.Notifications;
using Serilog;
using System.Diagnostics;

public static partial class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Self-update helper mode: --apply-update <sourceDir> <waitPid> <installDir>
        if (args.Length == 4 && args[0] == "--apply-update" && int.TryParse(args[2], out int waitPid))
        {
            Updater.Apply(args[1].Trim('"'), waitPid, args[3].Trim('"'));
            return;
        }

        // Single instance: a second copy exits silently
        using var instanceMutex = new Mutex(true, @"Local\GamingMonitor_SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            return;
        }

        string? justUpdatedTo = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--updated")
            {
                justUpdatedTo = args[i + 1].Trim('"');
                break;
            }
        }

        LoggingConfig.DebugLogs = args.Contains("--debug-logs");

        // Logger first, so the crash handlers below have somewhere to write.
        LoggingConfig.ConfigureLogger();
        RegisterCrashHandlers();

        // Mandatory initialization of AUMID and Toast Manager
        const string MyAumid = "dms137.GamingMonitor";
        NotificationAumidHelper.SetCurrentProcessExplicitAppUserModelID(MyAumid);

        // Enable modern control styles for settings UI
        ApplicationConfiguration.Initialize();

        var context = new TrayApplicationContext(justUpdatedTo);

        // Toast clicks (fire on a background thread)
        ToastNotificationManagerCompat.OnActivated += toastArgs =>
        {
            // Background thread: nothing catches an exception here for us.
            try
            {
                ToastArguments parsed = ToastArguments.Parse(toastArgs.Argument);
                string action = parsed.Contains("action") ? parsed["action"] : string.Empty;
                if (action == "openRelease" && parsed.Contains("url"))
                {
                    Process.Start(new ProcessStartInfo(parsed["url"]) { UseShellExecute = true });
                }
                else if (action == "downloadUpdate" && parsed.Contains("tag") && parsed.Contains("zip"))
                {
                    context.DownloadAndApplyUpdate(parsed["tag"], parsed["zip"]);
                }
                else if (action == "skipUpdate" && parsed.Contains("tag"))
                {
                    UpdateChecker.SkipVersion(parsed["tag"]);
                }
                else if (action == "cancelShutdown")
                {
                    context.CancelShutdown();
                }
                else
                {
                    context.ShowSettings();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[Toast ERROR] Activation failed.");
            }
        };

        // Run application using tray context
        Application.Run(context);
    }

    /// <summary>
    /// Logs every exception nobody else caught. Must run before any window
    /// or control is created (SetUnhandledExceptionMode throws after that).
    /// </summary>
    private static void RegisterCrashHandlers()
    {
        // UI thread: log and keep running instead of the WinForms crash
        // dialog. Power requests live on the engine thread, so the app
        // stays useful even if one UI update failed (fail-open).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) =>
            Log.Error(e.Exception, "[Crash] Unhandled UI exception, continuing.");

        // Other threads: the runtime terminates the process after this,
        // so only make sure the reason reaches the log.
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, $"[Crash] Unhandled exception (terminating: {e.IsTerminating}).");
            Log.CloseAndFlush();
        };

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Log.Warning(e.Exception, "[Crash] Unobserved task exception.");
            e.SetObserved();
        };
    }
}