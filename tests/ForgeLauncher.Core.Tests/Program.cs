using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using ForgeLauncher.Core.Filtering;
using ForgeLauncher.Core.Game;
using ForgeLauncher.Core.Launch;
using ForgeLauncher.Core.Models;
using ForgeLauncher.Core.Query;
using ForgeLauncher.Core.Sources;
using ForgeLauncher.Core.Storage;

namespace ForgeLauncher.Core.Tests;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute;

internal static class Program
{
    private static async Task<int> Main()
    {
        var tests = new[] { typeof(Tests), typeof(ViewModelTests), typeof(XamlBindingTests) }
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<TestAttribute>() is not null)
            .OrderBy(m => m.Name)
            .ToList();

        var failed = 0;
        foreach (var test in tests)
        {
            try
            {
                var result = test.Invoke(null, null);
                if (result is Task task) await task;
                Console.WriteLine($"  PASS  {test.Name}");
            }
            catch (Exception ex)
            {
                failed++;
                var inner = ex is TargetInvocationException { InnerException: { } ie } ? ie : ex;
                Console.WriteLine($"  FAIL  {test.Name}: {inner.GetType().Name}: {inner.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{tests.Count - failed}/{tests.Count} passed");
        return failed == 0 ? 0 : 1;
    }
}

internal static class Assert
{
    public static void Equal<T>(T expected, T actual, string? what = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what ?? "value"}: expected <{expected}> but got <{actual}>");
    }

    public static void True(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void False(bool condition, string message) => True(!condition, message);

    public static void Throws<TEx>(Action action) where TEx : Exception
    {
        try
        {
            action();
        }
        catch (TEx)
        {
            return;
        }
        throw new Exception($"expected {typeof(TEx).Name}");
    }
}

/// <summary>Builds fake A2S packets the way a DayZ server would.</summary>
internal static class Fake
{
    public static byte[] InfoMessage(string name, int players, int maxPlayers, string keywords, ushort gamePort = 2302)
    {
        var ms = new MemoryStream();
        void B(byte b) => ms.WriteByte(b);
        void S(string s) { var x = Encoding.UTF8.GetBytes(s); ms.Write(x); B(0); }
        void U16(ushort v) { Span<byte> t = stackalloc byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(t, v); ms.Write(t); }
        void U64(ulong v) { Span<byte> t = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(t, v); ms.Write(t); }

        B(0x49); B(17);
        S(name); S("chernarusplus"); S("dayz"); S("DayZ");
        U16(unchecked((ushort)221100)); // appid is 16-bit in A2S_INFO; the real id is in the game id field
        B((byte)players); B((byte)maxPlayers); B(0);
        B((byte)'d'); B((byte)'w'); B(0); B(1);
        S("1.28.160123");
        B(0x80 | 0x10 | 0x20 | 0x01);
        U16(gamePort);
        U64(90000000000000001);
        S(keywords);
        U64(221100);
        return ms.ToArray();
    }

    public static byte[] WithHeader(byte[] message) => [0xFF, 0xFF, 0xFF, 0xFF, .. message];

    /// <summary>The binary mod payload before escaping.</summary>
    public static byte[] ModPayload(params (ulong Id, string Name)[] mods)
    {
        var ms = new MemoryStream();
        ms.WriteByte(2);      // protocol version
        ms.WriteByte(0);      // overflow
        ms.WriteByte(0x02); ms.WriteByte(0x00); // one DLC flag
        ms.Write(BitConverter.GetBytes(0xDEADBEEFu));
        ms.WriteByte((byte)mods.Length);
        foreach (var (id, name) in mods)
        {
            ms.Write(BitConverter.GetBytes(0x01020304u)); // hash with 0x01 bytes to exercise escaping
            ms.WriteByte(4);
            ms.Write(BitConverter.GetBytes((uint)id));
            var n = Encoding.UTF8.GetBytes(name);
            ms.WriteByte((byte)n.Length);
            ms.Write(n);
        }
        ms.WriteByte(0); // signatures
        return ms.ToArray();
    }

    public static byte[] Escape(byte[] data)
    {
        var o = new List<byte>();
        foreach (var b in data)
        {
            switch (b)
            {
                case 0x01: o.Add(0x01); o.Add(0x01); break;
                case 0x00: o.Add(0x01); o.Add(0x02); break;
                case 0xFF: o.Add(0x01); o.Add(0x03); break;
                default: o.Add(b); break;
            }
        }
        return o.ToArray();
    }

