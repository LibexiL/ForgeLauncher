using ForgeLauncher.Core.Filtering;
using ForgeLauncher.Core.Launch;
using ForgeLauncher.Core.Sources;

namespace ForgeLauncher.Core.Storage;

public enum AppTheme { Dark, Light, System }

public sealed class SavedServer
{
    public string Ip { get; set; } = "";
    public int QueryPort { get; set; }
    public int GamePort { get; set; }
    public string Name { get; set; } = "";
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;

    public string Key => Models.ServerEntry.MakeKey(Ip, QueryPort);
}

public sealed class AppSettings
{
    public const int MaxHistory = 50;

    public int SchemaVersion { get; set; } = 1;

    /// <summary>DayZ install folder. Null = auto-detect.</summary>
    public string? DayZPath { get; set; }

    public LaunchSettings Launch { get; set; } = new();
    public ServerFilter Filter { get; set; } = new() { HideWrongVersion = true };
    public List<FilterPreset> Presets { get; set; } = new();

    public List<SavedServer> Favorites { get; set; } = new();

    /// <summary>Most recent first.</summary>
    public List<SavedServer> History { get; set; } = new();

    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Ask Steam to re-check every server mod before joining, so updates land before you connect.</summary>
    public bool ForceModUpdateCheck { get; set; } = true;

    public bool MinimizeOnLaunch { get; set; } = true;

    /// <summary>Remove old !forge mod links that no favorite or recent server uses.</summary>
    public bool PruneUnusedLinks { get; set; } = true;

    public string ServerListUrl { get; set; } = DzsaServerSource.DefaultUrl;
    public int PingRatePerSecond { get; set; } = 400;

    public bool IsFavorite(string key) => Favorites.Any(f => f.Key == key);

    public void ToggleFavorite(SavedServer server)
    {
        var existing = Favorites.FindIndex(f => f.Key == server.Key);
        if (existing >= 0) Favorites.RemoveAt(existing);
        else Favorites.Add(server);
    }

    public void AddHistory(SavedServer server)
    {
        History.RemoveAll(h => h.Key == server.Key);
        server.SavedUtc = DateTime.UtcNow;
        History.Insert(0, server);
        if (History.Count > MaxHistory) History.RemoveRange(MaxHistory, History.Count - MaxHistory);
    }
}
