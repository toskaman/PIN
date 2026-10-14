#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameServer.Data;
using Serilog;
using Shared.Common.ClassicCrafting;

namespace GameServer.Systems.Fabrication;

/// <summary>
/// PIN RECONSTRUCTION: bridges the nanoprinter panel (client addon <c>MPU</c>, served over HTTP by
/// the separate <c>WebHost.InGameApi</c> process) to the real, in-process fabrication system in
/// <see cref="FabricationService"/>.
///
/// The nanoprinter panel cannot use the game's own network protocol - it is a web page drawn in
/// the client's browser frame, not a Lua screen wired to GSS packets, and nothing in this client
/// fork (nor, per the retail reference client, the original one) ever taught it to send a
/// <c>FabricationStart</c>/<c>FabricationClaim</c> message. Before this bridge, the panel's
/// MANUFACTURE button called a web host stub that consumed nothing, started no timer and produced
/// no item; the real, working fabrication system already in this class was simply unreachable from
/// the panel.
///
/// This mirrors <see cref="Admin.AdminCommandBridge"/> exactly: a <see cref="FileSystemWatcher"/> on
/// a small JSON request file next to <c>ServerData/characters.json</c>, processed on the game
/// server's own thread (so it touches the same live <see cref="CharacterInventory"/> a connected
/// player's real session uses - the one thing a second process reading the save file directly could
/// never safely do, since the game server owns and rewrites that file while the player plays).
/// </summary>
public static class FabricationBridge
{
    private static readonly ILogger Logger = Log.ForContext(typeof(FabricationBridge));
    private static readonly object Lock = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static FileSystemWatcher? _watcher;

    // PIN RECONSTRUCTION (bug fix, 21/09): Windows' FileSystemWatcher can silently miss a
    // notification when the same filename is deleted and recreated in rapid succession - exactly
    // what happens here every round trip (ProcessRequestFile deletes the request file, the web
    // host's next call immediately writes a new one at that same path). Confirmed live: with the
    // web host's own FabricationBridgeClient.Send() calls now correctly serialized (see that
    // file's SendLock), two back-to-back bridge calls a few hundred ms apart - the ordinary
    // "5s auto-poll happens to land near a MANUFACTURE click" case, not a pathological burst -
    // still saw the second request sit on disk untouched until the web host's own 3s timeout gave
    // up, with no error logged here because the watcher simply never raised an event for it. This
    // timer is a cheap safety net: it costs nothing when there is nothing to do (ProcessRequestFile
    // already no-ops instantly when the request file does not exist) and guarantees any request the
    // watcher missed still gets picked up within one tick instead of being lost until final timeout.
    private static System.Threading.Timer? _pollTimer;
    private static Shard? _shard;
    private static ConcurrentDictionary<uint, INetworkPlayer>? _clientMap;
    private static string? _requestFile;
    private static string? _responseFile;

