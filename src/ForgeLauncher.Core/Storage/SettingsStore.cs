using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForgeLauncher.Core.Storage;

/// <summary>Reads and writes settings.json plus the cached server list under %AppData%\ForgeLauncher.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string? directory = null)
    {
        Directory = directory ?? DefaultDirectory;
    }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ForgeLauncher");

    public string Directory { get; }
    public string SettingsPath => Path.Combine(Directory, "settings.json");
    public string ServerCachePath => Path.Combine(Directory, "servers-cache.json");

    /// <summary>Loads settings. A missing or corrupt file gives defaults (the corrupt one is kept as .bak).</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            TryBackup(SettingsPath);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        System.IO.Directory.CreateDirectory(Directory);
        WriteAtomic(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(settings, Options));
    }

    public byte[]? LoadServerCache()
    {
        try
        {
            return File.Exists(ServerCachePath) ? File.ReadAllBytes(ServerCachePath) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public DateTime? ServerCacheTimeUtc =>
        File.Exists(ServerCachePath) ? File.GetLastWriteTimeUtc(ServerCachePath) : null;

    public void SaveServerCache(byte[] rawJson)
    {
        System.IO.Directory.CreateDirectory(Directory);
        WriteAtomic(ServerCachePath, rawJson);
    }

    private static void WriteAtomic(string path, byte[] data)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }

    private static void TryBackup(string path)
    {
        try
        {
            if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        }
        catch (IOException)
        {
        }
    }
}
