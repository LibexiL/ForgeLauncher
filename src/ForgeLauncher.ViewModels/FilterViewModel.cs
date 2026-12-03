using System.Collections.ObjectModel;
using System.Windows.Input;
using ForgeLauncher.Core.Filtering;

namespace ForgeLauncher.ViewModels;

/// <summary>The filter sidebar. Every change raises <see cref="Changed"/>; presets save/restore the lot.</summary>
public sealed class FilterViewModel : ObservableObject
{
    public const string AnyMap = "Any map";

    private readonly IUiServices _ui;
    private readonly Action _persist;
    private bool _suspend;

    private string _search = "";
    private string _map = AnyMap;
    private int _maxPing;
    private int _minPlayers;
    private int _maxPlayers;
    private PerspectiveFilter _perspective;
    private ServerKindFilter _kind;
    private TimeOfDayFilter _timeOfDay;
    private ModdedFilter _modded;
    private int _maxMods;
    private bool _hideFull;
    private bool _hideEmpty;
    private bool _hidePassworded;
    private bool _hideWrongVersion;
    private string _requiredMods = "";
    private string _excludedMods = "";
    private FilterPreset? _selectedPreset;

    public FilterViewModel(IUiServices ui, ServerFilter initial, List<FilterPreset> presets, Action persist)
    {
        _ui = ui;
        _persist = persist;
        Presets = new ObservableCollection<FilterPreset>(presets);
        Load(initial);

        ResetCommand = new RelayCommand(() => Load(new ServerFilter { HideWrongVersion = true }));
        SavePresetCommand = new RelayCommand(SavePreset);
        DeletePresetCommand = new RelayCommand(DeletePreset, () => SelectedPreset is not null);
    }

    public event Action? Changed;

    public ObservableCollection<string> Maps { get; } = new() { AnyMap };
    public ObservableCollection<FilterPreset> Presets { get; }

    public IReadOnlyList<Choice<PerspectiveFilter>> PerspectiveChoices { get; } =
    [
        new(PerspectiveFilter.Any, "1PP and 3PP"),
        new(PerspectiveFilter.FirstPerson, "1PP only"),
        new(PerspectiveFilter.ThirdPerson, "3PP only"),
    ];

    public IReadOnlyList<Choice<ServerKindFilter>> KindChoices { get; } =
    [
        new(ServerKindFilter.Any, "Official and community"),
        new(ServerKindFilter.Official, "Official only"),
        new(ServerKindFilter.Community, "Community only"),
    ];

    public IReadOnlyList<Choice<TimeOfDayFilter>> TimeChoices { get; } =
    [
        new(TimeOfDayFilter.Any, "Any time"),
        new(TimeOfDayFilter.Day, "Daytime"),
        new(TimeOfDayFilter.Night, "Night"),
    ];

    public IReadOnlyList<Choice<ModdedFilter>> ModdedChoices { get; } =
    [
        new(ModdedFilter.Any, "Modded and vanilla"),
        new(ModdedFilter.Vanilla, "Vanilla only"),
        new(ModdedFilter.Modded, "Modded only"),
    ];

    public ICommand ResetCommand { get; }
    public ICommand SavePresetCommand { get; }
    public RelayCommand DeletePresetCommand { get; }

    public string Search { get => _search; set => Update(ref _search, value ?? ""); }
    public string Map { get => _map; set => Update(ref _map, string.IsNullOrEmpty(value) ? AnyMap : value); }
    public int MaxPing { get => _maxPing; set => Update(ref _maxPing, Math.Max(0, value)); }
    public int MinPlayers { get => _minPlayers; set => Update(ref _minPlayers, Math.Max(0, value)); }
    public int MaxPlayers { get => _maxPlayers; set => Update(ref _maxPlayers, Math.Max(0, value)); }
    public PerspectiveFilter Perspective { get => _perspective; set => Update(ref _perspective, value); }
    public ServerKindFilter Kind { get => _kind; set => Update(ref _kind, value); }
    public TimeOfDayFilter TimeOfDay { get => _timeOfDay; set => Update(ref _timeOfDay, value); }
    public ModdedFilter Modded { get => _modded; set => Update(ref _modded, value); }
    public int MaxMods { get => _maxMods; set => Update(ref _maxMods, Math.Max(0, value)); }
    public bool HideFull { get => _hideFull; set => Update(ref _hideFull, value); }
    public bool HideEmpty { get => _hideEmpty; set => Update(ref _hideEmpty, value); }
    public bool HidePassworded { get => _hidePassworded; set => Update(ref _hidePassworded, value); }
    public bool HideWrongVersion { get => _hideWrongVersion; set => Update(ref _hideWrongVersion, value); }

