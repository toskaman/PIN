using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using FauFau.Formats;
using GameServer.StaticDB.Records.dbfabrication;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dblocalization;

namespace Tools.SdbTableDumper;

public static class Program
{
    private const string DefaultSdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
    private static readonly string OutDir = Path.Combine(RepoRoot(), "research", "firefall", "0.8", "extracted");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }

    public static void Main(string[] args)
    {
        string sdbPath = args.Length > 0 ? args[0] : Path.Combine(RepoRoot(), "UdpHosts", "GameServer", "StaticDB", "clientdb.sd2");
        var sdb = new StaticDB();
        sdb.Read(sdbPath);
        
        Console.WriteLine($"SDB Tables count: {sdb.Tables.Count}");
        
        foreach (var field in typeof(StaticDB.Table).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            Console.WriteLine($"Table Field: {field.Name}");
        }
        foreach (var prop in typeof(StaticDB.Table).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
        var tbl3 = sdb.GetTableByName("dbconfig::ConsoleVariable");
        if (tbl3 != null) {
            Console.WriteLine($"SUCCESS! Table dbconfig::ConsoleVariable");
            foreach(var row in tbl3.Rows) {
                var name = row[1] as string;
                if (name != null && (name.Contains("Speed", StringComparison.OrdinalIgnoreCase) || name.Contains("movement", StringComparison.OrdinalIgnoreCase))) {
                    Console.WriteLine($"ConsoleVar: {row[0]} Name={row[1]} Value={row[2]}");
                }
            }
        }
    }
}}
