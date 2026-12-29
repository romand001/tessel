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

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1240;
    public double WindowHeight { get; set; } = 780;
    public bool AlwaysOnTop { get; set; }
    public int SamplingIntervalMs { get; set; } = DefaultIntervalMs;
    public CoreDisplayMode CoreDisplayMode { get; set; } = CoreDisplayMode.Physical;
    public List<SavedRemoteDevice> SavedRemoteDevices { get; set; } = new();
    public WorkspaceState? WorkspaceLayout { get; set; }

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
