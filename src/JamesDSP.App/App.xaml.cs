using System.IO;
using System.Windows;
using System.Windows.Threading;
using JamesDSP.Core;
using MessageBox = System.Windows.MessageBox;

namespace JamesDSP.App;

public partial class App : System.Windows.Application
{
    public static bool StartMinimized { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        StartMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        var prefs = UiPreferencesManager.Load();
        Loc.ApplyLanguage(UiPreferencesManager.ResolveEffectiveLanguage(prefs.Language));
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("DispatcherUnhandledException", e.Exception);
        string message = Loc.F("S_App_CrashMessage", GetCrashLogPath(), e.Exception.Message)
            + "\n\n" + Loc.T("S_App_CrashReportPrompt");
        var choice = MessageBox.Show(
            message,
            Loc.T("S_App_CrashTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Error);
        if (choice == MessageBoxResult.Yes)
        {
            try
            {
                string url = FeedbackHelper.BuildCrashReportUrl(UpdateManager.GetCurrentAppVersion(), e.Exception);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Avoid throwing while launching browser from crash handler
            }
        }
        e.Handled = true;
        Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            WriteCrashLog("AppDomain.UnhandledException", ex);
        }
    }

    private static string GetCrashLogPath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "JamesDSP");
        return Path.Combine(dir, "crash.log");
    }

    private static void WriteCrashLog(string source, Exception ex)
    {
        try
        {
            string path = GetCrashLogPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(
                path,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}\n{ex}\n\n");
        }
        catch
        {
            // Avoid throwing from crash logger
        }
    }
}
