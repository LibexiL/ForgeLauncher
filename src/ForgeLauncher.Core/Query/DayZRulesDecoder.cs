using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using ForgeLauncher.Core.Models;

namespace ForgeLauncher.Core.Query;

public sealed record DayZRules(
    IReadOnlyList<ModRef> Mods,
    bool ModListComplete,
    string? RequiredVersion,
    string? RequiredBuild,
    string? Island);

/// <summary>
/// Decodes the mod list DayZ hides in A2S_RULES. Mods are packed into binary chunks whose
/// keys are two bytes (chunk index, chunk count), escaped so they contain no 0x00 bytes.
/// Layout follows the Arma 3 server browser protocol v3 that DayZ reuses.
/// </summary>
public static class DayZRulesDecoder
{
    public static DayZRules Decode(IReadOnlyList<KeyValuePair<byte[], byte[]>> rules)
    {
        var chunks = new List<(int Index, byte[] Value)>();
        var text = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in rules)
        {
            if (IsBinaryChunkKey(key))
                chunks.Add((key[0] | (key[1] << 8), value));
            else
                text[Encoding.UTF8.GetString(key)] = Encoding.UTF8.GetString(value);
        }

        chunks.Sort((a, b) => a.Index.CompareTo(b.Index));
        var raw = chunks.SelectMany(c => c.Value).ToArray();
        var (mods, complete) = chunks.Count == 0 ? (new List<ModRef>(), true) : DecodeMods(Unescape(raw));

        text.TryGetValue("requiredVersion", out var requiredVersion);
        text.TryGetValue("requiredBuild", out var requiredBuild);
        text.TryGetValue("island", out var island);
        return new DayZRules(mods, complete, requiredVersion, requiredBuild, island);
    }

    private static bool IsBinaryChunkKey(byte[] key)
    {
        if (key.Length != 2) return false;
        // Real rule names are words; chunk keys are small binary numbers.
        return !(char.IsAsciiLetter((char)key[0]) && char.IsAsciiLetter((char)key[1]));
    }

    internal static byte[] Unescape(ReadOnlySpan<byte> data)
    {
        var output = new List<byte>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            var b = data[i];
            if (b == 0x01 && i + 1 < data.Length)
            {
                var next = data[i + 1];
                switch (next)
                {
                    case 0x01: output.Add(0x01); i++; continue;
                    case 0x02: output.Add(0x00); i++; continue;
                    case 0x03: output.Add(0xFF); i++; continue;
                }
            }
            output.Add(b);
        }
        return output.ToArray();
    }

    private static (List<ModRef> Mods, bool Complete) DecodeMods(byte[] payload)
    {
        var mods = new List<ModRef>();
        var r = new PacketReader(payload);
        try
        {
            r.ReadByte(); // protocol version
            r.ReadByte(); // overflow flags
            var dlcFlags = r.ReadUInt16();
            for (var i = 0; i < BitOperations.PopCount(dlcFlags); i++)
                r.ReadUInt32(); // dlc hash

            int count = r.ReadByte();
            for (var i = 0; i < count; i++)
            {
                r.ReadUInt32(); // mod hash
                var idInfo = r.ReadByte();
                var idBytes = r.ReadBytes(idInfo & 0x0F);
                ulong id = 0;
                for (var b = 0; b < idBytes.Length && b < 8; b++)
                    id |= (ulong)idBytes[b] << (8 * b);

                int nameLength = r.ReadByte();
                var name = Encoding.UTF8.GetString(r.ReadBytes(nameLength));
                if (id != 0) mods.Add(new ModRef(id, CleanName(name)));
            }
            return (mods, true);
        }
        catch (A2SException)
        {
            // Server truncated the list (it overflowed the packet). Use what we have.
            return (mods, false);
        }
    }

    private static string CleanName(string name) => name.Trim().TrimStart('@');
}

/// <summary>Facts packed into a DayZ server's A2S keywords (Steam game tags).</summary>
public sealed record DayZTags(
    bool BattlEye,
    bool FirstPersonOnly,
    bool PrivateHive,
    bool Modded,
    string? Time)
{
    private static readonly Regex TimePattern = new(@"^\d{1,2}:\d{2}$", RegexOptions.Compiled);

    public static DayZTags Parse(string? keywords)
    {
        if (string.IsNullOrWhiteSpace(keywords)) return new DayZTags(false, false, false, false, null);

        var tags = keywords.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        bool Has(string t) => tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase));

        return new DayZTags(
            BattlEye: Has("battleye"),
            FirstPersonOnly: Has("no3rd"),
            PrivateHive: Has("privHive"),
            Modded: Has("mod"),
            Time: tags.FirstOrDefault(t => TimePattern.IsMatch(t)));
    }
}
