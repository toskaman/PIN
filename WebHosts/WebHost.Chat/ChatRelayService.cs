#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace WebHost.Chat;

public class ChatRelayService
{
    private const int MaxHistoryPerChannel = 200;

    private static readonly string[] DefaultChannels =
    [
        "zone", "global", "team", "army", "officer", "squad", "whisper", "say", "yell", "admin"
    ];

    private readonly ConcurrentDictionary<string, ConcurrentQueue<RelayMessage>> _channelBuffers = new();

    public ChatRelayService()
    {
        foreach (var ch in DefaultChannels)
        {
            _channelBuffers[ch.ToLowerInvariant()] = new ConcurrentQueue<RelayMessage>();
        }
    }

    public IEnumerable<string> GetChannels() => _channelBuffers.Keys.OrderBy(k => k);

    public void PushMessage(RelayMessage msg)
    {
        var ch = msg.Channel.ToLowerInvariant();
        var queue = _channelBuffers.GetOrAdd(ch, _ => new ConcurrentQueue<RelayMessage>());

        queue.Enqueue(msg);
        while (queue.Count > MaxHistoryPerChannel)
        {
            queue.TryDequeue(out _);
        }
    }

    public IEnumerable<RelayMessage> GetMessages(string channel, long sinceTimestamp = 0, int limit = 50)
    {
        var ch = channel.ToLowerInvariant();
        if (!_channelBuffers.TryGetValue(ch, out var queue))
        {
            return [];
        }

        return queue
            .Where(m => m.Timestamp >= sinceTimestamp)
            .TakeLast(Math.Clamp(limit, 1, 100))
            .ToList();
    }

    public int GetMessageCount(string channel)
    {
        var ch = channel.ToLowerInvariant();
        return _channelBuffers.TryGetValue(ch, out var q) ? q.Count : 0;
    }
}

public class RelayMessage
{
    public string Channel { get; set; } = "zone";
    public ulong SenderId { get; set; }
    public string SenderName { get; set; } = "Server";
    public string Message { get; set; } = string.Empty;
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public ulong ArmyGuid { get; set; }
    public ulong SquadId { get; set; }
}
