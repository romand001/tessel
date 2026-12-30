using System.Text.Json;
using System.Text.Json.Serialization;
using Tessel.Core;

namespace Tessel.Linux.App.Services;

/// <summary>
/// Persists and loads <see cref="AppSettings"/> atomically as JSON under
/// <c>$XDG_CONFIG_HOME/tessel/settings.json</c> (defaulting to <c>~/.config/tessel/settings.json</c>),
/// clamping saved geometry cleanly against display bounds.
/// </summary>
public sealed class LinuxSettingsStore : IFileBackedSettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly Func<(double Left, double Top, double Width, double Height)>? _virtualBoundsProvider;

    public LinuxSettingsStore()
        : this(GetDefaultSettingsPath(), virtualBoundsProvider: null)
    {
    }

    public LinuxSettingsStore(
        string settingsFilePath,
        Func<(double Left, double Top, double Width, double Height)>? virtualBoundsProvider = null)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
        {
            throw new ArgumentException("Settings file path cannot be empty.", nameof(settingsFilePath));
        }

        _filePath = Path.GetFullPath(settingsFilePath);
        _virtualBoundsProvider = virtualBoundsProvider;
    }

    public string FilePath => _filePath;

    public AppSettings Load()
    {
        lock (_sync)
        {
            if (!File.Exists(_filePath))
            {
                return new AppSettings();
            }

            return TryReadAndNormalize(_filePath) ?? new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppSettings normalized = NormalizeForSave(settings);

        lock (_sync)
        {
            WriteAtomic(_filePath, normalized);
        }
    }

    /// <summary>
    /// Resolves the canonical XDG configuration path (<c>$XDG_CONFIG_HOME/tessel/settings.json</c>
    /// or <c>~/.config/tessel/settings.json</c>).
    /// </summary>
    public static string GetDefaultSettingsPath()
    {
        string? xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfig))
        {
            return Path.Combine(xdgConfig.Trim(), "tessel", "settings.json");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            return Path.Combine(home, ".config", "tessel", "settings.json");
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(string.IsNullOrWhiteSpace(appData) ? AppContext.BaseDirectory : appData, "tessel", "settings.json");
    }

    private AppSettings? TryReadAndNormalize(string path)
    {
        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return null;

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
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private AppSettings NormalizeAndClamp(AppSettings loaded)
    {
        AppSettings normalized = NormalizeCoreFields(loaded);

        if (_virtualBoundsProvider is not null)
        {
            (double vLeft, double vTop, double vWidth, double vHeight) = _virtualBoundsProvider();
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

            normalized.WindowLeft = hasSavedPosition ? clamped.Left : null;
            normalized.WindowTop = hasSavedPosition ? clamped.Top : null;
            normalized.WindowWidth = clamped.Width;
            normalized.WindowHeight = clamped.Height;
        }
        else
        {
            // Preserve multi-monitor / 1440p / 4K coordinates until MainWindow clamps against live Screens.All
            normalized.WindowLeft = loaded.WindowLeft is double l && double.IsFinite(l) ? l : null;
            normalized.WindowTop = loaded.WindowTop is double t && double.IsFinite(t) ? t : null;
            normalized.WindowWidth = double.IsFinite(loaded.WindowWidth)
                ? Math.Max(WindowBoundsClamper.MinWidth, loaded.WindowWidth)
                : 1240.0;
            normalized.WindowHeight = double.IsFinite(loaded.WindowHeight)
                ? Math.Max(WindowBoundsClamper.MinHeight, loaded.WindowHeight)
                : 780.0;
        }

        return normalized;
    }

    private static AppSettings NormalizeForSave(AppSettings source)
    {
        AppSettings normalized = NormalizeCoreFields(source);
        normalized.WindowLeft = source.WindowLeft is double l && double.IsFinite(l) ? l : null;
        normalized.WindowTop = source.WindowTop is double t && double.IsFinite(t) ? t : null;
        normalized.WindowWidth = double.IsFinite(source.WindowWidth)
            ? Math.Max(WindowBoundsClamper.MinWidth, source.WindowWidth)
            : 1240.0;
        normalized.WindowHeight = double.IsFinite(source.WindowHeight)
            ? Math.Max(WindowBoundsClamper.MinHeight, source.WindowHeight)
            : 780.0;
        return normalized;
    }

    private static AppSettings NormalizeCoreFields(AppSettings source)
    {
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
            AlwaysOnTop = source.AlwaysOnTop,
            SamplingIntervalMs = AppSettings.NormalizeSamplingIntervalMs(source.SamplingIntervalMs),
            CoreDisplayMode = Enum.IsDefined(source.CoreDisplayMode) ? source.CoreDisplayMode : CoreDisplayMode.Physical,
            SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(source.SavedRemoteDevices),
            WorkspaceLayout = source.WorkspaceLayout is not null ? PaneWorkspaceEngine.Normalize(source.WorkspaceLayout) : null,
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
}
