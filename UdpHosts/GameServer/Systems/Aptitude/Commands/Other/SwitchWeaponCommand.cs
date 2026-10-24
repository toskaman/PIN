using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Switches Self to weapon slot TargetWeaponSlot (SDB convention 1 = holstered, 2 = primary,
/// 3 = secondary, i.e. net index slot-1, same as RequireWeaponArmed). With RestoreOnRollback the previous weapon is
/// re-selected when the owning effect is removed. The client predicts the switch; this keeps server state in sync.
/// </summary>
public class SwitchWeaponCommand : Command, ICommand
{
    private SwitchWeaponCommandDef Params;

    public SwitchWeaponCommand(SwitchWeaponCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && Params.TargetWeaponSlot >= 1 && Params.TargetWeaponSlot <= 3)
        {
            byte previous = c.WeaponIndex.Index;
            byte next = (byte)(Params.TargetWeaponSlot - 1);
            if (previous != next)
            {
                c.SetWeaponIndex(new AeroMessages.GSS.Character.WeaponIndexData { Index = next, Unk1 = c.WeaponIndex.Unk1, Unk2 = 0, Time = context.Shard.CurrentTime });
                context.Shard.EntityMan?.FlushChanges(c);
            }

            if (Params.RestoreOnRollback != 0)
            {
                context.Actives[this] = new SwitchWeaponActiveContext { Previous = previous };
            }
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (activeCommandContext is SwitchWeaponActiveContext a && context.Self is global::GameServer.Entities.Character.CharacterEntity c && c.WeaponIndex.Index != a.Previous)
        {
            c.SetWeaponIndex(new AeroMessages.GSS.Character.WeaponIndexData { Index = a.Previous, Unk1 = c.WeaponIndex.Unk1, Unk2 = 0, Time = context.Shard.CurrentTime });
            context.Shard.EntityMan?.FlushChanges(c);
        }
    }

    private sealed class SwitchWeaponActiveContext : ICommandActiveContext
    {
        public byte Previous { get; set; }
    }
}
