using System.Data;
using System.IO;
using ClosedXML.Excel;

namespace Amber.Shared.Services;

public static class ExcelService
{
    public static DataTable ReadSheet(byte[] fileBytes, string sheetName)
    {
        using var ms = new MemoryStream(fileBytes, 0, fileBytes.Length, writable: false);
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(sheetName);

        var table = new DataTable();
        var firstRow = ws.FirstRowUsed();
        if (firstRow == null) return table;

        foreach (var cell in firstRow.CellsUsed())
            table.Columns.Add(cell.GetString().Trim());

        foreach (var row in ws.RangeUsed().RowsUsed().Skip(1))
        {
            var dr = table.NewRow();
            for (int i = 0; i < table.Columns.Count; i++)
                dr[i] = row.Cell(i + 1).IsEmpty() ? null : row.Cell(i + 1).GetFormattedString().Trim();
            table.Rows.Add(dr);
        }

        return table;
    }

    public static bool IsFileLocked(string filePath)
    {
        try
        {
            using var fs = File.Open(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
    }
}
