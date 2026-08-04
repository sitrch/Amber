using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Amber.Shared.Services;
using ClosedXML.Excel;
using LinearCut.Config;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller: дифференциальный тест — импортёр должен прочитать ровно те
/// же данные, что видит «эталонный» читатель ClosedXML на том же файле
/// (схема LinearCut, LinearCutColumns).
/// </summary>
public class XlsxImporterDifferentialTests
{
    [Fact]
    public void ImportedRows_MatchClosedXmlOracle()
    {
        var rows = new[]
        {
            new Dictionary<string, object?>
            {
                ["Артикул"] = "ART-1 ", ["Наименование"] = "Название 1", ["Длина"] = 12.5,
                ["Этаж"] = 3, ["Размещение"] = "Зона1", ["Код заказа"] = "C1",
            },
            new Dictionary<string, object?>
            {
                ["Артикул"] = "ART-2", ["Наименование"] = "Название 2", ["Длина"] = "не число",
            },
            new Dictionary<string, object?>
            {
                ["Наименование"] = "Название 3", ["Длина"] = 0.5, ["Этаж"] = 0, ["Код заказа"] = 9,
            },
        };

        var xlsx = Path.Combine(Path.GetTempPath(), $"diff_{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.AddWorksheet("Лист1");
                foreach (var d in LinearCutColumns.Definitions)
                    ws.Cell(1, Col(d.Header)).Value = d.Header;
                int r = 2;
                foreach (var row in rows)
                {
                    foreach (var d in LinearCutColumns.Definitions)
                        if (row.TryGetValue(d.Header, out var v) && v != null)
                            SetCell(ws.Cell(r, Col(d.Header)), v);
                    r++;
                }
                wb.SaveAs(xlsx);
            }

            var db = XlsxToSqliteImporter.Import(xlsx, "Лист1", LinearCutColumns.Definitions);
            try
            {
                var oracle = ReadOracle(xlsx);
                var actual = ReadSqlite(db);
                Assert.Equal(oracle.Count, actual.Count);
                for (int i = 0; i < oracle.Count; i++)
                {
                    var exp = oracle[i];
                    var act = actual[i];
                    for (int c = 0; c < exp.Length; c++)
                    {
                        var d = LinearCutColumns.Definitions[c];
                        Assert.Equal(exp[c], act[c]);
                    }
                }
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

    private static int Col(string header) => Array.IndexOf(
        LinearCutColumns.Definitions.Select(d => d.Header).ToArray(), header) + 1;

    private static void SetCell(IXLCell cell, object value)
    {
        switch (value)
        {
            case string s: cell.Value = s; break;
            case double d: cell.Value = d; break;
            case int i: cell.Value = i; break;
            default: cell.Value = value?.ToString() ?? ""; break;
        }
    }

    private static List<object?[]> ReadOracle(string xlsx)
    {
        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheet("Лист1");
        var headerCols = LinearCutColumns.Definitions
            .Select(d => d.Header)
            .Select(h => ws.Row(1).CellsUsed().First(c => c.GetString().Trim() == h).Address.ColumnNumber)
            .ToArray();
        var lastRow = ws.RangeUsed()?.LastRow().RowNumber() ?? 1;
        var result = new List<object?[]>();
        for (int r = 2; r <= lastRow; r++)
        {
            var vals = new object?[LinearCutColumns.Definitions.Length];
            for (int c = 0; c < vals.Length; c++)
            {
                var cell = ws.Cell(r, headerCols[c]);
                vals[c] = Oracle(cell, LinearCutColumns.Definitions[c].SqlType);
            }
            result.Add(vals);
        }
        return result;
    }

    private static object? Oracle(IXLCell cell, string sqlType)
    {
        if (cell.IsEmpty()) return null;
        if (sqlType == "TEXT")
        {
            var s = cell.GetString().Trim();
            return s.Length == 0 ? null : s;
        }
        if (cell.TryGetValue<double>(out var d))
            return sqlType == "INTEGER" ? (double)(int)d : d;
        return null;
    }

    private static List<object?[]> ReadSqlite(string db)
    {
        using var conn = new SqliteConnection($"Data Source={db};Mode=ReadOnly");
        conn.Open();
        var cols = string.Join(",", LinearCutColumns.Definitions.Select(d => d.SqlName));
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {cols} FROM data";
        var result = new List<object?[]>();
        using var rdr = cmd.ExecuteReader();
        while (rdr.Read())
        {
            var vals = new object?[rdr.FieldCount];
            for (int i = 0; i < vals.Length; i++)
                vals[i] = Norm(rdr[i]);
            result.Add(vals);
        }
        return result;
    }

    private static object? Norm(object v) => v is DBNull ? null : v switch
    {
        long l => (double)l,
        int i => (double)i,
        double d => d,
        string s => s,
        _ => v,
    };
}
