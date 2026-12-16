using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LINL.Models;
using LINL.Services;

namespace LINL.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private static readonly double[] SpeedOptions = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0];
    private static readonly int[] ReminderOptions = [1, 2, 3, 5];
    private static readonly AfterPlayAction[] AfterActionOptions =
    [
        AfterPlayAction.None,
        AfterPlayAction.OpenFolder,
        AfterPlayAction.RunCommand,
        AfterPlayAction.Shutdown,
        AfterPlayAction.Restart
    ];

    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly AudioPlayer _player;
    private readonly DispatcherTimer _timer;

    private CancellationTokenSource? _replayCts;
    private CancellationTokenSource? _finishCts;
    private CancellationTokenSource? _resumeSeekCts;
    private bool _finishing;
    private DateTimeOffset? _lastTriggeredOccurrence;
    private bool _singleFileAutomatedRun;
    private bool _automatedRunLaunchedByTask;
    private bool _suppressReactions;
    private bool _updatingPosition;
    private bool _disposed;
    private int _playsDone;
    private bool _reminderShown;
    private bool _syncingScheduleTimeText;
    private bool _syncingScheduleDateText;
    private bool _suppressPersistence;
    private DateTime _lastScheduleCheck = DateTime.MinValue;
    private int CurrentIndex = -1;
    private double _pendingResumeSeconds;
    private long _lastProgressPersistAt;

    public MainWindowViewModel()
        : this(SettingsStore.CreateDefault(), null)
    {
    }

    public MainWindowViewModel(SettingsStore store, AppSettings? settings = null)
    {
        _store = store;
        _settings = settings ?? store.Load();
        _player = new AudioPlayer();
        _player.PlaybackEnded += OnPlaybackEnded;
        _player.PlaybackError += OnPlaybackError;

        Tracks = new ObservableCollection<TrackItem>();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _timer.Tick += (_, _) => OnTimerTick();

        _suppressReactions = true;
        try
        {
            ActiveFolder = _settings.FolderPath;
            NextFolder = _settings.NextFolderPath;
            IncludeSubfolders = _settings.IncludeSubfolders;
            ExcludePatterns = _settings.ExcludePatterns;
            RepeatCountIndex = Math.Clamp(_settings.RepeatCount, 1, 3) - 1;
            OrderModeIndex = _settings.OrderMode == (int)PlayOrderMode.Custom ? 1 : 0;
            RecognizeVariantOrdinals = _settings.RecognizeVariantOrdinals;
            Volume = Math.Clamp(_settings.Volume, 0, 100);
            SpeedIndex = IndexOfSpeed(_settings.Speed);
            ReminderCountIndex = IndexOfReminder(_settings.ReminderFileCount);
            AutoContinue = _settings.AutoContinue;
            AfterActionIndex = Math.Clamp((int)_settings.AfterAction, 0, AfterActionOptions.Length - 1);
            AfterActionArgument = _settings.AfterActionArgument;
            AfterFileActionIndex = Math.Clamp((int)_settings.AfterFileAction, 0, AfterActionOptions.Length - 1);
            AfterFileActionArgument = _settings.AfterFileActionArgument;
            SingleFilePerScheduledRun = _settings.SingleFilePerScheduledRun;
            ScheduleRecurrenceIndex = Math.Clamp((int)_settings.ScheduleRecurrence, 0, 3);
            var mask = _settings.ScheduleWeekdaysMask;
            MondayChecked = (mask & (1 << (int)DayOfWeek.Monday)) != 0;
            TuesdayChecked = (mask & (1 << (int)DayOfWeek.Tuesday)) != 0;
            WednesdayChecked = (mask & (1 << (int)DayOfWeek.Wednesday)) != 0;
            ThursdayChecked = (mask & (1 << (int)DayOfWeek.Thursday)) != 0;
            FridayChecked = (mask & (1 << (int)DayOfWeek.Friday)) != 0;
            SaturdayChecked = (mask & (1 << (int)DayOfWeek.Saturday)) != 0;
            SundayChecked = (mask & (1 << (int)DayOfWeek.Sunday)) != 0;
            ScheduleMonthDaysText = _settings.ScheduleMonthDays;
            ScheduleYearlyDatesText = _settings.ScheduleYearlyDates;

            var defaultSchedule = DateTime.Now.AddMinutes(5);
            ScheduleDate = defaultSchedule.Date;
            ScheduleTime = defaultSchedule.TimeOfDay;
            if (_settings.ScheduledAt is { } savedSchedule)
            {
                var local = savedSchedule.ToLocalTime();
                ScheduleDate = local.Date;
                ScheduleTime = local.TimeOfDay;
            }

            if (TimeOnly.TryParseExact(_settings.ScheduleTimeText, ["H:mm", "HH:mm"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var savedTime))
            {
                ScheduleTime = savedTime.ToTimeSpan();
            }

            if (_settings.ScheduleEnabled
                && (ScheduleRecurrenceIndex != 0
                    || (_settings.ScheduledAt ?? DateTimeOffset.MinValue) > DateTimeOffset.Now))
            {
                ScheduleEnabled = true;
            }
        }
        finally
        {
            _suppressReactions = false;
        }

        if (!string.IsNullOrWhiteSpace(ActiveFolder))
            RefreshTracks(silent: true);

        RestorePlaybackProgress();

        if (_player.InitializationError is not null)
        {
            AudioError = "音频引擎不可用，播放功能已禁用。";
            Status = "音频引擎不可用";
        }
        else if (!HasRestoredProgress)
        {
            Status = Tracks.Count > 0
                ? $"已载入 {Tracks.Count} 个音频"
                : "就绪";
        }

        _player.Volume = (int)Math.Round(Volume);
        _player.Rate = (float)CurrentSpeed;
        _timer.Start();
        _ = RefreshWindowsTaskScheduleStatusAsync();
    }

    public ObservableCollection<TrackItem> Tracks { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderDisplay))]
    private string? _activeFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextFolderDisplay))]
    private string? _nextFolder;

    [ObservableProperty]
    private TrackItem? _selectedTrack;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NowPlayingTitle), nameof(NowPlayingFolder))]
    private TrackItem? _currentTrack;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph), nameof(PlaybackStateText))]
    private bool _isPlaying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph), nameof(PlaybackStateText))]
    private bool _isPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackStateText))]
    private bool _isFolderCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackStateText))]
    private bool _hasRestoredProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarVisible))]
    private bool _isPresentationMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarVisible))]
    private bool _isSidebarCollapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeText))]
    private double _volume = 80;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds = 1;

    [ObservableProperty]
    private string _positionText = "00:00";

    [ObservableProperty]
    private string _durationText = "00:00";

    [ObservableProperty]
    private string _repeatProgressText = string.Empty;

    [ObservableProperty]
    private int _speedIndex = 2;

    [ObservableProperty]
    private int _repeatCountIndex;

    [ObservableProperty]
    private int _orderModeIndex;

    [ObservableProperty]
    private bool _recognizeVariantOrdinals = true;

    [ObservableProperty]
    private bool _includeSubfolders;

    [ObservableProperty]
    private string _excludePatterns = string.Empty;

    [ObservableProperty]
    private int _reminderCountIndex = 1;

    [ObservableProperty]
    private bool _autoContinue = true;

    [ObservableProperty]
    private bool _scheduleEnabled;

    [ObservableProperty]
    private DateTime? _scheduleDate;

    [ObservableProperty]
    private string _scheduleDateText = DateTime.Today.ToString("yyyy-MM-dd");

    [ObservableProperty]
    private TimeSpan? _scheduleTime;

    [ObservableProperty]
    private string _scheduleTimeText = "18:00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneTimeSchedule), nameof(IsWeeklySchedule),
        nameof(IsMonthlySchedule), nameof(IsYearlySchedule))]
    private int _scheduleRecurrenceIndex;

    [ObservableProperty]
    private bool _mondayChecked;

    [ObservableProperty]
    private bool _tuesdayChecked;

    [ObservableProperty]
    private bool _wednesdayChecked;

    [ObservableProperty]
    private bool _thursdayChecked;

    [ObservableProperty]
    private bool _fridayChecked;

    [ObservableProperty]
    private bool _saturdayChecked;

    [ObservableProperty]
    private bool _sundayChecked;

    [ObservableProperty]
    private string _scheduleMonthDaysText = string.Empty;

    [ObservableProperty]
    private string _scheduleYearlyDatesText = string.Empty;

    [ObservableProperty]
    private bool _singleFilePerScheduledRun;

    [ObservableProperty]
    private string _taskSchedulerStatus = "未检查";

    [ObservableProperty]
    private bool _taskSchedulerBusy;

    [ObservableProperty]
    private string _scheduleStatus = "未设置自动播放时间";

    [ObservableProperty]
    private string _clockText = DateTime.Now.ToString("HH:mm:ss");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAfterActionArgument), nameof(AfterActionArgumentHint))]
    private int _afterActionIndex;

    [ObservableProperty]
    private string _afterActionArgument = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAfterFileActionArgument), nameof(AfterFileActionArgumentHint))]
    private int _afterFileActionIndex;

    [ObservableProperty]
    private string _afterFileActionArgument = string.Empty;

    [ObservableProperty]
    private bool _shutdownPending;

    [ObservableProperty]
    private string _status = "就绪";

    [ObservableProperty]
    private string _trackSummary = "尚未载入音频";

    [ObservableProperty]
    private bool _reminderVisible;

    [ObservableProperty]
    private string _reminderText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAudioError))]
    private string? _audioError;

    public string FolderDisplay => string.IsNullOrWhiteSpace(ActiveFolder) ? "尚未选择文件夹" : ActiveFolder;
    public string NextFolderDisplay => string.IsNullOrWhiteSpace(NextFolder) ? "未设置接续文件夹" : NextFolder;
    public string StorageModeText => _store.IsPortable
        ? $"便携模式 · {_store.SettingsPath}"
        : $"标准模式 · {_store.SettingsPath}";
    public string NowPlayingTitle => CurrentTrack?.Title ?? "未选择音频";
    public string NowPlayingFolder => CurrentTrack is null
        ? "—"
        : Path.GetFileName(Path.GetDirectoryName(CurrentTrack.FilePath)) ?? "当前文件夹";
    public string PlayPauseGlyph => IsPlaying ? "❚❚" : "▶";
    public string PlaybackStateText => IsPlaying ? "播放中" : IsPaused ? "已暂停" : IsFolderCompleted ? "已完成" : HasRestoredProgress ? "已恢复" : "就绪";
    public string VolumeText => $"{(int)Math.Round(Volume)}%";
    public bool IsSidebarVisible => !IsPresentationMode && !IsSidebarCollapsed;
    public bool HasAudioError => !string.IsNullOrWhiteSpace(AudioError);
    public bool ShowAfterActionArgument => AfterActionIndex is 1 or 2;
    public string AfterActionArgumentHint => AfterActionIndex switch
    {
        1 => "可留空使用当前文件夹，或填写要打开的文件夹路径",
        2 => "例如：notepad.exe D:\\通知.txt",
        _ => string.Empty
    };
    public bool IsOneTimeSchedule => ScheduleRecurrenceIndex == (int)ScheduleRecurrence.OneTime;
    public bool IsWeeklySchedule => ScheduleRecurrenceIndex == (int)ScheduleRecurrence.Weekly;
    public bool IsMonthlySchedule => ScheduleRecurrenceIndex == (int)ScheduleRecurrence.Monthly;
    public bool IsYearlySchedule => ScheduleRecurrenceIndex == (int)ScheduleRecurrence.Yearly;
    public bool ShowAfterFileActionArgument => AfterFileActionIndex is 1 or 2;
    public string AfterFileActionArgumentHint => AfterFileActionIndex switch
    {
        1 => "可留空使用当前文件夹，或填写要打开的文件夹路径",
        2 => "例如：notepad.exe D:\\通知.txt",
        _ => string.Empty
    };

    public int RepeatCount => RepeatCountIndex + 1;
    public double CurrentSpeed => SpeedOptions[Math.Clamp(SpeedIndex, 0, SpeedOptions.Length - 1)];
    public int ReminderFileCount => ReminderOptions[Math.Clamp(ReminderCountIndex, 0, ReminderOptions.Length - 1)];
    public AfterPlayAction SelectedAfterAction => AfterActionOptions[Math.Clamp(AfterActionIndex, 0, AfterActionOptions.Length - 1)];
    public AfterPlayAction SelectedAfterFileAction => AfterActionOptions[Math.Clamp(AfterFileActionIndex, 0, AfterActionOptions.Length - 1)];
    public SettingsStore SettingsStore => _store;
    public AppSettings CurrentSettings => _settings;

    public bool IsUserSeeking { get; set; }

    partial void OnActiveFolderChanged(string? value)
    {
        OnPropertyChanged(nameof(FolderDisplay));
        PersistSettings();
    }

    partial void OnNextFolderChanged(string? value)
    {
        OnPropertyChanged(nameof(NextFolderDisplay));
        PersistSettings();
    }

    partial void OnVolumeChanged(double value)
    {
        OnPropertyChanged(nameof(VolumeText));
        if (!_suppressReactions && _player.IsAvailable)
        {
            if (IsMuted && value > 0)
                IsMuted = false;
            _player.Volume = IsMuted ? 0 : (int)Math.Round(value);
            _settings.Volume = value;
        }
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (_player.IsAvailable)
            _player.Volume = value ? 0 : (int)Math.Round(Volume);
    }

    partial void OnIsPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseGlyph));
        OnPropertyChanged(nameof(PlaybackStateText));
    }

    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PlaybackStateText));

    partial void OnIsPresentationModeChanged(bool value) => OnPropertyChanged(nameof(IsSidebarVisible));

    partial void OnSpeedIndexChanged(int value)
    {
        if (!_suppressReactions && _player.IsAvailable)
            _player.Rate = (float)CurrentSpeed;
        PersistSettings();
    }

    partial void OnRepeatCountIndexChanged(int value)
    {
        UpdateRepeatProgressText();
        PersistSettings();
    }

    partial void OnOrderModeIndexChanged(int value)
    {
        if (!_suppressReactions)
            ReorderTracks();
        PersistSettings();
    }

    partial void OnRecognizeVariantOrdinalsChanged(bool value)
    {
        if (!_suppressReactions)
            ReorderTracks();
        PersistSettings();
    }

    partial void OnIncludeSubfoldersChanged(bool value) => PersistSettings();

    partial void OnExcludePatternsChanged(string value) => PersistSettings();

    partial void OnReminderCountIndexChanged(int value) => PersistSettings();

    partial void OnAutoContinueChanged(bool value) => PersistSettings();

    partial void OnScheduleEnabledChanged(bool value)
    {
        _lastTriggeredOccurrence = null;
        if (!_suppressReactions)
        {
            PersistSettings();
            if (value && IsOneTimeSchedule)
            {
                var at = GetScheduledAt();
                if (at is null || at <= DateTimeOffset.Now)
                {
                    var adjusted = DateTime.Now.AddMinutes(5);
                    _suppressReactions = true;
                    try
                    {
                        ScheduleDate = adjusted.Date;
                        ScheduleTime = adjusted.TimeOfDay;
                    }
                    finally
                    {
                        _suppressReactions = false;
                    }

                    Status = "定时时间已调整为 5 分钟后。";
                    PersistSettings();
                }
            }
        }
    }

    partial void OnScheduleRecurrenceIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsOneTimeSchedule));
        OnPropertyChanged(nameof(IsWeeklySchedule));
        OnPropertyChanged(nameof(IsMonthlySchedule));
        OnPropertyChanged(nameof(IsYearlySchedule));
        ScheduleOptionsChanged();
    }

    partial void OnMondayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnTuesdayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnWednesdayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnThursdayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnFridayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnSaturdayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnSundayCheckedChanged(bool value) => ScheduleOptionsChanged();

    partial void OnScheduleMonthDaysTextChanged(string value) => ScheduleOptionsChanged();

    partial void OnScheduleYearlyDatesTextChanged(string value) => ScheduleOptionsChanged();

    partial void OnSingleFilePerScheduledRunChanged(bool value) => PersistSettings();

    partial void OnAfterFileActionIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowAfterFileActionArgument));
        OnPropertyChanged(nameof(AfterFileActionArgumentHint));
        PersistSettings();
    }

    partial void OnAfterFileActionArgumentChanged(string value) => PersistSettings();

    private void ScheduleOptionsChanged()
    {
        if (_suppressReactions)
            return;

        _lastTriggeredOccurrence = null;
        TaskSchedulerStatus = "日程已修改，请重新应用";
        UpdateScheduleStatus();
        PersistSettings();
    }

    private int BuildWeekdayMask()
    {
        var mask = 0;
        if (MondayChecked) mask |= 1 << (int)DayOfWeek.Monday;
        if (TuesdayChecked) mask |= 1 << (int)DayOfWeek.Tuesday;
        if (WednesdayChecked) mask |= 1 << (int)DayOfWeek.Wednesday;
        if (ThursdayChecked) mask |= 1 << (int)DayOfWeek.Thursday;
        if (FridayChecked) mask |= 1 << (int)DayOfWeek.Friday;
        if (SaturdayChecked) mask |= 1 << (int)DayOfWeek.Saturday;
        if (SundayChecked) mask |= 1 << (int)DayOfWeek.Sunday;
        return mask;
    }

    partial void OnScheduleDateChanged(DateTime? value)
    {
        if (value is { } date)
        {
            var text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.Equals(ScheduleDateText, text, StringComparison.Ordinal))
            {
                _syncingScheduleDateText = true;
                ScheduleDateText = text;
                _syncingScheduleDateText = false;
            }
        }

        _lastTriggeredOccurrence = null;
        UpdateScheduleStatus();
        PersistSettings();
    }

    partial void OnScheduleDateTextChanged(string value)
    {
        if (_syncingScheduleDateText)
            return;

        if (DateTime.TryParseExact(value.Trim(), ["yyyy-MM-dd", "yyyy/M/d", "yyyy-M-d"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            ScheduleDate = date;
        }
    }

    partial void OnScheduleTimeChanged(TimeSpan? value)
    {
        if (value is { } time)
        {
            var text = time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            if (!string.Equals(ScheduleTimeText, text, StringComparison.Ordinal))
            {
                _syncingScheduleTimeText = true;
                ScheduleTimeText = text;
                _syncingScheduleTimeText = false;
            }
        }

        _lastTriggeredOccurrence = null;
        UpdateScheduleStatus();
        PersistSettings();
    }

    partial void OnScheduleTimeTextChanged(string value)
    {
        if (_syncingScheduleTimeText)
            return;

        if (TimeOnly.TryParseExact(value.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            ScheduleTime = parsed.ToTimeSpan();
        }
        else
        {
            Status = "时间格式：HH:mm";
        }
    }

    partial void OnAfterActionIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowAfterActionArgument));
        OnPropertyChanged(nameof(AfterActionArgumentHint));
        PersistSettings();
    }

    partial void OnAfterActionArgumentChanged(string value) => PersistSettings();

    partial void OnPositionSecondsChanged(double value)
    {
        if (_updatingPosition || _suppressReactions || CurrentTrack is null)
            return;

        var clamped = Math.Max(0, value);
        PositionText = FormatTime(TimeSpan.FromSeconds(clamped));

        if (HasRestoredProgress && !IsPlaying && !IsPaused)
        {
            _pendingResumeSeconds = clamped;
            return;
        }

        if (_player.IsAvailable)
            _player.SeekTo(TimeSpan.FromSeconds(clamped));
    }

    [RelayCommand]
    private void PlayPause()
    {
        if (!_player.IsAvailable)
        {
            Status = AudioError ?? "音频引擎不可用。";
            return;
        }

        if (IsPlaying)
        {
            _player.Pause();
            IsPlaying = false;
            IsPaused = true;
            Status = string.Empty;
            PersistPlaybackProgress(force: true);
            return;
        }

        if (IsFolderCompleted)
        {
            StartFromBeginningInternal();
            return;
        }

        if (IsPaused && CurrentTrack is not null)
        {
            _player.Resume();
            IsPlaying = true;
            IsPaused = false;
            Status = string.Empty;
            return;
        }

        if (CurrentTrack is not null)
        {
            if (!IsPlaying && !IsPaused)
                IsSidebarCollapsed = true;
            CancelPendingWork();
            PlayCurrentFile();
            return;
        }

        StartFromBeginningInternal();
    }

    [RelayCommand]
    private void StartFromBeginning() => StartFromBeginningInternal();

    private void StartFromBeginningInternal()
    {
        CancelAutomatedRun();
        if (string.IsNullOrWhiteSpace(ActiveFolder))
        {
            Status = "请先选择听力文件夹。";
            return;
        }

        if (Tracks.Count == 0)
            RefreshTracks(silent: true);

        if (Tracks.Count == 0)
        {
            Status = "当前文件夹没有可播放的音频。";
            return;
        }

        StartTrack(Tracks[0]);
    }

    [RelayCommand]
    private void Stop()
    {
        CancelAutomatedRun();
        CancelPendingWork();
        _player.Stop();
        IsPlaying = false;
        IsPaused = false;
        IsFolderCompleted = false;
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;
        _playsDone = 0;
        ResetProgress();
        UpdateRepeatProgressText();
        Status = "已停止。";
        PersistPlaybackProgress(force: true);
    }

    [RelayCommand]
    private void Next()
    {
        if (Tracks.Count == 0)
            return;

        CancelAutomatedRun();
        var index = CurrentIndex < 0 ? 0 : CurrentIndex + 1;
        if (index >= Tracks.Count)
        {
            Status = "已经是当前文件夹的最后一个音频。";
            return;
        }

        StartTrack(Tracks[index]);
    }

    [RelayCommand]
    private void Previous()
    {
        if (Tracks.Count == 0)
            return;

        CancelAutomatedRun();
        var index = CurrentIndex <= 0 ? 0 : CurrentIndex - 1;
        StartTrack(Tracks[index]);
    }

    [RelayCommand]
    private void PlaySelected()
    {
        if (SelectedTrack is null)
        {
            Status = "请先在播放列表中选择一个音频。";
            return;
        }

        CancelAutomatedRun();
        StartTrack(SelectedTrack);
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private async Task RegisterWindowsTaskScheduleAsync()
    {
        if (TaskSchedulerBusy)
            return;

        TaskSchedulerBusy = true;
        try
        {
            PersistSettings();
            var executable = Environment.ProcessPath ?? string.Empty;
            var result = await Task.Run(() => WindowsTaskScheduler.Register(_settings, executable));
            TaskSchedulerStatus = result.Message;
            Status = result.Message;
        }
        finally
        {
            TaskSchedulerBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveWindowsTaskScheduleAsync()
    {
        if (TaskSchedulerBusy)
            return;

        TaskSchedulerBusy = true;
        try
        {
            var result = await Task.Run(WindowsTaskScheduler.Remove);
            TaskSchedulerStatus = result.Message;
            Status = result.Message;
        }
        finally
        {
            TaskSchedulerBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshWindowsTaskScheduleStatusAsync()
    {
        var registered = await Task.Run(WindowsTaskScheduler.IsRegistered);
        TaskSchedulerStatus = registered ? "已注册" : "未注册";
    }

    [RelayCommand]
    private void Rescan()
    {
        if (string.IsNullOrWhiteSpace(ActiveFolder))
        {
            Status = "请先选择听力文件夹。";
            return;
        }

        CancelAutomatedRun();
        CancelPendingWork();
        _player.Stop();
        IsPlaying = false;
        IsPaused = false;
        IsFolderCompleted = false;
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;
        CurrentTrack?.IsCurrent = false;
        CurrentTrack = null;
        CurrentIndex = -1;
        SelectedTrack = null;
        ResetProgress();
        ReminderVisible = false;
        _reminderShown = false;
        RefreshTracks();
        PersistSettings();
    }

    [RelayCommand]
    private void ClearNextFolder()
    {
        NextFolder = null;
        Status = "已清除接续文件夹。";
        PersistSettings();
    }

    [RelayCommand]
    private void MoveSelectedUp()
    {
        var track = SelectedTrack;
        var index = track is null ? -1 : Tracks.IndexOf(track);
        if (index <= 0)
            return;

        Tracks.Move(index, index - 1);
        AfterCustomReorder(track!);
    }

    [RelayCommand]
    private void MoveSelectedDown()
    {
        var track = SelectedTrack;
        var index = track is null ? -1 : Tracks.IndexOf(track);
        if (index < 0 || index >= Tracks.Count - 1)
            return;

        Tracks.Move(index, index + 1);
        AfterCustomReorder(track!);
    }

    private void AfterCustomReorder(TrackItem track)
    {
        _settings.CustomOrder = Tracks.Select(item => item.FilePath).ToList();
        if (OrderModeIndex != 1)
            OrderModeIndex = 1;
        else
            RenumberTracks();
        SelectedTrack = track;
        if (CurrentTrack is not null)
            CurrentIndex = Tracks.IndexOf(CurrentTrack);
        UpdateTrackSummary();
        PersistSettings();
        Status = "已更新自定义播放顺序。";
    }

    [RelayCommand]
    private void ResetOrder()
    {
        _settings.CustomOrder.Clear();
        if (OrderModeIndex != 0)
            OrderModeIndex = 0;
        else
            ReorderTracks();
        PersistSettings();
        Status = "已恢复按文件名序号排序。";
    }

    [RelayCommand]
    private void DismissReminder() => ReminderVisible = false;

    [RelayCommand]
    private void CancelShutdown()
    {
        if (!ShutdownPending)
            return;

        try
        {
            var psi = new ProcessStartInfo("shutdown.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/a");
            Process.Start(psi);
            Status = "已取消系统关机/重启。";
        }
        catch (Exception ex)
        {
            Status = $"取消失败：{ex.Message}";
        }

        ShutdownPending = false;
    }

    public void SetActiveFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            Status = $"文件夹路径无效：{ex.Message}";
            return;
        }

        if (!Directory.Exists(fullPath))
        {
            Status = $"找不到文件夹：{fullPath}";
            return;
        }

        var folderChanged = !PathsEqual(ActiveFolder, fullPath);
        CancelAutomatedRun();
        CancelPendingWork();
        _player.Stop();
        IsPlaying = false;
        IsPaused = false;
        IsFolderCompleted = false;
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;
        _playsDone = 0;
        CurrentTrack?.IsCurrent = false;
        CurrentTrack = null;
        CurrentIndex = -1;
        SelectedTrack = null;
        ResetProgress();
        ReminderVisible = false;
        _reminderShown = false;

        if (folderChanged)
        {
            _settings.CustomOrder.Clear();
            _settings.AutomationCursorFolder = string.Empty;
            _settings.AutomationCursorIndex = 0;
            if (PathsEqual(NextFolder, fullPath))
                NextFolder = null;
        }

        ActiveFolder = fullPath;
        RefreshTracks();
        PersistSettings();
    }

    public void SetNextFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!Directory.Exists(fullPath))
            {
                Status = $"找不到接续文件夹：{fullPath}";
                return;
            }

            NextFolder = fullPath;
            Status = PathsEqual(ActiveFolder, fullPath)
                ? "接续文件夹与当前文件夹相同，播放结束时不会重复接续。"
                : $"已设置接续文件夹：{Path.GetFileName(fullPath)}";
            PersistSettings();
        }
        catch (Exception ex)
        {
            Status = $"接续文件夹路径无效：{ex.Message}";
        }
    }

    public void SeekRelative(double seconds)
    {
        if (CurrentTrack is null || !_player.IsAvailable)
            return;

        if (HasRestoredProgress && !IsPlaying && !IsPaused)
        {
            var target = Math.Clamp(PositionSeconds + seconds, 0, Math.Max(0, DurationSeconds));
            _pendingResumeSeconds = target;
            _updatingPosition = true;
            try
            {
                PositionSeconds = target;
                PositionText = FormatTime(TimeSpan.FromSeconds(target));
            }
            finally
            {
                _updatingPosition = false;
            }
            PersistPlaybackProgress(force: true);
            return;
        }

        _player.SeekBy(TimeSpan.FromSeconds(seconds));
        UpdateProgressFromPlayer();
    }

    public void BeginSeek() => IsUserSeeking = true;

    public void EndSeek()
    {
        IsUserSeeking = false;
        if (CurrentTrack is null || !_player.IsAvailable)
            return;

        if (HasRestoredProgress && !IsPlaying && !IsPaused)
        {
            _pendingResumeSeconds = PositionSeconds;
            PersistPlaybackProgress(force: true);
            return;
        }

        _player.SeekTo(TimeSpan.FromSeconds(PositionSeconds));
        UpdateProgressFromPlayer();
    }

    public void BeginSettingsHandoff()
    {
        _suppressPersistence = true;
        _timer.Stop();
        CancelPendingWork();
    }

    public void EndSettingsHandoff()
    {
        if (_disposed)
            return;

        _suppressPersistence = false;
        _timer.Start();
    }

    private void RefreshTracks(bool silent = false)
    {
        Tracks.Clear();
        CurrentIndex = -1;
        ResetProgress();
        UpdateRepeatProgressText();

        if (string.IsNullOrWhiteSpace(ActiveFolder))
        {
            TrackSummary = "尚未载入音频";
            return;
        }

        try
        {
            var files = PlaylistBuilder.Scan(ActiveFolder, IncludeSubfolders, ExcludePatterns, RecognizeVariantOrdinals);
            if (OrderModeIndex == 1)
                files = PlaylistBuilder.ApplyCustomOrder(files, _settings.CustomOrder, RecognizeVariantOrdinals);

            for (var i = 0; i < files.Count; i++)
                Tracks.Add(new TrackItem(files[i], i + 1, GetFolderLabel(ActiveFolder, files[i])));

            _settings.CustomOrder = _settings.CustomOrder
                .Where(path => files.Contains(path, StringComparer.OrdinalIgnoreCase))
                .ToList();

            UpdateTrackSummary();
            OnPropertyChanged(nameof(NowPlayingTitle));
            OnPropertyChanged(nameof(NowPlayingFolder));

            if (!silent)
            {
                Status = Tracks.Count == 0
                    ? "文件夹中没有可播放的音频，请检查格式或排除规则。"
                    : $"已载入 {Tracks.Count} 个音频。";
            }
        }
        catch (Exception ex)
        {
            TrackSummary = "载入失败";
            Status = $"读取文件夹失败：{ex.Message}";
        }
    }

    private void ReorderTracks()
    {
        var current = CurrentTrack;
        var selected = SelectedTrack;

        var ordered = OrderModeIndex == 1
            ? PlaylistBuilder.ApplyCustomOrder(
                Tracks.Select(item => item.FilePath), _settings.CustomOrder, RecognizeVariantOrdinals)
            : Tracks.Select(item => item.FilePath)
                .OrderBy(path => path, new NaturalStringComparer(RecognizeVariantOrdinals))
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

        var byPath = Tracks.ToDictionary(item => item.FilePath, StringComparer.OrdinalIgnoreCase);
        Tracks.Clear();
        var number = 1;
        foreach (var path in ordered)
        {
            if (!byPath.TryGetValue(path, out var item))
                continue;
            item.Number = number++;
            Tracks.Add(item);
        }

        if (current is not null)
        {
            CurrentIndex = Tracks.IndexOf(current);
            CurrentTrack = current;
        }

        SelectedTrack = selected is not null && Tracks.Contains(selected) ? selected : null;
        UpdateTrackSummary();
    }

    private void RenumberTracks()
    {
        for (var i = 0; i < Tracks.Count; i++)
            Tracks[i].Number = i + 1;

        if (CurrentTrack is not null)
            CurrentIndex = Tracks.IndexOf(CurrentTrack);
    }

    private void UpdateTrackSummary()
    {
        var orderText = OrderModeIndex == 1 ? "自定义顺序" : "文件名序号";
        TrackSummary = Tracks.Count == 0
            ? "没有可播放的音频"
            : $"{Tracks.Count} 个音频 · {orderText}";
    }

    private void StartTrack(TrackItem track)
    {
        if (!_player.IsAvailable)
        {
            Status = AudioError ?? "音频引擎不可用。";
            return;
        }

        var index = Tracks.IndexOf(track);
        if (index < 0)
            return;

        var wasIdle = !IsPlaying && !IsPaused;
        CancelPendingWork();
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;
        if (CurrentTrack is not null && !ReferenceEquals(CurrentTrack, track))
            CurrentTrack.IsCurrent = false;

        CurrentIndex = index;
        CurrentTrack = track;
        track.IsCurrent = true;
        SelectedTrack = track;
        _playsDone = 0;
        IsPaused = false;
        IsFolderCompleted = false;
        if (wasIdle)
            IsSidebarCollapsed = true;
        ResetProgress();
        PlayCurrentFile();
        CheckReminder();
    }

    private void PlayCurrentFile()
    {
        if (CurrentTrack is null || !_player.IsAvailable)
            return;

        var resumeAt = Math.Max(0, _pendingResumeSeconds);
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;

        _player.PlayFile(CurrentTrack.FilePath, resumeAt);
        IsPlaying = true;
        IsPaused = false;

        if (resumeAt > 0.2)
        {
            _updatingPosition = true;
            try
            {
                PositionSeconds = resumeAt;
                PositionText = FormatTime(TimeSpan.FromSeconds(resumeAt));
            }
            finally
            {
                _updatingPosition = false;
            }

            ScheduleResumeSeek(resumeAt, CurrentTrack);
        }

        UpdateRepeatProgressText();
        Status = resumeAt > 0.2
            ? $"从 {FormatTime(TimeSpan.FromSeconds(resumeAt))} 继续"
            : string.Empty;
    }

    private void OnPlaybackEnded(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(HandleTrackEnded);
    }

    private void OnPlaybackError(object? sender, string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
                return;

            IsPlaying = false;
            IsPaused = false;
            Status = $"{message} 跳过：{CurrentTrack?.FileName}";
            if (_singleFileAutomatedRun)
            {
                ExecuteAfterFileAction();
                CompleteSingleFileAutomatedRun();
                return;
            }
            if (CurrentIndex >= 0 && CurrentIndex + 1 < Tracks.Count)
                StartTrack(Tracks[CurrentIndex + 1]);
            else
                _ = FinishFolderAsync();
        });
    }

    private void HandleTrackEnded()
    {
        if (_disposed || _finishing || CurrentTrack is null)
            return;

        if (!IsPlaying && !IsPaused)
            return;

        _playsDone++;
        if (_playsDone < RepeatCount)
        {
            IsPlaying = false;
            IsPaused = false;
            UpdateRepeatProgressText();
            Status = $"第 {_playsDone} 遍结束，即将播放第 {_playsDone + 1} 遍…";
            ScheduleReplay();
            return;
        }

        var fileAction = SelectedAfterFileAction;
        ExecuteAfterFileAction();

        if (_singleFileAutomatedRun)
        {
            CompleteSingleFileAutomatedRun();
            return;
        }

        if (fileAction is AfterPlayAction.Shutdown or AfterPlayAction.Restart)
        {
            IsPlaying = false;
            IsPaused = false;
            return;
        }

        if (CurrentIndex >= 0 && CurrentIndex + 1 < Tracks.Count)
        {
            StartTrack(Tracks[CurrentIndex + 1]);
            return;
        }

        _ = FinishFolderAsync();
    }

    private void CompleteSingleFileAutomatedRun()
    {
        var launchedByTask = _automatedRunLaunchedByTask;
        _singleFileAutomatedRun = false;
        _automatedRunLaunchedByTask = false;
        IsPlaying = false;
        IsPaused = false;
        IsFolderCompleted = true;
        _playsDone = 0;
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;
        ResetProgress();
        UpdateRepeatProgressText();
        CurrentTrack?.IsCurrent = false;

        if (Tracks.Count > 0)
        {
            _settings.AutomationCursorFolder = ActiveFolder ?? string.Empty;
            _settings.AutomationCursorIndex = (CurrentIndex + 1) % Tracks.Count;
        }

        Status = "本次日程播放完成";
        PersistSettings();

        if (launchedByTask)
            _ = ShutdownAfterDelayAsync();
    }

    private async Task ShutdownAfterDelayAsync()
    {
        await Task.Delay(1200);
        if (_disposed)
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
                lifetime.Shutdown();
        });
    }

    private void CancelAutomatedRun()
    {
        _singleFileAutomatedRun = false;
        _automatedRunLaunchedByTask = false;
    }

    private void ScheduleReplay()
    {
        CancelReplay();
        _replayCts = new CancellationTokenSource();
        _ = ReplayAfterDelayAsync(_replayCts.Token);
    }

    private async Task ReplayAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(900, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || _disposed)
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!token.IsCancellationRequested && CurrentTrack is not null && !IsPlaying)
                PlayCurrentFile();
        });
    }

    private async Task FinishFolderAsync()
    {
        if (_finishing || _disposed)
            return;

        _finishing = true;
        CancelReplay();
        _player.Stop();
        IsPlaying = false;
        IsPaused = false;
        IsFolderCompleted = true;
        _playsDone = 0;
        _pendingResumeSeconds = 0;
        HasRestoredProgress = false;
        ResetProgress();
        UpdateRepeatProgressText();
        RepeatProgressText = "本文件夹播放完成";
        CurrentTrack?.IsCurrent = false;
        ReminderVisible = false;
        OnPropertyChanged(nameof(PlaybackStateText));
        PersistPlaybackProgress(force: true);

        var next = NextFolder;
        if (!string.IsNullOrWhiteSpace(next) && AutoContinue && !PathsEqual(next, ActiveFolder))
        {
            Status = $"「{FolderName(ActiveFolder)}」播放完成，1.5 秒后接续「{FolderName(next)}」…";
            _finishCts = new CancellationTokenSource();
            try
            {
                await Task.Delay(1500, _finishCts.Token);
            }
            catch (OperationCanceledException)
            {
                _finishing = false;
                return;
            }

            _finishCts.Dispose();
            _finishCts = null;
            _finishing = false;
            NextFolder = null;
            SetActiveFolder(next);
            if (!PathsEqual(ActiveFolder, next))
            {
                Status = "接续文件夹不可用，已停止接续。";
                ExecuteAfterAction();
            }
            else if (Tracks.Count > 0)
            {
                StartTrack(Tracks[0]);
            }
            else
            {
                Status = "接续文件夹中没有可播放的音频。";
                ExecuteAfterAction();
            }
            return;
        }

        Status = "全部播放完成。";
        _finishing = false;
        ExecuteAfterAction();
    }

    private void ExecuteAfterAction() =>
        ExecuteAction(SelectedAfterAction, AfterActionArgument, afterFile: false);

    private void ExecuteAfterFileAction() =>
        ExecuteAction(SelectedAfterFileAction, AfterFileActionArgument, afterFile: true);

    private void ExecuteAction(AfterPlayAction action, string argument, bool afterFile)
    {
        if (ShutdownPending)
            return;

        try
        {
            switch (action)
            {
                case AfterPlayAction.None:
                    break;

                case AfterPlayAction.OpenFolder:
                {
                    var target = string.IsNullOrWhiteSpace(argument) ? ActiveFolder : argument.Trim();
                    if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
                    {
                        Status = "用于打开的文件夹不存在";
                        return;
                    }

                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"")
                    {
                        UseShellExecute = true
                    });
                    Status = afterFile ? "文件播放完成，已打开文件夹" : "播放完成，已打开文件夹";
                    break;
                }

                case AfterPlayAction.RunCommand:
                {
                    if (string.IsNullOrWhiteSpace(argument))
                    {
                        Status = "未填写要运行的命令";
                        return;
                    }

                    var psi = new ProcessStartInfo("cmd.exe")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = ActiveFolder ?? Environment.CurrentDirectory
                    };
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add(argument);
                    Process.Start(psi);
                    Status = afterFile ? "文件播放完成，已运行命令" : "播放完成，已运行命令";
                    break;
                }

                case AfterPlayAction.Shutdown:
                    IssueSystemPowerAction("/s");
                    break;

                case AfterPlayAction.Restart:
                    IssueSystemPowerAction("/r");
                    break;
            }
        }
        catch (Exception ex)
        {
            Status = $"执行任务失败：{ex.Message}";
        }
    }

    private void IssueSystemPowerAction(string argument)
    {
        var psi = new ProcessStartInfo("shutdown.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(argument);
        psi.ArgumentList.Add("/t");
        psi.ArgumentList.Add("60");
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("LINL listening session finished");
        Process.Start(psi);
        ShutdownPending = true;
        Status = argument == "/s"
            ? "全部播放完成。系统将在 60 秒后关机，可在本窗口取消。"
            : "全部播放完成。系统将在 60 秒后重启，可在本窗口取消。";
    }

    private void OnTimerTick()
    {
        var now = DateTime.Now;
        var clock = now.ToString("HH:mm:ss");
        if (ClockText != clock)
            ClockText = clock;

        UpdateProgressFromPlayer();
        if ((now - _lastScheduleCheck).TotalSeconds >= 1)
        {
            _lastScheduleCheck = now;
            UpdateScheduleStatus();
            TryTriggerSchedule();
        }

        if (IsPlaying || IsPaused)
            PersistPlaybackProgress();
    }

    private void UpdateProgressFromPlayer()
    {
        if (!_player.IsAvailable)
            return;

        var length = _player.LengthMilliseconds;
        var time = _player.TimeMilliseconds;

        if (length > 0)
        {
            if (!IsUserSeeking)
            {
                _updatingPosition = true;
                try
                {
                    DurationSeconds = length / 1000.0;
                    PositionSeconds = Math.Clamp(time / 1000.0, 0, DurationSeconds);
                }
                finally
                {
                    _updatingPosition = false;
                }

                PositionText = FormatTime(TimeSpan.FromMilliseconds(time));
            }

            DurationText = FormatTime(TimeSpan.FromMilliseconds(length));
        }
    }

    private void UpdateScheduleStatus()
    {
        var now = DateTimeOffset.Now;
        if (!ScheduleEnabled)
        {
            ScheduleStatus = "未启用";
            return;
        }

        var next = GetNextScheduleOccurrence(now);
        if (next is null)
        {
            ScheduleStatus = "无有效日程";
            return;
        }

        var delta = next.Value - now;
        var text = $"下次 {next.Value:MM-dd HH:mm}";
        if (delta <= TimeSpan.FromHours(24))
            text += $" · {FormatCountdown(delta)}";

        if (ScheduleStatus != text)
            ScheduleStatus = text;
    }

    private void TryTriggerSchedule()
    {
        if (!ScheduleEnabled || _disposed)
            return;

        var now = DateTimeOffset.Now;
        var due = GetNextScheduleOccurrence(now.AddMinutes(-2));
        if (due is null || now < due || now - due > TimeSpan.FromMinutes(2))
            return;

        if (_lastTriggeredOccurrence == due)
            return;

        _lastTriggeredOccurrence = due;

        if (IsPlaying || IsPaused)
        {
            Status = "已有播放，跳过本次日程";
            return;
        }

        if (string.IsNullOrWhiteSpace(ActiveFolder))
        {
            Status = "日程触发：未选择文件夹";
            return;
        }

        if (Tracks.Count == 0)
            RefreshTracks(silent: true);
        if (Tracks.Count == 0)
        {
            Status = "日程触发：没有可播放的音频";
            return;
        }

        StartScheduledSession(launchedByTask: false);
        if (IsOneTimeSchedule)
            ScheduleEnabled = false;
    }

    public void StartScheduledRunFromTask()
    {
        if (!ScheduleEnabled)
            return;

        if (string.IsNullOrWhiteSpace(ActiveFolder))
            return;

        if (Tracks.Count == 0)
            RefreshTracks(silent: true);
        if (Tracks.Count == 0)
            return;

        StartScheduledSession(launchedByTask: true);
        if (IsOneTimeSchedule)
            ScheduleEnabled = false;
    }

    private void StartScheduledSession(bool launchedByTask)
    {
        _singleFileAutomatedRun = SingleFilePerScheduledRun;
        _automatedRunLaunchedByTask = launchedByTask;
        _lastTriggeredOccurrence = GetNextScheduleOccurrence(DateTimeOffset.Now.AddMinutes(-2))
                                   ?? _lastTriggeredOccurrence;
        IsSidebarCollapsed = true;

        if (_singleFileAutomatedRun)
        {
            var index = GetAutomationCursorIndex();
            Status = "日程：单文件播放";
            StartTrack(Tracks[index]);
        }
        else
        {
            Status = "日程：开始播放";
            StartTrack(Tracks[0]);
        }
    }

    private int GetAutomationCursorIndex()
    {
        if (Tracks.Count == 0)
            return 0;

        if (!PathsEqual(_settings.AutomationCursorFolder, ActiveFolder))
            return 0;

        return Math.Clamp(_settings.AutomationCursorIndex, 0, Tracks.Count - 1);
    }

    private DateTimeOffset? GetNextScheduleOccurrence(DateTimeOffset from)
    {
        if (ScheduleTime is not { } time)
            return null;

        var recurrence = (ScheduleRecurrence)Math.Clamp(ScheduleRecurrenceIndex, 0, 3);
        if (recurrence == ScheduleRecurrence.OneTime)
        {
            var at = GetScheduledAt();
            return at is not null && at > from ? at : null;
        }

        if (recurrence == ScheduleRecurrence.Weekly)
        {
            var mask = BuildWeekdayMask();
            if (mask == 0)
                return null;

            for (var offset = 0; offset <= 8; offset++)
            {
                var date = from.Date.AddDays(offset);
                if ((mask & (1 << (int)date.DayOfWeek)) == 0)
                    continue;

                var candidate = ToLocalDateTimeOffset(date.Date + time);
                if (candidate > from)
                    return candidate;
            }

            return null;
        }

        if (recurrence == ScheduleRecurrence.Monthly)
        {
            var days = ParseMonthDays(ScheduleMonthDaysText);
            if (days.Count == 0)
                return null;

            for (var offset = 0; offset <= 370; offset++)
            {
                var date = from.Date.AddDays(offset);
                if (!days.Contains(date.Day))
                    continue;

                var candidate = ToLocalDateTimeOffset(date.Date + time);
                if (candidate > from)
                    return candidate;
            }

            return null;
        }

        var yearly = ParseYearlyDates(ScheduleYearlyDatesText);
        if (yearly.Count == 0)
            return null;

        for (var offset = 0; offset <= 370; offset++)
        {
            var date = from.Date.AddDays(offset);
            if (!yearly.Contains((date.Month, date.Day)))
                continue;

            var candidate = ToLocalDateTimeOffset(date.Date + time);
            if (candidate > from)
                return candidate;
        }

        return null;
    }

    private static DateTimeOffset ToLocalDateTimeOffset(DateTime local)
    {
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static HashSet<int> ParseMonthDays(string text)
    {
        return text.Split([',', '，', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var day) ? day : 0)
            .Where(day => day is >= 1 and <= 31)
            .ToHashSet();
    }

    private static HashSet<(int Month, int Day)> ParseYearlyDates(string text)
    {
        var result = new HashSet<(int, int)>();
        foreach (var item in text.Split([',', '，', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (DateTime.TryParseExact(item, ["MM-dd", "M-d", "MM/dd", "M/d"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                result.Add((date.Month, date.Day));
            }
        }

        return result;
    }

    private DateTimeOffset? GetScheduledAt()
    {
        if (ScheduleDate is not { } date || ScheduleTime is not { } time)
            return null;

        var local = date.Date + time;
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private void CheckReminder()
    {
        if (_reminderShown || CurrentTrack is null || Tracks.Count <= 1 || CurrentIndex < 0)
            return;

        var remainingAfterCurrent = Tracks.Count - CurrentIndex - 1;
        if (remainingAfterCurrent > ReminderFileCount)
            return;

        _reminderShown = true;
        ReminderText = remainingAfterCurrent == 0
            ? "当前文件夹即将结束。"
            : $"当前文件夹还剩 {remainingAfterCurrent + 1} 个音频。";

        if (!string.IsNullOrWhiteSpace(NextFolder))
        {
            ReminderText += PathsEqual(NextFolder, ActiveFolder)
                ? " 接续文件夹与当前相同。"
                : AutoContinue
                    ? $" 接续：{Path.GetFileName(NextFolder)}"
                    : $" 已设置接续：{Path.GetFileName(NextFolder)}";
        }
        else
        {
            ReminderText += " 未设置接续文件夹。";
        }

        if (SelectedAfterAction != AfterPlayAction.None && string.IsNullOrWhiteSpace(NextFolder))
            ReminderText += " 结束后执行任务。";

        ReminderVisible = true;
    }

    private void UpdateRepeatProgressText()
    {
        if (CurrentTrack is null)
        {
            RepeatProgressText = string.Empty;
            return;
        }

        var current = Math.Min(_playsDone + 1, RepeatCount);
        RepeatProgressText = RepeatCount == 1
            ? string.Empty
            : $"第 {current} / {RepeatCount} 遍";
    }

    private void ResetProgress()
    {
        _updatingPosition = true;
        try
        {
            PositionSeconds = 0;
            DurationSeconds = 1;
            PositionText = "00:00";
            DurationText = "00:00";
        }
        finally
        {
            _updatingPosition = false;
        }
    }

    private void CancelReplay()
    {
        _replayCts?.Cancel();
        _replayCts?.Dispose();
        _replayCts = null;
    }

    private void CancelPendingWork()
    {
        CancelReplay();
        _finishCts?.Cancel();
        _finishCts?.Dispose();
        _finishCts = null;
        _resumeSeekCts?.Cancel();
        _resumeSeekCts?.Dispose();
        _resumeSeekCts = null;
        _finishing = false;
    }

    private void PersistSettings()
    {
        if (_suppressReactions || _suppressPersistence)
            return;

        _settings.FolderPath = ActiveFolder;
        _settings.NextFolderPath = NextFolder;
        _settings.IncludeSubfolders = IncludeSubfolders;
        _settings.ExcludePatterns = ExcludePatterns;
        _settings.RepeatCount = RepeatCount;
        _settings.OrderMode = OrderModeIndex;
        _settings.RecognizeVariantOrdinals = RecognizeVariantOrdinals;
        _settings.Volume = Volume;
        _settings.Speed = CurrentSpeed;
        _settings.ReminderFileCount = ReminderFileCount;
        _settings.AutoContinue = AutoContinue;
        _settings.ScheduleEnabled = ScheduleEnabled;
        _settings.ScheduledAt = GetScheduledAt();
        _settings.ScheduleRecurrence = ScheduleRecurrenceIndex;
        _settings.ScheduleWeekdaysMask = BuildWeekdayMask();
        _settings.ScheduleMonthDays = ScheduleMonthDaysText;
        _settings.ScheduleYearlyDates = ScheduleYearlyDatesText;
        _settings.ScheduleTimeText = ScheduleTimeText;
        _settings.SingleFilePerScheduledRun = SingleFilePerScheduledRun;
        _settings.AfterAction = SelectedAfterAction;
        _settings.AfterActionArgument = AfterActionArgument;
        _settings.AfterFileAction = SelectedAfterFileAction;
        _settings.AfterFileActionArgument = AfterFileActionArgument;
        CapturePlaybackProgress();
        _lastProgressPersistAt = Environment.TickCount64;
        _store.Save(_settings);
    }

    private void PersistPlaybackProgress(bool force = false)
    {
        if (_disposed || _suppressPersistence)
            return;

        var now = Environment.TickCount64;
        if (!force && now - _lastProgressPersistAt < 5000)
            return;

        _lastProgressPersistAt = now;
        CapturePlaybackProgress();
        _store.Save(_settings);
    }

    private void CapturePlaybackProgress()
    {
        if (CurrentTrack is null || IsFolderCompleted)
        {
            _settings.PlaybackTrackPath = null;
            _settings.PlaybackPositionSeconds = 0;
            _settings.PlaybackDurationSeconds = 0;
            _settings.PlaybackRepeatIndex = 0;
            return;
        }

        var position = Math.Max(0, PositionSeconds);
        if (_player.IsAvailable && (IsPlaying || IsPaused))
        {
            var playerPosition = _player.TimeMilliseconds / 1000.0;
            if (playerPosition > 0.01)
                position = playerPosition;
        }

        var duration = Math.Max(0, DurationSeconds);
        if (_player.IsAvailable && _player.LengthMilliseconds > 0)
            duration = _player.LengthMilliseconds / 1000.0;

        _settings.PlaybackTrackPath = CurrentTrack.FilePath;
        _settings.PlaybackPositionSeconds = position;
        _settings.PlaybackDurationSeconds = duration;
        _settings.PlaybackRepeatIndex = Math.Clamp(_playsDone, 0, 2);
    }

    private void RestorePlaybackProgress()
    {
        if (Tracks.Count == 0 || string.IsNullOrWhiteSpace(_settings.PlaybackTrackPath))
            return;

        var track = Tracks.FirstOrDefault(item => PathsEqual(item.FilePath, _settings.PlaybackTrackPath));
        if (track is null)
        {
            _settings.PlaybackTrackPath = null;
            _settings.PlaybackPositionSeconds = 0;
            _settings.PlaybackDurationSeconds = 0;
            _settings.PlaybackRepeatIndex = 0;
            return;
        }

        var position = double.IsFinite(_settings.PlaybackPositionSeconds)
            ? Math.Max(0, _settings.PlaybackPositionSeconds)
            : 0;
        var duration = double.IsFinite(_settings.PlaybackDurationSeconds)
            ? Math.Max(0, _settings.PlaybackDurationSeconds)
            : 0;

        CurrentIndex = Tracks.IndexOf(track);
        CurrentTrack = track;
        track.IsCurrent = true;
        SelectedTrack = track;
        _playsDone = Math.Clamp(_settings.PlaybackRepeatIndex, 0, Math.Max(0, RepeatCount - 1));
        _pendingResumeSeconds = position;
        HasRestoredProgress = true;
        IsPlaying = false;
        IsPaused = false;
        IsFolderCompleted = false;

        _updatingPosition = true;
        try
        {
            DurationSeconds = Math.Max(duration, position > 0 ? position + 1 : 1);
            PositionSeconds = position;
            PositionText = FormatTime(TimeSpan.FromSeconds(position));
            DurationText = FormatTime(TimeSpan.FromSeconds(DurationSeconds));
        }
        finally
        {
            _updatingPosition = false;
        }

        UpdateRepeatProgressText();
        Status = position > 0.2
            ? $"已恢复上次进度：{track.Title} · {FormatTime(TimeSpan.FromSeconds(position))}"
            : $"已恢复上次音频：{track.Title}，点击播放继续。";
    }

    private void ScheduleResumeSeek(double seconds, TrackItem track)
    {
        _resumeSeekCts?.Cancel();
        _resumeSeekCts?.Dispose();
        _resumeSeekCts = new CancellationTokenSource();
        _ = ApplyResumeSeekAsync(seconds, track, _resumeSeekCts.Token);
    }

    private async Task ApplyResumeSeekAsync(double seconds, TrackItem track, CancellationToken token)
    {
        try
        {
            await Task.Delay(700, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || _disposed)
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (token.IsCancellationRequested || _disposed || !ReferenceEquals(CurrentTrack, track))
                return;

            if (_player.IsAvailable && _player.LengthMilliseconds > 0)
                _player.SeekTo(TimeSpan.FromSeconds(seconds));
        });
    }

    private static int IndexOfSpeed(double speed)
    {
        var index = Array.FindIndex(SpeedOptions, option => Math.Abs(option - speed) < 0.001);
        return index < 0 ? 2 : index;
    }

    private static int IndexOfReminder(int count)
    {
        var index = Array.FindIndex(ReminderOptions, option => option == count);
        return index < 0 ? 1 : index;
    }

    private static bool PathsEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string FolderName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "当前文件夹";
        return Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name
            ? name
            : path;
    }

    private static string FormatTime(TimeSpan value) =>
        value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{value.Minutes:00}:{value.Seconds:00}";

    private static string GetFolderLabel(string? root, string filePath)
    {
        if (string.IsNullOrWhiteSpace(root))
            return string.Empty;

        try
        {
            var relative = Path.GetRelativePath(root, filePath);
            var directory = Path.GetDirectoryName(relative);
            return string.IsNullOrWhiteSpace(directory) || directory == "."
                ? string.Empty
                : directory.Replace('\\', '/');
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FormatCountdown(TimeSpan value)
    {
        if (value.TotalDays >= 1)
            return $"{(int)value.TotalDays} 天 {value.Hours:00}:{value.Minutes:00}:{value.Seconds:00}";
        return $"{value.Hours:00}:{value.Minutes:00}:{value.Seconds:00}";
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _timer.Stop();
        CancelPendingWork();
        if (!_suppressPersistence)
            PersistSettings();
        _player.PlaybackEnded -= OnPlaybackEnded;
        _player.PlaybackError -= OnPlaybackError;
        _player.Dispose();
    }
}
