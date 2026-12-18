using System.Text;
using System.Xml.Linq;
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
    public void TaskXmlUsesUtf16LeBomAndWindowsTriggerOrder()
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
                var xmlPath = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".xml");
                Assert.True(WindowsTaskScheduler.TryWriteTaskXmlFile(settings, exe, xmlPath, out var writeError), writeError);
                Assert.True(string.IsNullOrEmpty(writeError), writeError);

                // schtasks refuses UTF-8 task XML on non-UTF-8 ANSI codepages
                // (for example Chinese CP936): "The task XML is malformed".
                // The file must be UTF-16 LE with a BOM and a matching declaration.
                var bytes = File.ReadAllBytes(xmlPath);
                Assert.True(bytes.Length > 6);
                Assert.Equal([0xFF, 0xFE, 0x3C, 0x00, 0x3F, 0x00], bytes[..6]);

                var xml = File.ReadAllText(xmlPath, Encoding.Unicode);
                Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", xml, StringComparison.Ordinal);
                Assert.DoesNotContain("encoding=\"UTF-8\"", xml, StringComparison.OrdinalIgnoreCase);

                var built = WindowsTaskScheduler.BuildTaskXml(settings, exe, out var buildError);
                Assert.True(string.IsNullOrEmpty(buildError), buildError);
                Assert.Equal(xml, built);
                Assert.Contains("version=\"1.3\"", xml);
                Assert.Contains("<Arguments>--scheduled-run</Arguments>", xml);
                Assert.NotNull(XDocument.Parse(xml));

                // Real Windows task exports place StartBoundary before Enabled.
                var start = xml.IndexOf("<StartBoundary>", StringComparison.Ordinal);
                var enabled = xml.IndexOf("<Enabled>true</Enabled>", StringComparison.Ordinal);
                Assert.True(start >= 0 && enabled > start, "StartBoundary must precede the trigger Enabled element.");
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
