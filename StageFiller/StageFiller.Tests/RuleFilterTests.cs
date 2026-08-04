using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using Rule = Amber.Shared.Models.Rule;

namespace StageFiller.Tests;

/// <summary>
/// Правила фильтрации (методология §3/§4):
/// - нет активного набора правил → фильтрация отсутствует, показываются ВСЕ данные;
/// - один активный набор → фильтрация по правилам этого набора;
/// - несколько активных наборов («Несколько») → применяются через OR, данные складываются.
/// </summary>
public class RuleFilterTests
{
    private static readonly (string plane, int floor, int rack, string placement, string set_name,
        string article, string name, double total, string code, string shipment)[] Rows =
    {
        ("A1", 1, 2, "Зона1", "S1", "ART-1", "Название 1", 10, "C1", "Отгрузка-1"),
        ("B2", 2, 3, "Зона2", "S2", "ART-2", "Название 2", 20, "C2", "Отгрузка-1"),
    };

    // ART-1 встречается в обоих наборах (плоскости A1 и B2), код заказа один —
    // для проверки OR-суммирования (GROUP BY code, article, name).
    private static readonly (string plane, int floor, int rack, string placement, string set_name,
        string article, string name, double total, string code, string shipment)[] OrRows =
    {
        ("A1", 1, 2, "Зона1", "S1", "ART-1", "Название 1", 10, "C1", "Отгрузка-1"),
        ("B2", 2, 3, "Зона2", "S2", "ART-2", "Название 2", 20, "C2", "Отгрузка-1"),
        ("B2", 2, 3, "Зона2", "S3", "ART-1", "Название 1", 5,  "C1", "Отгрузка-2"),
    };

