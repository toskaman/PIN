using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9: replays in PIN every ability the recording player activated in the retail capture and compares the
/// player's own status effects (added / removed within the same 1.5 s window) with ABILITY_TIMELINE.md. Only effects
/// seen in every retail activation are compared. Output: research/captures/2016-11-15/ABILITY_REPLAY.md
/// </summary>
[Collection("StaticDB")]
public class CaptureAbilityReplayTests
{
    private static readonly Dictionary<uint, uint> ClassCertToChassis = new()
    {
        [732] = 76164, [733] = 76133, [734] = 76132, [735] = 75775, [736] = 76337, [737] = 76338,
        [738] = 75774, [739] = 76335, [740] = 76336, [741] = 75772, [742] = 76331, [743] = 76332,
        [744] = 75773, [745] = 76333, [746] = 76334, [748] = 82360, [749] = 82394,
    };

    public sealed record Retail(uint Ability, string Name, int Count, HashSet<uint> Added, HashSet<uint> Removed)
    {
        /// <summary>Effects removed in at least one retail activation window.</summary>
        public HashSet<uint> RemovedAny { get; } = [];
    }

    public static List<Retail> ParseTimeline(string path)
    {
        var list = new List<Retail>();
        Retail? cur = null;
        foreach (var line in File.ReadAllLines(path))
        {
            var h = Regex.Match(line, @"^## (\d+) '(.*)' — (\d+) activation");
            if (h.Success)
            {
                cur = new Retail(uint.Parse(h.Groups[1].Value), h.Groups[2].Value, int.Parse(h.Groups[3].Value), [], []);
                list.Add(cur);
                continue;
            }

            if (cur == null)
            {
                continue;
            }

            var m = Regex.Match(line, @"^- (added|removed): (.*)$");
            if (!m.Success)
            {
                continue;
            }

            foreach (Match e in Regex.Matches(m.Groups[2].Value, @"(\d+) \((\d+)/(\d+)\)"))
            {
                if (m.Groups[1].Value == "removed")
                {
                    cur.RemovedAny.Add(uint.Parse(e.Groups[1].Value));
                }

                if (e.Groups[2].Value == e.Groups[3].Value)
                {
                    (m.Groups[1].Value == "added" ? cur.Added : cur.Removed).Add(uint.Parse(e.Groups[1].Value));
                }
            }
        }

        return list;
    }

