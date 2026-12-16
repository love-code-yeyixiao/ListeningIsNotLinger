using CommunityToolkit.Mvvm.ComponentModel;

namespace LINL.Models;

public enum PlayOrderMode
{
    Natural = 0,
    Custom = 1
}

public enum ScheduleRecurrence
{
    OneTime = 0,
    Weekly = 1,
    Monthly = 2,
    Yearly = 3
}

public enum AfterPlayAction
{
    None = 0,
    OpenFolder = 1,
    RunCommand = 2,
    Shutdown = 3,
    Restart = 4
}

public sealed class AppSettings
{
    public string? FolderPath { get; set; }
    public string? NextFolderPath { get; set; }
    public bool IncludeSubfolders { get; set; }
    public string ExcludePatterns { get; set; } = string.Empty;
    public int RepeatCount { get; set; } = 1;
    public int OrderMode { get; set; }
    public List<string> CustomOrder { get; set; } = [];
    public bool RecognizeVariantOrdinals { get; set; } = true;
    public double Volume { get; set; } = 80;
    public double Speed { get; set; } = 1.0;
    public int ReminderFileCount { get; set; } = 2;
    public bool AutoContinue { get; set; } = true;
    public bool ScheduleEnabled { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public int ScheduleRecurrence { get; set; }
    public int ScheduleWeekdaysMask { get; set; }
    public string ScheduleMonthDays { get; set; } = string.Empty;
    public string ScheduleYearlyDates { get; set; } = string.Empty;
    public string ScheduleTimeText { get; set; } = "08:00";
    public bool SingleFilePerScheduledRun { get; set; }
    public string AutomationCursorFolder { get; set; } = string.Empty;
    public int AutomationCursorIndex { get; set; }
    public AfterPlayAction AfterAction { get; set; }
    public string AfterActionArgument { get; set; } = string.Empty;
    public AfterPlayAction AfterFileAction { get; set; }
    public string AfterFileActionArgument { get; set; } = string.Empty;
    public string? PlaybackTrackPath { get; set; }
    public double PlaybackPositionSeconds { get; set; }
    public double PlaybackDurationSeconds { get; set; }
    public int PlaybackRepeatIndex { get; set; }
    public bool OnboardingCompleted { get; set; }
}

public sealed partial class TrackItem : ObservableObject
{
    public TrackItem(string filePath, int number, string folderLabel = "")
    {
        FilePath = filePath;
        FileName = System.IO.Path.GetFileName(filePath);
        Title = System.IO.Path.GetFileNameWithoutExtension(filePath);
        FolderLabel = folderLabel;
        _number = number;
    }

    public string FilePath { get; }
    public string FileName { get; }
    public string Title { get; }
    public string FolderLabel { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NumberText))]
    private int _number;

    [ObservableProperty]
    private bool _isCurrent;

    public string NumberText => Number.ToString("00");
}
