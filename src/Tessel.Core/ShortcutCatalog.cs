namespace Tessel.Core;

/// <summary>
/// Platform-neutral keyboard shortcut chord using <c>Primary</c> (Ctrl on Windows, Cmd on macOS).
/// </summary>
public readonly record struct ShortcutChord(bool Primary, bool Alt, bool Shift, string Key)
{
    public static readonly ShortcutChord Empty = new(false, false, false, string.Empty);

    public bool IsEmpty => string.IsNullOrEmpty(Key);

    private static readonly HashSet<string> ValidKeys = new(StringComparer.Ordinal)
    {
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M",
        "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
        "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "Comma", "Period", "Slash", "Plus", "Minus",
        "Left", "Right", "Up", "Down", "Space", "Tab"
    };

    /// <summary>
    /// Parses a platform-neutral or OS-styled shortcut chord string into a canonical <see cref="ShortcutChord"/>.
    /// An empty string parses as <see cref="Empty"/> (unbound).
    /// </summary>
    public static bool TryParse(string? text, out ShortcutChord chord)
    {
        chord = Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        string[] rawParts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rawParts.Length == 0)
        {
            return true;
        }

        bool primary = false;
        bool alt = false;
        bool shift = false;
        string? key = null;

        for (int i = 0; i < rawParts.Length; i++)
        {
            string token = rawParts[i];
            if (token.Equals("Primary", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Cmd", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Command", StringComparison.OrdinalIgnoreCase) ||
                token == "⌘")
            {
                primary = true;
                continue;
            }

            if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Option", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Opt", StringComparison.OrdinalIgnoreCase) ||
                token == "⌥")
            {
                alt = true;
                continue;
            }

            if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
                token == "⇧")
            {
                shift = true;
                continue;
            }

            // Last non-modifier token must be a recognized canonical key
            if (key is not null)
            {
                return false;
            }

            string? normalizedKey = NormalizeKeyToken(token);
            if (normalizedKey is null)
            {
                return false;
            }

            key = normalizedKey;
        }

        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        // Single bare non-function keys without any modifier are rejected to avoid hijacking typing
        bool isFunctionKey = key.Length >= 2 && key[0] == 'F' && char.IsDigit(key[1]);
        if (!primary && !alt && !shift && !isFunctionKey)
        {
            return false;
        }

        chord = new ShortcutChord(primary, alt, shift, key);
        return true;
    }

    /// <summary>
    /// Normalizes key aliases (punctuation, arrows, case) to canonical token names.
    /// </summary>
    public static string? NormalizeKeyToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string t = token.Trim();
        string mapped = t.ToUpperInvariant() switch
        {
            "," or "COMMA" or "OEMCOMMA" => "Comma",
            "." or "PERIOD" or "OEMPERIOD" => "Period",
            "/" or "SLASH" or "OEMQUESTION" => "Slash",
            "+" or "=" or "PLUS" or "ADD" or "OEMPLUS" => "Plus",
            "-" or "MINUS" or "SUBTRACT" or "OEMMINUS" => "Minus",
            "LEFT" or "←" => "Left",
            "RIGHT" or "→" => "Right",
            "UP" or "↑" => "Up",
            "DOWN" or "↓" => "Down",
            "SPACE" => "Space",
            "TAB" => "Tab",
            var upper => upper
        };

        return ValidKeys.Contains(mapped) ? mapped : null;
    }

    /// <summary>
    /// Serializes this chord into canonical storage notation (e.g., <c>Primary+Shift+P</c>).
    /// </summary>
    public string ToCanonicalString()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var parts = new List<string>(4);
        if (Primary) parts.Add("Primary");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        parts.Add(Key);
        return string.Join('+', parts);
    }

    /// <summary>
    /// Formats this chord for Windows UI display (e.g., <c>Ctrl+Shift+P</c>, <c>Ctrl+,</c>, <c>Alt++</c>).
    /// </summary>
    public string FormatForWindows()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var parts = new List<string>(4);
        if (Primary) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        parts.Add(Key switch
        {
            "Comma" => ",",
            "Period" => ".",
            "Slash" => "/",
            "Plus" => "+",
            "Minus" => "-",
            _ => Key
        });
        return string.Join('+', parts);
    }

    /// <summary>
    /// Formats this chord for macOS UI display (e.g., <c>⌘⇧P</c>, <c>⌘,</c>, <c>⌥⇧↑</c>).
    /// </summary>
    public string FormatForMacOS()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        string mods = string.Concat(
            Primary ? "⌘" : string.Empty,
            Alt ? "⌥" : string.Empty,
            Shift ? "⇧" : string.Empty);

        string displayKey = Key switch
        {
            "Comma" => ",",
            "Period" => ".",
            "Slash" => "/",
            "Plus" => "+",
            "Minus" => "-",
            "Left" => "←",
            "Right" => "→",
            "Up" => "↑",
            "Down" => "↓",
            _ => Key
        };

        return mods + displayKey;
    }
}

