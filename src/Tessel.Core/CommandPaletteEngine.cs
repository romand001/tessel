namespace Tessel.Core;

/// <summary>
/// Stable command identifiers shared identically across Windows and macOS Command Palette &amp; Shortcut systems.
/// </summary>
public static class CommandIds
{
    public const string OpenCommandPalette = "app.open-command-palette";
    public const string OpenSettings = "app.open-settings";
    public const string SettingsGeneral = "settings.tab-general";
    public const string SettingsAppearance = "settings.tab-appearance";
    public const string SettingsTelemetry = "settings.tab-telemetry";
    public const string SettingsNotifications = "settings.tab-notifications";
    public const string SettingsShortcuts = "settings.tab-shortcuts";
    public const string SettingsUpdatesAbout = "settings.tab-updates";
    public const string ToggleAlwaysOnTop = "app.toggle-always-on-top";
    public const string CheckForUpdates = "app.check-updates";
    public const string RestartApp = "app.restart";
    public const string QuitApp = "app.quit";

    public const string OpenDeviceSelector = "nav.open-devices";
    public const string OpenProcessPicker = "nav.open-processes";
    public const string RefreshSensors = "nav.refresh-sensors";
    public const string CopySnapshot = "nav.copy-snapshot";
    public const string OpenSettingsFolder = "nav.open-settings-folder";

    public const string ToggleMaximizePane = "pane.toggle-maximize";
    public const string ClosePane = "pane.close";
    public const string ResetWorkspaceSinglePane = "pane.reset-single";
    public const string ResetWindowBounds = "window.reset-bounds";
    public const string FocusPaneLeft = "pane.focus-left";
    public const string FocusPaneRight = "pane.focus-right";
    public const string FocusPaneUp = "pane.focus-up";
    public const string FocusPaneDown = "pane.focus-down";
    public const string MovePaneLeft = "pane.move-left";
    public const string MovePaneRight = "pane.move-right";
    public const string MovePaneUp = "pane.move-up";
    public const string MovePaneDown = "pane.move-down";
    public const string ResizePaneGrow = "pane.resize-grow";
    public const string ResizePaneShrink = "pane.resize-shrink";

    public const string CadenceFast = "telemetry.cadence-500";
    public const string CadenceDefault = "telemetry.cadence-1000";
    public const string CadenceSlow = "telemetry.cadence-2000";
    public const string ToggleCoreDisplayMode = "telemetry.toggle-cores";
    public const string ToggleTemperatureUnit = "telemetry.toggle-temp-unit";
    public const string ClearHistory = "telemetry.clear-history";
    public const string TogglePausePolling = "telemetry.toggle-pause";

    public const string ThemeObsidianDark = "theme.obsidian-dark";
    public const string ThemeMidnightSlate = "theme.midnight-slate";
    public const string ThemeDaylightLight = "theme.daylight-light";
    public const string ThemeHighContrast = "theme.high-contrast";
}

/// <summary>
/// Canonical metadata for an executable Tessel command.
/// </summary>
public sealed record CommandDefinition(
    string Id,
    string Title,
    string Category,
    string Keywords,
    string DefaultShortcut,
    bool ShowInPalette = true,
    bool AllowShortcut = true);

/// <summary>
/// Pure deterministic Command Palette catalog, fuzzy matcher, and MRU history helper.
/// </summary>
public static class CommandPaletteEngine
{
    public const string CategorySettingsApp = "Settings & App";
    public const string CategoryNavigation = "Navigation & Tools";
    public const string CategoryWorkspace = "Workspace & Panes";
    public const string CategoryTelemetry = "Telemetry & Display";

