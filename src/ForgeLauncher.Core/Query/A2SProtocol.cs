using System.Buffers.Binary;
using System.Text;

namespace ForgeLauncher.Core.Query;

public sealed record A2SInfo(
    string Name,
    string Map,
    string Folder,
    string Game,
    ushort AppId,
    int Players,
    int MaxPlayers,
    int Bots,
    bool Password,
    bool Vac,
    string Version,
    int? GamePort,
    ulong? SteamId,
    string Keywords,
    ulong? GameId);

public sealed record A2SPlayer(string Name, int Score, TimeSpan Duration);

/// <summary>
/// Steam server query (A2S) packet building and parsing.
/// "Message" below means a full response with the leading 0xFFFFFFFF header removed,
/// so message[0] is the response type byte.
/// </summary>
public static class A2SProtocol
{
    public const byte InfoRequest = 0x54;
    public const byte PlayersRequest = 0x55;
    public const byte RulesRequest = 0x56;

    public const byte InfoResponse = 0x49;
    public const byte PlayersResponse = 0x44;
    public const byte RulesResponse = 0x45;
    public const byte ChallengeResponse = 0x41;

    private static readonly byte[] InfoPayload = Encoding.ASCII.GetBytes("Source Engine Query\0");

    public static byte[] BuildInfoRequest(int? challenge = null)
    {
        var len = 5 + InfoPayload.Length + (challenge.HasValue ? 4 : 0);
        var buf = new byte[len];
        WriteHeader(buf, InfoRequest);
        InfoPayload.CopyTo(buf, 5);
        if (challenge.HasValue)
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(5 + InfoPayload.Length), challenge.Value);
        return buf;
    }

    public static byte[] BuildRulesRequest(int challenge = -1) => BuildChallengeRequest(RulesRequest, challenge);

    public static byte[] BuildPlayersRequest(int challenge = -1) => BuildChallengeRequest(PlayersRequest, challenge);

    private static byte[] BuildChallengeRequest(byte type, int challenge)
    {
        var buf = new byte[9];
        WriteHeader(buf, type);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(5), challenge);
        return buf;
    }

    private static void WriteHeader(byte[] buf, byte type)
    {
        buf[0] = 0xFF; buf[1] = 0xFF; buf[2] = 0xFF; buf[3] = 0xFF;
        buf[4] = type;
    }

    public static bool TryParseChallenge(ReadOnlySpan<byte> message, out int challenge)
    {
        challenge = 0;
        if (message.Length < 5 || message[0] != ChallengeResponse) return false;
        challenge = BinaryPrimitives.ReadInt32LittleEndian(message[1..]);
        return true;
    }

    public static A2SInfo ParseInfo(ReadOnlySpan<byte> message)
    {
        var r = new PacketReader(message);
        var type = r.ReadByte();
        if (type != InfoResponse) throw new A2SException($"Unexpected info response type 0x{type:X2}");

        r.ReadByte(); // protocol
        var name = r.ReadCString();
        var map = r.ReadCString();
        var folder = r.ReadCString();
        var game = r.ReadCString();
        var appId = r.ReadUInt16();
        int players = r.ReadByte();
        int maxPlayers = r.ReadByte();
        int bots = r.ReadByte();
        r.ReadByte(); // server type
        r.ReadByte(); // environment
        var password = r.ReadByte() != 0;
        var vac = r.ReadByte() != 0;
        var version = r.Remaining > 0 ? r.ReadCString() : "";

        int? gamePort = null;
        ulong? steamId = null;
        ulong? gameId = null;
        var keywords = "";

        if (r.Remaining > 0)
        {
            var edf = r.ReadByte();
            if ((edf & 0x80) != 0) gamePort = r.ReadUInt16();
            if ((edf & 0x10) != 0) steamId = r.ReadUInt64();
            if ((edf & 0x40) != 0)
            {
                r.ReadUInt16(); // spectator port
                r.ReadCString(); // spectator name
            }
            if ((edf & 0x20) != 0) keywords = r.ReadCString();
            if ((edf & 0x01) != 0) gameId = r.ReadUInt64();
        }

        return new A2SInfo(name, map, folder, game, appId, players, maxPlayers, bots,
            password, vac, version, gamePort, steamId, keywords, gameId);
    }

    /// <summary>
    /// Rules come back as raw bytes because DayZ packs binary mod data into some of them.
    /// Truncated responses return whatever was readable.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<byte[], byte[]>> ParseRules(ReadOnlySpan<byte> message)
    {
        var r = new PacketReader(message);
        var type = r.ReadByte();
        if (type != RulesResponse) throw new A2SException($"Unexpected rules response type 0x{type:X2}");

        var count = r.ReadUInt16();
        var list = new List<KeyValuePair<byte[], byte[]>>(count);
        try
        {
            for (var i = 0; i < count && r.Remaining > 0; i++)
            {
                var key = r.ReadCStringBytes().ToArray();
                var value = r.ReadCStringBytes().ToArray();
                list.Add(new(key, value));
            }
        }
        catch (A2SException)
        {
            // Some servers cut the rules list short; keep what we got.
        }
        return list;
    }

    public static IReadOnlyList<A2SPlayer> ParsePlayers(ReadOnlySpan<byte> message)
    {
        var r = new PacketReader(message);
        var type = r.ReadByte();
        if (type != PlayersResponse) throw new A2SException($"Unexpected players response type 0x{type:X2}");

        int count = r.ReadByte();
        var list = new List<A2SPlayer>(count);
        try
        {
            for (var i = 0; i < count && r.Remaining > 0; i++)
            {
                r.ReadByte(); // index
                var name = r.ReadCString();
                var score = r.ReadInt32();
                var seconds = r.ReadSingle();
                var duration = float.IsFinite(seconds) && seconds >= 0
                    ? TimeSpan.FromSeconds(seconds)
                    : TimeSpan.Zero;
                list.Add(new A2SPlayer(name, score, duration));
            }
        }
        catch (A2SException)
        {
        }
        return list;
    }
}

