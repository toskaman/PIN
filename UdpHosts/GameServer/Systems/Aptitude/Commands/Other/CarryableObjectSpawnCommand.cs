using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class CarryableObjectSpawnCommand : Command, ICommand
{
    private CarryableObjectSpawnCommandDef Params;

    public CarryableObjectSpawnCommand(CarryableObjectSpawnCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self;
        var position = target.Position;

        uint typeId = Params?.CarryableTypeId is > 0 ? (uint)Params.CarryableTypeId : 40u;
        var entity = context.Shard.EntityMan.SpawnCarryable(typeId, position);

        if (entity == null)
        {
            Logger.Warning("{Command} {CommandId}, Failed to spawn?", nameof(CarryableObjectSpawnCommand), Params?.Id);
            result.SetFail();
            return;
        }

        if (Params?.Lifetime is > 0)
        {
            context.Shard.EntityMan.SetRemainingLifetime(entity, (uint)Params.Lifetime);
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}