#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Data;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Interaction;
using GameServer.Systems.Resources;

namespace GameServer.Systems.TestDrive;

/// <summary>
/// Exhaustive sweeps for the release run (2026-10-03): every ability, item, vehicle, deployable, NPC and thumper beacon
/// in the static DB is exercised against a real connected character, one id at a time, on the shard thread, and the
/// world is put back after each one (spawned entities and encounters removed, items taken back, position, health and
/// effects restored). Each id reports ok / outcome / exception so a release report can list every failure.
/// Development/test only: reached through the TestDrive hub.
/// </summary>
internal static class TestDriveSweep
{
    public static readonly string[] Kinds = ["ability", "item", "use_item", "vehicle", "deployable", "npc", "thumper"];

    private static readonly Dictionary<string, string> CatalogField = new()
    {
        ["ability"] = "_abilityData",
        ["item"] = "_rootItem",
        ["use_item"] = "_rootItem",
        ["vehicle"] = "_vehicleInfo",
        ["deployable"] = "_deployable",
        ["npc"] = "_monster",
        ["thumper"] = "_resourceNodeBeaconCalldownCommandDef",
        ["battleframe"] = "_battleframe",
    };

    /// <summary>Static DB dictionaries by field name with their sizes, or the ids of one of them.</summary>
    public static JsonObject Catalog(string? name, int offset, int limit)
    {
        var fields = typeof(SDBInterface).GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
            .Where(f => typeof(IDictionary).IsAssignableFrom(f.FieldType)).ToList();
        if (string.IsNullOrEmpty(name))
        {
            var all = new JsonObject();
            foreach (var f in fields)
            {
                all[f.Name] = (f.GetValue(null) as IDictionary)?.Count;
            }

            return new JsonObject { ["tables"] = all, ["kinds"] = new JsonArray(CatalogField.Select(k => (JsonNode)new JsonObject { ["kind"] = k.Key, ["table"] = k.Value }).ToArray()) };
        }

        var fieldName = CatalogField.GetValueOrDefault(name, name);
        var field = fields.FirstOrDefault(f => f.Name == fieldName);
        if (field?.GetValue(null) is not IDictionary dict)
        {
            return new JsonObject { ["error"] = $"no static DB table '{name}'" };
        }

        var ids = Ids(dict);
        return new JsonObject
        {
            ["table"] = fieldName,
            ["total"] = ids.Count,
            ["ids"] = new JsonArray(ids.Skip(offset).Take(limit).Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()),
        };
    }

    public static List<ulong> Ids(string kind)
    {
        var fieldName = CatalogField.GetValueOrDefault(kind, kind);
        var field = typeof(SDBInterface).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        return field?.GetValue(null) is IDictionary dict ? Ids(dict) : [];
    }

    private static List<ulong> Ids(IDictionary dict)
    {
        var ids = new List<ulong>();
        foreach (var key in dict.Keys)
        {
            try
            {
                ids.Add(Convert.ToUInt64(key));
            }
            catch
            {
            }
        }

        ids.Sort();
        return ids;
    }

    /// <summary>Runs one batch of a sweep. Must be called on the player's shard thread.</summary>
    public static JsonObject Run(INetworkPlayer player, string kind, IReadOnlyList<ulong> ids, bool keep = false)
    {
        var results = new JsonArray();
        var character = player.CharacterEntity;
        if (character == null)
        {
            return new JsonObject { ["error"] = "character not in world" };
        }

        // Inventory as it was: whatever the batch grants (created items, items granted by ability chains,
        // resources) is taken back afterwards with one inventory packet, so sweeps neither pollute the saved
        // character nor flood the client with a full inventory per item.
        var inventory = player.Inventory;
        var itemsBefore = keep || inventory == null ? null : new HashSet<ulong>(inventory.Items.Keys);
        var resourcesBefore = keep || inventory == null ? null : inventory.Resources.ToDictionary(r => r.Key, r => r.Value.Quantity);
        try
        {
            foreach (var id in ids)
            {
                var one = RunOne(player, character, kind, id, keep);
                results.Add(one);
                if (one["left_zone"] != null)
                {
                    break; // the character is no longer here: the rest of the batch would run against nothing
                }
            }
        }
        finally
        {
            if (itemsBefore != null && resourcesBefore != null && player.CharacterEntity != null)
            {
                var changed = false;
                foreach (var guid in inventory!.Items.Keys.Where(g => !itemsBefore.Contains(g)).ToArray())
                {
                    changed |= inventory.RemoveItemQuietly(guid);
                }

                changed |= inventory.RestoreResourcesQuietly(resourcesBefore);
                if (changed)
                {
                    inventory.SendFullInventory();
                }
            }
        }

        return new JsonObject { ["kind"] = kind, ["count"] = ids.Count, ["results"] = results };
    }

