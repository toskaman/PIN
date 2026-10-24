using System;
using System.Threading;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities;
using GameServer.Entities.Character;
using Serilog;

namespace GameServer.Systems.Aptitude.Commands.Interaction;

public class BeginInteractionCommand : ICommand
{
    protected readonly ILogger Logger = Log.ForContext<BeginInteractionCommand>();

    public BeginInteractionCommand(uint id)
    {
        Id = id;
    }

    public uint Id { get; set; }

    public void Execute(Context context, ref CommandResult result)
    {
        if (context.Targets.Count == 0 || context.Self is not CharacterEntity character)
        {
            Logger.Debug("{Command} {CommandId} Called with no targets or non-character self. Target Count: {TargetCount}, Self {Self}", nameof(BeginInteractionCommand), Id, context.Targets.Count, context.Self);
            result.SetFail(StatusCode.PINError);
            return;
        }

        var source = (CharacterEntity)context.Self;
        var target = context.Targets.Peek();
        source.SetInteractionTarget((IEntity)target);
        source.InteractionStartTime = context.Shard.CurrentTime;

        // Replicate InteractionProgressed so client HUD triggers ON_INTERACT_PROGRESS
        // This starts the channel progress bar animation and plays Play_SFX_UI_E_Initiate
        if (source is { IsPlayerControlled: true, Player: not null })
        {
            var progressMsg = new InteractionProgressed { Time = context.Shard.CurrentTime };
            source.Player.NetChannels[ChannelType.ReliableGss].SendMessage(progressMsg, source.EntityId);
        }

        // Set character interaction stance / typing animation (Emote 1111 = typing)
        source.SetEmote(new EmoteData { Id = 1111, Time = context.Shard.CurrentTime });

        var baseTarget = target as BaseEntity;
        var interaction = baseTarget?.Interaction;

        var abilityId = interaction?.StartedAbilityId ?? 0;
        if (abilityId != 0 && context.Shard.Abilities != null)
        {
            context.Shard.Abilities.HandleActivateAbility(
                context.Shard,
                target,
                abilityId,
                context.Shard.CurrentTime,
                new AptitudeTargets(source),
                context.ExecutionId);
        }

        var durationMs = interaction?.DurationMs ?? 0;
        if (durationMs > 0)
        {
            source.CancelInteractionTimer();
            var currentTarget = (IEntity)target;
            var timer = new System.Threading.Timer(_ =>
            {
                try
                {
                    if (source.InteractionTarget == currentTarget && baseTarget != null)
                    {
                        EndInteractionCommand.CompleteInteraction(context.Shard, source, baseTarget, 100, context.ExecutionId);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Error completing timed interaction");
                }
            });
            source.InteractionTimer = timer;
            timer.Change((int)durationMs, Timeout.Infinite);
        }
        else
        {
            // Instant interaction (DurationMs == 0, e.g. Job Board, Battleframe Station, Terminals)
            if (baseTarget != null)
            {
                EndInteractionCommand.CompleteInteraction(context.Shard, source, baseTarget, 100, context.ExecutionId);
            }
        }

        result.SetPass();
        return;
    }
}