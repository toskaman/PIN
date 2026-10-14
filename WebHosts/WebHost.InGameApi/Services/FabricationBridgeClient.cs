#nullable enable
using System;
using System.IO;
using System.Text.Json;
using Shared.Common.ClassicCrafting;

namespace WebHost.InGameApi.Services;

/// <summary>
/// PIN RECONSTRUCTION: talks to <c>GameServer.Systems.Fabrication.FabricationBridge</c> across the
/// process boundary. The web host is a separate process from the game server and cannot call into
/// its live objects directly - see <see cref="Controllers.NanoprinterController.ReadCharacterResources"/>'s
/// own comment on why it only ever reads the character save file. Starting or claiming a craft is
/// different from reading a stat, though: it has to happen exactly once, against the player's real,
/// connected inventory, or it cannot safely touch that inventory at all. So instead of writing to
/// the save file (which the game server owns and rewrites live), this drops a small JSON request
/// next to it and waits for the game server's own <c>FileSystemWatcher</c> to pick it up, run it
/// against the real <c>CharacterInventory</c>, and write back a response - the same file-bridge
/// pattern <c>AdminCommandBridge</c> already uses for live test commands.
/// </summary>
public static class FabricationBridgeClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(60);

    // PIN RECONSTRUCTION (bug fix, 21/09): the 0.2s→5s auto-refresh timer in MPU.lua (lf.Refresh,
    // polling /nanoprinter/state) and a player clicking MANUFACTURE/claim (/nanoprinter/action) can
    // both reach the web host at once - ASP.NET serves each HTTP request on its own thread pool
    // thread. Both paths funnel into Send() below, which writes the SAME hardcoded temp file
    // (requestFile + ".tmp") before renaming it onto nanoprinter_request.json. Two threads racing
    // on that one temp file interleave their writes, so the game server's FileSystemWatcher can
    // pick up a corrupted, half-overwritten JSON file - observed live as
    // "System.Text.Json.JsonException: 'N' is invalid within a number, immediately after a sign
    // character" in master_20260921.log at 11:36:08, twice, 68ms apart (two concurrent requests).
    // FabricationBridge.ProcessRequestFile() on the game server just logs that and returns without
    // ever writing a response, so the request silently vanishes and the web host times out after
    // 3s with "Game server did not respond." - exactly the in-game "impossible de craft" symptom.
    // This single-file bridge (mirroring AdminCommandBridge) was never designed for more than one
    // in-flight request at a time, so the fix is to serialize all bridge round-trips through this
    // process rather than try to make the file protocol itself concurrency-safe.
    private static readonly object SendLock = new();

    public static NanoprinterBridgeResponse GetState(ulong characterId = 0)
        => Send(new NanoprinterBridgeRequest { Action = "state", CharacterId = characterId });

    public static NanoprinterBridgeResponse Build(uint nanoprintId, ulong characterId = 0)
        => Send(new NanoprinterBridgeRequest { Action = "build", CharacterId = characterId, NanoprintId = nanoprintId });

    public static NanoprinterBridgeResponse Claim(uint instanceId, ulong characterId = 0)
        => Send(new NanoprinterBridgeRequest { Action = "claim", CharacterId = characterId, InstanceId = instanceId });

    private static NanoprinterBridgeResponse Send(NanoprinterBridgeRequest request)
    {
        lock (SendLock)
        {
            return SendLocked(request);
        }
    }

    private static NanoprinterBridgeResponse SendLocked(NanoprinterBridgeRequest request)
    {
        var directory = FindServerDataDirectory();
        if (directory == null)
        {
            return NanoprinterBridgeResponse.Fail(request.RequestId, "ServerData folder not found.");
        }

        var requestFile = Path.Combine(directory, "nanoprinter_request.json");
        var responseFile = Path.Combine(directory, "nanoprinter_response.json");

        try
        {
            // Clear out any stale response before asking, so a slow/dead game server cannot make
            // us read back an old answer to a previous request.
            try
            {
                if (File.Exists(responseFile))
                {
                    File.Delete(responseFile);
                }
            }
            catch
            {
                // Best-effort; a leftover file just means the requestId check below has to do the
                // work instead.
            }

            var json = JsonSerializer.Serialize(request, JsonOptions);
            var tempFile = requestFile + ".tmp";
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, requestFile, overwrite: true);
        }
        catch (Exception ex)
        {
            return NanoprinterBridgeResponse.Fail(request.RequestId, $"Could not reach the game server: {ex.Message}");
        }

        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            System.Threading.Thread.Sleep(PollInterval);

            try
            {
                if (!File.Exists(responseFile))
                {
                    continue;
                }

                using var stream = new FileStream(responseFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var response = JsonSerializer.Deserialize<NanoprinterBridgeResponse>(stream, JsonOptions);
                if (response != null && response.RequestId == request.RequestId)
                {
                    return response;
                }
            }
            catch (IOException)
            {
                // The game server is still writing it; try again next poll.
            }
            catch (JsonException)
            {
                // Same: caught it mid-write.
            }
        }

        return NanoprinterBridgeResponse.Fail(request.RequestId, "Game server did not respond. Is it running?");
    }

    // PIN RECONSTRUCTION (bug fix, 21/09): same search NanoprinterController.FindCharactersFile
    // uses, minus requiring characters.json to already exist - and now anchored on PIN.sln for the
    // same reason that method now is (see its comment). Before this fix, a stray
    // WebHosts/WebHostManager/bin/Debug/net9.0/ServerData directory (a leftover from long before
    // the fabrication bridge existed) matched on the very first loop iteration, so every request
    // this client ever wrote landed in that dead folder - never in the one
    // GameServer.Systems.Fabrication.FabricationBridge actually watches. The game server logged
    // nothing wrong because it never saw the request at all; the web host logged nothing wrong
    // because the write itself succeeded fine, just into the wrong directory. This is the direct
    // cause of the in-game "impossible de craft": confirmed live by a request this exact bug
    // produced landing in that stray folder while the real game server sat idle.
    private static string? FindServerDataDirectory()
    {
        var envRoot = Environment.GetEnvironmentVariable("PIN_ROOT");
        if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(Path.Combine(envRoot, "ServerData")))
        {
            return Path.Combine(envRoot, "ServerData");
        }

        foreach (var start in new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);

            for (var i = 0; i < 8 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
                {
                    var candidate = Path.Combine(dir.FullName, "ServerData");
                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }
                }

                dir = dir.Parent;
            }
        }

        return null;
    }
}

public sealed class NanoprinterBridgeRequest
{
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");

    public string Action { get; set; } = string.Empty;

    public ulong CharacterId { get; set; }

    public uint NanoprintId { get; set; }

    public uint InstanceId { get; set; }
}

public sealed class NanoprinterBridgeJob
{
    public uint InstanceId { get; set; }

    public uint NanoprintId { get; set; }

    public uint OutputItemSdbId { get; set; }

    public long StartedAt { get; set; }

    public long FinishesAt { get; set; }

    public uint QualityLevel { get; set; }

    public bool Ready { get; set; }
}

public sealed class NanoprinterBridgeResponse
{
    public string RequestId { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;

    public NanoprinterBridgeJob[]? Jobs { get; set; }

    public NanoprinterBridgeJob? Job { get; set; }

    public CraftedItemInstance? Item { get; set; }

    public static NanoprinterBridgeResponse Fail(string requestId, string message)
        => new() { RequestId = requestId, Success = false, Message = message };
}
