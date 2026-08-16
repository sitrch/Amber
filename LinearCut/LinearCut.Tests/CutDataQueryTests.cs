using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Amber.Shared.Models;
using Amber.Shared.Services;
using ClosedXML.Excel;
using LinearCut.Config;
using LinearCut.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using Rule = Amber.Shared.Models.Rule;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller (RuleFilterTests) под запросы LinearCut (CutDataQuery):
/// нет активных правил → все данные; один активный набор → фильтрация по нему;
/// несколько активных наборов → комбинация (OR). Дополнительно — «новые» тесты
/// на сценарий открытия существующей .sqlite базы напрямую (минуя Excel).
/// </summary>
public class CutDataQueryTests
{
    private static readonly RowData[] Rows =
    {
        new("A1", 1, 2, "Зона1", "S1", "ART-1", "Название 1", 1000, 10, "RAL9016", "C1", "Отгрузка-1"),
        new("B2", 2, 3, "Зона2", "S2", "ART-2", "Название 2", 2000, 20, "RAL9016", "C2", "Отгрузка-1"),
    };

    [Fact]
    public void ExecuteWithoutRules_ReturnsAllRowsWithQty()
    {
        using var db = CreateDb(Rows);
        var dt = CutDataQuery.ExecuteWithoutRules(db.Path);
        Assert.Equal(2, dt.Rows.Count);
        Assert.Contains("Артикул", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Contains("Длина", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void ExecuteWithoutRules_SkipsRowsWithoutQty()
    {
        using var db = CreateDb(new[] { Rows[0], Rows[1] with { Qty = null } });
        var dt = CutDataQuery.ExecuteWithoutRules(db.Path);
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void NoRules_ReturnsAllRows()
    {
        using var db = CreateDb(Rows);
        var dt = CutDataQuery.Execute(db.Path, new List<RuleSet>());
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void OnlyDisabledSets_ReturnsAllRows()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: false, plane: "A1") };
        var dt = CutDataQuery.Execute(db.Path, sets);
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void EnabledSet_FiltersByItsPlane()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
        var dt = CutDataQuery.Execute(db.Path, sets);
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void EnabledSet_WithPlacements_FiltersByInClause()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: true, placements: "Зона1") };
        var dt = CutDataQuery.Execute(db.Path, sets);
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void TwoEnabledSets_AreCombinedWithOr()
    {
        // В отличие от StageFiller (первый набор), LinearCut применяет все активные
        // наборы как OR: строки из обеих плоскостей проходят.
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet>
        {
            Set(enabled: true, plane: "A1"),
            Set(enabled: true, plane: "B2"),
        };
        var dt = CutDataQuery.Execute(db.Path, sets);
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void GetArticles_ReturnsDistinctSorted()
    {
        using var db = CreateDb(new[] { Rows[1], Rows[0], Rows[0] });
        var articles = CutDataQuery.GetArticles(db.Path, new List<RuleSet>());
        Assert.Equal(new[] { "ART-1", "ART-2" }, articles);
    }

    [Fact]
    public void HeaderOverrides_AliasColumns()
    {
        using var db = CreateDb(Rows);
        // Пользователь переназначил заголовок «Длина» → роль IsVal → столбец «Длина профиля»
        var config = new DataTable();
        config.Columns.Add("ColName", typeof(string));
        config.Columns.Add("IsKey", typeof(bool));
        config.Columns.Add("IsVal", typeof(bool));
        config.Rows.Add("Артикул", true, false);
        config.Rows.Add("Длина профиля", false, true);

        var overrides = LinearCutColumns.BuildHeaderOverrides(config);
        Assert.Equal("Длина профиля", overrides["length"]);

        var dt = CutDataQuery.ExecuteWithoutRules(db.Path, overrides);
        Assert.Contains("Длина профиля", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Equal(1000.0, (double)dt.Rows[0]["Длина профиля"]);
    }

    [Fact]
    public void DuplicateDisplayHeaders_AreDeduplicated_NoCrash()
    {
        // Регрессия: SELECT возвращает два столбца с одинаковым display-заголовком
        // (переопределение роли в «Всего» + колонка источника «Всего»). Проходная колонка
        // источника исключается — остаётся только def-колонка с переопределённым заголовком.
        var dbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dup_{Guid.NewGuid():N}.sqlite");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "CREATE TABLE data_cut (article TEXT, length REAL, \"Всего\" REAL, qty REAL)";
                cmd.ExecuteNonQuery();
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO data_cut VALUES ('ART-1', 1000, 200, 2)";
                cmd.ExecuteNonQuery();
            }
        }

        try
        {
            var included = new HashSet<string> { "article", "length", "Всего" };
            var overrides = new Dictionary<string, string> { ["length"] = "Всего" };
            var dt = CutDataQuery.ExecuteWithoutRules(dbPath, overrides, included);

            var cols = dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
            Assert.Equal(new[] { "Артикул", "Всего" }, cols);
            Assert.Equal(1000.0, (double)dt.Rows[0]["Всего"]);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    // --- Preview: превью первых N строк при открытии .sqlite (минуя полную загрузку) ---

    [Fact]
    public void Preview_ReturnsAllColumnsWithDisplayHeaders()
    {
        using var db = CreateDb(Rows);
        var dt = CutDataQuery.Preview(db.Path, 50);
        Assert.Contains("Артикул", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Contains("Длина", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Contains("Количество", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void Preview_RespectsLimit()
    {
        using var db = CreateDb(Rows);
        var dt = CutDataQuery.Preview(db.Path, 1);
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void Preview_LimitAboveRowCount_ReturnsAllRows()
    {
        using var db = CreateDb(Rows);
        var dt = CutDataQuery.Preview(db.Path, 1000);
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void Preview_AppliesHeaderOverrides()
    {
        using var db = CreateDb(Rows);
        var overrides = new Dictionary<string, string> { ["length"] = "Длина профиля" };
        var dt = CutDataQuery.Preview(db.Path, 50, overrides);
        Assert.Contains("Длина профиля", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.DoesNotContain("Длина", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Equal(1000.0, (double)dt.Rows[0]["Длина профиля"]);
    }

    [Fact]
    public void Preview_DoesNotFilterByQty()
    {
        // Превью показывает «сырые» строки, в отличие от ExecuteWithoutRules (WHERE qty IS NOT NULL)
        using var db = CreateDb(new[] { Rows[0], Rows[1] with { Qty = null } });
        var dt = CutDataQuery.Preview(db.Path, 50);
        Assert.Equal(2, dt.Rows.Count);
    }

    // --- includedSql: только колонки, реально присутствующие в источнике (без синтетических/пустых) ---

    [Fact]
    public void ExecuteWithoutRules_IncludedSql_RestrictsColumns()
    {
        using var db = CreateDb(Rows);
        var included = new HashSet<string> { "article", "length", "qty" };
        var dt = CutDataQuery.ExecuteWithoutRules(db.Path, null, included);
        Assert.Equal(3, dt.Columns.Count);
        Assert.Contains("Артикул", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Contains("Длина", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Contains("Количество", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.DoesNotContain("Плоскость", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void ExecuteWithoutRules_WithoutQtyColumn_StillReturnsAllRows()
    {
        // qty исключён → WHERE qty IS NOT NULL не добавляется (иначе "no such column")
        using var db = CreateDb(Rows);
        var included = new HashSet<string> { "article", "length" };
        var dt = CutDataQuery.ExecuteWithoutRules(db.Path, null, included);
        Assert.Equal(2, dt.Columns.Count);
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void Execute_IncludedSql_RestrictsColumnsWithRules()
    {
        using var db = CreateDb(Rows);
        var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
        var included = new HashSet<string> { "article", "plane" };
        var dt = CutDataQuery.Execute(db.Path, sets, null, included);
        Assert.Single(dt.Rows);
        Assert.Equal(2, dt.Columns.Count);
        Assert.Contains("Артикул", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Contains("Плоскость", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.DoesNotContain("Длина", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void Preview_IncludedSql_RestrictsColumns()
    {
        using var db = CreateDb(Rows);
        var included = new HashSet<string> { "article" };
        var dt = CutDataQuery.Preview(db.Path, 50, null, included);
        Assert.Single(dt.Columns);
        Assert.Equal("Артикул", dt.Columns[0].ColumnName);
        Assert.Equal(2, dt.Rows.Count);
    }

    [Fact]
    public void Import_ThenQueryWithMatchedSqlNames_ShowsOnlySourceColumns()
    {
        // Полный цикл: xlsx с 3 колонками → импорт → запрос с matched-множеством
        // не должен показывать синтетические пустые колонки (plane, name, angles, ...).
        var xlsx = Path.Combine(Path.GetTempPath(), $"subset_{Guid.NewGuid():N}.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Лист1");
            ws.Cell(1, 1).Value = "Артикул";
            ws.Cell(1, 2).Value = "Длина";
            ws.Cell(1, 3).Value = "Количество";
            ws.Cell(2, 1).Value = "ART-1";
            ws.Cell(2, 2).Value = 3000.5;
            ws.Cell(2, 3).Value = 4;
            wb.SaveAs(xlsx);
        }

        try
        {
            var db = XlsxToSqliteImporter.Import(xlsx, "Лист1", LinearCutColumns.Definitions,
                tableName: LinearCutColumns.ViewName);
            try
            {
                var matched = XlsxToSqliteImporter.MatchedSqlNames(
                    System.IO.File.ReadAllBytes(xlsx), "Лист1", LinearCutColumns.Definitions);
                Assert.Equal(new[] { "article", "qty", "length" }.OrderBy(x => x), matched.OrderBy(x => x));

                var dt = CutDataQuery.ExecuteWithoutRules(db, null, matched);
                var cols = dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
                Assert.Equal(3, cols.Count);
                Assert.Contains("Артикул", cols);
                Assert.Contains("Длина", cols);
                Assert.Contains("Количество", cols);
                Assert.DoesNotContain("Плоскость", cols);
                Assert.Single(dt.Rows);
            }
            finally
            {
                XlsxToSqliteImporter.CleanupDb(db);
            }
        }
        finally
        {
            if (File.Exists(xlsx)) File.Delete(xlsx);
        }
    }

    // --- «Новые» тесты: открытие существующей .sqlite базы напрямую (сценарий OpenSqliteDb) ---

    [Fact]
    public void ImportedDb_CanBeOpenedAndQueriedDirectly()
    {
        // Полный цикл: xlsx → импорт в SQLite → повторное открытие .sqlite как есть.
        var xlsx = Path.Combine(Path.GetTempPath(), $"opendb_{Guid.NewGuid():N}.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Лист1");
            ws.Cell(1, 1).Value = "Артикул";
            ws.Cell(1, 2).Value = "Длина";
            ws.Cell(1, 3).Value = "Количество";
            ws.Cell(1, 4).Value = "Плоскость";
            ws.Cell(2, 1).Value = "ART-1";
            ws.Cell(2, 2).Value = 3000.5;
            ws.Cell(2, 3).Value = 4;
            ws.Cell(2, 4).Value = "A1";
            ws.Cell(3, 1).Value = "ART-2";
            ws.Cell(3, 2).Value = 1200;
            ws.Cell(3, 3).Value = 7;
            ws.Cell(3, 4).Value = "B2";
            wb.SaveAs(xlsx);
        }

        try
        {
            var db = XlsxToSqliteImporter.Import(xlsx, "Лист1", LinearCutColumns.Definitions,
                tableName: LinearCutColumns.ViewName);
            try
            {
                var dt = CutDataQuery.ExecuteWithoutRules(db);
                Assert.Equal(2, dt.Rows.Count);
                Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
                Assert.Equal(3000.5, (double)dt.Rows[0]["Длина"]);
                Assert.Equal(4.0, (double)dt.Rows[0]["Количество"]);

                // Правила читаются из той же базы (как после открытия .sqlite)
                var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
                var filtered = CutDataQuery.Execute(db, sets);
                Assert.Single(filtered.Rows);
                Assert.Equal("ART-1", filtered.Rows[0]["Артикул"]);
            }
            finally
            {
                XlsxToSqliteImporter.CleanupDb(db);
            }
        }
        finally
        {
            if (File.Exists(xlsx)) File.Delete(xlsx);
        }
    }

    [Fact]
    public void ImportedDb_RoundTripPreservesRuleDropDownSources()
    {
        var xlsx = Path.Combine(Path.GetTempPath(), $"rt_{Guid.NewGuid():N}.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Лист1");
            ws.Cell(1, 1).Value = "Артикул";
            ws.Cell(1, 2).Value = "Плоскость";
            ws.Cell(1, 3).Value = "Количество";
            ws.Cell(2, 1).Value = "ART-1";
            ws.Cell(2, 2).Value = "A1";
            ws.Cell(2, 3).Value = 1;
            wb.SaveAs(xlsx);
        }

        try
        {
            var db = XlsxToSqliteImporter.Import(xlsx, "Лист1", LinearCutColumns.Definitions,
                tableName: LinearCutColumns.ViewName);
            try
            {
                Assert.Equal(new[] { "A1" }, RuleFilter.Distinct(db, "plane", LinearCutColumns.ViewName));
                Assert.Equal(1, RuleFilter.RowCount(db, LinearCutColumns.ViewName));
            }
            finally
            {
                XlsxToSqliteImporter.CleanupDb(db);
            }
        }
        finally
        {
            if (File.Exists(xlsx)) File.Delete(xlsx);
        }
    }

    // --- «Группа»: фильтр по pass-through колонке при открытии .sqlite ---

    [Fact]
    public void GroupColumnName_DetectsPassThroughColumn()
    {
        using var db = new GroupDb();
        Assert.Equal("Группа", CutDataQuery.GroupColumnName(db.Path));
        Assert.Equal("Группа", CutDataQuery.GroupColumnName(db.Path, new HashSet<string> { "article", "Группа" }));
        Assert.Null(CutDataQuery.GroupColumnName(db.Path, new HashSet<string> { "article" }));
    }

    [Fact]
    public void DistinctGroups_ReturnsUniqueNonEmptySorted()
    {
        using var db = new GroupDb();
        Assert.Equal(new[] { "Раскрой", "Фурнитура" }, CutDataQuery.DistinctGroups(db.Path, "Группа"));
        Assert.Empty(CutDataQuery.DistinctGroups(db.Path, null));
    }

    [Fact]
    public void SourceHasColumn_FindsGroupColumn()
    {
        using var db = new GroupDb();
        Assert.True(XlsxToSqliteImporter.SourceHasColumn(db.Path, "data_cut", "Группа"));
        Assert.False(XlsxToSqliteImporter.SourceHasColumn(db.Path, "data_cut", "НетТакой"));
        Assert.False(XlsxToSqliteImporter.SourceHasColumn(db.Path, "Спецификации", "Группа"));
    }

    [Fact]
    public void ExecuteWithoutRules_GroupFilter_FiltersRows()
    {
        using var db = new GroupDb();
        var included = new HashSet<string> { "article", "Группа" };
        var dt = CutDataQuery.ExecuteWithoutRules(db.Path, null, included, "Группа", "Раскрой");
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
        Assert.Contains("Группа", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void ExecuteWithoutRules_NullGroupFilter_ReturnsAllRows()
    {
        using var db = new GroupDb();
        var included = new HashSet<string> { "article", "qty", "Группа" };
        var dt = CutDataQuery.ExecuteWithoutRules(db.Path, null, included, "Группа", null);
        Assert.Equal(3, dt.Rows.Count);
    }

    [Fact]
    public void Execute_GroupFilter_CombinesWithRuleSet()
    {
        using var db = new GroupDb();
        var sets = new List<RuleSet> { Set(enabled: true, plane: "A1") };
        var included = new HashSet<string> { "article", "plane", "qty" };
        var dt = CutDataQuery.Execute(db.Path, sets, null, included, "Группа", "Раскрой");
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

    [Fact]
    public void Preview_GroupFilter_FiltersRows()
    {
        using var db = new GroupDb();
        var included = new HashSet<string> { "article", "Группа" };
        var dt = CutDataQuery.Preview(db.Path, 50, null, included, "Группа", "Раскрой");
        Assert.Single(dt.Rows);
        Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
    }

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

    private sealed record RowData(
        string Plane, int Floor, int Rack, string Placement, string SetName,
        string Article, string Name, double Length, double? Qty, string Color,
        string Code, string Shipment);

    private sealed class TempDb : IDisposable
    {
        public string Path { get; }

        public TempDb(IEnumerable<RowData> rows)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cutquery_{Guid.NewGuid():N}.sqlite");
            using var conn = new SqliteConnection($"Data Source={Path}");
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE data_cut (
                        plane TEXT, floor INTEGER, rack INTEGER,
                        placement TEXT, set_name TEXT,
                        article TEXT, name TEXT,
                        length REAL, qty REAL,
                        left_angle TEXT, right_angle TEXT, color TEXT,
                        code TEXT, shipment TEXT
                    )
                    """;
                cmd.ExecuteNonQuery();
            }
            foreach (var r in rows)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO data_cut VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13)";
                cmd.Parameters.AddWithValue("@p0", r.Plane);
                cmd.Parameters.AddWithValue("@p1", r.Floor);
                cmd.Parameters.AddWithValue("@p2", r.Rack);
                cmd.Parameters.AddWithValue("@p3", r.Placement);
                cmd.Parameters.AddWithValue("@p4", r.SetName);
                cmd.Parameters.AddWithValue("@p5", r.Article);
                cmd.Parameters.AddWithValue("@p6", r.Name);
                cmd.Parameters.AddWithValue("@p7", r.Length);
                cmd.Parameters.AddWithValue("@p8", (object?)r.Qty ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@p9", DBNull.Value); // left_angle
                cmd.Parameters.AddWithValue("@p10", DBNull.Value); // right_angle
                cmd.Parameters.AddWithValue("@p11", r.Color);
                cmd.Parameters.AddWithValue("@p12", r.Code);
                cmd.Parameters.AddWithValue("@p13", r.Shipment);
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose() => XlsxToSqliteImporter.CleanupDb(Path);
    }

    private static TempDb CreateDb(IEnumerable<RowData> rows) => new(rows);

    private sealed class GroupDb : IDisposable
    {
        public string Path { get; }

        public GroupDb()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"grp_{Guid.NewGuid():N}.sqlite");
            using var conn = new SqliteConnection($"Data Source={Path}");
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "CREATE TABLE data_cut (plane TEXT, article TEXT, name TEXT, length REAL, qty REAL, \"Группа\" TEXT)";
                cmd.ExecuteNonQuery();
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO data_cut VALUES ('A1','ART-1','Н1',1000,2,'Раскрой'),
                                            ('A1','ART-2','Н2',2000,4,'Фурнитура'),
                                            ('B2','ART-3','Н3',3000,6,NULL)
                    """;
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose() => XlsxToSqliteImporter.CleanupDb(Path);
    }
}
