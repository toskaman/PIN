using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Movement;

/// <summary>
/// AUDIT: implemented. Pulls NPC targets within Range towards the caster (Gravity Pull); players are moved by their own
/// client.
/// </summary>
public class RopePullCommand : Command, ICommand
{
    private RopePullCommandDef Params;

    public RopePullCommand(RopePullCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var self = context.Self;
        foreach (var t in context.Targets)
        {
            if (self == null || t is not global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: false } npc)
            {
                continue;
            }

            var d = self.Position - npc.Position;
            float dist = d.Length();
            if (dist > 2.5f && (Params.Range <= 0 || dist <= Params.Range))
            {
                npc.SetPosition(npc.Position + (d / dist * (dist - 2.5f)));
            }
        }

        result.SetPass();
    }
}
