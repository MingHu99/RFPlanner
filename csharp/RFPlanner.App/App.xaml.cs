using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using RFPlanner.App.Helpers;
using RFPlanner.App.Localization;
using RFPlanner.App.Views;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Storage;

namespace RFPlanner.App;

public partial class App : Application
{
    private bool _handlingUnhandled;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    internal static string? StartupProjectFile { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length > 0)
        {
            string candidate = e.Args[0].Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(candidate)
                && (candidate.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || candidate.EndsWith(".rfp", StringComparison.OrdinalIgnoreCase))
                && File.Exists(candidate))
            {
                StartupProjectFile = Path.GetFullPath(candidate);
            }
        }
        LanguageManager.Initialize();
        base.OnStartup(e);
        ThemeManager.Initialize();
    }

    private static void LogError(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            string logPath = Path.Combine(WorkspacePaths.ExportsDir(), "rfplanner_error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n", Encoding.UTF8);
        }
        catch { }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        e.Handled = true;
        if (_handlingUnhandled) return;
        _handlingUnhandled = true;
        try
        {
            string msg = Loc.Format("App.UnhandledError.Message", e.Exception.Message);
            try
            {
                ModernMessageDialog.Show(MainWindow, msg, Loc.Get("App.UnhandledError.Title"), MessageBoxButton.OK, MessageBoxImage.Warning, primaryText: Loc.Get("Common.GotIt"));
            }
            catch
            {
                MessageBox.Show(msg, "RFPlanner", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _handlingUnhandled = false;
        }
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LogError(e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogError(e.Exception);
        e.SetObserved();
    }
}
