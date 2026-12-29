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
public sealed class SettingsStore : ISettingsStore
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
                : null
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
                : null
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
