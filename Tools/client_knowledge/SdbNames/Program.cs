using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FauFau.Formats;

if (args.Length != 3) throw new ArgumentException("SDB, proposed names TSV, new output JSON required");
if (File.Exists(args[2])) throw new IOException("Existing verified names output");
var database = new StaticDB();
database.Read(args[0]);
var names = new Dictionary<uint, string>();
foreach (var line in File.ReadLines(args[1]).Where(x => !x.StartsWith('#') && !string.IsNullOrWhiteSpace(x)))
{
    var fields = line.Split('\t');
    uint id = uint.Parse(fields[0]);
    int index = database.GetIndexByName(fields[4]);
    if (index < 0 || database.Tables[index].Id != id || database.Tables[index].Rows.Count() != long.Parse(fields[2]))
        throw new InvalidDataException($"Unverified table alias: {line}");
    names.Add(id, fields[4]);
}
if (names.Count != database.Tables.Count) throw new InvalidDataException("Incomplete alias denominator");
File.WriteAllText(args[2], JsonSerializer.Serialize(names));
Console.WriteLine($"VERIFIED {names.Count} table aliases against the current SDB");