    /// <summary>Full A2S_RULES message with the mod payload split into chunks plus normal text rules.</summary>
    public static byte[] RulesMessage(byte[] modPayload, int chunks)
    {
        var escaped = Escape(modPayload);
        var size = (int)Math.Ceiling(escaped.Length / (double)chunks);
        var rules = new List<(byte[] K, byte[] V)>();
        for (var i = 0; i < chunks; i++)
        {
            var part = escaped.Skip(i * size).Take(size).ToArray();
            rules.Add(([(byte)(i + 1), (byte)chunks], part));
        }
        rules.Reverse(); // decoder must sort
        rules.Add((Encoding.ASCII.GetBytes("requiredVersion"), Encoding.ASCII.GetBytes("128")));
        rules.Add((Encoding.ASCII.GetBytes("island"), Encoding.ASCII.GetBytes("chernarusplus")));

        var ms = new MemoryStream();
        ms.WriteByte(0x45);
        ms.Write(BitConverter.GetBytes((ushort)rules.Count));
        foreach (var (k, v) in rules)
        {
            ms.Write(k); ms.WriteByte(0);
            ms.Write(v); ms.WriteByte(0);
        }
        return ms.ToArray();
    }

    public static List<byte[]> Split(byte[] fullMessageWithHeader, int partSize, int id = 77)
    {
        var parts = fullMessageWithHeader.Chunk(partSize).ToList();
        return parts.Select((p, n) =>
        {
            var h = new byte[12];
            BinaryPrimitives.WriteInt32LittleEndian(h, -2);
            BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(4), id);
            h[8] = (byte)parts.Count;
            h[9] = (byte)n;
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(10), 1248);
            return h.Concat(p).ToArray();
        }).ToList();
    }

    public static ServerEntry Server(string name = "Test", int players = 10, int max = 60, params (ulong, string)[] mods) => new()
    {
        Ip = "1.2.3.4",
        QueryPort = 27016,
        GamePort = 2302,
        Name = name,
        Map = "chernarusplus",
        Players = players,
        MaxPlayers = max,
        Version = "1.28.160123",
        Time = "12:30",
        Mods = mods.Select(m => new ModRef(m.Item1, m.Item2)).ToList(),
        ModsKnown = true,
    };
}

/// <summary>A tiny UDP server on loopback that speaks enough A2S for the client tests.</summary>
internal sealed class FakeA2SServer : IDisposable
{
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _cts = new();
    private const int Challenge = 0x11223344;

    public IPEndPoint Endpoint => (IPEndPoint)_udp.Client.LocalEndPoint!;

    public FakeA2SServer(byte[] infoMessage, byte[] rulesMessage, int splitSize)
    {
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await _udp.ReceiveAsync(_cts.Token); } catch { return; }
                var req = r.Buffer;
                var type = req[4];
                var hasChallenge = req.Length >= 4 &&
                                   BinaryPrimitives.ReadInt32LittleEndian(req.AsSpan(req.Length - 4)) == Challenge;
                if (!hasChallenge)
                {
                    var c = new byte[9];
                    BinaryPrimitives.WriteInt32LittleEndian(c, -1);
                    c[4] = 0x41;
                    BinaryPrimitives.WriteInt32LittleEndian(c.AsSpan(5), Challenge);
                    await _udp.SendAsync(c, r.RemoteEndPoint);
                    continue;
                }

                if (type == 0x54)
                {
                    await _udp.SendAsync(Fake.WithHeader(infoMessage), r.RemoteEndPoint);
                }
                else if (type == 0x56)
                {
                    foreach (var part in Fake.Split(Fake.WithHeader(rulesMessage), splitSize).AsEnumerable().Reverse())
                        await _udp.SendAsync(part, r.RemoteEndPoint);
                }
            }
        });
    }

    public void Dispose()
    {
        _cts.Cancel();
        _udp.Dispose();
    }
}

public static class Tests
{
    [Test]
    public static void Info_ParsesDayZResponse()
    {
        var msg = Fake.InfoMessage("My Server", 42, 60, "battleye,no3rd,privHive,mod,15:20", 2402);
        var info = A2SProtocol.ParseInfo(msg);
        Assert.Equal("My Server", info.Name);
        Assert.Equal("chernarusplus", info.Map);
        Assert.Equal(42, info.Players);
        Assert.Equal(60, info.MaxPlayers);
        Assert.Equal(2402, info.GamePort ?? 0, "game port");
        Assert.Equal("1.28.160123", info.Version);
        Assert.Equal((ulong)221100, info.GameId ?? 0, "game id");

        var tags = DayZTags.Parse(info.Keywords);
        Assert.True(tags.BattlEye && tags.FirstPersonOnly && tags.PrivateHive && tags.Modded, "tags");
        Assert.Equal("15:20", tags.Time);
    }

