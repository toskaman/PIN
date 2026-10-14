#nullable enable
using System;
using System.Linq;
using WebHost.ClientApi.Characters;

namespace WebHost.ClientApi.Services;

public interface ICurrencyLedger
{
    /// <summary>Adds (positive) or removes (negative) a currency; a debit never takes more than the balance.</summary>
    TransactionBridgeReply Adjust(ulong characterGuid, string currency, long delta);
}

/// <summary>
/// PIN RELEASE GATE (2026-09-28): one place where web services move player currency. A connected character is
/// debited/credited by the game server itself (TransactionBridge "currency": authoritative live balance); an offline
/// character (or no running game server) is changed in the save file, which the game server loads at login. A bridge
/// timeout fails the operation instead of falling back, so nothing is applied twice.
/// </summary>
public sealed class CurrencyLedger : ICurrencyLedger
{
    public const uint CreditsSdbId = 30101;

    private readonly ICharactersRepository _characters;

    public CurrencyLedger(ICharactersRepository characters)
    {
        _characters = characters;
    }

    public TransactionBridgeReply Adjust(ulong characterGuid, string currency, long delta)
    {
        if (TransactionBridgeClient.IsGameServerAlive())
        {
            var live = TransactionBridgeClient.AdjustCurrency(characterGuid, currency, delta);
            if (live.Code != "ERR_NOT_CONNECTED")
            {
                return live;
            }
        }

        return AdjustOffline(characterGuid, currency, delta);
    }

    private TransactionBridgeReply AdjustOffline(ulong characterGuid, string currency, long delta)
    {
        var character = _characters.GetCharacter(characterGuid);
        if (character == null)
        {
            return Fail("ERR_CHARACTER_UNKNOWN", "Unknown character.");
        }

        switch (currency)
        {
            case "redbeans":
            {
                long next = (long)character.RedBeans + delta;
                if (next < 0)
                {
                    return Fail("CURRENCY_EXCHANGE_BAD_REDBEANS", "Not enough Red Beans.");
                }

                _characters.UpdateCurrencies(characterGuid, character.Crystite, (uint)Math.Min(next, uint.MaxValue));
                return Ok();
            }

            case "crystite":
            {
                long next = (long)character.Crystite + delta;
                if (next < 0)
                {
                    return Fail("ERR_INSUFFICIENT_FUNDS", "Not enough Crystite.");
                }

                _characters.UpdateCurrencies(characterGuid, (uint)Math.Min(next, uint.MaxValue), character.RedBeans);
                return Ok();
            }

            case "credits":
            {
                character.Resources ??= [];
                var row = character.Resources.FirstOrDefault(r => r.ItemSdbId == CreditsSdbId);
                long next = (long)(row?.Quantity ?? 0) + delta;
                if (next < 0)
                {
                    return Fail("CURRENCY_EXCHANGE_BAD_CREDITS", "Not enough Credits.");
                }

                if (row == null)
                {
                    row = new Characters.Models.Resources { ItemSdbId = CreditsSdbId };
                    character.Resources.Add(row);
                }

                row.Quantity = (uint)Math.Min(next, uint.MaxValue);
                _characters.UpdateCurrencies(characterGuid, character.Crystite, character.RedBeans); // persists Resources too
                return Ok();
            }

            default:
                return Fail("ERR_CURRENCY_INVALID", $"Unknown currency '{currency}'.");
        }
    }

    private static TransactionBridgeReply Ok() => new() { Success = true, Code = "OK" };

    private static TransactionBridgeReply Fail(string code, string message) => new() { Success = false, Code = code, Message = message };
}