/// <summary>Reassembles Source-style split responses into one message.</summary>
public sealed class SplitPacketAssembler
{
    private readonly Dictionary<int, byte[]?[]> _pending = new();

    /// <summary>
    /// Feed one datagram. Returns the complete message (header stripped) once available, otherwise null.
    /// </summary>
    public byte[]? Feed(ReadOnlySpan<byte> datagram)
    {
        if (datagram.Length < 5) throw new A2SException("Datagram too short");
        var header = BinaryPrimitives.ReadInt32LittleEndian(datagram);

        if (header == -1) return datagram[4..].ToArray();
        if (header != -2) throw new A2SException($"Unknown packet header {header}");

        if (datagram.Length < 12) throw new A2SException("Split packet too short");
        var id = BinaryPrimitives.ReadInt32LittleEndian(datagram[4..]);
        if ((id & unchecked((int)0x80000000)) != 0)
            throw new A2SException("Compressed split responses are not supported");

        int total = datagram[8];
        int number = datagram[9];
        // Bytes 10-11 hold the max packet size (Source format); payload follows.
        if (total == 0 || number >= total) throw new A2SException("Invalid split packet numbering");

        if (!_pending.TryGetValue(id, out var parts) || parts.Length != total)
        {
            parts = new byte[]?[total];
            _pending[id] = parts;
        }
        parts[number] = datagram[12..].ToArray();

        foreach (var p in parts)
            if (p is null) return null;

        _pending.Remove(id);
        var full = parts.SelectMany(p => p!).ToArray();
        if (full.Length < 5 || BinaryPrimitives.ReadInt32LittleEndian(full) != -1)
            throw new A2SException("Reassembled split response has no header");
        return full[4..];
    }
}