    [Test]
    public static void Info_RejectsTruncatedPacket()
    {
        var msg = Fake.InfoMessage("X", 1, 2, "");
        Assert.Throws<A2SException>(() => A2SProtocol.ParseInfo(msg.AsSpan(0, 8)));
    }

    [Test]
    public static void Challenge_Parses()
    {
        byte[] msg = [0x41, 0x78, 0x56, 0x34, 0x12];
        Assert.True(A2SProtocol.TryParseChallenge(msg, out var c), "challenge");
        Assert.Equal(0x12345678, c);
        Assert.False(A2SProtocol.TryParseChallenge([0x49, 0, 0, 0, 0], out _), "not a challenge");
    }

    [Test]
    public static void Requests_HaveCorrectShape()
    {
        var info = A2SProtocol.BuildInfoRequest(0x01020304);
        Assert.Equal(0x54, (int)info[4]);
        Assert.Equal(0x01020304, BinaryPrimitives.ReadInt32LittleEndian(info.AsSpan(info.Length - 4)));
        Assert.Equal(25 + 4, info.Length, "info length");
        var rules = A2SProtocol.BuildRulesRequest();
        Assert.Equal(-1, BinaryPrimitives.ReadInt32LittleEndian(rules.AsSpan(5)));
    }

    [Test]
    public static void Split_ReassemblesOutOfOrder()
    {
        var full = Fake.WithHeader(Fake.InfoMessage("Split", 5, 10, "x"));
        var parts = Fake.Split(full, 20);
        Assert.True(parts.Count > 2, "need several parts");
        var asm = new SplitPacketAssembler();
        byte[]? result = null;
        foreach (var p in parts.AsEnumerable().Reverse())
            result = asm.Feed(p) ?? result;
        Assert.True(result is not null, "assembled");
        Assert.Equal("Split", A2SProtocol.ParseInfo(result!).Name);
    }

    [Test]
    public static void Rules_DecodesDayZMods()
    {
        var payload = Fake.ModPayload((1559212036, "@CF"), (2116157322, "DayZ-Expansion-Core"), (0x01FF0001, "Weird\u00e9"));
        var message = Fake.RulesMessage(payload, 3);
        var rules = A2SProtocol.ParseRules(message);
        var decoded = DayZRulesDecoder.Decode(rules);

        Assert.Equal(3, decoded.Mods.Count, "mod count");
        Assert.Equal(1559212036UL, decoded.Mods[0].WorkshopId);
        Assert.Equal("CF", decoded.Mods[0].Name);
        Assert.Equal("DayZ-Expansion-Core", decoded.Mods[1].Name);
        Assert.Equal(0x01FF0001UL, decoded.Mods[2].WorkshopId, "escaped id");
        Assert.Equal("Weird\u00e9", decoded.Mods[2].Name);
        Assert.True(decoded.ModListComplete, "complete");
        Assert.Equal("128", decoded.RequiredVersion);
        Assert.Equal("chernarusplus", decoded.Island);
    }

    [Test]
    public static void Rules_TruncatedListKeepsWhatItCan()
    {
        var payload = Fake.ModPayload((111, "A"), (222, "B"));
        var cut = payload.Take(payload.Length - 3).ToArray();
        var decoded = DayZRulesDecoder.Decode(A2SProtocol.ParseRules(Fake.RulesMessage(cut, 1)));
        Assert.Equal(1, decoded.Mods.Count, "mods before the cut");
        Assert.False(decoded.ModListComplete, "flagged incomplete");
    }

    [Test]
    public static void Rules_VanillaServerHasNoMods()
    {
        var ms = new MemoryStream();
        ms.WriteByte(0x45);
        ms.Write(BitConverter.GetBytes((ushort)1));
        ms.Write(Encoding.ASCII.GetBytes("island\0chernarusplus\0"));
        var decoded = DayZRulesDecoder.Decode(A2SProtocol.ParseRules(ms.ToArray()));
        Assert.Equal(0, decoded.Mods.Count);
        Assert.True(decoded.ModListComplete, "complete");
    }

