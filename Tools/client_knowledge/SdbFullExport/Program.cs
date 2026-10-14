using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using FauFau.Formats;

if (args.Length != 2) throw new ArgumentException("SDB input and new output directory required");
var source = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
if (Directory.Exists(output)) throw new IOException("Existing output; preserve prior extraction");
Directory.CreateDirectory(output);
var options = new JsonSerializerOptions { IncludeFields = true, WriteIndented = false };
var database = new StaticDB();
database.Read(source);
var manifest = new List<object>();
foreach (var table in database.Tables)
{
    var metadata = new Dictionary<string, object>();
    foreach (var field in table.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        if (field.Name != "Rows") metadata[field.Name] = field.GetValue(table);
    foreach (var property in table.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        if (property.Name != "Rows" && property.GetIndexParameters().Length == 0)
            metadata[property.Name] = property.GetValue(table);
    var path = Path.Combine(output, $"table-{table.Id}.jsonl");
    long rows = 0;
    using (var writer = new StreamWriter(path))
    {
        foreach (var row in table.Rows)
        {
            writer.WriteLine(JsonSerializer.Serialize(new { index = rows, values = row }, options));
            rows++;
        }
    }
    File.WriteAllText(Path.Combine(output, $"table-{table.Id}.schema.json"), JsonSerializer.Serialize(metadata, options));
    manifest.Add(new { table.Id, rows, file = Path.GetFileName(path), schema = metadata });
    Console.WriteLine($"EXPORTED table {table.Id}: {rows} rows");
}
using var input = File.OpenRead(source);
var result = new { source, sha256 = Convert.ToHexString(SHA256.HashData(input)), tables = database.Tables.Count,
    table_manifest = manifest, semantic_names_may_require_schema_mapping = true, server_runtime_information_included = false };
File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(result, options));
Console.WriteLine($"COMPLETE {database.Tables.Count} tables");
