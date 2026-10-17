#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameServer.Data;
using Serilog;

namespace GameServer.Systems.Transactions;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): carries ClientApi transaction routes (perk lock-in, garage slot unlock) to the
/// game server, which owns the live inventory and frame progression. Same file protocol as
/// <see cref="Fabrication.FabricationBridge"/>: <c>ServerData/transaction_request.json</c> →
/// <c>ServerData/transaction_response.json</c>, matched by request id. The web host never edits character state.
/// </summary>
public static class TransactionBridge
{
    public const string RequestFileName = "transaction_request.json";
    public const string ResponseFileName = "transaction_response.json";

    /// <summary>Touched every few seconds while the game server runs; web hosts use it to know whether the bridge is live.</summary>
    public const string HeartbeatFileName = "gameserver.heartbeat";

    private static string? _heartbeatFile;
    private static DateTime _lastHeartbeat;

    private static void Heartbeat()
    {
        if (_heartbeatFile == null || DateTime.UtcNow - _lastHeartbeat < TimeSpan.FromSeconds(3))
        {
            return;
        }

        _lastHeartbeat = DateTime.UtcNow;
        try
        {
            // line 1: time; line 2: characters in the world (the store page uses it to know who is shopping)
            var online = _clientMap.Values.Where(p => p.CharacterEntity != null).Select(p => (p.CharacterId & ~0xFFUL).ToString());
            File.WriteAllText(_heartbeatFile, _lastHeartbeat.ToString("o") + "\n" + string.Join(",", online));
        }
        catch (IOException)
        {
        }
    }

    private static readonly ILogger Logger = Log.ForContext(typeof(TransactionBridge));
    private static readonly object Lock = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static FileSystemWatcher? _watcher;
    private static System.Threading.Timer? _pollTimer;
    private static ConcurrentDictionary<uint, INetworkPlayer>? _clientMap;
    private static string? _requestFile;
    private static string? _responseFile;

    public static void StartWatching(ConcurrentDictionary<uint, INetworkPlayer> clientMap, string? directory = null)
    {
        _clientMap = clientMap;
        directory ??= Path.GetDirectoryName(LocalCharacterPersistence.FindStoragePath() ?? string.Empty);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            Logger.Warning("TransactionBridge: ServerData directory not found; web transactions will time out");
            return;
        }

