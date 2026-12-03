using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ForgeLauncher.Core.Game;

/// <summary>Finds Steam, the DayZ install and its version without needing the Steam API.</summary>
public static class DayZLocator
{
    public const string GameExe = "DayZ_x64.exe";
    public const string BattlEyeExe = "DayZ_BE.exe";

    public static bool IsDayZFolder(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, GameExe));

    /// <summary>Steam's install folder from the registry (Windows), or a common default.</summary>
    public static string? FindSteamPath()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                if (key?.GetValue("SteamPath") is string p && Directory.Exists(p))
                    return Path.GetFullPath(p);
            }
            catch (Exception)
            {
                // fall through to defaults
            }

            foreach (var candidate in new[]
                     {
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"),
                     })
            {
                if (Directory.Exists(candidate)) return candidate;
            }
            return null;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var candidate in new[] { ".local/share/Steam", ".steam/steam" })
        {
            var p = Path.Combine(home, candidate);
            if (Directory.Exists(p)) return p;
        }
        return null;
    }

    public static string? FindSteamExe()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                if (key?.GetValue("SteamExe") is string exe && File.Exists(exe)) return exe;
            }
            catch (Exception)
            {
            }
        }

        var steam = FindSteamPath();
        if (steam is null) return null;
        var path = Path.Combine(steam, OperatingSystem.IsWindows() ? "steam.exe" : "steam.sh");
        return File.Exists(path) ? path : null;
    }

    /// <summary>All Steam library folders listed in libraryfolders.vdf.</summary>
    public static IReadOnlyList<string> FindLibraryFolders(string steamPath)
    {
        var result = new List<string> { steamPath };
        var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) return result;

        try
        {
            result.AddRange(ParseLibraryPaths(File.ReadAllText(vdf)));
        }
        catch (IOException)
        {
        }

        return result
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Pulls every "path" value out of libraryfolders.vdf.</summary>
    public static IEnumerable<string> ParseLibraryPaths(string vdfText)
    {
        foreach (Match m in Regex.Matches(vdfText, "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase))
            yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    /// <summary>Looks through every Steam library for steamapps\common\DayZ.</summary>
    public static string? FindDayZ()
    {
        var steam = FindSteamPath();
        if (steam is null) return null;
        foreach (var lib in FindLibraryFolders(steam))
        {
            var candidate = Path.Combine(lib, "steamapps", "common", "DayZ");
            if (IsDayZFolder(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Game version from DayZ_x64.exe, like "1.28.160123". Null if unreadable.</summary>
    public static string? ReadGameVersion(string? dayzDir)
    {
        if (!IsDayZFolder(dayzDir)) return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(Path.Combine(dayzDir!, GameExe));
            if (!string.IsNullOrWhiteSpace(info.ProductVersion)) return info.ProductVersion.Trim();
            if (info.FileMajorPart > 0)
                return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
        }
        catch (Exception)
        {
        }
        return null;
    }

    public static bool IsDayZRunning() => FindDayZProcesses().Any();

    public static IEnumerable<Process> FindDayZProcesses() =>
        Process.GetProcessesByName("DayZ_x64").Concat(Process.GetProcessesByName("DayZ_BE"));
}
