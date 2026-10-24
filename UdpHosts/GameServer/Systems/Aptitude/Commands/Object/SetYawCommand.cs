using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Object;

public class SetYawCommand : Command, ICommand
{
    private SetYawCommandDef Params;

    public SetYawCommand(SetYawCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        foreach (var target in context.Targets)
        {
            if (target is global::GameServer.Entities.AbilityObject.AbilityObjectEntity obj)
            {
                // Only take yaw from init orientation
                var yaw = System.MathF.Atan2(2.0f * (context.InitOrientation.Y * context.InitOrientation.W + context.InitOrientation.X * context.InitOrientation.Z),
                                             1.0f - 2.0f * (context.InitOrientation.X * context.InitOrientation.X + context.InitOrientation.Y * context.InitOrientation.Y));
                
                obj.Orientation = System.Numerics.Quaternion.CreateFromYawPitchRoll(yaw, 0, 0);
                context.Shard.EntityMan?.FlushChanges(obj);
            }
        }
        result.SetPass();
    }
}