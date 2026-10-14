using System;
using System.IO;
using System.Net;
using System.Text.Json;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Network;

public class RawUdpTraceTests
{
    [Fact]
    public void RecordsExactPacketBytesAndDirection()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pin-udp-{Guid.NewGuid():N}.jsonl");
        try
        {
            using (var trace = new RawUdpTrace(path, 25000))
            {
                trace.Record("client_to_server", new IPEndPoint(IPAddress.Loopback, 50321),
                    new byte[] { 0, 0xFF, 0x20 });
                trace.Record("server_to_client", new IPEndPoint(IPAddress.Loopback, 50321),
                    new byte[] { 0x80, 0x01 });
            }

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            using var first = JsonDocument.Parse(lines[0]);
            using var second = JsonDocument.Parse(lines[1]);
            Assert.Equal("client_to_server", first.RootElement.GetProperty("direction").GetString());
            Assert.Equal(25000, first.RootElement.GetProperty("local_port").GetInt32());
            Assert.Equal(3, first.RootElement.GetProperty("length").GetInt32());
            Assert.Equal(new byte[] { 0, 0xFF, 0x20 },
                Convert.FromBase64String(first.RootElement.GetProperty("payload_base64").GetString()!));
            Assert.Equal("server_to_client", second.RootElement.GetProperty("direction").GetString());
            Assert.Equal(2, second.RootElement.GetProperty("sequence").GetInt64());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
