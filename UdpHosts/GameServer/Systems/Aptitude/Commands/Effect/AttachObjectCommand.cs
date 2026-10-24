using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class AttachObjectCommand : Command, ICommand
{
    private BaseCommandDef Params;

    public AttachObjectCommand(BaseCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        Logger.Debug("AttachObjectCommand: client-side visual attachment, no server action (defId={0})", Params.Id);
        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
