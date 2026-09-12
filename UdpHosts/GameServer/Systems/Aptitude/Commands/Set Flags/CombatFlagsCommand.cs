using AeroMessages.GSS.Character;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.SetFlags;

public class CombatFlagsCommand : Command, ICommand
{
    private readonly CombatFlagsCommandDef Params;

    public CombatFlagsCommand(CombatFlagsCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is CharacterEntity character)
        {
            CombatFlagsData.CharacterCombatFlags flags = 0;
            if (Params.RestrictMovement != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_movement;
            }

            if (Params.RestrictWeapon != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_weapon;
            }

            if (Params.RestrictAbilities != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_abilities;
            }

            if (Params.RemoveHitboxes != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.remove_hitboxes;
            }

            if (Params.ImmuneFalldamage != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.immune_falldamage;
            }

            if (Params.RestrictSprint != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_sprint;
            }

            if (Params.RestrictMelee != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_melee;
            }

            if (Params.RestrictInteraction != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_interaction;
            }

            if (Params.KnockDown != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.knock_down;
            }

            if (Params.RestrictStumble != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.restrict_stumble;
            }

            if (Params.MoveThroughObjects != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.move_through_objects;
            }

            if (Params.ReversedControls != 0)
            {
                flags |= CombatFlagsData.CharacterCombatFlags.reversed_controls;
            }

            // Restrict camera is explicitly excluded to prevent camera lock bug
            character.SetCombatFlags(new CombatFlagsData { Value = flags, Time = context.Shard.CurrentTime });
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        if (context.Self is CharacterEntity character)
        {
            character.SetCombatFlags(new CombatFlagsData { Value = 0, Time = context.Shard.CurrentTime });
        }
    }
}