using System;
using System.IO;
using Amber.Shared.Services;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using StageFiller.Config;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Правило §1/§2 методологии: правильность импорта xlsx → SQLite.
/// Маппинг колонок идёт по заголовку (а не по позиции), типы сохраняются,
/// нечисловое значение в числовой колонке → NULL.
/// </summary>
public class XlsxToSqliteImporterTests
{
    [Fact]
    public void Import_MapsColumnsByHeader_RegardlessOfOrder()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Всего", "Наименование", "Этаж", "Плоскость", "Код заказа", "Отгрузка" });
        fx.AddRow(2, new object[] { "ART-9", 12.5, "Наименование 9", 3, "A1", "C9", "Отгрузка-9" });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", StageColumns.Definitions);

        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, name, total, floor, plane, code, shipment FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-9", rdr["article"]);
            Assert.Equal("Наименование 9", rdr["name"]);
            Assert.Equal(12.5, (double)rdr["total"]);
            Assert.Equal(3L, rdr["floor"]);
            Assert.Equal("A1", rdr["plane"]);
            Assert.Equal("C9", rdr["code"]);
            Assert.Equal("Отгрузка-9", rdr["shipment"]);
            Assert.False(rdr.Read());
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void Import_NonNumericIntegerValue_StoresNull()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Этаж", "Артикул" });
        fx.AddRow(2, new object[] { "пять", "ART-1" });
        fx.AddRow(3, new object[] { 3, "ART-2" });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", StageColumns.Definitions);

        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, floor FROM data ORDER BY article";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-1", rdr["article"]);
            Assert.Equal(DBNull.Value, rdr["floor"]);
            Assert.True(rdr.Read());
            Assert.Equal("ART-2", rdr["article"]);
            Assert.Equal(3L, rdr["floor"]);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void Import_MissingOptionalHeader_ColumnIsNull()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Всего" });
        fx.AddRow(2, new object[] { "ART-1", 5 });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", StageColumns.Definitions);

        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM data WHERE shipment IS NULL";
            Assert.Equal(1L, cmd.ExecuteScalar());
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void Import_TrimsTextValues_ArticleWithLeadingAndTrailingSpaces()
    {
        // Регрессия: «F50.0703 », «  F50.0703» и «F50.0703» — один артикул, а не три.
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Всего" });
        fx.AddRow(2, new object[] { "F50.0703 ", 10 });
        fx.AddRow(3, new object[] { "  F50.0703", 20 });
        fx.AddRow(4, new object[] { "F50.0703", 30 });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", StageColumns.Definitions);

        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT article FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("F50.0703", rdr["article"]);
            Assert.False(rdr.Read());
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    private sealed class XlsxFx : IDisposable
    {
        private readonly XLWorkbook _wb;
        private string _path;

        public XlsxFx()
        {
            _wb = new XLWorkbook();
            _wb.AddWorksheet("Лист1");
        }

        public void AddRow(int row, string[] headers)
            => AddRow(row, headers.Cast<object>().ToArray());

        public void AddRow(int row, object[] values)
        {
            var ws = _wb.Worksheet("Лист1");
            for (int i = 0; i < values.Length; i++)
                SetCell(ws.Cell(row, i + 1), values[i]);
        }

        private static void SetCell(ClosedXML.Excel.IXLCell cell, object value)
        {
            switch (value)
            {
                case string s: cell.Value = s; break;
                case double d: cell.Value = d; break;
                case int i: cell.Value = i; break;
                default: cell.Value = value?.ToString() ?? ""; break;
            }
        }

        public string Save()
        {
            _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"amber_import_{Guid.NewGuid():N}.xlsx");
            _wb.SaveAs(_path);
            return _path;
        }

        public void Dispose()
        {
            _wb.Dispose();
            if (_path != null && File.Exists(_path)) File.Delete(_path);
        }
    }
}
