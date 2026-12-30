import Foundation

/// Pure SemVer comparison, GitHub Release JSON selection, asset matching, and SHA256SUMS.txt verification.
public enum ReleaseUpdateEvaluator {
    public static let defaultRepository = "romand001/tessel"
    public static let checksumsAssetName = "SHA256SUMS.txt"

    public static func expectedAssetName(version: String, platformKey: String) -> String {
        let cleanVer = stripLeadingV(version)
        switch platformKey.lowercased() {
        case "windows-x64": return "Tessel-v\(cleanVer)-Windows-x64-Setup.exe"
        case "macos-arm64": return "Tessel-v\(cleanVer)-macOS-arm64.dmg"
        case "linux-x64": return "Tessel-v\(cleanVer)-Linux-x86_64.AppImage"
        case "linux-arm64": return "Tessel-v\(cleanVer)-Linux-aarch64.AppImage"
        default: return "Tessel-v\(cleanVer)-macOS-arm64.dmg"
        }
    }

    public static func compareSemVer(_ left: String?, _ right: String?) -> Int {
        let l = parseSemVer(left)
        let r = parseSemVer(right)

        if l.major != r.major { return l.major < r.major ? -1 : 1 }
        if l.minor != r.minor { return l.minor < r.minor ? -1 : 1 }
        if l.patch != r.patch { return l.patch < r.patch ? -1 : 1 }

        if l.prerelease.isEmpty && r.prerelease.isEmpty { return 0 }
        if l.prerelease.isEmpty { return 1 }
        if r.prerelease.isEmpty { return -1 }

        let maxParts = max(l.prerelease.count, r.prerelease.count)
        for i in 0..<maxParts {
            if i >= l.prerelease.count { return -1 }
            if i >= r.prerelease.count { return 1 }
            let lp = l.prerelease[i]
            let rp = r.prerelease[i]
            let li = Int(lp)
            let ri = Int(rp)
            if let a = li, let b = ri {
                if a != b { return a < b ? -1 : 1 }
            } else if (li != nil) != (ri != nil) {
                return li != nil ? -1 : 1
            } else if lp != rp {
                return lp < rp ? -1 : 1
            }
        }
        return 0
    }

    public static func parseGitHubReleaseJSON(
        _ data: Data,
        currentVersion: String,
        platformKey: String = "macos-arm64",
        includePrereleases: Bool
    ) throws -> ReleaseUpdateInfo {
        let cleanCurrent = stripLeadingV(currentVersion)
        let rawObj = try JSONSerialization.jsonObject(with: data, options: [])

        var selected: [String: Any]?
        if let dict = rawObj as? [String: Any] {
            let draft = (dict["draft"] as? Bool) ?? false
            let pre = (dict["prerelease"] as? Bool) ?? false
            if !draft && (includePrereleases || !pre) {
                selected = dict
            }
        } else if let arr = rawObj as? [[String: Any]] {
            var bestVersion: String?
            for item in arr {
                let draft = (item["draft"] as? Bool) ?? false
                let pre = (item["prerelease"] as? Bool) ?? false
                if draft || (!includePrereleases && pre) { continue }
                guard let tag = item["tag_name"] as? String, !tag.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                    continue
                }
                let ver = stripLeadingV(tag)
                if bestVersion == nil || compareSemVer(ver, bestVersion) > 0 {
                    bestVersion = ver
                    selected = item
                }
            }
        }

        guard let rel = selected else {
            return ReleaseUpdateInfo(
                currentVersion: cleanCurrent,
                latestVersion: cleanCurrent,
                tagName: "v\(cleanCurrent)",
                isUpdateAvailable: false,
                isPrerelease: false,
                releaseNotes: "",
                releasePageUrl: "https://github.com/\(defaultRepository)/releases",
                assetName: nil,
                assetDownloadUrl: nil,
                checksumsDownloadUrl: nil
            )
        }

        let tagName = (rel["tag_name"] as? String) ?? ""
        let latestVersion = stripLeadingV(tagName)
        let isPrerelease = (rel["prerelease"] as? Bool) ?? false
        let body = (rel["body"] as? String) ?? ""
        let rawHtml = (rel["html_url"] as? String) ?? ""
        let htmlUrl = rawHtml.isEmpty ? "https://github.com/\(defaultRepository)/releases/tag/\(tagName)" : rawHtml

        let expectedAsset = expectedAssetName(version: latestVersion, platformKey: platformKey)
        var assetUrl: String?
        var checksumsUrl: String?