    public static IReadOnlyList<CommandDefinition> Catalog { get; } =
    [
        // Settings & App
        new(CommandIds.OpenCommandPalette, "Open Command Palette", CategorySettingsApp, "palette commands search actions", "Primary+Shift+P", ShowInPalette: false, AllowShortcut: true),
        new(CommandIds.OpenSettings, "Open Settings", CategorySettingsApp, "preferences config customize options", "Primary+Comma"),
        new(CommandIds.SettingsGeneral, "Settings: General", CategorySettingsApp, "startup tray cadence reset preferences", ""),
        new(CommandIds.SettingsAppearance, "Settings: Appearance", CategorySettingsApp, "theme colors accent dark light scale sparkline heatmap", ""),
        new(CommandIds.SettingsTelemetry, "Settings: Telemetry", CategorySettingsApp, "units celsius fahrenheit network bits bytes history thresholds tiles", ""),
        new(CommandIds.SettingsNotifications, "Settings: Notifications", CategorySettingsApp, "alerts thermal disconnect updates cooldown toast", ""),
        new(CommandIds.SettingsShortcuts, "Settings: Shortcuts", CategorySettingsApp, "keybindings hotkeys keys remap", ""),
        new(CommandIds.SettingsUpdatesAbout, "Settings: Updates & About", CategorySettingsApp, "version release github download changelog", ""),
        new(CommandIds.ToggleAlwaysOnTop, "Toggle Always on Top", CategorySettingsApp, "pin float window topmost", "Primary+T"),
        new(CommandIds.CheckForUpdates, "Check for Updates", CategorySettingsApp, "github release version download upgrade", ""),
        new(CommandIds.RestartApp, "Restart Tessel", CategorySettingsApp, "relaunch reboot reload app", ""),
        new(CommandIds.QuitApp, "Quit Tessel", CategorySettingsApp, "exit close terminate app", ""),

        // Navigation & Tools
        new(CommandIds.OpenDeviceSelector, "Open Device Selector", CategoryNavigation, "remote server ssh lan mdns add pane pair", "Primary+N"),
        new(CommandIds.OpenProcessPicker, "Open Process Picker", CategoryNavigation, "processes tasks inspect pid cpu memory", "Primary+P"),
        new(CommandIds.RefreshSensors, "Refresh Local & Remote Sensors", CategoryNavigation, "sample poll reload hardware telemetry now", "F5"),
        new(CommandIds.CopySnapshot, "Copy System Telemetry Snapshot", CategoryNavigation, "clipboard diagnostics export json summary", ""),
        new(CommandIds.OpenSettingsFolder, "Open Settings File in Explorer / Finder", CategoryNavigation, "settings.json folder directory reveal", ""),

        // Workspace & Panes
        new(CommandIds.ToggleMaximizePane, "Toggle Maximize Focused Pane", CategoryWorkspace, "zoom expand restore split", "Primary+E"),
        new(CommandIds.ClosePane, "Close Focused Pane", CategoryWorkspace, "remove split window", "Primary+W"),
        new(CommandIds.ResetWorkspaceSinglePane, "Reset Workspace to Single Local Pane", CategoryWorkspace, "clear splits local only layout", ""),
        new(CommandIds.ResetWindowBounds, "Reset Window Size & Position", CategoryWorkspace, "center default 1240x780 geometry", ""),
        new(CommandIds.FocusPaneLeft, "Focus Pane: Left", CategoryWorkspace, "navigate split left", "Alt+Left"),
        new(CommandIds.FocusPaneRight, "Focus Pane: Right", CategoryWorkspace, "navigate split right", "Alt+Right"),
        new(CommandIds.FocusPaneUp, "Focus Pane: Up", CategoryWorkspace, "navigate split up", "Alt+Up"),
        new(CommandIds.FocusPaneDown, "Focus Pane: Down", CategoryWorkspace, "navigate split down", "Alt+Down"),
        new(CommandIds.MovePaneLeft, "Move Pane: Left", CategoryWorkspace, "swap structural split left", "Alt+Shift+Left", ShowInPalette: false),
        new(CommandIds.MovePaneRight, "Move Pane: Right", CategoryWorkspace, "swap structural split right", "Alt+Shift+Right", ShowInPalette: false),
        new(CommandIds.MovePaneUp, "Move Pane: Up", CategoryWorkspace, "swap structural split up", "Alt+Shift+Up", ShowInPalette: false),
        new(CommandIds.MovePaneDown, "Move Pane: Down", CategoryWorkspace, "swap structural split down", "Alt+Shift+Down", ShowInPalette: false),
        new(CommandIds.ResizePaneGrow, "Resize Focused Pane: Grow", CategoryWorkspace, "bigger wider taller split", "Alt+Plus", ShowInPalette: false),
        new(CommandIds.ResizePaneShrink, "Resize Focused Pane: Shrink", CategoryWorkspace, "smaller narrower split", "Alt+Minus", ShowInPalette: false),

        // Telemetry & Display
        new(CommandIds.CadenceFast, "Sampling Cadence: 0.5s (Fast)", CategoryTelemetry, "interval 500ms refresh rate poll", ""),
        new(CommandIds.CadenceDefault, "Sampling Cadence: 1s (Default)", CategoryTelemetry, "interval 1000ms refresh rate poll", ""),
        new(CommandIds.CadenceSlow, "Sampling Cadence: 2s (Slow)", CategoryTelemetry, "interval 2000ms refresh rate poll", ""),
        new(CommandIds.ToggleCoreDisplayMode, "Toggle CPU Cores: Physical / Logical", CategoryTelemetry, "threads smt hyperthreading silicon die", ""),
        new(CommandIds.ToggleTemperatureUnit, "Toggle Temperature Unit (°C / °F)", CategoryTelemetry, "celsius fahrenheit thermal unit", ""),
        new(CommandIds.ClearHistory, "Clear Telemetry History Graphs", CategoryTelemetry, "reset sparklines ring buffer clear", ""),
        new(CommandIds.TogglePausePolling, "Pause / Resume Live Polling", CategoryTelemetry, "freeze stop start live telemetry", ""),
        new(CommandIds.ThemeObsidianDark, "Switch Theme: Obsidian Dark", CategoryTelemetry, "appearance dark default palette", ""),
        new(CommandIds.ThemeMidnightSlate, "Switch Theme: Midnight Slate", CategoryTelemetry, "appearance dark blue navy palette", ""),
        new(CommandIds.ThemeDaylightLight, "Switch Theme: Daylight Light", CategoryTelemetry, "appearance light white bright palette", ""),
        new(CommandIds.ThemeHighContrast, "Switch Theme: High Contrast", CategoryTelemetry, "appearance accessibility black contrast palette", "")
    ];

