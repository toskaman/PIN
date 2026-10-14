using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebHost.ClientApi.Characters.Models;

/// <summary>
/// QA 2026-10-06: characters.json is shared with the game server, which stores item durability as a plain number
/// (ItemsFileRecord.Durability). The web host model is {Current, Pool}; reading the number threw JsonException, the
/// repository then took the roster for empty and overwrote the file with the default character (every other
/// character lost). Storage only: reads a number or an object, writes the number the game server expects.
/// API responses keep the object form (this converter is not registered there).
/// </summary>
public sealed class DurabilityStorageConverter : JsonConverter<Durability>
{
    public override Durability? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.Number:
                return new Durability { Current = reader.TryGetUInt32(out var n) ? n : (uint)Math.Max(0, reader.GetDouble()), Pool = 0 };
            case JsonTokenType.StartObject:
                var result = new Durability();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var name = reader.GetString();
                    reader.Read();
                    if (string.Equals(name, "Current", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.Number)
                    {
                        result.Current = reader.GetUInt32();
                    }
                    else if (string.Equals(name, "Pool", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.Number)
                    {
                        result.Pool = reader.GetUInt32();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }

                return result;
            default:
                throw new JsonException($"Unexpected token {reader.TokenType} for Durability");
        }
    }

    public override void Write(Utf8JsonWriter writer, Durability value, JsonSerializerOptions options)
        => writer.WriteNumberValue(Math.Min(value.Current, (uint)ushort.MaxValue));
}