    private static JsonObject RunOne(INetworkPlayer player, CharacterEntity character, string kind, ulong id, bool keep)
    {
        var shard = character.Shard;
        var watch = Stopwatch.StartNew();
        var result = new JsonObject { ["id"] = id };
        var position = character.Position;
        var health = character.CurrentHealth;
        var entitiesBefore = new HashSet<ulong>(shard.Entities.Keys);
        var encountersBefore = new HashSet<ulong>(shard.Encounters.Keys);
        var front = position + (Flat(character.AimDirection) * 12f);
        try
        {
            switch (kind)
            {
                case "ability":
                    {
                        var hazard = Hazard(shard, (uint)id);
                        if (hazard != null && !AllowHazards)
                        {
                            result["ok"] = true;
                            result["skipped"] = hazard;
                            result["outcome"] = "skipped: " + hazard;
                            break;
                        }

                        var outcome = shard.Abilities.ExecuteAbility(shard, character, (uint)id, shard.CurrentTime, new AptitudeTargets(character));
                        if (!outcome.HasValue)
                        {
                            // apt::AbilityData row without a chain: nothing a player could trigger.
                            result["ok"] = true;
                            result["skipped"] = "no ability chain in the static DB";
                            result["outcome"] = "skipped: no ability chain";
                            break;
                        }

                        // HALT only comes from a ReturnCommand of the ability data (ReturnHalt=1): a designed stop, not an error.
                        result["ok"] = true;
                        result["outcome"] = outcome.Value.Result.ToString();
                        break;
                    }

                case "item":
                    {
                        var info = SDBInterface.GetRootItem((uint)id);
                        if (info == null)
                        {
                            result["ok"] = false;
                            result["outcome"] = "no RootItem";
                            break;
                        }

                        var inventory = player.Inventory;
                        if (((ItemFlags)info.Flags).HasFlag(ItemFlags.Resource))
                        {
                            var had = inventory.GetResourceQuantity((uint)id);
                            inventory.AddResource((uint)id, 1);
                            var now = inventory.GetResourceQuantity((uint)id);
                            inventory.SetResource((uint)id, had);
                            result["ok"] = now == had + 1;
                            result["outcome"] = $"resource {had} -> {now} (restored)";
                        }
                        else
                        {
                            var guid = inventory.CreateItem((uint)id);
                            var present = guid != 0 && inventory.TryGetItem(guid, out _);
                            if (guid != 0)
                            {
                                inventory.RemoveItemQuietly(guid); // one inventory packet per batch (see Run)
                            }

                            result["ok"] = present;
                            result["outcome"] = present ? "item created and removed" : "CreateItem returned no item";
                        }

                        break;
                    }

                case "use_item":
                    UseItem(player, character, (uint)id, result);
                    break;
                case "vehicle":
                    shard.EntityMan.SpawnVehicle((ushort)id, front, Quaternion.Identity, null, false);
                    result["ok"] = NewEntities(shard, entitiesBefore).Count > 0;
                    break;
                case "deployable":
                    {
                        // Some deployables are one-shot: their own ability destroys them during the spawn (e.g. 4208
                        // DestroyAbilityObjectCommand), so the returned entity, not the survivors, proves the spawn.
                        var deployable = shard.EntityMan.SpawnDeployable((uint)id, front, Quaternion.Identity);
                        result["ok"] = deployable != null || NewEntities(shard, entitiesBefore).Count > 0;
                        if (deployable != null && NewEntities(shard, entitiesBefore).Count == 0)
                        {
                            result["outcome"] = "spawned and removed itself (one-shot deployable)";
                        }
                    }
                    break;
                case "npc":
                    shard.EntityMan.SpawnCharacter((uint)id, front);
                    result["ok"] = NewEntities(shard, entitiesBefore).Count > 0;
                    break;
                case "thumper":
                    {
                        var def = SDBInterface.GetResourceNodeBeaconCalldownCommandDef((uint)id);
                        if (def == null)
                        {
                            result["ok"] = false;
                            result["outcome"] = "no beacon calldown definition";
                            break;
                        }

                        var zone = player.CurrentZone?.ID ?? 448;
                        var nodeType = ResourceVeinService.ResolveNodeTypeAtPosition(zone, front);
                        var thumper = shard.EncounterMan.CreateThumper(nodeType, front, character, def);
                        result["ok"] = thumper != null && NewEntities(shard, entitiesBefore).Count > 0;
                        result["outcome"] = $"node type {nodeType}";
                        break;
                    }

                default:
                    result["ok"] = false;
                    result["outcome"] = $"unknown sweep kind '{kind}'";
                    break;
            }
        }
        catch (Exception ex)
        {
            var e = ex.GetBaseException();
            result["ok"] = false;
            result["exception"] = $"{e.GetType().Name}: {e.Message}";
            result["at"] = e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("GameServer", StringComparison.Ordinal))?.Trim();
        }

