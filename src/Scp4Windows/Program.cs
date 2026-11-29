using System.Reflection;
using Scp4Windows.Core;
using Scp4Windows.UI;
using Scp4Windows.UI.Modern;

namespace Scp4Windows;

internal static class Program
{
    public const string RestartedArgument = "--restarted";
    public const string ExitArgument = "--exit";
    private const string MutexName = @"Local\Scp4Windows.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        bool restarted = args.Contains(RestartedArgument, StringComparer.OrdinalIgnoreCase);
        bool minimized = args.Contains(AutoStart.MinimizedArgument, StringComparer.OrdinalIgnoreCase);

        if (args.Contains(ExitArgument, StringComparer.OrdinalIgnoreCase))
        {
            // Ask a running instance to shut down cleanly (restores HidHide, stops rumble).
            WindowMessages.Broadcast(WindowMessages.Exit);
            return 0;
        }

        // One instance only: two copies would create two virtual pads per controller.
        Mutex mutex;
        try
        {
            mutex = new Mutex(false, MutexName);
            bool owned;
            try
            {
                // After a restart (window style switch, "Restart as administrator"), wait for the old copy to exit.
                owned = mutex.WaitOne(restarted ? 15000 : 0);
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }
            if (!owned)
            {
                WindowMessages.Broadcast(WindowMessages.ShowWindow);
                return 0;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // The mutex belongs to an instance running as administrator.
            WindowMessages.Broadcast(WindowMessages.ShowWindow);
            return 0;
        }

        try
        {
            Log.Initialize(AppSettings.Directory);
            string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";
            Log.Info($"Scp4Windows {version} starting{(HidHideManager.IsProcessElevated() ? " as administrator" : "")}" +
                     $"{(minimized ? " (minimized)" : "")} on {Environment.OSVersion.VersionString}.");
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal error", e.ExceptionObject as Exception);
            SystemTuning.Apply();

            var settings = AppSettings.Load();
            // A restart the user just asked for should show the window even if "start minimized" is on.
            bool startHidden = !restarted && (minimized || settings.StartMinimized);

            using var host = new AppHost(settings);
            host.Start();

            if (settings.WindowStyle == UiStyle.Classic)
                RunClassic(host, startHidden);
            else
                RunModern(host, startHidden);
            return 0;
        }
        finally
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private static void RunClassic(AppHost host, bool startHidden)
    {
        System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.CatchException);
        System.Windows.Forms.Application.ThreadException += (_, e) => Log.Error("Unexpected UI error", e.Exception);
        ApplicationConfiguration.Initialize();
        using var form = new MainForm(host, startHidden);
        System.Windows.Forms.Application.Run(form);
    }

    private static void RunModern(AppHost host, bool startHidden)
    {
        var app = new System.Windows.Application
        {
            // Windows 11 look; light or dark following the Windows setting unless the user picked one.
            ThemeMode = ModernWindow.ToThemeMode(host.Settings.Theme),
            ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown,
        };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("Unexpected UI error", e.Exception);
            e.Handled = true;
        };
        var window = new ModernWindow(host, startHidden);
        // Signing out or shutting down: exit cleanly so HidHide is restored.
        app.SessionEnding += (_, _) => window.ExitApp();
        app.Run();
    }
}
