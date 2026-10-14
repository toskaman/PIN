using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.NPC;

/// <summary>
/// AUDIT: turns the chain's self into another dbcharacter::Monster (polymorph consumables, NPC model switches). The
/// monster id is server-only data; <see cref="NpcEquipMonsterParams"/> holds what was reconstructed from the client
/// SDB (research/audit/NPC_EQUIP_MONSTER.md). Run from a status effect, the polymorph ends with the effect.
/// Commands without reconstructed data pass without changing anything.
/// </summary>
public class NPCEquipMonsterCommand : Command, ICommand
{
    private NPCEquipMonsterCommandDef Params;

    public NPCEquipMonsterCommand(NPCEquipMonsterCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var entry = NpcEquipMonsterParams.Get(Params.Id);
        if (entry != null && context.Self is CharacterEntity character)
        {
            if (entry.Revert)
            {
                character.EndPolymorph();
            }
            else if (entry.MonsterId != 0)
            {
                character.PolymorphMonster(entry.MonsterId);
                if (context.ExecutionHint == ExecutionHint.ApplyEffect)
                {
                    context.Actives[this] = new PolymorphActiveContext();
                }
            }
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        (context.Self as CharacterEntity)?.EndPolymorph();
    }
}

/// <summary>AUDIT: marks a polymorph started by a status effect so that its removal turns the entity back.</summary>
public class PolymorphActiveContext : ICommandActiveContext
{
}