        if (!ReferenceEquals(character.Shard, shard) || player.Status != IPlayer.PlayerStatus.Playing)
        {
            result["left_zone"] = true;
        }

        // Put the world back.
        var spawned = NewEntities(shard, entitiesBefore);
        if (spawned.Count > 0)
        {
            result["spawned"] = new JsonArray(spawned.Select(e => (JsonNode)JsonValue.Create(e.GetType().Name)!).ToArray());
        }

        if (keep)
        {
            // Left running on purpose (e.g. a full thump observed by the orchestrator).
            result["kept"] = new JsonArray(shard.Encounters.Keys.Where(k => !encountersBefore.Contains(k)).Select(k => (JsonNode)JsonValue.Create(k.ToString())!).ToArray());
            result["ms"] = Math.Round(watch.Elapsed.TotalMilliseconds, 1);
            return result;
        }

        foreach (var guid in shard.Encounters.Keys.Where(k => !encountersBefore.Contains(k)).ToList())
        {
            try
            {
                shard.EncounterMan.Remove(guid);
            }
            catch
            {
            }
        }

        foreach (var entity in spawned)
        {
            try
            {
                shard.EntityMan.Remove(entity.EntityId);
            }
            catch
            {
            }
        }

        try
        {
            if (kind == "ability")
            {
                result["died"] = !character.Alive || character.CurrentHealth == 0;
                character.ClearAllActiveEffects();
                if (!character.Alive || character.CurrentHealth == 0)
                {
                    shard.PlayerRespawn.ForceRespawn(character);
                }

                if (Vector3.Distance(character.Position, position) > 1f)
                {
                    result["moved"] = Math.Round(Vector3.Distance(character.Position, position), 1);
                    character.SetPosition(position);
                }

                character.SetCurrentHealth(Math.Max(health, 1));
            }
        }
        catch (Exception ex)
        {
            result["restore_error"] = ex.GetBaseException().Message;
        }