    [Fact]
    public void NoRulesFile_ReturnsAllRows()
    {
        using var db = CreateDb(Rows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>());
        Assert.Equal(2, dt.Rows.Count);
        Assert.Contains("Артикул", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void OnlyDisabledSets_ReturnsAllRows()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: false, plane: "A1") };
        var dt = RuleFilter.Execute(db.Path, sets);
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void EnabledSet_FiltersByItsRules()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
        var dt = RuleFilter.Execute(db.Path, sets);
        Assert.Equal(1, dt.Rows.Count);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void TwoEnabledSets_AreOrCombined()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet>
        {
            Set(enabled: true, plane: "A1"),
            Set(enabled: true, plane: "B2"),
        };
        var dt = RuleFilter.Execute(db.Path, sets);
        Assert.Equal(2, dt.Rows.Count);
        Assert.Contains("ART-1", dt.AsEnumerable().Select(r => (string)r["Артикул"]));
        Assert.Contains("ART-2", dt.AsEnumerable().Select(r => (string)r["Артикул"]));
    }

    [Fact]
    public void MultipleSets_OnlyEnabledOnesApplied()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet>
        {
            Set(enabled: true, plane: "A1"),
            Set(enabled: false, plane: "B2"),
        };
        var dt = RuleFilter.Execute(db.Path, sets);
        Assert.Equal(1, dt.Rows.Count);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    // Методология §3: OR-применение — артикул, попавший в оба набора, суммируется.
    [Fact]
    public void TwoEnabledSets_OverlappingArticle_IsSummed()
    {
        using var db = CreateDb(OrRows);
        var sets = new List<RuleSet>
        {
            Set(enabled: true, plane: "A1"),
            Set(enabled: true, plane: "B2"),
        };
        var dt = RuleFilter.Execute(db.Path, sets);
        Assert.Equal(2, dt.Rows.Count);
        var art1 = dt.AsEnumerable().Single(r => (string)r["Артикул"] == "ART-1");
        Assert.Equal(15.0, (double)art1["Всего"], 1); // 10 + 5 — данные складываются
        var art2 = dt.AsEnumerable().Single(r => (string)r["Артикул"] == "ART-2");
        Assert.Equal(20.0, (double)art2["Всего"], 1);
    }

    [Fact]
    public void EnabledSet_WithPlacements_FiltersByInClause()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: true, placements: "Зона1") };
        var dt = RuleFilter.Execute(db.Path, sets);
        Assert.Equal(1, dt.Rows.Count);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void ShipmentFilter_AddsColumnAndFilters()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
        var dt = RuleFilter.Execute(db.Path, sets, shipmentFilter: "Отгрузка-1");
        Assert.Equal(1, dt.Rows.Count);
        Assert.Contains("Отгрузка", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void ShipmentFilter_OnNoRules_StillFilters()
    {
        using var db = CreateDb(Rows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(), shipmentFilter: "Отгрузка-1");
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void GroupFilter_FiltersByGroup()
    {
        using var db = CreateDbWithGroup(GroupRows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(),
            groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие" });
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void GroupFilter_NoGroup_ReturnsAllRows()
    {
        using var db = CreateDbWithGroup(GroupRows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(),
            groupColumn: null, groupFilters: null);
        Assert.Equal(4, dt.Rows.Count);
    }

    [Fact]
    public void GroupFilter_MultipleGroups_ReturnsBothGroups()
    {
        using var db = CreateDbWithGroup(GroupRows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(),
            groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие", "Фурнитура" });
        Assert.Equal(4, dt.Rows.Count);
    }

    [Fact]
    public void GroupFilter_CombinedWithShipmentFilter()
    {
        using var db = CreateDbWithGroup(GroupRows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(),
            shipmentFilter: "Отгрузка-1", groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие" });
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void GroupFilter_CombinedWithRules()
    {
        using var db = CreateDbWithGroup(GroupRows);
        var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
        var dt = RuleFilter.Execute(db.Path, sets,
            groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие" });
        Assert.Equal(1, dt.Rows.Count);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    // Методология §9: материалы считаем Длина(мм)/1000*Количество (в исходнике «Всего» уже
    // округлён до целого), итог — ROUND(SUM, 1). Комплектующие — как раньше, SUM(total).
    [Fact]
    public void MaterialSumGroup_UsesLengthTimesQty_RoundedToTenths()
    {
        using var db = CreateDbWithMaterial(MaterialRows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(),
            groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие", "Материалы" },
            materialSumGroup: "Материалы");
        var art2 = dt.AsEnumerable().Single(r => (string)r["Артикул"] == "ART-2");
        // 3355мм + 2615мм = 5.97 м -> ROUND(...,1) = 6.0 (а SUM(total) дал бы 7)
        Assert.Equal(6.0, (double)art2["Всего"], 1);
        var art1 = dt.AsEnumerable().Single(r => (string)r["Артикул"] == "ART-1");
        Assert.Equal(10.0, (double)art1["Всего"], 1);
    }

    [Fact]
    public void MaterialSumGroup_NotPassed_SumsTotalAsBefore()
    {
        using var db = CreateDbWithMaterial(MaterialRows);
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet>(),
            groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие", "Материалы" });
        var art2 = dt.AsEnumerable().Single(r => (string)r["Артикул"] == "ART-2");
        Assert.Equal(7.0, (double)art2["Всего"], 1);
    }

    private static readonly (string plane, int floor, int rack, string placement, string set_name,
        string article, string name, double total, string code, string shipment, string group)[] GroupRows =
    {
        ("A1", 1, 2, "Зона1", "S1", "ART-1", "Название 1", 10, "C1", "Отгрузка-1", "Комплектующие"),
        ("B2", 2, 3, "Зона2", "S2", "ART-2", "Название 2", 20, "C2", "Отгрузка-1", "Комплектующие"),
        ("A1", 1, 2, "Зона1", "S3", "ART-3", "Название 3", 30, "C3", "Отгрузка-2", "Фурнитура"),
        ("B2", 2, 3, "Зона2", "S4", "ART-4", "Название 4", 40, "C4", "Отгрузка-2", "Фурнитура"),
    };

    private static TempDbWithGroup CreateDbWithGroup(
        IEnumerable<(string, int, int, string, string, string, string, double, string, string, string)> rows)
        => new(rows);

    private static readonly (string plane, int floor, int rack, string placement, string set_name,
        string article, string name, double total, string code, string shipment, string group,
        double length, int qty)[] MaterialRows =
    {
        ("A1", 1, 2, "Зона1", "S1", "ART-1", "Название 1", 10, "C1", "Отгрузка-1", "Комплектующие", 3000, 2),
        ("A1", 1, 2, "Зона1", "S1", "ART-2", "Название 2", 4,  "C2", "Отгрузка-1", "Материалы", 3355, 1),
        ("A1", 1, 2, "Зона1", "S1", "ART-2", "Название 2", 3,  "C2", "Отгрузка-1", "Материалы", 2615, 1),
    };

    private static TempDbWithMaterial CreateDbWithMaterial(
        IEnumerable<(string, int, int, string, string, string, string, double, string, string, string, double, int)> rows)
        => new(rows);

    private static RuleSet Set(bool enabled, string plane = null, string placements = null) => new()
    {
        Name = "Тест",
        IsEnabled = enabled,
        Rules = new List<Rule>
        {
            new Rule
            {
                Plane = plane ?? "",
                Placements = placements ?? "",
            }
        }
    };

    private sealed class TempDb : IDisposable
    {
        public string Path { get; }

        public TempDb(IEnumerable<(string, int, int, string, string, string, string, double, string, string)> rows)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rulefilter_{Guid.NewGuid():N}.sqlite");
            using var conn = new SqliteConnection($"Data Source={Path}");
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE data (
                        plane TEXT, floor INTEGER, rack INTEGER,
                        placement TEXT, set_name TEXT,
                        article TEXT, name TEXT, total REAL,
                        code TEXT, shipment TEXT
                    )
                    """;
                cmd.ExecuteNonQuery();
            }
            foreach (var r in rows)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO data VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)";
                cmd.Parameters.AddWithValue("@p0", r.Item1);
                cmd.Parameters.AddWithValue("@p1", r.Item2);
                cmd.Parameters.AddWithValue("@p2", r.Item3);
                cmd.Parameters.AddWithValue("@p3", r.Item4);
                cmd.Parameters.AddWithValue("@p4", r.Item5);
                cmd.Parameters.AddWithValue("@p5", r.Item6);
                cmd.Parameters.AddWithValue("@p6", r.Item7);
                cmd.Parameters.AddWithValue("@p7", r.Item8);
                cmd.Parameters.AddWithValue("@p8", r.Item9);
                cmd.Parameters.AddWithValue("@p9", r.Item10);
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose() => XlsxToSqliteImporter.CleanupDb(Path);
    }

    private static TempDb CreateDb(
        IEnumerable<(string plane, int floor, int rack, string placement, string set_name,
            string article, string name, double total, string code, string shipment)> rows)
        => new(rows);

    private sealed class TempDbWithGroup : IDisposable
    {
        public string Path { get; }

        public TempDbWithGroup(IEnumerable<(string, int, int, string, string, string, string, double, string, string, string)> rows)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rulefilter_{Guid.NewGuid():N}.sqlite");
            using var conn = new SqliteConnection($"Data Source={Path}");
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE data (
                        plane TEXT, floor INTEGER, rack INTEGER,
                        placement TEXT, set_name TEXT,
                        article TEXT, name TEXT, total REAL,
                        code TEXT, shipment TEXT, "Группа" TEXT
                    )
                    """;
                cmd.ExecuteNonQuery();
            }
            foreach (var r in rows)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO data VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10)";
                cmd.Parameters.AddWithValue("@p0", r.Item1);
                cmd.Parameters.AddWithValue("@p1", r.Item2);
                cmd.Parameters.AddWithValue("@p2", r.Item3);
                cmd.Parameters.AddWithValue("@p3", r.Item4);
                cmd.Parameters.AddWithValue("@p4", r.Item5);
                cmd.Parameters.AddWithValue("@p5", r.Item6);
                cmd.Parameters.AddWithValue("@p6", r.Item7);
                cmd.Parameters.AddWithValue("@p7", r.Item8);
                cmd.Parameters.AddWithValue("@p8", r.Item9);
                cmd.Parameters.AddWithValue("@p9", r.Item10);
                cmd.Parameters.AddWithValue("@p10", r.Item11);
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose() => XlsxToSqliteImporter.CleanupDb(Path);
    }

    private sealed class TempDbWithMaterial : IDisposable
    {
        public string Path { get; }

        public TempDbWithMaterial(IEnumerable<(string, int, int, string, string, string, string, double, string, string, string, double, int)> rows)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rulefilter_{Guid.NewGuid():N}.sqlite");
            using var conn = new SqliteConnection($"Data Source={Path}");
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE data (
                        plane TEXT, floor INTEGER, rack INTEGER,
                        placement TEXT, set_name TEXT,
                        article TEXT, name TEXT, total REAL,
                        code TEXT, shipment TEXT, "Группа" TEXT,
                        "Длина" REAL, "Количество" INTEGER
                    )
                    """;
                cmd.ExecuteNonQuery();
            }
            foreach (var r in rows)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO data VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12)";
                cmd.Parameters.AddWithValue("@p0", r.Item1);
                cmd.Parameters.AddWithValue("@p1", r.Item2);
                cmd.Parameters.AddWithValue("@p2", r.Item3);
                cmd.Parameters.AddWithValue("@p3", r.Item4);
                cmd.Parameters.AddWithValue("@p4", r.Item5);
                cmd.Parameters.AddWithValue("@p5", r.Item6);
                cmd.Parameters.AddWithValue("@p6", r.Item7);
                cmd.Parameters.AddWithValue("@p7", r.Item8);
                cmd.Parameters.AddWithValue("@p8", r.Item9);
                cmd.Parameters.AddWithValue("@p9", r.Item10);
                cmd.Parameters.AddWithValue("@p10", r.Item11);
                cmd.Parameters.AddWithValue("@p11", r.Item12);
                cmd.Parameters.AddWithValue("@p12", r.Item13);
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose() => XlsxToSqliteImporter.CleanupDb(Path);
    }
}
