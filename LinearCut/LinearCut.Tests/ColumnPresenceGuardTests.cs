using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Amber.Shared.Services;
using ClosedXML.Excel;
using LinearCut.Config;
using LinearCut.Services;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Рантайм-проверка утверждения: таблица (после открытия sqlite ИЛИ после открытия xlsx)
/// показывает ТОЛЬКО те колонки из базы, которые реально там есть.
/// <see cref="ColumnPresenceGuard"/> ловит синтетические/пустые def-колонки.
/// </summary>
public class ColumnPresenceGuardTests
{
    private static DataTable TableWith(params string[] headers)
    {
        var dt = new DataTable();
        foreach (var h in headers)
            dt.Columns.Add(h);
        return dt;
    }

    private static DataTable TableWithAllDefColumns()
        => TableWith(LinearCutColumns.Definitions.Select(d => LinearCutColumns.HeaderFor(d, null)).ToArray());

    [Fact]
    public void Guard_NoViolation_WhenOnlyPresentColumnsShown()
    {
        // запрос был ограничен includedSql={article,length,qty} → в таблице только они
        var dt = TableWith("Артикул", "Длина", "Количество");
        var synthetic = ColumnPresenceGuard.FindSyntheticDefColumns(
            dt, null, new[] { "article", "length", "qty" });
        Assert.Empty(synthetic);
    }

    [Fact]
    public void Guard_DetectsSyntheticDefColumn_NotPresentInSource()
    {
        // регрессия: показаны все 14 def-колонок, а в источнике только article/length/qty
        var dt = TableWithAllDefColumns();
        var synthetic = ColumnPresenceGuard.FindSyntheticDefColumns(
            dt, null, new[] { "article", "length", "qty" });
        Assert.NotEmpty(synthetic);
        Assert.Contains(synthetic, s => s.Contains("(plane)"));
        Assert.Contains(synthetic, s => s.Contains("(color)"));
        Assert.DoesNotContain(synthetic, s => s.Contains("(article)"));
        Assert.DoesNotContain(synthetic, s => s.Contains("(length)"));
    }

    [Fact]
    public void Guard_NullPresent_NoViolation()
    {
        // уже конвертированная БД (present == null) → ограничения нет
        var dt = TableWithAllDefColumns();
        Assert.Empty(ColumnPresenceGuard.FindSyntheticDefColumns(dt, null, null));
    }

    [Fact]
    public void Guard_SkipsNonDefSourceHeaders()
    {
        // не-def колонки из источника («Примечание») — не нарушение
        var dt = TableWith("Артикул", "Примечание");
        Assert.Empty(ColumnPresenceGuard.FindSyntheticDefColumns(dt, null, new[] { "article" }));
    }

    [Fact]
    public void Guard_RespectsHeaderOverrides()
    {
        // длина переименована в «Длина профиля»; она отсутствует в источнике → нарушение
        var dt = TableWith("Длина профиля");
        var overrides = new Dictionary<string, string> { ["length"] = "Длина профиля" };
        var synthetic = ColumnPresenceGuard.FindSyntheticDefColumns(dt, overrides, new[] { "qty" });
        Assert.Contains(synthetic, s => s.Contains("(length)"));
    }

    [Fact]
    public void AssertOnlySourceColumns_Passes_WhenRestricted()
    {
        var dt = TableWith("Артикул", "Длина");
        // не должно бросить (Debug)
        ColumnPresenceGuard.AssertOnlySourceColumns(dt, null, new[] { "article", "length" }, "test");
    }

    [Fact]
    public void AssertOnlySourceColumns_ThrowsInDebug_WhenSyntheticColumnShown()
    {
        var dt = TableWithAllDefColumns();
        Assert.Throws<InvalidOperationException>(() =>
            ColumnPresenceGuard.AssertOnlySourceColumns(dt, null, new[] { "article" }, "test"));
    }

    [Fact]
    public void FullFlow_AfterXlsxImportAndSqliteOpen_GuardHolds()
    {
        // Полный цикл: xlsx с 3 колонками → импорт → превью/запрос с matched-множеством.
        var xlsx = Path.Combine(Path.GetTempPath(), $"guard_{Guid.NewGuid():N}.xlsx");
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
                var present = XlsxToSqliteImporter.MatchedSqlNames(
                    File.ReadAllBytes(xlsx), "Лист1", LinearCutColumns.Definitions);

                // путь «после открытия sqlite»: Preview + guard
                var preview = CutDataQuery.Preview(db, 50, null, present);
                Assert.Empty(ColumnPresenceGuard.FindSyntheticDefColumns(preview, null, present));
                ColumnPresenceGuard.AssertOnlySourceColumns(preview, null, present, "sqlite");

                // путь «после открытия xlsx»: ExecuteWithoutRules + guard
                var dt = CutDataQuery.ExecuteWithoutRules(db, null, present);
                Assert.Equal(3, dt.Columns.Count);
                Assert.Empty(ColumnPresenceGuard.FindSyntheticDefColumns(dt, null, present));
                ColumnPresenceGuard.AssertOnlySourceColumns(dt, null, present, "xlsx");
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
}
