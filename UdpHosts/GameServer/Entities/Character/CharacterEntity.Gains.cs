using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character.Controller;
using GameServer.Enums;

namespace GameServer.Entities.Character;

/// <summary>What a gain modifier multiplies.</summary>
public enum GainKind
{
    Xp,
    Money,
    Reputation,
    Resource,
}

/// <summary>The five retail slots of each gain (BaseController {Kind}{Slot}Modifier).</summary>
public enum GainSlot
{
    Boost,
    Permanent,
    Zone,
    Vip,
    Event,
}

/// <summary>
/// AUDIT pass 6: account gain modifiers (XP / crystite / reputation boosts, founder bonuses, daily rewards, VIP).
/// Retail evidence, research/captures/2016-11-15/GAIN_MODIFIERS.md: the recording player's BaseController shows
/// XpPermanentModifier = {statusfx 2756, 1.15} while statusfx 2754 (×1.05), 2755 (×1.10) and 2756 (×1.15) on stat 32
/// are all active (the highest one of a slot counts, they do not stack), ReputationBoostModifier = {4275, 1.05} (stat 51),
/// and after the daily reward MoneyZoneModifier = {6917, 1.1} (stat 42), XpZoneModifier = {6878, 1.1} (stat 34) and
/// ReputationZoneModifier = {7479, 1.1} (stat 53). Its XP RewardInfo values match base × 1.15 (then × 1.15 × 1.1) with the
/// bonus part rounded to the nearest integer. The reputation stats form the block 51 boost, 52 permanent (the "Reputation
/// Boost - 10% Permanent" item requires stat-52 effect 4276), 53 zone, 54 VIP; the money block has zone 42 and VIP 43 next
/// to it; the VIP effect 5262 (+25% XP, crystite and reputation) multiplies 43, 45 and 54, which leaves 45 for XP VIP.
/// Stat 28 is ExperienceMult (item XP boosts; Horn of Plenty refuses targets with 2791/3095 "hourly XP boosts").
/// Pass 7: official Valentine's 2016 item tooltips give stat 30 = crystite boost (Tart Candy "20% Crystite Gain" =
/// effect 14035, stat 30 ×1.2; same multipliers as the XP / reputation boost triples 2242/2243/2244 and 5469/5470/5471)
/// and stat 47 = XP (Sweet Candy "10% XP Gain" = 14036, Friendship Boost "Squad +25% XP gain" = 14032); its slot is not
/// known, it is counted in the otherwise unused XP event slot.
/// </summary>
public sealed partial class CharacterEntity
{
    public static readonly IReadOnlyDictionary<int, (GainKind Kind, GainSlot Slot)> GainStats = new Dictionary<int, (GainKind, GainSlot)>
    {
        [28] = (GainKind.Xp, GainSlot.Boost),
        [47] = (GainKind.Xp, GainSlot.Event),
        [32] = (GainKind.Xp, GainSlot.Permanent),
        [34] = (GainKind.Xp, GainSlot.Zone),
        [45] = (GainKind.Xp, GainSlot.Vip),
        [30] = (GainKind.Money, GainSlot.Boost),
        [42] = (GainKind.Money, GainSlot.Zone),
        [43] = (GainKind.Money, GainSlot.Vip),
        [51] = (GainKind.Reputation, GainSlot.Boost),
        [52] = (GainKind.Reputation, GainSlot.Permanent),
        [53] = (GainKind.Reputation, GainSlot.Zone),
        [54] = (GainKind.Reputation, GainSlot.Vip),
    };

