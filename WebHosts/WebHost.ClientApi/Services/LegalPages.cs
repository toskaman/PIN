using System;
using System.IO;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace WebHost.ClientApi.Services;

/// <summary>Serves legal/PRIVACY.md and legal/TERMS.md with the operator details from configuration (Firefall:Operator*).</summary>
public static class LegalPages
{
    public static string? Find(string name)
    {
        var roots = new[] { Environment.GetEnvironmentVariable("PIN_ROOT"), AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        foreach (var root in roots)
        {
            for (var dir = root; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                var candidate = Path.Combine(dir, "legal", name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static string Render(string markdown, IConfiguration? configuration)
    {
        string Value(string key, string fallback) => configuration?[$"Firefall:{key}"] is { Length: > 0 } v ? v : fallback;
        markdown = markdown.Replace("{{OPERATOR}}", Value("OperatorName", "the server operator"))
                           .Replace("{{CONTACT}}", Value("OperatorContact", "the contact address published by the server operator"))
                           .Replace("{{HOSTING}}", Value("HostingLocation", "the European Union"));
        var html = new StringBuilder("<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">");
        html.Append("<style>body{font-family:sans-serif;max-width:46rem;margin:2rem auto;padding:0 1rem;line-height:1.5;color:#222}table{border-collapse:collapse}td,th{border:1px solid #ccc;padding:.3rem .5rem;vertical-align:top}</style></head><body>");
        bool inTable = false;
        markdown = System.Text.RegularExpressions.Regex.Replace(markdown.Replace("\r", string.Empty), "\n {2,}", " ");
        // join soft-wrapped lines of one paragraph (not headings, table rows or numbered items)
        markdown = System.Text.RegularExpressions.Regex.Replace(markdown, @"(?<=[^\n|])\n(?![\n#|]|\d+\. )", " ");
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith('|'))
            {
                if (line.Replace("|", string.Empty).Trim().Trim('-', ' ').Length == 0)
                {
                    continue;
                }

                html.Append(inTable ? string.Empty : "<table>").Append("<tr>");
                foreach (var cell in line.Trim('|').Split('|'))
                {
                    html.Append("<td>").Append(Inline(cell.Trim())).Append("</td>");
                }

                html.Append("</tr>");
                inTable = true;
                continue;
            }

            if (inTable)
            {
                html.Append("</table>");
                inTable = false;
            }

            if (line.StartsWith("## "))
            {
                html.Append("<h2>").Append(Inline(line[3..])).Append("</h2>");
            }
            else if (line.StartsWith("# "))
            {
                html.Append("<h1>").Append(Inline(line[2..])).Append("</h1>");
            }
            else if (line.Length > 0)
            {
                html.Append("<p>").Append(Inline(line.Trim())).Append("</p>");
            }
        }

        if (inTable)
        {
            html.Append("</table>");
        }

        return html.Append("</body></html>").ToString();
    }

    private static string Inline(string text)
    {
        var encoded = WebUtility.HtmlEncode(text);
        var parts = encoded.Split("**");
        var sb = new StringBuilder();
        for (int i = 0; i < parts.Length; i++)
        {
            sb.Append(i % 2 == 1 ? "<strong>" + parts[i] + "</strong>" : parts[i]);
        }

        return sb.ToString();
    }
}
