using System;
using System.IO;
using System.Text.Json;

namespace Shared.Common;

/// <summary>
/// Release 2026-10-15: the UDP ports advertised to clients (Oracle MatrixUrl, Matrix HUGG) can differ from the ports the
/// servers bind - behind NAT/port forwarding, or through a latency/loss test relay. Optional file
/// <c>ServerData/public_ports.json</c>: <c>{ "Matrix": 26000, "GameServer": 26001 }</c>. Environment variables
/// <c>PIN_PUBLIC_MATRIX_PORT</c> / <c>PIN_PUBLIC_GAMESERVER_PORT</c> take precedence. Read on every use (no restart needed).
/// </summary>
public static class PublicPorts
{
    public static ushort Matrix(ushort bound = 25000) => Resolve("PIN_PUBLIC_MATRIX_PORT", "Matrix", bound);

    public static ushort GameServer(ushort bound = 25001) => Resolve("PIN_PUBLIC_GAMESERVER_PORT", "GameServer", bound);

    private static ushort Resolve(string env, string key, ushort fallback)
    {
        if (ushort.TryParse(Environment.GetEnvironmentVariable(env), out var fromEnv) && fromEnv != 0)
        {
            return fromEnv;
        }

        try
        {
            var file = Find();
            if (file != null)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(key, out var value) &&
                    value.ValueKind == JsonValueKind.Number &&
                    value.TryGetUInt16(out var port) && port != 0)
                {
                    return port;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return fallback;
    }

    private static string? Find()
    {
        foreach (var root in new[] { Environment.GetEnvironmentVariable("PIN_ROOT"), AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = root; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                var candidate = Path.Combine(dir, "ServerData", "public_ports.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
