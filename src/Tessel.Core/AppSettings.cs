namespace Tessel.Core;

/// <summary>
/// Toggle mode for the Compact Core Matrix on the CPU card.
/// </summary>
public enum CoreDisplayMode
{
    Physical,
    Logical
}

/// <summary>
/// Built-in visual theme presets synchronized with shared/design-tokens.json.
/// </summary>
public enum ThemePresetId
{
    ObsidianDark,
    MidnightSlate,
    DaylightLight,
    HighContrast
}

/// <summary>
/// Built-in primary accent color overrides synchronized with shared/design-tokens.json.
/// </summary>
public enum AccentPresetId
{
    Cyan,
    Indigo,
    Emerald,
    Amber,
    Rose
}

/// <summary>
/// UI typography and spacing scale presets.
/// </summary>
public enum UiScalePreset
{
    Compact,
    Standard,
    Comfortable
}

/// <summary>
/// Temperature display unit preference.
/// </summary>
public enum TemperatureUnit
{
    Celsius,
    Fahrenheit
}

/// <summary>
/// Network throughput display unit preference.
/// </summary>
public enum NetworkUnit
{
    BitsPerSecond,
    BytesPerSecond
}

/// <summary>
/// Left-rail navigation tabs inside the Settings modal.
/// </summary>
public enum SettingsTabId
{
    General,
    Appearance,
    Telemetry,
    Notifications,
    Shortcuts,
    UpdatesAbout
}

/// <summary>
/// Persisted metadata for a paired remote Tessel agent (authentication tokens are stored separately
/// in the platform OS credential store, never in settings.json).
/// </summary>
public sealed class SavedRemoteDevice
{
    public string DeviceId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = TesselWireConstants.DefaultPort;
    public string CertificateFingerprintSha256 { get; set; } = string.Empty;
    public string? OsKind { get; set; }
    public string? SshUsername { get; set; }
    public int? SshPort { get; set; }

    public SavedRemoteDevice Clone() => new()
    {
        DeviceId = DeviceId,
        DisplayName = DisplayName,
        Host = Host,
        Port = Port is >= 1 and <= 65535 ? Port : TesselWireConstants.DefaultPort,
        CertificateFingerprintSha256 = RemoteEndpointHelpers.NormalizeFingerprint(CertificateFingerprintSha256),
        OsKind = OsKind,
        SshUsername = string.IsNullOrWhiteSpace(SshUsername) ? null : SshUsername.Trim(),
        SshPort = SshPort is >= 1 and <= 65535 ? SshPort : null
    };
}

/// <summary>
/// User preferences persisted locally between launches.
/// </summary>
public sealed class AppSettings
{
    public const int FastIntervalMs = 500;
    public const int DefaultIntervalMs = 1000;
    public const int SlowIntervalMs = 2000;
    public const int DefaultHistoryWindowSeconds = 60;
    public const int DefaultNotificationCooldownSeconds = 60;
    public const int MaxRecentCommands = 10;

    public static readonly int[] SupportedHistoryWindowsSeconds = [30, 60, 120, 300];

    public static readonly DashboardTileId[] CoreNonNpuTiles =
    [
        DashboardTileId.Cpu,
        DashboardTileId.Gpu,
        DashboardTileId.Memory,
        DashboardTileId.ThermalsPower,
        DashboardTileId.Storage,
        DashboardTileId.Network
    ];

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1240;
    public double WindowHeight { get; set; } = 780;
    public bool AlwaysOnTop { get; set; }
    public int SamplingIntervalMs { get; set; } = DefaultIntervalMs;
    public CoreDisplayMode CoreDisplayMode { get; set; } = CoreDisplayMode.Physical;
    public List<SavedRemoteDevice> SavedRemoteDevices { get; set; } = new();
    public WorkspaceState? WorkspaceLayout { get; set; }

