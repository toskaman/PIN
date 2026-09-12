using System;
using System.Buffers.Binary;
using System.Text;
using MatrixServer.Packets;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Matrix;

public class MatrixHandshakeTests
{
    [Fact]
    public void MatrixPacketPoke_Deserialization_ParsesCorrectly()
    {
        // 4 bytes SocketId (0), 4 bytes "POKE", 2 bytes UnkVersion, 2 bytes ProtocolVersion
        byte[] raw = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0, 4), 0);
        Encoding.ASCII.GetBytes("POKE").CopyTo(raw, 4);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(8, 2), 0x0004);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(10, 2), 0xB968);

        var poke = Deserializer.ReadStruct<MatrixPacketPoke>(raw);

        Assert.Equal(0u, poke.SocketID);
        Assert.Equal("POKE", poke.Type);
        Assert.Equal((ushort)0x0004, poke.UnkVersion);
        Assert.Equal((ushort)0xB968, poke.ProtocolVersion);
    }

    [Fact]
    public void MatrixPacketHehe_Serialization_ProducesValidBuffer()
    {
        uint socketId = 0x12345678;
        var hehe = new MatrixPacketHehe(socketId);
        byte[] bytes = Serializer.WriteStruct(hehe).ToArray();

        Assert.Equal(12, bytes.Length);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0, 4)));
        Assert.Equal("HEHE", Encoding.ASCII.GetString(bytes, 4, 4));
        Assert.Equal(socketId, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8, 4)));
    }

    [Fact]
    public void MatrixPacketKiss_Deserialization_ParsesCorrectly()
    {
        byte[] raw = new byte[14];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0, 4), 0);
        Encoding.ASCII.GetBytes("KISS").CopyTo(raw, 4);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(8, 4), 0x12345678);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(12, 2), 0x4C5F);

        var kiss = Deserializer.ReadStruct<MatrixPacketKiss>(raw);

        Assert.Equal(0u, kiss.SocketID);
        Assert.Equal("KISS", kiss.Type);
        Assert.Equal(0x12345678u, kiss.ReceivedSocketID);
        Assert.Equal((ushort)0x4C5F, kiss.StreamingProtocolVersion);
    }

    [Fact]
    public void MatrixPacketHugg_Serialization_ProducesValidBuffer()
    {
        ushort seqStart = 0x0001;
        ushort port = 25001;
        var hugg = new MatrixPacketHugg(seqStart, port);
        byte[] bytes = Serializer.WriteStruct(hugg).ToArray();

        Assert.Equal(12, bytes.Length);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(0, 4)));
        Assert.Equal("HUGG", Encoding.ASCII.GetString(bytes, 4, 4));
        Assert.Equal(seqStart, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(8, 2)));
        Assert.Equal(port, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(10, 2)));
    }
}
