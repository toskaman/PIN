#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace GameServer.Systems.TestDrive;

/// <summary>
/// Protocol tap for the TestDrive timeline: every Matrix/GSS message the server sends to a client and every client
/// command it receives, by semantic name. Called from <see cref="Channel"/> and the GSS dispatcher; when TestDrive is
/// off the only cost is one volatile read.
/// </summary>
internal static class TestDriveWire
{
    /// <summary>High-rate traffic hidden unless asked for explicitly (still counted).</summary>
    public static readonly string[] DefaultExclude =
    [
        "Movement", "TimeSync", "Ack", "Pose", "ObserverView.Keyframe", "Heartbeat", "Ping",
    ];

    private static volatile bool _enabled;
    private static volatile int _detail = 1;
    private static volatile string[] _exclude = DefaultExclude;
    private static volatile string[] _include = [];

    private static long _dropped;

    public static bool Enabled => _enabled && TestDriveHub.Instance != null;

    /// <summary>0 = names only, 1 = message fields for messages (default), 2 = fields for view/controller deltas too.</summary>
    public static int Detail => _detail;

    public static long Dropped => System.Threading.Interlocked.Read(ref _dropped);

    public static void Configure(bool enabled, int? detail = null, string[]? exclude = null, string[]? include = null)
    {
        _enabled = enabled;
        if (detail.HasValue)
        {
            _detail = Math.Clamp(detail.Value, 0, 2);
        }

        if (exclude != null)
        {
            _exclude = exclude;
        }

        if (include != null)
        {
            _include = include;
        }
    }

    public static JsonObject Describe() => new()
    {
        ["enabled"] = _enabled,
        ["detail"] = _detail,
        ["exclude"] = new JsonArray(Array.ConvertAll(_exclude, s => (JsonNode)JsonValue.Create(s)!)),
        ["include"] = new JsonArray(Array.ConvertAll(_include, s => (JsonNode)JsonValue.Create(s)!)),
        ["dropped_by_filter"] = Dropped,
    };

    private static bool Pass(string name)
    {
        var include = _include;
        if (include.Length > 0)
        {
            foreach (var i in include)
            {
                if (name.Contains(i, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            System.Threading.Interlocked.Increment(ref _dropped);
            return false;
        }

        foreach (var e in _exclude)
        {
            if (name.Contains(e, StringComparison.OrdinalIgnoreCase))
            {
                System.Threading.Interlocked.Increment(ref _dropped);
                return false;
            }
        }

        return true;
    }

    private static ulong CharacterOf(INetworkClient? client) => client is IPlayer p ? p.CharacterId : 0;

    /// <summary>Server to client "normal" message (events, results, chat, console...).</summary>
    public static void OutboundMessage(INetworkClient? client, ChannelType channel, object message, ulong entityId)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            var name = message.GetType().Name;
            if (!Pass(name))
            {
                return;
            }

            var data = new JsonObject
            {
                ["ch"] = channel.ToString(),
                ["type"] = message.GetType().FullName,
                ["entity"] = entityId == 0 ? null : entityId.ToString(),
                ["socket"] = client?.SocketId,
            };
            if (_detail >= 1)
            {
                data["fields"] = StateDumper.Dump(message, 3, 64);
            }

            TestDriveHub.Instance?.Timeline.Append("wire", "s2c:" + name, CharacterOf(client), data);
        }
        catch
        {
            // Never let instrumentation break the send path.
        }
    }

    /// <summary>Server to client view/controller traffic (keyframe, changes, scope out/remove).</summary>
    public static void OutboundView(INetworkClient? client, ChannelType channel, string kind, object? view, string typeName, ulong entityId)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            var label = typeName + "." + kind;
            if (!Pass(label))
            {
                return;
            }

            var data = new JsonObject
            {
                ["ch"] = channel.ToString(),
                ["view"] = typeName,
                ["op"] = kind,
                ["entity"] = entityId.ToString(),
                ["socket"] = client?.SocketId,
            };
            if (_detail >= 2 && view != null)
            {
                data["fields"] = StateDumper.Dump(view, 2, 64);
            }

            TestDriveHub.Instance?.Timeline.Append("wire", "s2c:" + label, CharacterOf(client), data);
        }
        catch
        {
        }
    }

    /// <summary>Client to server GSS command, after routing to its controller handler.</summary>
    public static void Inbound(INetworkClient? client, string typecodeName, string messageName, ulong entityId, byte messageId, int length, bool handled)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            var label = typecodeName + "." + messageName;
            if (!Pass(label))
            {
                return;
            }

            TestDriveHub.Instance?.Timeline.Append("wire", "c2s:" + label, CharacterOf(client), new JsonObject
            {
                ["typecode"] = typecodeName,
                ["msg"] = messageName,
                ["msg_id"] = messageId,
                ["entity"] = entityId.ToString(),
                ["len"] = length,
                ["handled"] = handled,
                ["socket"] = client?.SocketId,
            });
        }
        catch
        {
        }
    }

    /// <summary>Client to server Matrix message.</summary>
    public static void InboundMatrix(INetworkClient? client, string name, byte wireId, int length)
    {
        if (!Enabled || !Pass(name))
        {
            return;
        }

        try
        {
            TestDriveHub.Instance?.Timeline.Append("wire", "c2s:Matrix." + name, CharacterOf(client), new JsonObject
            {
                ["wire_id"] = wireId,
                ["len"] = length,
                ["socket"] = client?.SocketId,
            });
        }
        catch
        {
        }
    }
}
