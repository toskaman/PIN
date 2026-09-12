using System.Buffers.Binary;
using Xunit;

namespace PIN.Tests.Network;

public class PacketEncodingTests
{
    private static readonly byte[] Xors = [0x00, 0xFF, 0xCC, 0xAA];

    [Theory]
    [InlineData(0, 0, false, 100)]
    [InlineData(1, 1, false, 250)]
    [InlineData(2, 2, true, 1400)]
    [InlineData(3, 3, false, 50)]
    public void MessageHeader_PackAndUnpack_MatchesExpectedValues(byte channel, byte resendCount, bool isSplitted, ushort length)
    {
        // Format: [2 bits Channel] [2 bits ResendCount] [1 bit IsSplitted] [11 bits Length]
        ushort header = (ushort)(
            ((channel & 0x03) << 14) |
            ((resendCount & 0x03) << 12) |
            ((isSplitted ? 1 : 0) << 11) |
            (length & 0x07FF));

        byte extractedChannel = (byte)((header >> 14) & 0x03);
        byte extractedResendCount = (byte)((header >> 12) & 0x03);
        bool extractedIsSplitted = ((header >> 11) & 0x01) == 1;
        ushort extractedLength = (ushort)(header & 0x07FF);

        Assert.Equal(channel, extractedChannel);
        Assert.Equal(resendCount, extractedResendCount);
        Assert.Equal(isSplitted, extractedIsSplitted);
        Assert.Equal(length, extractedLength);
    }

    [Fact]
    public void SequenceNumber_BigEndianOrder_EncodesAndDecodesCorrectly()
    {
        ushort sequence = 0x1234;
        byte[] buffer = new byte[2];

        BinaryPrimitives.WriteUInt16BigEndian(buffer, sequence);
        Assert.Equal(0x12, buffer[0]);
        Assert.Equal(0x34, buffer[1]);

        ushort decoded = BinaryPrimitives.ReadUInt16BigEndian(buffer);
        Assert.Equal(sequence, decoded);
    }

    [Theory]
    [InlineData(0, 0x42, 0x42)]       // Resend 0: XOR 0x00
    [InlineData(1, 0x42, 0x42 ^ 0xFF)] // Resend 1: XOR 0xFF
    [InlineData(2, 0x42, 0x42 ^ 0xCC)] // Resend 2: XOR 0xCC
    [InlineData(3, 0x42, 0x42 ^ 0xAA)] // Resend 3: XOR 0xAA
    public void ResendXorMask_AppliesCorrectMask(byte resendCount, byte original, byte expected)
    {
        byte mask = Xors[resendCount];
        byte obfuscated = (byte)(original ^ mask);
        Assert.Equal(expected, obfuscated);

        // De-obfuscating must restore original
        byte restored = (byte)(obfuscated ^ mask);
        Assert.Equal(original, restored);
    }

    [Fact]
    public void SocketId_IsBigEndianUInt32()
    {
        uint socketId = 0xAABBCCDD;
        byte[] buffer = new byte[4];

        BinaryPrimitives.WriteUInt32BigEndian(buffer, socketId);
        Assert.Equal(0xAA, buffer[0]);
        Assert.Equal(0xBB, buffer[1]);
        Assert.Equal(0xCC, buffer[2]);
        Assert.Equal(0xDD, buffer[3]);

        uint decoded = BinaryPrimitives.ReadUInt32BigEndian(buffer);
        Assert.Equal(socketId, decoded);
    }
}
