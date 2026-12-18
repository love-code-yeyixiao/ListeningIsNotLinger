using System.Text;
using Avalonia;
using LINL.Services;

namespace LINL;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Internal UAC helpers: the normal app starts itself through "runas"
        // so schtasks can manage the task with administrator rights. They must
        // run before the single-instance mutex is acquired.
        if (args.Length >= 3 && args[0] == "--register-task")
            return RunTaskHelper(() => WindowsTaskScheduler.RegisterXmlFile(args[1]), args[2]);
        if (args.Length >= 2 && args[0] == "--remove-task")
            return RunTaskHelper(WindowsTaskScheduler.RemoveTask, args[1]);

        using var mutex = new Mutex(true, @"Local\ListeningIsNotLinger.SingleInstance", out var isFirstInstance);
        if (!isFirstInstance)
            return 0;

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static int RunTaskHelper(Func<(bool Success, string Message)> action, string resultPath)
    {
        var result = action();
        var text = (result.Success ? "1" : "0") + Environment.NewLine + result.Message;
        try
        {
            File.WriteAllText(resultPath, text, new UTF8Encoding(false));
        }
        catch
        {
            // The parent reports the missing result if the file cannot be written.
        }

        return result.Success ? 0 : 1;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
