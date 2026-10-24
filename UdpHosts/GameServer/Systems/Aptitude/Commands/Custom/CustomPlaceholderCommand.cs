using System.Collections.Concurrent;
using Serilog;

namespace GameServer.Systems.Aptitude.Commands.Custom;

/// <summary>
/// Stand-in for aptitude command types the server does not implement. It passes (so the rest of the chain runs).
/// AUDIT: each command type is logged once, and executions are counted so audits/tests can see which unimplemented
/// commands real content actually reaches.
/// </summary>
public class CustomPlaceholderCommand : ICommand
{
    public static readonly ConcurrentDictionary<string, long> ExecutionCounts = new();
    private static readonly ConcurrentDictionary<string, bool> _logged = new();

    public string Label;

    public CustomPlaceholderCommand(string label, uint id)
    {
        Label = label;
        Id = id;
    }

    public uint Id { get; set; }

    public void Execute(Context context, ref CommandResult result)
    {
        ExecutionCounts.AddOrUpdate(Label, 1, (_, v) => v + 1);
        if (_logged.TryAdd(Label, true))
        {
            Log.ForContext<CustomPlaceholderCommand>().Information("Unimplemented aptitude command {CommandType} reached (first seen: command {CommandId}, ability {AbilityId}); it is skipped", Label, Id, context.AbilityId);
        }
    }

    public override string ToString()
    {
        return $"PLACEHOLDER ({Label}, ID {Id})";
    }
}
