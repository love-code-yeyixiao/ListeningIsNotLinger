using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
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
    private bool _scheduleTriggered;
    private bool _suppressReactions;
    private bool _updatingPosition;
    private bool _disposed;
    private int _playsDone;
    private bool _reminderShown;
    private bool _syncingScheduleTimeText;
    private bool _syncingScheduleDateText;
    private bool _suppressPersistence;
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

            var defaultSchedule = DateTime.Now.AddMinutes(5);
            ScheduleDate = defaultSchedule.Date;
            ScheduleTime = defaultSchedule.TimeOfDay;
            if (_settings.ScheduledAt is { } savedSchedule)
            {
                var local = savedSchedule.ToLocalTime();
                ScheduleDate = local.Date;
                ScheduleTime = local.TimeOfDay;
                if (_settings.ScheduleEnabled && savedSchedule > DateTimeOffset.Now)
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
    private string _scheduleStatus = "未设置自动播放时间";

    [ObservableProperty]
    private string _clockText = DateTime.Now.ToString("HH:mm:ss");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAfterActionArgument), nameof(AfterActionArgumentHint))]
    private int _afterActionIndex;

    [ObservableProperty]
    private string _afterActionArgument = string.Empty;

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

    public int RepeatCount => RepeatCountIndex + 1;
    public double CurrentSpeed => SpeedOptions[Math.Clamp(SpeedIndex, 0, SpeedOptions.Length - 1)];
    public int ReminderFileCount => ReminderOptions[Math.Clamp(ReminderCountIndex, 0, ReminderOptions.Length - 1)];
    public AfterPlayAction SelectedAfterAction => AfterActionOptions[Math.Clamp(AfterActionIndex, 0, AfterActionOptions.Length - 1)];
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
        _scheduleTriggered = false;
        if (!_suppressReactions)
        {
            PersistSettings();
            if (value)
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
            Status = "定时时间格式应为 HH:mm，例如 08:30。";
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

        StartTrack(SelectedTrack);
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private void Rescan()
    {
        if (string.IsNullOrWhiteSpace(ActiveFolder))
        {
            Status = "请先选择听力文件夹。";
            return;
        }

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
                Tracks.Add(new TrackItem(files[i], i + 1));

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
                .OrderBy(path => Path.GetFileName(path), new NaturalStringComparer(RecognizeVariantOrdinals))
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

        if (CurrentIndex >= 0 && CurrentIndex + 1 < Tracks.Count)
        {
            StartTrack(Tracks[CurrentIndex + 1]);
            return;
        }

        _ = FinishFolderAsync();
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

    private void ExecuteAfterAction()
    {
        if (ShutdownPending)
            return;

        try
        {
            switch (SelectedAfterAction)
            {
                case AfterPlayAction.None:
                    break;

                case AfterPlayAction.OpenFolder:
                {
                    var target = string.IsNullOrWhiteSpace(AfterActionArgument)
                        ? ActiveFolder
                        : AfterActionArgument.Trim();
                    if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
                    {
                        Status = "播放完成，但用于打开的文件夹不存在。";
                        return;
                    }

                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"")
                    {
                        UseShellExecute = true
                    });
                    Status = $"全部播放完成，已打开：{target}";
                    break;
                }

                case AfterPlayAction.RunCommand:
                {
                    if (string.IsNullOrWhiteSpace(AfterActionArgument))
                    {
                        Status = "全部播放完成，但没有填写要运行的命令。";
                        return;
                    }

                    var psi = new ProcessStartInfo("cmd.exe")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = ActiveFolder ?? Environment.CurrentDirectory
                    };
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add(AfterActionArgument);
                    Process.Start(psi);
                    Status = "全部播放完成，已运行指定命令。";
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
            Status = $"播放完成，但执行任务失败：{ex.Message}";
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
        UpdateScheduleStatus();
        TryTriggerSchedule();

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
        var at = GetScheduledAt();
        string text;
        if (at is null)
        {
            text = "未设置自动播放时间";
        }
        else if (!ScheduleEnabled)
        {
            text = at.Value <= DateTimeOffset.Now
                ? "未启用 · 时间已过"
                : $"未启用 · {at.Value:MM-dd HH:mm}";
        }
        else
        {
            var delta = at.Value - DateTimeOffset.Now;
            text = delta <= TimeSpan.Zero
                ? "正在等待定时启动…"
                : $"将在 {at.Value:MM-dd HH:mm} 自动播放 · 还有 {FormatCountdown(delta)}";
        }

        if (ScheduleStatus != text)
            ScheduleStatus = text;
    }

    private void TryTriggerSchedule()
    {
        if (!ScheduleEnabled || _scheduleTriggered || _disposed)
            return;

        var at = GetScheduledAt();
        if (at is null)
            return;

        var now = DateTimeOffset.Now;
        if (now < at)
            return;

        if (now - at > TimeSpan.FromMinutes(2))
        {
            _scheduleTriggered = true;
            ScheduleEnabled = false;
            Status = "定时启动时间已过，已取消本次定时。";
            return;
        }

        _scheduleTriggered = true;
        ScheduleEnabled = false;

        if (IsPlaying || IsPaused)
        {
            Status = "到达定时时间，但当前已经在播放，已忽略定时启动。";
            return;
        }

        if (string.IsNullOrWhiteSpace(ActiveFolder))
        {
            Status = "到达定时时间，但尚未选择听力文件夹。";
            return;
        }

        if (Tracks.Count == 0)
            RefreshTracks(silent: true);

        if (Tracks.Count == 0)
        {
            Status = "到达定时时间，但当前文件夹没有可播放的音频。";
            return;
        }

        Status = "定时启动：开始播放听力。";
        StartTrack(Tracks[0]);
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
        _scheduleTriggered = false;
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
        _settings.AfterAction = SelectedAfterAction;
        _settings.AfterActionArgument = AfterActionArgument;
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
        _store.Save(_settings);    }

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
