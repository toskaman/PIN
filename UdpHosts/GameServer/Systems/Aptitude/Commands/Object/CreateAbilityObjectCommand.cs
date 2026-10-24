using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Object;

public class CreateAbilityObjectCommand : Command, ICommand
{
    private CreateAbilityObjectCommandDef Params;

    public CreateAbilityObjectCommand(CreateAbilityObjectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var owner = context.Initiator as global::GameServer.Entities.Character.CharacterEntity;
        var eid = context.Shard.GetNextGuid();
        var abilityObject = new global::GameServer.Entities.AbilityObject.AbilityObjectEntity(context.Shard, eid, owner)
        {
            Position = context.InitPosition,
            Orientation = System.Numerics.Quaternion.Identity
        };

        context.Shard.EntityMan.Add(eid, abilityObject);
        Logger.Debug("CreateAbilityObjectCommand: spawned AbilityObjectEntity (defId={0}, eid={1})", Params?.Id ?? 0, eid);

        result.SetPass();
    }
}