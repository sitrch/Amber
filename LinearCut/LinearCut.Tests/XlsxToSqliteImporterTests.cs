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
/// Правило методологии (порт из StageFiller): правильность импорта xlsx → SQLite
/// для схемы LinearCut (LinearCutColumns). Маппинг колонок идёт по заголовку
/// (а не по позиции), типы сохраняются, нечисловое значение в числовой колонке → NULL.
/// </summary>
public class XlsxToSqliteImporterTests
{
    [Fact]
    public void Import_MapsColumnsByHeader_RegardlessOfOrder()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Количество", "Наименование", "Этаж", "Плоскость", "Код заказа", "Отгрузка" });
        fx.AddRow(2, new object[] { "ART-9", 12.5, "Наименование 9", 3, "A1", "C9", "Отгрузка-9" });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", LinearCutColumns.Definitions);

        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, name, qty, floor, plane, code, shipment FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-9", rdr["article"]);
            Assert.Equal("Наименование 9", rdr["name"]);
            Assert.Equal(12.5, (double)rdr["qty"]);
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

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", LinearCutColumns.Definitions);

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
        fx.AddRow(1, headers: new[] { "Артикул", "Количество" });
        fx.AddRow(2, new object[] { "ART-1", 5 });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", LinearCutColumns.Definitions);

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
    public void Import_QtyAndLengthAreReal_AnglesAreText()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Длина", "Количество", "Левый угол", "Правый угол" });
        fx.AddRow(2, new object[] { "ART-1", 3000.5, 4, "90", "45" });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", LinearCutColumns.Definitions);

        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT length, qty, left_angle, right_angle FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal(3000.5, (double)rdr["length"]);
            Assert.Equal(4.0, (double)rdr["qty"]);
            Assert.Equal("90", rdr["left_angle"]);
            Assert.Equal("45", rdr["right_angle"]);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void Import_TrimsTextValues_ArticleWithSpaces()
    {
        // Регрессия: «F50.0703 », «  F50.0703» и «F50.0703» не должны попасть в БД как три артикула —
        // текст нормализуется (Trim) при импорте.
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Длина", "Количество" });
        fx.AddRow(2, new object[] { "F50.0703 ", 1000, 1 });
        fx.AddRow(3, new object[] { "  F50.0703", 2000, 2 });
        fx.AddRow(4, new object[] { "F50.0703", 3000, 3 });
        var xlsxPath = fx.Save();

        var dbPath = XlsxToSqliteImporter.Import(xlsxPath, "Лист1", LinearCutColumns.Definitions);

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

    // --- Матчинг колонок: какие def-колонки реально есть в источнике (без синтетических/пустых) ---

    [Fact]
    public void MatchedSqlNames_ReturnsOnlyColumnsPresentInXlsx()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Наименование", "Длина", "Количество", "Цвет" });
        fx.AddRow(2, new object[] { "ART-1", "Название 1", 1000, 5, "RAL9016" });
        var xlsxPath = fx.Save();

        var matched = XlsxToSqliteImporter.MatchedSqlNames(
            File.ReadAllBytes(xlsxPath), "Лист1", LinearCutColumns.Definitions);

        Assert.Contains("article", matched);
        Assert.Contains("name", matched);
        Assert.Contains("length", matched);
        Assert.Contains("qty", matched);
        Assert.Contains("color", matched);
        Assert.DoesNotContain("plane", matched);
        Assert.DoesNotContain("floor", matched);
        Assert.DoesNotContain("rack", matched);
        Assert.DoesNotContain("placement", matched);
        Assert.DoesNotContain("set_name", matched);
        Assert.DoesNotContain("left_angle", matched);
        Assert.DoesNotContain("right_angle", matched);
        Assert.DoesNotContain("code", matched);
        Assert.DoesNotContain("shipment", matched);
    }

    [Fact]
    public void MatchedSqlNames_RespectsHeaderOverrides()
    {
        using var fx = new XlsxFx();
        fx.AddRow(1, headers: new[] { "Артикул", "Длина профиля", "Количество" });
        fx.AddRow(2, new object[] { "ART-1", 1000, 5 });
        var xlsxPath = fx.Save();

        var overrides = new Dictionary<string, string> { ["length"] = "Длина профиля" };
        var matched = XlsxToSqliteImporter.MatchedSqlNames(
            File.ReadAllBytes(xlsxPath), "Лист1", LinearCutColumns.Definitions, overrides);

        Assert.Contains("length", matched);
        Assert.DoesNotContain("name", matched);
    }