    /// <summary>The strongest active modifier of a slot (retail shows and applies only the highest one).</summary>
    public (uint EffectId, float Value) GetGainModifier(GainKind kind, GainSlot slot)
    {
        (uint EffectId, float Value) best = (0, 1f);
        foreach (var e in GetActiveEffects())
        {
            if (e?.Effect == null || e.Context == null)
            {
                continue;
            }

            foreach (var (stat, mod) in e.Context.StatChangelist)
            {
                if (!GainStats.TryGetValue((int)stat, out var gs) || gs.Kind != kind || gs.Slot != slot)
                {
                    continue;
                }

                float value = mod.Add != 0 ? 1f + mod.Add : mod.Multi;
                if (value > best.Value)
                {
                    best = (e.Effect.Id, value);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Sum of the five slots of a gain: the official "Path to Launch #4" blog (2014) says the VIP boosts are added to
    /// the other boosts (Red Bean store, login and mission rewards). The retail RewardInfo values fit this too
    /// (2 XP at +15 % +10 % → bonus 1, 7 → 2). Pass 7: Red 5 support, quoted on forums.firefall.com
    /// "do-xp-or-reputation-boosts-stack", "add together the highest in each of those categories" (zone = daily / ARES
    /// job, boost = Red Bean store, permanent = VIP and founder). That older article predates the separate VIP slot: in
    /// 2015–2016 players report 25 % VIP + 15 % Commander founder = 40 % ("founder-vip", "missing-founder-bonus") and
    /// 15 + 25 + 25 + 20 + 10 = 95 % ("will-all-exp-boosts-stack"), and the 2016 capture has XpVipModifier apart.
    /// </summary>
    public float GetGainMultiplier(GainKind kind)
    {
        float m = 1f;
        foreach (GainSlot slot in Enum.GetValues<GainSlot>())
        {
            m += GetGainModifier(kind, slot).Value - 1f;
        }

        return m;
    }

    /// <summary>Bonus part of a gain, rounded like the retail RewardInfo (5 XP at ×1.15 → bonus 1).</summary>
    public uint GainBonus(GainKind kind, uint amount)
    {
        float m = GetGainMultiplier(kind);
        return m <= 1f ? 0 : (uint)Math.Round(amount * (m - 1f), MidpointRounding.AwayFromZero);
    }

    /// <summary>Fills the BaseController gain modifier fields the client shows (ModifierId = the statusfx id).</summary>
    public void RefreshGainModifiers()
    {
        var bc = Character_BaseController;
        if (bc == null)
        {
            return;
        }

        StatModifierData F(GainKind k, GainSlot s)
        {
            var (id, v) = GetGainModifier(k, s);
            return new StatModifierData { ModifierId = id, StatValue = v };
        }

        bc.XpBoostModifierProp = F(GainKind.Xp, GainSlot.Boost);
        bc.XpPermanentModifierProp = F(GainKind.Xp, GainSlot.Permanent);
        bc.XpZoneModifierProp = F(GainKind.Xp, GainSlot.Zone);
        bc.XpVipModifierProp = F(GainKind.Xp, GainSlot.Vip);
        bc.XpEventModifierProp = F(GainKind.Xp, GainSlot.Event);
        bc.ResourceBoostModifierProp = F(GainKind.Resource, GainSlot.Boost);
        bc.ResourcePermanentModifierProp = F(GainKind.Resource, GainSlot.Permanent);
        bc.ResourceZoneModifierProp = F(GainKind.Resource, GainSlot.Zone);
        bc.ResourceVipModifierProp = F(GainKind.Resource, GainSlot.Vip);
        bc.ResourceEventModifierProp = F(GainKind.Resource, GainSlot.Event);
        bc.MoneyBoostModifierProp = F(GainKind.Money, GainSlot.Boost);
        bc.MoneyPermanentModifierProp = F(GainKind.Money, GainSlot.Permanent);
        bc.MoneyZoneModifierProp = F(GainKind.Money, GainSlot.Zone);
        bc.MoneyVipModifierProp = F(GainKind.Money, GainSlot.Vip);
        bc.MoneyEventModifierProp = F(GainKind.Money, GainSlot.Event);
        bc.ReputationBoostModifierProp = F(GainKind.Reputation, GainSlot.Boost);
        bc.ReputationPermanentModifierProp = F(GainKind.Reputation, GainSlot.Permanent);
        bc.ReputationZoneModifierProp = F(GainKind.Reputation, GainSlot.Zone);
        bc.ReputationVipModifierProp = F(GainKind.Reputation, GainSlot.Vip);
        bc.ReputationEventModifierProp = F(GainKind.Reputation, GainSlot.Event);
    }
}
