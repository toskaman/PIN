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