    private static readonly Dictionary<string, CommandDefinition> CatalogById =
        Catalog.ToDictionary(c => c.Id, StringComparer.Ordinal);

    private static readonly List<CommandDefinition> PaletteCommands =
        Catalog.Where(c => c.ShowInPalette).ToList();

    public static bool IsKnownCommand(string? commandId) =>
        !string.IsNullOrWhiteSpace(commandId) && CatalogById.ContainsKey(commandId.Trim());

    public static bool TryGetCommand(string commandId, out CommandDefinition? definition) =>
        CatalogById.TryGetValue(commandId, out definition);

    /// <summary>
    /// Searches visible Command Palette commands deterministically with MRU boosting on empty or matched queries.
    /// </summary>
    public static IReadOnlyList<CommandDefinition> Search(string? query, IReadOnlyList<string>? recentCommandIds = null)
    {
        string normalizedQuery = (query ?? string.Empty).Trim().ToLowerInvariant();
        var recentRank = new Dictionary<string, int>(StringComparer.Ordinal);

        if (recentCommandIds is not null)
        {
            for (int i = 0; i < recentCommandIds.Count; i++)
            {
                string id = recentCommandIds[i];
                if (CatalogById.TryGetValue(id, out CommandDefinition? def) && def.ShowInPalette && !recentRank.ContainsKey(id))
                {
                    recentRank[id] = recentRank.Count;
                }
            }
        }

        // Empty query returns MRU commands first, followed by remaining commands in canonical order
        if (normalizedQuery.Length == 0)
        {
            var ordered = new List<CommandDefinition>(PaletteCommands.Count);
            if (recentRank.Count > 0)
            {
                foreach ((string id, int _) in recentRank.OrderBy(kv => kv.Value))
                {
                    ordered.Add(CatalogById[id]);
                }
            }

            foreach (CommandDefinition cmd in PaletteCommands)
            {
                if (!recentRank.ContainsKey(cmd.Id))
                {
                    ordered.Add(cmd);
                }
            }

            return ordered;
        }

        var scored = new List<(CommandDefinition Command, int Score, int CatalogIndex)>(PaletteCommands.Count);
        for (int i = 0; i < PaletteCommands.Count; i++)
        {
            CommandDefinition cmd = PaletteCommands[i];
            int titleScore = ScoreField(cmd.Title.ToLowerInvariant(), normalizedQuery);
            int keywordScore = (ScoreField(cmd.Keywords.ToLowerInvariant(), normalizedQuery) * 8) / 10;
            int categoryScore = (ScoreField(cmd.Category.ToLowerInvariant(), normalizedQuery) * 6) / 10;

            int best = Math.Max(titleScore, Math.Max(keywordScore, categoryScore));
            if (best <= 0)
            {
                continue;
            }

            if (recentRank.ContainsKey(cmd.Id))
            {
                best += 10;
            }

            scored.Add((cmd, best, i));
        }

        scored.Sort(static (a, b) =>
        {
            int cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : a.CatalogIndex.CompareTo(b.CatalogIndex);
        });

        var results = new List<CommandDefinition>(scored.Count);
        for (int i = 0; i < scored.Count; i++)
        {
            results.Add(scored[i].Command);
        }

        return results;
    }

