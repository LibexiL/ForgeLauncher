using System.Collections.ObjectModel;
using ForgeLauncher.Core.Models;
using ForgeLauncher.Steam;

namespace ForgeLauncher.ViewModels;

public sealed class SubscribedModViewModel : ObservableObject
{
    public SubscribedModViewModel(WorkshopItemInfo info, WorkshopItemState state, int serversUsing, bool usedBySaved)
    {
        Id = info.Id;
        Title = info.Title;
        UpdatedUtc = info.UpdatedUtc;
        Directory = state.Directory;
        SizeBytes = state.SizeBytes;
        ServersUsing = serversUsing;
        UsedBySaved = usedBySaved;
        Status = state switch
        {
            { Downloading: true } or { DownloadPending: true } => "Downloading",
            { Installed: true, NeedsUpdate: true } => "Update needed",
            { Installed: true } => "Installed",
            _ => "Not downloaded",
        };
    }

    public ulong Id { get; }
    public string Title { get; }
    public DateTime UpdatedUtc { get; }
    public string UpdatedText => UpdatedUtc.Year > 2000 ? UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd") : "";
    public string? Directory { get; }
    public long SizeBytes { get; }
    public string SizeText => Format.Bytes(SizeBytes);
    public string Status { get; }
    public int ServersUsing { get; }

    /// <summary>A favorite or recently played server needs this mod.</summary>
    public bool UsedBySaved { get; }

    public string UsageText => UsedBySaved ? $"{ServersUsing} servers · in your favorites/history" : $"{ServersUsing} servers";
    public string WorkshopUrl => $"https://steamcommunity.com/sharedfiles/filedetails/?id={Id}";
}

/// <summary>The Mods tab: everything subscribed for DayZ, what uses it, and cleanup.</summary>
public sealed class ModsViewModel : ObservableObject
{
    private readonly SteamService _steam;
    private readonly IUiServices _ui;
    private readonly Func<IReadOnlyList<ServerEntry>> _allServers;
    private readonly Func<IReadOnlyList<ServerEntry>> _savedServers;
    private readonly Func<bool> _steamAllowed;
    private bool _isLoading;
    private string _summary = "Open this tab to load your subscribed mods.";
    private bool _loadedOnce;

    public ModsViewModel(
        SteamService steam,
        IUiServices ui,
        Func<IReadOnlyList<ServerEntry>> allServers,
        Func<IReadOnlyList<ServerEntry>> savedServers,
        Func<bool> steamAllowed)
    {
        _steam = steam;
        _ui = ui;
        _allServers = allServers;
        _savedServers = savedServers;
        _steamAllowed = steamAllowed;

        RefreshCommand = new AsyncCommand(RefreshAsync, OnError);
        CleanupCommand = new AsyncCommand(CleanupAsync, OnError);
        UnsubscribeCommand = new AsyncCommand(p => UnsubscribeAsync(p as SubscribedModViewModel), OnError);
        OpenFolderCommand = new RelayCommand(p =>
        {
            if (p is SubscribedModViewModel { Directory: { } d }) _ui.OpenFolder(d);
        });
        OpenWorkshopCommand = new RelayCommand(p =>
        {
            if (p is SubscribedModViewModel m) _ui.OpenUrl(m.WorkshopUrl);
        });
        VerifyCommand = new RelayCommand(() =>
        {
            if (_ui.Confirm("Verify DayZ files",
                    "Steam will verify DayZ and re-download any broken or missing mod files. Continue?"))
                _ui.OpenUrl("steam://validate/221100");
        });
    }

    public ObservableCollection<SubscribedModViewModel> Items { get; } = new();

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand CleanupCommand { get; }
    public AsyncCommand UnsubscribeCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand OpenWorkshopCommand { get; }
    public RelayCommand VerifyCommand { get; }

    public void EnsureLoaded()
    {
        if (_loadedOnce) return;
        _loadedOnce = true;
        RefreshCommand.Execute(null);
    }

    public async Task RefreshAsync()
    {
        if (!_steam.IsConnected && !(_steamAllowed() && _steam.TryConnect()))
        {
            Summary = _steam.LastError ?? "Connect to Steam to manage mods.";
            return;
        }

        IsLoading = true;
        Summary = "Loading subscribed mods...";
        try
        {
            var subscribed = await _steam.GetSubscribedAsync();

            var usage = new Dictionary<ulong, int>();
            foreach (var s in _allServers())
                foreach (var m in s.Mods)
                    usage[m.WorkshopId] = usage.GetValueOrDefault(m.WorkshopId) + 1;

            var saved = _savedServers().SelectMany(s => s.Mods).Select(m => m.WorkshopId).ToHashSet();

            Items.Clear();
            foreach (var info in subscribed.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase))
            {
                var state = _steam.GetState(info.Id);
                Items.Add(new SubscribedModViewModel(info, state, usage.GetValueOrDefault(info.Id), saved.Contains(info.Id)));
            }

            var total = Items.Sum(i => i.SizeBytes);
            Summary = $"{Items.Count} subscribed mods · {Format.Bytes(total)} on disk";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task CleanupAsync()
    {
        if (Items.Count == 0) await RefreshAsync();

        var savedKnown = _savedServers().Any(s => s.ModsKnown);
        if (!savedKnown)
        {
            _ui.ShowInfo("Clean up mods",
                "Add some favorites or join a few servers first. Cleanup keeps every mod your favorites and recent servers use, so it needs to know what those are.");
            return;
        }

        var unused = Items.Where(i => !i.UsedBySaved).ToList();
        if (unused.Count == 0)
        {
            _ui.ShowInfo("Clean up mods", "Every subscribed mod is used by a favorite or recent server.");
            return;
        }

        var size = Format.Bytes(unused.Sum(i => i.SizeBytes));
        var preview = string.Join("\n", unused.Take(15).Select(i => "• " + i.Title));
        if (unused.Count > 15) preview += $"\n...and {unused.Count - 15} more";
        if (!_ui.Confirm("Clean up mods",
                $"Unsubscribe from {unused.Count} mods ({size}) that none of your favorite or recent servers use?\n\n{preview}\n\nSteam deletes the files once DayZ isn't running."))
            return;

        IsLoading = true;
        try
        {
            foreach (var item in unused)
                await _steam.UnsubscribeAsync(item.Id);
        }
        finally
        {
            IsLoading = false;
        }
        await RefreshAsync();
    }

    private async Task UnsubscribeAsync(SubscribedModViewModel? item)
    {
        if (item is null) return;
        if (!_ui.Confirm("Unsubscribe", $"Unsubscribe from \"{item.Title}\"? Servers that need it will download it again when you join."))
            return;
        await _steam.UnsubscribeAsync(item.Id);
        Items.Remove(item);
        Summary = $"{Items.Count} subscribed mods · {Format.Bytes(Items.Sum(i => i.SizeBytes))} on disk";
    }

    private void OnError(Exception ex) => _ui.ShowError("Mods", ex.Message);
}
