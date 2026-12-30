namespace Tessel.Core;

/// <summary>
/// Pure, deterministic evaluator for Tessel's OS-native notifications (Thermal, Remote Disconnect, App Update)
/// with per-rule cooldown suppression.
/// </summary>
public sealed class NotificationEvaluator
{
    private readonly Dictionary<string, DateTimeOffset> _lastFiredUtc = new(StringComparer.Ordinal);
    private string? _lastNotifiedUpdateVersion;

    /// <summary>
    /// Evaluates whether a thermal alert should fire for the given device and peak temperature.
    /// </summary>
    public AppNotification? EvaluateThermal(
        AppSettings settings,
        string deviceId,
        string deviceDisplayName,
        double? peakTempC,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.NotificationsEnabled || !settings.NotifyOnThermalAlert)
        {
            return null;
        }

        if (peakTempC is null || !double.IsFinite(peakTempC.Value))
        {
            return null;
        }

        double thresholdC = AppSettings.NormalizeThermalAlertTempC(settings.ThermalAlertTempC);
        if (peakTempC.Value < thresholdC)
        {
            return null;
        }

        string key = $"thermal:{deviceId}";
        if (!CanFire(key, settings.NotificationCooldownSeconds, nowUtc))
        {
            return null;
        }

        _lastFiredUtc[key] = nowUtc;
        string tempText = TelemetryFormatter.Temperature(peakTempC, settings.TemperatureUnit);
        string thresholdText = TelemetryFormatter.Temperature(thresholdC, settings.TemperatureUnit);
        return new AppNotification(
            NotificationCategory.Thermal,
            $"Thermal Alert — {deviceDisplayName}",
            $"Temperature reached {tempText} (threshold {thresholdText}).",
            key);
    }

    /// <summary>
    /// Evaluates whether a remote disconnect alert should fire on a state transition from Connected.
    /// </summary>
    public AppNotification? EvaluateRemoteDisconnect(
        AppSettings settings,
        string deviceId,
        string deviceDisplayName,
        RemoteConnectionState previousState,
        RemoteConnectionState newState,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.NotificationsEnabled || !settings.NotifyOnRemoteDisconnect)
        {
            return null;
        }

        if (previousState != RemoteConnectionState.Connected)
        {
            return null;
        }

        if (newState is RemoteConnectionState.Connected or RemoteConnectionState.Connecting)
        {
            return null;
        }

        string key = $"disconnect:{deviceId}";
        if (!CanFire(key, settings.NotificationCooldownSeconds, nowUtc))
        {
            return null;
        }

        _lastFiredUtc[key] = nowUtc;
        string detail = newState switch
        {
            RemoteConnectionState.Reconnecting => "Connection lost; attempting to reconnect.",
            RemoteConnectionState.AuthFailed => "Authentication failed — re-pair required.",
            RemoteConnectionState.CertificateMismatch => "TLS certificate fingerprint mismatch — re-pair required.",
            _ => "Remote agent disconnected."
        };

        return new AppNotification(
            NotificationCategory.RemoteDisconnect,
            $"Remote Device Offline — {deviceDisplayName}",
            detail,
            key);
    }

    /// <summary>
    /// Evaluates whether an app-update notification should fire for a newly discovered release version.
    /// </summary>
    public AppNotification? EvaluateAppUpdate(
        AppSettings settings,
        ReleaseUpdateInfo updateInfo,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(updateInfo);

        if (!settings.NotificationsEnabled || !settings.NotifyOnAppUpdate || !updateInfo.IsUpdateAvailable)
        {
            return null;
        }

        if (string.Equals(_lastNotifiedUpdateVersion, updateInfo.LatestVersion, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string key = $"update:{updateInfo.LatestVersion}";
        if (!CanFire(key, settings.NotificationCooldownSeconds, nowUtc))
        {
            return null;
        }

        _lastFiredUtc[key] = nowUtc;
        _lastNotifiedUpdateVersion = updateInfo.LatestVersion;
        return new AppNotification(
            NotificationCategory.AppUpdate,
            $"Tessel {updateInfo.TagName} Available",
            $"A new version of Tessel ({updateInfo.LatestVersion}) is ready in Settings → Updates & About.",
            key);
    }

    /// <summary>
    /// Clears cooldown and deduplication history.
    /// </summary>
    public void Reset()
    {
        _lastFiredUtc.Clear();
        _lastNotifiedUpdateVersion = null;
    }

    private bool CanFire(string key, int cooldownSeconds, DateTimeOffset nowUtc)
    {
        int safeCooldown = AppSettings.NormalizeNotificationCooldownSeconds(cooldownSeconds);
        if (!_lastFiredUtc.TryGetValue(key, out DateTimeOffset last))
        {
            return true;
        }

        return (nowUtc - last).TotalSeconds >= safeCooldown;
    }
}
