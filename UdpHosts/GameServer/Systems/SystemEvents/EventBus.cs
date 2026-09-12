using System;
using System.Collections.Generic;

namespace GameServer.Systems.SystemEvents;

public sealed class EventBus : IEventBus
{
    private readonly object _handlersLock = new();
    private readonly object _queueLock = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = [];
    private readonly Queue<object> _eventQueue = new();

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
    {
        var type = typeof(TEvent);

        lock (_handlersLock)
        {
            if (!_handlers.TryGetValue(type, out var handlers))
            {
                handlers = [];
                _handlers[type] = handlers;
            }

            handlers.Add(handler);
        }

        return new Subscription(() =>
        {
            lock (_handlersLock)
            {
                if (_handlers.TryGetValue(type, out var handlers))
                {
                    handlers.Remove(handler);

                    if (handlers.Count == 0)
                    {
                        _handlers.Remove(type);
                    }
                }
            }
        });
    }

    public void Publish<TEvent>(TEvent evt)
    {
        Dispatch(evt);
    }

    public void Enqueue<TEvent>(TEvent evt)
    {
        lock (_queueLock)
        {
            _eventQueue.Enqueue(evt!);
        }
    }

    public void Flush()
    {
        List<object> batch;
        lock (_queueLock)
        {
            if (_eventQueue.Count == 0)
            {
                return;
            }

            batch = new List<object>(_eventQueue.Count);
            while (_eventQueue.Count > 0)
            {
                batch.Add(_eventQueue.Dequeue());
            }
        }

        foreach (var evt in batch)
        {
            DispatchDynamic(evt);
        }
    }

    private void Dispatch<TEvent>(TEvent evt)
    {
        var type = typeof(TEvent);
        Delegate[] snapshot;

        lock (_handlersLock)
        {
            if (!_handlers.TryGetValue(type, out var handlers))
            {
                return;
            }

            snapshot = handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            ((Action<TEvent>)handler)(evt);
        }
    }

    private void DispatchDynamic(object evt)
    {
        var type = evt.GetType();
        Delegate[] snapshot;

        lock (_handlersLock)
        {
            if (!_handlers.TryGetValue(type, out var handlers))
            {
                return;
            }

            snapshot = handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            handler.DynamicInvoke(evt);
        }
    }

    private sealed class Subscription : IDisposable
    {
        private readonly Action _unsubscribe;
        private bool _disposed;

        public Subscription(Action unsubscribe)
        {
            _unsubscribe = unsubscribe;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            _unsubscribe();
        }
    }
}