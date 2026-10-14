using System;
using System.Collections.Generic;
using System.Linq;
using FauFau.Formats;

namespace PIN.Tests.Fabrication;

/// <summary>
/// Reads a raw SDB table into typed records by matching each property against the column of the
/// same name, in snake_case first and then verbatim - the same convention StaticDBLoader uses.
/// </summary>
public static class SdbTableLoader
{
    public static List<T> Load<T>(StaticDB sdb, string tableName)
        where T : class, new()
    {
        var list = new List<T>();
        StaticDB.Table table;
        try
        {
            table = sdb.GetTableByName(tableName);
        }
        catch (Exception)
        {
            return list;
        }

        if (table == null)
        {
            return list;
        }

        var propNaming = new Shared.Common.SnakeCasePropertyNamingPolicy();
        var properties = typeof(T).GetProperties()
            .Select(p => new
            {
                Prop = p,
                Index = table.GetColumnIndexByName(propNaming.ConvertName(p.Name)) != -1
                    ? table.GetColumnIndexByName(propNaming.ConvertName(p.Name))
                    : table.GetColumnIndexByName(p.Name),
            })
            .Where(x => x.Index != -1)
            .ToList();

        foreach (var row in table.Rows)
        {
            var item = new T();
            foreach (var p in properties)
            {
                try
                {
                    var val = row[p.Index];
                    if (val == null)
                    {
                        continue;
                    }

                    if (p.Prop.PropertyType == typeof(string) && val is string str)
                    {
                        p.Prop.SetValue(item, str.Replace("\0", string.Empty));
                    }
                    else
                    {
                        p.Prop.SetValue(item, Convert.ChangeType(val, Nullable.GetUnderlyingType(p.Prop.PropertyType) ?? p.Prop.PropertyType));
                    }
                }
                catch
                {
                    // A column whose type does not fit the property is left at its default.
                }
            }

            list.Add(item);
        }

        return list;
    }
}
