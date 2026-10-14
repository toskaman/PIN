using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Shared.Udp;

/// <summary>Opt-in, exact-byte UDP evidence at a local server socket boundary.</summary>
public sealed class RawUdpTrace : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly object _gate = new();
    private readonly int _localPort;
    private long _sequence;

    public RawUdpTrace(string path, int localPort)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        _localPort = localPort;
    }

    public void Record(string direction, IPEndPoint remoteEndpoint, ReadOnlySpan<byte> payload)
    {
        if (direction is not ("client_to_server" or "server_to_client"))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        var bytes = payload.ToArray();
        lock (_gate)
        {
            var line = JsonSerializer.Serialize(new
            {
                sequence = ++_sequence,
                timestamp_utc = DateTimeOffset.UtcNow.ToString("O"),
                local_port = _localPort,
                remote_endpoint = remoteEndpoint.ToString(),
                direction,
                length = bytes.Length,
                payload_sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                payload_base64 = Convert.ToBase64String(bytes),
            });
            _writer.WriteLine(line);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer.Dispose();
        }
    }
}