    // General lifecycle preferences
    public bool RestoreWorkspaceLayout { get; set; } = true;
    public bool LaunchOnStartup { get; set; }
    public bool MinimizeToTray { get; set; }

    // Appearance preferences
    public ThemePresetId ThemeId { get; set; } = ThemePresetId.ObsidianDark;
    public AccentPresetId AccentId { get; set; } = AccentPresetId.Cyan;
    public UiScalePreset UiScale { get; set; } = UiScalePreset.Standard;
    public bool ShowSparklineFill { get; set; } = true;
    public bool ShowHeatmapGlow { get; set; } = true;

    // Telemetry & Units preferences
    public TemperatureUnit TemperatureUnit { get; set; } = TemperatureUnit.Celsius;
    public NetworkUnit NetworkUnit { get; set; } = NetworkUnit.BitsPerSecond;
    public int HistoryWindowSeconds { get; set; } = DefaultHistoryWindowSeconds;
    public double WarmTempC { get; set; } = ThermalThresholdClassifier.WarmTempC;
    public double HotTempC { get; set; } = ThermalThresholdClassifier.HotTempC;
    public double WarmLoadPercent { get; set; } = ThermalThresholdClassifier.WarmLoadPercent;
    public double HotLoadPercent { get; set; } = ThermalThresholdClassifier.HotLoadPercent;
    public List<DashboardTileId> HiddenTiles { get; set; } = new();

    // OS-native Notification preferences
    public bool NotificationsEnabled { get; set; }
    public int NotificationCooldownSeconds { get; set; } = DefaultNotificationCooldownSeconds;
    public bool NotifyOnThermalAlert { get; set; } = true;
    public double ThermalAlertTempC { get; set; } = ThermalThresholdClassifier.HotTempC;
    public bool NotifyOnRemoteDisconnect { get; set; } = true;
    public bool NotifyOnAppUpdate { get; set; } = true;

    // Customizable Keyboard Shortcuts (CommandId -> canonical chord string, "" = unbound)
    public Dictionary<string, string> CustomShortcuts { get; set; } = new(StringComparer.Ordinal);

    // GitHub Release Update preferences
    public bool AutoCheckUpdates { get; set; } = true;
    public bool IncludePrereleases { get; set; }

    // Command Palette MRU recent commands
    public List<string> RecentCommandIds { get; set; } = new();

    /// <summary>
    /// Normalizes a persisted or requested interval to one of the supported cadences (500, 1000, 2000 ms).
    /// </summary>
    public static int NormalizeSamplingIntervalMs(int ms) => ms switch
    {
        <= 750 => FastIntervalMs,
        >= 1500 => SlowIntervalMs,
        _ => DefaultIntervalMs
    };

    /// <summary>
    /// Normalizes a requested history window duration to one of the supported values (30, 60, 120, 300s).
    /// </summary>
    public static int NormalizeHistoryWindowSeconds(int seconds) => seconds switch
    {
        <= 45 => 30,
        <= 90 => 60,
        <= 210 => 120,
        _ => 300
    };

    /// <summary>
    /// Clamps notification cooldown duration to [10, 3600] seconds.
    /// </summary>
    public static int NormalizeNotificationCooldownSeconds(int seconds)
    {
        if (seconds <= 0)
        {
            return DefaultNotificationCooldownSeconds;
        }

        return Math.Clamp(seconds, 10, 3600);
    }

    /// <summary>
    /// Clamps thermal alert threshold to [40, 115] °C.
    /// </summary>
    public static double NormalizeThermalAlertTempC(double tempC)
    {
        if (!double.IsFinite(tempC) || tempC <= 0.0)
        {
            return ThermalThresholdClassifier.HotTempC;
        }

        return Math.Clamp(Math.Round(tempC), 40.0, 115.0);
    }

