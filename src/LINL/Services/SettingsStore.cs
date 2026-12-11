using System.Text.Json;
using System.Text.Json.Serialization;
using LINL.Models;

namespace LINL.Services;

public enum SettingsStorageMode
{
    Standard,
    Portable
}

public sealed class SettingsStore
{
    public const string PortableMarkerFileName = "portable.mode";
    private const string SettingsFileName = "settings.json";

    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private SettingsStore(string directory, string settingsPath, SettingsStorageMode mode)
    {
        SettingsDirectory = directory;
        SettingsPath = settingsPath;
        Mode = mode;
    }

    public string SettingsDirectory { get; }
    public string SettingsPath { get; }
    public SettingsStorageMode Mode { get; }
    public bool IsPortable => Mode == SettingsStorageMode.Portable;

    public static string StandardDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ListeningIsNotLinger");

    public static string PortableMarkerPath => Path.Combine(AppContext.BaseDirectory, PortableMarkerFileName);

    public static SettingsStore CreateDefault()
    {
        return File.Exists(PortableMarkerPath) ? CreatePortable() : CreateStandard();
    }

    public static SettingsStore CreateStandard() => new(
        StandardDirectory,
        Path.Combine(StandardDirectory, SettingsFileName),
        SettingsStorageMode.Standard);

    public static SettingsStore CreatePortable() => new(
        AppContext.BaseDirectory,
        Path.Combine(AppContext.BaseDirectory, SettingsFileName),
        SettingsStorageMode.Portable);

    public static string GetActiveDataDirectory()
    {
        return File.Exists(PortableMarkerPath) ? AppContext.BaseDirectory : StandardDirectory;
    }

    public static bool CanWritePortableDirectory(out string? error)
    {
        error = null;
        try
        {
            var probePath = Path.Combine(
                AppContext.BaseDirectory,
                ".linl-write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probePath, "test");
            File.Delete(probePath);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryUsePortableMode(AppSettings settings, out SettingsStore store, out string? error)
    {
        store = CreateStandard();
        if (!CanWritePortableDirectory(out error))
        {
            error = "程序目录不可写，无法使用便携模式：" + error;
            return false;
        }

        try
        {
            File.WriteAllText(PortableMarkerPath, "portable" + Environment.NewLine);
            var portableStore = CreatePortable();
            if (!portableStore.Save(settings))
            {
                error = "程序目录无法写入配置文件。";
                TryDeletePortableMarker();
                return false;
            }

            store = portableStore;
            return true;
        }
        catch (Exception ex)
        {
            error = $"无法启用便携模式：{ex.Message}";
            TryDeletePortableMarker();
            return false;
        }
    }

    public static bool TryUseStandardMode(AppSettings settings, out SettingsStore store, out string? error)
    {
        store = CreateStandard();
        error = null;

        try
        {
            if (File.Exists(PortableMarkerPath))
                File.Delete(PortableMarkerPath);

            if (!store.Save(settings))
            {
                error = "无法写入标准配置目录。";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"无法切换到标准模式：{ex.Message}";
            return false;
        }
    }

    private static void TryDeletePortableMarker()
    {
        try
        {
            if (File.Exists(PortableMarkerPath))
                File.Delete(PortableMarkerPath);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(settings, _jsonOptions);
            var temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, SettingsPath, overwrite: true);
            return true;
        }
        catch
        {
            // Settings are a convenience; never crash a lesson because a config file is locked.
            return false;
        }
    }
}
