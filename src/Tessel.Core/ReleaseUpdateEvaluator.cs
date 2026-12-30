using System.Text.Json;

namespace Tessel.Core;

/// <summary>
/// Pure SemVer comparison, GitHub Release JSON selection, asset matching, and SHA256SUMS.txt verification.
/// </summary>
public static class ReleaseUpdateEvaluator
{
    public const string DefaultRepository = "romand001/tessel";
    public const string ChecksumsAssetName = "SHA256SUMS.txt";

    /// <summary>
    /// Builds the expected release installer filename for the target platform.
    /// </summary>
    public static string GetExpectedAssetName(string version, string platformKey)
    {
        string cleanVer = StripLeadingV(version);
        return platformKey.ToLowerInvariant() switch
        {
            "windows-x64" => $"Tessel-v{cleanVer}-Windows-x64-Setup.exe",
            "macos-arm64" => $"Tessel-v{cleanVer}-macOS-arm64.dmg",
            "linux-x64" => $"Tessel-v{cleanVer}-Linux-x86_64.AppImage",
            "linux-arm64" => $"Tessel-v{cleanVer}-Linux-aarch64.AppImage",
            _ => throw new ArgumentException($"Unsupported update platform '{platformKey}'.", nameof(platformKey))
        };
    }

    /// <summary>
    /// Compares two semantic version strings (accepting optional leading 'v' and prerelease tags).
    /// Returns -1 if left &lt; right, 0 if equal, +1 if left &gt; right.
    /// </summary>
    public static int CompareSemVer(string? left, string? right)
    {
        SemVer l = ParseSemVer(left);
        SemVer r = ParseSemVer(right);

        int cmp = l.Major.CompareTo(r.Major);
        if (cmp != 0) return Math.Sign(cmp);

        cmp = l.Minor.CompareTo(r.Minor);
        if (cmp != 0) return Math.Sign(cmp);

        cmp = l.Patch.CompareTo(r.Patch);
        if (cmp != 0) return Math.Sign(cmp);

        // Stable release > prerelease of same major.minor.patch
        if (l.Prerelease.Length == 0 && r.Prerelease.Length == 0) return 0;
        if (l.Prerelease.Length == 0) return 1;
        if (r.Prerelease.Length == 0) return -1;

        int maxParts = Math.Max(l.Prerelease.Length, r.Prerelease.Length);
        for (int i = 0; i < maxParts; i++)
        {
            if (i >= l.Prerelease.Length) return -1;
            if (i >= r.Prerelease.Length) return 1;

            string lp = l.Prerelease[i];
            string rp = r.Prerelease[i];
            bool lNum = int.TryParse(lp, out int li);
            bool rNum = int.TryParse(rp, out int ri);

            if (lNum && rNum)
            {
                cmp = li.CompareTo(ri);
                if (cmp != 0) return Math.Sign(cmp);
            }
            else if (lNum != rNum)
            {
                return lNum ? -1 : 1;
            }
            else
            {
                cmp = string.CompareOrdinal(lp, rp);
                if (cmp != 0) return Math.Sign(cmp);
            }
        }

        return 0;
    }

    /// <summary>
    /// Parses a GitHub Releases API JSON payload (either a single release object from <c>/releases/latest</c>
    /// or an array from <c>/releases</c>) and selects the best matching release for <paramref name="platformKey"/>.
    /// </summary>
    public static ReleaseUpdateInfo ParseGitHubReleaseJson(
        string json,
        string currentVersion,
        string platformKey,
        bool includePrereleases)
    {
        string cleanCurrent = StripLeadingV(currentVersion);
        using JsonDocument doc = JsonDocument.Parse(json);

        JsonElement? selected = null;
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            if (!IsDraft(doc.RootElement) && (includePrereleases || !IsPrerelease(doc.RootElement)))
            {
                selected = doc.RootElement;
            }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            string? bestVersion = null;
            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || IsDraft(item))
                {
                    continue;
                }

                if (!includePrereleases && IsPrerelease(item))
                {
                    continue;
                }

                string tag = GetString(item, "tag_name");
                if (string.IsNullOrWhiteSpace(tag))
                {
                    continue;
                }

