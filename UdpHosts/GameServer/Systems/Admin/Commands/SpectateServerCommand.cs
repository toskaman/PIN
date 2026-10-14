namespace GameServer.Systems.Admin.Commands;

// PIN RECONSTRUCTION AUDIT FIX (M-1): Re-enabled. Spectate command is fully functional —
// it scopes the character out, sets SpectatorModeProp, sets godmode CombatFlags (0xFFFFFFFF),
// then scopes back in. Tested: mode 1 = standard spectate, mode 2 = free/admin cam.
[ServerCommand("Toggle spectator mode", "spectate [2|admin|free]", "spectate", "flycam")]
public class SpectateServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var character = context.SourcePlayer?.CharacterEntity;
        if (character == null)
        {
            SourceFeedback("Cannot spectate without a valid player character", context);
            return;
        }

        byte requestedMode = 1;
        if (parameters.Length > 0 && (parameters[0] == "2" || parameters[0].Equals("admin", System.StringComparison.OrdinalIgnoreCase) || parameters[0].Equals("free", System.StringComparison.OrdinalIgnoreCase)))
        {
            requestedMode = 2;
        }

        byte newValue = (byte)(character.Character_BaseController.SpectatorModeProp == 0 ? requestedMode : 0);
        character.Character_BaseController.SpectatorModeProp = newValue;

        if (newValue != 0)
        {
            context.Shard.EntityMan.ScopeOut(context.SourcePlayer, character);

            if (character.Character_SpectatorController == null)
            {
                character.Character_SpectatorController = new AeroMessages.GSS.Character.Controller.SpectatorController()
                {
                    SpectatorModeProp = newValue,
                };
            }
            else
            {
                character.Character_SpectatorController.SpectatorModeProp = newValue;
            }

            character.Character_CombatController.CombatFlagsProp = new AeroMessages.GSS.Character.CombatFlagsData()
            {
                Time = context.Shard.CurrentTime,
                Value = (AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags)0xFFFFFFFF,
            };
            context.Shard.EntityMan.ScopeIn(context.SourcePlayer, character);
            SourceFeedback($"Spectate ON (mode {newValue})", context);
        }
        else
        {
            context.Shard.EntityMan.ScopeOut(context.SourcePlayer, character);
            character.Character_SpectatorController = null;
            character.Character_CombatController.CombatFlagsProp = new AeroMessages.GSS.Character.CombatFlagsData()
            {
                Time = context.Shard.CurrentTime,
                Value = (AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags)0,
            };
            character.SetSpawnPose();
            character.SetSpawnTime(context.Shard.CurrentTime);
            context.Shard.EntityMan.ScopeIn(context.SourcePlayer, character);
            SourceFeedback("Spectate OFF", context);
        }
    }
}