    /// <summary>Comma-separated mod names or workshop IDs the server must have.</summary>
    public string RequiredMods { get => _requiredMods; set => Update(ref _requiredMods, value ?? ""); }

    /// <summary>Comma-separated mod names or workshop IDs the server must not have.</summary>
    public string ExcludedMods { get => _excludedMods; set => Update(ref _excludedMods, value ?? ""); }

    public FilterPreset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (!Set(ref _selectedPreset, value)) return;
            DeletePresetCommand.RaiseCanExecuteChanged();
            if (value is not null) Load(value.Filter);
        }
    }

    public ServerFilter Snapshot() => new()
    {
        Search = Search.Trim(),
        Map = Map == AnyMap ? null : Map,
        MaxPing = MaxPing,
        MinPlayers = MinPlayers,
        MaxPlayers = MaxPlayers,
        Perspective = Perspective,
        Kind = Kind,
        TimeOfDay = TimeOfDay,
        Modded = Modded,
        MaxMods = MaxMods,
        HideFull = HideFull,
        HideEmpty = HideEmpty,
        HidePassworded = HidePassworded,
        HideWrongVersion = HideWrongVersion,
        RequiredMods = ServerFilter.ParseModList(RequiredMods),
        ExcludedMods = ServerFilter.ParseModList(ExcludedMods),
    };

    public void SetMaps(IEnumerable<string> maps)
    {
        var current = Map;
        var sorted = maps.Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (current != AnyMap && !sorted.Contains(current, StringComparer.OrdinalIgnoreCase)) sorted.Add(current);

        _suspend = true;
        Maps.Clear();
        Maps.Add(AnyMap);
        foreach (var m in sorted) Maps.Add(m);
        _suspend = false;
        _map = current;
        OnPropertyChanged(nameof(Map));
    }

    /// <summary>Puts a whole filter into the sidebar with a single change notification.</summary>
    public void Load(ServerFilter f)
    {
        _suspend = true;
        Search = f.Search;
        Map = string.IsNullOrEmpty(f.Map) ? AnyMap : f.Map;
        if (!Maps.Contains(Map)) Maps.Add(Map);
        MaxPing = f.MaxPing;
        MinPlayers = f.MinPlayers;
        MaxPlayers = f.MaxPlayers;
        Perspective = f.Perspective;
        Kind = f.Kind;
        TimeOfDay = f.TimeOfDay;
        Modded = f.Modded;
        MaxMods = f.MaxMods;
        HideFull = f.HideFull;
        HideEmpty = f.HideEmpty;
        HidePassworded = f.HidePassworded;
        HideWrongVersion = f.HideWrongVersion;
        RequiredMods = string.Join(", ", f.RequiredMods);
        ExcludedMods = string.Join(", ", f.ExcludedMods);
        _suspend = false;
        RaiseChanged();
    }

    private void SavePreset()
    {
        var name = _ui.PromptText("Save filter preset", "Name for this preset:", SelectedPreset?.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();

        var existing = Presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Filter = Snapshot();
        }
        else
        {
            existing = new FilterPreset { Name = name, Filter = Snapshot() };
            Presets.Add(existing);
        }
        _selectedPreset = existing;
        OnPropertyChanged(nameof(SelectedPreset));
        DeletePresetCommand.RaiseCanExecuteChanged();
        _persist();
    }

    private void DeletePreset()
    {
        if (SelectedPreset is null) return;
        if (!_ui.Confirm("Delete preset", $"Delete the \"{SelectedPreset.Name}\" preset?")) return;
        Presets.Remove(SelectedPreset);
        _selectedPreset = null;
        OnPropertyChanged(nameof(SelectedPreset));
        DeletePresetCommand.RaiseCanExecuteChanged();
        _persist();
    }

    private void Update<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!Set(ref field, value, name)) return;
        if (!_suspend) RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke();
}
