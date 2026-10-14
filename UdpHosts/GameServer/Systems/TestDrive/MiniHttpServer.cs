#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace GameServer.Systems.TestDrive;

/// <summary>A parsed HTTP/1.1 request (TestDrive only; bodies are small JSON documents).</summary>
internal sealed class MiniHttpRequest
{
    public string Method { get; init; } = "GET";
    public string Path { get; init; } = "/";
    public Dictionary<string, string> Query { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; init; } = [];
    public IPEndPoint? Remote { get; init; }

    public string BodyText => Encoding.UTF8.GetString(Body);
}

internal sealed class MiniHttpResponse
{
    public int Status { get; set; } = 200;
    public string ContentType { get; set; } = "application/json; charset=utf-8";
    public byte[] Body { get; set; } = [];

    public static MiniHttpResponse Json(string json, int status = 200) => new() { Status = status, Body = Encoding.UTF8.GetBytes(json) };

    public static MiniHttpResponse Text(string text, int status = 200, string contentType = "text/plain; charset=utf-8")
        => new() { Status = status, ContentType = contentType, Body = Encoding.UTF8.GetBytes(text) };
}

/// <summary>
/// Minimal HTTP/1.1 server on a raw <see cref="TcpListener"/>. Used instead of <c>HttpListener</c> so the TestDrive hub
/// needs no http.sys URL reservation on Windows, binds loopback only, and accepts both <c>localhost</c> and
/// <c>127.0.0.1</c> host headers (the Firefall client's WinHTTP stack and the Python orchestrator use either).
/// Supports Content-Length bodies, <c>Expect: 100-continue</c> and keep-alive.
/// </summary>
internal sealed class MiniHttpServer : IDisposable
{
    private const int MaxHeaderBytes = 32 * 1024;
    private const int MaxBodyBytes = 16 * 1024 * 1024;

    private readonly TcpListener _listener;
    private readonly Func<MiniHttpRequest, CancellationToken, Task<MiniHttpResponse>> _handler;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoop;

    public MiniHttpServer(IPAddress address, int port, Func<MiniHttpRequest, CancellationToken, Task<MiniHttpResponse>> handler, ILogger logger)
    {
        _listener = new TcpListener(address, port);
        _handler = handler;
        _logger = logger;
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Start()
    {
        _listener.Start(64);
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public void Dispose()
    {
        try
        {
            _cts.Cancel();
            _listener.Stop();
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "TestDrive HTTP stop");
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                _logger.Debug(ex, "TestDrive accept failed");
                continue;
            }

            _ = Task.Run(() => HandleConnectionAsync(client));
        }
    }

