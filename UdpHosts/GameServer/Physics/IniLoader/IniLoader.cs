using System;
using System.Collections.Generic;
using System.IO;

namespace GameServer.Physics.IniLoader;

public static class IniLoader
{
    public static IniData LoadFromFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("INI file not found.", path);
        }

        var iniData = new IniData();
        var currentSection = string.Empty;

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();

            // Skip empty lines and comments
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            // Section
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                if (!iniData.Sections.ContainsKey(currentSection))
                {
                    iniData.Sections[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                continue;
            }

            // Key=Value
            var separatorIndex = line.IndexOf('=');
            if (separatorIndex > 0)
            {
                var key = line[..separatorIndex].Trim();
                var value = line[(separatorIndex + 1)..].Trim();

                // Strip inline comment and surrounding quotes if present
                if (value.StartsWith('\"'))
                {
                    var closingQuoteIndex = value.IndexOf('\"', 1);
                    if (closingQuoteIndex > 0)
                    {
                        value = value[1..closingQuoteIndex];
                    }
                    else
                    {
                        value = value[1..].Trim();
                    }
                }
                else
                {
                    var commentIndex = value.IndexOfAny([';', '#']);
                    if (commentIndex >= 0)
                    {
                        value = value[..commentIndex].Trim();
                    }
                }

                if (!iniData.Sections.ContainsKey(currentSection))
                {
                    iniData.Sections[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                iniData.Sections[currentSection][key] = value;
            }
        }

        return iniData;
    }
}
