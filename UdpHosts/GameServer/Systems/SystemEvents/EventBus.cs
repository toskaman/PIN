using System;
using System.Collections.Generic;

namespace GameServer.Systems.SystemEvents;

public sealed class EventBus : IEventBus
{
    private readonly object _handlersLock = new();
    private readonly object _queueLock = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = [];
    private readonly Dictionary<Type, List<Action<object>>> _dynamicHandlers = [];
    private readonly Queue<object> _eventQueue = new();
    private readonly List<object> _flushBuffer = [];
    private volatile Dictionary<Type, Delegate[]> _typedHandlersSnapshot = [];
    private volatile Dictionary<Type, Action<object>[]> _dynamicHandlersSnapshot = [];

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
    {
        var type = typeof(TEvent);
        Action<object> dynamicWrapper = obj => handler((TEvent)obj);

        lock (_handlersLock)
        {
            if (!_handlers.TryGetValue(type, out var handlers))
            {
                handlers = [];
                _handlers[type] = handlers;
            }

            if (!_dynamicHandlers.TryGetValue(type, out var dynHandlers))
            {
                dynHandlers = [];
                _dynamicHandlers[type] = dynHandlers;
            }

            handlers.Add(handler);
            dynHandlers.Add(dynamicWrapper);

            RebuildSnapshots();
        }

        return new Subscription(() =>
        {
            lock (_handlersLock)
            {
                if (_handlers.TryGetValue(type, out var handlers))
                {
                    handlers.Remove(handler);

                    if (_dynamicHandlers.TryGetValue(type, out var dynHandlers))
                    {
                        dynHandlers.Remove(dynamicWrapper);
                    }

                    if (handlers.Count == 0)
                    {
                        _handlers.Remove(type);
                        _dynamicHandlers.Remove(type);
                    }

                    RebuildSnapshots();
                }
            }
        });
    }

    public void Publish<TEvent>(TEvent evt)
    {
        if (_typedHandlersSnapshot.TryGetValue(typeof(TEvent), out var handlers))
        {
            for (int i = 0; i < handlers.Length; i++)
            {
                ((Action<TEvent>)handlers[i])(evt);
            }
        }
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
        lock (_queueLock)
        {
            if (_eventQueue.Count == 0)
            {
                return;
            }

            _flushBuffer.Clear();
            while (_eventQueue.Count > 0)
            {
                _flushBuffer.Add(_eventQueue.Dequeue());
            }
        }

        var dynSnapshots = _dynamicHandlersSnapshot;
        for (int i = 0; i < _flushBuffer.Count; i++)
        {
            var evt = _flushBuffer[i];
            if (dynSnapshots.TryGetValue(evt.GetType(), out var handlers))
            {
                for (int j = 0; j < handlers.Length; j++)
                {
                    handlers[j](evt);
                }
            }
        }

        _flushBuffer.Clear();
    }

    private void RebuildSnapshots()
    {
        var typedNew = new Dictionary<Type, Delegate[]>(_handlers.Count);
        foreach (var (k, v) in _handlers)
        {
            typedNew[k] = v.ToArray();
        }

        var dynNew = new Dictionary<Type, Action<object>[]>(_dynamicHandlers.Count);
        foreach (var (k, v) in _dynamicHandlers)
        {
            dynNew[k] = v.ToArray();
        }

        _typedHandlersSnapshot = typedNew;
        _dynamicHandlersSnapshot = dynNew;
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