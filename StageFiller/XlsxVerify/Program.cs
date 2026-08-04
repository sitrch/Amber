using System.Globalization;
using Amber.Shared.Models;
using Amber.Shared.Services;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;

// Утилита проверки импорта реального xlsx:
//   dotnet run --project StageFiller/XlsxVerify -- <файл.xlsx> [имя листа]
// Без имени листа перебирает ВСЕ листы файла.
// Для каждого листа импортирует его через тот же XlsxToSqliteImporter,
// что и приложение, и печатает расхождения между тем, что увидел импортёр
// (SQLite), и тем, что видит эталонный читатель ClosedXML.
// Exit code: 0 — всё совпало, 1 — есть расхождения.

if (args.Length == 0)
{
    Console.WriteLine("Использование: XlsxVerify <файл.xlsx> [имя листа]");
    return 2;
}

var xlsxPath = Path.GetFullPath(args[0]);
if (!File.Exists(xlsxPath))
{
    Console.Error.WriteLine($"Файл не найден: {xlsxPath}");
    return 2;
}

byte[] bytes = File.ReadAllBytes(xlsxPath);
var sheets = XlsxFastReader.GetSheetNames(bytes);
if (sheets.Count == 0)
{
    Console.Error.WriteLine("В файле нет листов.");
    return 2;
}

var requested = args.Length > 1 ? args[1] : null;
if (requested != null && !sheets.Contains(requested))
{
    Console.Error.WriteLine($"Лист «{requested}» не найден. Доступны: {string.Join(", ", sheets)}");
    return 2;
}

var targets = requested != null ? new[] { requested } : sheets.ToArray();
var anyMismatch = false;
foreach (var sheet in targets)
    anyMismatch |= CheckSheet(xlsxPath, bytes, sheet) != 0;

return anyMismatch ? 1 : 0;

static int CheckSheet(string xlsxPath, byte[] bytes, string sheet)
{
    var headers = XlsxFastReader.GetHeaders(bytes, sheet);
    if (headers.Count == 0)
    {
        Console.WriteLine($"Лист «{sheet}»: нет заголовков, пропущен.");
        return 0;
    }

    // Все колонки как TEXT — утилита общая, не привязана к StageColumns.
    var defs = headers.Select((h, i) => new ColumnDef(h.Trim(), $"c{i}", "TEXT", Required: false)).ToArray();
    Console.WriteLine($"Лист «{sheet}»: колонок {defs.Length}: {string.Join(" | ", headers)}");

    var db = XlsxToSqliteImporter.Import(xlsxPath, sheet, defs);
    var total = 0;
    var mismatches = 0;
    try
    {
        using var conn = new SqliteConnection($"Data Source={db};Mode=ReadOnly");
        conn.Open();
        var cols = string.Join(",", defs.Select(d => d.SqlName));
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {cols} FROM data";

        using var wb = new XLWorkbook(xlsxPath);
        var ws = wb.Worksheet(sheet);
        var headerCols = defs.Select(d => FindHeaderCol(ws, d.Header)).ToArray();

        using var rdr = cmd.ExecuteReader();
        int rowIndex = 0;
        while (rdr.Read())
        {
            rowIndex++;
            total++;
            for (int c = 0; c < defs.Length; c++)
            {
                var actual = Normalize(rdr.IsDBNull(c) ? null : rdr.GetValue(c).ToString());
                var oracle = OracleCell(ws.Cell(rowIndex + 1, headerCols[c]));
                if (actual != oracle)
                {
                    mismatches++;
                    if (mismatches <= 200)
                        Console.WriteLine($"    строка {rowIndex + 1}, «{defs[c].Header}»: импортёр='{actual ?? "NULL"}'  ClosedXML='{oracle ?? "NULL"}'");
                }
            }
        }
    }
    finally
    {
        XlsxToSqliteImporter.CleanupDb(db);
    }

    Console.WriteLine(mismatches == 0
        ? $"    OK: {total} строк, расхождений нет."
        : $"    ОШИБКА: {mismatches} расхождений в {total} строках.");
    return mismatches == 0 ? 0 : 1;
}

static int FindHeaderCol(IXLWorksheet ws, string header)
{
    foreach (var cell in ws.Row(1).CellsUsed())
        if (cell.GetString().Trim() == header)
            return cell.Address.ColumnNumber;
    return 1;
}

static string? OracleCell(IXLCell cell)
{
    if (cell.IsEmpty()) return null;
    var s = cell.DataType switch
    {
        XLDataType.Number => cell.GetDouble().ToString(CultureInfo.InvariantCulture),
        XLDataType.DateTime => cell.GetDateTime().ToString("O", CultureInfo.InvariantCulture),
        XLDataType.TimeSpan => cell.GetTimeSpan().ToString(),
        XLDataType.Boolean => cell.GetBoolean() ? "TRUE" : "FALSE",
        _ => cell.GetString(),
    };
    return Normalize(s);
}

static string? Normalize(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