                string ver = StripLeadingV(tag);
                if (bestVersion is null || CompareSemVer(ver, bestVersion) > 0)
                {
                    bestVersion = ver;
                    selected = item;
                }
            }
        }

        if (selected is null)
        {
            return new ReleaseUpdateInfo(
                CurrentVersion: cleanCurrent,
                LatestVersion: cleanCurrent,
                TagName: $"v{cleanCurrent}",
                IsUpdateAvailable: false,
                IsPrerelease: false,
                ReleaseNotes: string.Empty,
                ReleasePageUrl: $"https://github.com/{DefaultRepository}/releases",
                AssetName: null,
                AssetDownloadUrl: null,
                ChecksumsDownloadUrl: null);
        }

        JsonElement rel = selected.Value;
        string tagName = GetString(rel, "tag_name");
        string latestVersion = StripLeadingV(tagName);
        bool isPrerelease = IsPrerelease(rel);
        string body = GetString(rel, "body");
        string htmlUrl = GetString(rel, "html_url");
        if (string.IsNullOrWhiteSpace(htmlUrl))
        {
            htmlUrl = $"https://github.com/{DefaultRepository}/releases/tag/{tagName}";
        }

        string expectedAsset = GetExpectedAssetName(latestVersion, platformKey);
        string? assetUrl = null;
        string? checksumsUrl = null;

        if (rel.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = GetString(asset, "name");
                string dl = GetString(asset, "browser_download_url");
                if (!IsSafeHttpsUrl(dl))
                {
                    continue;
                }

                if (string.Equals(name, expectedAsset, StringComparison.OrdinalIgnoreCase))
                {
                    assetUrl = dl;
                }
                else if (string.Equals(name, ChecksumsAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    checksumsUrl = dl;
                }
            }
        }

        bool isNewer = CompareSemVer(latestVersion, cleanCurrent) > 0;
        return new ReleaseUpdateInfo(
            CurrentVersion: cleanCurrent,
            LatestVersion: latestVersion,
            TagName: string.IsNullOrWhiteSpace(tagName) ? $"v{latestVersion}" : tagName,
            IsUpdateAvailable: isNewer,
            IsPrerelease: isPrerelease,
            ReleaseNotes: body,
            ReleasePageUrl: htmlUrl,
            AssetName: expectedAsset,
            AssetDownloadUrl: assetUrl,
            ChecksumsDownloadUrl: checksumsUrl);
    }

    /// <summary>
    /// Looks up the expected 64-hex SHA-256 digest for <paramref name="fileName"/> inside a <c>SHA256SUMS.txt</c> manifest.
    /// </summary>
    public static bool TryFindExpectedSha256(string? manifestText, string? fileName, out string expectedSha256)
    {
        expectedSha256 = string.Empty;
        if (string.IsNullOrWhiteSpace(manifestText) || string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string targetName = fileName.Trim();
        using var reader = new StringReader(manifestText);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 66)
            {
                continue;
            }

            int spaceIdx = trimmed.IndexOfAny([' ', '\t']);
            if (spaceIdx != 64)
            {
                continue;
            }

            string hex = trimmed[..64];
            if (!IsHex64(hex))
            {
                continue;
            }

            string entryFile = trimmed[(spaceIdx + 1)..].Trim().TrimStart('*');
            // Strip any leading "./"
            if (entryFile.StartsWith("./", StringComparison.Ordinal))
            {
                entryFile = entryFile[2..];
            }

            if (string.Equals(entryFile, targetName, StringComparison.Ordinal))
            {
                expectedSha256 = hex.ToLowerInvariant();
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Verifies that <paramref name="actualSha256Hex"/> matches the digest listed for <paramref name="fileName"/>
    /// inside <paramref name="manifestText"/>.
    /// </summary>
    public static bool VerifySha256Match(string? manifestText, string? fileName, string? actualSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(actualSha256Hex) || !IsHex64(actualSha256Hex.Trim()))
        {
            return false;
        }

        if (!TryFindExpectedSha256(manifestText, fileName, out string expected))
        {
            return false;
        }

        return string.Equals(expected, actualSha256Hex.Trim().ToLowerInvariant(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Validates that a release download URL uses HTTPS and points to a well-formed absolute URI.
    /// </summary>
    public static bool IsSafeHttpsUrl(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Sanitizes an asset filename to prevent path traversal when saving downloads locally.
    /// </summary>
    public static string SanitizeAssetFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "tessel-update.bin";
        }

        string baseName = Path.GetFileName(fileName.Trim());
        if (string.IsNullOrWhiteSpace(baseName) || baseName.Contains("..", StringComparison.Ordinal))
        {
            return "tessel-update.bin";
        }

        return baseName;
    }

    private static string StripLeadingV(string? version)
    {
        string s = (version ?? string.Empty).Trim();
        return s.StartsWith('v') || s.StartsWith('V') ? s[1..] : s;
    }

    private static bool IsHex64(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        for (int i = 0; i < 64; i++)
        {
            char c = value[i];
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }

        return true;
    }

    private static bool IsDraft(JsonElement el) =>
        el.TryGetProperty("draft", out JsonElement p) && p.ValueKind == JsonValueKind.True;

    private static bool IsPrerelease(JsonElement el) =>
        el.TryGetProperty("prerelease", out JsonElement p) && p.ValueKind == JsonValueKind.True;

    private static string GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.String
            ? (p.GetString() ?? string.Empty)
            : string.Empty;

    private readonly record struct SemVer(int Major, int Minor, int Patch, string[] Prerelease);

    private static SemVer ParseSemVer(string? raw)
    {
        string s = StripLeadingV(raw);
        int plusIdx = s.IndexOf('+');
        if (plusIdx >= 0) s = s[..plusIdx];

        string[] prerelease = Array.Empty<string>();
        int dashIdx = s.IndexOf('-');
        if (dashIdx >= 0)
        {
            string pre = s[(dashIdx + 1)..];
            prerelease = pre.Split('.', StringSplitOptions.RemoveEmptyEntries);
            s = s[..dashIdx];
        }

        string[] nums = s.Split('.');
        int major = nums.Length > 0 && int.TryParse(nums[0], out int m) ? m : 0;
        int minor = nums.Length > 1 && int.TryParse(nums[1], out int n) ? n : 0;
        int patch = nums.Length > 2 && int.TryParse(nums[2], out int p) ? p : 0;
        return new SemVer(major, minor, patch, prerelease);
    }
}