    /// <summary>
    /// Prepends <paramref name="commandId"/> to the MRU history list, deduplicating and capping length.
    /// </summary>
    public static List<string> RecordRecent(IReadOnlyList<string>? existing, string commandId, int maxCount = AppSettings.MaxRecentCommands)
    {
        var list = new List<string>();
        if (IsKnownCommand(commandId))
        {
            list.Add(commandId);
        }

        if (existing is not null)
        {
            foreach (string id in existing)
            {
                if (list.Count >= maxCount)
                {
                    break;
                }

                if (IsKnownCommand(id) && !list.Contains(id, StringComparer.Ordinal))
                {
                    list.Add(id);
                }
            }
        }

        return list;
    }

    private static int ScoreField(string field, string query)
    {
        if (field.Length == 0 || query.Length == 0)
        {
            return 0;
        }

        if (string.Equals(field, query, StringComparison.Ordinal))
        {
            return 1000;
        }

        if (field.StartsWith(query, StringComparison.Ordinal))
        {
            return Math.Max(700, 800 - (field.Length - query.Length));
        }

        // Check word-prefix match across whitespace/punctuation boundaries
        int wordIndex = 0;
        for (int i = 0; i < field.Length; i++)
        {
            bool isWordStart = i == 0 || IsBoundary(field[i - 1]);
            if (isWordStart && !IsBoundary(field[i]))
            {
                if (field.AsSpan(i).StartsWith(query.AsSpan(), StringComparison.Ordinal))
                {
                    return Math.Max(550, 650 - (wordIndex * 10));
                }

                wordIndex++;
            }
        }

        int subIdx = field.IndexOf(query, StringComparison.Ordinal);
        if (subIdx >= 0)
        {
            return Math.Max(350, 500 - (subIdx * 2));
        }

        // Fuzzy subsequence scoring
        int qIdx = 0;
        int score = 200;
        int lastMatch = -1;

        for (int fIdx = 0; fIdx < field.Length && qIdx < query.Length; fIdx++)
        {
            if (field[fIdx] == query[qIdx])
            {
                if (fIdx == 0 || IsBoundary(field[fIdx - 1]))
                {
                    score += 25;
                }

                if (lastMatch >= 0)
                {
                    if (fIdx == lastMatch + 1)
                    {
                        score += 15;
                    }
                    else
                    {
                        score -= (fIdx - lastMatch - 1);
                    }
                }

                lastMatch = fIdx;
                qIdx++;
            }
        }

        return qIdx == query.Length ? Math.Max(1, score) : 0;
    }

    private static bool IsBoundary(char c) =>
        c is ' ' or ':' or '-' or '/' or '(' or ')' or '.' or '_';
}
