using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using LINL.Models;

namespace LINL.Services;

public static class WindowsTaskScheduler
{
    public const string TaskName = "ListeningIsNotLinger Scheduled Playback";
    private const string TaskXmlDeclaration = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private static readonly Encoding TaskXmlEncoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);

    public static (bool Success, string Message) Register(AppSettings settings, string executablePath)
    {
        try
        {
            var xmlPath = Path.Combine(Path.GetTempPath(), $"linl-task-{Guid.NewGuid():N}.xml");
            try
            {
                if (!TryWriteTaskXmlFile(settings, executablePath, xmlPath, out var error))
                    return (false, error ?? "日程设置无效。");

                var result = RegisterXmlFile(xmlPath);

                // schtasks may require an elevated process to create a task.
                // Re-run only the registration step through UAC; the elevated
                // helper (same exe, --register-task) writes the result back.
                // XML/encoding errors are reported directly instead of opening
                // a pointless UAC prompt.
                if (!result.Success && !Environment.IsPrivilegedProcess && !LooksLikeXmlError(result.Message))
                    return RegisterElevated(xmlPath, executablePath);

                return result;
            }
            finally
            {
                try { File.Delete(xmlPath); } catch { }
            }
        }
        catch (Exception ex)
        {
            return (false, $"注册任务失败：{ex.Message}");
        }
    }

    public static (bool Success, string Message) RegisterXmlFile(string xmlPath)
    {
        try
        {
            return RunSchtasks(
                ["/Create", "/TN", TaskName, "/XML", xmlPath, "/F"],
                "注册任务");
        }
        catch (Exception ex)
        {
            return (false, $"注册任务失败：{ex.Message}");
        }
    }

    public static string BuildTaskXml(AppSettings settings, string executablePath, out string? error)
    {
        var document = BuildTaskDocument(settings, executablePath, out error);
        return document is null ? string.Empty : SerializeTaskXml(document);
    }

    /// <summary>
    /// Writes the task XML as UTF-16 LE with a BOM, matching the encoding
    /// schtasks.exe expects. UTF-8 task XML fails on ANSI-codepage Windows
    /// (for example Chinese CP936) with "The task XML is malformed".
    /// </summary>
    public static bool TryWriteTaskXmlFile(
        AppSettings settings,
        string executablePath,
        string xmlPath,
        out string? error)
    {
        var document = BuildTaskDocument(settings, executablePath, out error);
        if (document is null)
            return false;

        File.WriteAllText(xmlPath, SerializeTaskXml(document), TaskXmlEncoding);
        return true;
    }

    private static string SerializeTaskXml(XDocument document) =>
        TaskXmlDeclaration + Environment.NewLine + document.ToString();

    private static XDocument? BuildTaskDocument(AppSettings settings, string executablePath, out string? error)
    {
        error = null;

        if (!settings.ScheduleEnabled)
        {
            error = "请先启用定时启动。";
            return null;
        }

        if (!TryGetTime(settings.ScheduleTimeText, out var time))
        {
            error = "时间格式应为 HH:mm。";
            return null;
        }

        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            error = "找不到 LINL.exe。请从发布目录运行程序后再注册任务。";
            return null;
        }

        if (!string.Equals(Path.GetFileName(executablePath), "LINL.exe", StringComparison.OrdinalIgnoreCase))
        {
            error = "请使用 LINL.exe 运行程序后再注册任务。";
            return null;
        }

        var triggers = BuildTriggers(settings, time, out error);
        if (triggers is null)
            return null;

        var user = string.IsNullOrWhiteSpace(Environment.UserDomainName)
            ? Environment.UserName
            : $"{Environment.UserDomainName}\\{Environment.UserName}";

        return new XDocument(
            new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.3"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Author", "ListeningIsNotLinger"),
                    new XElement(Ns + "Description", "LINL scheduled listening playback")),
                new XElement(Ns + "Triggers", triggers),
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", user),
                        new XElement(Ns + "LogonType", "InteractiveToken"),
                        new XElement(Ns + "RunLevel", "LeastPrivilege"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "AllowHardTerminate", "true"),
                    new XElement(Ns + "StartWhenAvailable", "true"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "IdleSettings",
                        new XElement(Ns + "StopOnIdleEnd", "false"),
                        new XElement(Ns + "RestartOnIdle", "false")),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "true"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT12H"),
                    new XElement(Ns + "Priority", "7")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", executablePath),
                        new XElement(Ns + "Arguments", "--scheduled-run"),
                        new XElement(Ns + "WorkingDirectory", AppContext.BaseDirectory)))));
    }

    public static (bool Success, string Message) Remove()
    {
        var result = RemoveTask();
        if (!result.Success && !Environment.IsPrivilegedProcess)
        {
            var executablePath = Environment.ProcessPath ?? string.Empty;
            if (string.Equals(Path.GetFileName(executablePath), "LINL.exe", StringComparison.OrdinalIgnoreCase)
                && File.Exists(executablePath))
            {
                return RemoveElevated(executablePath);
            }

            return (false, "移除任务需要管理员权限。请从 LINL.exe 启动程序后再试。");
        }

        return result;
    }

    public static (bool Success, string Message) RemoveTask()
    {
        try
        {
            return RunSchtasks(["/Delete", "/TN", TaskName, "/F"], "移除任务");
        }
        catch (Exception ex)
        {
            return (false, $"移除任务失败：{ex.Message}");
        }
    }

    public static bool IsRegistered()
    {
        try
        {
            var result = RunSchtasks(["/Query", "/TN", TaskName], "查询任务", throwOnFailure: false);
            return result.Success;
        }
        catch
        {
            return false;
        }
    }

    private static List<XElement>? BuildTriggers(AppSettings settings, TimeSpan time, out string? error)
    {
        error = null;
        var recurrence = (ScheduleRecurrence)settings.ScheduleRecurrence;
        var startDate = DateTime.Today;
        if (recurrence != ScheduleRecurrence.OneTime && DateTime.Now.TimeOfDay >= time)
            startDate = startDate.AddDays(1);
        var startBoundary = startDate.Date.Add(time).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

        if (recurrence == ScheduleRecurrence.OneTime)
        {
            if (settings.ScheduledAt is not { } at)
            {
                error = "请设置单次日程的日期。";
                return null;
            }

            var local = at.ToLocalTime();
            if (local <= DateTimeOffset.Now)
            {
                error = "单次日程时间已过。";
                return null;
            }

            startBoundary = local.DateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            // Windows exports triggers as StartBoundary, then Enabled.
            // Keep that canonical order; schtasks is stricter than the XSD here.
            return
            [
                new XElement(Ns + "TimeTrigger",
                    new XElement(Ns + "StartBoundary", startBoundary),
                    new XElement(Ns + "Enabled", "true"))
            ];
        }

        if (recurrence == ScheduleRecurrence.Weekly)
        {
            var days = GetSelectedWeekdays(settings.ScheduleWeekdaysMask);
            if (days.Count == 0)
            {
                error = "请至少选择一个星期。";
                return null;
            }

            return
            [
                new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", startBoundary),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByWeek",
                        new XElement(Ns + "WeeksInterval", "1"),
                        new XElement(Ns + "DaysOfWeek", days.Select(day => new XElement(Ns + day)))))
            ];
        }

        if (recurrence == ScheduleRecurrence.Monthly)
        {
            var days = ParseDays(settings.ScheduleMonthDays);
            if (days.Count == 0)
            {
                error = "请填写每月日期，例如 1,15,28。";
                return null;
            }

            return
            [
                new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", startBoundary),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByMonth",
                        new XElement(Ns + "DaysOfMonth", days.Select(day => new XElement(Ns + "Day", day))),
                        new XElement(Ns + "Months", AllMonths())))
            ];
        }

        if (recurrence == ScheduleRecurrence.Yearly)
        {
            var dates = ParseYearlyDates(settings.ScheduleYearlyDates);
            if (dates.Count == 0)
            {
                error = "请填写每年日期，例如 06-07。";
                return null;
            }

            return dates.Select(date => new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", startBoundary),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByMonth",
                        new XElement(Ns + "DaysOfMonth", new XElement(Ns + "Day", date.Day)),
                        new XElement(Ns + "Months", MonthName(date.Month)))))
                .ToList();
        }

        error = "未知的日程类型。";
        return null;
    }

    private static (bool Success, string Message) RegisterElevated(string xmlPath, string executablePath)
    {
        var resultPath = CreateResultPath();
        return RunElevatedHelper(
            executablePath,
            $"--register-task \"{xmlPath}\" \"{resultPath}\"",
            resultPath,
            "注册任务");
    }

    private static (bool Success, string Message) RemoveElevated(string executablePath)
    {
        var resultPath = CreateResultPath();
        return RunElevatedHelper(
            executablePath,
            $"--remove-task \"{resultPath}\"",
            resultPath,
            "移除任务");
    }

    private static string CreateResultPath() =>
        Path.Combine(Path.GetTempPath(), $"linl-task-result-{Guid.NewGuid():N}.txt");

    private static bool LooksLikeXmlError(string message)
    {
        return message.Contains("XML", StringComparison.OrdinalIgnoreCase)
            || message.Contains("encoding", StringComparison.OrdinalIgnoreCase)
            || message.Contains("编码", StringComparison.OrdinalIgnoreCase)
            || message.Contains("格式", StringComparison.OrdinalIgnoreCase);
    }

    private static (bool Success, string Message) RunElevatedHelper(
        string executablePath,
        string arguments,
        string resultPath,
        string operation)
    {
        try
        {
            var psi = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = arguments,
                WorkingDirectory = AppContext.BaseDirectory,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(psi);
            if (process is null)
                return (false, $"{operation}需要管理员权限，但无法启动授权进程。");

            if (!process.WaitForExit(120_000))
            {
                try { process.Kill(); } catch { }
                return (false, $"等待管理员授权超时，{operation}未完成。");
            }

            if (!File.Exists(resultPath))
                return (false, $"管理员授权进程未返回{operation}结果。");

            var lines = File.ReadAllLines(resultPath, Encoding.UTF8);
            var success = lines.Length > 0 && lines[0].Trim() == "1";
            var message = lines.Length > 1 ? string.Join(Environment.NewLine, lines.Skip(1)) : string.Empty;
            if (success)
                return (true, string.IsNullOrWhiteSpace(message) ? $"{operation}成功。" : message);
            return (false, string.IsNullOrWhiteSpace(message) ? $"{operation}失败。" : message);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, $"已取消管理员授权，{operation}未完成。");
        }
        catch (Win32Exception ex)
        {
            return (false, $"请求管理员权限失败：{ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, $"管理员{operation}失败：{ex.Message}");
        }
        finally
        {
            try { File.Delete(resultPath); } catch { }
        }
    }

    private static (bool Success, string Message) RunSchtasks(
        string[] arguments,
        string operation,
        bool throwOnFailure = true)
    {
        try
        {
            var systemDirectory = Environment.SystemDirectory;
            var psi = new ProcessStartInfo(Path.Combine(systemDirectory, "schtasks.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = systemDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments)
                psi.ArgumentList.Add(argument);

            using var process = Process.Start(psi);
            if (process is null)
                return (false, $"{operation}失败：无法启动 schtasks。");

            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit(15000);

            if (process.ExitCode == 0)
                return (true, $"{operation}成功。");

            var message = string.IsNullOrWhiteSpace(error) ? output.Trim() : error.Trim();
            if (string.IsNullOrWhiteSpace(message))
                message = $"退出代码 {process.ExitCode}";
            return (false, $"{operation}失败：{message}");
        }
        catch (Exception ex)
        {
            if (throwOnFailure)
                return (false, $"{operation}失败：{ex.Message}");
            return (false, ex.Message);
        }
    }

    private static bool TryGetTime(string text, out TimeSpan time)
    {
        if (TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            time = parsed.ToTimeSpan();
            return true;
        }

        time = default;
        return false;
    }

    private static List<string> GetSelectedWeekdays(int mask)
    {
        var result = new List<string>();
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            if ((mask & (1 << (int)day)) == 0)
                continue;
            result.Add(day switch
            {
                DayOfWeek.Monday => "Monday",
                DayOfWeek.Tuesday => "Tuesday",
                DayOfWeek.Wednesday => "Wednesday",
                DayOfWeek.Thursday => "Thursday",
                DayOfWeek.Friday => "Friday",
                DayOfWeek.Saturday => "Saturday",
                _ => "Sunday"
            });
        }

        return result;
    }

    private static List<int> ParseDays(string text)
    {
        return text.Split([',', '，', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var day) ? day : 0)
            .Where(day => day is >= 1 and <= 31)
            .Distinct()
            .OrderBy(day => day)
            .ToList();
    }

    private static List<(int Month, int Day)> ParseYearlyDates(string text)
    {
        var result = new List<(int Month, int Day)>();
        foreach (var item in text.Split([',', '，', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (DateTime.TryParseExact(item, ["MM-dd", "M-d", "MM/dd", "M/d"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                result.Add((date.Month, date.Day));
            }
        }

        return result.Distinct().ToList();
    }

    private static IEnumerable<XElement> AllMonths() =>
        Enumerable.Range(1, 12).Select(MonthName);

    private static XElement MonthName(int month)
    {
        var name = month switch
        {
            1 => "January",
            2 => "February",
            3 => "March",
            4 => "April",
            5 => "May",
            6 => "June",
            7 => "July",
            8 => "August",
            9 => "September",
            10 => "October",
            11 => "November",
            _ => "December"
        };
        return new XElement(Ns + name);
    }
}
