using Steamworks;
using Steamworks.Data;
using Steamworks.Ugc;

namespace ForgeLauncher.Steam;

public sealed record WorkshopItemState(
    ulong Id,
    bool Subscribed,
    bool Installed,
    bool Downloading,
    bool DownloadPending,
    bool NeedsUpdate,
    string? Directory,
    long SizeBytes,
    long DownloadedBytes,
    long TotalBytes)
{
    /// <summary>On disk, current, and Steam isn't touching it.</summary>
    public bool Ready => Installed && !NeedsUpdate && !Downloading && !DownloadPending
                         && !string.IsNullOrEmpty(Directory) && System.IO.Directory.Exists(Directory);
}

public sealed record WorkshopItemInfo(ulong Id, string Title, DateTime UpdatedUtc, string? PreviewUrl);

/// <summary>
/// Thin wrapper over Facepunch.Steamworks for what ForgeLauncher needs: the DayZ folder and
/// Workshop subscribe/download state. The launcher registers with Steam as DayZ (221100),
/// the same way DZSA does, so Workshop calls apply to DayZ's mods.
/// </summary>
public sealed class SteamService : IDisposable
{
    public const uint DayZAppId = 221100;
    private const int QueryPageSize = 50;

    private readonly object _gate = new();

    public bool IsConnected => SteamClient.IsValid;
    public string? PersonaName { get; private set; }
    public string? LastError { get; private set; }

    public event Action? ConnectionChanged;

    public bool TryConnect()
    {
        lock (_gate)
        {
            if (SteamClient.IsValid) return true;
            try
            {
                SteamClient.Init(DayZAppId, asyncCallbacks: true);
                PersonaName = SteamClient.Name;
                LastError = null;
            }
            catch (DllNotFoundException)
            {
                LastError = "steam_api64.dll is missing next to ForgeLauncher.exe. Reinstall the launcher.";
                return false;
            }
            catch (Exception ex)
            {
                LastError = ex.Message.Contains("NoSteamClient", StringComparison.OrdinalIgnoreCase)
                    ? "Steam isn't running. Start Steam and log in."
                    : $"Couldn't connect to Steam ({ex.Message}). Make sure Steam is running and you own DayZ.";
                return false;
            }
        }
        ConnectionChanged?.Invoke();
        return true;
    }

    /// <summary>Releases Steam so a Steam-launched DayZ doesn't look "already running".</summary>
    public void Disconnect()
    {
        lock (_gate)
        {
            if (!SteamClient.IsValid) return;
            try
            {
                SteamClient.Shutdown();
            }
            catch (Exception)
            {
                // Shutting down anyway.
            }
        }
        ConnectionChanged?.Invoke();
    }

    public string? GetDayZInstallDir()
    {
        if (!IsConnected) return null;
        try
        {
            var dir = SteamApps.AppInstallDir(DayZAppId);
            return string.IsNullOrWhiteSpace(dir) ? null : dir;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public WorkshopItemState GetState(ulong id)
    {
        var item = new Item(id);
        var installed = item.IsInstalled;
        return new WorkshopItemState(
            id,
            item.IsSubscribed,
            installed,
            item.IsDownloading,
            item.IsDownloadPending,
            item.NeedsUpdate,
            installed ? item.Directory : null,
            Math.Max(0, item.SizeBytes),
            Math.Max(0, item.DownloadBytesDownloaded),
            Math.Max(0, item.DownloadBytesTotal));
    }

    public async Task<bool> SubscribeAsync(ulong id)
    {
        var item = new Item(id);
        if (item.IsSubscribed) return true;
        return await item.Subscribe().ConfigureAwait(false);
    }

    public async Task<bool> UnsubscribeAsync(ulong id)
    {
        var item = new Item(id);
        if (!item.IsSubscribed) return true;
        return await item.Unsubscribe().ConfigureAwait(false);
    }

    /// <summary>
    /// Ask Steam to download or update an item. Calling it on an installed item makes Steam
    /// re-check the Workshop for a newer version, which is how we catch fresh mod updates.
    /// </summary>
    public bool RequestDownload(ulong id, bool highPriority = true) => SteamUGC.Download(id, highPriority);

    /// <summary>Workshop titles and update times for the given items.</summary>
    public async Task<IReadOnlyDictionary<ulong, WorkshopItemInfo>> QueryItemsAsync(IEnumerable<ulong> ids)
    {
        var result = new Dictionary<ulong, WorkshopItemInfo>();
        foreach (var batch in ids.Distinct().Chunk(QueryPageSize))
        {
            var files = batch.Select(i => (PublishedFileId)i).ToArray();
            var page = await Query.All.WithFileId(files).GetPageAsync(1).ConfigureAwait(false);
            if (page is not { } p) continue;
            try
            {
                foreach (var e in p.Entries)
                    result[e.Id.Value] = new WorkshopItemInfo(e.Id.Value, e.Title ?? e.Id.Value.ToString(), e.Updated, e.PreviewImageUrl);
            }
            finally
            {
                p.Dispose();
            }
        }
        return result;
    }

    /// <summary>Every DayZ Workshop item the user is subscribed to.</summary>
    public async Task<IReadOnlyList<WorkshopItemInfo>> GetSubscribedAsync(CancellationToken ct = default)
    {
        var list = new List<WorkshopItemInfo>();
        for (var pageNumber = 1; pageNumber < 200; pageNumber++)
        {
            ct.ThrowIfCancellationRequested();
            var page = await Query.All.WhereUserSubscribed().GetPageAsync(pageNumber).ConfigureAwait(false);
            if (page is not { } p) break;
            try
            {
                foreach (var e in p.Entries)
                    list.Add(new WorkshopItemInfo(e.Id.Value, e.Title ?? e.Id.Value.ToString(), e.Updated, e.PreviewImageUrl));
                if (p.ResultCount == 0 || list.Count >= p.TotalCount) break;
            }
            finally
            {
                p.Dispose();
            }
        }
        return list;
    }

    public void Dispose() => Disconnect();
}