    [Test]
    public static async Task Client_QueriesFakeServerWithChallengeAndSplit()
    {
        var info = Fake.InfoMessage("Loopback", 3, 50, "battleye,12:00");
        var rules = Fake.RulesMessage(Fake.ModPayload((1559212036, "@CF"), (1564026768, "@Community-Online-Tools")), 2);
        using var server = new FakeA2SServer(info, rules, splitSize: 40);
        var client = new A2SClient { Timeout = TimeSpan.FromSeconds(3) };

        var (parsed, ping) = await client.QueryInfoAsync(server.Endpoint);
        Assert.Equal("Loopback", parsed.Name);
        Assert.True(ping >= 0, "ping");

        var dayz = await client.QueryDayZRulesAsync(server.Endpoint);
        Assert.Equal(2, dayz.Mods.Count, "mods via split rules");
        Assert.Equal("Community-Online-Tools", dayz.Mods[1].Name);
    }

    [Test]
    public static async Task Client_TimesOutOnSilence()
    {
        using var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var client = new A2SClient { Timeout = TimeSpan.FromMilliseconds(300) };
        var threw = false;
        try { await client.QueryInfoAsync((IPEndPoint)silent.Client.LocalEndPoint!); }
        catch (TimeoutException) { threw = true; }
        Assert.True(threw, "timeout");
    }

    [Test]
    public static async Task Pinger_HandlesChallengeAndReportsResults()
    {
        var servers = Enumerable.Range(0, 5)
            .Select(i => new FakeA2SServer(Fake.InfoMessage($"S{i}", i, 60, ""), Fake.RulesMessage(Fake.ModPayload(), 1), 1000))
            .ToList();
        try
        {
            var results = new System.Collections.Concurrent.ConcurrentBag<PingResult>();
            var pinger = new A2SPinger { RatePerSecond = 1000, ReplyTimeout = TimeSpan.FromSeconds(1) };
            var endpoints = servers.Select(s => s.Endpoint).ToList();
            endpoints.Add(new IPEndPoint(IPAddress.Loopback, 9)); // nobody home
            await pinger.PingAllAsync(endpoints, results.Add);
            Assert.Equal(5, results.Count, "replies");
            Assert.True(results.Select(r => r.Info.Name).OrderBy(x => x).SequenceEqual(["S0", "S1", "S2", "S3", "S4"]), "names");
        }
        finally
        {
            servers.ForEach(s => s.Dispose());
        }
    }

    [Test]
    public static void Dzsa_ParsesAndToleratesOddTypes()
    {
        const string json = """
        {
          "status": 0,
          "result": [
            {
              "name": " Fancy Server | PVE ",
              "map": "deerisle",
              "players": 40, "maxPlayers": "60",
              "endpoint": { "ip": "10.0.0.1", "port": 27016 },
              "gamePort": 2302,
              "version": "1.28.160123",
              "time": "21:05",
              "password": false, "firstPersonOnly": 1, "battlEye": true,
              "shard": "private",
              "mods": [
                { "name": "@CF", "steamWorkshopId": 1559212036 },
                { "name": "Dupe", "steamWorkshopId": "1559212036" },
                { "name": "DeerIsle", "steamWorkshopId": "1602372463" }
              ],
              "unknownField": { "nested": [1, 2, 3] }
            },
            { "name": "Official", "endpoint": { "ip": "10.0.0.2", "port": 27016 }, "shard": "public", "mods": [] },
            { "name": "No endpoint" },
            { "name": "Duplicate", "endpoint": { "ip": "10.0.0.1", "port": 27016 } }
          ]
        }
        """;
        var list = DzsaServerSource.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Equal(2, list.Count, "servers");
        var s = list[0];
        Assert.Equal("Fancy Server | PVE", s.Name);
        Assert.Equal(60, s.MaxPlayers);
        Assert.True(s.FirstPersonOnly && s.BattlEye && !s.IsOfficial, "flags");
        Assert.Equal(2, s.Mods.Count, "deduped mods");
        Assert.Equal(21, s.Hour ?? -1, "hour");
        Assert.True(s.IsNight, "night");
        Assert.True(list[1].IsOfficial, "official");
        Assert.Equal(2302, list[1].GamePort, "default game port");
    }

    [Test]
    public static void Dzsa_BadStatusThrows()
    {
        Assert.Throws<InvalidDataException>(() => DzsaServerSource.Parse("{\"status\":1,\"result\":[]}"u8));
    }

