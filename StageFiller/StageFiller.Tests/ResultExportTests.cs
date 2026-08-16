using System.Data;
using System.IO;
using Amber.Shared.Services;
using ClosedXML.Excel;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Экспорт результата: строки 1-2 — имя набора фильтров и полная формула,
/// строка 3 пустая, с 4-й — таблица с заголовком и автофильтром.
/// </summary>
public class ResultExportTests
{
    [Fact]
    public void Export_WritesCaptionThenEmptyRowThenData()
    {
        var dt = new DataTable();
        dt.Columns.Add("Артикул");
        dt.Columns.Add("Наименование");
        dt.Columns.Add("Всего", typeof(double));
        dt.Rows.Add("ART-1", "Деталь 1", 10.0);

        var path = Path.Combine(Path.GetTempPath(), $"res_export_{Path.GetRandomFileName()}.xlsx");
        try
        {
            ResultExport.Export(dt, path, includeCode: true, ruleSetName: "Тип 8", ruleSetFormula: "Тип 8_Площадка (2-13 эт), ст 3-17");

            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            Assert.Equal("Тип 8", ws.Cell(1, 1).GetString());
            Assert.Equal("Тип 8_Площадка (2-13 эт), ст 3-17", ws.Cell(2, 1).GetString());
            Assert.Equal("", ws.Cell(3, 1).GetString());
            Assert.Equal("Артикул", ws.Cell(4, 1).GetString());
            Assert.Equal("Наименование", ws.Cell(4, 2).GetString());
            Assert.Equal("ART-1", ws.Cell(5, 1).GetString());
            Assert.Equal("A4:C5", ws.AutoFilter.Range.RangeAddress.ToString());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Export_WithMultipleRuleSets_WritesFormulaPerLine()
    {
        var dt = new DataTable();
        dt.Columns.Add("Артикул");
        dt.Rows.Add("ART-1");

        var path = Path.Combine(Path.GetTempPath(), $"res_export_{Path.GetRandomFileName()}.xlsx");
        try
        {
            ResultExport.Export(dt, path, includeCode: true,
                ruleSetName: "Тип 8 + Тип 9",
                ruleSetFormula: "Тип 8_Площадка (2-13 эт), ст 3-17\nТип 9_Ограждение (1-5 эт), ст 6-9");

            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            Assert.Equal("Тип 8_Площадка (2-13 эт), ст 3-17\nТип 9_Ограждение (1-5 эт), ст 6-9", ws.Cell(2, 1).GetString());
            Assert.True(ws.Cell(2, 1).Style.Alignment.WrapText);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Export_WithoutRuleSet_WritesEmptyCaption()
    {
        var dt = new DataTable();
        dt.Columns.Add("Артикул");
        dt.Rows.Add("ART-1");

        var path = Path.Combine(Path.GetTempPath(), $"res_export_{Path.GetRandomFileName()}.xlsx");
        try
        {
            ResultExport.Export(dt, path, includeCode: true);

            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            Assert.Equal("", ws.Cell(1, 1).GetString());
            Assert.Equal("", ws.Cell(2, 1).GetString());
            Assert.Equal("", ws.Cell(3, 1).GetString());
            Assert.Equal("Артикул", ws.Cell(4, 1).GetString());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
