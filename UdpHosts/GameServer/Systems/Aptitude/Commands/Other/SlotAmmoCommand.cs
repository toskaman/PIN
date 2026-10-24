using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Swaps the ammo of weapon slot TargetWeaponSlot (1 holstered, 2 primary, 3 secondary) for
/// AmmoType (only if the current ammo is ReplaceAmmoType, when set) with a damage multiplier/addend; with
/// RestoreOnRollback the swap ends with the owning effect. WeaponSim fires the swapped ammo (impact abilities included).
/// </summary>
public class SlotAmmoCommand : Command, ICommand
{
    private SlotAmmoCommandDef Params;

    public SlotAmmoCommand(SlotAmmoCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && Params.AmmoType != 0)
        {
            byte slot = Params.TargetWeaponSlot >= 1 ? (byte)(Params.TargetWeaponSlot - 1) : c.WeaponIndex.Index;
            if (Params.ReplaceAmmoType != 0)
            {
                uint current = c.AmmoOverrides.TryGetValue(slot, out var cur) ? cur.AmmoId : (uint)(c.GetActiveWeaponDetails()?.Weapon?.AmmoId ?? 0);
                if (current != Params.ReplaceAmmoType)
                {
                    result.SetPass();
                    return;
                }
            }

            bool had = c.AmmoOverrides.TryGetValue(slot, out var previous);
            c.AmmoOverrides[slot] = (Params.AmmoType, Params.WeaponDamageMult, Params.WeaponDamageAdd);
            if (Params.RestoreOnRollback != 0)
            {
                context.Actives[this] = new SlotAmmoActive { Slot = slot, Had = had, Previous = previous };
            }
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (activeCommandContext is SlotAmmoActive a && context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            if (a.Had)
            {
                c.AmmoOverrides[a.Slot] = a.Previous;
            }
            else
            {
                c.AmmoOverrides.Remove(a.Slot);
            }
        }
    }

    private sealed class SlotAmmoActive : ICommandActiveContext
    {
        public byte Slot { get; set; }
        public bool Had { get; set; }
        public (uint AmmoId, float DamageMult, float DamageAdd) Previous { get; set; }
    }
}
