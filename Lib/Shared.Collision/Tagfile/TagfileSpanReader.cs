using System;
using System.Buffers.Binary;

namespace Shared.Collision.Tagfile;

public ref struct TagfileSpanReader
{
    private ReadOnlySpan<byte> _span;
    public int Offset;

    public TagfileSpanReader(ReadOnlySpan<byte> span)
    {
        _span = span;
        Offset = 0;
    }

    public byte ReadByte()
    {
        return _span[Offset++];
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        var result = _span.Slice(Offset, count);
        Offset += count;
        return result;
    }

    public float ReadSingle()
    {
        var result = BinaryPrimitives.ReadSingleLittleEndian(_span.Slice(Offset, 4));
        Offset += 4;
        return result;
    }

    public (ulong, bool) ParseVarInt()
    {
        byte input;
        bool hasMore;
        ulong result = 0;
        byte index = 0;
        do
        {
            input = _span[Offset++];
            hasMore = (byte)(input >> 7) == 1;
            result = ((ulong)(input & 0x7Fu) << (7 * index)) | result;
            index++;
        }
        while (hasMore);

        return (result >> 1, (byte)(result & 0x01) == 1);
    }
}
