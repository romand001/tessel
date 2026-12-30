import Foundation

/// Pure, deterministic evaluator for Tessel's OS-native notifications (Thermal, Remote Disconnect, App Update)
/// with per-rule cooldown suppression.
public final class NotificationEvaluator {
    private var lastFiredByKey: [String: Date] = [:]
    private var lastNotifiedUpdateVersion: String?

    public init() {}

    public func evaluateThermal(
        settings: AppSettings,
        deviceId: String,
        deviceDisplayName: String,
        peakTempC: Double?,
        now: Date = Date()
    ) -> AppNotification? {
        guard settings.notificationsEnabled, settings.notifyOnThermalAlert else { return nil }
        guard let temp = peakTempC, temp.isFinite else { return nil }

        let thresholdC = AppSettings.normalizeThermalAlertTempC(settings.thermalAlertTempC)
        guard temp >= thresholdC else { return nil }

        let key = "thermal:\(deviceId)"
        guard canFire(key: key, cooldownSeconds: settings.notificationCooldownSeconds, now: now) else { return nil }

        lastFiredByKey[key] = now
        let tempText = TelemetryFormatter.temperature(temp, unit: settings.temperatureUnit)
        let thresholdText = TelemetryFormatter.temperature(thresholdC, unit: settings.temperatureUnit)
        return AppNotification(
            category: .thermal,
            title: "Thermal Alert — \(deviceDisplayName)",
            body: "Temperature reached \(tempText) (threshold \(thresholdText)).",
            targetKey: key
        )
    }

    public func evaluateRemoteDisconnect(
        settings: AppSettings,
        deviceId: String,
        deviceDisplayName: String,
        previousState: RemoteConnectionState,
        newState: RemoteConnectionState,
        now: Date = Date()
    ) -> AppNotification? {
        guard settings.notificationsEnabled, settings.notifyOnRemoteDisconnect else { return nil }
        guard previousState == .connected else { return nil }
        guard newState != .connected && newState != .connecting else { return nil }

        let key = "disconnect:\(deviceId)"
        guard canFire(key: key, cooldownSeconds: settings.notificationCooldownSeconds, now: now) else { return nil }

        lastFiredByKey[key] = now
        let detail: String
        switch newState {
        case .reconnecting: detail = "Connection lost; attempting to reconnect."
        case .authFailed: detail = "Authentication failed — re-pair required."
        case .certificateMismatch: detail = "TLS certificate fingerprint mismatch — re-pair required."
        default: detail = "Remote agent disconnected."
        }

        return AppNotification(
            category: .remoteDisconnect,
            title: "Remote Device Offline — \(deviceDisplayName)",
            body: detail,
            targetKey: key
        )
    }

    public func evaluateAppUpdate(
        settings: AppSettings,
        updateInfo: ReleaseUpdateInfo,
        now: Date = Date()
    ) -> AppNotification? {
        guard settings.notificationsEnabled, settings.notifyOnAppUpdate, updateInfo.isUpdateAvailable else { return nil }
        if lastNotifiedUpdateVersion?.lowercased() == updateInfo.latestVersion.lowercased() {
            return nil
        }

        let key = "update:\(updateInfo.latestVersion)"
        guard canFire(key: key, cooldownSeconds: settings.notificationCooldownSeconds, now: now) else { return nil }

        lastFiredByKey[key] = now
        lastNotifiedUpdateVersion = updateInfo.latestVersion
        return AppNotification(
            category: .appUpdate,
            title: "Tessel \(updateInfo.tagName) Available",
            body: "A new version of Tessel (\(updateInfo.latestVersion)) is ready in Settings → Updates & About.",
            targetKey: key
        )
    }

    public func reset() {
        lastFiredByKey.removeAll()
        lastNotifiedUpdateVersion = nil
    }

    private func canFire(key: String, cooldownSeconds: Int, now: Date) -> Bool {
        let safeCooldown = Double(AppSettings.normalizeNotificationCooldownSeconds(cooldownSeconds))
        guard let last = lastFiredByKey[key] else { return true }
        return now.timeIntervalSince(last) >= safeCooldown
    }
}
