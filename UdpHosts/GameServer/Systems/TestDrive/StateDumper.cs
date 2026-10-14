#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using GameServer.Entities;

namespace GameServer.Systems.TestDrive;

/// <summary>
/// Converts arbitrary live server objects to JSON for inspection, safely: bounded depth and collection size,
/// reference-cycle detection, getters that throw are reported instead of propagating, and infrastructure objects
/// (shards, loggers, sockets, delegates...) are summarised instead of walked.
/// </summary>
internal static class StateDumper
{
    private static readonly Dictionary<Type, MemberInfo[]> MemberCache = new();
    private static readonly object CacheLock = new();

    public static JsonNode? Dump(object? value, int depth = 3, int maxItems = 200)
        => DumpInternal(value, depth, maxItems, new HashSet<object>(ReferenceEqualityComparer.Instance), topLevel: true);

    /// <summary>Resolves a dotted path ("CharacterEntity.EnergyParams") from a root object, then dumps it.</summary>
    public static JsonNode? DumpPath(object root, string? path, int depth, int maxItems, out string? error)
    {
        error = null;
        object? current = root;
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (current == null)
                {
                    error = $"null before '{segment}'";
                    return null;
                }

                if (current is IDictionary dict)
                {
                    object? found = null;
                    var matched = false;
                    foreach (DictionaryEntry de in dict)
                    {
                        if (string.Equals(de.Key?.ToString(), segment, StringComparison.OrdinalIgnoreCase))
                        {
                            found = de.Value;
                            matched = true;
                            break;
                        }
                    }

                    if (!matched)
                    {
                        error = $"key '{segment}' not found";
                        return null;
                    }

                    current = found;
                    continue;
                }

                var type = current.GetType();
                var prop = type.GetProperty(segment, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop != null && prop.GetIndexParameters().Length == 0)
                {
                    try
                    {
                        current = prop.GetValue(current);
                    }
                    catch (Exception ex)
                    {
                        error = $"'{segment}' threw {ex.GetBaseException().GetType().Name}: {ex.GetBaseException().Message}";
                        return null;
                    }

                    continue;
                }

                var field = type.GetField(segment, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (field != null)
                {
                    current = field.GetValue(current);
                    continue;
                }

                error = $"member '{segment}' not found on {type.Name}";
                return null;
            }
        }

