using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude.Commands.NPC;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: loadout swap. The loadout ids are server-only; <see cref="EquipLoadoutParams"/> holds the polymorph
/// battleframes reconstructed from the client SDB ("Polymorph: X" consumables equip the "Polymorph: X Battleframe"
/// chassis item, research/audit/NPC_EQUIP_MONSTER.md). Run from a status effect, the original loadout comes back when
/// the effect ends. The PvP-mode swaps (no data) still pass without changing anything.
/// </summary>
public class EquipLoadoutCommand : Command, ICommand
{
    private EquipLoadoutCommandDef Params;

    public EquipLoadoutCommand(EquipLoadoutCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var entry = EquipLoadoutParams.Get(Params.Id);
        if (entry != null && entry.ChassisId != 0 && context.Self is CharacterEntity character)
        {
            character.PolymorphChassis(entry.ChassisId);
            if (context.ExecutionHint == ExecutionHint.ApplyEffect)
            {
                context.Actives[this] = new PolymorphActiveContext();
            }
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        (context.Self as CharacterEntity)?.EndPolymorph();
    }
}