/// <summary>
/// Manages effective keyboard shortcuts by layering user overrides on top of canonical command defaults,
/// with conflict detection and reverse lookup for global key dispatch.
/// </summary>
public sealed class ShortcutMap
{
    private readonly Dictionary<string, ShortcutChord> _effective;

    public ShortcutMap(IDictionary<string, string>? customOverrides = null)
    {
        _effective = new Dictionary<string, ShortcutChord>(StringComparer.Ordinal);
        foreach (CommandDefinition cmd in CommandPaletteEngine.Catalog)
        {
            if (ShortcutChord.TryParse(cmd.DefaultShortcut, out ShortcutChord def))
            {
                _effective[cmd.Id] = def;
            }
            else
            {
                _effective[cmd.Id] = ShortcutChord.Empty;
            }
        }

        if (customOverrides is not null)
        {
            foreach ((string id, string rawChord) in customOverrides)
            {
                if (!_effective.ContainsKey(id))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(rawChord))
                {
                    _effective[id] = ShortcutChord.Empty;
                }
                else if (ShortcutChord.TryParse(rawChord, out ShortcutChord parsed))
                {
                    _effective[id] = parsed;
                }
            }
        }
    }

    /// <summary>
    /// Returns the active shortcut chord for a command ID (or <see cref="ShortcutChord.Empty"/> if unbound).
    /// </summary>
    public ShortcutChord GetChord(string commandId)
    {
        return _effective.TryGetValue(commandId, out ShortcutChord chord) ? chord : ShortcutChord.Empty;
    }

    /// <summary>
    /// Checks whether assigning <paramref name="chord"/> to <paramref name="commandId"/> conflicts with another command.
    /// Returns the conflicting command ID, or <see langword="null"/> if free.
    /// </summary>
    public string? FindConflict(string commandId, ShortcutChord chord)
    {
        if (chord.IsEmpty)
        {
            return null;
        }

        foreach (CommandDefinition cmd in CommandPaletteEngine.Catalog)
        {
            if (string.Equals(cmd.Id, commandId, StringComparison.Ordinal))
            {
                continue;
            }

            if (_effective.TryGetValue(cmd.Id, out ShortcutChord existing) && existing == chord)
            {
                return cmd.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the command bound to the pressed <paramref name="chord"/>, if any.
    /// </summary>
    public string? MatchCommand(ShortcutChord chord)
    {
        if (chord.IsEmpty)
        {
            return null;
        }

        foreach (CommandDefinition cmd in CommandPaletteEngine.Catalog)
        {
            if (_effective.TryGetValue(cmd.Id, out ShortcutChord existing) && existing == chord)
            {
                return cmd.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// Produces a minimal persisted overrides dictionary containing only bindings that differ from defaults.
    /// </summary>
    public Dictionary<string, string> ExportOverrides()
    {
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (CommandDefinition cmd in CommandPaletteEngine.Catalog)
        {
            ShortcutChord.TryParse(cmd.DefaultShortcut, out ShortcutChord defaultChord);
            ShortcutChord current = GetChord(cmd.Id);
            if (current != defaultChord)
            {
                overrides[cmd.Id] = current.ToCanonicalString();
            }
        }

        return overrides;
    }

    /// <summary>
    /// Returns a new <see cref="ShortcutMap"/> with the specified command updated to <paramref name="chord"/>.
    /// </summary>
    public ShortcutMap WithBinding(string commandId, ShortcutChord chord)
    {
        Dictionary<string, string> overrides = ExportOverrides();
        if (CommandPaletteEngine.TryGetCommand(commandId, out CommandDefinition? cmd) && cmd is not null)
        {
            ShortcutChord.TryParse(cmd.DefaultShortcut, out ShortcutChord defaultChord);
            if (chord == defaultChord)
            {
                overrides.Remove(commandId);
            }
            else
            {
                overrides[commandId] = chord.ToCanonicalString();
            }
        }

        return new ShortcutMap(overrides);
    }

    /// <summary>
    /// Returns a new <see cref="ShortcutMap"/> with <paramref name="commandId"/> reset to its default chord.
    /// </summary>
    public ShortcutMap ResetCommand(string commandId)
    {
        Dictionary<string, string> overrides = ExportOverrides();
        overrides.Remove(commandId);
        return new ShortcutMap(overrides);
    }

    /// <summary>
    /// Returns a fresh <see cref="ShortcutMap"/> with all default bindings restored.
    /// </summary>
    public static ShortcutMap CreateDefaults() => new();
}
