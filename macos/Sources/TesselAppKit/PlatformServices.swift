import AppKit
import CryptoKit
import Foundation
import TesselCore
import UserNotifications

/// macOS Menu Bar status item (`NSStatusItem`) when Minimize-to-Tray is enabled.
@MainActor
public final class MacTrayService: NSObject, TrayIconProviding {
    private var statusItem: NSStatusItem?
    private var alwaysOnTopMenuItem: NSMenuItem?

    public private(set) var isVisible: Bool = false
    public var onShowWindow: (() -> Void)?
    public var onCommandPalette: (() -> Void)?
    public var onSettings: (() -> Void)?
    public var onToggleAlwaysOnTop: (() -> Void)?
    public var onRestart: (() -> Void)?
    public var onQuit: (() -> Void)?

    public override init() {
        super.init()
    }

    public func setVisible(_ visible: Bool) {
        isVisible = visible
        if visible {
            if statusItem == nil {
                let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
                item.button?.title = "TESSEL"
                item.button?.font = NSFont.monospacedSystemFont(ofSize: 11, weight: .semibold)
                item.menu = buildMenu()
                statusItem = item
            }
        } else if let existing = statusItem {
            NSStatusBar.system.removeStatusItem(existing)
            statusItem = nil
            alwaysOnTopMenuItem = nil
        }
    }

    public func updateAlwaysOnTopState(_ alwaysOnTop: Bool) {
        alwaysOnTopMenuItem?.state = alwaysOnTop ? .on : .off
    }

