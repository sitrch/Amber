using System.Collections.Generic;
using System.Data;
using System.Linq;
using LinearCut.Controls;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Тесты формирования «Списка деталей» (ExportControl.BuildDetailsTable).
/// </summary>
public class DetailsExportTests
{
    private static Dictionary<string, List<string>> Roles(params (string Role, string Col)[] pairs)
        => pairs.GroupBy(p => p.Role).ToDictionary(g => g.Key, g => g.Select(p => p.Col).ToList());

    [Fact]
    public void IncludesOnlyRoleAssignedColumns_WithRoleHeaders()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Назв", typeof(string));
        dt.Columns.Add("L", typeof(double));
        dt.Columns.Add("Кол", typeof(int));
        dt.Columns.Add("Ширина", typeof(double));
        dt.Rows.Add("A-1", "Окно", 1200.0, 2, 800.0);
        dt.Rows.Add("A-1", "Окно", 800.0, 1, 600.0);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Назв"), ("IsVal", "L"), ("IsQty", "Кол")),
            new HashSet<string> { "A-1" });

        Assert.Equal(
            new[] { "Артикул", "Наименование", "Длина", "Количество" },
            table.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("Окно", table.Rows[0]["Наименование"]);
        Assert.Equal("800", table.Rows[0]["Длина"].ToString());
    }

    [Fact]
    public void ColumnWithoutAssignedRole_IsNotIncluded()
    {
        var dt = new DataTable();
        dt.Columns.Add("Артикул", typeof(string));
        dt.Columns.Add("Наименование", typeof(string));
        dt.Columns.Add("Длина", typeof(double));
        dt.Columns.Add("Ширина", typeof(double));
        dt.Rows.Add("X", "Изделие", 500.0, 300.0);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Артикул"), ("IsName", "Наименование"), ("IsVal", "Длина")),
            new HashSet<string> { "X" });

        Assert.Equal(
            new[] { "Артикул", "Наименование", "Длина" },
            table.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.Single(table.Rows);
        Assert.Equal("X", table.Rows[0]["Артикул"]);
    }

    [Fact]
    public void EmptyRoleColumn_IsOmitted()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Наименование", typeof(string));
        dt.Columns.Add("Длина", typeof(double));
        dt.Columns.Add("Цвет", typeof(string));
        dt.Rows.Add("A-1", "Окно", 1200.0, DBNull.Value);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Наименование"), ("IsVal", "Длина"), ("IsColor", "Цвет")),
            new HashSet<string> { "A-1" });

        Assert.Equal(
            new[] { "Артикул", "Наименование", "Длина" },
            table.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
    }

    [Fact]
    public void SortsByLengthAscending_WithinArticle()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Наименование", typeof(string));
        dt.Columns.Add("L", typeof(double));
        dt.Rows.Add("A-1", "Окно", 1200.0);
        dt.Rows.Add("A-1", "Окно", 800.0);
        dt.Rows.Add("A-1", "Окно", 1000.0);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Наименование"), ("IsVal", "L")),
            new HashSet<string> { "A-1" });

        Assert.Equal(
            new[] { 800.0, 1000.0, 1200.0 },
            table.Rows.Cast<DataRow>().Select(r => double.Parse(r["Длина"].ToString())));
    }

    [Fact]
    public void SortKeepsArticleGroups_OrderedByLengthInside()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Наименование", typeof(string));
        dt.Columns.Add("L", typeof(double));
        dt.Rows.Add("A-1", "Окно", 2000.0);
        dt.Rows.Add("B-2", "Дверь", 500.0);
        dt.Rows.Add("A-1", "Окно", 1200.0);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Наименование"), ("IsVal", "L")),
            new HashSet<string> { "A-1", "B-2" });

        var rows = table.Rows.Cast<DataRow>()
            .Select(r => (article: r["Артикул"].ToString(), length: double.Parse(r["Длина"].ToString())));

        Assert.Equal(new[] { "A-1", "A-1", "B-2" }, rows.Select(r => r.article));
        Assert.Equal(1200.0, rows.First().length);
        Assert.Equal(500.0, rows.Last().length);
    }

    [Fact]
    public void EmptySelection_ReturnsNoRows()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Наименование", typeof(string));
        dt.Columns.Add("Длина", typeof(double));
        dt.Rows.Add("A-1", "Окно", 1200.0);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Наименование"), ("IsVal", "Длина")),
            new HashSet<string> { "B-2" });

        Assert.Empty(table.Rows);
    }

    [Fact]
    public void NumericRoles_AreStoredAsNumbers()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Назв", typeof(string));
        dt.Columns.Add("L", typeof(double));
        dt.Columns.Add("Кол", typeof(int));
        dt.Rows.Add("A-1", "Окно", 322233.0, 2);

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Назв"), ("IsVal", "L"), ("IsQty", "Кол")),
            new HashSet<string> { "A-1" });

        Assert.IsType<double>(table.Rows[0]["Длина"]);
        Assert.Equal(322233.0, (double)table.Rows[0]["Длина"]);
        Assert.IsType<double>(table.Rows[0]["Количество"]);
        Assert.IsType<string>(table.Rows[0]["Артикул"]);
    }

    [Fact]
    public void NonNumericValue_InNumericRole_StaysText()
    {
        var dt = new DataTable();
        dt.Columns.Add("Шифр", typeof(string));
        dt.Columns.Add("Назв", typeof(string));
        dt.Columns.Add("L", typeof(string));
        dt.Rows.Add("A-1", "Окно", "по запросу");

        var table = ExportControl.BuildDetailsTable(
            dt,
            Roles(("IsKey", "Шифр"), ("IsName", "Назв"), ("IsVal", "L")),
            new HashSet<string> { "A-1" });

        Assert.IsType<string>(table.Rows[0]["Длина"]);
    }

    [Fact]
    public void FileName_UsesRuleSetNameAndDate()
    {
        var name = ExportControl.BuildDetailsFileName("Тип 8", "Объект", new System.DateTime(2026, 8, 8));
        Assert.Equal("Список деталей_Тип 8_2026.08.08.xlsx", name);
    }

    [Fact]
    public void FileName_FallsBackToObjectName_WhenNoRuleSet()
    {
        var name = ExportControl.BuildDetailsFileName(null, "Объект", new System.DateTime(2026, 8, 8));
        Assert.Equal("Список деталей_Объект_2026.08.08.xlsx", name);
    }

    [Fact]
    public void FileName_StripsInvalidChars()
    {
        var name = ExportControl.BuildDetailsFileName("Тип: 8/9", null, new System.DateTime(2026, 8, 8));
        Assert.Equal("Список деталей_Тип 89_2026.08.08.xlsx", name);
    }

    [Fact]
    public void FileName_UsesRuleSetName_WhenObjectNameEmpty()
    {
        var name = ExportControl.BuildDetailsFileName("Тип 8", null, new System.DateTime(2026, 8, 8));
        Assert.Equal("Список деталей_Тип 8_2026.08.08.xlsx", name);
    }

    [Fact]
    public void ResolveObjectName_UsesRuleSetName_WhenObjectEmpty()
    {
        Assert.Equal("Тип 8", ExportControl.ResolveObjectName("", "Тип 8"));
        Assert.Equal("Тип 8", ExportControl.ResolveObjectName(null, "Тип 8"));
        Assert.Equal("Тип 8", ExportControl.ResolveObjectName("  ", "Тип 8"));
    }

    [Fact]
    public void ResolveObjectName_KeepsObjectName_WhenProvided()
    {
        Assert.Equal("Объект", ExportControl.ResolveObjectName("Объект", "Тип 8"));
        Assert.Equal("Объект", ExportControl.ResolveObjectName("Объект", null));
        Assert.Null(ExportControl.ResolveObjectName(null, null));
    }

    [Fact]
    public void BuildRuleSetLine_FormatsNameAndFormula()
    {
        var line = ExportControl.BuildRuleSetLine("Тип 8", "Тип 8_Площадка (2-13 эт), ст 3-17");
        Assert.Equal("Тип 8_Площадка (2-13 эт), ст 3-17", line);
    }

    [Fact]
    public void BuildRuleSetLine_ReturnsFormula_WhenPresent()
    {
        Assert.Equal("формула", ExportControl.BuildRuleSetLine(null, "формула"));
        Assert.Equal("формула", ExportControl.BuildRuleSetLine("имя", "формула"));
        Assert.Equal("формула", ExportControl.BuildRuleSetLine("", "формула"));
    }

    [Fact]
    public void BuildRuleSetLine_ReturnsNull_WhenFormulaEmpty()
    {
        Assert.Null(ExportControl.BuildRuleSetLine("имя", null));
        Assert.Null(ExportControl.BuildRuleSetLine("имя", ""));
    }
}
