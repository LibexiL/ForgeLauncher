namespace ForgeLauncher.Core.Models;

/// <summary>A Steam Workshop mod required by a server.</summary>
public sealed record ModRef(ulong WorkshopId, string Name)
{
    public string WorkshopUrl => $"https://steamcommunity.com/sharedfiles/filedetails/?id={WorkshopId}";
}

/// <summary>Where a server entry came from.</summary>
public enum ServerSource
{
    ServerList,
    Direct,
    Saved,
}

/// <summary>
/// One DayZ server. Identity is the IP + query port (that's what A2S talks to);
/// players join through the game port.
/// </summary>
public sealed class ServerEntry
{
    public required string Ip { get; init; }
    public required int QueryPort { get; init; }
    public int GamePort { get; set; }

    public string Name { get; set; } = "";
    public string Map { get; set; } = "";
    public int Players { get; set; }
    public int MaxPlayers { get; set; }
    public string Version { get; set; } = "";

    /// <summary>In-game time as "HH:mm", when the server reports it.</summary>
    public string? Time { get; set; }

    public bool Password { get; set; }
    public bool FirstPersonOnly { get; set; }
    public bool IsOfficial { get; set; }
    public bool BattlEye { get; set; }

    public List<ModRef> Mods { get; set; } = new();

    /// <summary>False when the mod list hasn't been fetched yet (e.g. a direct-connect server).</summary>
    public bool ModsKnown { get; set; }

    /// <summary>Round-trip time in milliseconds, or null if not pinged / unreachable.</summary>
    public int? Ping { get; set; }

    public ServerSource Source { get; set; } = ServerSource.ServerList;

    public string Key => MakeKey(Ip, QueryPort);
    public string GameEndpoint => $"{Ip}:{GamePort}";
    public bool IsModded => Mods.Count > 0;
    public bool IsFull => MaxPlayers > 0 && Players >= MaxPlayers;

    /// <summary>Hour of the in-game clock (0-23), or null if unknown.</summary>
    public int? Hour
    {
        get
        {
            if (string.IsNullOrEmpty(Time)) return null;
            var colon = Time.IndexOf(':');
            var hourText = colon > 0 ? Time[..colon] : Time;
            return int.TryParse(hourText, out var h) && h is >= 0 and < 24 ? h : null;
        }
    }

    public bool IsNight => Hour is { } h && (h < 6 || h > 18);

    public string BattleMetricsUrl =>
        $"https://www.battlemetrics.com/servers/dayz?q={Uri.EscapeDataString(GameEndpoint)}";

    public static string MakeKey(string ip, int queryPort) => $"{ip}:{queryPort}";
}
