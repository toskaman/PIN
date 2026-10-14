#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using GameServer.Entities.Character;

namespace GameServer.Systems.TestDrive;

/// <summary>
/// Authoritative server-side state of one connected player, in the same vocabulary the client agent reports
/// (position, vitals, abilities, missions, inventory...) so a scenario can compare both sides field by field.
/// Build it on the player's shard thread (the hub schedules it there) for a consistent read.
/// </summary>
internal static class ServerSnapshot
{
    public static JsonObject Build(INetworkPlayer player, string[]? include = null)
    {
        bool Wants(string section) => include == null || include.Length == 0 || include.Contains(section, StringComparer.OrdinalIgnoreCase) || include.Contains("all", StringComparer.OrdinalIgnoreCase);

        var shard = player.AssignedShard;
        var o = new JsonObject
        {
            ["socket_id"] = player.SocketId,
            ["player_id"] = player.PlayerId.ToString(),
            ["character_guid"] = player.CharacterId.ToString(),
            ["entity_id"] = (player.CharacterId & 0xffffffffffffff00ul).ToString(),
            ["status"] = player.Status.ToString(),
            ["net_status"] = player.NetClientStatus.ToString(),
            ["zone_id"] = shard?.ZoneId,
            ["shard_instance"] = shard?.InstanceId.ToString(),
            ["shard_time"] = shard?.CurrentTime,
        };

        var c = player.CharacterEntity;
        if (c == null)
        {
            o["character"] = null;
            return o;
        }

        o["name"] = Safe(() => c.StaticInfo.DisplayName);
        o["position"] = StateDumper.Dump(c.Position);
        o["orientation"] = StateDumper.Dump(c.Orientation);
        o["velocity"] = StateDumper.Dump(c.Velocity);
        o["aim"] = StateDumper.Dump(c.AimDirection);

        var move = new JsonObject
        {
            ["raw"] = c.MovementState,
            ["airborne"] = c.IsAirborne,
            ["crouching"] = Safe(() => (bool?)c.IsCrouching),
            ["moving"] = Safe(() => (bool?)c.IsMoving),
            ["teleporting"] = c.IsTeleporting,
            ["forced"] = c.IsInForcedMovement,
            ["movestate"] = Safe(() => c.MovementStateContainer?.Movestate.ToString()),
            ["attached_to"] = c.AttachedToEntity?.EntityId.ToString(),
        };
        o["movement"] = move;

        o["vitals"] = new JsonObject
        {
            ["alive"] = c.Alive,
            ["state"] = Safe(() => c.CharacterState.State.ToString()),
            ["health"] = c.CurrentHealth,
            ["max_health"] = Safe(() => (int?)c.MaxHealth.Value),
            ["shields"] = c.CurrentShields,
            ["max_shields"] = Safe(() => (int?)c.MaxShields.Value),
            ["last_damage_taken"] = c.LastDamageTakenAmount,
            ["last_damage_taken_time"] = c.LastDamageTakenTime,
            ["last_damage_dealt"] = c.LastDamageDealtAmount,
            ["last_damage_dealt_time"] = c.LastDamageDealtTime,
        };

        o["progression"] = new JsonObject
        {
            ["battleframe_sdb_id"] = c.CurrentBattleframeSDBId,
            ["selected_loadout"] = c.SelectedLoadout,
            ["level"] = c.CurrentLevel,
            ["xp"] = c.ProgressionXp,
            ["elite_rank"] = c.EliteRank,
            ["elite_xp"] = c.EliteXp,
            ["time_played"] = c.TimePlayed,
            ["loadout_ids"] = Safe(() => player.Inventory == null ? null : new JsonArray(player.Inventory.GetLoadoutIds().OrderBy(x => x).Select(x => (JsonNode)JsonValue.Create(x)).ToArray())),
        };

        if (Wants("abilities"))
        {
            var cd = new JsonObject();
            foreach (var (abilityId, end) in c.AbilityCooldowns.ToArray())
            {
                c.AbilityCooldownStarts.TryGetValue(abilityId, out var start);
                cd[abilityId.ToString()] = new JsonObject { ["start"] = start, ["end"] = end };
            }

            o["abilities"] = new JsonObject
            {
                ["cooldowns"] = cd,
                ["category_cooldowns"] = StateDumper.Dump(c.CategoryCooldowns.ToDictionary(k => k.Key, v => v.Value)),
                ["global_cooldown_start"] = c.GlobalCooldownStart,
                ["global_cooldown_end"] = c.GlobalCooldownEnd,
                ["last_activated_ability"] = c.LastActivatedAbilityId,
                ["last_activated_time"] = c.LastActivatedTime,
                ["energy"] = StateDumper.Dump(c.EnergyParams, 2),
                ["slotted"] = SlottedAbilities(c),
            };
        }

        if (Wants("effects"))
        {
            var effects = new JsonArray();
            for (var i = 0; i < 32; i++)
            {
                var prop = typeof(CharacterEntity).GetProperty($"StatusEffects_{i}");
                var value = prop?.GetValue(c);
                if (value != null)
                {
                    var node = StateDumper.Dump(value, 2);
                    if (node is JsonObject eo)
                    {
                        eo["slot"] = i;
                    }

                    effects.Add(node);
                }
            }

            o["status_effects"] = effects;
        }

        if (Wants("missions"))
        {
            o["missions"] = new JsonObject
            {
                ["active_mission_id"] = c.ActiveMissionId,
                ["completed"] = new JsonArray(c.CompletedMissions.OrderBy(x => x).Select(x => (JsonNode)JsonValue.Create(x)).ToArray()),
                ["states"] = Safe(() => StateDumper.Dump(shard?.Missions?.GetPlayerMissions(player.PlayerId), 4, 500)),
            };
        }

        if (Wants("interaction"))
        {
            o["interaction"] = new JsonObject
            {
                ["target"] = c.InteractionTarget != null ? StateDumper.EntityRef(c.InteractionTarget) : null,
                ["last_target"] = c.LastInteractionTarget != null ? StateDumper.EntityRef(c.LastInteractionTarget) : null,
                ["start_time"] = c.InteractionStartTime,
            };
        }

        if (Wants("permissions"))
        {
            var perms = new JsonObject();
            foreach (var (flag, value) in c.CurrentPermissions.ToArray())
            {
                perms[flag.ToString()] = value;
            }

            o["permissions"] = perms;
        }

        if (Wants("social"))
        {
            o["social"] = new JsonObject
            {
                ["squad_id"] = c.SquadId.ToString(),
                ["squad_leader"] = c.IsSquadLeader,
                ["army_guid"] = c.ArmyGUID.ToString(),
            };
        }

        if (Wants("inventory"))
        {
            o["inventory"] = Safe(() => player.Inventory == null ? null : StateDumper.Dump(player.Inventory.CreateSnapshot(), 4, 2000));
        }

        if (Wants("unlocks"))
        {
            var unlocks = new JsonObject();
            foreach (var (kind, ids) in c.Unlocks.ToArray())
            {
                unlocks[kind] = new JsonArray(ids.OrderBy(x => x).Select(x => (JsonNode)JsonValue.Create(x)).ToArray());
            }

            o["unlocks"] = unlocks;
            o["reputation"] = StateDumper.Dump(c.FactionReputation.ToDictionary(k => k.Key, v => v.Value));
        }

        return o;
    }

    private static JsonNode? Safe<T>(Func<T> get)
    {
        try
        {
            var v = get();
            return v switch
            {
                null => null,
                JsonNode n => n,
                _ => StateDumper.Dump(v, 1),
            };
        }
        catch (Exception ex)
        {
            return JsonValue.Create($"<threw {ex.GetBaseException().GetType().Name}>");
        }
    }
    /// <summary>The equipped frame's ability slots: the module item in each slot and the ability it triggers.</summary>
    private static JsonArray SlottedAbilities(CharacterEntity c)
    {
        var list = new JsonArray();
        var loadout = c.CurrentLoadout;
        if (loadout == null)
        {
            return list;
        }

        foreach (var slot in global::GameServer.Data.CharacterLoadout.LoadoutAbilitySlots)
        {
            var item = loadout.SlottedItems.GetValueOrDefault(slot);
            if (item == 0)
            {
                continue;
            }

            var module = global::GameServer.StaticDB.SDBInterface.GetAbilityModule(item);
            list.Add(new JsonObject { ["slot"] = slot.ToString(), ["item"] = item, ["ability"] = module?.AbilityChainId ?? 0 });
        }

        return list;
    }
}
