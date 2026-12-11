using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LINL.Models;
using LINL.Services;

namespace LINL.Views;

public partial class OnboardingWindow : Window
{
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private string? _folder;
    private int _step;

    public OnboardingWindow()
        : this(SettingsStore.CreateDefault(), new AppSettings())
    {
    }

    public OnboardingWindow(SettingsStore store, AppSettings settings)
    {
        InitializeComponent();

        _store = store;
        _settings = settings;
        _folder = settings.FolderPath;

        StandardPathText.Text = Path.Combine(SettingsStore.StandardDirectory, "settings.json");
        PortablePathText.Text = Path.Combine(AppContext.BaseDirectory, "settings.json");
        RepeatComboBox.SelectedIndex = Math.Clamp(settings.RepeatCount, 1, 3) - 1;
        RecognizeCheckBox.IsChecked = settings.RecognizeVariantOrdinals;

        if (!SettingsStore.CanWritePortableDirectory(out var writeError))
        {
            PortableRadio.IsEnabled = false;
            StandardRadio.IsChecked = true;
            StorageWarningText.Text = "程序目录不可写，便携模式不可用：" + writeError;
            StorageWarningText.IsVisible = true;
        }
        else
        {
            PortableRadio.IsChecked = store.IsPortable;
            StandardRadio.IsChecked = !store.IsPortable;
        }

        UpdateFolderText();
        ShowStep(0);
    }

    public event EventHandler<OnboardingCompletedEventArgs>? Completed;

    public OnboardingCompletedEventArgs? Result { get; private set; }

    private void ShowStep(int step)
    {
        _step = Math.Clamp(step, 0, 2);
        WelcomePanel.IsVisible = _step == 0;
        StoragePanel.IsVisible = _step == 1;
        QuickPanel.IsVisible = _step == 2;

        StepBadge.Text = $"{_step + 1} / 3";
        BackButton.IsVisible = _step > 0;
        NextButton.Content = _step switch
        {
            0 => "开始设置",
            1 => "下一步",
            _ => "进入 LINL"
        };
        SkipButton.Content = "跳过引导";
    }

    private void Next_Click(object? sender, RoutedEventArgs e)
    {
        if (_step < 2)
        {
            ShowStep(_step + 1);
            return;
        }

        Finish();
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (_step > 0)
            ShowStep(_step - 1);
    }

    private void Skip_Click(object? sender, RoutedEventArgs e)
    {
        _settings.OnboardingCompleted = true;
        _store.Save(_settings);
        Complete(_store, _settings);
    }

    private async void ChooseFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择默认听力文件夹",
                AllowMultiple = false
            });

            if (folders.Count > 0)
            {
                _folder = folders[0].Path.LocalPath;
                UpdateFolderText();
            }
        }
        catch (Exception ex)
        {
            StorageWarningText.Text = $"选择文件夹失败：{ex.Message}";
            StorageWarningText.IsVisible = true;
        }
    }

    private void UpdateFolderText()
    {
        FolderPathText.Text = string.IsNullOrWhiteSpace(_folder)
            ? "暂不选择，稍后设置"
            : _folder;
    }

    private void Finish()
    {
        var usePortable = PortableRadio.IsChecked == true;

        if (_folder is not null)
            _settings.FolderPath = _folder;
        _settings.RepeatCount = Math.Clamp(RepeatComboBox.SelectedIndex + 1, 1, 3);
        _settings.RecognizeVariantOrdinals = RecognizeCheckBox.IsChecked == true;
        _settings.OnboardingCompleted = true;

        SettingsStore selectedStore;
        string? error;
        var success = usePortable
            ? SettingsStore.TryUsePortableMode(_settings, out selectedStore, out error)
            : SettingsStore.TryUseStandardMode(_settings, out selectedStore, out error);

        if (!success)
        {
            ShowStep(1);
            StorageWarningText.Text = error ?? "无法保存配置文件。";
            StorageWarningText.IsVisible = true;
            return;
        }

        Complete(selectedStore, _settings);
    }

    private void Complete(SettingsStore store, AppSettings settings)
    {
        Result = new OnboardingCompletedEventArgs(store, settings);
        Completed?.Invoke(this, Result);
        Close();
    }
}

public sealed class OnboardingCompletedEventArgs(SettingsStore store, AppSettings settings) : EventArgs
{
    public SettingsStore Store { get; } = store;
    public AppSettings Settings { get; } = settings;
}
