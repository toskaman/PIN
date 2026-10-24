using System;
using System.Collections.Generic;

namespace GameServer.Systems.Aptitude;

/// <summary>
/// AUDIT pass 9: delayed aptitude work runs on the shard's tick, not on a thread-pool timer. The deployable constructed /
/// powered-on abilities used System.Threading.Timer callbacks, so their chains ran concurrently with the game loop and
/// mutated shared effect and target lists; the test host crashed with "Collection was modified" in
/// AptitudeTargets.PrintTargets from such a callback (ExecuteDeployableAbility ← EntityManager.SpawnDeployable).
/// </summary>
public partial class AbilitySystem
{
    private readonly object _scheduledLock = new();
    private readonly List<(ulong Due, Action Action)> _scheduled = new();

    /// <summary>Queues an action to run on the first ability tick at or after <paramref name="dueTime"/> (shard ms).</summary>
    public void ScheduleOnTick(ulong dueTime, Action action)
    {
        if (action == null)
        {
            return;
        }

        lock (_scheduledLock)
        {
            _scheduled.Add((dueTime, action));
        }
    }

    /// <summary>Runs the queued actions that are due. Called from <see cref="Tick"/>; tests driving time by hand call it too.</summary>
    public int RunScheduled(ulong currentTime)
    {
        List<Action> due = null;
        lock (_scheduledLock)
        {
            for (int i = _scheduled.Count - 1; i >= 0; i--)
            {
                if (_scheduled[i].Due <= currentTime)
                {
                    (due ??= new List<Action>()).Add(_scheduled[i].Action);
                    _scheduled.RemoveAt(i);
                }
            }
        }

        if (due == null)
        {
            return 0;
        }

        due.Reverse(); // queue order
        foreach (var action in due)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Scheduled aptitude action failed");
            }
        }

        return due.Count;
    }
}