    [Test]
    public static void Filter_SearchAndMods()
    {
        var s = Fake.Server("Bex's Expansion PVE", 10, 60, (1559212036, "CF"), (2116157322, "DayZ-Expansion-Core"));
        Assert.True(new ServerFilter { Search = "bex pve" }.Matches(s), "words anywhere in name");
        Assert.True(new ServerFilter { Search = "expansion-core" }.Matches(s), "mod name search");
        Assert.True(new ServerFilter { Search = "1.2.3.4:2302" }.Matches(s), "address search");
        Assert.False(new ServerFilter { Search = "namalsk" }.Matches(s), "no match");
        Assert.True(new ServerFilter { RequiredMods = ["expansion"] }.Matches(s), "required by name");
        Assert.True(new ServerFilter { RequiredMods = ["@1559212036"] }.Matches(s), "required by id");
        Assert.False(new ServerFilter { RequiredMods = ["trader"] }.Matches(s), "missing required");
        Assert.False(new ServerFilter { ExcludedMods = ["cf"] }.Matches(s), "excluded");
        Assert.False(new ServerFilter { Modded = ModdedFilter.Vanilla }.Matches(s), "vanilla only");
        Assert.False(new ServerFilter { MaxMods = 1 }.Matches(s), "max mods");
    }

    [Test]
    public static void Filter_PlayersPingFlagsTime()
    {
        var s = Fake.Server(players: 60, max: 60);
        Assert.False(new ServerFilter { HideFull = true }.Matches(s), "full hidden");
        Assert.False(new ServerFilter { MaxPlayers = 50 }.Matches(s), "max players");
        Assert.True(new ServerFilter { MinPlayers = 60 }.Matches(s), "min players");

        s.Ping = null;
        var pingFilter = new ServerFilter { MaxPing = 100 };
        Assert.True(pingFilter.Matches(s, new FilterContext { PingInProgress = true }), "unpinged kept while pinging");
        Assert.False(pingFilter.Matches(s, new FilterContext { PingInProgress = false }), "unreachable hidden after");
        s.Ping = 150;
        Assert.False(pingFilter.Matches(s), "too slow");
        s.Ping = 40;
        Assert.True(pingFilter.Matches(s), "fast enough");

        Assert.True(new ServerFilter { TimeOfDay = TimeOfDayFilter.Day }.Matches(s), "12:30 is day");
        Assert.False(new ServerFilter { TimeOfDay = TimeOfDayFilter.Night }.Matches(s), "12:30 isn't night");
        s.FirstPersonOnly = true;
        Assert.False(new ServerFilter { Perspective = PerspectiveFilter.ThirdPerson }.Matches(s), "1pp hidden from 3pp");
        s.IsOfficial = true;
        Assert.False(new ServerFilter { Kind = ServerKindFilter.Community }.Matches(s), "official hidden");
    }

    [Test]
    public static void Filter_Version()
    {
        var s = Fake.Server();
        var f = new ServerFilter { HideWrongVersion = true };
        Assert.True(f.Matches(s, new FilterContext { GameVersion = "1.28.161000" }), "same major.minor");
        Assert.False(f.Matches(s, new FilterContext { GameVersion = "1.29.100" }), "different minor");
        Assert.True(f.Matches(s, new FilterContext()), "unknown game version");
    }

    [Test]
    public static void Filter_CloneIsDeep()
    {
        var f = new ServerFilter { RequiredMods = ["cf"] };
        var c = f.Clone();
        c.RequiredMods.Add("x");
        Assert.Equal(1, f.RequiredMods.Count, "original untouched");
        Assert.Equal(2, ServerFilter.ParseModList("cf, expansion;").Count, "parse list");
    }