    private async Task HandleConnectionAsync(TcpClient client)
    {
        using var _ = client;
        client.NoDelay = true;
        var remote = client.Client.RemoteEndPoint as IPEndPoint;
        try
        {
            using var stream = client.GetStream();
            var reader = new BufferedReader(stream);
            while (!_cts.IsCancellationRequested)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                idle.CancelAfter(TimeSpan.FromSeconds(120));
                var request = await ReadRequestAsync(reader, stream, remote, idle.Token).ConfigureAwait(false);
                if (request == null)
                {
                    return;
                }

                MiniHttpResponse response;
                try
                {
                    response = await _handler(request, _cts.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "TestDrive handler failed for {Method} {Path}", request.Method, request.Path);
                    response = MiniHttpResponse.Json("{\"ok\":false,\"error\":" + System.Text.Json.JsonSerializer.Serialize(ex.Message) + "}", 500);
                }

                var keepAlive = !string.Equals(request.Headers.GetValueOrDefault("Connection"), "close", StringComparison.OrdinalIgnoreCase);
                await WriteResponseAsync(stream, response, keepAlive, request.Method == "HEAD").ConfigureAwait(false);
                if (!keepAlive)
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Client went away or idle timeout: nothing to do.
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "TestDrive connection error from {Remote}", remote);
        }
    }

    internal static async Task<MiniHttpRequest?> ReadRequestAsync(BufferedReader reader, Stream stream, IPEndPoint? remote, CancellationToken ct)
    {
        var requestLine = await reader.ReadLineAsync(MaxHeaderBytes, ct).ConfigureAwait(false);
        while (requestLine != null && requestLine.Length == 0)
        {
            // Tolerate stray CRLF between pipelined requests.
            requestLine = await reader.ReadLineAsync(MaxHeaderBytes, ct).ConfigureAwait(false);
        }

        if (requestLine == null)
        {
            return null;
        }

        var parts = requestLine.Split(' ');
        if (parts.Length < 2)
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var headerBytes = 0;
        while (true)
        {
            var line = await reader.ReadLineAsync(MaxHeaderBytes, ct).ConfigureAwait(false);
            if (line == null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                break;
            }

            headerBytes += line.Length;
            if (headerBytes > MaxHeaderBytes)
            {
                return null;
            }

            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        if (headers.TryGetValue("Expect", out var expect) && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            var cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
            await stream.WriteAsync(cont, ct).ConfigureAwait(false);
        }

        byte[] body = [];
        if (headers.TryGetValue("Content-Length", out var lengthText) && int.TryParse(lengthText, out var length) && length > 0)
        {
            if (length > MaxBodyBytes)
            {
                return null;
            }

            body = await reader.ReadExactAsync(length, ct).ConfigureAwait(false);
        }
        else if (headers.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            body = await ReadChunkedAsync(reader, ct).ConfigureAwait(false);
        }

        var target = parts[1];
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var path = target;
        var q = target.IndexOf('?');
        if (q >= 0)
        {
            path = target[..q];
            foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                var key = Uri.UnescapeDataString((eq >= 0 ? pair[..eq] : pair).Replace('+', ' '));
                var value = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' ')) : string.Empty;
                query[key] = value;
            }
        }

        // Absolute-form request targets (proxies) are reduced to their path.
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out var abs))
        {
            path = abs.AbsolutePath;
        }

        return new MiniHttpRequest
        {
            Method = parts[0].ToUpperInvariant(),
            Path = Uri.UnescapeDataString(path),
            Query = query,
            Headers = headers,
            Body = body,
            Remote = remote,
        };
    }

    private static async Task<byte[]> ReadChunkedAsync(BufferedReader reader, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            var sizeLine = await reader.ReadLineAsync(1024, ct).ConfigureAwait(false) ?? throw new IOException("eof in chunk header");
            var semi = sizeLine.IndexOf(';');
            var size = Convert.ToInt32(semi >= 0 ? sizeLine[..semi] : sizeLine, 16);
            if (size == 0)
            {
                // trailers
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync(MaxHeaderBytes, ct).ConfigureAwait(false)))
                {
                }

                return ms.ToArray();
            }

            if (ms.Length + size > MaxBodyBytes)
            {
                throw new IOException("chunked body too large");
            }

            var chunk = await reader.ReadExactAsync(size, ct).ConfigureAwait(false);
            ms.Write(chunk);
            await reader.ReadLineAsync(16, ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteResponseAsync(Stream stream, MiniHttpResponse response, bool keepAlive, bool head)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(response.Status).Append(' ').Append(Reason(response.Status)).Append("\r\n");
        sb.Append("Content-Type: ").Append(response.ContentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(response.Body.Length).Append("\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("Access-Control-Allow-Origin: *\r\n");
        sb.Append("Connection: ").Append(keepAlive ? "keep-alive" : "close").Append("\r\n\r\n");
        var header = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(header).ConfigureAwait(false);
        if (!head && response.Body.Length > 0)
        {
            await stream.WriteAsync(response.Body).ConfigureAwait(false);
        }

        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        202 => "Accepted",
        204 => "No Content",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        408 => "Request Timeout",
        409 => "Conflict",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        504 => "Gateway Timeout",
        _ => "Status",
    };

    /// <summary>Small buffered line/byte reader over a network stream.</summary>
    internal sealed class BufferedReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[8192];
        private int _start;
        private int _end;

        public BufferedReader(Stream stream) => _stream = stream;

        private async Task<bool> FillAsync(CancellationToken ct)
        {
            if (_start > 0 && _start == _end)
            {
                _start = _end = 0;
            }

            if (_end == _buffer.Length)
            {
                if (_start == 0)
                {
                    return false;
                }

                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
                _end -= _start;
                _start = 0;
            }

            var read = await _stream.ReadAsync(_buffer.AsMemory(_end, _buffer.Length - _end), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                return false;
            }

            _end += read;
            return true;
        }

        public async Task<string?> ReadLineAsync(int maxLength, CancellationToken ct)
        {
            var sb = new StringBuilder();
            while (true)
            {
                for (var i = _start; i < _end; i++)
                {
                    if (_buffer[i] == (byte)'\n')
                    {
                        sb.Append(Encoding.UTF8.GetString(_buffer, _start, i - _start));
                        _start = i + 1;
                        if (sb.Length > 0 && sb[^1] == '\r')
                        {
                            sb.Length--;
                        }

                        return sb.ToString();
                    }
                }

                sb.Append(Encoding.UTF8.GetString(_buffer, _start, _end - _start));
                _start = _end;
                if (sb.Length > maxLength)
                {
                    throw new IOException("line too long");
                }

                if (!await FillAsync(ct).ConfigureAwait(false))
                {
                    return sb.Length > 0 ? sb.ToString() : null;
                }
            }
        }

        public async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
        {
            var result = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                if (_start == _end && !await FillAsync(ct).ConfigureAwait(false))
                {
                    throw new IOException("unexpected end of body");
                }

                var n = Math.Min(count - offset, _end - _start);
                Buffer.BlockCopy(_buffer, _start, result, offset, n);
                _start += n;
                offset += n;
            }

            return result;
        }
    }
}
