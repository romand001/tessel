import Foundation
import Security
import TesselCore

/// Persists remote agent pairing tokens securely in the macOS login Keychain
/// so secrets are never written in plaintext to `settings.json`.
public final class KeychainCredentialStore: CredentialStoring {
    private let service: String

    public init(service: String = "com.tessel.remote-agent.tokens") {
        self.service = service
    }

    public func getToken(deviceId: String) -> String? {
        guard !deviceId.isEmpty else { return nil }
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: deviceId,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var result: AnyObject?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        guard status == errSecSuccess, let data = result as? Data else {
            return nil
        }
        return String(data: data, encoding: .utf8)
    }

    public func saveToken(deviceId: String, token: String) {
        guard !deviceId.isEmpty, !token.isEmpty, let data = token.data(using: .utf8) else { return }
        deleteToken(deviceId: deviceId)
        let attrs: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: deviceId,
            kSecValueData as String: data
        ]
        _ = SecItemAdd(attrs as CFDictionary, nil)
    }

    public func deleteToken(deviceId: String) {
        guard !deviceId.isEmpty else { return }
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: deviceId
        ]
        _ = SecItemDelete(query as CFDictionary)
    }
}

/// In-memory credential store double for deterministic unit/CI testing without Keychain prompts.
public final class InMemoryCredentialStore: CredentialStoring {
    private var tokens: [String: String] = [:]

    public init() {}
    public func getToken(deviceId: String) -> String? { tokens[deviceId] }
    public func saveToken(deviceId: String, token: String) { tokens[deviceId] = token }
    public func deleteToken(deviceId: String) { tokens.removeValue(forKey: deviceId) }
}

/// No-op Bonjour discovery service double for isolated tests and `--mock-snapshot` launches.
public final class NullDeviceDiscoveryService: DeviceDiscoveryProviding {
    public var discoveredAgents: [DiscoveredAgent] { [] }
    public var onDiscoveredAgentsChanged: (([DiscoveredAgent]) -> Void)?
    public init() {}
    public func start() {}
    public func stop() {}
}
