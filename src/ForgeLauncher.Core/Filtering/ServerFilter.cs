using ForgeLauncher.Core.Models;

namespace ForgeLauncher.Core.Filtering;

public enum PerspectiveFilter { Any, FirstPerson, ThirdPerson }
public enum ServerKindFilter { Any, Official, Community }
public enum TimeOfDayFilter { Any, Day, Night }
public enum ModdedFilter { Any, Vanilla, Modded }

/// <summary>Facts that aren't on the server itself but that some filters need.</summary>
public sealed class FilterContext
{
    /// <summary>Installed game version (e.g. "1.28.160123"), if known.</summary>
    public string? GameVersion { get; init; }

    /// <summary>While pinging is still running, servers without a ping yet aren't hidden by the ping filter.</summary>
    public bool PingInProgress { get; init; }

    public static FilterContext Empty { get; } = new();
}

/// <summary>Every filter the server browser supports. Plain data, so presets can be saved as JSON.</summary>
public sealed class ServerFilter
{
    /// <summary>Space-separated words; each must appear in the name, map, a mod name or the address.</summary>
    public string Search { get; set; } = "";

    /// <summary>Exact map name, or null/empty for any.</summary>
    public string? Map { get; set; }

    /// <summary>Hide servers slower than this (ms). 0 = no limit.</summary>
    public int MaxPing { get; set; }

    public int MinPlayers { get; set; }

    /// <summary>0 = no limit.</summary>
    public int MaxPlayers { get; set; }

    public PerspectiveFilter Perspective { get; set; }
    public ServerKindFilter Kind { get; set; }
    public TimeOfDayFilter TimeOfDay { get; set; }
    public ModdedFilter Modded { get; set; }

    /// <summary>Hide servers needing more mods than this. 0 = no limit.</summary>
    public int MaxMods { get; set; }

    public bool HideFull { get; set; }
    public bool HideEmpty { get; set; }
    public bool HidePassworded { get; set; }
    public bool HideWrongVersion { get; set; }

    /// <summary>Server must run all of these. Each entry is a workshop ID or part of a mod name.</summary>
    public List<string> RequiredMods { get; set; } = new();

    /// <summary>Server must run none of these. Each entry is a workshop ID or part of a mod name.</summary>
    public List<string> ExcludedMods { get; set; } = new();

    public ServerFilter Clone()
    {
        var copy = (ServerFilter)MemberwiseClone();
        copy.RequiredMods = new List<string>(RequiredMods);
        copy.ExcludedMods = new List<string>(ExcludedMods);
        return copy;
    }

    public bool Matches(ServerEntry s, FilterContext? context = null)
    {
        context ??= FilterContext.Empty;

        if (!string.IsNullOrEmpty(Map) && !string.Equals(s.Map, Map, StringComparison.OrdinalIgnoreCase))
            return false;

        if (MaxPing > 0)
        {
            if (s.Ping is { } ping)
            {
                if (ping > MaxPing) return false;
            }
            else if (!context.PingInProgress)
            {
                return false;
            }
        }

        if (MinPlayers > 0 && s.Players < MinPlayers) return false;
        if (MaxPlayers > 0 && s.Players > MaxPlayers) return false;
        if (HideFull && s.IsFull) return false;
        if (HideEmpty && s.Players == 0) return false;
        if (HidePassworded && s.Password) return false;

        switch (Perspective)
        {
            case PerspectiveFilter.FirstPerson when !s.FirstPersonOnly:
            case PerspectiveFilter.ThirdPerson when s.FirstPersonOnly:
                return false;
        }

        switch (Kind)
        {
            case ServerKindFilter.Official when !s.IsOfficial:
            case ServerKindFilter.Community when s.IsOfficial:
                return false;
        }

        if (TimeOfDay != TimeOfDayFilter.Any)
        {
            if (s.Hour is null) return false;
            if (TimeOfDay == TimeOfDayFilter.Night != s.IsNight) return false;
        }

        switch (Modded)
        {
            case ModdedFilter.Vanilla when s.IsModded:
            case ModdedFilter.Modded when !s.IsModded:
                return false;
        }

        if (MaxMods > 0 && s.Mods.Count > MaxMods) return false;

        if (HideWrongVersion && !VersionMatches(s.Version, context.GameVersion)) return false;

        foreach (var required in RequiredMods)
        {
            if (string.IsNullOrWhiteSpace(required)) continue;
            if (!s.Mods.Any(m => ModMatches(m, required))) return false;
        }

        foreach (var excluded in ExcludedMods)
        {
            if (string.IsNullOrWhiteSpace(excluded)) continue;
            if (s.Mods.Any(m => ModMatches(m, excluded))) return false;
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            foreach (var word in Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!SearchMatches(s, word)) return false;
            }
        }

        return true;
    }

    private static bool SearchMatches(ServerEntry s, string word)
    {
        const StringComparison ci = StringComparison.OrdinalIgnoreCase;
        return s.Name.Contains(word, ci)
               || s.Map.Contains(word, ci)
               || s.GameEndpoint.Contains(word, ci)
               || s.Key.Contains(word, ci)
               || s.Mods.Any(m => m.Name.Contains(word, ci));
    }

    public static bool ModMatches(ModRef mod, string term)
    {
        term = term.Trim().TrimStart('@');
        if (term.Length == 0) return false;
        if (ulong.TryParse(term, out var id)) return mod.WorkshopId == id;
        return mod.Name.TrimStart('@').Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Same major.minor counts as compatible; unknown versions never get hidden.</summary>
    public static bool VersionMatches(string? serverVersion, string? gameVersion)
    {
        if (string.IsNullOrWhiteSpace(serverVersion) || string.IsNullOrWhiteSpace(gameVersion)) return true;
        var a = MajorMinor(serverVersion);
        var b = MajorMinor(gameVersion);
        return a is null || b is null || a == b;
    }

    private static (int, int)? MajorMinor(string version)
    {
        var parts = version.Trim().Split('.');
        if (parts.Length < 2) return null;
        return int.TryParse(parts[0], out var major) && int.TryParse(parts[1], out var minor) ? (major, minor) : null;
    }

    /// <summary>Splits a comma/semicolon separated list of mod terms.</summary>
    public static List<string> ParseModList(string? text) =>
        (text ?? "")
            .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
}

public sealed class FilterPreset
{
    public string Name { get; set; } = "";
    public ServerFilter Filter { get; set; } = new();
}
