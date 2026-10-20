using System;
using System.Collections.Generic;
using System.Numerics;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.NPC;

/// <summary>
/// Spawn tables are server-only data: the client SDB keeps only the command ids (aptgss::ActivateSpawnTableCommandDef,
/// 54 commands). For the summons whose ability name/description says exactly what they spawn, the adds are
/// reconstructed below (APPROXIMATION_REGISTER: spawn tables); every other spawn table stays a logged no-op.
/// </summary>
public class ActivateSpawnTableCommand : Command, ICommand
{
    // command id -> (monster id, count, source of the reconstruction)
    private static readonly Dictionary<uint, (uint Monster, int Count)> Reconstructed = new()
    {
        [1151662] = (1030, 3), // 34415 "Summon Hisser Guardians" (Hisser Queen) -> Hisser Broodling
        [515552] = (633, 3),   // 35273 "Brontodon Herd Spawn Apply" -> Young Brontodon herd
        [1114908] = (1750, 3), // 37640 "Mob - Hynea Pack Leader Spawn" -> Hyena Scavenger pack
        [860048] = (2323, 4),  // 38199 "King Skiver Initial Skiver Spawns" -> Skiver
        [344882] = (692, 3),   // 35287 "Melding Acolyte Summon 1" ("hisser spawn wave") -> Acolyte Hisser
        [347833] = (692, 3),   // 35288 "Melding Acolyte Summon 2"
        [347837] = (692, 3),   // 35289 "Melding Acolyte Summon 3"
        [483076] = (538, 3),   // 36081 Melding Wyrm "spawns 3 small melded wyrms" -> Melded Spawnling
        // Round 24f (2026-10-19): abilities whose client name/description states the summon (counts estimated, see APPROXIMATION_REGISTER).
        [520318] = (2342, 3),  // 35232/35302 "(Small) Aranhas Lair Popped Call" ("activate the spawner") -> Aranha
        [215177] = (2485, 3),  // 35242 "Toxic Aranhas Lair Popped Call" -> Toxic Aranha
        [338135] = (241, 3),   // 35239 "Mosquito Lair Popped Call" -> Culex
        [194227] = (241, 3),   // 36655/34509 "Giant Culex Lair Effects + Spawns" -> Culex
        [394157] = (2896, 2),  // 35657 "Chosen Tortured Soul Spawner Effect" -> Tortured Soul
        [923506] = (584, 3),   // 38603 Devils Tusk Wyrm "spawns 3 small wyrms" -> Brinewyrm
        [779442] = (1514, 3),  // 37747 "Reaper Scavenger Spawn" ("attracts reapers") -> Reaper Raider
        [784657] = (2740, 3),  // 37748 "Reaper Hacker Spawn" ("attracts reapers") -> Reaper
        [1315624] = (596, 3),  // 39352 "Nautilus Argonaut Spawns Ability" -> Argonaut
        [1333298] = (2444, 3), // 40862 "Dr. Gracier Ice Aranhas Ability" -> Icy Aranha
        [1489642] = (3175, 3), // 41473 "Ophanim Tsar Kamikaze Drones Ability" -> Ophanim Kamikaze Bot
        [1617678] = (1032, 3), // 40821 "Anzu Multi-Decoy Ability" -> Decoy NPC
        // Round 25 (2026-10-20): the summoner's SDB name (Deployable localized name / ability module item name) states the
        // summon; the client gives these abilities no name of their own.
        [205723] = (2658, 3),  // 34501/34134 deployable 547 "Marauder Drop Pod" (spawn ability) -> Black Hills Marauder
        [627073] = (2771, 3),  // 37181 deployable 1904 "Chosen Drop Pod" (spawn ability) -> Chosen Infantry
        [1633492] = (1767, 2), // 37651 module 96893 "NPC Blackhills K9 Wrangler Pet Spawn" -> Black Hills Hound
    };

    // Spawned adds never run a spawn table themselves, and a summoner spawns at most once every 20 s
    // (guards against a spawned monster carrying the same summon module and cascading).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, byte> SpawnedByTable = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, DateTime> LastSpawn = new();

    private ActivateSpawnTableCommandDef Params;

    public ActivateSpawnTableCommand(ActivateSpawnTableCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var id = Params?.Id ?? 0;
        if (!Reconstructed.TryGetValue(id, out var entry) || context.Shard?.EntityMan == null)
        {
            Logger.Debug("ActivateSpawnTable {CommandId}: spawn table data not available, nothing spawned", id);
            result.SetPass();
            return;
        }

        var self = context.Self ?? context.Initiator;
        if (self is global::GameServer.Entities.IEntity se)
        {
            if (SpawnedByTable.ContainsKey(se.EntityId)
                || (LastSpawn.TryGetValue(se.EntityId, out var last) && (DateTime.UtcNow - last).TotalSeconds < 20))
            {
                result.SetPass();
                return;
            }

            LastSpawn[se.EntityId] = DateTime.UtcNow;
        }

        var center = self?.Position ?? context.InitPosition;
        for (int i = 0; i < entry.Count; i++)
        {
            var angle = (2 * Math.PI * i) / entry.Count;
            var pos = new Vector3(center.X + (float)(Math.Cos(angle) * 4.0), center.Y + (float)(Math.Sin(angle) * 4.0), center.Z + 0.5f);
            var npc = context.Shard.EntityMan.SpawnCharacter(entry.Monster, pos);
            if (npc != null)
            {
                SpawnedByTable[npc.EntityId] = 0;
                context.Targets.Push(npc);
            }
        }

        Logger.Information("ActivateSpawnTable {CommandId}: spawned {Count}x monster {Monster} around {Self}", id, entry.Count, entry.Monster, self);
        result.SetPass();
    }
}