    private func buildMenu() -> NSMenu {
        let menu = NSMenu()
        let showItem = NSMenuItem(title: "Show Tessel", action: #selector(handleShowWindow), keyEquivalent: "")
        showItem.target = self
        menu.addItem(showItem)

        let paletteItem = NSMenuItem(title: "Command Palette", action: #selector(handleCommandPalette), keyEquivalent: "")
        paletteItem.target = self
        menu.addItem(paletteItem)

        let settingsItem = NSMenuItem(title: "Settings", action: #selector(handleSettings), keyEquivalent: "")
        settingsItem.target = self
        menu.addItem(settingsItem)

        menu.addItem(.separator())

        let aotItem = NSMenuItem(title: "Always on Top", action: #selector(handleToggleAlwaysOnTop), keyEquivalent: "")
        aotItem.target = self
        alwaysOnTopMenuItem = aotItem
        menu.addItem(aotItem)

        menu.addItem(.separator())

        let restartItem = NSMenuItem(title: "Restart Tessel", action: #selector(handleRestart), keyEquivalent: "")
        restartItem.target = self
        menu.addItem(restartItem)

        let quitItem = NSMenuItem(title: "Quit Tessel", action: #selector(handleQuit), keyEquivalent: "")
        quitItem.target = self
        menu.addItem(quitItem)

        return menu
    }

    @objc private func handleShowWindow() { onShowWindow?() }
    @objc private func handleCommandPalette() { onCommandPalette?() }
    @objc private func handleSettings() { onSettings?() }
    @objc private func handleToggleAlwaysOnTop() { onToggleAlwaysOnTop?() }
    @objc private func handleRestart() { onRestart?() }
    @objc private func handleQuit() { onQuit?() }
}

/// OS-native macOS notification sender guarded against unbundled CLI / `swift test` processes.
public final class MacNotificationService: NotificationProviding {
    public init() {}

    public func send(_ notification: AppNotification) {
        // UNUserNotificationCenter.current() traps when run outside a bundled .app (e.g. swift test / swift run)
        guard Bundle.main.bundleIdentifier != nil else { return }

        let center = UNUserNotificationCenter.current()
        center.requestAuthorization(options: [.alert, .sound]) { granted, _ in
            guard granted else { return }
            let content = UNMutableNotificationContent()
            content.title = notification.title
            content.body = notification.body
            content.sound = .default
            let req = UNNotificationRequest(
                identifier: "tessel-\(notification.targetKey)-\(UUID().uuidString)",
                content: content,
                trigger: nil
            )
            center.add(req, withCompletionHandler: nil)
        }
    }
}

/// Manages a macOS user LaunchAgent (`~/Library/LaunchAgents/com.tessel.desktop.plist`) for Launch on Startup.
public final class MacStartupRegistrationService: StartupRegistrationProviding {
    private let plistURL: URL

    public init(plistURL: URL? = nil) {
        self.plistURL = plistURL ?? FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library", isDirectory: true)
            .appendingPathComponent("LaunchAgents", isDirectory: true)
            .appendingPathComponent("com.tessel.desktop.plist")
    }

    public var isSupported: Bool { true }

    public func isEnabled() -> Bool {
        FileManager.default.fileExists(atPath: plistURL.path)
    }

    public func setEnabled(_ enabled: Bool) -> Result<Void, Error> {
        let fm = FileManager.default
        do {
            if !enabled {
                if fm.fileExists(atPath: plistURL.path) {
                    try fm.removeItem(at: plistURL)
                }
                return .success(())
            }

            try fm.createDirectory(at: plistURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            let execPath = Bundle.main.executablePath ?? ProcessInfo.processInfo.arguments.first ?? "/Applications/Tessel.app/Contents/MacOS/Tessel"
            let plist: [String: Any] = [
                "Label": "com.tessel.desktop",
                "ProgramArguments": [execPath],
                "RunAtLoad": true,
                "KeepAlive": false
            ]
            let data = try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0)
            try data.write(to: plistURL, options: .atomic)
            return .success(())
        } catch {
            return .failure(error)
        }
    }
}

/// Queries GitHub Releases (`romand001/tessel`), downloads the macOS `.dmg` and `SHA256SUMS.txt` over HTTPS,
/// strictly verifies the SHA-256 digest via CryptoKit, and opens/mounts the verified DMG.
public final class MacGitHubReleaseUpdateService: AppUpdateProviding {
    private let dataLoader: (URLRequest) async throws -> (Data, URLResponse)
    private let launchFile: (URL) -> Bool
    private let repository: String

    public init(
        dataLoader: ((URLRequest) async throws -> (Data, URLResponse))? = nil,
        launchFile: ((URL) -> Bool)? = nil,
        repository: String = ReleaseUpdateEvaluator.defaultRepository
    ) {
        self.dataLoader = dataLoader ?? { req in try await URLSession.shared.data(for: req) }
        self.launchFile = launchFile ?? { url in NSWorkspace.shared.open(url) }
        self.repository = repository
    }

    public func checkForUpdates(currentVersion: String, includePrereleases: Bool) async throws -> ReleaseUpdateInfo {
        let urlStr = includePrereleases
            ? "https://api.github.com/repos/\(repository)/releases?per_page=15"
            : "https://api.github.com/repos/\(repository)/releases/latest"
        guard let url = URL(string: urlStr) else {
            throw URLError(.badURL)
        }
        var req = URLRequest(url: url)
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        req.setValue("Tessel/\(currentVersion)", forHTTPHeaderField: "User-Agent")

        let (data, _) = try await dataLoader(req)
        return try ReleaseUpdateEvaluator.parseGitHubReleaseJSON(
            data,
            currentVersion: currentVersion,
            platformKey: "macos-arm64",
            includePrereleases: includePrereleases
        )
    }

    public func downloadVerifyAndLaunch(
        updateInfo: ReleaseUpdateInfo,
        onProgress: @Sendable @escaping (UpdateDownloadProgress) -> Void
    ) async -> UpdateInstallResult {
        guard let assetUrlStr = updateInfo.assetDownloadUrl,
              ReleaseUpdateEvaluator.isSafeHttpsUrl(assetUrlStr),
              let assetUrl = URL(string: assetUrlStr) else {
            return UpdateInstallResult(succeeded: false, message: "Release does not contain a valid HTTPS macOS DMG asset URL.")
        }
        guard let sumsUrlStr = updateInfo.checksumsDownloadUrl,
              ReleaseUpdateEvaluator.isSafeHttpsUrl(sumsUrlStr),
              let sumsUrl = URL(string: sumsUrlStr) else {
            return UpdateInstallResult(succeeded: false, message: "Release is missing SHA256SUMS.txt; refusing unverified download.")
        }

        let safeName = ReleaseUpdateEvaluator.sanitizeAssetFileName(updateInfo.assetName)
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("TesselUpdates", isDirectory: true)
            .appendingPathComponent("v\(updateInfo.latestVersion)", isDirectory: true)
        let targetURL = dir.appendingPathComponent(safeName)

        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)

            onProgress(UpdateDownloadProgress(stage: "Fetching SHA256SUMS.txt…", fraction: 0.1, bytesReceived: 0, totalBytes: nil))
            var sumsReq = URLRequest(url: sumsUrl)
            sumsReq.setValue("Tessel/\(updateInfo.currentVersion)", forHTTPHeaderField: "User-Agent")
            let (sumsData, _) = try await dataLoader(sumsReq)
            let sumsText = String(data: sumsData, encoding: .utf8) ?? ""

            guard ReleaseUpdateEvaluator.findExpectedSha256(manifestText: sumsText, fileName: safeName) != nil else {
                return UpdateInstallResult(succeeded: false, message: "SHA256SUMS.txt does not contain an entry for \(safeName).")
            }

            onProgress(UpdateDownloadProgress(stage: "Downloading \(safeName)…", fraction: 0.4, bytesReceived: 0, totalBytes: nil))
            var dlReq = URLRequest(url: assetUrl)
            dlReq.setValue("Tessel/\(updateInfo.currentVersion)", forHTTPHeaderField: "User-Agent")
            let (assetData, _) = try await dataLoader(dlReq)
            try assetData.write(to: targetURL, options: .atomic)

            onProgress(UpdateDownloadProgress(stage: "Verifying SHA-256 checksum…", fraction: 0.9, bytesReceived: Int64(assetData.count), totalBytes: Int64(assetData.count)))
            let digest = SHA256.hash(data: assetData)
            let actualHex = digest.map { String(format: "%02x", $0) }.joined()
            guard ReleaseUpdateEvaluator.verifySha256Match(manifestText: sumsText, fileName: safeName, actualSha256Hex: actualHex) else {
                try? FileManager.default.removeItem(at: targetURL)
                return UpdateInstallResult(succeeded: false, message: "SHA-256 verification failed! The downloaded DMG was deleted.")
            }

            onProgress(UpdateDownloadProgress(stage: "Opening verified DMG…", fraction: 1.0, bytesReceived: Int64(assetData.count), totalBytes: Int64(assetData.count)))
            let opened = launchFile(targetURL)
            return opened
                ? UpdateInstallResult(succeeded: true, message: "Verified SHA-256 and opened \(safeName).", downloadedFilePath: targetURL.path)
                : UpdateInstallResult(succeeded: false, message: "Verified \(safeName), but failed to open DMG.", downloadedFilePath: targetURL.path)
        } catch {
            try? FileManager.default.removeItem(at: targetURL)
            return UpdateInstallResult(succeeded: false, message: "Update download failed: \(error.localizedDescription)")
        }
    }
}

/// Production macOS lifecycle service for relaunch, quit, Finder reveal, browser links, and pasteboard.
public final class MacAppLifecycleService: AppLifecycleProviding {
    public init() {}

    public func restartApplication() {
        let bundleURL = Bundle.main.bundleURL
        if bundleURL.pathExtension == "app" {
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: "/usr/bin/open")
            proc.arguments = ["-n", bundleURL.path]
            try? proc.run()
        } else if let exec = Bundle.main.executableURL {
            let proc = Process()
            proc.executableURL = exec
            proc.arguments = Array(CommandLine.arguments.dropFirst())
            try? proc.run()
        }
        quitApplication()
    }

    public func quitApplication() {
        DispatchQueue.main.async {
            NSApp.terminate(nil)
        }
    }

    public func openFolderInFileManager(path: String) {
        guard !path.isEmpty else { return }
        let url = URL(fileURLWithPath: path)
        if FileManager.default.fileExists(atPath: path) {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } else {
            NSWorkspace.shared.open(url.deletingLastPathComponent())
        }
    }

    public func openUrlInBrowser(_ url: String) {
        guard ReleaseUpdateEvaluator.isSafeHttpsUrl(url), let u = URL(string: url) else { return }
        NSWorkspace.shared.open(u)
    }

    public func copyTextToClipboard(_ text: String) {
        guard !text.isEmpty else { return }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(text, forType: .string)
    }
}

// MARK: - Test-Safe Null Services

public final class NullNotificationService: NotificationProviding {
    public init() {}
    public func send(_ notification: AppNotification) {}
}

public final class NullStartupRegistrationService: StartupRegistrationProviding {
    public init() {}
    public var isSupported: Bool { false }
    public func isEnabled() -> Bool { false }
    public func setEnabled(_ enabled: Bool) -> Result<Void, Error> { .success(()) }
}

@MainActor
public final class NullTrayIconService: TrayIconProviding {
    public init() {}
    public private(set) var isVisible: Bool = false
    public var onShowWindow: (() -> Void)?
    public var onCommandPalette: (() -> Void)?
    public var onSettings: (() -> Void)?
    public var onToggleAlwaysOnTop: (() -> Void)?
    public var onRestart: (() -> Void)?
    public var onQuit: (() -> Void)?
    public func setVisible(_ visible: Bool) { isVisible = visible }
    public func updateAlwaysOnTopState(_ alwaysOnTop: Bool) {}
}

public final class NullAppUpdateService: AppUpdateProviding {
    public init() {}
    public func checkForUpdates(currentVersion: String, includePrereleases: Bool) async throws -> ReleaseUpdateInfo {
        ReleaseUpdateInfo(
            currentVersion: currentVersion,
            latestVersion: currentVersion,
            tagName: "v\(currentVersion)",
            isUpdateAvailable: false,
            isPrerelease: false,
            releaseNotes: "",
            releasePageUrl: "https://github.com/romand001/tessel/releases",
            assetName: nil,
            assetDownloadUrl: nil,
            checksumsDownloadUrl: nil
        )
    }
    public func downloadVerifyAndLaunch(
        updateInfo: ReleaseUpdateInfo,
        onProgress: @Sendable @escaping (UpdateDownloadProgress) -> Void
    ) async -> UpdateInstallResult {
        UpdateInstallResult(succeeded: false, message: "Update service unavailable in offline mode.")
    }
}

public final class NullAppLifecycleService: AppLifecycleProviding {
    public init() {}
    public func restartApplication() {}
    public func quitApplication() {}
    public func openFolderInFileManager(path: String) {}
    public func openUrlInBrowser(_ url: String) {}
    public func copyTextToClipboard(_ text: String) {}
}