        result["ms"] = Math.Round(watch.Elapsed.TotalMilliseconds, 1);
        return result;
    }

    /// <summary>Set by the hub (body "allow_hazards") to also run abilities that leave the zone.</summary>
    [ThreadStatic]
    public static bool AllowHazards;

    // Commands that take the character out of the zone (loading screen into another map, queues): running them in a
    // sweep strands the client on a loading screen (seen 2026-10-03 with ability ids 40837-40856).
    private static readonly HashSet<string> HazardCommands = new(StringComparer.Ordinal)
    {
        "TeleportInstanceCommand", "MatchMakingQueueCommand",
    };

    /// <summary>Name of the first zone-changing command reachable from the ability's chain (sub-chains followed), or null.</summary>
    public static string? Hazard(IShard shard, uint abilityId)
    {
        var data = SDBInterface.GetAbilityData(abilityId);
        if (data == null || data.Chain == 0)
        {
            return null;
        }

        var seen = new HashSet<uint>();
        var pending = new Stack<(uint Chain, int Depth)>();
        pending.Push((data.Chain, 0));
        while (pending.Count > 0)
        {
            var (chainId, depth) = pending.Pop();
            if (chainId == 0 || depth > 8 || !seen.Add(chainId))
            {
                continue;
            }

            Chain chain;
            try
            {
                chain = shard.Abilities.Factory.LoadChain(chainId);
            }
            catch
            {
                continue;
            }

            foreach (var command in chain.Commands)
            {
                if (command == null)
                {
                    continue;
                }

                var type = command.GetType();
                if (HazardCommands.Contains(type.Name))
                {
                    return type.Name;
                }

                var paramsField = type.GetField("Params", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                var par = paramsField?.GetValue(command);
                if (par == null)
                {
                    continue;
                }

                foreach (var prop in par.GetType().GetProperties())
                {
                    if (prop.Name.EndsWith("Chain", StringComparison.Ordinal) && prop.PropertyType == typeof(uint) && prop.GetValue(par) is uint sub && sub != 0)
                    {
                        pending.Push((sub, depth + 1));
                    }
                }
            }
        }

        return null;
    }

    private static readonly string[] EquipSlots =
    [
        "primary", "secondary", "aux_weapon", "medical", "torso", "head", "arms", "legs", "reactor", "os", "gadget1",
        "gadget2", "backpack", "ability1", "vehicle", "glider",
    ];

    /// <summary>
    /// Uses an item the way the game would: an item with an ability module runs its ability chain (consumables,
    /// calldowns, deployables, abilities); equipment is put on through a temporary equipment override in a slot
    /// that accepts its type, the loadout is re-applied, then the override is cleared.
    /// </summary>
    private static void UseItem(INetworkPlayer player, CharacterEntity character, uint id, JsonObject result)
    {
        var shard = character.Shard;
        var info = SDBInterface.GetRootItem(id);
        if (info == null)
        {
            result["ok"] = false;
            result["outcome"] = "no RootItem";
            return;
        }

        var type = (ItemType)info.Type;
        result["type"] = type.ToString();
        var module = SDBInterface.GetAbilityModule(id);
        if (module != null && module.AbilityChainId != 0)
        {
            var hazard = Hazard(shard, module.AbilityChainId);
            if (hazard != null && !AllowHazards)
            {
                result["ok"] = true;
                result["skipped"] = hazard;
                result["outcome"] = "skipped: " + hazard;
                return;
            }

            var guid = ((ItemFlags)info.Flags).HasFlag(ItemFlags.Resource) ? 0ul : player.Inventory.CreateItem(id);
            try
            {
                var health = character.CurrentHealth;
                var outcome = shard.Abilities.ExecuteAbility(shard, character, module.AbilityChainId, shard.CurrentTime, new AptitudeTargets(character), id);
                result["use"] = "ability chain " + module.AbilityChainId;
                if (!outcome.HasValue && (SDBInterface.GetAbilityData(module.AbilityChainId)?.Chain ?? 0) == 0)
                {
                    // Same as the ability sweep: the module points at an ability with no apt::AbilityData chain in
                    // the static DB, so the game itself does nothing when it is used. Reported, not a server error.
                    result["ok"] = true;
                    result["skipped"] = "ability " + module.AbilityChainId + " has no chain in the static DB";
                    result["outcome"] = "skipped: no ability chain";
                }
                else
                {
                    // HALT comes from a ReturnCommand of the ability data: a designed stop (see the ability sweep).
                    result["ok"] = outcome.HasValue;
                    result["outcome"] = outcome.HasValue ? outcome.Value.Result.ToString() : "chain did not run";
                }
                result["health_delta"] = character.CurrentHealth - health;
            }
            finally
            {
                if (guid != 0)
                {
                    player.Inventory.RemoveItemQuietly(guid); // batched packet (see Run)
                }
            }

            return;
        }

        foreach (var name in EquipSlots)
        {
            if (!CharacterLoadout.TryParseSlot(name, out var slot) || CharacterLoadout.GetAcceptedItemType(slot) != type)
            {
                continue;
            }

            shard.Admin.ExecuteCommand($"tmpeq_set {name} {id}", player);
            result["use"] = "equipped in " + name;
            result["ok"] = character.CurrentLoadout != null;
            result["outcome"] = "temporary equipment override applied";
            shard.Admin.ExecuteCommand("tmpeq_clear", player);
            return;
        }

        result["ok"] = true;
        result["use"] = "none";
        result["outcome"] = $"not usable or equippable directly (type {type})";
    }

    /// <summary>Entities around the character (NPCs, vehicles, deployables, encounters' props, other players).</summary>
    public static JsonObject Nearby(INetworkPlayer player, float radius, int max)
    {
        var character = player.CharacterEntity;
        var list = new JsonArray();
        if (character != null)
        {
            foreach (var entity in character.Shard.Entities.Values
                         .Where(e => !ReferenceEquals(e, character) && Vector3.Distance(e.Position, character.Position) <= radius)
                         .OrderBy(e => Vector3.Distance(e.Position, character.Position)).Take(max))
            {
                var o = StateDumper.EntityRef(entity);
                o["distance"] = Math.Round(Vector3.Distance(entity.Position, character.Position), 1);
                o["position"] = StateDumper.Dump(entity.Position);
                o["interactable"] = entity is BaseEntity b && b.IsInteractable();
                list.Add(o);
            }
        }

        return new JsonObject { ["count"] = list.Count, ["entities"] = list };
    }

    /// <summary>Every interactable entity of the character's shard (terminals, vendors, garages, mission givers...).</summary>
    /// <summary>Begins the interaction of the character with an interactable entity exactly as the Interact key does.</summary>
    public static JsonObject Interact(INetworkPlayer player, ulong entityId)
    {
        var character = player.CharacterEntity;
        var answer = new JsonObject { ["entity_id"] = entityId.ToString() };
        if (character == null)
        {
            answer["ok"] = false;
            answer["error"] = "no character";
            return answer;
        }

        var shard = character.Shard;
        var target = shard.Entities.Values.OfType<BaseEntity>()
            .FirstOrDefault(x => x.EntityId == entityId || (x.EntityId & ~0xFFul) == (entityId & ~0xFFul));
        if (target == null || !target.IsInteractable() || target is not IAptitudeTarget aptitudeTarget)
        {
            answer["ok"] = false;
            answer["error"] = target == null ? "entity not found" : "entity is not interactable";
            return answer;
        }

        var result = new CommandResult { Success = true };
        var context = new Context(shard, character)
        {
            ExecutionId = Guid.NewGuid(),
            InitTime = shard.CurrentTime,
            Targets = new AptitudeTargets(aptitudeTarget),
        };
        new BeginInteractionCommand(1).Execute(context, ref result);
        answer["ok"] = result.Success;
        answer["outcome"] = result.ToString();
        answer["interaction_type"] = target.Interaction?.Type.ToString();
        answer["distance"] = Math.Round(Vector3.Distance(target.Position, character.Position), 1);
        return answer;
    }

    public static JsonObject Interactables(INetworkPlayer player)
    {
        var character = player.CharacterEntity;
        var list = new JsonArray();
        if (character != null)
        {
            foreach (var entity in character.Shard.Entities.Values.OfType<BaseEntity>().Where(e => e.IsInteractable()))
            {
                var o = StateDumper.EntityRef(entity);
                o["interaction_type"] = entity.Interaction?.Type.ToString();
                o["radius"] = entity.Interaction?.Radius;
                o["distance"] = Math.Round(Vector3.Distance(entity.Position, character.Position), 1);
                o["position"] = StateDumper.Dump(entity.Position);
                list.Add(o);
            }
        }

        return new JsonObject { ["count"] = list.Count, ["interactables"] = list };
    }

    private static Vector3 Flat(Vector3 aim)
    {
        var flat = new Vector3(aim.X, aim.Y, 0f);
        return flat.LengthSquared() < 0.0001f ? Vector3.UnitY : Vector3.Normalize(flat);
    }

    private static List<IEntity> NewEntities(IShard shard, HashSet<ulong> before)
        => shard.Entities.Where(kv => !before.Contains(kv.Key) && kv.Value is not CharacterEntity { IsPlayerControlled: true }).Select(kv => kv.Value).ToList();
}
