using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LINL.ViewModels;

namespace LINL.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private WindowState _previousWindowState = WindowState.Normal;

    public MainWindow()
        : this(new MainWindowViewModel())
    {
    }

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = _vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;

        AddHandler(KeyDownEvent, OnGlobalKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.CurrentTrack) || _vm.CurrentTrack is null)
            return;

        var index = _vm.Tracks.IndexOf(_vm.CurrentTrack);
        if (index >= 0)
            Dispatcher.UIThread.Post(() => PlaylistList.ScrollIntoView(index), DispatcherPriority.Background);
    }

    private async void ChooseFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择听力文件夹",
                AllowMultiple = false
            });

            if (folders.Count > 0)
                _vm.SetActiveFolder(folders[0].Path.LocalPath);
        }
        catch (Exception ex)
        {
            _vm.Status = $"选择文件夹失败：{ex.Message}";
        }
    }

    private async void ChooseNextFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择接续文件夹",
                AllowMultiple = false
            });

            if (folders.Count > 0)
                _vm.SetNextFolder(folders[0].Path.LocalPath);
        }
        catch (Exception ex)
        {
            _vm.Status = $"选择接续文件夹失败：{ex.Message}";
        }
    }

    private async void StorageSettings_Click(object? sender, RoutedEventArgs e)
    {
        if (_vm.IsPlaying)
            _vm.PlayPauseCommand.Execute(null);

        _vm.BeginSettingsHandoff();
        var dialog = new OnboardingWindow(_vm.SettingsStore, _vm.CurrentSettings);
        await dialog.ShowDialog(this);

        if (dialog.Result is null)
        {
            _vm.EndSettingsHandoff();
            return;
        }

        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
            {
                _vm.Status = "设置已保存，请手动重启 LINL 使其生效。";
                return;
            }

            if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                _vm.Status = "设置已保存，请手动重启 LINL 使其生效。";
                return;
            }

            Process.Start(new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            });
            Close();
        }
        catch (Exception ex)
        {
            _vm.Status = $"设置已保存，但自动重启失败，请手动重启：{ex.Message}";
        }
    }

    private void Playlist_DoubleTapped(object? sender, TappedEventArgs e)
    {
        _vm.PlaySelectedCommand.Execute(null);
    }

    private void Seek_PointerPressed(object? sender, PointerPressedEventArgs e) => _vm.BeginSeek();

    private void Seek_PointerReleased(object? sender, PointerReleasedEventArgs e) => _vm.EndSeek();

    private void Fullscreen_Click(object? sender, RoutedEventArgs e) => ToggleFullscreen();

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
            return;

        if (e.Key is Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Escape)
        {
            if (WindowState == WindowState.FullScreen)
            {
                ToggleFullscreen();
                e.Handled = true;
            }
            return;
        }

        if (e.Source is TextBox or ComboBox or DatePicker or TimePicker or Slider)
            return;

        switch (e.Key)
        {
            case Key.Space:
                if (e.Source is Button)
                    return;
                _vm.PlayPauseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Left:
                _vm.SeekRelative(-5);
                e.Handled = true;
                break;
            case Key.Right:
                _vm.SeekRelative(5);
                e.Handled = true;
                break;
            case Key.Up:
                _vm.Volume = Math.Clamp(_vm.Volume + 5, 0, 100);
                e.Handled = true;
                break;
            case Key.Down:
                _vm.Volume = Math.Clamp(_vm.Volume - 5, 0, 100);
                e.Handled = true;
                break;
            case Key.PageUp:
                _vm.PreviousCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.PageDown:
                _vm.NextCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.M:
                _vm.ToggleMuteCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void ToggleFullscreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _previousWindowState;
            _vm.IsPresentationMode = false;
        }
        else
        {
            _previousWindowState = WindowState;
            WindowState = WindowState.FullScreen;
            _vm.IsPresentationMode = true;
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null)
            return;

        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var workingArea = screen.WorkingArea;
        var marginPx = (int)Math.Round(12 * scale);

        // FrameSize is the current outer window size, not the decoration
        // thickness. Derive the native frame from the current client size.
        var currentClient = ClientSize;
        var frameSize = FrameSize ?? currentClient;
        var frameWidth = currentClient.Width > 0 ? Math.Max(0, frameSize.Width - currentClient.Width) : 16;
        var frameHeight = currentClient.Height > 0 ? Math.Max(0, frameSize.Height - currentClient.Height) : 39;

        // Width/Height are client dimensions; reserve the native frame so the
        // whole window, not just the title bar, stays inside the working area.
        var maxClientWidth = Math.Max(0, (workingArea.Width - marginPx * 2) / scale - frameWidth);
        var maxClientHeight = Math.Max(0, (workingArea.Height - marginPx * 2) / scale - frameHeight);

        if (Width > maxClientWidth)
            Width = Math.Max(MinWidth, maxClientWidth);
        if (Height > maxClientHeight)
            Height = Math.Max(MinHeight, maxClientHeight);

        // WindowStartupLocation=CenterScreen centers the original 1420x900 window.
        // On smaller displays that can place the title bar above the working area,
        // especially after the client size above is reduced. Keep the frame reachable.
        var widthPx = (int)Math.Ceiling((Width + frameWidth) * scale);
        var heightPx = (int)Math.Ceiling((Height + frameHeight) * scale);
        var minX = workingArea.X + marginPx;
        var minY = workingArea.Y + marginPx;
        var maxX = Math.Max(minX, workingArea.Right - widthPx - marginPx);
        var maxY = Math.Max(minY, workingArea.Bottom - heightPx - marginPx);
        var x = Math.Clamp(Position.X, minX, maxX);
        var y = Math.Clamp(Position.Y, minY, maxY);
        if (x != Position.X || y != Position.Y)
            Position = new PixelPoint(x, y);

        if (_vm.CurrentTrack is { } track)
        {
            var index = _vm.Tracks.IndexOf(track);
            if (index >= 0)
                Dispatcher.UIThread.Post(() => PlaylistList.ScrollIntoView(index), DispatcherPriority.Background);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Dispose();
        base.OnClosed(e);
    }
}
