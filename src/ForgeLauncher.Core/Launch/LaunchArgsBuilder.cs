using System.Text;

namespace ForgeLauncher.Core.Launch;

public static class LaunchArgsBuilder
{
    public const uint DayZAppId = 221100;

    /// <summary>Game arguments (without the executable).</summary>
    /// <param name="modPaths">Mod folder paths relative to the DayZ folder, e.g. "!forge\@1559212036".</param>
    public static List<string> BuildGameArgs(LaunchSettings settings, ConnectTarget? target, IReadOnlyList<string> modPaths)
    {
        var args = new List<string>();

        if (target is not null)
        {
            args.Add($"-connect={target.Ip}");
            args.Add($"-port={target.GamePort}");
            if (!string.IsNullOrEmpty(target.Password))
                args.Add($"-password={target.Password}");
        }

        if (!string.IsNullOrWhiteSpace(settings.ProfileName))
            args.Add($"-name={settings.ProfileName.Trim()}");

        if (modPaths.Count > 0)
            args.Add("-mod=" + string.Join(';', modPaths));

        if (settings.NoSplash) args.Add("-nosplash");
        if (settings.SkipIntro) args.Add("-skipIntro");
        if (settings.WorldEmpty) args.Add("-world=empty");
        if (settings.NoPause) args.Add("-noPause");
        if (settings.Windowed) args.Add("-window");
        if (settings.CpuCount > 0) args.Add($"-cpuCount={settings.CpuCount}");
        if (settings.ExThreads > 0) args.Add($"-exThreads={settings.ExThreads}");
        if (settings.MaxMem > 0) args.Add($"-maxMem={settings.MaxMem}");

        args.AddRange(SplitCommandLine(settings.CustomArgs));
        return args;
    }

    /// <summary>Arguments for steam.exe: -applaunch 221100 -nolauncher ...game args.</summary>
    public static List<string> BuildSteamArgs(IEnumerable<string> gameArgs)
    {
        var args = new List<string> { "-applaunch", DayZAppId.ToString(), "-nolauncher" };
        args.AddRange(gameArgs);
        return args;
    }

    /// <summary>Arguments for DayZ_BE.exe: BattlEye prefix then game args.</summary>
    public static List<string> BuildDirectArgs(LaunchSettings settings, IEnumerable<string> gameArgs)
    {
        var args = SplitCommandLine(settings.BattlEyeArgs);
        args.AddRange(gameArgs);
        return args;
    }

    /// <summary>Joins arguments into a Windows command line, quoting where needed.</summary>
    public static string ToCommandLine(IEnumerable<string> args) => string.Join(' ', args.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;

        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                sb.Append('\\', backslashes).Append(c);
            }
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }

    /// <summary>Splits user-typed args, honouring double quotes.</summary>
    public static List<string> SplitCommandLine(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken) result.Add(current.ToString());
                current.Clear();
                hasToken = false;
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }
        if (hasToken) result.Add(current.ToString());
        return result;
    }
}
