using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.World;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class SinLinkRevealCommand : Command, ICommand
{
    private SinLinkRevealCommandDef Params;

    public SinLinkRevealCommand(SinLinkRevealCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // PIN RECONSTRUCTION FIX (BUG-0076): map unlocks now come from MapUnlocks, which grants the
        // bits for the zone the SIN link is actually in (this previously always revealed New Eden's
        // region regardless of zone, and revealed nothing at all in Sertao or Devil's Tusk).
        var zoneId = context.Shard?.ZoneId ?? 448;

        foreach (var target in context.Targets)
        {
            if (target is CharacterEntity character)
            {
                MapUnlocks.Grant(context.Shard, character, zoneId);
            }
        }

        if (context.Self is CharacterEntity selfChar)
        {
            MapUnlocks.Grant(context.Shard, selfChar, zoneId);
        }

        if (context.Initiator is CharacterEntity initChar)
        {
            MapUnlocks.Grant(context.Shard, initChar, zoneId);
        }

        result.SetPass();
        return;
    }
}