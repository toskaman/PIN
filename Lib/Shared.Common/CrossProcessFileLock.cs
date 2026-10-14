using System;
using System.Threading;

namespace Shared.Common;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): serializes read-modify-write of <c>ServerData/characters.json</c> across processes.
/// The game server and the web hosts (client API, market, store) each rewrite the whole file; their in-process locks
/// did not see each other, so two writes landing together could drop one of them. A named OS mutex closes that gap.
/// A holder that does not answer within <see cref="Timeout"/> is logged by the caller and the write proceeds (never
/// deadlock the game loop); an abandoned mutex (crashed process) is taken over.
/// </summary>
public sealed class CrossProcessFileLock : IDisposable
{
    public const string CharactersFileLockName = "PIN_characters_json";

    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    private readonly Mutex? _mutex;
    private bool _owned;

    private CrossProcessFileLock(Mutex? mutex, bool owned)
    {
        _mutex = mutex;
        _owned = owned;
    }

    /// <summary>True when the lock was obtained (false after a timeout).</summary>
    public bool Acquired => _owned;

    public static CrossProcessFileLock Acquire(string name = CharactersFileLockName)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, "Local\\" + name);
            bool owned;
            try
            {
                owned = mutex.WaitOne(Timeout);
            }
            catch (AbandonedMutexException)
            {
                owned = true; // previous owner died mid-write; we own it now
            }

            return new CrossProcessFileLock(mutex, owned);
        }
        catch (Exception) when (mutex == null)
        {
            // Named mutexes unavailable on this platform: fall back to in-process locking only.
            return new CrossProcessFileLock(null, false);
        }
    }

    public void Dispose()
    {
        if (_mutex == null)
        {
            return;
        }

        if (_owned)
        {
            _owned = false;
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
    }
}
