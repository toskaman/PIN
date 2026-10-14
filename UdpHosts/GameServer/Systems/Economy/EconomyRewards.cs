#nullable enable
using System;
using GameServer.Enums;
using GameServer.Systems.Transactions;
using Serilog;
using Shared.Common.Economy;

namespace GameServer.Systems.Economy;

/// <summary>Activities that can drop Red Beans / Pilot Tokens.</summary>
public enum RewardSource
{
    Thumper,
    Tornado,
    Boss,
    Kill,
    CrashedLgv,
    CrashedThumper,
}

/// <summary>
/// Round 7 (2026-09-28, owner decision for the private-server economy): in-game sources of Red Beans and Pilot Tokens.
/// Retail sold Red Beans for money; this server has no shop, so they drop from play.
/// <list type="bullet">
/// <item>Red Beans (owner rates): thumper 1 %, Melding tornado 10 %, boss 20 %, any enemy kill 0.001 %, +1 per daily login reward.</item>
/// <item>Pilot Tokens (10 buy a battleframe, so they stay rare): 1 per battleframe reaching level 45 (retail text 173826
/// "Earn Pilot Tokens by progressing your battleframe's tech"), boss 1 %, tornado 0.5 %, crashed LGV / crashed thumper
/// 0.25 %, plus the retail sources already in place (mission 479, daily streak).</item>
/// </list>
/// Each roll is independent and per participant. Every rate is a static property so tests and operators can tune it.
/// </summary>
public static class EconomyRewards
{
    private static readonly ILogger Logger = Log.ForContext(typeof(EconomyRewards));

    public static Func<double> Roll { get; set; } = Random.Shared.NextDouble;

    public static double RedBeanThumperChance { get; set; } = 0.01;

    public static double RedBeanTornadoChance { get; set; } = 0.10;

    public static double RedBeanBossChance { get; set; } = 0.20;

    public static double RedBeanKillChance { get; set; } = 0.00001;

    public static uint DailyLoginRedBeans { get; set; } = 1;

    public static double PilotTokenBossChance { get; set; } = 0.01;

    public static double PilotTokenTornadoChance { get; set; } = 0.005;

    public static double PilotTokenWorldEventChance { get; set; } = 0.0025;

    public static uint FrameMasteryLevel { get; set; } = 45;

    /// <summary>Server-only unlock group recording which chassis already paid their mastery token.</summary>
    public const string MasteryUnlockGroup = "pilot_token_mastery";

    /// <summary>Monsters worth at least this much base XP count as bosses (SDB XPRewardType 19 "mini-boss" = 700 and up).</summary>
    public const uint BossMinBaseXp = 700;

    public static double RedBeanChance(RewardSource source) => source switch
    {
        RewardSource.Thumper => RedBeanThumperChance,
        RewardSource.Tornado => RedBeanTornadoChance,
        RewardSource.Boss => RedBeanBossChance,
        RewardSource.Kill => RedBeanKillChance,
        _ => 0,
    };

    public static double PilotTokenChance(RewardSource source) => source switch
    {
        RewardSource.Boss => PilotTokenBossChance,
        RewardSource.Tornado => PilotTokenTornadoChance,
        RewardSource.CrashedLgv or RewardSource.CrashedThumper => PilotTokenWorldEventChance,
        _ => 0,
    };

    /// <summary>Rolls the Red Bean and Pilot Token drops of <paramref name="source"/> for one player.</summary>
    public static (bool RedBean, bool PilotToken) OnActivity(INetworkPlayer? player, RewardSource source)
    {
        if (player?.CharacterEntity == null)
        {
            return (false, false);
        }

        bool bean = RedBeanChance(source) > 0 && Roll() < RedBeanChance(source) && GrantRedBeans(player, 1, source.ToString());
        bool token = PilotTokenChance(source) > 0 && Roll() < PilotTokenChance(source) && GrantPilotTokens(player, 1, source.ToString());
        return (bean, token);
    }

    public static bool GrantRedBeans(INetworkPlayer player, uint amount, string reason)
    {
        if (amount == 0 || !TransactionService.AdjustCurrency(player, "redbeans", amount).Success)
        {
            return false;
        }

        Logger.Information("Economy: {Amount} Red Bean(s) to {Character:x} ({Reason})", amount, player.CharacterId, reason);
        Notify(player, $"+{amount} Red Bean{(amount > 1 ? "s" : string.Empty)} ({reason})");
        return true;
    }

    public static bool GrantPilotTokens(INetworkPlayer player, uint amount, string reason)
    {
        if (amount == 0 || player.Inventory == null)
        {
            return false;
        }

        player.Inventory.AddResource(StoreCatalog.PilotTokenSdbId, amount);
        Logger.Information("Economy: {Amount} Pilot Token(s) to {Character:x} ({Reason})", amount, player.CharacterId, reason);
        Notify(player, $"+{amount} Pilot Token{(amount > 1 ? "s" : string.Empty)} ({reason})");
        return true;
    }

    /// <summary>One Pilot Token the first time a battleframe reaches <see cref="FrameMasteryLevel"/>.</summary>
    public static bool OnFrameLevel(INetworkPlayer? player, uint chassisId, uint oldLevel, uint newLevel)
    {
        var character = player?.CharacterEntity;
        if (character == null || chassisId == 0 || oldLevel >= FrameMasteryLevel || newLevel < FrameMasteryLevel || character.HasUnlock(MasteryUnlockGroup, chassisId))
        {
            return false;
        }

        character.GrantUnlocks(MasteryUnlockGroup, [chassisId]);
        return GrantPilotTokens(player!, 1, "battleframe mastery");
    }

    private static void Notify(INetworkPlayer player, string message)
    {
        try
        {
            player.SendChat(message, ChatChannel.Encounter);
        }
        catch (Exception)
        {
            // test doubles / players without a chat channel
        }
    }
}
