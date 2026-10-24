using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: implemented. Forces the damage type of a weapon (WeaponIndex 0 = every weapon, else weapon slot index - 1)
/// for the lifetime of the effect that runs it; read back by RequireDamageType (elemental weapon mods, melding
/// chambers). BonusAmt is not applied: its sign/scale conventions (-1, -1.1, 0.01 with regop) are not documented.
/// </summary>
public class SetWeaponDamageTypeCommand : Command, ICommand
{
    private SetWeaponDamageTypeCommandDef Params;

    public SetWeaponDamageTypeCommand(SetWeaponDamageTypeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity character)
        {
            byte key = Params.WeaponIndex == 0 ? byte.MaxValue : (byte)(Params.WeaponIndex - 1);
            bool had = character.WeaponDamageTypeOverrides.TryGetValue(key, out var previous);
            character.WeaponDamageTypeOverrides[key] = Params.DamageType;
            context.Actives[this] = new Undo { Key = key, Had = had, Previous = previous };
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (activeCommandContext is Undo u && context.Self is global::GameServer.Entities.Character.CharacterEntity character)
        {
            if (u.Had)
            {
                character.WeaponDamageTypeOverrides[u.Key] = u.Previous;
            }
            else
            {
                character.WeaponDamageTypeOverrides.Remove(u.Key);
            }
        }
    }

    private sealed class Undo : ICommandActiveContext
    {
        public byte Key { get; set; }
        public bool Had { get; set; }
        public byte Previous { get; set; }
    }
}