    [Fact]
    public void PresentSqlNames_ReturnsColumnsOfExternalDbSourceTable()
    {
        var dbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"present_{Guid.NewGuid():N}.sqlite");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE \"Спецификации\" (\"Артикул\" TEXT, \"Длина\" REAL, \"Цвет\" TEXT)";
            cmd.ExecuteNonQuery();
        }

        try
        {
            var present = XlsxToSqliteImporter.PresentSqlNames(dbPath, LinearCutColumns.Definitions, "Спецификации");
            Assert.Contains("article", present);
            Assert.Contains("length", present);
            Assert.Contains("color", present);
            Assert.DoesNotContain("qty", present);
            Assert.DoesNotContain("plane", present);
            Assert.DoesNotContain("name", present);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_RenamesMatchingColumns_KeepsSourceTable()
    {
        var dbPath = CreateExternalDb(
            new[] { "Артикул", "Длина", "Количество" },
            new[] { new object[] { "ART-1", 3000.5, 4 }, new object[] { "ART-2", 1200.0, 7 } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации");

            var cols = XlsxToSqliteImporter.DataColumns(dbPath);
            Assert.Equal(3, cols.Count);
            Assert.Contains("article", cols);
            Assert.Contains("length", cols);
            Assert.Contains("qty", cols);
            Assert.DoesNotContain("plane", cols);
            Assert.DoesNotContain("floor", cols);
            Assert.DoesNotContain("rack", cols);
            Assert.DoesNotContain("placement", cols);
            Assert.DoesNotContain("set_name", cols);
            Assert.DoesNotContain("name", cols);
            Assert.DoesNotContain("left_angle", cols);
            Assert.DoesNotContain("right_angle", cols);
            Assert.DoesNotContain("color", cols);
            Assert.DoesNotContain("code", cols);
            Assert.DoesNotContain("shipment", cols);

            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, length, qty FROM data ORDER BY article";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-1", rdr["article"]);
            Assert.Equal(3000.5, (double)rdr["length"]);
            Assert.Equal(4.0, (double)rdr["qty"]);
            Assert.True(rdr.Read());
            Assert.Equal("ART-2", rdr["article"]);

            using var check = conn.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Спецификации'";
            Assert.Equal(1L, check.ExecuteScalar());
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_TrimsTextColumns_LeadingAndTrailingSpaces()
    {
        // Регрессия: внешняя .sqlite не проходит через Trim импортёра — view тримит текстовые
        // колонки (ведущие и хвостовые пробелы), иначе «F50.0703» и «  F50.0703 » были бы двумя
        // артикулами, а «Раскрой»/«Раскрой » — двумя группами. Числовые колонки не трогаются.
        var dbPath = CreateExternalDb(
            new[] { "Артикул", "Длина", "Количество", "Группа" },
            new[]
            {
                new object[] { "F50.0703 ", 1000, 1, "Раскрой" },
                new object[] { "  F50.0703", 2000, 2, "Раскрой " },
            });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации");

            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT article, \"Группа\" FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("F50.0703", rdr["article"]);
            Assert.Equal("Раскрой", rdr["Группа"]);
            Assert.False(rdr.Read());

            using var len = conn.CreateCommand();
            len.CommandText = "SELECT SUM(length) FROM data";
            Assert.Equal(3000.0, (double)len.ExecuteScalar());
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_DoesNotAddMissingOptionalColumns()
    {
        var dbPath = CreateExternalDb(
            new[] { "Артикул", "Длина" },
            new[] { new object[] { "ART-1", 1000.0 } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации");

            var cols = XlsxToSqliteImporter.DataColumns(dbPath);
            Assert.Equal(2, cols.Count);
            Assert.Contains("article", cols);
            Assert.Contains("length", cols);
            Assert.DoesNotContain("qty", cols);
            Assert.DoesNotContain("shipment", cols);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_ViewColumnCount_EqualsSourceTableColumnCount()
    {
        var headers = new[] { "Артикул", "Длина", "Количество", "Группа", "Источник", "Заполнения ширина", "Отгрузка" };
        var dbPath = CreateExternalDb(
            headers,
            new[] { new object[] { "ART-1", 3000.5, 4, "ПД", "Эксель", 60.0, "Отгрузка-1" } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации");

            var viewCols = XlsxToSqliteImporter.DataColumns(dbPath);

            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA table_info(\"Спецификации\")";
            int tableColCount = 0;
            using (var rdr = pragma.ExecuteReader())
                while (rdr.Read()) tableColCount++;

            Assert.Equal(headers.Length, tableColCount);
            Assert.Equal(tableColCount, viewCols.Count);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void Preview_ColumnCount_EqualsSourceTableColumnCount()
    {
        // Предпросмотр (таблица-превью) должен показывать все колонки источника,
        // включая несловарные (Группа, Источник, Заполнения ширина).
        var headers = new[] { "Артикул", "Длина", "Количество", "Группа", "Источник", "Заполнения ширина", "Отгрузка" };
        var dbPath = CreateExternalDb(
            headers,
            new[] { new object[] { "ART-1", 3000.5, 4, "ПД", "Эксель", 60.0, "Отгрузка-1" } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации",
                viewName: LinearCutColumns.ViewName);

            var cols = XlsxToSqliteImporter.OrderedColumns(dbPath, LinearCutColumns.ViewName);
            var preview = LinearCut.Services.CutDataQuery.Preview(dbPath, 50, null, cols);

            Assert.Equal(headers.Length, preview.Columns.Count);
            var names = preview.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName).ToList();
            Assert.Contains("Артикул", names);
            Assert.Contains("Длина", names);
            Assert.Contains("Количество", names);
            Assert.Contains("Группа", names);
            Assert.Contains("Источник", names);
            Assert.Contains("Заполнения ширина", names);
            Assert.Contains("Отгрузка", names);
            Assert.Single(preview.Rows);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_KeepsColumnsNotInDictionary()
    {
        var dbPath = CreateExternalDb(
            new[] { "Артикул", "Длина", "Группа" },
            new[] { new object[] { "ART-1", 2500.0, "ПД" } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации");

            var cols = XlsxToSqliteImporter.DataColumns(dbPath);
            Assert.Equal(3, cols.Count);
            Assert.Contains("article", cols);
            Assert.Contains("length", cols);
            Assert.Contains("Группа", cols);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_NoMatchingColumns_KeepsAllColumnsUnderOwnNames()
    {
        var dbPath = CreateExternalDb(
            new[] { "Foo", "Bar" },
            new[] { new object[] { "x", "y" } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации");

            var cols = XlsxToSqliteImporter.DataColumns(dbPath);
            Assert.Equal(2, cols.Count);
            Assert.Contains("Foo", cols);
            Assert.Contains("Bar", cols);

            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT \"Foo\", \"Bar\" FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("x", rdr["Foo"]);
            Assert.Equal("y", rdr["Bar"]);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    [Fact]
    public void EnsureDataView_ThenDataColumns_FeedsGuard()
    {
        var dbPath = CreateExternalDb(
            new[] { "Артикул", "Длина", "Цвет" },
            new[] { new object[] { "ART-1", 2500.0, "серый" } });

        try
        {
            XlsxToSqliteImporter.EnsureDataView(dbPath, LinearCutColumns.Definitions, "Спецификации",
                viewName: LinearCutColumns.ViewName);

            var present = XlsxToSqliteImporter.DataColumns(dbPath, LinearCutColumns.ViewName); // повторное открытие подготовленной БД
            Assert.Equal(3, present.Count);

            var dt = LinearCut.Services.CutDataQuery.ExecuteWithoutRules(dbPath, null, present);
            Assert.Equal(3, dt.Columns.Count);
            Assert.Contains("Артикул", dt.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName));
            Assert.Contains("Длина", dt.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName));
            Assert.DoesNotContain("Плоскость", dt.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName));
            Assert.Empty(LinearCut.Services.ColumnPresenceGuard.FindSyntheticDefColumns(dt, null, present));
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(dbPath);
        }
    }

    // ponytail: external DB with def-типами колонок (TEXT для неизвестных заголовков)
    private static string CreateExternalDb(string[] headers, object[][] rows)
    {
        var dbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ext_{Guid.NewGuid():N}.sqlite");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            var typeByHeader = headers.ToDictionary(
                h => h,
                h => LinearCutColumns.Definitions.FirstOrDefault(d => d.Header == h)?.SqlType ?? "TEXT");
            var colDefs = string.Join(", ", headers.Select(h => $"\"{h}\" {typeByHeader[h]}"));
            using var create = conn.CreateCommand();
            create.CommandText = $"CREATE TABLE \"Спецификации\" ({colDefs})";
            create.ExecuteNonQuery();
            foreach (var r in rows)
            {
                using var ins = conn.CreateCommand();
                ins.CommandText =
                    $"INSERT INTO \"Спецификации\" VALUES ({string.Join(", ", headers.Select((_, i) => $"@p{i}"))})";
                for (int i = 0; i < headers.Length; i++)
                    ins.Parameters.AddWithValue($"@p{i}", r[i]);
                ins.ExecuteNonQuery();
            }
        }
        return dbPath;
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
