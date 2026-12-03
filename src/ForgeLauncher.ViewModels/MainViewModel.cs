using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using System.Windows.Input;
using ForgeLauncher.Core.Filtering;
using ForgeLauncher.Core.Game;
using ForgeLauncher.Core.Models;
using ForgeLauncher.Core.Query;
using ForgeLauncher.Core.Sources;
using ForgeLauncher.Core.Storage;
using ForgeLauncher.Steam;

namespace ForgeLauncher.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan AutoPingInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutoUpdateCheckInterval = TimeSpan.FromMinutes(30);

    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly IUiServices _ui;
    private readonly IUpdateService _updates;
    private readonly SteamService _steam;
    private readonly GameLauncher _launcher;
    private readonly HttpClient _http;
    private readonly A2SClient _a2s = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly ConcurrentQueue<PingResult> _pingResults = new();
    private readonly List<IDisposable> _timers = new();

    private Dictionary<string, ServerRowViewModel> _byKey = new();
    private Dictionary<IPEndPoint, ServerRowViewModel> _byEndpoint = new();
    private ServerFilter _filterSnapshot;
    private CancellationTokenSource? _pingCts;
    private static readonly TimeSpan SteamPauseAfterLaunch = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SteamRetryInterval = TimeSpan.FromSeconds(15);

    private DateTime _steamPausedUntil = DateTime.MinValue;
    private DateTime _lastSteamRetry = DateTime.MinValue;
    private DateTime _lastPingStart = DateTime.MinValue;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private bool _filterDirty;
    private DateTime _filterChangedAt;

    private ObservableCollection<ServerRowViewModel> _servers = new();
    private ServerRowViewModel? _selectedServer;
    private string _statusText = "Starting...";
    private bool _isLoading;
    private bool _isPinging;
    private double _pingPercent;
    private int _shownCount;
    private string _steamStatus = "Steam: connecting...";
    private bool _steamConnected;
    private string? _dayzPath;
    private string? _gameVersion;
    private string? _updateVersion;
    private bool _updateReady;
    private int _selectedTab;

    public MainViewModel(SettingsStore store, AppSettings settings, IUiServices ui, IUpdateService updates, SteamService steam)
    {
        _store = store;
        _settings = settings;
        _ui = ui;
        _updates = updates;
        _steam = steam;
        _launcher = new GameLauncher(steam, new ModSyncService(steam));
        _http = DzsaServerSource.CreateHttpClient($"ForgeLauncher/{updates.CurrentVersion} (+https://github.com/LibexiL/ForgeLauncher)");

        Filter = new FilterViewModel(ui, settings.Filter, settings.Presets, Save);
        Filter.Changed += OnFilterChanged;
        _filterSnapshot = Filter.Snapshot();

        Details = new ServerDetailsViewModel(steam, SteamAllowed);
        Join = new JoinProgressViewModel();
        Settings = new SettingsViewModel(settings, ui, Save, () => ResolveDayZ(), updates.CurrentVersion);
        Mods = new ModsViewModel(steam, ui, () => _servers.Select(r => r.Entry).ToList(), SavedEntries, SteamAllowed);

        RefreshCommand = new AsyncCommand(RefreshAsync, ex => ShowError("Couldn't load servers", ex));
        PingCommand = new AsyncCommand(PingAllAsync);
        JoinCommand = new AsyncCommand(p => JoinAsync(p as ServerRowViewModel ?? SelectedServer), ex => ShowError("Join failed", ex));
        ToggleFavoriteCommand = new RelayCommand(p => ToggleFavorite(p as ServerRowViewModel ?? SelectedServer));
        DirectConnectCommand = new AsyncCommand(DirectConnectAsync, ex => ShowError("Direct connect", ex));
        CopyAddressCommand = new RelayCommand(p =>
        {
            if ((p as ServerRowViewModel ?? SelectedServer) is { } row) _ui.CopyText(row.Address);
        });
        OpenBattleMetricsCommand = new RelayCommand(p =>
        {
            if ((p as ServerRowViewModel ?? SelectedServer) is { } row) _ui.OpenUrl(row.Entry.BattleMetricsUrl);
        });
        OpenWorkshopCommand = new RelayCommand(p =>
        {
            if (p is ModStatusRow m) _ui.OpenUrl(m.Mod.WorkshopUrl);
        });
        ConnectSteamCommand = new RelayCommand(() =>
        {
            _steamPausedUntil = DateTime.MinValue;
            ConnectSteam();
            Details.RefreshModStatus();
        });
        ApplyUpdateCommand = new RelayCommand(() => _updates.ApplyAndRestart(), () => UpdateReady);
        LaunchMainMenuCommand = new AsyncCommand(LaunchMainMenuAsync, ex => ShowError("Launch failed", ex));

        _steam.ConnectionChanged += () => _ui.Post(UpdateSteamStatus);
    }

    // ---- Child view models -------------------------------------------------------------

    public FilterViewModel Filter { get; }
    public ServerDetailsViewModel Details { get; }
    public JoinProgressViewModel Join { get; }
    public SettingsViewModel Settings { get; }
    public ModsViewModel Mods { get; }

    // ---- Lists ---------------------------------------------------------------------------

    /// <summary>Every server. The view filters and sorts it (see PassesFilter / FilterChanged).</summary>
    public ObservableCollection<ServerRowViewModel> Servers
    {
        get => _servers;
        private set => Set(ref _servers, value);
    }

    public ObservableCollection<ServerRowViewModel> Favorites { get; } = new();
    public ObservableCollection<ServerRowViewModel> History { get; } = new();

    /// <summary>Raised when the view should re-run its filter (and re-sort).</summary>
    public event Action? FilterChanged;

    public bool PassesFilter(ServerRowViewModel row) =>
        _filterSnapshot.Matches(row.Entry, new FilterContext { GameVersion = GameVersion, PingInProgress = IsPinging });

    // ---- State ---------------------------------------------------------------------------

    public ServerRowViewModel? SelectedServer
    {
        get => _selectedServer;
        set
        {
            if (!Set(ref _selectedServer, value)) return;
            _ = Details.LoadAsync(value);
        }
    }

    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!Set(ref _selectedTab, value)) return;
            if (value == 3) Mods.EnsureLoaded();
        }
    }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public bool IsPinging { get => _isPinging; private set => Set(ref _isPinging, value); }
    public double PingPercent { get => _pingPercent; private set => Set(ref _pingPercent, value); }

    /// <summary>Set by the view after filtering.</summary>
    public int ShownCount
    {
        get => _shownCount;
        set
        {
            if (Set(ref _shownCount, value)) OnPropertyChanged(nameof(CountText));
        }
    }

    public string CountText => $"{ShownCount:N0} of {Servers.Count:N0} servers";

    public string SteamStatus { get => _steamStatus; private set => Set(ref _steamStatus, value); }
    public bool SteamConnected { get => _steamConnected; private set => Set(ref _steamConnected, value); }

    public string? DayZPath
    {
        get => _dayzPath;
        private set
        {
            if (!Set(ref _dayzPath, value)) return;
            Settings.EffectiveDayZPath = value ?? "Not found";
        }
    }

    public string? GameVersion { get => _gameVersion; private set => Set(ref _gameVersion, value); }

    public string? UpdateVersion { get => _updateVersion; private set => Set(ref _updateVersion, value); }

    public bool UpdateReady
    {
        get => _updateReady;
        private set
        {
            if (Set(ref _updateReady, value)) ((RelayCommand)ApplyUpdateCommand).RaiseCanExecuteChanged();
        }
    }

    public string AppVersion => _updates.CurrentVersion;

    // ---- Commands --------------------------------------------------------------------------

    public ICommand RefreshCommand { get; }
    public ICommand PingCommand { get; }
    public ICommand JoinCommand { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand DirectConnectCommand { get; }
    public ICommand CopyAddressCommand { get; }
    public ICommand OpenBattleMetricsCommand { get; }
    public ICommand OpenWorkshopCommand { get; }
    public ICommand ConnectSteamCommand { get; }
    public ICommand ApplyUpdateCommand { get; }
    public ICommand LaunchMainMenuCommand { get; }

    // ---- Startup ---------------------------------------------------------------------------

    public async Task InitializeAsync()
    {
        ResolveDayZ();

        // Cached list first so the window is useful instantly.
        var cached = _store.LoadServerCache();
        if (cached is not null)
        {
            try
            {
                LoadServers(DzsaServerSource.Parse(cached));
                var at = _store.ServerCacheTimeUtc;
                StatusText = at is { } t ? $"Showing the server list from {Format.Ago(t)}. Refreshing..." : "Refreshing...";
            }
            catch (Exception)
            {
                // Bad cache; the refresh below replaces it.
            }
        }
        RebuildSavedLists();

        _ = Task.Run(() => _steam.TryConnect()).ContinueWith(_ => _ui.Post(() =>
        {
            UpdateSteamStatus();
            if (DayZPath is null) ResolveDayZ();
            Details.RefreshModStatus();
        }), TaskScheduler.Default);

        _timers.Add(_ui.StartTimer(TimeSpan.FromMilliseconds(400), OnTick));

        await RefreshAsync();
        _ = CheckForUpdatesAsync();
    }

    private void OnTick()
    {
        DrainPingResults();
        MaintainSteamConnection();

        // Debounced filter refresh so typing in the search box stays smooth.
        if (_filterDirty && DateTime.UtcNow - _filterChangedAt > TimeSpan.FromMilliseconds(200))
        {
            _filterDirty = false;
            _filterSnapshot = Filter.Snapshot();
            _settings.Filter = _filterSnapshot.Clone();
            Save();
            FilterChanged?.Invoke();
        }

        if (!IsPinging && !IsLoading && Servers.Count > 0 && DateTime.UtcNow - _lastPingStart > AutoPingInterval)
            _ = PingAllAsync();

        if (_settings.CheckForUpdates && !UpdateReady && DateTime.UtcNow - _lastUpdateCheck > AutoUpdateCheckInterval)
            _ = CheckForUpdatesAsync();
    }

    // ---- Server list -------------------------------------------------------------------------

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        StatusText = "Downloading server list...";
        try
        {
            var source = new DzsaServerSource(_http);
            var (servers, raw) = await source.FetchAsync(_settings.ServerListUrl);
            LoadServers(servers);
            try { _store.SaveServerCache(raw); } catch (IOException) { }
            StatusText = $"Loaded {servers.Count:N0} servers.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or System.Text.Json.JsonException)
        {
            StatusText = Servers.Count > 0
                ? $"Couldn't refresh the server list ({Short(ex)}). Showing the last saved list."
                : $"Couldn't download the server list ({Short(ex)}). Check your connection and press Refresh.";
        }
        finally
        {
            IsLoading = false;
        }

        RebuildSavedLists();
        await PingAllAsync();
    }

    private void LoadServers(IReadOnlyList<ServerEntry> servers)
    {
        var old = _byKey;
        var rows = new List<ServerRowViewModel>(servers.Count);
        var byKey = new Dictionary<string, ServerRowViewModel>(servers.Count);
        var byEndpoint = new Dictionary<IPEndPoint, ServerRowViewModel>(servers.Count);

        foreach (var s in servers)
        {
            // Keep the last ping across refreshes so the grid doesn't flash to "-".
            if (old.TryGetValue(s.Key, out var previous)) s.Ping = previous.Entry.Ping;

            var row = new ServerRowViewModel(s, _settings.IsFavorite(s.Key));
            rows.Add(row);
            byKey[s.Key] = row;
            if (IPAddress.TryParse(s.Ip, out var ip)) byEndpoint[new IPEndPoint(ip, s.QueryPort)] = row;
        }

        _byKey = byKey;
        _byEndpoint = byEndpoint;
        Servers = new ObservableCollection<ServerRowViewModel>(rows);
        OnPropertyChanged(nameof(CountText));
        Filter.SetMaps(servers.Select(s => s.Map));

        if (SelectedServer is { } selected && byKey.TryGetValue(selected.Key, out var replacement))
            SelectedServer = replacement;
    }

    public async Task PingAllAsync()
    {
        if (IsPinging) return;
        _pingCts?.Cancel();
        _pingCts = new CancellationTokenSource();
        var ct = _pingCts.Token;

        // Include saved servers that aren't in the list (direct-connect favorites etc.).
        var targets = new Dictionary<IPEndPoint, ServerRowViewModel>(_byEndpoint);
        foreach (var row in Favorites.Concat(History))
        {
            if (_byKey.ContainsKey(row.Key)) continue;
            if (IPAddress.TryParse(row.Entry.Ip, out var ip))
                targets.TryAdd(new IPEndPoint(ip, row.Entry.QueryPort), row);
        }
        if (targets.Count == 0) return;

        _pingTargets = targets;
        _lastPingStart = DateTime.UtcNow;
        IsPinging = true;
        PingPercent = 0;
        try
        {
            var pinger = new A2SPinger { RatePerSecond = _settings.PingRatePerSecond };
            var progress = new Progress<double>(p => PingPercent = p * 100);
            var endpoints = targets.Keys.ToList();
            await Task.Run(() => pinger.PingAllAsync(endpoints, _pingResults.Enqueue, progress, ct), ct);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            DrainPingResults();
            IsPinging = false;
            FilterChanged?.Invoke(); // re-sort by fresh ping and apply ping-based filters for real
        }
    }

    private Dictionary<IPEndPoint, ServerRowViewModel> _pingTargets = new();

    private void DrainPingResults()
    {
        while (_pingResults.TryDequeue(out var r))
        {
            if (_pingTargets.TryGetValue(r.Endpoint, out var row)) row.ApplyPing(r.PingMs, r.Info);
        }
    }

    private void OnFilterChanged()
    {
        _filterDirty = true;
        _filterChangedAt = DateTime.UtcNow;
    }

    // ---- Favorites & history -----------------------------------------------------------------

    private void ToggleFavorite(ServerRowViewModel? row)
    {
        if (row is null) return;
        _settings.ToggleFavorite(ToSaved(row.Entry));
        var isFav = _settings.IsFavorite(row.Key);
        row.IsFavorite = isFav;
        if (_byKey.TryGetValue(row.Key, out var listRow)) listRow.IsFavorite = isFav;
        Save();
        RebuildSavedLists();
    }

    private void RebuildSavedLists()
    {
        Fill(Favorites, _settings.Favorites);
        Fill(History, _settings.History);

        void Fill(ObservableCollection<ServerRowViewModel> target, List<SavedServer> saved)
        {
            target.Clear();
            foreach (var s in saved)
            {
                if (_byKey.TryGetValue(s.Key, out var row))
                {
                    target.Add(row);
                    continue;
                }
                var entry = new ServerEntry
                {
                    Ip = s.Ip,
                    QueryPort = s.QueryPort,
                    GamePort = s.GamePort,
                    Name = s.Name,
                    Source = ServerSource.Saved,
                };
                target.Add(new ServerRowViewModel(entry, _settings.IsFavorite(s.Key)));
            }
        }
    }

    private IReadOnlyList<ServerEntry> SavedEntries() =>
        Favorites.Concat(History).Select(r => r.Entry).DistinctBy(e => e.Key).ToList();

    private static SavedServer ToSaved(ServerEntry e) => new()
    {
        Ip = e.Ip,
        QueryPort = e.QueryPort,
        GamePort = e.GamePort,
        Name = e.Name,
    };

    // ---- Joining ------------------------------------------------------------------------------

    private async Task JoinAsync(ServerRowViewModel? row, string? knownPassword = null)
    {
        if (row is null || Join.IsBusy) return;
        var entry = row.Entry;

        var dayz = DayZPath;
        if (dayz is null)
        {
            _ui.ShowError("DayZ not found", "Couldn't find your DayZ install. Set the folder in Settings.");
            SelectedTab = 4;
            return;
        }

        if (DayZLocator.IsDayZRunning())
        {
            if (!_ui.Confirm("DayZ is running", "DayZ is already running. Close it and join this server?")) return;
            foreach (var p in DayZLocator.FindDayZProcesses())
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception) { }
                p.Dispose();
            }
            await Task.Delay(1500);
        }

        if (!entry.ModsKnown)
        {
            StatusText = "Reading the server's mod list...";
            var ok = await TryLoadModsAsync(entry);
            row.NotifyModsChanged();
            if (!ok && !_ui.Confirm("Mod list unavailable",
                    "The server didn't send its mod list. Join anyway without mods?"))
                return;
        }

        var password = string.IsNullOrEmpty(knownPassword) ? null : knownPassword;
        if (entry.Password && password is null)
        {
            password = _ui.PromptText("Password needed", $"\"{row.Name}\" is password protected. Password:", isPassword: true);
            if (password is null) return;
        }

        if (entry.Mods.Count > 0)
        {
            // Joining is a deliberate action, so end any post-launch pause and connect now.
            _steamPausedUntil = DateTime.MinValue;
            if (!_steam.TryConnect())
            {
                UpdateSteamStatus();
                _ui.ShowError("Steam needed",
                    $"ForgeLauncher couldn't connect to Steam, which it needs to download mods.\n\n{_steam.LastError ?? "Make sure Steam is running and logged in."}");
                return;
            }
            UpdateSteamStatus();
        }

        var ct = Join.Start($"Joining {row.Name}");
        try
        {
            var progress = new Progress<ModSyncProgress>(Join.Report);
            var outcome = await _launcher.JoinAsync(entry, password, _settings, dayz, progress, ct);
            if (!outcome.Success)
            {
                _ui.ShowError("Couldn't join", outcome.Message);
                StatusText = outcome.Message;
                return;
            }

            if (_settings.Launch.Method == Core.Launch.LaunchMethod.Steam)
                _steamPausedUntil = DateTime.UtcNow + SteamPauseAfterLaunch;

            _settings.AddHistory(ToSaved(entry));
            Save();
            RebuildSavedLists();
            StatusText = $"{outcome.Message} Joining {row.Name}.";
            if (_settings.MinimizeOnLaunch) _ui.MinimizeMainWindow();
        }
        catch (OperationCanceledException)
        {
            StatusText = "Join cancelled.";
        }
        finally
        {
            Join.Finish();
            Details.RefreshModStatus();
        }
    }

    private async Task LaunchMainMenuAsync()
    {
        if (Join.IsBusy) return;
        var dayz = DayZPath;
        if (dayz is null)
        {
            _ui.ShowError("DayZ not found", "Set your DayZ folder in Settings.");
            return;
        }
        var ct = Join.Start("Starting DayZ");
        try
        {
            var outcome = await _launcher.LaunchModdedAsync([], _settings, dayz, null, ct);
            StatusText = outcome.Message;
            if (!outcome.Success) _ui.ShowError("Couldn't start DayZ", outcome.Message);
            else if (_settings.Launch.Method == Core.Launch.LaunchMethod.Steam) _steamPausedUntil = DateTime.UtcNow + SteamPauseAfterLaunch;
        }
        finally
        {
            Join.Finish();
        }
    }

    private async Task<bool> TryLoadModsAsync(ServerEntry entry)
    {
        var endpoint = await ServerDetailsViewModel.ResolveAsync(entry, CancellationToken.None);
        if (endpoint is null) return false;
        try
        {
            var rules = await _a2s.QueryDayZRulesAsync(endpoint);
            entry.Mods = rules.Mods.ToList();
            entry.ModsKnown = true;
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task DirectConnectAsync()
    {
        var request = _ui.PromptDirectConnect();
        if (request is null) return;

        var (host, gamePort) = ParseAddress(request.Address, 2302);
        if (host is null)
        {
            _ui.ShowError("Direct connect", "Enter an address like 123.45.67.89:2302");
            return;
        }

        // Already in the list?
        var known = _servers.FirstOrDefault(r =>
            string.Equals(r.Entry.Ip, host, StringComparison.OrdinalIgnoreCase) && r.Entry.GamePort == gamePort);
        if (known is not null)
        {
            SelectedServer = known;
            await JoinAsync(known, request.Password);
            return;
        }

        StatusText = $"Querying {host}...";
        var entry = new ServerEntry
        {
            Ip = host,
            QueryPort = request.QueryPort ?? 27016,
            GamePort = gamePort,
            Name = $"{host}:{gamePort}",
            Source = ServerSource.Direct,
        };
        var row = new ServerRowViewModel(entry, _settings.IsFavorite(entry.Key));

        var endpoint = await ServerDetailsViewModel.ResolveAsync(entry, CancellationToken.None);
        if (endpoint is not null)
        {
            try
            {
                var (info, ping) = await _a2s.QueryInfoAsync(endpoint);
                row.ApplyPing(ping, info);
                entry.GamePort = gamePort; // what the user typed wins
                await TryLoadModsAsync(entry);
            }
            catch (TimeoutException)
            {
                if (!_ui.Confirm("No answer",
                        $"{host} didn't answer on query port {entry.QueryPort}, so its mods are unknown. Try to join without mods anyway?"))
                    return;
                entry.ModsKnown = true;
            }
        }

        await JoinAsync(row, request.Password);
    }

    internal static (string? Host, int Port) ParseAddress(string text, int defaultPort)
    {
        text = text.Trim();
        if (text.Length == 0) return (null, 0);
        var colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out var port) && port is > 0 and < 65536)
            return (text[..colon].Trim(), port);
        return (text, defaultPort);
    }

    // ---- Steam / DayZ / updates -------------------------------------------------------------

    private bool SteamAllowed() => DateTime.UtcNow >= _steamPausedUntil;

    /// <summary>
    /// Keeps the Steam link alive without the user pressing Connect: after a Steam launch we step
    /// away until DayZ's process shows up (or the pause runs out), and if Steam wasn't running we
    /// retry every few seconds so starting Steam later just works.
    /// </summary>
    private void MaintainSteamConnection()
    {
        if (_steam.IsConnected) return;
        var now = DateTime.UtcNow;

        if (_steamPausedUntil != DateTime.MinValue)
        {
            if (now < _steamPausedUntil && !DayZLocator.IsDayZRunning()) return;
            _steamPausedUntil = DateTime.MinValue;
        }
        else if (now - _lastSteamRetry < SteamRetryInterval)
        {
            return;
        }

        _lastSteamRetry = now;
        if (_steam.TryConnect())
        {
            if (DayZPath is null) ResolveDayZ();
            Details.RefreshModStatus();
        }
        UpdateSteamStatus();
    }

    private void ConnectSteam()
    {
        _steam.TryConnect();
        UpdateSteamStatus();
        if (DayZPath is null) ResolveDayZ();
    }

    private void UpdateSteamStatus()
    {
        SteamConnected = _steam.IsConnected;
        SteamStatus = _steam.IsConnected
            ? $"Steam: {_steam.PersonaName}"
            : DateTime.UtcNow < _steamPausedUntil
                ? "Steam: paused while DayZ starts"
                : $"Steam: not connected{(_steam.LastError is { } e ? $" ({e})" : "")}";
    }

    private void ResolveDayZ()
    {
        string? path = null;
        if (DayZLocator.IsDayZFolder(_settings.DayZPath)) path = _settings.DayZPath;
        path ??= _steam.GetDayZInstallDir() is { } fromSteam && DayZLocator.IsDayZFolder(fromSteam) ? fromSteam : null;
        path ??= DayZLocator.FindDayZ();
        DayZPath = path;
        GameVersion = DayZLocator.ReadGameVersion(path);
        Settings.EffectiveDayZPath = path ?? "Not found";
        _filterDirty = true;
    }

    private async Task CheckForUpdatesAsync()
    {
        _lastUpdateCheck = DateTime.UtcNow;
        if (!_settings.CheckForUpdates || !_updates.IsSupported || UpdateReady) return;
        try
        {
            var version = await _updates.CheckAndDownloadAsync(null, CancellationToken.None);
            if (version is null) return;
            UpdateVersion = version;
            UpdateReady = true;
        }
        catch (Exception)
        {
            // No network / GitHub hiccup: try again later.
        }
    }

    private void Save()
    {
        _settings.Presets = Filter.Presets.ToList();
        try
        {
            _store.Save(_settings);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void ShowError(string title, Exception ex) => _ui.ShowError(title, ex.Message);

    private static string Short(Exception ex) => ex is TaskCanceledException ? "timed out" : ex.Message;

    public void Dispose()
    {
        Save();
        _pingCts?.Cancel();
        foreach (var t in _timers) t.Dispose();
        _http.Dispose();
        _steam.Dispose();
    }
}