    /// <summary>
    /// Normalizes a (warm, hot) threshold pair within bounds while guaranteeing warm &lt; hot.
    /// </summary>
    public static (double Warm, double Hot) NormalizeThresholdPair(
        double warm,
        double hot,
        double minVal,
        double maxVal,
        double defaultWarm,
        double defaultHot)
    {
        double w = double.IsFinite(warm) && warm > 0 ? Math.Clamp(Math.Round(warm), minVal, maxVal - 5.0) : defaultWarm;
        double h = double.IsFinite(hot) && hot > 0 ? Math.Clamp(Math.Round(hot), minVal + 5.0, maxVal) : defaultHot;
        if (h <= w)
        {
            h = Math.Min(maxVal, w + 5.0);
            if (h <= w)
            {
                w = Math.Max(minVal, h - 5.0);
            }
        }

        return (w, h);
    }

    /// <summary>
    /// Deduplicates hidden tile IDs and ensures at least one core non-NPU tile (falling back to CPU) remains visible.
    /// </summary>
    public static List<DashboardTileId> NormalizeHiddenTiles(IEnumerable<DashboardTileId>? hiddenTiles)
    {
        var set = new HashSet<DashboardTileId>();
        if (hiddenTiles is not null)
        {
            foreach (DashboardTileId tile in hiddenTiles)
            {
                if (Enum.IsDefined(tile))
                {
                    set.Add(tile);
                }
            }
        }

        // Guarantee at least one non-NPU core tile remains visible even when NPU is absent
        bool anyCoreVisible = false;
        foreach (DashboardTileId coreTile in CoreNonNpuTiles)
        {
            if (!set.Contains(coreTile))
            {
                anyCoreVisible = true;
                break;
            }
        }

        if (!anyCoreVisible)
        {
            set.Remove(DashboardTileId.Cpu);
        }

        var result = new List<DashboardTileId>(set.Count);
        foreach (DashboardTileId tile in Enum.GetValues<DashboardTileId>())
        {
            if (set.Contains(tile))
            {
                result.Add(tile);
            }
        }

        return result;
    }

    /// <summary>
    /// Sanitizes persisted custom shortcut overrides (validates command IDs and canonical chord syntax).
    /// </summary>
    public static Dictionary<string, string> NormalizeCustomShortcuts(IDictionary<string, string>? shortcuts)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (shortcuts is null)
        {
            return result;
        }