    public static (HashSet<uint> Added, HashSet<uint> Removed, uint Item) Replay(uint abilityId, Dictionary<uint, List<uint>> itemsByAbility, List<CaptureLoadoutTests.RetailLoadout> retailLoadouts, double window = 1.5)
    {
        var shard = new FakeShard { CurrentTimeLong = 1_000_000 };
        // the retail loadout that slots an item running this ability (perks, gear and gadgets included)
        var retail = retailLoadouts.Count == 1 ? retailLoadouts[0] : null;
        var items = itemsByAbility.GetValueOrDefault(abilityId) ?? [];
        var item = retail?.Items.Values.First(i => i != 0 && SDBInterface.GetAbilityModule(i)?.AbilityChainId == abilityId)
            ?? items.Select(SDBInterface.GetRootItem).Where(r => r != null).OrderByDescending(r => r!.Type == 4).ThenByDescending(r => r!.ClassCertId != 0).ThenBy(r => r!.SdbId).Select(r => r!.SdbId).FirstOrDefault();
        var ri = item != 0 ? SDBInterface.GetRootItem(item) : null;
        var chassis = retail?.Chassis ?? (ri != null && ClassCertToChassis.TryGetValue(ri.ClassCertId, out var c) ? c : 76331u);
        var player = new TestPlayer(shard) { PlayerId = 9101, CharacterId = shard.GetNextGuid() };
        var ch = new CharacterEntity(shard, player.CharacterId) { Position = Vector3.Zero, AimDirection = Vector3.UnitX };
        ch.Load(new BasicCharacterData());
        ch.SetLevel(45);
        ch.SetControllingPlayer(player);
        player.CharacterEntity = ch;
        player.Inventory = new CharacterInventory(shard, player, ch);
        var refData = new LoadoutReferenceData { LoadoutId = retail?.Id ?? 1, ChassisId = chassis };
        if (retail != null)
        {
            // the retail loadout as inventory items (instance modules included) + perks, like a logged-in player's
            var configItems = new List<AeroMessages.GSS.Character.Event.LoadoutConfig_Item>();
            foreach (var (slot, slotItem) in retail.Items.Where(kv => kv.Value != 0))
            {
                var guid = player.Inventory.CreateItem(slotItem);
                if (retail.Modules.TryGetValue(slot, out var mods))
                {
                    player.Inventory.UpdateItemModules(guid, mods.ToArray());
                }

                configItems.Add(new AeroMessages.GSS.Character.Event.LoadoutConfig_Item { SlotIndex = (byte)slot, ItemGUID = guid });
            }

            player.Inventory.AddLoadout(new AeroMessages.GSS.Character.Event.Loadout
            {
                FrameLoadoutId = retail.Id,
                LoadoutName = retail.Name,
                LoadoutType = "battleframe",
                ChassisID = retail.Chassis,
                LoadoutConfigs =
                [
                    new AeroMessages.GSS.Character.Event.LoadoutConfig { ConfigID = 0, ConfigName = "pve", Items = [.. configItems], Visuals = [], Perks = [.. retail.Perks] },
                    new AeroMessages.GSS.Character.Event.LoadoutConfig { ConfigID = 1, ConfigName = "pvp", Items = [.. configItems], Visuals = [], Perks = [] },
                ],
            });
            refData = player.Inventory.GetLoadoutReferenceData(retail.Id);
        }
        else if (ri != null && ri.Type == 4)
        {
            refData.SlottedItemsPvE[LoadoutSlotType.Ability1] = item;
        }
        else if (ri != null && ri.Type == 20 && AuditSdb.ItemName(item).Contains("Medical", StringComparison.OrdinalIgnoreCase))
        {
            refData.SlottedItemsPvE[LoadoutSlotType.GearMedicalSystem] = item;
        }

        ch.ApplyLoadout(new CharacterLoadout(refData));
        shard.Entities[ch.EntityId] = ch;
        player.Ready();
        ch.EnergyParams = new AeroMessages.GSS.Character.Controller.EnergyParamsData { Max = 1000f, Delay = 0, Recharge = 1000f, Time = 1 };
        ch.SetCurrentHealth(ch.CurrentHealth / 2); // the recording player was in combat (medical system: health < 99 %)
        if (ri != null && ri.Type == 7)
        {
            player.Inventory.AddItemOrResource(item, 5); // consumables: ConsumeItem needs the item
        }

        // settle passives (perks, gear, gadgets), then take the baseline
        shard.Abilities.RefreshPassiveAbilities(ch);
        for (int t = 0; t < 20; t++)
        {
            shard.CurrentTimeLong += 100;
            shard.Abilities.Tick(0.1, shard.CurrentTimeLong, default);
        }

        var hostile = shard.EntityMan.SpawnCharacter(RuntimeAbilityAuditTests.FindHostileMonster(), new Vector3(3, 0, 0), level: 30);
        HashSet<uint> Now() => ch.GetActiveEffects().Where(e => e != null).Select(e => e.Effect.Id).ToHashSet();
        var before = Now();
        var added = new HashSet<uint>();
        var removed = new HashSet<uint>();
        var last = before;
        // stand in for the client: placement requests are sent before the activation
        shard.Abilities.HandleDeployableCalldownRequest(ch.EntityId, new AeroMessages.GSS.Character.Command.DeployableCalldownRequest { DeployableId = item, Position = new Vector3(3, 2, 0), Rotation = Quaternion.Identity });
        shard.Abilities.HandleVehicleCalldownRequest(ch.EntityId, new AeroMessages.GSS.Character.Command.VehicleCalldownRequest { VehicleID = RuntimeAbilityAuditTests.DefaultVehicleId, Position = new Vector3(3, -2, 0), Rotation = Quaternion.Identity });
        var exec = shard.Abilities.ExecuteAbility(shard, ch, abilityId, shard.CurrentTime, new AptitudeTargets(), item);
        if (exec is { } done && (done.Result.Success || done.Context.ActivationCommitted))
        {
            // as CombatController.ActivateAbility: the client's ability slot index of the loadout slot holding the item
            var loadoutSlot = ch.CurrentLoadout.SlottedItems.Where(kv => kv.Value == item).Select(kv => kv.Key).DefaultIfEmpty((LoadoutSlotType)0).First();
            byte abilitySlot = loadoutSlot switch
            {
                LoadoutSlotType.Ability1 => 0,
                LoadoutSlotType.Ability2 => 1,
                LoadoutSlotType.Ability3 => 2,
                LoadoutSlotType.AbilityHKM => 3,
                LoadoutSlotType.GearAuxWeapon => 5,
                LoadoutSlotType.GearMedicalSystem => 6,
                _ => 255,
            };
            shard.Abilities.OnAbilityActivationCommitted(ch, item, abilitySlot, shard.CurrentTime);
        }
        for (int t = 0; t <= (int)(window * 10); t++)
        {
            var now = Now();
            added.UnionWith(now.Except(last));
            removed.UnionWith(last.Except(now));
            last = now;
            shard.CurrentTimeLong += 100;
            shard.Abilities.Tick(0.1, shard.CurrentTimeLong, default);
            RuntimeAbilityAuditTests.SimulatePendingProjectiles(shard, ch, hostile);
        }

        return (added, removed, item);
    }

