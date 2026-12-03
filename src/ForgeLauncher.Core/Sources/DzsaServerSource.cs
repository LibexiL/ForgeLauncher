using System.Net;
using System.Text.Json;
using ForgeLauncher.Core.Models;

namespace ForgeLauncher.Core.Sources;

/// <summary>
/// Pulls the full community server list (with mod lists) from the DZSA Launcher's public API.
/// One request gives every server and its mods, which A2S alone can't do quickly.
/// </summary>
public sealed class DzsaServerSource
{
    public const string DefaultUrl = "https://dayzsalauncher.com/api/v1/launcher/servers/dayz";

    private readonly HttpClient _http;

    public DzsaServerSource(HttpClient http) => _http = http;

    public static HttpClient CreateHttpClient(string userAgent)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return http;
    }

    /// <summary>Downloads the list. Returns the parsed servers and the raw JSON (for caching).</summary>
    public async Task<(IReadOnlyList<ServerEntry> Servers, byte[] RawJson)> FetchAsync(string? url = null, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(url ?? DefaultUrl, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var raw = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return (Parse(raw), raw);
    }

    public static IReadOnlyList<ServerEntry> Parse(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;

        if (Int(root, "status") is { } status && status != 0)
            throw new InvalidDataException($"Server list API returned status {status}");
        if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Server list API response has no result array");

        var list = new List<ServerEntry>(result.GetArrayLength());
        var seen = new HashSet<string>();
        foreach (var s in result.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object) continue;
            if (!s.TryGetProperty("endpoint", out var endpoint) || endpoint.ValueKind != JsonValueKind.Object) continue;

            var ip = Str(endpoint, "ip")?.Trim();
            var queryPort = Int(endpoint, "port") ?? 0;
            if (string.IsNullOrEmpty(ip) || queryPort <= 0) continue;

            var mods = new List<ModRef>();
            if (s.TryGetProperty("mods", out var modsElement) && modsElement.ValueKind == JsonValueKind.Array)
            {
                var ids = new HashSet<ulong>();
                foreach (var m in modsElement.EnumerateArray())
                {
                    if (m.ValueKind != JsonValueKind.Object) continue;
                    var id = ULong(m, "steamWorkshopId") ?? 0;
                    if (id == 0 || !ids.Add(id)) continue;
                    mods.Add(new ModRef(id, (Str(m, "name") ?? id.ToString()).Trim()));
                }
            }

            var gamePort = Int(s, "gamePort") ?? 0;
            var time = Str(s, "time")?.Trim();
            var entry = new ServerEntry
            {
                Ip = ip,
                QueryPort = queryPort,
                GamePort = gamePort > 0 ? gamePort : 2302,
                Name = (Str(s, "name") ?? "").Trim(),
                Map = (Str(s, "map") ?? "").Trim(),
                Players = Math.Max(0, Int(s, "players") ?? 0),
                MaxPlayers = Math.Max(0, Int(s, "maxPlayers") ?? 0),
                Version = Str(s, "version") ?? "",
                Time = string.IsNullOrEmpty(time) ? null : time,
                Password = Bool(s, "password"),
                FirstPersonOnly = Bool(s, "firstPersonOnly"),
                BattlEye = Bool(s, "battlEye"),
                IsOfficial = string.Equals(Str(s, "shard"), "public", StringComparison.OrdinalIgnoreCase),
                Mods = mods,
                ModsKnown = true,
                Source = ServerSource.ServerList,
            };

            if (seen.Add(entry.Key)) list.Add(entry);
        }
        return list;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;

    private static int? Int(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return (int)d;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var p)) return p;
        return null;
    }

    private static ulong? ULong(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetUInt64(out var u)) return u;
        if (v.ValueKind == JsonValueKind.String && ulong.TryParse(v.GetString(), out var p)) return p;
        return null;
    }

    private static bool Bool(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return false;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => v.TryGetInt32(out var i) && i != 0,
            JsonValueKind.String => bool.TryParse(v.GetString(), out var b) ? b : v.GetString() == "1",
            _ => false,
        };
    }
}
