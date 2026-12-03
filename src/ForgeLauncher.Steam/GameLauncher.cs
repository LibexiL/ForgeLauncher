using System.Diagnostics;
using ForgeLauncher.Core.Game;
using ForgeLauncher.Core.Launch;
using ForgeLauncher.Core.Models;
using ForgeLauncher.Core.Storage;

namespace ForgeLauncher.Steam;

public sealed record LaunchOutcome(bool Success, string Message, string? CommandLine = null);

/// <summary>Ties it together: mods ready -> linked into the DayZ folder -> DayZ started with the right args.</summary>
public sealed class GameLauncher
{
    private readonly SteamService _steam;
    private readonly ModSyncService _sync;

    public GameLauncher(SteamService steam, ModSyncService sync)
    {
        _steam = steam;
        _sync = sync;
    }

    public async Task<LaunchOutcome> JoinAsync(
        ServerEntry server,
        string? password,
        AppSettings settings,
        string dayzDir,
        IProgress<ModSyncProgress>? progress,
        CancellationToken ct)
    {
        if (!DayZLocator.IsDayZFolder(dayzDir))
            return new LaunchOutcome(false, "DayZ folder not found. Set it in Settings.");

        var sync = await _sync.EnsureModsAsync(server.Mods, settings.ForceModUpdateCheck, progress, ct).ConfigureAwait(false);
        if (!sync.Success)
        {
            var failed = sync.Failed.Count > 0 ? " Mods: " + string.Join(", ", sync.Failed.Select(m => m.Name)) : "";
            return new LaunchOutcome(false, (sync.Error ?? "Some mods couldn't be downloaded.") + failed);
        }

        List<string> modPaths;
        try
        {
            modPaths = LinkMods(dayzDir, server.Mods, sync.Directories, settings.PruneUnusedLinks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LaunchOutcome(false, $"Couldn't prepare mod folders: {ex.Message}");
        }

        progress?.Report(new ModSyncProgress("Starting DayZ", server.Mods.Count, server.Mods.Count, 0, 0, null));
        var target = new ConnectTarget(server.Ip, server.GamePort, password);
        return Launch(settings.Launch, dayzDir, target, modPaths);
    }

    /// <summary>Main menu with the given mods loaded (no server).</summary>
    public async Task<LaunchOutcome> LaunchModdedAsync(
        IReadOnlyList<ModRef> mods,
        AppSettings settings,
        string dayzDir,
        IProgress<ModSyncProgress>? progress,
        CancellationToken ct)
    {
        var fake = new ServerEntry { Ip = "", QueryPort = 0, Mods = mods.ToList() };
        var sync = await _sync.EnsureModsAsync(fake.Mods, settings.ForceModUpdateCheck, progress, ct).ConfigureAwait(false);
        if (!sync.Success) return new LaunchOutcome(false, sync.Error ?? "Some mods couldn't be downloaded.");
        var paths = LinkMods(dayzDir, fake.Mods, sync.Directories, prune: false);
        return Launch(settings.Launch, dayzDir, null, paths);
    }

    private static List<string> LinkMods(string dayzDir, IReadOnlyList<ModRef> mods, IReadOnlyDictionary<ulong, string> dirs, bool prune)
    {
        var linker = new ModLinker(dayzDir);
        var paths = mods.Select(m => linker.EnsureLink(m.WorkshopId, dirs[m.WorkshopId])).ToList();
        if (prune) linker.Prune(mods.Select(m => m.WorkshopId).ToHashSet());
        else linker.Prune();
        return paths;
    }

    public LaunchOutcome Launch(LaunchSettings launch, string dayzDir, ConnectTarget? target, IReadOnlyList<string> modPaths)
    {
        var gameArgs = LaunchArgsBuilder.BuildGameArgs(launch, target, modPaths);

        try
        {
            if (launch.Method == LaunchMethod.Steam)
            {
                var steamExe = DayZLocator.FindSteamExe();
                if (steamExe is null)
                    return new LaunchOutcome(false, "Couldn't find steam.exe. Switch the launch method to Direct in Settings.");

                // While we're registered with Steam as DayZ, Steam may think DayZ is already running.
                _steam.Disconnect();

                var args = LaunchArgsBuilder.BuildSteamArgs(gameArgs);
                Start(steamExe, args, Path.GetDirectoryName(steamExe)!, null);
                return new LaunchOutcome(true, "DayZ is starting through Steam.", LaunchArgsBuilder.ToCommandLine(args));
            }
            else
            {
                var be = Path.Combine(dayzDir, DayZLocator.BattlEyeExe);
                if (!File.Exists(be))
                    return new LaunchOutcome(false, $"{DayZLocator.BattlEyeExe} is missing. Verify DayZ's files in Steam.");

                var args = LaunchArgsBuilder.BuildDirectArgs(launch, gameArgs);
                Start(be, args, dayzDir, new Dictionary<string, string>
                {
                    ["SteamAppId"] = LaunchArgsBuilder.DayZAppId.ToString(),
                    ["SteamGameId"] = LaunchArgsBuilder.DayZAppId.ToString(),
                });
                return new LaunchOutcome(true, "DayZ is starting.", LaunchArgsBuilder.ToCommandLine(args));
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new LaunchOutcome(false, $"Couldn't start DayZ: {ex.Message}");
        }
    }

    private static void Start(string exe, IEnumerable<string> args, string workingDir, IDictionary<string, string>? env)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDir,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null)
            foreach (var (k, v) in env) psi.Environment[k] = v;
        Process.Start(psi)?.Dispose();
    }
}