        return Dump(current, depth, maxItems);
    }

    private static JsonNode? DumpInternal(object? value, int depth, int maxItems, HashSet<object> path, bool topLevel)
    {
        switch (value)
        {
            case null:
                return null;
            case string s:
                return JsonValue.Create(s.Length > 4096 ? s[..4096] + "…" : s);
            case bool b:
                return JsonValue.Create(b);
            case char c:
                return JsonValue.Create(c.ToString());
            case byte by:
                return JsonValue.Create(by);
            case sbyte sb:
                return JsonValue.Create(sb);
            case short sh:
                return JsonValue.Create(sh);
            case ushort us:
                return JsonValue.Create(us);
            case int i:
                return JsonValue.Create(i);
            case uint ui:
                return JsonValue.Create(ui);
            case long l:
                return JsonValue.Create(l);
            case ulong ul:
                return JsonValue.Create(ul);
            case decimal m:
                return JsonValue.Create(m);
            case float f:
                return Number(f);
            case double d:
                return Number(d);
            case Enum e:
                return JsonValue.Create(e.ToString());
            case Vector2 v2:
                return new JsonObject { ["x"] = Number(v2.X), ["y"] = Number(v2.Y) };
            case Vector3 v3:
                return new JsonObject { ["x"] = Number(v3.X), ["y"] = Number(v3.Y), ["z"] = Number(v3.Z) };
            case Vector4 v4:
                return new JsonObject { ["x"] = Number(v4.X), ["y"] = Number(v4.Y), ["z"] = Number(v4.Z), ["w"] = Number(v4.W) };
            case Quaternion q:
                return new JsonObject { ["x"] = Number(q.X), ["y"] = Number(q.Y), ["z"] = Number(q.Z), ["w"] = Number(q.W) };
            case DateTime dt:
                return JsonValue.Create(dt.ToString("O"));
            case DateTimeOffset dto:
                return JsonValue.Create(dto.ToString("O"));
            case TimeSpan ts:
                return JsonValue.Create(ts.TotalMilliseconds);
            case Guid g:
                return JsonValue.Create(g.ToString());
            case byte[] bytes:
                return bytes.Length <= 64 ? JsonValue.Create(Convert.ToHexString(bytes)) : JsonValue.Create($"bytes[{bytes.Length}]");
            case Type t:
                return JsonValue.Create(t.FullName);
            case Delegate:
            case MemberInfo:
            case System.Threading.Timer:
            case System.Threading.Tasks.Task:
            case System.Threading.CancellationToken:
            case System.IO.Stream:
            case System.Net.Sockets.Socket:
            case Serilog.ILogger:
            case IShard:
            case INetworkClient when !topLevel:
                return JsonValue.Create($"<{value.GetType().Name}>");
            case IEntity entity when !topLevel:
                return EntityRef(entity);
        }

        var type = value.GetType();
        if (type.IsPointer || type == typeof(IntPtr) || type == typeof(UIntPtr))
        {
            return JsonValue.Create("<ptr>");
        }

        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Memory<>) || type.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>)))
        {
            return JsonValue.Create($"<{type.Name}>");
        }

        if (depth <= 0)
        {
            return JsonValue.Create(SafeToString(value));
        }

        if (!type.IsValueType && !path.Add(value))
        {
            return JsonValue.Create("<cycle>");
        }

        try
        {
            if (value is IDictionary dictionary)
            {
                var o = new JsonObject();
                var n = 0;
                foreach (DictionaryEntry de in dictionary)
                {
                    if (n++ >= maxItems)
                    {
                        o["…"] = $"{dictionary.Count - maxItems} more";
                        break;
                    }

                    var key = de.Key is IEntity ek ? ek.EntityId.ToString() : SafeToString(de.Key);
                    o[UniqueKey(o, key)] = DumpInternal(de.Value, depth - 1, maxItems, path, false);
                }

                return o;
            }

            if (value is IEnumerable enumerable)
            {
                var a = new JsonArray();
                var n = 0;
                foreach (var item in enumerable)
                {
                    if (n++ >= maxItems)
                    {
                        a.Add(JsonValue.Create("…"));
                        break;
                    }

                    a.Add(DumpInternal(item, depth - 1, maxItems, path, false));
                }

                return a;
            }

            var obj = new JsonObject();
            if (value is IEntity self)
            {
                obj["$entity"] = EntityRef(self);
            }

            foreach (var member in GetMembers(type))
            {
                object? memberValue;
                try
                {
                    memberValue = member switch
                    {
                        PropertyInfo p => p.GetValue(value),
                        FieldInfo f => f.GetValue(value),
                        _ => null,
                    };
                }
                catch (Exception ex)
                {
                    obj[member.Name] = $"<threw {ex.GetBaseException().GetType().Name}>";
                    continue;
                }

                obj[UniqueKey(obj, member.Name)] = DumpInternal(memberValue, depth - 1, maxItems, path, false);
            }

            return obj;
        }
        finally
        {
            if (!type.IsValueType)
            {
                path.Remove(value);
            }
        }
    }

    public static JsonObject EntityRef(IEntity entity)
    {
        var o = new JsonObject
        {
            ["entity_id"] = entity.EntityId.ToString(),
            ["type"] = entity.GetType().Name,
        };
        try
        {
            if (entity is Entities.Character.CharacterEntity ce)
            {
                o["name"] = ce.StaticInfo.DisplayName;
                o["player"] = ce.IsPlayerControlled;
                o["alive"] = ce.Alive;
            }

            o["pos"] = DumpInternal(entity.Position, 1, 4, new HashSet<object>(ReferenceEqualityComparer.Instance), false);
        }
        catch
        {
            // Summary only: never let a getter break the dump.
        }

        return o;
    }

    public static JsonNode Number(double d)
        => double.IsFinite(d) ? JsonValue.Create(Math.Round(d, 5)) : JsonValue.Create(d.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static string UniqueKey(JsonObject o, string key)
    {
        if (!o.ContainsKey(key))
        {
            return key;
        }

        var i = 2;
        while (o.ContainsKey($"{key}#{i}"))
        {
            i++;
        }

        return $"{key}#{i}";
    }

    private static string SafeToString(object? value)
    {
        try
        {
            return value?.ToString() ?? "null";
        }
        catch
        {
            return $"<{value?.GetType().Name}>";
        }
    }

    private static MemberInfo[] GetMembers(Type type)
    {
        lock (CacheLock)
        {
            if (MemberCache.TryGetValue(type, out var cached))
            {
                return cached;
            }

            var list = new List<MemberInfo>();
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.CanRead && p.GetIndexParameters().Length == 0 && p.GetMethod?.IsPublic == true && !p.PropertyType.IsByRefLike && p.GetCustomAttribute<CompilerGeneratedAttribute>() == null)
                {
                    list.Add(p);
                }
            }

            foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!f.FieldType.IsByRefLike)
                {
                    list.Add(f);
                }
            }

            var arr = list.ToArray();
            MemberCache[type] = arr;
            return arr;
        }
    }
}
