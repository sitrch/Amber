using System.Data;
using System.IO;
using ClosedXML.Excel;

namespace Amber.Shared.Services;

// ponytail: result is small (grouped), ClosedXML is fine here.
public static class ResultExport
{
    public static void Export(DataTable result, string filePath, bool includeCode, string ruleSetName = null, string ruleSetFormula = null)
    {
        var dt = result;
        if (!includeCode && dt.Columns.Contains("Код заказа"))
        {
            dt = result.DefaultView.ToTable(false, "Артикул", "Наименование", "Всего");
        }

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Результат");

        int row = 1;
        ws.Cell(row, 1).Value = ruleSetName ?? "";
        ws.Cell(row, 1).Style.Alignment.WrapText = true;
        row++;
        ws.Cell(row, 1).Value = ruleSetFormula ?? "";
        ws.Cell(row, 1).Style.Alignment.WrapText = true;
        row++;
        row++; // пустая строка

        for (int c = 0; c < dt.Columns.Count; c++)
            ws.Cell(row, c + 1).Value = dt.Columns[c].ColumnName;
        int headerRow = row;
        row++;

        ws.Cell(row, 1).InsertData(dt);
        int lastRow = row + dt.Rows.Count - 1;

        var header = ws.Row(headerRow);
        header.Style.Fill.BackgroundColor = XLColor.LightGray;
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Font.Bold = true;

        ws.Range(headerRow, 1, lastRow, dt.Columns.Count).SetAutoFilter();
        ws.Columns().AdjustToContents();
        wb.SaveAs(filePath);
    }
}
