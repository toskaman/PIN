using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude.Commands.Duration;

namespace GameServer.Systems.Aptitude.Commands.Self;

public class ModifyPermissionCommand : Command, ICommand
{
    private ModifyPermissionCommandDef Params;

    public ModifyPermissionCommand(ModifyPermissionCommandDef par)
: base(par)
    {
        Params = par;
    }

    /// <summary>
    /// The permission bits this command sets (null = untouched). AUDIT pass 8: besides the community glider / glider HUD /
    /// jetpack values, the bits reconstructed from the 2016 retail capture (weapon, abilities… for the glider pad effects
    /// 3419 / 3758) — research/captures/2016-11-15/PERMISSIONS.md. Hover has no permission bit and stays unhandled.
    /// </summary>
    private IEnumerable<(PermissionFlagsData.CharacterPermissionFlags Flag, bool Value)> Bits()
    {
        if (Params == null)
        {
            yield break;
        }

        foreach (var (v, f) in new (bool? Value, PermissionFlagsData.CharacterPermissionFlags Flag)[]
                 {
                     (Params.Glider, PermissionFlagsData.CharacterPermissionFlags.glider),
                     (Params.GliderHud, PermissionFlagsData.CharacterPermissionFlags.glider_hud),
                     (Params.Jetpack, PermissionFlagsData.CharacterPermissionFlags.jetpack),
                     (Params.Weapon, PermissionFlagsData.CharacterPermissionFlags.weapon),
                     (Params.Abilities, PermissionFlagsData.CharacterPermissionFlags.abilities),
                     (Params.Movement, PermissionFlagsData.CharacterPermissionFlags.movement),
                     (Params.Sprint, PermissionFlagsData.CharacterPermissionFlags.sprint),
                     (Params.Jump, PermissionFlagsData.CharacterPermissionFlags.jump),
                     (Params.Interact, PermissionFlagsData.CharacterPermissionFlags.interact),
                     (Params.Melee, PermissionFlagsData.CharacterPermissionFlags.melee),
                     (Params.Crouch, PermissionFlagsData.CharacterPermissionFlags.crouch),
                     (Params.CalldownAbilities, PermissionFlagsData.CharacterPermissionFlags.calldown_abilities),
                     (Params.BattleframeAbilities, PermissionFlagsData.CharacterPermissionFlags.battleframe_abilities),
                 })
        {
            if (v != null)
            {
                yield return (f, (bool)v);
            }
        }
    }

    private static CharacterEntity Target(Context context) =>
        context.Self is CharacterEntity sc ? sc : (context.Targets.Count > 0 && context.Targets.Peek() is CharacterEntity tc ? tc : null);

    private void Set(Context context, bool invert)
    {
        if (Target(context) is CharacterEntity character)
        {
            foreach (var (flag, value) in Bits())
            {
                character.SetPermissionFlag(flag, invert ? !value : value);
            }
        }
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Target(context) is CharacterEntity && Bits().Any())
        {
            context.Actives[this] = null;
        }

        Set(context, false);
        result.SetPass();
    }

    public override void Reset(Context context) => Set(context, true);

    public void OnApply(Context context, ICommandActiveContext activeCommandContext) => Set(context, false);

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext) => Set(context, true);
}
