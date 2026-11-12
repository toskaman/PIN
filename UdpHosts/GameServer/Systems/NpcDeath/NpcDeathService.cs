#nullable enable
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.NpcDeath;

public class NpcDeathService
{
    private static readonly ILogger Logger = Log.ForContext<NpcDeathService>();

    private readonly IShard _shard;
    private readonly INpcDeathRules _rules;

    public NpcDeathService(IShard shard, IEventBus eventBus, INpcDeathRules rules)
    {
        _shard = shard;
        _rules = rules;

        eventBus.Subscribe<CharacterDiedEvent>(OnCharacterDied);
    }

    /// <summary>Monster type -> GibVisuals id observed on NPC deaths in the retail capture (2016-11-15).</summary>
    private static readonly System.Collections.Generic.Dictionary<uint, uint> RetailNpcGibVisuals = new()
    {
        [2342] = 134, // Aranha
        [2323] = 171, // Skiver
        [1196] = 231, // Chosen Fiend
    };

    private void OnCharacterDied(CharacterDiedEvent evt)
    {
        var character = evt.Target;
        if (character.IsPlayerControlled)
        {
            return;
        }

        // BUG-0135: the chassis GibsetId is NOT a GibVisuals id (Aranha chassis 122767 -> 206 = "HP_B_Dropship02_Gib01..10",
        // a crashing dropship spawned on every Aranha death). Only the gib visuals seen in the 2016 retail capture are sent;
        // every other NPC dies with the default death animation (GibVisuals 0).
        if (RetailNpcGibVisuals.TryGetValue(character.TypeId, out var gibVisualsId))
        {
            character.SetGibVisualsInfo(gibVisualsId, character.Shard.CurrentTime);
        }
        else
        {
            Logger.Debug("No gib visuals id available for {Name}, skipping gib visuals", character);
        }

        _shard.EntityMan.SetRemainingLifetime(character, (uint)_rules.CorpseLingerMs);

        // Award XP to player killer and damage contributors (damage-proportional assist XP)
        var monster = SDBInterface.GetMonster(character.TypeId);
        uint totalXp = CalculateMonsterXp(character, monster);
        var killer = character.LastAttacker != null ? ResolvePlayerCharacter(character.LastAttacker) : null;

        if (character.DamageContributors.Count > 0 && totalXp > 0)
        {
            long totalDmg = 0;
            var playerContributions = new System.Collections.Generic.Dictionary<CharacterEntity, long>();

            foreach (var (entityId, dmg) in character.DamageContributors)
            {
                var contributor = ResolvePlayerCharacter(entityId);
                if (contributor != null && dmg > 0)
                {
                    playerContributions.TryGetValue(contributor, out var curDmg);
                    playerContributions[contributor] = curDmg + dmg;
                    totalDmg += dmg;
                }
            }

            if (totalDmg > 0 && playerContributions.Count > 0)
            {
                foreach (var (playerChar, dmg) in playerContributions)
                {
                    double share = (double)dmg / totalDmg;
                    uint awardedXp = (uint)System.Math.Max(1, System.Math.Round(totalXp * share));
                    byte rewardType = (killer != null && playerChar.EntityId == killer.EntityId) ? (byte)1 : (byte)2;
                    playerChar.AddExperience(awardedXp, character.EntityId, rewardType);
                    Logger.Information("Awarded {Xp} XP ({Share:P0}, RewardType {Type}) to {Player} for defeating {MonsterType}", awardedXp, share, rewardType, playerChar, character.TypeId);
                }
            }
            else if (killer != null)
            {
                killer.AddExperience(totalXp, character.EntityId, 1);
                Logger.Information("Awarded {Xp} XP (Kill) to killer {Killer} for defeating {MonsterType}", totalXp, killer, character.TypeId);
            }
        }
        else if (killer != null && totalXp > 0)
        {
            killer.AddExperience(totalXp, character.EntityId, 1);
            Logger.Information("Awarded {Xp} XP (Kill) to killer {Killer} for defeating {MonsterType}", totalXp, killer, character.TypeId);
        }

        // Round 7: Red Bean / Pilot Token drops. A boss rolls for every player who damaged it; an ordinary enemy only
        // for the killer (0.001 %).
        if (IsBoss(character, monster))
        {
            var rewarded = new System.Collections.Generic.HashSet<CharacterEntity>();
            foreach (var (entityId, dmg) in character.DamageContributors)
            {
                var contributor = ResolvePlayerCharacter(entityId);
                if (contributor != null && dmg > 0)
                {
                    rewarded.Add(contributor);
                }
            }

            if (killer != null)
            {
                rewarded.Add(killer);
            }

            foreach (var c in rewarded)
            {
                Economy.EconomyRewards.OnActivity(c.Player as INetworkPlayer, Economy.RewardSource.Boss);
            }
        }
        else if (killer != null)
        {
            Economy.EconomyRewards.OnActivity(killer.Player as INetworkPlayer, Economy.RewardSource.Kill);
        }

        // Round 8: faction kill achievements (Scourge of the Chosen, Melding/Gaea Enforcer, ...).
        if (killer != null)
        {
            Achievements.AchievementTracker.OnKill(killer, character.HostilityInfo.FactionId);
        }

        if (_shard.Loot != null)
        {
            var drops = _shard.Loot.RollNpcLoot(character);
            if (drops.Count > 0)
            {
                _shard.Loot.DropLoot(character.Position, drops);
            }
        }
    }

