using System;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.Systems.Aptitude;
using static AeroMessages.GSS.Character.Controller.PermissionFlagsData;

namespace GameServer.Systems.Admin.Commands;

// PIN RECONSTRUCTION AUDIT FIX (M-2): Extended to support arbitrary flag names and bitmask values.
// Usage:
//   /pflags              — toggle cheat_float (backwards-compatible default)
//   /pflags float        — toggle cheat_float + gravity modifier
//   /pflags <flagname>   — toggle any named CharacterPermissionFlags (e.g. spectate_input, self_revive)
//   /pflags 0x<hex>      — toggle flags by raw bitmask (ulong hex)
//   /pflags list         — list all known flag names and current values
[ServerCommand("Set/toggle Character PermissionFlags", "pflags [flag|hex|list]", "pflags", "pflag", "float")]
public class SetPermissionFlagsServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (context.SourcePlayer == null || context.SourcePlayer.CharacterEntity == null)
        {
            SourceFeedback("Cannot change permission flags without a valid player character", context);
            return;
        }

        var character = context.SourcePlayer.CharacterEntity;
        if (context.Target != null && context.Target is CharacterEntity commandTarget)
        {
            character = commandTarget;
        }

        var param = parameters.Length > 0 ? parameters[0].Trim() : string.Empty;

        // /pflags list — enumerate all flags
        if (param.Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new System.Text.StringBuilder("CharacterPermissionFlags:\n");
            foreach (CharacterPermissionFlags flag in Enum.GetValues<CharacterPermissionFlags>())
            {
                bool val = character.CurrentPermissions[flag];
                sb.AppendLine($"  {flag,-30} = {val}");
            }

            SourceFeedback(sb.ToString(), context);
            return;
        }

        // /pflags 0x<hex> — raw bitmask toggle
        if (param.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            ulong.TryParse(param[2..], System.Globalization.NumberStyles.HexNumber, null, out ulong rawMask))
        {
            foreach (CharacterPermissionFlags flag in Enum.GetValues<CharacterPermissionFlags>())
            {
                if (((ulong)flag & rawMask) != 0)
                {
                    bool newVal = !character.CurrentPermissions[flag];
                    character.SetPermissionFlag(flag, newVal);
                }
            }

            SourceFeedback($"Toggled flags matching mask 0x{rawMask:X}", context);
            return;
        }

        // /pflags <name> or empty = default cheat_float — named flag toggle
        var flagName = string.IsNullOrEmpty(param) ? "cheat_float" : param;

        if (!Enum.TryParse<CharacterPermissionFlags>(flagName, ignoreCase: true, out var parsedFlag))
        {
            // List close matches
            var known = Enum.GetNames<CharacterPermissionFlags>();
            var close = known.Where(n => n.Contains(flagName, StringComparison.OrdinalIgnoreCase)).Take(5);
            SourceFeedback($"Unknown flag '{flagName}'. Close matches: {string.Join(", ", close)}\nUse '/pflags list' to see all flags.", context);
            return;
        }

        bool newValue = !character.CurrentPermissions[parsedFlag];
        character.SetPermissionFlag(parsedFlag, newValue);
        SourceFeedback($"CharacterPermissionFlags.{parsedFlag} = {newValue}", context);

        // Keep the gravity modifier side-effect for cheat_float
        if (parsedFlag == CharacterPermissionFlags.cheat_float)
        {
            const uint customRef = 99999991;
            if (newValue)
            {
                character.AddStatModifier(customRef, new ActiveStatModifier { Stat = Enums.AptitudeStat.Gravity, Multi = 0.5f });
            }
            else
            {
                character.RemoveStatModifier(customRef, Enums.AptitudeStat.Gravity);
            }
        }
    }
}