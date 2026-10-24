using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class CustomPlayerCameraCommand : Command, ICommand
{
    private BaseCommandDef Params;

    public CustomPlayerCameraCommand(BaseCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        Logger.Debug("CustomPlayerCameraCommand: client-side camera, no server action (defId={0})", Params.Id);
        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
