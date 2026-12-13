using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using LINL.Models;
using LINL.Services;
using LINL.ViewModels;
using LINL.Views;

namespace LINL;

public partial class App : Application
{
    private static bool IsScheduledRun =>
        Environment.GetCommandLineArgs()
            .Any(argument => string.Equals(argument, "--scheduled-run", StringComparison.OrdinalIgnoreCase));

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteErrorLog(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteErrorLog(args.Exception);
            args.SetObserved();
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var store = SettingsStore.CreateDefault();
                var settings = store.Load();

                if (!settings.OnboardingCompleted)
                {
                    ShowOnboarding(desktop, store, settings);
                }
                else
                {
                    var viewModel = new MainWindowViewModel(store, settings);
                    var mainWindow = new MainWindow(viewModel);
                    desktop.MainWindow = mainWindow;

                    if (IsScheduledRun)
                    {
                        mainWindow.Opened += (_, _) =>
                            Dispatcher.UIThread.Post(
                                viewModel.StartScheduledRunFromTask,
                                DispatcherPriority.Background);
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog(ex);
                throw;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ShowOnboarding(
        IClassicDesktopStyleApplicationLifetime desktop,
        SettingsStore store,
        AppSettings settings)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var onboarding = new OnboardingWindow(store, settings);
        var completed = false;

        onboarding.Completed += (_, args) =>
        {
            completed = true;
            var mainWindow = new MainWindow(new MainWindowViewModel(args.Store, args.Settings));
            desktop.MainWindow = mainWindow;
            mainWindow.Show();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        };

        onboarding.Closed += (_, _) =>
        {
            if (!completed)
                desktop.Shutdown();
        };

        desktop.MainWindow = onboarding;
    }

    private static void WriteErrorLog(Exception? exception)
    {
        if (exception is null)
            return;

        try
        {
            var directory = SettingsStore.GetActiveDataDirectory();
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "error.log"),
                $"[{DateTimeOffset.Now:O}]{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Never let diagnostics hide the original problem.
        }
    }
}
