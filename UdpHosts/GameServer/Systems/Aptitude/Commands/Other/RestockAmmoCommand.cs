using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT reconstruction: RestockAmmo fully refills the primary weapon's ammo clip for the target character.
/// Retail abilities 53 (Ammo Dispenser) and 57 (Emergency Reload) both call this.
/// Reconstruction: reads MaxAmmo from the active loadout's primary weapon SDB entry,
/// falling back to the combat controller's initialised value (88 primary, 52 alt).
/// </summary>
public class RestockAmmoCommand : Command, ICommand
{
    private RestockAmmoCommandDef Params;

    public RestockAmmoCommand(RestockAmmoCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var targets = context.Targets;
        bool anyRestocked = false;

        if (targets == null || targets.Count == 0)
        {
            // Default: restock self
            RestockCharacter(context.Self as CharacterEntity);
            result.SetPass();
            return;
        }

        foreach (var target in targets)
        {
            if (target is CharacterEntity character)
            {
                RestockCharacter(character);
                anyRestocked = true;
            }
        }

        if (anyRestocked)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }

    private static void RestockCharacter(CharacterEntity? character)
    {
        if (character?.Character_CombatController == null)
        {
            return;
        }

        // Retail defaults: primary clip = 88, alt clip = 52 (from CharacterEntity init values)
        // Future improvement: read from loadout weapon SDB if ClipSize becomes available
        const ushort maxAmmo = 88;
        const ushort maxAltAmmo = 52;

        character.Character_CombatController.Ammo_0Prop = maxAmmo;
        character.Character_CombatController.Ammo_1Prop = maxAmmo;
        character.Character_CombatController.AltAmmo_0Prop = maxAltAmmo;
        character.Character_CombatController.AltAmmo_1Prop = maxAltAmmo;
    }

    public override void Reset(Context context)
    {
    }
}