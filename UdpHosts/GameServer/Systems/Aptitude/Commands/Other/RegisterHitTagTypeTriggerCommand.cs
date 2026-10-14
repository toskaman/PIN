using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class RegisterHitTagTypeTriggerCommand : Command, ICommand
{
    private RegisterHitTagTypeTriggerCommandDef Params;

    public RegisterHitTagTypeTriggerCommand(RegisterHitTagTypeTriggerCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // PIN RECONSTRUCTION AUDIT FIX (M-7): Log the registration attempt with enough context
        // to eventually wire to the hit-tag event system.
        // In Firefall, this command registered a conditional callback on the ability chain:
        // when the character lands a hit with a specific HitTagType (headshot, backstab, critical),
        // a sub-chain is executed. The full trigger system requires per-character event subscriptions
        // on CombatSim, coordinated with the aptitude chain execution context.
        // For now we register intent and pass so that chain execution continues uninterrupted.
        var character = context.Self as CharacterEntity
            ?? context.Initiator as CharacterEntity;

        Logger.Debug(
            "{Command} {CommandId} registered hit-tag trigger (player={Player}, abilityId={AbilityId}). Full per-hit trigger dispatch not yet implemented.",
            nameof(RegisterHitTagTypeTriggerCommand),
            Params?.Id ?? 0,
            character?.ToString() ?? "unknown",
            context.AbilityId);

        result.SetPass();
    }
}