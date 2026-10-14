using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using WebHost.ClientApi.Characters.Models;

namespace WebHost.ClientApi.Characters;

// Storage migration only: absent legacy colors use the existing visual defaults.
internal sealed class CharacterColorValueConverter : JsonConverter<ColorValue>
{
    public override ColorValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("A palette color must be an object.");
        }

        long color = 0;
        foreach (var property in root.EnumerateObject())
        {
            if (!string.Equals(property.Name, nameof(ColorValue.Color),
                options.PropertyNameCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                continue;
            if (property.Value.ValueKind == JsonValueKind.Null)
                return null;
            color = property.Value.GetInt64();
        }
        return new ColorValue { Color = color };
    }

    public override void Write(Utf8JsonWriter writer, ColorValue value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber(nameof(ColorValue.Color), value.Color);
        writer.WriteEndObject();
    }
}
