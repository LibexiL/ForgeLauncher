using System.Diagnostics;
using ForgeLauncher.Core.Models;

namespace ForgeLauncher.Steam;

public sealed record ModSyncProgress(
    string Stage,
    int ReadyCount,
    int TotalCount,
    long DownloadedBytes,
    long TotalBytes,
    string? CurrentMod)
{
    public double Fraction =>
        TotalBytes > 0 ? Math.Clamp(DownloadedBytes / (double)TotalBytes, 0, 1)
        : TotalCount > 0 ? ReadyCount / (double)TotalCount
        : 1;
}

public sealed record ModSyncResult(
    IReadOnlyDictionary<ulong, string> Directories,
    IReadOnlyList<ModRef> Failed,
    string? Error)
{
    public bool Success => Failed.Count == 0 && Error is null;
}

/// <summary>
/// Gets a server's mods onto disk and up to date: subscribe to missing ones, ask Steam to
/// check every one for updates (so a mod updated minutes ago is caught before joining), then
/// wait until Steam has finished downloading.
/// </summary>
public sealed class ModSyncService
{
    private readonly SteamService _steam;

    /// <summary>Give up if nothing moves for this long.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>After asking for update checks, wait at least this long so Steam can flag updates.</summary>
    public TimeSpan UpdateCheckGrace { get; init; } = TimeSpan.FromSeconds(2.5);

    public ModSyncService(SteamService steam) => _steam = steam;

    public async Task<ModSyncResult> EnsureModsAsync(
        IReadOnlyList<ModRef> mods,
        bool forceUpdateCheck,
        IProgress<ModSyncProgress>? progress,
        CancellationToken ct)
    {
        if (mods.Count == 0)
            return new ModSyncResult(new Dictionary<ulong, string>(), [], null);

        if (!_steam.TryConnect())
            return new ModSyncResult(new Dictionary<ulong, string>(), mods, _steam.LastError ?? "Steam isn't available.");

        var names = mods.ToDictionary(m => m.WorkshopId, m => m.Name);
        var ids = names.Keys.ToList();

        // 1. Subscribe to anything missing.
        var toSubscribe = ids.Where(id => !_steam.GetState(id).Subscribed).ToList();
        var subscribed = 0;
        foreach (var id in toSubscribe)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ModSyncProgress("Subscribing", subscribed, toSubscribe.Count, 0, 0, names[id]));
            await _steam.SubscribeAsync(id).ConfigureAwait(false);
            subscribed++;
        }

        // 2. Ask Steam to download / re-check.
        var started = Stopwatch.StartNew();
        foreach (var id in ids)
        {
            var state = _steam.GetState(id);
            if (forceUpdateCheck || !state.Ready)
                _steam.RequestDownload(id, highPriority: true);
        }

        // 3. Wait until everything is ready.
        long lastBytes = -1;
        var lastReady = -1;
        var lastMovement = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var states = ids.Select(_steam.GetState).ToList();
            var ready = states.Count(s => s.Ready);
            var busy = states.Where(s => !s.Ready).ToList();
            var downloaded = busy.Sum(s => s.DownloadedBytes);
            var total = busy.Sum(s => s.TotalBytes);
            var current = busy.FirstOrDefault(s => s.Downloading) ?? busy.FirstOrDefault();

            progress?.Report(new ModSyncProgress(
                busy.Count == 0 ? "Checking for updates" : "Downloading",
                ready, ids.Count, downloaded, total,
                current is null ? null : names.GetValueOrDefault(current.Id)));

            if (busy.Count == 0 && (!forceUpdateCheck || started.Elapsed >= UpdateCheckGrace))
            {
                var dirs = states.ToDictionary(s => s.Id, s => s.Directory!);
                return new ModSyncResult(dirs, [], null);
            }

            if (downloaded != lastBytes || ready != lastReady)
            {
                lastBytes = downloaded;
                lastReady = ready;
                lastMovement.Restart();
            }
            else if (lastMovement.Elapsed > StallTimeout)
            {
                var stuck = busy.Select(s => new ModRef(s.Id, names.GetValueOrDefault(s.Id) ?? s.Id.ToString())).ToList();
                return new ModSyncResult(
                    states.Where(s => s.Ready).ToDictionary(s => s.Id, s => s.Directory!),
                    stuck,
                    "Steam stopped downloading. Check your Steam downloads page, then try again.");
            }

            await Task.Delay(250, ct).ConfigureAwait(false);
        }
    }
}
