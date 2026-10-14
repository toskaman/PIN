using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Spawn Bots", "bots <count>", "bots")]
public class SpawnBotsServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (context.SourcePlayer == null || context.SourcePlayer.CharacterEntity == null) return;
        
        int count = 10;
        if (parameters.Length > 0) int.TryParse(parameters[0], out count);
        
        var origin = context.SourcePlayer.CharacterEntity.Position;
        
        for (int i = 0; i < count; i++)
        {
            var botId = context.Shard.GetNextGuid(1);
            var bot = new CharacterEntity(context.Shard, botId)
            {
                Position = origin + new Vector3(i * 2.0f % 20, (i * 2.0f / 20) * 2, 0),
            };
            
            if (context.Shard is Shard shardServer && shardServer.Entities is System.Collections.Concurrent.ConcurrentDictionary<ulong, IEntity> concurrentDict)
            {
                concurrentDict.TryAdd(bot.EntityId, bot);
            }
            else
            {
                context.Shard.Entities[bot.EntityId] = bot;
            }
        }
        
        SourceFeedback($"Spawned {count} bots for simulation.", context);
    }
}
