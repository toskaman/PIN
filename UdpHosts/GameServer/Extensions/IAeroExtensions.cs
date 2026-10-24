using System;
using System.IO.Hashing;
using Aero.Gen;

namespace GameServer.Extensions;

// ReSharper disable once InconsistentNaming
internal static class IAeroExtensions
{
    /// <summary>
    ///     Serialize the instance to a region in memory
    /// </summary>
    /// <param name="aero">Any AeroMessage class implementing AeroMessageId</param>
    /// <param name="serializedData">Output</param>
    internal static void SerializeToMemory(this IAero aero, out Memory<byte> serializedData)
    {
        int packedSize = aero.GetPackedSize();
        var buffer = new byte[packedSize];
        int written;
        try
        {
            written = aero.Pack(buffer.AsSpan());
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            // GetPackedSize() uses .Length (char count) not UTF-8 byte count.
            // Retry with a 4x buffer to survive multi-byte characters until generator is fixed.
            buffer = new byte[packedSize * 4 + 64];
            written = aero.Pack(buffer.AsSpan());
        }
        serializedData = new Memory<byte>(buffer, 0, written);
    }

    /// <summary>
    ///     Serialize the changes to a region in memory
    /// </summary>
    /// <param name="aero">View or Controller implementing AeroMessageId</param>
    /// <param name="serializedData">Output</param>
    internal static void SerializeChangesToMemory(this IAeroViewInterface aero, out Memory<byte> serializedData)
    {
        serializedData = new Memory<byte>(new byte[aero.GetPackedChangesSize()]);
        aero.PackChanges(serializedData.Span);
    }

    /// <summary>
    ///     Get the checksum
    /// </summary>
    /// <param name="aero">View or Controller implementing AeroMessageId</param>
    /// <returns>The checksum</returns>
    internal static uint SerializeToChecksum(this IAeroViewInterface aero)
    {
        int packedSize = aero.GetPackedSize();
        var buffer = new byte[packedSize];
        try
        {
            aero.Pack(buffer.AsSpan());
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            buffer = new byte[packedSize * 4 + 64];
            aero.Pack(buffer.AsSpan());
        }

        return Crc32.HashToUInt32(buffer.AsSpan());
    }
}