using System.Numerics;
using GameServer.Entities;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class SpawnLootCommand : Command, ICommand
{
    private SpawnLootCommandDef Params;

    public SpawnLootCommand(SpawnLootCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.LootTableId == 0 || context.Shard.Loot == null)
        {
            return;
        }

        var spawnPos = context.InitPosition;
        if (context.Targets.Count > 0 && context.Targets.Peek() is IEntity entity)
        {
            spawnPos = entity.Position;
        }

        var drops = context.Shard.Loot.RollLootTable(Params.LootTableId);
        if (drops.Count > 0)
        {
            context.Shard.Loot.DropLoot(spawnPos, drops);
        }
    }
}