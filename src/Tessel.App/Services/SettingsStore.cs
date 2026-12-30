using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Persists and loads <see cref="AppSettings"/> atomically as JSON under
/// <c>%LocalAppData%\Tessel\settings.json</c>, with a one-time non-destructive fallback read from
/// <c>%LocalAppData%\TaskMan\settings.json</c> (or custom paths for deterministic testing).
/// </summary>
public sealed class SettingsStore : IFileBackedSettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly string? _legacyFallbackFilePath;

    public SettingsStore()
        : this(GetDefaultSettingsPath(), GetDefaultLegacySettingsPath())
    {
    }

    public SettingsStore(string settingsFilePath)
        : this(settingsFilePath, legacyFallbackFilePath: null)
    {
    }

    public SettingsStore(string settingsFilePath, string? legacyFallbackFilePath)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
        {
            throw new ArgumentException("Settings file path cannot be empty.", nameof(settingsFilePath));
        }

        _filePath = Path.GetFullPath(settingsFilePath);
        _legacyFallbackFilePath = string.IsNullOrWhiteSpace(legacyFallbackFilePath)
            ? null
            : Path.GetFullPath(legacyFallbackFilePath);
    }

    /// <summary>
    /// Full path to the persisted settings JSON file.
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Optional legacy TaskMan settings file path used only when the primary file does not exist yet.
    /// </summary>
    public string? LegacyFallbackFilePath => _legacyFallbackFilePath;

    /// <summary>
    /// Loads settings from disk, performing a one-time non-destructive migration from the legacy path
    /// when the primary file is absent, and returning normalized defaults on missing or corrupt JSON.
    /// </summary>
    public AppSettings Load()
    {
        lock (_sync)
        {
            if (File.Exists(_filePath))
            {
                return TryReadAndNormalize(_filePath) ?? new AppSettings();
            }

            if (_legacyFallbackFilePath is not null && File.Exists(_legacyFallbackFilePath))
            {
                AppSettings? migrated = TryReadAndNormalize(_legacyFallbackFilePath);
                if (migrated is null)
                {
                    return new AppSettings();
                }

                // Best-effort one-time write-through; never delete or modify the legacy file.
                try
                {
                    WriteAtomic(_filePath, NormalizeForSave(migrated));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // Ignore write errors on read-only paths so the loaded settings still return cleanly.
                }

                return migrated;
            }

            return new AppSettings();
        }
    }

    /// <summary>
    /// Atomically persists <paramref name="settings"/> to disk via a temporary file and overwrite move.
    /// </summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings toPersist = NormalizeForSave(settings);

        lock (_sync)
        {
            WriteAtomic(_filePath, toPersist);
        }
    }

    private static AppSettings? TryReadAndNormalize(string path)
    {
        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            return loaded is null ? null : NormalizeAndClamp(loaded);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static void WriteAtomic(string destinationPath, AppSettings settingsToPersist)
    {
        string json = JsonSerializer.Serialize(settingsToPersist, SerializerOptions);
        string? directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Ignore cleanup failure for leftover temp file
                }
            }
        }
    }

    private static string GetDefaultSettingsPath()
    {
        return Path.Combine(GetLocalAppDataRoot(), "Tessel", "settings.json");
    }

    private static string GetDefaultLegacySettingsPath()
    {
        return Path.Combine(GetLocalAppDataRoot(), "TaskMan", "settings.json");
    }

    private static string GetLocalAppDataRoot()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = AppContext.BaseDirectory;
        }

        return localAppData;
    }

    private static AppSettings NormalizeAndClamp(AppSettings loaded)
    {
        (double vLeft, double vTop, double vWidth, double vHeight) = GetVirtualScreenBounds();

        bool hasSavedPosition = loaded.WindowLeft.HasValue || loaded.WindowTop.HasValue;
        WindowBounds clamped = WindowBoundsClamper.Clamp(
            loaded.WindowLeft,
            loaded.WindowTop,
            loaded.WindowWidth,
            loaded.WindowHeight,
            vLeft,
            vTop,
            vWidth,
            vHeight);

        CoreDisplayMode mode = Enum.IsDefined(loaded.CoreDisplayMode)
            ? loaded.CoreDisplayMode
            : CoreDisplayMode.Physical;

        (double warmTemp, double hotTemp) = AppSettings.NormalizeThresholdPair(
            loaded.WarmTempC,
            loaded.HotTempC,
            minVal: 30.0,
            maxVal: 115.0,
            defaultWarm: ThermalThresholdClassifier.WarmTempC,
            defaultHot: ThermalThresholdClassifier.HotTempC);

        (double warmLoad, double hotLoad) = AppSettings.NormalizeThresholdPair(
            loaded.WarmLoadPercent,
            loaded.HotLoadPercent,
            minVal: 10.0,
            maxVal: 100.0,
            defaultWarm: ThermalThresholdClassifier.WarmLoadPercent,
            defaultHot: ThermalThresholdClassifier.HotLoadPercent);

        return new AppSettings
        {
            WindowLeft = hasSavedPosition ? clamped.Left : null,
            WindowTop = hasSavedPosition ? clamped.Top : null,
            WindowWidth = clamped.Width,
            WindowHeight = clamped.Height,
            AlwaysOnTop = loaded.AlwaysOnTop,
            SamplingIntervalMs = AppSettings.NormalizeSamplingIntervalMs(loaded.SamplingIntervalMs),
            CoreDisplayMode = mode,
            SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(loaded.SavedRemoteDevices),
            WorkspaceLayout = loaded.WorkspaceLayout is not null
                ? PaneWorkspaceEngine.Normalize(loaded.WorkspaceLayout)
                : null,
            RestoreWorkspaceLayout = loaded.RestoreWorkspaceLayout,
            LaunchOnStartup = loaded.LaunchOnStartup,
            MinimizeToTray = loaded.MinimizeToTray,
            ThemeId = Enum.IsDefined(loaded.ThemeId) ? loaded.ThemeId : ThemePresetId.ObsidianDark,
            AccentId = Enum.IsDefined(loaded.AccentId) ? loaded.AccentId : AccentPresetId.Cyan,
            UiScale = Enum.IsDefined(loaded.UiScale) ? loaded.UiScale : UiScalePreset.Standard,
            ShowSparklineFill = loaded.ShowSparklineFill,
            ShowHeatmapGlow = loaded.ShowHeatmapGlow,
            TemperatureUnit = Enum.IsDefined(loaded.TemperatureUnit) ? loaded.TemperatureUnit : TemperatureUnit.Celsius,
            NetworkUnit = Enum.IsDefined(loaded.NetworkUnit) ? loaded.NetworkUnit : NetworkUnit.BitsPerSecond,
            HistoryWindowSeconds = AppSettings.NormalizeHistoryWindowSeconds(loaded.HistoryWindowSeconds),
            WarmTempC = warmTemp,
            HotTempC = hotTemp,
            WarmLoadPercent = warmLoad,
            HotLoadPercent = hotLoad,
            HiddenTiles = AppSettings.NormalizeHiddenTiles(loaded.HiddenTiles),
            NotificationsEnabled = loaded.NotificationsEnabled,
            NotificationCooldownSeconds = AppSettings.NormalizeNotificationCooldownSeconds(loaded.NotificationCooldownSeconds),
            NotifyOnThermalAlert = loaded.NotifyOnThermalAlert,
            ThermalAlertTempC = AppSettings.NormalizeThermalAlertTempC(loaded.ThermalAlertTempC),
            NotifyOnRemoteDisconnect = loaded.NotifyOnRemoteDisconnect,
            NotifyOnAppUpdate = loaded.NotifyOnAppUpdate,
            CustomShortcuts = AppSettings.NormalizeCustomShortcuts(loaded.CustomShortcuts),
            AutoCheckUpdates = loaded.AutoCheckUpdates,
            IncludePrereleases = loaded.IncludePrereleases,
            RecentCommandIds = AppSettings.NormalizeRecentCommandIds(loaded.RecentCommandIds)
        };
    }

    private static AppSettings NormalizeForSave(AppSettings source)
    {
        CoreDisplayMode mode = Enum.IsDefined(source.CoreDisplayMode)
            ? source.CoreDisplayMode
            : CoreDisplayMode.Physical;

        double safeWidth = double.IsFinite(source.WindowWidth)
            ? Math.Max(WindowBoundsClamper.MinWidth, source.WindowWidth)
            : 1240.0;

        double safeHeight = double.IsFinite(source.WindowHeight)
            ? Math.Max(WindowBoundsClamper.MinHeight, source.WindowHeight)
            : 780.0;

        double? safeLeft = source.WindowLeft is double l && double.IsFinite(l) ? l : null;
        double? safeTop = source.WindowTop is double t && double.IsFinite(t) ? t : null;

        (double warmTemp, double hotTemp) = AppSettings.NormalizeThresholdPair(
            source.WarmTempC,
            source.HotTempC,
            minVal: 30.0,
            maxVal: 115.0,
            defaultWarm: ThermalThresholdClassifier.WarmTempC,
            defaultHot: ThermalThresholdClassifier.HotTempC);

        (double warmLoad, double hotLoad) = AppSettings.NormalizeThresholdPair(
            source.WarmLoadPercent,
            source.HotLoadPercent,
            minVal: 10.0,
            maxVal: 100.0,
            defaultWarm: ThermalThresholdClassifier.WarmLoadPercent,
            defaultHot: ThermalThresholdClassifier.HotLoadPercent);

        return new AppSettings
        {
            WindowLeft = safeLeft,
            WindowTop = safeTop,
            WindowWidth = safeWidth,
            WindowHeight = safeHeight,
            AlwaysOnTop = source.AlwaysOnTop,
            SamplingIntervalMs = AppSettings.NormalizeSamplingIntervalMs(source.SamplingIntervalMs),
            CoreDisplayMode = mode,
            SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(source.SavedRemoteDevices),
            WorkspaceLayout = source.WorkspaceLayout is not null
                ? PaneWorkspaceEngine.Normalize(source.WorkspaceLayout)
                : null,
            RestoreWorkspaceLayout = source.RestoreWorkspaceLayout,
            LaunchOnStartup = source.LaunchOnStartup,
            MinimizeToTray = source.MinimizeToTray,
            ThemeId = Enum.IsDefined(source.ThemeId) ? source.ThemeId : ThemePresetId.ObsidianDark,
            AccentId = Enum.IsDefined(source.AccentId) ? source.AccentId : AccentPresetId.Cyan,
            UiScale = Enum.IsDefined(source.UiScale) ? source.UiScale : UiScalePreset.Standard,
            ShowSparklineFill = source.ShowSparklineFill,
            ShowHeatmapGlow = source.ShowHeatmapGlow,
            TemperatureUnit = Enum.IsDefined(source.TemperatureUnit) ? source.TemperatureUnit : TemperatureUnit.Celsius,
            NetworkUnit = Enum.IsDefined(source.NetworkUnit) ? source.NetworkUnit : NetworkUnit.BitsPerSecond,
            HistoryWindowSeconds = AppSettings.NormalizeHistoryWindowSeconds(source.HistoryWindowSeconds),
            WarmTempC = warmTemp,
            HotTempC = hotTemp,
            WarmLoadPercent = warmLoad,
            HotLoadPercent = hotLoad,
            HiddenTiles = AppSettings.NormalizeHiddenTiles(source.HiddenTiles),
            NotificationsEnabled = source.NotificationsEnabled,
            NotificationCooldownSeconds = AppSettings.NormalizeNotificationCooldownSeconds(source.NotificationCooldownSeconds),
            NotifyOnThermalAlert = source.NotifyOnThermalAlert,
            ThermalAlertTempC = AppSettings.NormalizeThermalAlertTempC(source.ThermalAlertTempC),
            NotifyOnRemoteDisconnect = source.NotifyOnRemoteDisconnect,
            NotifyOnAppUpdate = source.NotifyOnAppUpdate,
            CustomShortcuts = AppSettings.NormalizeCustomShortcuts(source.CustomShortcuts),
            AutoCheckUpdates = source.AutoCheckUpdates,
            IncludePrereleases = source.IncludePrereleases,
            RecentCommandIds = AppSettings.NormalizeRecentCommandIds(source.RecentCommandIds)
        };
    }

    private static (double Left, double Top, double Width, double Height) GetVirtualScreenBounds()
    {
        try
        {
            double width = SystemParameters.VirtualScreenWidth;
            double height = SystemParameters.VirtualScreenHeight;
            if (double.IsFinite(width) && width >= WindowBoundsClamper.MinWidth &&
                double.IsFinite(height) && height >= WindowBoundsClamper.MinHeight)
            {
                return (
                    SystemParameters.VirtualScreenLeft,
                    SystemParameters.VirtualScreenTop,
                    width,
                    height);
            }
        }
        catch
        {
            // Fall back to standard screen bounds if SystemParameters is unavailable
        }

        return (0.0, 0.0, 1920.0, 1080.0);
    }
}
