using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using Rule = Amber.Shared.Models.Rule;

namespace StageFiller.Tests;

// ponytail: тесты PlacementType (Стойка/Ригель) как AND-фильтра к колонке placement.
public class PlacementTypeFilterTests
{
    // столбцы data: code,article,name,total (порядок = SELECT в RuleFilter.Execute без shipment)
    private static readonly (string placement, string article, string name, double total, string code)[] Rows =
    {
        ("Стойка", "A", "стать 1", 10, "C1"),
        ("Ригель", "B", "стать 2", 20, "C2"),
        ("Стойка", "A", "стать 1", 5,  "C1"),
    };

    private static RuleSet SetWithPlacementType(string type, string placements = "") => new()
    {
        Name = "тест",
        IsEnabled = true,
        Rules = new List<Rule> { new Rule { Placements = placements, PlacementType = type } }
    };

    private static TempDb CreateDb()
    {
        var path = Path.Combine(Path.GetTempPath(), $"placementtype_{Path.GetRandomFileName()}.sqlite");
        using var conn = new SqliteConnection($"Data Source={path}");
        conn.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE data (
                    plane TEXT, floor INTEGER, rack INTEGER,
                    placement TEXT, set_name TEXT,
                    article TEXT, name TEXT, total REAL,
                    code TEXT
                )
                """;
            cmd.ExecuteNonQuery();
        }
        foreach (var r in Rows)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO data (plane,floor,rack,placement,set_name,article,name,total,code) " +
                              "VALUES (@p,@f,@r,@pl,@s,@a,@n,@t,@c)";
            cmd.Parameters.AddWithValue("@p", "");
            cmd.Parameters.AddWithValue("@f", 0);
            cmd.Parameters.AddWithValue("@r", 0);
            cmd.Parameters.AddWithValue("@pl", r.placement);
            cmd.Parameters.AddWithValue("@s", "");
            cmd.Parameters.AddWithValue("@a", r.article);
            cmd.Parameters.AddWithValue("@n", r.name);
            cmd.Parameters.AddWithValue("@t", r.total);
            cmd.Parameters.AddWithValue("@c", r.code);
            cmd.ExecuteNonQuery();
        }
        return new TempDb(path);
    }

    // Только "Стойка" → исключаются строки, где placement = "Ригель".
    [Fact]
    public void PlacementType_OnlyStand_ExcludesString()
    {
        using var db = CreateDb();
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { SetWithPlacementType("Стойка") });
        Assert.Single(dt.Rows);
        Assert.Equal("A", dt.Rows[0][1].ToString()); // ordinal 1 = article
    }

    [Fact]
    public void PlacementType_OnlyString_ExcludesStand()
    {
        using var db = CreateDb();
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { SetWithPlacementType("Ригель") });
        Assert.Single(dt.Rows);
        Assert.Equal("B", dt.Rows[0][1].ToString());
    }

    // Placements + PlacementType на одной колонке placement складываются через AND (пересечение).
    [Fact]
    public void Placements_And_PlacementType_CombineByAnd()
    {
        using var db = CreateDb();
        // placement IN ('Ригель') AND placement IN ('Стойка') → пусто
        var dt = RuleFilter.Execute(db.Path,
            new List<RuleSet> { SetWithPlacementType("Стойка", placements: "Ригель") });
        Assert.Empty(dt.Rows);
    }

    [Fact]
    public void Placements_And_PlacementType_Intersection()
    {
        using var db = CreateDb();
        // placement IN ('Стойка','Ригель') AND placement IN ('Стойка') → только 'Стойка' (стать A)
        var dt = RuleFilter.Execute(db.Path,
            new List<RuleSet> { SetWithPlacementType("Стойка", placements: "Стойка/Ригель") });
        Assert.Single(dt.Rows);
        Assert.Equal("A", dt.Rows[0][1].ToString()); // ordinal 1 = article
    }

    // Пустой PlacementType → фильтр не применяется (поведение как раньше).
    [Fact]
    public void PlacementType_Empty_NoFilter()
    {
        using var db = CreateDb();
        var dt = RuleFilter.Execute(db.Path,
            new List<RuleSet> { SetWithPlacementType("", placements: "") });
        Assert.Equal(2, dt.Rows.Count);
    }

    private sealed class TempDb : System.IDisposable
    {
        public string Path { get; }
        private bool _disposed;
        public TempDb(string path) => Path = path;
        public void Dispose()
        {
            if (_disposed) return;
            try { System.IO.File.Delete(Path); } catch { }
            _disposed = true;
        }
    }
}