    public static void StartWatching(Shard shard, ConcurrentDictionary<uint, INetworkPlayer> clientMap)
    {
        _shard = shard;
        _clientMap = clientMap;

        var charactersPath = LocalCharacterPersistence.FindStoragePath();
        if (string.IsNullOrEmpty(charactersPath))
        {
            return;
        }

        var directory = Path.GetDirectoryName(charactersPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        _requestFile = Path.Combine(directory, "nanoprinter_request.json");
        _responseFile = Path.Combine(directory, "nanoprinter_response.json");

        try
        {
            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(directory, "nanoprinter_request.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            };

            _watcher.Changed += (_, _) => ProcessRequestFile();
            _watcher.Created += (_, _) => ProcessRequestFile();
            _watcher.EnableRaisingEvents = true;

            Logger.Information("FabricationBridge: watching {Path} for the nanoprinter panel", _requestFile);

            if (File.Exists(_requestFile))
            {
                ProcessRequestFile();
            }

            // Safety net for missed FileSystemWatcher notifications - see the _pollTimer field
            // comment. ProcessRequestFile() is a no-op in well under a millisecond when there is
            // nothing to do, so a 300ms period is cheap and keeps the worst-case extra latency for
            // a missed event small next to the 3s timeout the web host gives up at.
            _pollTimer?.Dispose();
            _pollTimer = new System.Threading.Timer(_ => ProcessRequestFile(), null, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "FabricationBridge: failed to start watching {Path}", _requestFile);
        }
    }

    public static void StopWatching()
    {
        try
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }

            _pollTimer?.Dispose();
            _pollTimer = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "FabricationBridge: error stopping watcher");
        }
    }

    private static void ProcessRequestFile()
    {
        lock (Lock)
        {
            var requestFile = _requestFile;
            if (requestFile == null || !File.Exists(requestFile))
            {
                return;
            }

            NanoprinterBridgeRequest? request = null;
            try
            {
                // Same debounce AdminCommandBridge uses: give the writer time to finish the file
                // before we read it.
                System.Threading.Thread.Sleep(50);
                var text = File.ReadAllText(requestFile);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                request = JsonSerializer.Deserialize<NanoprinterBridgeRequest>(text, JsonOptions);

                try
                {
                    File.Delete(requestFile);
                }
                catch
                {
                    File.WriteAllText(requestFile, string.Empty);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "FabricationBridge: failed to read request file");
                return;
            }

            if (request == null || string.IsNullOrWhiteSpace(request.RequestId))
            {
                return;
            }

            var response = Handle(request);
            WriteResponse(response);
        }
    }

    private static NanoprinterBridgeResponse Handle(NanoprinterBridgeRequest request)
    {
        var shard = _shard;
        var clientMap = _clientMap;
        if (shard == null || clientMap == null)
        {
            return NanoprinterBridgeResponse.Fail(request.RequestId, "Game server not ready.");
        }

        var player = ResolvePlayer(clientMap, request.CharacterId);
        if (player == null)
        {
            return NanoprinterBridgeResponse.Fail(request.RequestId, "No connected player at a printer.");
        }

        try
        {
            switch (request.Action)
            {
                case "state":
                {
                    var jobs = (player.AssignedShard ?? shard).Fabrication.GetBridgeJobs(player.PlayerId);
                    return NanoprinterBridgeResponse.Ok(request.RequestId, "OK", jobs: jobs);
                }

                case "build":
                {
                    var (success, message, job) = (player.AssignedShard ?? shard).Fabrication.StartNanoprintJob(player, request.NanoprintId);
                    return success
                        ? NanoprinterBridgeResponse.Ok(request.RequestId, message, job: job)
                        : NanoprinterBridgeResponse.Fail(request.RequestId, message);
                }

                case "claim":
                {
                    var (success, message, item) = (player.AssignedShard ?? shard).Fabrication.ClaimNanoprintJob(player, request.InstanceId);
                    return success
                        ? NanoprinterBridgeResponse.Ok(request.RequestId, message, item: item)
                        : NanoprinterBridgeResponse.Fail(request.RequestId, message);
                }

                default:
                    return NanoprinterBridgeResponse.Fail(request.RequestId, $"Unknown action '{request.Action}'.");
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "FabricationBridge: error handling '{Action}'", request.Action);
            return NanoprinterBridgeResponse.Fail(request.RequestId, $"ERROR: {ex.Message}");
        }
    }

    /// <summary>
    /// Resolve an explicit connected character. The legacy request has no character id, so it is
    /// accepted only when exactly one character is connected. Never choose an arbitrary player in
    /// multiplayer, including when a supplied character id is unknown.
    /// </summary>
    private static INetworkPlayer? ResolvePlayer(ConcurrentDictionary<uint, INetworkPlayer> clientMap, ulong characterId)
    {
        if (characterId != 0)
        {
            return clientMap.Values.FirstOrDefault(p => p.CharacterId == characterId && p.CharacterEntity != null);
        }

        var connected = clientMap.Values.Where(p => p.CharacterEntity != null).Take(2).ToArray();
        return connected.Length == 1 ? connected[0] : null;
    }

    private static void WriteResponse(NanoprinterBridgeResponse response)
    {
        var responseFile = _responseFile;
        if (responseFile == null)
        {
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(response, JsonOptions);
            var tempFile = responseFile + ".tmp";
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, responseFile, overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "FabricationBridge: failed to write response file");
        }
    }
}

public sealed class NanoprinterBridgeRequest
{
    public string RequestId { get; set; } = string.Empty;

    /// <summary>"state", "build" or "claim".</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>0 means "the connected player's active character" - this is a single-player dev server.</summary>
    public ulong CharacterId { get; set; }

    public uint NanoprintId { get; set; }

    public uint InstanceId { get; set; }
}

public sealed class NanoprinterBridgeResponse
{
    public string RequestId { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;

    public BridgeJobInfo[]? Jobs { get; set; }

    public BridgeJobInfo? Job { get; set; }

    public CraftedItemInstance? Item { get; set; }

    public static NanoprinterBridgeResponse Ok(string requestId, string message, BridgeJobInfo[]? jobs = null, BridgeJobInfo? job = null, CraftedItemInstance? item = null)
        => new() { RequestId = requestId, Success = true, Message = message, Jobs = jobs, Job = job, Item = item };

    public static NanoprinterBridgeResponse Fail(string requestId, string message)
        => new() { RequestId = requestId, Success = false, Message = message };
}
