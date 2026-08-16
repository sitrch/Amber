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

// ponytail: пер-сетовый фильтр размещения (SetPlacementTypes из пресета) —
// пересечение глобального фильтра (Placements/PlacementType) с типами каждого набора.
public class SetPlacementFilterTests
{
    // (set_name, placement, article, name, total, code)
    private static readonly (string set, string placement, string article, string name, double total, string code)[] Rows =
    {
        ("A", "Стойка", "ART-A1", "Набор A стойка", 10, "C-A1"),
        ("A", "Ригель", "ART-A2", "Набор A ригель", 20, "C-A2"),
        ("B", "Стойка", "ART-B1", "Набор B стойка", 30, "C-B1"),
        ("B", "Ригель", "ART-B2", "Набор B ригель", 40, "C-B2"),
        ("", "Стойка", "ART-EMPTY", "Без набора", 5, "C-EMPTY"),
    };

    private static RuleSet Set(Rule rule) => new()
    {
        Name = "тест",
        IsEnabled = true,
        Rules = new List<Rule> { rule }
    };

    private static TempDb CreateDb()
    {
        var path = Path.Combine(Path.GetTempPath(), $"setplacement_{Path.GetRandomFileName()}.sqlite");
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
            cmd.Parameters.AddWithValue("@s", r.set);
            cmd.Parameters.AddWithValue("@a", r.article);
            cmd.Parameters.AddWithValue("@n", r.name);
            cmd.Parameters.AddWithValue("@t", r.total);
            cmd.Parameters.AddWithValue("@c", r.code);
            cmd.ExecuteNonQuery();
        }
        return new TempDb(path);
    }

    private static List<string> Articles(DataTable dt)
        => dt.Rows.Cast<System.Data.DataRow>().Select(r => r[1].ToString() ?? "").ToList();

    // Глобальный фильтр «Стойка» пересекается с пер-сетовыми типами:
    // A (только Ригель) ∩ Стойка = ∅, B (только Стойка) ∩ Стойка = Стойка.
    [Fact]
    public void PerSet_IntersectsWithGlobalPlacements()
    {
        using var db = CreateDb();
        var rule = new Rule { Placements = "Стойка", SetPlacementTypes = "A:Ригель|B:Стойка" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-B1" }, Articles(dt));
    }

    // Без глобального фильтра — каждый набор отдаёт только свои типы.
    [Fact]
    public void PerSet_WithoutGlobal_FiltersBySetTypes()
    {
        using var db = CreateDb();
        var rule = new Rule { SetPlacementTypes = "A:Ригель|B:Стойка" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A2", "ART-B1" }, Articles(dt));
    }

    // Две галочки в строке пресета = оба типа внутри набора.
    [Fact]
    public void PerSet_BothTypes_IncludeBothPlacements()
    {
        using var db = CreateDb();
        var rule = new Rule { SetPlacementTypes = "A:Стойка/Ригель" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A1", "ART-A2" }, Articles(dt));
    }

    // Без пер-сетового маппинга — прежний путь: set_name IN (Sets) + глобальные фильтры.
    [Fact]
    public void NoSetPlacementTypes_FallsBackToSets()
    {
        using var db = CreateDb();
        var rule = new Rule { Sets = "A" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A1", "ART-A2" }, Articles(dt));
    }

    // Строка с пустым «Набор» не попадает под правило с пер-сетовым фильтром:
    // set_name = 'A' для пустого значения ложно.
    [Fact]
    public void EmptySetName_ExcludedByPerSetRule()
    {
        using var db = CreateDb();
        var rule = new Rule { SetPlacementTypes = "A:Стойка/Ригель" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A1", "ART-A2" }, Articles(dt));
    }

    // Правило без ограничения по наборам (пустые Sets/SetPlacementTypes) —
    // строка с пустым «Набор» проходит (фильтра по set_name нет вообще).
    [Fact]
    public void EmptySetName_IncludedWhenRuleHasNoSets()
    {
        using var db = CreateDb();
        var rule = new Rule();
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A1", "ART-A2", "ART-B1", "ART-B2", "ART-EMPTY" }, Articles(dt));
    }

    // «Оставшиеся» чекбоксы попапа Размещение (список значений) пишут Rule.Placements;
    // именно он фильтрует колонку placement: только отмеченные значения, прочие исключены.
    [Fact]
    public void Placements_ValueList_FiltersByPlacementColumn()
    {
        using var db = CreateDb();
        var rule = new Rule { Placements = "Стойка" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A1", "ART-B1", "ART-EMPTY" }, Articles(dt));
    }

    // Две отмеченные галочки = два значения в Placements, оба проходят.
    [Fact]
    public void Placements_MultiValue_IncludesAllChecked()
    {
        using var db = CreateDb();
        var rule = new Rule { Placements = "Стойка/Ригель" };
        var dt = RuleFilter.Execute(db.Path, new List<RuleSet> { Set(rule) });
        Assert.Equal(new[] { "ART-A1", "ART-A2", "ART-B1", "ART-B2", "ART-EMPTY" }, Articles(dt));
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