        Shared.Common.Economy.EconomyLedger.Directory = directory;
        _requestFile = Path.Combine(directory, RequestFileName);
        _responseFile = Path.Combine(directory, ResponseFileName);
        try
        {
            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(directory, RequestFileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            };
            _watcher.Changed += (_, _) => ProcessRequestFile();
            _watcher.Created += (_, _) => ProcessRequestFile();
            _watcher.EnableRaisingEvents = true;
            _pollTimer?.Dispose();
            _heartbeatFile = Path.Combine(directory, HeartbeatFileName);
            _pollTimer = new System.Threading.Timer(_ => { ProcessRequestFile(); Heartbeat(); }, null, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300));
            Logger.Information("TransactionBridge: watching {Path}", _requestFile);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "TransactionBridge: failed to start watching {Path}", _requestFile);
        }
    }

    public static void StopWatching()
    {
        try
        {
            if (_heartbeatFile != null && File.Exists(_heartbeatFile))
            {
                File.Delete(_heartbeatFile);
            }
        }
        catch (IOException)
        {
        }

        _watcher?.Dispose();
        _watcher = null;
        _pollTimer?.Dispose();
        _pollTimer = null;
    }

    /// <summary>Executes one request against connected players (also used directly by tests).</summary>
    public static TransactionBridgeResponse Handle(TransactionBridgeRequest request, System.Collections.Generic.IEnumerable<INetworkPlayer> players)
    {
        var player = players.FirstOrDefault(p => p.CharacterEntity != null &&
            (p.CharacterId == request.CharacterId || (p.CharacterId & 0xffffffffffffff00ul) == (request.CharacterId & 0xffffffffffffff00ul)));
        if (player == null)
        {
            return TransactionBridgeResponse.From(request.RequestId, TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not connected to the game server."));
        }

        try
        {
            var result = request.Action switch
            {
                "perks" => TransactionService.SetPerks(player, request.LoadoutId, request.Perks ?? []),
                "unlock_slot" => TransactionService.UnlockSlot(player, request.FrameId, request.SlotId),
                "repair" => TransactionService.Repair(player, request.ItemIds ?? []),
                "currency" => TransactionService.AdjustCurrency(player, request.Currency ?? string.Empty, request.Amount),
                "purchase_frame" => TransactionService.PurchaseFrame(player, request.FrameId, request.Currency ?? string.Empty),
                "trade_purchase" => TransactionService.TradePurchase(player, request.ProductId, request.PriceId),
                "store_opened" => TransactionService.StoreOpened(player),
                "grant_item" => TransactionService.GrantItem(player, request.FromSdbId, request.Amount, request.ItemIds is { Length: > 0 } ids ? ids[0] : 0),
                "consume_item" => TransactionService.ConsumeItem(player, request.FromSdbId, request.Amount),
                "currency_convert" => TransactionService.ConvertCrystite(player, request.FromSdbId, request.ToSdbId, request.Amount, DateTime.UtcNow),
                _ => TransactionResult.Fail("ERR_UNKNOWN_ACTION", $"Unknown action '{request.Action}'."),
            };
            Logger.Information("TransactionBridge: {Action} for {CharacterId:x}: {Success} {Code} {Message}", request.Action, request.CharacterId, result.Success, result.Code, result.Message);
            return TransactionBridgeResponse.From(request.RequestId, result);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "TransactionBridge: error handling {Action}", request.Action);
            return TransactionBridgeResponse.From(request.RequestId, TransactionResult.Fail("ERR_SERVER", ex.Message));
        }
    }

    private static void ProcessRequestFile()
    {
        lock (Lock)
        {
            var requestFile = _requestFile;
            if (requestFile == null || !File.Exists(requestFile) || _clientMap == null)
            {
                return;
            }

            TransactionBridgeRequest? request;
            try
            {
                System.Threading.Thread.Sleep(50);
                var text = File.ReadAllText(requestFile);
                File.Delete(requestFile);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                request = JsonSerializer.Deserialize<TransactionBridgeRequest>(text, JsonOptions);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "TransactionBridge: failed to read request");
                return;
            }

            if (request == null || string.IsNullOrWhiteSpace(request.RequestId))
            {
                return;
            }

            var response = Handle(request, _clientMap.Values);
            try
            {
                var tmp = _responseFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(response, JsonOptions));
                File.Move(tmp, _responseFile!, overwrite: true);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "TransactionBridge: failed to write response");
            }
        }
    }
}

public sealed class TransactionBridgeRequest
{
    public string RequestId { get; set; } = string.Empty;

    /// <summary>"perks", "unlock_slot", "repair" or "currency".</summary>
    public string Action { get; set; } = string.Empty;

    public ulong CharacterId { get; set; }

    public int LoadoutId { get; set; }

    public uint[]? Perks { get; set; }

    public uint FrameId { get; set; }

    public uint SlotId { get; set; }

    public ulong[]? ItemIds { get; set; }

    public string? Currency { get; set; }

    public long Amount { get; set; }

    public uint ProductId { get; set; }

    public uint PriceId { get; set; }

    public uint FromSdbId { get; set; }

    public uint ToSdbId { get; set; }
}

public sealed class TransactionBridgeResponse
{
    public string RequestId { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public System.Collections.Generic.Dictionary<string, long>? Values { get; set; }

    public static TransactionBridgeResponse From(string requestId, TransactionResult result)
        => new()
        {
            RequestId = requestId,
            Success = result.Success,
            Code = result.Code,
            Message = result.Message,
            Values = result.Values == null ? null : new System.Collections.Generic.Dictionary<string, long>(result.Values),
        };
}
