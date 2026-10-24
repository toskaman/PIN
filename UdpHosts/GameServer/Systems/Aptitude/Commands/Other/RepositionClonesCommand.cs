using System;
using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// Runs after the NPCSpawn commands of a clone ability (frame 745 ability 40979: three NPCSpawn then RepositionClones)
/// whose spawned clones are the current targets. The command has no parameters and the server logic is not in the
/// client: the clones are spread evenly on a 3 m ring around the spawn position so that they do not stack
/// (APPROXIMATION_REGISTER: RepositionClones).
/// </summary>
public class RepositionClonesCommand : Command, ICommand
{
    public const float RingRadius = 3f;
    private RepositionClonesCommandDef Params;

    public RepositionClonesCommand(RepositionClonesCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var clones = context.Targets.OfType<CharacterEntity>().Where(c => !c.IsPlayerControlled).ToList();
        if (clones.Count > 0)
        {
            var center = context.InitPosition != Vector3.Zero || context.Self == null ? context.InitPosition : context.Self.Position;
            for (int i = 0; i < clones.Count; i++)
            {
                double angle = 2 * Math.PI * i / clones.Count;
                clones[i].SetPosition(center + new Vector3((float)(Math.Cos(angle) * RingRadius), (float)(Math.Sin(angle) * RingRadius), 0));
            }
        }

        result.SetPass();
    }
}
