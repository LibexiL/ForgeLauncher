using System.Buffers.Binary;
using System.Text;

namespace ForgeLauncher.Core.Query;

public sealed class A2SException : Exception
{
    public A2SException(string message) : base(message) { }
}

/// <summary>Little-endian reader over a Steam query packet.</summary>
internal ref struct PacketReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _pos;

    public PacketReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _pos = 0;
    }

    public int Position => _pos;
    public int Remaining => _data.Length - _pos;

    public byte ReadByte()
    {
        Ensure(1);
        return _data[_pos++];
    }

    public short ReadInt16()
    {
        Ensure(2);
        var v = BinaryPrimitives.ReadInt16LittleEndian(_data[_pos..]);
        _pos += 2;
        return v;
    }

    public ushort ReadUInt16()
    {
        Ensure(2);
        var v = BinaryPrimitives.ReadUInt16LittleEndian(_data[_pos..]);
        _pos += 2;
        return v;
    }

    public int ReadInt32()
    {
        Ensure(4);
        var v = BinaryPrimitives.ReadInt32LittleEndian(_data[_pos..]);
        _pos += 4;
        return v;
    }

    public uint ReadUInt32()
    {
        Ensure(4);
        var v = BinaryPrimitives.ReadUInt32LittleEndian(_data[_pos..]);
        _pos += 4;
        return v;
    }

    public ulong ReadUInt64()
    {
        Ensure(8);
        var v = BinaryPrimitives.ReadUInt64LittleEndian(_data[_pos..]);
        _pos += 8;
        return v;
    }

    public float ReadSingle()
    {
        Ensure(4);
        var v = BinaryPrimitives.ReadSingleLittleEndian(_data[_pos..]);
        _pos += 4;
        return v;
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        Ensure(count);
        var s = _data.Slice(_pos, count);
        _pos += count;
        return s;
    }

    public ReadOnlySpan<byte> ReadCStringBytes()
    {
        var end = _data[_pos..].IndexOf((byte)0);
        if (end < 0) throw new A2SException("Unterminated string in packet");
        var s = _data.Slice(_pos, end);
        _pos += end + 1;
        return s;
    }

    public string ReadCString() => Encoding.UTF8.GetString(ReadCStringBytes());

    private readonly void Ensure(int count)
    {
        if (count < 0 || _pos + count > _data.Length)
            throw new A2SException("Packet truncated");
    }
}