    [Fact]
    public void Replay_Retail_Activations()
    {
        var timeline = Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "ABILITY_TIMELINE.md");
        if (!AuditSdb.Available || !File.Exists(timeline))
        {
            return;
        }

        _ = AuditSdb.Raw;
        var modules = AuditSdb.SdbDict<GameServer.StaticDB.Records.dbitems.AbilityModule>("_abilityModule");
        var retailLoadouts = File.Exists(CaptureLoadoutTests.JsonPath)
            ? System.Text.Json.JsonSerializer.Deserialize<List<CaptureLoadoutTests.RetailLoadout>>(File.ReadAllText(CaptureLoadoutTests.JsonPath)) ?? []
            : [];
        var itemsByAbility = modules.Values.Where(m => m.AbilityChainId != 0).GroupBy(m => m.AbilityChainId).ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToList());
        var sb = new StringBuilder("# Retail ability activations replayed in PIN (generated)\n\n");
        sb.Append("Generated by `CaptureAbilityReplayTests` from `ABILITY_TIMELINE.md`: the player's own status effects added / removed within 1.5 s of the activation, retail (effects seen in every activation) vs PIN.\n\n");
        sb.Append("| Ability | Retail n | Item | Retail added | PIN added | Retail removed | PIN removed | Verdict |\n|---|---|---|---|---|---|---|---|\n");
        int match = 0, total = 0;
        foreach (var r in ParseTimeline(timeline))
        {
            // every retail loadout that slots the ability (the capture does not say which frame was out); first match wins
            var candidates = retailLoadouts.Where(l => l.Items.Values.Any(i => i != 0 && SDBInterface.GetAbilityModule(i)?.AbilityChainId == r.Ability)).ToList();
            (HashSet<uint> Added, HashSet<uint> Removed, uint Item) best = default;
            string used = "no retail loadout";
            var tried = new List<string>();
            foreach (var cand in candidates.Count == 0 ? [null] : candidates.Cast<CaptureLoadoutTests.RetailLoadout?>())
            {
                var run = Replay(r.Ability, itemsByAbility, cand == null ? [] : [cand]);
                bool fits = !r.Added.Except(run.Added).Any() && !r.Removed.Except(run.Removed).Any() && !run.Removed.Intersect(r.Added).Except(r.RemovedAny).Any();
                tried.Add($"{cand?.Id.ToString() ?? "none"}: +[{string.Join(" ", run.Added.OrderBy(v => v))}] -[{string.Join(" ", run.Removed.OrderBy(v => v))}]");
                if (best.Added == null || fits)
                {
                    best = run;
                    used = cand == null ? "no retail loadout" : $"loadout {cand.Id} '{cand.Name}'";
                }

                if (fits)
                {
                    break;
                }
            }

            var (added, removed, item) = best;
            var missAdd = r.Added.Except(added).ToList();
            var missRem = r.Removed.Except(removed).ToList();
            // an effect retail always added and never removed inside the window must not end early in PIN either
            var extraRem = removed.Intersect(r.Added).Except(r.RemovedAny).ToList();
            bool ok = missAdd.Count == 0 && missRem.Count == 0 && extraRem.Count == 0;
            match += ok ? 1 : 0;
            total++;
            string S(IEnumerable<uint> x) => string.Join(" ", x.OrderBy(v => v));
            sb.Append($"| {r.Ability} {r.Name} | {r.Count} | {item} ({used}) | {S(r.Added)} | {S(added)} | {S(r.Removed)} | {S(removed)} | {(ok ? "MATCH" : $"DIFF (missing added: {S(missAdd)}; missing removed: {S(missRem)}; ended early: {S(extraRem)}; tried {string.Join(" / ", tried)})")} |\n");
        }

        sb.Insert(0, $"Matched {match} of {total} abilities.\n\n");
        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "ABILITY_REPLAY.md"), sb.ToString());
    }
}
