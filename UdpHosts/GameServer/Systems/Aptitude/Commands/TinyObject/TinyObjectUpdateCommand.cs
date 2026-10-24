using System.Linq;
using GameServer.Entities.TinyObject;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.TinyObject;

public class TinyObjectUpdateCommand : Command, ICommand
{
    private TinyObjectUpdateCommandDef Params;

    public TinyObjectUpdateCommand(TinyObjectUpdateCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var targets = context.Targets.OfType<TinyObjectEntity>().ToList();
        if (targets.Count == 0)
        {
            if (context.Self is TinyObjectEntity selfTiny)
            {
                targets.Add(selfTiny);
            }
            else if (context.Initiator is TinyObjectEntity initTiny)
            {
                targets.Add(initTiny);
            }
        }

        foreach (var tiny in targets)
        {
            tiny.UpdateData();
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}