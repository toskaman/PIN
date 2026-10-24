#nullable enable

using System;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace GameServer.Physics.PoseLoader;

public partial class PoseUtil
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][-+]?[0-9]+)?")]
    private static partial System.Text.RegularExpressions.Regex LeadingFloatRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"^[-+]?[0-9]+")]
    private static partial System.Text.RegularExpressions.Regex LeadingIntRegex();

    public static float ParseFloat(string input)
    {
        return TryParseFloat(input) ?? throw new FormatException($"Invalid float format: '{input}'");
    }

    public static Vector3 ParseVector3(string input)
    {
        var commentIndex = input.IndexOfAny([';', '#']);
        if (commentIndex >= 0)
        {
            input = input[..commentIndex];
        }

        var cleaned = input.Trim('<', '>', ' ', '\t', '\"');
        var parts = cleaned.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length != 3)
        {
            throw new FormatException($"Invalid Vector3 format: {input}");
        }

        return new Vector3(
            ParseFloat(parts[0]),
            ParseFloat(parts[1]),
            ParseFloat(parts[2]));
    }

    public static Quaternion ParseRotation(string input)
    {
        var commentIndex = input.IndexOfAny([';', '#']);
        if (commentIndex >= 0)
        {
            input = input[..commentIndex];
        }

        var cleaned = input.Trim('\"', ' ');
        var vectors = cleaned.Split(['>'], StringSplitOptions.RemoveEmptyEntries)
                             .Select(v => ParseVector3(v + ">")) // Add back '>' so it parses correctly
                             .ToArray();

        if (vectors.Length != 3)
        {
            throw new FormatException($"Invalid Matrix3x3 format: {input}");
        }

        var matrix = new Matrix4x4(
            vectors[0][0],
            vectors[0][1],
            vectors[0][2],
            0,
            vectors[1][0],
            vectors[1][1],
            vectors[1][2],
            0,
            vectors[2][0],
            vectors[2][1],
            vectors[2][2],
            0,
            0,
            0,
            0,
            0);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
    }

    public static float? TryParseFloat(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var trimmed = input.Trim('"', ' ');
        if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }

        var match = LeadingFloatRegex().Match(trimmed);
        if (match.Success && float.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        {
            return result;
        }

        return null;
    }

    public static int? TryParseInt(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var trimmed = input.Trim('"', ' ');
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }

        var match = LeadingIntRegex().Match(trimmed);
        if (match.Success && int.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
        {
            return result;
        }

        return null;
    }
}