        if let assets = rel["assets"] as? [[String: Any]] {
            for asset in assets {
                let name = (asset["name"] as? String) ?? ""
                let dl = (asset["browser_download_url"] as? String) ?? ""
                guard isSafeHttpsUrl(dl) else { continue }
                if name.caseInsensitiveCompare(expectedAsset) == .orderedSame {
                    assetUrl = dl
                } else if name.caseInsensitiveCompare(checksumsAssetName) == .orderedSame {
                    checksumsUrl = dl
                }
            }
        }

        return ReleaseUpdateInfo(
            currentVersion: cleanCurrent,
            latestVersion: latestVersion,
            tagName: tagName.isEmpty ? "v\(latestVersion)" : tagName,
            isUpdateAvailable: compareSemVer(latestVersion, cleanCurrent) > 0,
            isPrerelease: isPrerelease,
            releaseNotes: body,
            releasePageUrl: htmlUrl,
            assetName: expectedAsset,
            assetDownloadUrl: assetUrl,
            checksumsDownloadUrl: checksumsUrl
        )
    }

    public static func findExpectedSha256(manifestText: String?, fileName: String?) -> String? {
        guard let text = manifestText, let rawFile = fileName else { return nil }
        let target = rawFile.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !target.isEmpty else { return nil }

        for line in text.split(whereSeparator: \.isNewline) {
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            guard trimmed.count >= 66 else { continue }
            guard let spaceIdx = trimmed.firstIndex(where: { $0 == " " || $0 == "\t" }) else { continue }
            let hex = String(trimmed[..<spaceIdx])
            guard hex.count == 64, isHex64(hex) else { continue }

            var entry = String(trimmed[trimmed.index(after: spaceIdx)...]).trimmingCharacters(in: .whitespaces)
            if entry.hasPrefix("*") { entry.removeFirst() }
            if entry.hasPrefix("./") { entry.removeFirst(2) }
            if entry == target {
                return hex.lowercased()
            }
        }
        return nil
    }

    public static func verifySha256Match(manifestText: String?, fileName: String?, actualSha256Hex: String?) -> Bool {
        guard let actual = actualSha256Hex?.trimmingCharacters(in: .whitespacesAndNewlines),
              isHex64(actual),
              let expected = findExpectedSha256(manifestText: manifestText, fileName: fileName) else {
            return false
        }
        return expected == actual.lowercased()
    }

    public static func isSafeHttpsUrl(_ urlString: String?) -> Bool {
        guard let raw = urlString, let url = URL(string: raw),
              let scheme = url.scheme?.lowercased(), scheme == "https",
              url.host != nil else {
            return false
        }
        return true
    }

    public static func sanitizeAssetFileName(_ fileName: String?) -> String {
        guard let raw = fileName?.trimmingCharacters(in: .whitespacesAndNewlines), !raw.isEmpty else {
            return "tessel-update.dmg"
        }
        let base = URL(fileURLWithPath: raw).lastPathComponent
        if base.isEmpty || base.contains("..") { return "tessel-update.dmg" }
        return base
    }

    private static func stripLeadingV(_ version: String?) -> String {
        let s = (version ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if s.hasPrefix("v") || s.hasPrefix("V") { return String(s.dropFirst()) }
        return s
    }

    private static func isHex64(_ value: String) -> Bool {
        value.count == 64 && value.unicodeScalars.allSatisfy { sc in
            (sc.value >= 48 && sc.value <= 57) ||
            (sc.value >= 65 && sc.value <= 70) ||
            (sc.value >= 97 && sc.value <= 102)
        }
    }

    private struct SemVer {
        let major: Int
        let minor: Int
        let patch: Int
        let prerelease: [String]
    }

    private static func parseSemVer(_ raw: String?) -> SemVer {
        var s = stripLeadingV(raw)
        if let plusIdx = s.firstIndex(of: "+") { s = String(s[..<plusIdx]) }
        var prerelease: [String] = []
        if let dashIdx = s.firstIndex(of: "-") {
            prerelease = String(s[s.index(after: dashIdx)...]).split(separator: ".").map(String.init)
            s = String(s[..<dashIdx])
        }
        let parts = s.split(separator: ".")
        let major = parts.count > 0 ? (Int(parts[0]) ?? 0) : 0
        let minor = parts.count > 1 ? (Int(parts[1]) ?? 0) : 0
        let patch = parts.count > 2 ? (Int(parts[2]) ?? 0) : 0
        return SemVer(major: major, minor: minor, patch: patch, prerelease: prerelease)
    }
}
