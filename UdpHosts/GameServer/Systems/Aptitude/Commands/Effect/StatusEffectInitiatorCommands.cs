using GameServer.StaticDB.Records;

namespace GameServer.Systems.Aptitude.Commands.Effect;

/// <summary>Minimal def for commands that have no table in the client SDB nor in the published aptgss dump.</summary>
public sealed record GenericCommandDef(uint Id) : ICommandDef
{
    public uint Id { get; set; } = Id;
}

/// <summary>
/// AUDIT: documented pass. Adds the initiator to a status effect's initiator list (StatusEffectMoreData.Entities, used
/// for multi-source effects). Only used by one unnamed PvP Firecat ability (41383); no table exists for its parameters.
/// </summary>
public class AddInitiatorToStatusEffectCommand : Command, ICommand
{
    public AddInitiatorToStatusEffectCommand(uint id)
        : base(new GenericCommandDef(id))
    {
    }

    public override void Execute(Context context, ref CommandResult result) => result.SetPass();
}

/// <summary>AUDIT: documented pass, counterpart of <see cref="AddInitiatorToStatusEffectCommand"/>.</summary>
public class RemoveInitiatorFromStatusEffectCommand : Command, ICommand
{
    public RemoveInitiatorFromStatusEffectCommand(uint id)
        : base(new GenericCommandDef(id))
    {
    }

    public override void Execute(Context context, ref CommandResult result) => result.SetPass();
}
