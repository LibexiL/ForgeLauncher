using System.Text;
using ForgeLauncher.Core.Filtering;
using ForgeLauncher.Core.Storage;
using ForgeLauncher.Steam;
using ForgeLauncher.ViewModels;

namespace ForgeLauncher.Core.Tests;

internal sealed class FakeUi : IUiServices
{
    public List<string> Errors { get; } = new();
    public string? NextPrompt { get; set; }

    public void Post(Action action) => action();
    public IDisposable StartTimer(TimeSpan interval, Action tick) => new Nothing();
    public bool Confirm(string title, string message) => true;
    public void ShowError(string title, string message) => Errors.Add($"{title}: {message}");
    public void ShowInfo(string title, string message) { }
    public string? PromptText(string title, string message, string? initial = null, bool isPassword = false) => NextPrompt;
    public DirectConnectRequest? PromptDirectConnect() => null;
    public string? BrowseFolder(string title, string? initialPath) => null;
    public void OpenUrl(string url) { }
    public void OpenFolder(string path) { }
    public void CopyText(string text) { }
    public void MinimizeMainWindow() { }
    public void ApplyTheme(AppTheme theme) { }

    private sealed class Nothing : IDisposable
    {
        public void Dispose() { }
    }
}

internal sealed class FakeUpdates : IUpdateService
{
    public bool IsSupported => false;
    public string CurrentVersion => "0.0.0-test";
    public Task<string?> CheckAndDownloadAsync(IProgress<int>? progress, CancellationToken ct) => Task.FromResult<string?>(null);
    public void ApplyAndRestart() { }
}

public static class ViewModelTests
{
    [Test]
    public static async Task MainViewModel_LoadsCacheFiltersPingsAndFavorites()
    {
        var dir = Path.Combine(Path.GetTempPath(), "forgelauncher-vm-" + Guid.NewGuid().ToString("N"));
        var fakes = new[]
        {
            new FakeA2SServer(Fake.InfoMessage("Alpha live", 33, 60, "battleye,privHive,08:15"), Fake.RulesMessage(Fake.ModPayload(), 1), 1000),
            new FakeA2SServer(Fake.InfoMessage("Bravo live", 1, 50, "battleye,privHive,22:00"), Fake.RulesMessage(Fake.ModPayload(), 1), 1000),
        };
        try
        {
            var store = new SettingsStore(dir);
            var settings = store.Load();
            settings.ServerListUrl = "http://127.0.0.1:1/unreachable"; // refresh fails fast; cache is used
            settings.Filter = new ServerFilter();

            string ServerJson(string name, int port, string map, string mods) =>
                $$"""{ "name": "{{name}}", "map": "{{map}}", "players": 0, "maxPlayers": 60, "endpoint": { "ip": "127.0.0.1", "port": {{port}} }, "gamePort": 2302, "time": "12:00", "mods": [{{mods}}] }""";
            var json = "{\"status\":0,\"result\":[" + string.Join(",",
                ServerJson("Alpha", fakes[0].Endpoint.Port, "chernarusplus", "{\"name\":\"CF\",\"steamWorkshopId\":1559212036}"),
                ServerJson("Bravo", fakes[1].Endpoint.Port, "namalsk", ""),
                ServerJson("Charlie (offline)", 9, "chernarusplus", "")) + "]}";
            store.SaveServerCache(Encoding.UTF8.GetBytes(json));

            var ui = new FakeUi();
            using var steam = new SteamService();
            var vm = new MainViewModel(store, settings, ui, new FakeUpdates(), steam);
            await vm.InitializeAsync();

            Assert.Equal(3, vm.Servers.Count, "servers from cache");
            Assert.True(vm.StatusText.Contains("last saved list"), $"status explains failed refresh: {vm.StatusText}");
            Assert.True(vm.Filter.Maps.Contains("namalsk"), "maps filled from list");

            var alpha = vm.Servers.Single(s => s.Name == "Alpha");
            Assert.True(alpha.Entry.Ping is not null, "alpha pinged");
            Assert.Equal(33, alpha.Players, "players updated from ping");
            Assert.Equal("08:15", alpha.Time, "time updated from tags");
            Assert.Equal("Alpha", alpha.Name, "listed server keeps its list name");
            Assert.Equal("-", vm.Servers.Single(s => s.Name.StartsWith("Charlie")).PingText, "offline stays unpinged");

            var changed = 0;
            vm.FilterChanged += () => changed++;
            vm.Filter.Map = "namalsk";
            Assert.Equal(0, changed, "debounced, not immediate");

            // Filtering through the snapshot the view uses.
            vm.Filter.Load(new ServerFilter { MaxPing = 500 });
            var snapshot = vm.Filter.Snapshot();
            Assert.Equal(2, vm.Servers.Count(r => snapshot.Matches(r.Entry)), "ping filter hides unreachable server");
            Assert.Equal(1, vm.Servers.Count(r => new ServerFilter { Modded = ModdedFilter.Modded }.Matches(r.Entry)), "modded");

            vm.ToggleFavoriteCommand.Execute(alpha);
            Assert.True(alpha.IsFavorite, "row marked favorite");
            Assert.Equal(1, vm.Favorites.Count, "favorites list");
            Assert.True(store.Load().IsFavorite(alpha.Key), "favorite saved to disk");

            ui.NextPrompt = "Fast servers";
            vm.Filter.SavePresetCommand.Execute(null);
            Assert.Equal("Fast servers", store.Load().Presets.Single().Name);

            Assert.True(ui.Errors.Count == 0, "no error dialogs: " + string.Join("; ", ui.Errors));
            vm.Dispose();
        }
        finally
        {
            foreach (var f in fakes) f.Dispose();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Test]
    public static void Filter_LoadRaisesOneChange()
    {
        var vm = new FilterViewModel(new FakeUi(), new ServerFilter(), new List<FilterPreset>(), () => { });
        var count = 0;
        vm.Changed += () => count++;
        vm.Load(new ServerFilter { Search = "pve", HideFull = true, RequiredMods = ["cf", "expansion"] });
        Assert.Equal(1, count, "single change");
        Assert.Equal("cf, expansion", vm.RequiredMods);
        Assert.Equal(2, vm.Snapshot().RequiredMods.Count, "round trip");
        vm.Search = "x";
        Assert.Equal(2, count, "edits raise changes");
    }
}
