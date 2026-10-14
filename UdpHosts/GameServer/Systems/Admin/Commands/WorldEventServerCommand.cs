using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using GameServer.Systems.Encounters;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
/// Spawns a dynamic world event next to the admin (2026-10-03, for the TestDrive release run): melding tornado,
/// crashed LGV, crashed thumper, Chosen drop pod or bandit ambush. Uses the same EncounterManager entry points as
/// the world-event director, so what is tested is what players get.
/// </summary>
[ServerCommand("Spawn or list dynamic world events", "worldevent tornado|lgv|thumper|droppod|bandits [distance] | worldevent list | worldevent end", "worldevent", "wevent")]
public class WorldEventServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        var character = player?.CharacterEntity;
        if (character == null)
        {
            SourceFeedback("Requires a player character", context);
            return;
        }

        var shard = context.Shard;
        var sub = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : "list";
        if (sub == "list")
        {
            var sb = new StringBuilder("World events:");
            foreach (var e in shard.Encounters.Values)
            {
                sb.Append($" {e.GetType().Name}#{e.EntityId}");
            }

            SourceFeedback(sb.ToString(), context);
            return;
        }

        if (sub == "end")
        {
            // Drop pods / bandit ambushes are DynamicAmbushEncounters (arc jobs excluded). OnFailure runs each
            // encounter's own cleanup (mobs, boss, wreck) before it removes itself; Remove alone left entities behind.
            var events = shard.Encounters.Values
                .Where(e => EncounterManager.IsWorldEvent(e) || (e is global::GameServer.Systems.Encounters.Encounters.DynamicAmbushEncounter amb && amb.Config.ArcId == 0))
                .ToList();
            foreach (var e in events)
            {
                e.OnFailure();
                shard.EncounterMan.Remove(e);
            }

            SourceFeedback($"Ended {events.Count} world event(s)", context);
            return;
        }

        var distance = 30f;
        if (parameters.Length > 1 && float.TryParse(parameters[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
        {
            distance = d;
        }

        var forward = character.AimDirection == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(new Vector3(character.AimDirection.X, character.AimDirection.Y, 0f));
        if (float.IsNaN(forward.X))
        {
            forward = Vector3.UnitY;
        }

        var position = character.Position + (forward * distance);
        var ground = shard.Physics?.GetGroundHeight(position);
        if (ground.HasValue)
        {
            position.Z = ground.Value + 0.5f;
        }

        var participants = new HashSet<INetworkPlayer> { player };
        IEncounter encounter = sub switch
        {
            "tornado" or "melding" => shard.EncounterMan.SpawnMeldingTornado(position, participants),
            "lgv" => shard.EncounterMan.SpawnCrashedLgv(position, participants),
            "thumper" => shard.EncounterMan.SpawnCrashedThumper(position, participants),
            "droppod" or "chosen" => shard.EncounterMan.SpawnChosenDropPod(position, participants),
            "bandits" or "ambush" => shard.EncounterMan.SpawnBanditAmbush(position, participants),
            _ => null,
        };

        SourceFeedback(encounter == null ? $"Unknown world event '{sub}'" : $"Spawned {encounter.GetType().Name}#{encounter.EntityId} at {position}", context);
    }
}
