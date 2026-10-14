using System;
using System.Globalization;
using System.Linq;
using System.Text;
using GameServer.Systems.Encounters.Encounters;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Manage Titan World Boss raid encounters", "titan spawn [baneclaw|kanaloa|miru|necronus|bwa|hightide] | titan status | titan phase <1-4> | titan kill", "titan")]
public class TitanServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var shard = context.Shard;
        var character = context.SourcePlayer?.CharacterEntity;
        if (character == null)
        {
            SourceFeedback("Requires an active player character.", context);
            return;
        }

        var sub = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : "status";

        switch (sub)
        {
            case "spawn":
            {
                var typeStr = parameters.Length > 1 ? parameters[1].ToLowerInvariant() : "baneclaw";
                var type = typeStr switch
                {
                    "kanaloa" => TitanType.Kanaloa,
                    "miru" => TitanType.Miru,
                    "necronus" or "dredge" => TitanType.Necronus,
                    "blackwater" or "bwa" => TitanType.BlackwaterCore,
                    "hightide" => TitanType.HighTide,
                    _ => TitanType.Baneclaw
                };

                var config = TitanBossEncounter.GetDefaultConfig(type);
                var encounterId = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var participants = new System.Collections.Generic.HashSet<INetworkPlayer> { context.SourcePlayer };
                var arenaCenter = character.Position;

                var encounter = new TitanBossEncounter(shard, encounterId, participants, arenaCenter, config);
                shard.Encounters[encounterId] = encounter;

                SourceFeedback($"Spawned Titan encounter '{config.BossName}' (Phase {encounter.CurrentPhase}) at {arenaCenter}!", context);
                break;
            }

            case "status":
            {
                var encounters = shard.Encounters.Values.OfType<TitanBossEncounter>().ToList();
                if (encounters.Count == 0)
                {
                    SourceFeedback("No active Titan encounters running on this shard.", context);
                    return;
                }

                var sb = new StringBuilder();
                sb.AppendLine($"Active Titan Encounters ({encounters.Count}):");
                foreach (var enc in encounters)
                {
                    var hp = enc.BossEntity?.CurrentHealth ?? 0;
                    var maxHp = enc.BossEntity?.MaxHealth.Value ?? 1;
                    var shields = enc.BossEntity?.CurrentShields ?? 0;
                    var pct = (float)hp / maxHp * 100f;
                    sb.AppendLine($" - {enc.Config.BossName} (ID {enc.EntityId}): Phase={enc.CurrentPhase}, HP={hp}/{maxHp} ({pct:0.0}%), Shields={shields}, Minions={enc.MinionEntityIds.Count}");
                }
                SourceFeedback(sb.ToString().TrimEnd(), context);
                break;
            }

            case "phase":
            {
                if (parameters.Length < 2 || !int.TryParse(parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var phaseNum))
                {
                    SourceFeedback("Usage: titan phase <1-4>", context);
                    return;
                }

                var encounter = shard.Encounters.Values.OfType<TitanBossEncounter>().FirstOrDefault();
                if (encounter == null)
                {
                    SourceFeedback("No active Titan encounter found.", context);
                    return;
                }

                var targetPhase = phaseNum switch
                {
                    1 => TitanPhase.CombatPhase1,
                    2 => TitanPhase.ShieldedMinionPhase2,
                    3 => TitanPhase.CombatPhase3,
                    4 => TitanPhase.EnragePhase4,
                    _ => TitanPhase.CombatPhase1
                };

                encounter.TransitionToPhase(targetPhase);
                SourceFeedback($"Forced {encounter.Config.BossName} to {targetPhase}.", context);
                break;
            }

            case "kill":
            {
                var encounter = shard.Encounters.Values.OfType<TitanBossEncounter>().FirstOrDefault();
                if (encounter == null)
                {
                    SourceFeedback("No active Titan encounter found to kill.", context);
                    return;
                }

                if (encounter.BossEntity != null)
                {
                    encounter.BossEntity.SetCurrentShields(0);
                    encounter.BossEntity.SetCurrentHealth(0);
                }

                if (encounter.SecondaryBossEntity != null)
                {
                    encounter.SecondaryBossEntity.SetCurrentShields(0);
                    encounter.SecondaryBossEntity.SetCurrentHealth(0);
                }

                shard.Logger?.Warning("Privileged titan kill requested for encounter {EncounterId}; all configured bosses set to zero health", encounter.EntityId);
                encounter.OnSuccess();
                SourceFeedback($"Executed lethal strike on {encounter.Config.BossName}.", context);
                break;
            }

            default:
                SourceFeedback("Usage: titan spawn [baneclaw|kanaloa|miru] | titan status | titan phase <1-4> | titan kill", context);
                break;
        }
    }
}
