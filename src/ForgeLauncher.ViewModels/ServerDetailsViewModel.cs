using System.Collections.ObjectModel;
using System.Net;
using ForgeLauncher.Core.Models;
using ForgeLauncher.Core.Query;
using ForgeLauncher.Steam;

namespace ForgeLauncher.ViewModels;

public enum ModStatus { Unknown, Ready, NeedsUpdate, Downloading, NotInstalled }

public sealed class ModStatusRow : ObservableObject
{
    private ModStatus _status;
    private string _statusText = "";
    private string _sizeText = "";

    public ModStatusRow(ModRef mod) => Mod = mod;

    public ModRef Mod { get; }
    public string Name => Mod.Name;
    public ulong WorkshopId => Mod.WorkshopId;

    public ModStatus Status { get => _status; set => Set(ref _status, value); }
    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }
    public string SizeText { get => _sizeText; set => Set(ref _sizeText, value); }

    public void Apply(WorkshopItemState? state)
    {
        if (state is null)
        {
            Status = ModStatus.Unknown;
            StatusText = "Steam offline";
            SizeText = "";
            return;
        }

        (Status, StatusText) = state switch
        {
            { Downloading: true } or { DownloadPending: true } => (ModStatus.Downloading, "Downloading"),
            { Installed: true, NeedsUpdate: true } => (ModStatus.NeedsUpdate, "Update needed"),
            { Installed: true } => (ModStatus.Ready, "Installed"),
            _ => (ModStatus.NotInstalled, "Not installed"),
        };
        SizeText = state.Installed ? Format.Bytes(state.SizeBytes) : "";
    }
}

public sealed record PlayerRow(string Name, int Score, string Duration);

/// <summary>Right-hand panel for the selected server: live info, mod status, players.</summary>
public sealed class ServerDetailsViewModel : ObservableObject
{
    private readonly SteamService _steam;
    private readonly A2SClient _a2s = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly Func<bool> _steamAllowed;
    private CancellationTokenSource? _cts;

    private ServerRowViewModel? _server;
    private string _modSummary = "";
    private string _playersNote = "";
    private bool _isLoadingMods;
    private bool _isLoadingPlayers;
    private string? _queryError;

    public ServerDetailsViewModel(SteamService steam, Func<bool> steamAllowed)
    {
        _steam = steam;
        _steamAllowed = steamAllowed;
        LoadPlayersCommand = new AsyncCommand(LoadPlayersAsync);
        RefreshCommand = new AsyncCommand(() => LoadAsync(Server));
    }

    public ServerRowViewModel? Server
    {
        get => _server;
        private set
        {
            if (!Set(ref _server, value)) return;
            OnPropertyChanged(nameof(HasServer));
        }
    }

    public bool HasServer => Server is not null;

    public ObservableCollection<ModStatusRow> Mods { get; } = new();
    public ObservableCollection<PlayerRow> Players { get; } = new();

    public string ModSummary { get => _modSummary; private set => Set(ref _modSummary, value); }
    public string PlayersNote { get => _playersNote; private set => Set(ref _playersNote, value); }
    public bool IsLoadingMods { get => _isLoadingMods; private set => Set(ref _isLoadingMods, value); }
    public bool IsLoadingPlayers { get => _isLoadingPlayers; private set => Set(ref _isLoadingPlayers, value); }
    public string? QueryError { get => _queryError; private set => Set(ref _queryError, value); }

    public AsyncCommand LoadPlayersCommand { get; }
    public AsyncCommand RefreshCommand { get; }

    public async Task LoadAsync(ServerRowViewModel? row)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        Server = row;
        Mods.Clear();
        Players.Clear();
        PlayersNote = "";
        QueryError = null;
        ModSummary = "";
        if (row is null) return;

        IsLoadingMods = true;
        try
        {
            var endpoint = await ResolveAsync(row.Entry, ct);
            if (endpoint is not null)
            {
                // Live info (fresh players/ping) and, if we don't know them yet, the mod list.
                try
                {
                    var (info, ping) = await _a2s.QueryInfoAsync(endpoint, ct);
                    row.ApplyPing(ping, info);
                    if (!row.Entry.ModsKnown)
                    {
                        var rules = await _a2s.QueryDayZRulesAsync(endpoint, ct);
                        row.Entry.Mods = rules.Mods.ToList();
                        row.Entry.ModsKnown = true;
                        row.NotifyModsChanged();
                    }
                }
                catch (TimeoutException)
                {
                    QueryError = "Server didn't answer. It may be offline or restarting.";
                }
            }
            ct.ThrowIfCancellationRequested();

            foreach (var mod in row.Entry.Mods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
                Mods.Add(new ModStatusRow(mod));
            RefreshModStatus();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoadingMods = false;
        }
    }

    /// <summary>Re-reads Steam's view of each mod (installed / needs update / missing).</summary>
    public void RefreshModStatus()
    {
        var steamOk = _steam.IsConnected || (_steamAllowed() && _steam.TryConnect());
        foreach (var row in Mods)
            row.Apply(steamOk ? _steam.GetState(row.WorkshopId) : null);

        if (Server is null) return;
        if (!Server.Entry.ModsKnown)
        {
            ModSummary = "Mod list unknown (server didn't answer).";
            return;
        }
        if (Mods.Count == 0)
        {
            ModSummary = "Vanilla server. No mods needed.";
            return;
        }

        var missing = Mods.Count(m => m.Status is ModStatus.NotInstalled);
        var outdated = Mods.Count(m => m.Status is ModStatus.NeedsUpdate or ModStatus.Downloading);
        ModSummary = !steamOk
            ? $"{Mods.Count} mods. Connect to Steam to see which you have."
            : missing == 0 && outdated == 0
                ? $"{Mods.Count} mods, all installed."
                : $"{Mods.Count} mods: {missing} to download, {outdated} to update. Join handles it.";
    }

    private async Task LoadPlayersAsync()
    {
        var row = Server;
        if (row is null) return;
        IsLoadingPlayers = true;
        Players.Clear();
        PlayersNote = "";
        try
        {
            var endpoint = await ResolveAsync(row.Entry, CancellationToken.None);
            if (endpoint is null)
            {
                PlayersNote = "Couldn't resolve the server address.";
                return;
            }
            var list = await _a2s.QueryPlayersAsync(endpoint);
            if (!ReferenceEquals(row, Server)) return;
            foreach (var p in list.Where(p => !string.IsNullOrWhiteSpace(p.Name)).OrderByDescending(p => p.Duration))
                Players.Add(new PlayerRow(p.Name, p.Score, $"{(int)p.Duration.TotalHours}h {p.Duration.Minutes:00}m"));
            PlayersNote = Players.Count == 0 ? "This server doesn't share its player list." : $"{Players.Count} players";
        }
        catch (TimeoutException)
        {
            PlayersNote = "Server didn't answer.";
        }
        finally
        {
            IsLoadingPlayers = false;
        }
    }

    internal static async Task<IPEndPoint?> ResolveAsync(ServerEntry entry, CancellationToken ct)
    {
        if (entry.QueryPort <= 0) return null;
        if (IPAddress.TryParse(entry.Ip, out var ip)) return new IPEndPoint(ip, entry.QueryPort);
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(entry.Ip, ct);
            var v4 = addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            return v4 is null ? null : new IPEndPoint(v4, entry.QueryPort);
        }
        catch (System.Net.Sockets.SocketException)
        {
            return null;
        }
    }
}
