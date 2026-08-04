using System.Data;
using System.IO;
using ClosedXML.Excel;

namespace Amber.Shared.Services;

// ponytail: result is small (grouped), ClosedXML is fine here.
public static class ResultExport
{
    public static void Export(DataTable result, string filePath, bool includeCode)
    {
        var dt = result;
        if (!includeCode && dt.Columns.Contains("Код заказа"))
        {
            dt = result.DefaultView.ToTable(false, "Артикул", "Наименование", "Всего");
        }

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Результат");
        for (int c = 0; c < dt.Columns.Count; c++)
            ws.Cell(1, c + 1).Value = dt.Columns[c].ColumnName;
        ws.Cell(2, 1).InsertData(dt);

        var header = ws.Row(1);
        header.Style.Fill.BackgroundColor = XLColor.LightGray;
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Font.Bold = true;

        ws.Columns().AdjustToContents();
        wb.SaveAs(filePath);
    }
}
