#nullable enable
using System;
using System.IO;
using System.Text.Json;

namespace WebHost.ClientApi.Services;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): sends a garage transaction to <c>GameServer.Systems.Transactions.TransactionBridge</c>
/// and waits for the game server's authoritative answer. Same file protocol as the nanoprinter bridge.
/// </summary>
public static class TransactionBridgeClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly object SendLock = new();

    /// <summary>Overridable for tests.</summary>
    public static string? DirectoryOverride { get; set; }

    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(3);

    public static TransactionBridgeReply SetPerks(ulong characterId, int loadoutId, uint[] perks)
        => Send(new TransactionBridgeCall { Action = "perks", CharacterId = characterId, LoadoutId = loadoutId, Perks = perks });

    public static TransactionBridgeReply UnlockSlot(ulong characterId, uint frameId, uint slotId)
        => Send(new TransactionBridgeCall { Action = "unlock_slot", CharacterId = characterId, FrameId = frameId, SlotId = slotId });

    public static TransactionBridgeReply Repair(ulong characterId, ulong[] itemIds)
        => Send(new TransactionBridgeCall { Action = "repair", CharacterId = characterId, ItemIds = itemIds });

    public static TransactionBridgeReply AdjustCurrency(ulong characterId, string currency, long amount)
        => Send(new TransactionBridgeCall { Action = "currency", CharacterId = characterId, Currency = currency, Amount = amount });

    public static TransactionBridgeReply PurchaseFrame(ulong characterId, uint chassisId, string currencyType)
        => Send(new TransactionBridgeCall { Action = "purchase_frame", CharacterId = characterId, FrameId = chassisId, Currency = currencyType });

    /// <summary>Mission 1025 "Access the Red Bean Store": the store page was opened by this character.</summary>
    public static TransactionBridgeReply StoreOpened(ulong characterId)
        => Send(new TransactionBridgeCall { Action = "store_opened", CharacterId = characterId });

    public static TransactionBridgeReply TradePurchase(ulong characterId, uint productId, uint priceId)
        => Send(new TransactionBridgeCall { Action = "trade_purchase", CharacterId = characterId, ProductId = productId, PriceId = priceId });

    /// <summary>QA 2026-10-08: grants a reward to an online character through the game server (which owns the live
    /// inventory). itemId != 0 keeps an existing item instance.</summary>
    public static TransactionBridgeReply GrantItem(ulong characterId, uint sdbId, long quantity, ulong itemId = 0)
        => Send(new TransactionBridgeCall { Action = "grant_item", CharacterId = characterId, FromSdbId = sdbId, Amount = quantity, ItemIds = itemId != 0 ? [itemId] : null });

    public static TransactionBridgeReply ConsumeItem(ulong characterId, uint sdbId, long quantity)
        => Send(new TransactionBridgeCall { Action = "consume_item", CharacterId = characterId, FromSdbId = sdbId, Amount = quantity });

    public static TransactionBridgeReply ConvertCurrency(ulong characterId, uint fromSdbId, uint toSdbId, long quantity)
        => Send(new TransactionBridgeCall { Action = "currency_convert", CharacterId = characterId, FromSdbId = fromSdbId, ToSdbId = toSdbId, Amount = quantity });

    /// <summary>ServerData folder shared with the game server (null when not found).</summary>
    public static string? ServerDataDirectory => DirectoryOverride ?? FindServerDataDirectory();

    /// <summary>True when the game server's bridge heartbeat is recent (it writes it every ~3 s).</summary>
    public static bool IsGameServerAlive()
    {
        var directory = DirectoryOverride ?? FindServerDataDirectory();
        if (directory == null)
        {
            return false;
        }

        var heartbeat = Path.Combine(directory, "gameserver.heartbeat");
        return File.Exists(heartbeat) && DateTime.UtcNow - File.GetLastWriteTimeUtc(heartbeat) < TimeSpan.FromSeconds(15);
    }

    /// <summary>Characters currently in the world (second line of the heartbeat file).</summary>
    public static System.Collections.Generic.List<ulong> OnlineCharacters()
    {
        var result = new System.Collections.Generic.List<ulong>();
        try
        {
            var directory = DirectoryOverride ?? FindServerDataDirectory();
            var heartbeat = directory == null ? null : Path.Combine(directory, "gameserver.heartbeat");
            if (heartbeat == null || !IsGameServerAlive())
            {
                return result;
            }

            var lines = File.ReadAllLines(heartbeat);
            if (lines.Length > 1)
            {
                foreach (var part in lines[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (ulong.TryParse(part, out var id))
                    {
                        result.Add(id);
                    }
                }
            }
        }
        catch (IOException)
        {
        }

        return result;
    }

    private static TransactionBridgeReply Send(TransactionBridgeCall call)
    {
        lock (SendLock)
        {
            var directory = DirectoryOverride ?? FindServerDataDirectory();
            if (directory == null)
            {
                return TransactionBridgeReply.Unavailable(call.RequestId, "ServerData folder not found.");
            }

            var requestFile = Path.Combine(directory, "transaction_request.json");
            var responseFile = Path.Combine(directory, "transaction_response.json");
            try
            {
                if (File.Exists(responseFile))
                {
                    File.Delete(responseFile);
                }

                var tmp = requestFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(call, JsonOptions));
                File.Move(tmp, requestFile, overwrite: true);
            }
            catch (Exception ex)
            {
                return TransactionBridgeReply.Unavailable(call.RequestId, $"Could not reach the game server: {ex.Message}");
            }

            var deadline = DateTime.UtcNow + Timeout;
            while (DateTime.UtcNow < deadline)
            {
                System.Threading.Thread.Sleep(50);
                try
                {
                    if (!File.Exists(responseFile))
                    {
                        continue;
                    }

                    using var stream = new FileStream(responseFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var reply = JsonSerializer.Deserialize<TransactionBridgeReply>(stream, JsonOptions);
                    if (reply != null && reply.RequestId == call.RequestId)
                    {
                        return reply;
                    }
                }
                catch (IOException)
                {
                }
                catch (JsonException)
                {
                }
            }

            return new TransactionBridgeReply { RequestId = call.RequestId, Success = false, Code = "ERR_GAME_SERVER_TIMEOUT", Message = "Game server did not respond." };
        }
    }

    private static string? FindServerDataDirectory()
    {
        var root = Environment.GetEnvironmentVariable("PIN_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            var candidate = Path.Combine(root, "ServerData");
            return Directory.Exists(candidate) ? Path.GetFullPath(candidate) : null;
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

public sealed class TransactionBridgeCall
{
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");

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

public sealed class TransactionBridgeReply
{
    public string RequestId { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public System.Collections.Generic.Dictionary<string, long>? Values { get; set; }

    public static TransactionBridgeReply Unavailable(string requestId, string message)
        => new() { RequestId = requestId, Success = false, Code = "ERR_GAME_SERVER_UNAVAILABLE", Message = message };
}
