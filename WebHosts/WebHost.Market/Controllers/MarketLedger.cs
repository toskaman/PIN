#nullable enable
using System;
using System.Collections.Generic;
using System.Net;
using Microsoft.AspNetCore.Http;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Services;

namespace WebHost.Market.Controllers;

/// <summary>QA 2026-10-08: market money and goods moves. An online character's inventory belongs to the game server,
/// so every move goes through the transaction bridge first; characters.json is only written when the character is
/// offline (or the game server is down).</summary>
public sealed class MarketLedger
{
    private const uint CrystiteSdbId = 10;
    private readonly ICharactersRepository _chars;

    public MarketLedger(ICharactersRepository chars) => _chars = chars;

    /// <summary>The client may send the entity id (low byte = controller type); stored characters use the base id.
    /// An id that is stored as-is is kept.</summary>
    public static ulong ParseCharacter(string? characterId, ICharactersRepository? chars = null)
    {
        if (!ulong.TryParse(characterId, out var id) || id == 0)
        {
            return 0;
        }

        // the repository matches entity ids too, so use the stored id it returns
        return chars?.GetCharacter(id)?.CharacterGuid ?? id & ~0xFFUL;
    }

    public static bool IsLocal(HttpContext http)
        => http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);

    private static TransactionBridgeReply Call(Func<TransactionBridgeReply> send)
        => TransactionBridgeClient.IsGameServerAlive()
            ? send()
            : new TransactionBridgeReply { Success = false, Code = "ERR_GAME_SERVER_UNAVAILABLE" };

    private static bool Offline(TransactionBridgeReply r)
        => r.Code is "ERR_NOT_CONNECTED" or "ERR_GAME_SERVER_UNAVAILABLE";

    public bool AdjustCrystite(ulong character, long delta, out string error)
    {
        error = string.Empty;
        if (delta == 0)
        {
            return true;
        }

        var live = Call(() => TransactionBridgeClient.AdjustCurrency(character, "crystite", delta));
        if (live.Success)
        {
            return true;
        }

        if (!Offline(live))
        {
            error = delta < 0 ? "Not enough crystite." : live.Message;
            return false;
        }

        var c = _chars.GetCharacter(character);
        if (c == null)
        {
            error = "Unknown character.";
            return false;
        }

        long next = (long)c.Crystite + delta;
        if (next < 0 || next > uint.MaxValue)
        {
            error = "Not enough crystite.";
            return false;
        }

        return _chars.UpdateCurrencies(character, (uint)next, c.RedBeans);
    }

    public bool Consume(ulong character, uint sdbId, uint quantity, out string error)
    {
        error = string.Empty;
        var live = Call(() => TransactionBridgeClient.ConsumeItem(character, sdbId, quantity));
        if (live.Success)
        {
            return true;
        }

        if (!Offline(live))
        {
            error = "Not enough items.";
            return false;
        }

        if (_chars.ConsumeBagItem(character, sdbId, quantity))
        {
            return true;
        }

        error = "Not enough items.";
        return false;
    }

    public void Grant(ulong character, uint sdbId, uint quantity, ulong itemGuid = 0)
    {
        if (itemGuid != 0)
        {
            // the very item that was listed (the game server kept its durability and modules)
            var same = Call(() => TransactionBridgeClient.GrantItem(character, sdbId, 1, itemGuid));
            if (same.Success || !Offline(same))
            {
                return;
            }

            _chars.AddBagItems(character, [new Items { ItemSdbId = sdbId, ItemId = itemGuid }]);
            return;
        }

        if (sdbId == CrystiteSdbId)
        {
            AdjustCrystite(character, quantity, out _);
            return;
        }

        var live = Call(() => TransactionBridgeClient.GrantItem(character, sdbId, quantity));
        if (live.Success || !Offline(live))
        {
            return;
        }

        var items = new List<Items>();
        for (int i = 0; i < quantity; i++)
        {
            items.Add(new Items { ItemSdbId = sdbId, ItemId = (ulong)Random.Shared.NextInt64(1, long.MaxValue) });
        }

        _chars.AddBagItems(character, items);
    }
}
