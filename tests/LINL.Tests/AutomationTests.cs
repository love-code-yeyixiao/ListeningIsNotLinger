using LINL.Models;
using LINL.Services;

namespace LINL.Tests;

public sealed class SubfolderGroupingTests
{
    [Fact]
    public void RecursiveScanKeepsTextbookSubfoldersTogether()
    {
        var root = Path.Combine(Path.GetTempPath(), "linl-subfolder-tests-" + Guid.NewGuid().ToString("N"));
        var bookA = Path.Combine(root, "Textbook A");
        var bookB = Path.Combine(root, "Textbook B");
        Directory.CreateDirectory(bookA);
        Directory.CreateDirectory(bookB);

        try
        {
            var layout = new[]
            {
                (bookB, "10.mp3"),
                (bookA, "02.mp3"),
                (bookB, "01.mp3"),
                (bookA, "01.mp3")
            };

            foreach (var (folder, name) in layout)
                File.WriteAllText(Path.Combine(folder, name), "not real audio");

            var files = PlaylistBuilder.Scan(root, includeSubfolders: true, excludePatterns: null);
            var relative = files.Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).ToArray();

            Assert.Equal(
                ["Textbook A/01.mp3", "Textbook A/02.mp3", "Textbook B/01.mp3", "Textbook B/10.mp3"],
                relative);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

public sealed class TaskSchedulerXmlTests
{
    [Fact]
    public void TaskXmlIsSchemaOrderedForEveryRecurrence()
    {
        var folder = Path.Combine(Path.GetTempPath(), "linl-task-xml-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "LINL.exe");
        File.WriteAllText(exe, "not a real executable");

        try
        {
            var cases = new[]
            {
                new AppSettings
                {
                    ScheduleEnabled = true,
                    ScheduleRecurrence = (int)ScheduleRecurrence.Weekly,
                    ScheduleWeekdaysMask = (1 << (int)DayOfWeek.Monday) | (1 << (int)DayOfWeek.Friday),
                    ScheduleTimeText = "18:16"
                },
                new AppSettings
                {
                    ScheduleEnabled = true,
                    ScheduleRecurrence = (int)ScheduleRecurrence.Monthly,
                    ScheduleMonthDays = "1,15,28",
                    ScheduleTimeText = "08:00"
                },
                new AppSettings
                {
                    ScheduleEnabled = true,
                    ScheduleRecurrence = (int)ScheduleRecurrence.Yearly,
                    ScheduleYearlyDates = "06-07,12-25",
                    ScheduleTimeText = "09:30"
                },
                new AppSettings
                {
                    ScheduleEnabled = true,
                    ScheduleRecurrence = (int)ScheduleRecurrence.OneTime,
                    ScheduledAt = DateTimeOffset.Now.AddDays(2),
                    ScheduleTimeText = "07:45"
                }
            };

            foreach (var settings in cases)
            {
                var xml = WindowsTaskScheduler.BuildTaskXml(settings, exe, out var error);

                Assert.True(string.IsNullOrEmpty(error), error);
                Assert.NotEmpty(xml);
                Assert.Contains("version=\"1.3\"", xml);
                Assert.Contains("<Arguments>--scheduled-run</Arguments>", xml);

                // Task Scheduler triggerBaseType is a sequence: Enabled must
                // come before StartBoundary. Wrong order makes schtasks reject the XML.
                var enabled = xml.IndexOf("<Enabled>true</Enabled>", StringComparison.Ordinal);
                var start = xml.IndexOf("<StartBoundary>", StringComparison.Ordinal);
                Assert.True(enabled >= 0 && start > enabled, "Enabled must precede StartBoundary in task XML.");
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
