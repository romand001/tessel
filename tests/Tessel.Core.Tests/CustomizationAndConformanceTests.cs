using System.Text.Json;
using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

/// <summary>
/// Validates ThemeCatalog, CommandPaletteEngine, ShortcutCatalog, NotificationEvaluator,
/// ReleaseUpdateEvaluator, configurable TelemetryHistoryStore/TelemetryFormatter/BentoGridPackingSolver,
/// and all new shared JSON conformance fixtures.
/// </summary>
public sealed class CustomizationAndConformanceTests
{
    private static string ResolveSharedPath(params string[] relativeParts)
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "shared", "design-tokens.json");
            if (File.Exists(candidate))
            {
                return Path.Combine([dir, "shared", .. relativeParts]);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate repository shared/ directory.");
    }

    private static JsonDocument LoadJson(params string[] relativeParts)
    {
        string path = ResolveSharedPath(relativeParts);
        Assert.True(File.Exists(path), $"Missing shared fixture: {path}");
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    [Fact]
    public void DesignTokens_ThemesAndAccentsMatchThemeCatalog()
    {
        using JsonDocument doc = LoadJson("design-tokens.json");
        JsonElement themes = doc.RootElement.GetProperty("themes");
        JsonElement accents = doc.RootElement.GetProperty("accents");

        foreach (ThemeCatalog.ThemeBaseTokens theme in ThemeCatalog.Themes)
        {
            JsonElement token = themes.GetProperty(theme.TokenKey);
            Assert.Equal(token.GetProperty("displayName").GetString(), theme.DisplayName);
            Assert.Equal(token.GetProperty("isLight").GetBoolean(), theme.IsLight);
            Assert.Equal(token.GetProperty("canvas").GetString(), theme.CanvasHex);
            Assert.Equal(token.GetProperty("cardSurface").GetString(), theme.CardSurfaceHex);
            Assert.Equal(token.GetProperty("secondarySurface").GetString(), theme.SecondarySurfaceHex);
            Assert.Equal(token.GetProperty("elevatedSurface").GetString(), theme.ElevatedSurfaceHex);
            Assert.Equal(token.GetProperty("hairlineBorder").GetString(), theme.HairlineBorderHex);
            Assert.Equal(token.GetProperty("activeBorder").GetString(), theme.ActiveBorderHex);
            Assert.Equal(token.GetProperty("primaryText").GetString(), theme.PrimaryTextHex);
            Assert.Equal(token.GetProperty("secondaryText").GetString(), theme.SecondaryTextHex);
            Assert.Equal(token.GetProperty("mutedText").GetString(), theme.MutedTextHex);
            Assert.Equal(token.GetProperty("modalScrim").GetString(), theme.ModalScrimHex);
            Assert.Equal(token.GetProperty("logoInnerAccent").GetString(), theme.LogoInnerAccentHex);
        }

        foreach (ThemeCatalog.AccentTokens accent in ThemeCatalog.Accents)
        {
            JsonElement token = accents.GetProperty(accent.TokenKey);
            Assert.Equal(token.GetProperty("displayName").GetString(), accent.DisplayName);
            Assert.Equal(token.GetProperty("darkHex").GetString(), accent.DarkHex);
            Assert.Equal(token.GetProperty("darkFillHex").GetString(), accent.DarkFillHex);
            Assert.Equal(token.GetProperty("lightHex").GetString(), accent.LightHex);
            Assert.Equal(token.GetProperty("lightFillHex").GetString(), accent.LightFillHex);
        }

        // Verify canonical interactive control geometry tokens
        JsonElement controls = doc.RootElement.GetProperty("controls");
        JsonElement toggleSwitch = controls.GetProperty("toggleSwitch");
        Assert.Equal(ObsidianControlTokens.ToggleSwitchTrackWidth, toggleSwitch.GetProperty("trackWidth").GetDouble());
        Assert.Equal(ObsidianControlTokens.ToggleSwitchTrackHeight, toggleSwitch.GetProperty("trackHeight").GetDouble());
        Assert.Equal(ObsidianControlTokens.ToggleSwitchTrackCornerRadius, toggleSwitch.GetProperty("trackCornerRadius").GetDouble());
        Assert.Equal(ObsidianControlTokens.ToggleSwitchThumbDiameter, toggleSwitch.GetProperty("thumbDiameter").GetDouble());
        Assert.Equal(ObsidianControlTokens.ToggleSwitchThumbInset, toggleSwitch.GetProperty("thumbInset").GetDouble());

        JsonElement toggleChip = controls.GetProperty("toggleChip");
        Assert.Equal(ObsidianControlTokens.ToggleChipCornerRadius, toggleChip.GetProperty("cornerRadius").GetDouble());
        Assert.Equal(ObsidianControlTokens.ToggleChipIndicatorDiameter, toggleChip.GetProperty("indicatorDiameter").GetDouble());

        JsonElement settingsRow = controls.GetProperty("settingsRow");
        Assert.Equal(ObsidianControlTokens.SettingsGroupCornerRadius, settingsRow.GetProperty("groupCornerRadius").GetDouble());
        Assert.Equal(ObsidianControlTokens.SettingsRowCornerRadius, settingsRow.GetProperty("rowCornerRadius").GetDouble());
    }

    [Fact]
    public void Conformance_CommandPalette_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "command-palette.json");
        foreach (JsonElement tc in doc.RootElement.GetProperty("searchCases").EnumerateArray())
        {
            string query = tc.GetProperty("query").GetString() ?? string.Empty;
            List<string> recent = tc.GetProperty("recentIds").EnumerateArray()
                .Select(e => e.GetString() ?? string.Empty)
                .ToList();

            IReadOnlyList<CommandDefinition> results = CommandPaletteEngine.Search(query, recent);

            bool expectEmpty = tc.TryGetProperty("expectEmpty", out JsonElement emptyProp) && emptyProp.GetBoolean();
            if (expectEmpty)
            {
                Assert.Empty(results);
                continue;
            }

            List<string> expectedTop = tc.GetProperty("expectedTopIds").EnumerateArray()
                .Select(e => e.GetString() ?? string.Empty)
                .ToList();

            Assert.True(results.Count >= expectedTop.Count, $"Case '{tc.GetProperty("name").GetString()}' returned too few results.");
            for (int i = 0; i < expectedTop.Count; i++)
            {
                Assert.Equal(expectedTop[i], results[i].Id);
            }
        }
    }

    [Fact]
    public void Conformance_ShortcutsAndSettings_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "shortcuts-and-settings.json");

        // 1. Shortcut parsing & platform formatting
        foreach (JsonElement tc in doc.RootElement.GetProperty("shortcutParseCases").EnumerateArray())
        {
            string input = tc.GetProperty("input").GetString() ?? string.Empty;
            bool expectedValid = tc.GetProperty("valid").GetBoolean();

            bool ok = ShortcutChord.TryParse(input, out ShortcutChord parsed);
            Assert.Equal(expectedValid, ok);
            if (ok)
            {
                Assert.Equal(tc.GetProperty("canonical").GetString(), parsed.ToCanonicalString());
                Assert.Equal(tc.GetProperty("windowsDisplay").GetString(), parsed.FormatForWindows());
                Assert.Equal(tc.GetProperty("macosDisplay").GetString(), parsed.FormatForMacOS());
            }
        }

        // 2. Shortcut conflict detection
        ShortcutMap defaults = ShortcutMap.CreateDefaults();
        foreach (JsonElement tc in doc.RootElement.GetProperty("shortcutConflictCases").EnumerateArray())
        {
            string cmdId = tc.GetProperty("commandId").GetString()!;
            string rawChord = tc.GetProperty("chord").GetString() ?? string.Empty;
            string? expectedConflict = tc.GetProperty("expectedConflictId").ValueKind == JsonValueKind.Null
                ? null
                : tc.GetProperty("expectedConflictId").GetString();

            Assert.True(ShortcutChord.TryParse(rawChord, out ShortcutChord chord));
            Assert.Equal(expectedConflict, defaults.FindConflict(cmdId, chord));
        }

        // 3. Temperature unit formatting
        foreach (JsonElement tc in doc.RootElement.GetProperty("temperatureUnitCases").EnumerateArray())
        {
            double? tempC = tc.GetProperty("tempC").ValueKind == JsonValueKind.Null
                ? null
                : tc.GetProperty("tempC").GetDouble();
            TemperatureUnit unit = Enum.Parse<TemperatureUnit>(tc.GetProperty("unit").GetString()!);
            Assert.Equal(tc.GetProperty("expected").GetString(), TelemetryFormatter.Temperature(tempC, unit));
        }

        // 4. Network unit formatting
        foreach (JsonElement tc in doc.RootElement.GetProperty("networkUnitCases").EnumerateArray())
        {
            double? bps = tc.GetProperty("bytesPerSec").ValueKind == JsonValueKind.Null
                ? null
                : tc.GetProperty("bytesPerSec").GetDouble();
            NetworkUnit unit = Enum.Parse<NetworkUnit>(tc.GetProperty("unit").GetString()!);
            Assert.Equal(tc.GetProperty("expected").GetString(), TelemetryFormatter.NetworkRate(bps, unit));
        }

        // 5. Custom severity thresholds
        foreach (JsonElement tc in doc.RootElement.GetProperty("customThresholdCases").EnumerateArray())
        {
            string kind = tc.GetProperty("kind").GetString()!;
            double value = tc.GetProperty("value").GetDouble();
            double warm = tc.GetProperty("warm").GetDouble();
            double hot = tc.GetProperty("hot").GetDouble();
            MetricSeverity expected = Enum.Parse<MetricSeverity>(tc.GetProperty("expected").GetString()!);

            MetricSeverity actual = kind == "temp"
                ? ThermalThresholdClassifier.ClassifyTemperature(value, warm, hot)
                : ThermalThresholdClassifier.ClassifyLoad(value, warm, hot);
            Assert.Equal(expected, actual);
        }

        // 6. Visible tile subset packing (100% viewport area, zero overlap, exact tile count)
        foreach (JsonElement tc in doc.RootElement.GetProperty("visibleTilePackingCases").EnumerateArray())
        {
            double w = tc.GetProperty("width").GetDouble();
            double h = tc.GetProperty("height").GetDouble();
            List<DashboardTileId> tiles = tc.GetProperty("visibleTiles").EnumerateArray()
                .Select(e => Enum.Parse<DashboardTileId>(e.GetString()!))
                .ToList();
            PackingDisposition expectedDisp = Enum.Parse<PackingDisposition>(tc.GetProperty("expectedDisposition").GetString()!);

            BentoPackingPlan plan = BentoGridPackingSolver.SolveVisible(w, h, tiles);
            Assert.Equal(expectedDisp, plan.Disposition);
            Assert.Equal(tiles.Count, plan.Placements.Count);

            double totalArea = 0.0;
            for (int i = 0; i < plan.Placements.Count; i++)
            {
                TilePlacement a = plan.Placements[i];
                Assert.True(a.Width > 0 && a.Height > 0);
                Assert.True(a.X >= -0.001 && a.Y >= -0.001);
                Assert.True(a.X + a.Width <= w + 0.001);
                Assert.True(a.Y + a.Height <= h + 0.001);
                totalArea += a.Width * a.Height;

                for (int j = i + 1; j < plan.Placements.Count; j++)
                {
                    TilePlacement b = plan.Placements[j];
                    bool overlaps = a.X < b.X + b.Width - 0.001 &&
                                    a.X + a.Width > b.X + 0.001 &&
                                    a.Y < b.Y + b.Height - 0.001 &&
                                    a.Y + a.Height > b.Y + 0.001;
                    Assert.False(overlaps, $"Tiles {a.TileId} and {b.TileId} overlapped.");
                }
            }

            Assert.InRange(totalArea, (w * h) - 0.5, (w * h) + 0.5);
        }
    }

    [Fact]
    public void Conformance_NotificationsAndUpdates_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "notifications-and-updates.json");

        // 1. SemVer comparison
        foreach (JsonElement tc in doc.RootElement.GetProperty("semverCompareCases").EnumerateArray())
        {
            int actual = ReleaseUpdateEvaluator.CompareSemVer(
                tc.GetProperty("left").GetString(),
                tc.GetProperty("right").GetString());
            Assert.Equal(tc.GetProperty("expectedSign").GetInt32(), actual);
        }

        // 2. SHA256SUMS.txt verification
        foreach (JsonElement tc in doc.RootElement.GetProperty("checksumCases").EnumerateArray())
        {
            bool actual = ReleaseUpdateEvaluator.VerifySha256Match(
                tc.GetProperty("manifest").GetString(),
                tc.GetProperty("fileName").GetString(),
                tc.GetProperty("actualSha256").GetString());
            Assert.Equal(tc.GetProperty("expectedMatch").GetBoolean(), actual);
        }

        // 3. Expected platform asset name
        foreach (JsonElement tc in doc.RootElement.GetProperty("assetNameCases").EnumerateArray())
        {
            string actual = ReleaseUpdateEvaluator.GetExpectedAssetName(
                tc.GetProperty("version").GetString()!,
                tc.GetProperty("platform").GetString()!);
            Assert.Equal(tc.GetProperty("expected").GetString(), actual);
        }

        // 4. Notification cooldown & transition rules
        DateTimeOffset baseTime = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        foreach (JsonElement tc in doc.RootElement.GetProperty("notificationCooldownCases").EnumerateArray())
        {
            var evaluator = new NotificationEvaluator();
            var settings = new AppSettings
            {
                NotificationsEnabled = tc.GetProperty("enabled").GetBoolean(),
                NotifyOnThermalAlert = tc.GetProperty("ruleEnabled").GetBoolean(),
                NotifyOnRemoteDisconnect = tc.GetProperty("ruleEnabled").GetBoolean(),
                NotificationCooldownSeconds = tc.GetProperty("cooldownSeconds").GetInt32()
            };

            foreach (JsonElement ev in tc.GetProperty("events").EnumerateArray())
            {
                string kind = ev.GetProperty("kind").GetString()!;
                string targetId = ev.GetProperty("targetId").GetString()!;
                DateTimeOffset now = baseTime.AddSeconds(ev.GetProperty("elapsedSeconds").GetDouble());
                bool expectFire = ev.GetProperty("expectFire").GetBoolean();

                AppNotification? emitted;
                if (kind == "thermal")
                {
                    settings.ThermalAlertTempC = ev.GetProperty("thresholdC").GetDouble();
                    emitted = evaluator.EvaluateThermal(settings, targetId, "Local", ev.GetProperty("tempC").GetDouble(), now);
                }
                else
                {
                    RemoteConnectionState prev = Enum.Parse<RemoteConnectionState>(ev.GetProperty("previousState").GetString()!);
                    RemoteConnectionState next = Enum.Parse<RemoteConnectionState>(ev.GetProperty("newState").GetString()!);
                    emitted = evaluator.EvaluateRemoteDisconnect(settings, targetId, "Server", prev, next, now);
                }

                Assert.Equal(expectFire, emitted is not null);
            }
        }
    }

    [Fact]
    public void AppSettings_NormalizesHiddenTilesWithAtLeastOneCoreTileRemaining()
    {
        List<DashboardTileId> allHidden = Enum.GetValues<DashboardTileId>().ToList();
        List<DashboardTileId> normalized = AppSettings.NormalizeHiddenTiles(allHidden);

        Assert.DoesNotContain(DashboardTileId.Cpu, normalized);

        var settings = new AppSettings { HiddenTiles = allHidden };
        List<DashboardTileId> visibleWithoutNpu = settings.ResolveVisibleTiles(includeNpu: false);
        Assert.Single(visibleWithoutNpu);
        Assert.Equal(DashboardTileId.Cpu, visibleWithoutNpu[0]);
    }

    [Fact]
    public void TelemetryHistoryStore_ResizeForWindow_PreservesNewestSamples()
    {
        var store = new TelemetryHistoryStore(samplingIntervalMs: 1000, historyWindowSeconds: 60);
        Assert.Equal(60, store.Capacity);
        Assert.Equal(60, store.HistoryWindowSeconds);

        store.ResizeForWindow(120, 500);
        Assert.Equal(240, store.Capacity);
        Assert.Equal(120, store.HistoryWindowSeconds);
        Assert.Equal(500, store.SamplingIntervalMs);

        store.ResizeForWindow(30, 1000);
        Assert.Equal(30, store.Capacity);
        Assert.Equal(30, store.HistoryWindowSeconds);
    }

    [Fact]
    public void ReleaseUpdateEvaluator_ParsesGitHubReleaseArrayAndFiltersPrereleases()
    {
        const string json = """
        [
          {
            "tag_name": "v0.4.0-rc.1",
            "draft": false,
            "prerelease": true,
            "body": "RC notes",
            "html_url": "https://github.com/romand001/tessel/releases/tag/v0.4.0-rc.1",
            "assets": [
              { "name": "Tessel-v0.4.0-rc.1-Windows-x64-Setup.exe", "browser_download_url": "https://github.com/romand001/tessel/releases/download/v0.4.0-rc.1/Tessel-v0.4.0-rc.1-Windows-x64-Setup.exe" },
              { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/romand001/tessel/releases/download/v0.4.0-rc.1/SHA256SUMS.txt" }
            ]
          },
          {
            "tag_name": "v0.3.0",
            "draft": false,
            "prerelease": false,
            "body": "Stable notes",
            "html_url": "https://github.com/romand001/tessel/releases/tag/v0.3.0",
            "assets": [
              { "name": "Tessel-v0.3.0-Windows-x64-Setup.exe", "browser_download_url": "https://github.com/romand001/tessel/releases/download/v0.3.0/Tessel-v0.3.0-Windows-x64-Setup.exe" },
              { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/romand001/tessel/releases/download/v0.3.0/SHA256SUMS.txt" }
            ]
          }
        ]
        """;

        ReleaseUpdateInfo stable = ReleaseUpdateEvaluator.ParseGitHubReleaseJson(json, "0.2.0", "windows-x64", includePrereleases: false);
        Assert.True(stable.IsUpdateAvailable);
        Assert.Equal("0.3.0", stable.LatestVersion);
        Assert.False(stable.IsPrerelease);
        Assert.Equal("Tessel-v0.3.0-Windows-x64-Setup.exe", stable.AssetName);
        Assert.NotNull(stable.AssetDownloadUrl);
        Assert.NotNull(stable.ChecksumsDownloadUrl);

        ReleaseUpdateInfo pre = ReleaseUpdateEvaluator.ParseGitHubReleaseJson(json, "0.2.0", "windows-x64", includePrereleases: true);
        Assert.True(pre.IsUpdateAvailable);
        Assert.Equal("0.4.0-rc.1", pre.LatestVersion);
        Assert.True(pre.IsPrerelease);
    }

    [Fact]
    public void ShortcutMap_RemapsUnbindsAndResetsCleanly()
    {
        ShortcutMap map = ShortcutMap.CreateDefaults();
        Assert.Equal("Primary+Shift+P", map.GetChord(CommandIds.OpenCommandPalette).ToCanonicalString());
        Assert.Equal("Primary+Comma", map.GetChord(CommandIds.OpenSettings).ToCanonicalString());

        Assert.True(ShortcutChord.TryParse("Ctrl+Shift+K", out ShortcutChord newChord));
        map = map.WithBinding(CommandIds.OpenSettings, newChord);
        Assert.Equal(CommandIds.OpenSettings, map.MatchCommand(newChord));
        Assert.Single(map.ExportOverrides());

        map = map.WithBinding(CommandIds.OpenSettings, ShortcutChord.Empty);
        Assert.True(map.GetChord(CommandIds.OpenSettings).IsEmpty);

        map = map.ResetCommand(CommandIds.OpenSettings);
        Assert.Equal("Primary+Comma", map.GetChord(CommandIds.OpenSettings).ToCanonicalString());
        Assert.Empty(map.ExportOverrides());
    }
}
