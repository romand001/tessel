using System.Collections.ObjectModel;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// Display row inside the Ctrl+Shift+P Command Palette modal.
/// </summary>
public sealed class CommandPaletteItemViewModel
{
    public CommandPaletteItemViewModel(CommandDefinition definition, string shortcutDisplay, bool isRecent)
    {
        Definition = definition;
        Id = definition.Id;
        Title = definition.Title;
        Category = definition.Category;
        ShortcutDisplay = shortcutDisplay;
        HasShortcut = !string.IsNullOrEmpty(shortcutDisplay);
        IsRecent = isRecent;
    }

    public CommandDefinition Definition { get; }
    public string Id { get; }
    public string Title { get; }
    public string Category { get; }
    public string ShortcutDisplay { get; }
    public bool HasShortcut { get; }
    public bool IsRecent { get; }
}

/// <summary>
/// ViewModel backing the Ctrl+Shift+P fuzzy-searchable Command Palette with MRU ranking.
/// </summary>
public sealed class CommandPaletteViewModel : ObservableObject
{
    private ShortcutMap _shortcutMap = ShortcutMap.CreateDefaults();
    private IReadOnlyList<string> _recentCommandIds = Array.Empty<string>();
    private string _searchText = string.Empty;
    private CommandPaletteItemViewModel? _selectedItem;

    public ObservableCollection<CommandPaletteItemViewModel> FilteredCommands { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RebuildResults();
            }
        }
    }

    public CommandPaletteItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    public bool HasResults => FilteredCommands.Count > 0;
    public bool IsEmpty => FilteredCommands.Count == 0;

    /// <summary>
    /// Resets search text and refreshes results using the active shortcut map and MRU list.
    /// </summary>
    public void ResetForOpen(ShortcutMap shortcutMap, IReadOnlyList<string> recentCommandIds)
    {
        _shortcutMap = shortcutMap ?? ShortcutMap.CreateDefaults();
        _recentCommandIds = recentCommandIds ?? Array.Empty<string>();
        _searchText = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        RebuildResults();
    }

    /// <summary>
    /// Refreshes displayed shortcut badges without clearing the current query.
    /// </summary>
    public void UpdateContext(ShortcutMap shortcutMap, IReadOnlyList<string> recentCommandIds)
    {
        _shortcutMap = shortcutMap ?? ShortcutMap.CreateDefaults();
        _recentCommandIds = recentCommandIds ?? Array.Empty<string>();
        RebuildResults();
    }

    /// <summary>
    /// Moves the highlighted command selection by <paramref name="delta"/> with wrap-around clamping.
    /// </summary>
    public void MoveSelection(int delta)
    {
        if (FilteredCommands.Count == 0)
        {
            SelectedItem = null;
            return;
        }

        int currentIdx = SelectedItem is not null ? FilteredCommands.IndexOf(SelectedItem) : -1;
        int nextIdx = currentIdx < 0
            ? (delta >= 0 ? 0 : FilteredCommands.Count - 1)
            : Math.Clamp(currentIdx + delta, 0, FilteredCommands.Count - 1);

        SelectedItem = FilteredCommands[nextIdx];
    }

    private void RebuildResults()
    {
        IReadOnlyList<CommandDefinition> matches = CommandPaletteEngine.Search(_searchText, _recentCommandIds);
        var recentSet = new HashSet<string>(_recentCommandIds, StringComparer.Ordinal);
        bool showRecentTag = string.IsNullOrWhiteSpace(_searchText);

        FilteredCommands.Clear();
        for (int i = 0; i < matches.Count; i++)
        {
            CommandDefinition def = matches[i];
            string shortcut = _shortcutMap.GetChord(def.Id).FormatForWindows();
            FilteredCommands.Add(new CommandPaletteItemViewModel(def, shortcut, showRecentTag && recentSet.Contains(def.Id)));
        }

        SelectedItem = FilteredCommands.Count > 0 ? FilteredCommands[0] : null;
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
