import Foundation

/// Platform-neutral keyboard shortcut chord using `Primary` (Ctrl on Windows, Cmd on macOS).
public struct ShortcutChord: Equatable, Hashable, Sendable {
    public static let empty = ShortcutChord(primary: false, alt: false, shift: false, key: "")

    public let primary: Bool
    public let alt: Bool
    public let shift: Bool
    public let key: String

    public var isEmpty: Bool { key.isEmpty }

    public init(primary: Bool, alt: Bool, shift: Bool, key: String) {
        self.primary = primary
        self.alt = alt
        self.shift = shift
        self.key = key
    }

    private static let validKeys: Set<String> = [
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M",
        "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
        "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "Comma", "Period", "Slash", "Plus", "Minus",
        "Left", "Right", "Up", "Down", "Space", "Tab"
    ]

    /// Parses a platform-neutral or OS-styled shortcut string into a canonical `ShortcutChord`.
    /// Returns `ShortcutChord.empty` for an empty string, or `nil` when invalid.
    public static func parse(_ text: String?) -> ShortcutChord? {
        guard let raw = text else { return .empty }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty { return .empty }

        let parts = trimmed.split(separator: "+").map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        if parts.isEmpty { return .empty }

        var primary = false
        var alt = false
        var shift = false
        var key: String?

        for token in parts {
            let lower = token.lowercased()
            if lower == "primary" || lower == "ctrl" || lower == "control" || lower == "cmd" || lower == "command" || token == "⌘" {
                primary = true
                continue
            }
            if lower == "alt" || lower == "option" || lower == "opt" || token == "⌥" {
                alt = true
                continue
            }
            if lower == "shift" || token == "⇧" {
                shift = true
                continue
            }

            if key != nil { return nil }
            guard let normalized = normalizeKeyToken(token) else { return nil }
            key = normalized
        }

        guard let finalKey = key, !finalKey.isEmpty else { return nil }
        let isFunctionKey = finalKey.count >= 2 && finalKey.first == "F" && finalKey.dropFirst().allSatisfy(\.isNumber)
        if !primary && !alt && !shift && !isFunctionKey {
            return nil
        }

        return ShortcutChord(primary: primary, alt: alt, shift: shift, key: finalKey)
    }

    public static func normalizeKeyToken(_ token: String?) -> String? {
        guard let raw = token else { return nil }
        let upper = raw.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        guard !upper.isEmpty else { return nil }

        let mapped: String
        switch upper {
        case ",", "COMMA", "OEMCOMMA": mapped = "Comma"
        case ".", "PERIOD", "OEMPERIOD": mapped = "Period"
        case "/", "SLASH", "OEMQUESTION": mapped = "Slash"
        case "+", "=", "PLUS", "ADD", "OEMPLUS": mapped = "Plus"
        case "-", "MINUS", "SUBTRACT", "OEMMINUS": mapped = "Minus"
        case "LEFT", "←": mapped = "Left"
        case "RIGHT", "→": mapped = "Right"
        case "UP", "↑": mapped = "Up"
        case "DOWN", "↓": mapped = "Down"
        case "SPACE": mapped = "Space"
        case "TAB": mapped = "Tab"
        default: mapped = upper
        }

        return validKeys.contains(mapped) ? mapped : nil
    }

    public func toCanonicalString() -> String {
        guard !isEmpty else { return "" }
        var parts: [String] = []
        if primary { parts.append("Primary") }
        if alt { parts.append("Alt") }
        if shift { parts.append("Shift") }
        parts.append(key)
        return parts.joined(separator: "+")
    }

    public func formatForWindows() -> String {
        guard !isEmpty else { return "" }
        var parts: [String] = []
        if primary { parts.append("Ctrl") }
        if alt { parts.append("Alt") }
        if shift { parts.append("Shift") }
        let displayKey: String
        switch key {
        case "Comma": displayKey = ","
        case "Period": displayKey = "."
        case "Slash": displayKey = "/"
        case "Plus": displayKey = "+"
        case "Minus": displayKey = "-"
        default: displayKey = key
        }
        parts.append(displayKey)
        return parts.joined(separator: "+")
    }

    public func formatForMacOS() -> String {
        guard !isEmpty else { return "" }
        let mods = (primary ? "⌘" : "") + (alt ? "⌥" : "") + (shift ? "⇧" : "")
        let displayKey: String
        switch key {
        case "Comma": displayKey = ","
        case "Period": displayKey = "."
        case "Slash": displayKey = "/"
        case "Plus": displayKey = "+"
        case "Minus": displayKey = "-"
        case "Left": displayKey = "←"
        case "Right": displayKey = "→"
        case "Up": displayKey = "↑"
        case "Down": displayKey = "↓"
        default: displayKey = key
        }
        return mods + displayKey
    }
}

/// Manages effective keyboard shortcuts layered over canonical command defaults with conflict detection.
public struct ShortcutMap: Equatable, Sendable {
    private var effective: [String: ShortcutChord]

    public init(customOverrides: [String: String]? = nil) {
        var map: [String: ShortcutChord] = [:]
        for cmd in CommandPaletteEngine.catalog {
            map[cmd.id] = ShortcutChord.parse(cmd.defaultShortcut) ?? .empty
        }

        if let overrides = customOverrides {
            for (id, rawChord) in overrides {
                guard map[id] != nil else { continue }
                if rawChord.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    map[id] = .empty
                } else if let parsed = ShortcutChord.parse(rawChord) {
                    map[id] = parsed
                }
            }
        }
        self.effective = map
    }

    public static func createDefaults() -> ShortcutMap { ShortcutMap() }

    public func chord(for commandId: String) -> ShortcutChord {
        effective[commandId] ?? .empty
    }

    public func findConflict(for commandId: String, chord: ShortcutChord) -> String? {
        guard !chord.isEmpty else { return nil }
        for cmd in CommandPaletteEngine.catalog where cmd.id != commandId {
            if effective[cmd.id] == chord {
                return cmd.id
            }
        }
        return nil
    }

    public func matchCommand(for chord: ShortcutChord) -> String? {
        guard !chord.isEmpty else { return nil }
        for cmd in CommandPaletteEngine.catalog {
            if effective[cmd.id] == chord {
                return cmd.id
            }
        }
        return nil
    }

    public func exportOverrides() -> [String: String] {
        var overrides: [String: String] = [:]
        for cmd in CommandPaletteEngine.catalog {
            let def = ShortcutChord.parse(cmd.defaultShortcut) ?? .empty
            let cur = chord(for: cmd.id)
            if cur != def {
                overrides[cmd.id] = cur.toCanonicalString()
            }
        }
        return overrides
    }

    public func withBinding(commandId: String, chord: ShortcutChord) -> ShortcutMap {
        var overrides = exportOverrides()
        if let cmd = CommandPaletteEngine.command(for: commandId) {
            let def = ShortcutChord.parse(cmd.defaultShortcut) ?? .empty
            if chord == def {
                overrides.removeValue(forKey: commandId)
            } else {
                overrides[commandId] = chord.toCanonicalString()
            }
        }
        return ShortcutMap(customOverrides: overrides)
    }

    public func resetting(commandId: String) -> ShortcutMap {
        var overrides = exportOverrides()
        overrides.removeValue(forKey: commandId)
        return ShortcutMap(customOverrides: overrides)
    }
}
