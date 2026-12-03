using ForgeLauncher.Core.Models;
using ForgeLauncher.Core.Query;

namespace ForgeLauncher.ViewModels;

/// <summary>One row in the server grid. Wraps a ServerEntry and announces live ping/player changes.</summary>
public sealed class ServerRowViewModel : ObservableObject
{
    private bool _isFavorite;

    public ServerRowViewModel(ServerEntry entry, bool isFavorite)
    {
        Entry = entry;
        _isFavorite = isFavorite;
    }

    public ServerEntry Entry { get; private set; }

    public string Key => Entry.Key;
    public string Name => string.IsNullOrWhiteSpace(Entry.Name) ? Entry.GameEndpoint : Entry.Name;
    public string Map => Entry.Map;
    public string Address => Entry.GameEndpoint;
    public string Version => Entry.Version;
    public string Time => Entry.Time ?? "";
    public bool IsNight => Entry.IsNight;
    public bool Password => Entry.Password;
    public bool FirstPersonOnly => Entry.FirstPersonOnly;
    public bool IsOfficial => Entry.IsOfficial;
    public bool IsOffline => Entry.Source == ServerSource.Saved && Entry.Ping is null;

    public int Players => Entry.Players;
    public int MaxPlayers => Entry.MaxPlayers;
    public string PlayersText => Entry.MaxPlayers > 0 ? $"{Entry.Players}/{Entry.MaxPlayers}" : "-";

    /// <summary>Sorts unpinged servers last.</summary>
    public int PingSort => Entry.Ping ?? int.MaxValue;
    public string PingText => Entry.Ping is { } p ? p.ToString() : "-";

    public int ModCount => Entry.Mods.Count;
    public string ModsText => !Entry.ModsKnown ? "?" : Entry.Mods.Count == 0 ? "-" : Entry.Mods.Count.ToString();
    public string Perspective => Entry.FirstPersonOnly ? "1PP" : "3PP";

    public bool IsFavorite
    {
        get => _isFavorite;
        set => Set(ref _isFavorite, value);
    }

    /// <summary>Live update from a ping reply.</summary>
    public void ApplyPing(int pingMs, A2SInfo info)
    {
        Entry.Ping = pingMs;
        Entry.Players = info.Players;
        if (info.MaxPlayers > 0) Entry.MaxPlayers = info.MaxPlayers;

        var tags = DayZTags.Parse(info.Keywords);
        if (tags.Time is not null) Entry.Time = tags.Time;

        if (Entry.Source != ServerSource.ServerList)
        {
            // Saved/direct servers only know what A2S tells us.
            if (!string.IsNullOrWhiteSpace(info.Name)) Entry.Name = info.Name;
            if (!string.IsNullOrWhiteSpace(info.Map)) Entry.Map = info.Map;
            if (info.GamePort is { } gp) Entry.GamePort = gp;
            Entry.Password = info.Password;
            Entry.Version = info.Version;
            Entry.FirstPersonOnly = tags.FirstPersonOnly;
            Entry.BattlEye = tags.BattlEye;
            Entry.IsOfficial = !tags.PrivateHive;
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Map));
            OnPropertyChanged(nameof(Address));
            OnPropertyChanged(nameof(Version));
            OnPropertyChanged(nameof(Password));
            OnPropertyChanged(nameof(Perspective));
            OnPropertyChanged(nameof(IsOffline));
        }

        OnPropertyChanged(nameof(PingSort));
        OnPropertyChanged(nameof(PingText));
        OnPropertyChanged(nameof(Players));
        OnPropertyChanged(nameof(MaxPlayers));
        OnPropertyChanged(nameof(PlayersText));
        OnPropertyChanged(nameof(Time));
        OnPropertyChanged(nameof(IsNight));
    }

    public void NotifyModsChanged()
    {
        OnPropertyChanged(nameof(ModCount));
        OnPropertyChanged(nameof(ModsText));
    }
}