    private CharacterEntity? ResolvePlayerCharacter(ulong entityId)
    {
        if (_shard.Entities.TryGetValue(entityId, out var entity))
        {
            return ResolvePlayerCharacter(entity);
        }

        return null;
    }

    private static CharacterEntity? ResolvePlayerCharacter(IEntity? source)
    {
        if (source is CharacterEntity character && character.IsPlayerControlled)
        {
            return character;
        }

        if (source is DeployableEntity deployable && deployable.Owner is CharacterEntity owner && owner.IsPlayerControlled)
        {
            return owner;
        }

        return null;
    }

    /// <summary>Round 7: mini-bosses, raid and titan bosses (base XP of 700 and more, or more than 10000 hit points unclassified).</summary>
    public static bool IsBoss(CharacterEntity character, Monster? monster)
    {
        if (monster != null && monster.XprewardType > 0)
        {
            var reward = SDBInterface.GetXPRewardType(monster.XprewardType);
            return reward != null && reward.BaseXp >= Economy.EconomyRewards.BossMinBaseXp;
        }

        return character.MaxHealth.Value > 10000;
    }

    private uint CalculateMonsterXp(CharacterEntity character, Monster? monster)
    {
        uint baseXp = 60;
        if (monster != null && monster.XprewardType > 0)
        {
            var xpReward = SDBInterface.GetXPRewardType(monster.XprewardType);
            if (xpReward != null)
            {
                baseXp = xpReward.BaseXp;
            }
        }
        else
        {
            // Unclassified monster (XprewardType == 0 or null): map to authentic SDB XPRewardType tiers
            int hp = character.MaxHealth.Value;
            uint tierRewardTypeId;
            if (hp <= 400)
            {
                tierRewardTypeId = 4; // Critter / Minion (BaseXp: 20)
            }
            else if (hp <= 1500)
            {
                tierRewardTypeId = 5; // Standard Grunt / Thresher (BaseXp: 60)
            }
            else if (hp <= 4000)
            {
                tierRewardTypeId = 7; // Trooper / Lieutenant (BaseXp: 175)
            }
            else if (hp <= 10000)
            {
                tierRewardTypeId = 8; // Elite / Dreadnaught (BaseXp: 400)
            }
            else if (hp <= 30000)
            {
                tierRewardTypeId = 19; // Mini-Boss (BaseXp: 700)
            }
            else
            {
                tierRewardTypeId = 20; // Titan / Raid Boss (BaseXp: 1500)
            }

            var xpReward = SDBInterface.GetXPRewardType(tierRewardTypeId);
            baseXp = (xpReward != null && xpReward.BaseXp > 0) ? xpReward.BaseXp : (tierRewardTypeId switch
            {
                4 => 20,
                5 => 60,
                7 => 175,
                8 => 400,
                19 => 700,
                20 => 1500,
                _ => 60
            });
        }

        uint level = character.Character_BaseController?.EffectiveLevelProp ?? character.CurrentLevel;
        if (level > 1 && baseXp > 0)
        {
            var scalarRecord = SDBInterface.GetLevelCategoryScalar(10003, level);
            float levelMult = scalarRecord != null
                ? 1.0f + (scalarRecord.Scalar / 100.0f)
                : 1.0f + ((float)level - 1.0f) * 0.05f;

            baseXp = (uint)System.Math.Max(1, System.Math.Round(baseXp * levelMult));
        }

        return baseXp;
    }
}