    [Test]
    public static void Launch_BuildsArgs()
    {
        var settings = new LaunchSettings { ProfileName = "Bex", WorldEmpty = true, CpuCount = 6, CustomArgs = "-doLogs \"-profiles=C:\\My Logs\"" };
        var game = LaunchArgsBuilder.BuildGameArgs(settings, new ConnectTarget("1.2.3.4", 2402, "pass word"),
            [@"!forge\@1559212036", @"!forge\@1564026768"]);

        Assert.Equal("-connect=1.2.3.4", game[0]);
        Assert.Equal("-port=2402", game[1]);
        Assert.Equal("-password=pass word", game[2]);
        Assert.Equal("-name=Bex", game[3]);
        Assert.Equal(@"-mod=!forge\@1559212036;!forge\@1564026768", game[4]);
        Assert.True(game.Contains("-world=empty") && game.Contains("-cpuCount=6"), "options");
        Assert.Equal(@"-profiles=C:\My Logs", game[^1]);

        var steam = LaunchArgsBuilder.BuildSteamArgs(game);
        Assert.Equal("-applaunch", steam[0]);
        Assert.Equal("221100", steam[1]);
        Assert.Equal("-nolauncher", steam[2]);

        var direct = LaunchArgsBuilder.BuildDirectArgs(settings, game);
        Assert.Equal("-exe", direct[3]);
        Assert.Equal("DayZ_x64.exe", direct[4]);

        var line = LaunchArgsBuilder.ToCommandLine(["-a", "b c", "say \"hi\"", @"C:\dir\"]);
        Assert.Equal("-a \"b c\" \"say \\\"hi\\\"\" C:\\dir\\", line);
    }

    [Test]
    public static void Locator_ParsesLibraryFolders()
    {
        const string vdf = """
        "libraryfolders"
        {
            "0"
            {
                "path"		"C:\\Program Files (x86)\\Steam"
                "apps" { "228980" "123" }
            }
            "1"
            {
                "path"		"D:\\SteamLibrary"
            }
        }
        """;
        var paths = DayZLocator.ParseLibraryPaths(vdf).ToList();
        Assert.Equal(2, paths.Count, "paths");
        Assert.Equal(@"C:\Program Files (x86)\Steam", paths[0]);
        Assert.Equal(@"D:\SteamLibrary", paths[1]);
    }

    [Test]
    public static void Settings_RoundTripAndCorruptRecovery()
    {
        var dir = Path.Combine(Path.GetTempPath(), "forgelauncher-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(dir);
            var s = store.Load();
            s.Launch.ProfileName = "Bex";
            s.Filter.RequiredMods = ["expansion"];
            s.Presets.Add(new FilterPreset { Name = "PVE", Filter = new ServerFilter { Search = "pve", Kind = ServerKindFilter.Community } });
            s.ToggleFavorite(new SavedServer { Ip = "1.2.3.4", QueryPort = 27016, GamePort = 2302, Name = "Fav" });
            for (var i = 0; i < 60; i++)
                s.AddHistory(new SavedServer { Ip = "5.6.7.8", QueryPort = 27000 + i, GamePort = 2302, Name = $"H{i}" });
            s.AddHistory(new SavedServer { Ip = "5.6.7.8", QueryPort = 27010, Name = "again" });
            store.Save(s);

            var loaded = store.Load();
            Assert.Equal("Bex", loaded.Launch.ProfileName);
            Assert.Equal("expansion", loaded.Filter.RequiredMods.Single());
            Assert.Equal(ServerKindFilter.Community, loaded.Presets[0].Filter.Kind);
            Assert.True(loaded.IsFavorite("1.2.3.4:27016"), "favorite kept");
            Assert.Equal(AppSettings.MaxHistory, loaded.History.Count, "history capped");
            Assert.Equal("again", loaded.History[0].Name, "most recent first, deduped");

            File.WriteAllText(store.SettingsPath, "{ not json");
            var recovered = store.Load();
            Assert.Equal("Survivor", recovered.Launch.ProfileName, "defaults after corruption");
            Assert.True(File.Exists(store.SettingsPath + ".bak"), "backup kept");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void ModLinker_LinksAndPrunes()
    {
        var root = Path.Combine(Path.GetTempPath(), "forgelauncher-link-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dayz = Directory.CreateDirectory(Path.Combine(root, "DayZ")).FullName;
            var modA = Directory.CreateDirectory(Path.Combine(root, "workshop", "111")).FullName;
            var modB = Directory.CreateDirectory(Path.Combine(root, "workshop", "222")).FullName;
            File.WriteAllText(Path.Combine(modA, "mod.cpp"), "a");

            var linker = new ModLinker(dayz);
            var rel = linker.EnsureLink(111, modA);
            Assert.Equal(Path.Combine("!forge", "@111"), rel);
            Assert.True(File.Exists(Path.Combine(dayz, rel, "mod.cpp")), "link resolves");
            Assert.Equal(rel, linker.EnsureLink(111, modA), "idempotent");

            linker.EnsureLink(222, modB);
            Directory.Delete(modB);
            Assert.Equal(1, linker.Prune(), "broken link pruned");
            Assert.Equal(1, linker.Prune(new HashSet<ulong>()), "unwanted link pruned");
            Assert.True(File.Exists(Path.Combine(modA, "mod.cpp")), "prune never deletes mod files");

            Directory.CreateDirectory(Path.Combine(linker.LinkRoot, "@333"));
            Assert.Equal(0, linker.Prune(new HashSet<ulong>()), "real folders left alone");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