        foreach ((string rawId, string rawChord) in shortcuts)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            string id = rawId.Trim();
            if (!CommandPaletteEngine.IsKnownCommand(id))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawChord))
            {
                result[id] = string.Empty;
                continue;
            }

            if (ShortcutChord.TryParse(rawChord, out ShortcutChord parsed))
            {
                result[id] = parsed.ToCanonicalString();
            }
        }

        return result;
    }

    /// <summary>
    /// Deduplicates and caps Command Palette MRU command IDs to valid known commands.
    /// </summary>
    public static List<string> NormalizeRecentCommandIds(IEnumerable<string>? recentIds)
    {
        var result = new List<string>();
        if (recentIds is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? raw in recentIds)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string id = raw.Trim();
            if (CommandPaletteEngine.IsKnownCommand(id) && seen.Add(id))
            {
                result.Add(id);
                if (result.Count >= MaxRecentCommands)
                {
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the ordered list of visible dashboard tiles given current NPU availability and hidden preferences.
    /// </summary>
    public List<DashboardTileId> ResolveVisibleTiles(bool includeNpu)
    {
        var hidden = new HashSet<DashboardTileId>(NormalizeHiddenTiles(HiddenTiles));
        var visible = new List<DashboardTileId>(7);

        foreach (DashboardTileId tile in CoreNonNpuTiles)
        {
            if (!hidden.Contains(tile))
            {
                visible.Add(tile);
            }
        }

        if (includeNpu && !hidden.Contains(DashboardTileId.Npu))
        {
            visible.Add(DashboardTileId.Npu);
        }

        if (visible.Count == 0)
        {
            visible.Add(DashboardTileId.Cpu);
        }

        return visible;
    }

    /// <summary>
    /// Sanitizes saved remote device entries (deduplicating by DeviceId and validating port/fingerprint).
    /// </summary>
    public static List<SavedRemoteDevice> NormalizeSavedRemoteDevices(IEnumerable<SavedRemoteDevice>? devices)
    {
        var result = new List<SavedRemoteDevice>();
        if (devices is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (SavedRemoteDevice d in devices)
        {
            if (d is null || string.IsNullOrWhiteSpace(d.DeviceId) || string.IsNullOrWhiteSpace(d.Host))
            {
                continue;
            }

            string id = d.DeviceId.Trim();
            if (string.Equals(id, PaneWorkspaceEngine.LocalDeviceId, StringComparison.Ordinal) || !seen.Add(id))
            {
                continue;
            }

            SavedRemoteDevice clone = d.Clone();
            clone.DeviceId = id;
            clone.Host = d.Host.Trim();
            clone.DisplayName = string.IsNullOrWhiteSpace(d.DisplayName) ? clone.Host : d.DisplayName.Trim();
            result.Add(clone);
        }

        return result;
    }
}

/// <summary>
/// Immutable rectangular bounds for clamping persisted window positions safely to visible displays.
/// </summary>
public readonly record struct WindowBounds(double Left, double Top, double Width, double Height);

/// <summary>
/// Ensures restored window bounds stay within minimum dimensions and visible screen area.
/// </summary>
public static class WindowBoundsClamper
{
    public const double MinWidth = 240.0;
    public const double MinHeight = 320.0;
    private const double MinVisibleEdge = 80.0;

    /// <summary>
    /// Clamps saved window coordinates against virtual screen bounds so the window never opens off-screen.
    /// </summary>
    public static WindowBounds Clamp(
        double? savedLeft,
        double? savedTop,
        double savedWidth,
        double savedHeight,
        double virtualLeft,
        double virtualTop,
        double virtualWidth,
        double virtualHeight)
    {
        double safeVirtualLeft = double.IsFinite(virtualLeft) ? virtualLeft : 0.0;
        double safeVirtualTop = double.IsFinite(virtualTop) ? virtualTop : 0.0;
        double safeVirtualWidth = double.IsFinite(virtualWidth) ? Math.Max(MinWidth, virtualWidth) : 1240.0;
        double safeVirtualHeight = double.IsFinite(virtualHeight) ? Math.Max(MinHeight, virtualHeight) : 780.0;

        double width = double.IsFinite(savedWidth)
            ? Math.Clamp(savedWidth, MinWidth, safeVirtualWidth)
            : Math.Min(1240.0, safeVirtualWidth);

        double height = double.IsFinite(savedHeight)
            ? Math.Clamp(savedHeight, MinHeight, safeVirtualHeight)
            : Math.Min(780.0, safeVirtualHeight);

        // Center within virtual screen when no prior position exists
        double left = savedLeft is double l && double.IsFinite(l)
            ? l
            : safeVirtualLeft + (safeVirtualWidth - width) / 2.0;

        double top = savedTop is double t && double.IsFinite(t)
            ? t
            : safeVirtualTop + (safeVirtualHeight - height) / 2.0;

        // Keep at least MinVisibleEdge pixels inside the virtual screen and top bar reachable
        double maxLeft = safeVirtualLeft + safeVirtualWidth - Math.Min(MinVisibleEdge, width);
        double minLeft = safeVirtualLeft - width + Math.Min(MinVisibleEdge, width);
        double maxTop = safeVirtualTop + safeVirtualHeight - Math.Min(MinVisibleEdge, height);

        left = Math.Clamp(left, minLeft, maxLeft);
        top = Math.Clamp(top, safeVirtualTop, Math.Max(safeVirtualTop, maxTop));

        return new WindowBounds(left, top, width, height);
    }
}
