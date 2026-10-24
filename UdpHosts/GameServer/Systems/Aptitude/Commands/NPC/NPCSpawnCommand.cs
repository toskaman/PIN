using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.NPC;

/// <summary>
/// Spawns a dbcharacter::Monster at the ability position. MonsterId is server-only: 5 of 297 commands carry it, the
/// others use the id reconstructed from the client SDB (StaticDB/CustomData/Reconstructed/npc_spawn.json, see
/// research/audit/NPC_SPAWN.md); commands without evidence spawn nothing.
/// The spawned NPC becomes a target: the retail chains always act on it next ("TargetClear → NPCSpawn →
/// ImpactApplyEffect" for the Decoy, pets and turret gunners). Turret gunners are not spawned for deployables whose
/// turret is already driven by the PIN turret AI (APPROXIMATION_REGISTER: NPCSpawn turret gunners).
/// </summary>
public class NPCSpawnCommand : Command, ICommand
{
    private NPCSpawnCommandDef Params;

    public NPCSpawnCommand(NPCSpawnCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        uint monsterId = Params.MonsterId != 0 ? Params.MonsterId : StaticDB.NpcSpawnParams.MonsterFor(Params.Id);
        if (monsterId == 0)
        {
            result.SetPass();
            return;
        }

        // Turret gunners: in retail a deployable turret's constructed ability spawns an invisible gunner NPC that takes
        // control of the turret (TurretControl). PIN turrets aim and fire through AIEngine.TickTurrets instead, so a gunner
        // spawned next to a turret that already has its TurretEntity would only add a second, free-roaming shooter.
        if (context.Self is DeployableEntity { Turret: not null })
        {
            Logger.Debug("{Command} {CommandId}: gunner {MonsterId} not spawned, the deployable's turret is driven by the turret AI", nameof(NPCSpawnCommand), Params.Id, monsterId);
            result.SetPass();
            return;
        }

        var owner = Params.SetOwner ? context.Self as CharacterEntity : null;
        var position = context.InitPosition != Vector3.Zero || context.Self == null ? context.InitPosition : context.Self.Position;

        var npc = context.Shard.EntityMan.SpawnCharacter(monsterId, position, owner);
        if (npc != null)
        {
            context.Targets.Push(npc);
        }

        result.SetPass();
    }
}
