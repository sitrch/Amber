using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using Amber.Shared.Models;
using Microsoft.Data.Sqlite;

namespace Amber.Shared.Services;

// ponytail: streams xlsx via raw XmlReader (proven in XlsxFastReader) → SQLite bulk insert.
// Column set is parameterized via ColumnDef[].
public static class XlsxToSqliteImporter
{
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static string[] RequiredHeaders(ColumnDef[] defs) =>
        defs.Where(d => d.Required).Select(d => d.Header).ToArray();

    public static List<string> GetMissingColumns(byte[] bytes, string sheetName, ColumnDef[] defs)
    {
        var headers = XlsxFastReader.GetHeaders(bytes, sheetName);
        var found = new HashSet<string>(headers, StringComparer.Ordinal);
        return defs.Where(d => d.Required && !found.Contains(d.Header))
                   .Select(d => d.Header)
                   .ToList();
    }

    // ponytail: which def columns the xlsx actually has (by header) — lets the caller
    // SELECT only real columns instead of empty synthetic ones.
    public static HashSet<string> MatchedSqlNames(byte[] bytes, string sheetName, ColumnDef[] defs,
        Dictionary<string, string> headerOverrides = null)
    {
        var headers = XlsxFastReader.GetHeaders(bytes, sheetName);
        var found = new HashSet<string>(headers.Select(h => h?.Trim() ?? ""), StringComparer.Ordinal);
        return defs.Where(d => found.Contains(EffectiveHeader(d, headerOverrides)))
                   .Select(d => d.SqlName)
                   .ToHashSet(StringComparer.Ordinal);
    }

    // ponytail: which def columns an external DB's source table actually has.
    public static HashSet<string> PresentSqlNames(string dbPath, ColumnDef[] defs, string sourceTable)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        var srcCols = new HashSet<string>(StringComparer.Ordinal);
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA table_info(\"{sourceTable}\")";
            using var rdr = pragma.ExecuteReader();
            while (rdr.Read())
                srcCols.Add(rdr.GetString(1));
        }
        return defs.Where(d => srcCols.Contains(d.Header))
                   .Select(d => d.SqlName)
                   .ToHashSet(StringComparer.Ordinal);
    }

    private static string EffectiveHeader(ColumnDef def, Dictionary<string, string> headerOverrides)
        => headerOverrides != null
            && headerOverrides.TryGetValue(def.SqlName, out var oh)
            && !string.IsNullOrWhiteSpace(oh) ? oh : def.Header;

    public static string Import(string xlsxPath, string sheetName, ColumnDef[] defs,
        IProgress<int> progress = null, CancellationToken ct = default,
        Action<ColumnDef, string, int> onNonNumericValue = null,
        Dictionary<string, string> headerOverrides = null,
        string tableName = "data")
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"amber_{Guid.NewGuid():N}.sqlite");

        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        Exec(conn, "PRAGMA journal_mode = WAL;");
        Exec(conn, "PRAGMA synchronous = NORMAL;");

        var colDefs = string.Join(", ", defs.Select(d => $"{d.SqlName} {d.SqlType}"));
        Exec(conn, $"CREATE TABLE {Q(tableName)} ({colDefs});");

        using var cmd = conn.CreateCommand();
        var colNames = string.Join(",", defs.Select(d => d.SqlName));
        var paramNames = string.Join(",", defs.Select((_, i) => $"@p{i}"));
        cmd.CommandText = $"INSERT INTO {Q(tableName)} ({colNames}) VALUES ({paramNames})";
        for (int i = 0; i < defs.Length; i++)
            cmd.Parameters.Add(new SqliteParameter($"@p{i}", null));

        var bytes = File.ReadAllBytes(xlsxPath);
        using var ms = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

        var sharedStrings = LoadSharedStrings(zip);
        var sheetPath = ResolveSheetPath(zip, sheetName)
            ?? throw new InvalidOperationException($"Лист «{sheetName}» не найден.");
        var entry = zip.GetEntry(sheetPath)
            ?? throw new InvalidOperationException($"Лист «{sheetName}» не найден.");

        var colMap = BuildColumnMap(zip, sheetPath, sharedStrings, defs, headerOverrides);
        int rowCount = 0;
        var tx = conn.BeginTransaction();
        cmd.Transaction = tx;

        using (var s = entry.Open())
        using (var reader = XmlReader.Create(s))
        {
            bool headerSkipped = false;
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row") continue;

                using var rowSub = reader.ReadSubtree();
                rowSub.Read();

                if (!headerSkipped) { headerSkipped = true; continue; }

                var vals = ReadDataRow(rowSub, sharedStrings, colMap, defs, onNonNumericValue, rowCount);
                for (int i = 0; i < defs.Length; i++)
                    cmd.Parameters[$"@p{i}"].Value = vals[i] ?? DBNull.Value;
                cmd.ExecuteNonQuery();

                if (++rowCount % 10000 == 0)
                {
                    tx.Commit();
                    tx.Dispose();
                    tx = conn.BeginTransaction();
                    cmd.Transaction = tx;
                    progress?.Report(rowCount);
                }
            }
        }

        tx.Commit();
        progress?.Report(rowCount);
        return dbPath;
    }

    // ponytail: есть ли в исходной таблице колонка (напр. «Группа») — она проходит в view под своим именем
    public static bool SourceHasColumn(string dbPath, string sourceTable, string column)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = $"PRAGMA table_info({Q(sourceTable)})";
        using var rdr = pragma.ExecuteReader();
        while (rdr.Read())
            if (string.Equals(rdr.GetString(1), column, StringComparison.Ordinal)) return true;
        return false;
    }

    // ponytail: true, если объекта `data` (view или таблица от старой конвертации) ещё нет.
    public static bool NeedsDataView(string dbPath, string viewName = "data")
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name=@n";
        cmd.Parameters.Add(new SqliteParameter("@n", viewName));
        return (long)cmd.ExecuteScalar() == 0;
    }

    // ponytail: без конвертации — CREATE VIEW `data` над исходной таблицей.
    // Совпавшие с def заголовки → SqlName; несовпавшие попадают в view под своими именами.
    // Текстовые колонки тримятся в view (ведущие/хвостовые пробелы), как на xlsx-импорте.
    // Исходная таблица не трогается; все обращения идут через view. Идемпотентно.
    // recreate=true — заменить существующий объект `data` (view от другого инструмента
    // с чужой схемой или старую конвертированную таблицу); исходная таблица не трогается.
    public static void EnsureDataView(string dbPath, ColumnDef[] defs, string sourceTable, bool recreate = false,
        string viewName = "data")
    {
        SqliteConnection.ClearAllPools();
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        Exec(conn, "PRAGMA journal_mode = DELETE;");

        using (var check = conn.CreateCommand())
        {
            check.CommandText = "SELECT type FROM sqlite_master WHERE name=@n";
            check.Parameters.Add(new SqliteParameter("@n", viewName));
            var objType = check.ExecuteScalar() as string;
            if (objType != null && !recreate)
            {
                conn.Close();
                SqliteConnection.ClearAllPools();
                return;
            }
            if (objType != null)
                Exec(conn, objType == "view" ? $"DROP VIEW {Q(viewName)};" : $"DROP TABLE {Q(viewName)};");
        }

        var srcCols = new List<string>();
        var srcTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA table_info({Q(sourceTable)})";
            using var rdr = pragma.ExecuteReader();
            while (rdr.Read())
            {
                var col = rdr.GetString(1);
                srcCols.Add(col);
                srcTypes[col] = rdr.GetString(2).ToUpperInvariant();
            }
        }
        if (srcCols.Count == 0)
            throw new InvalidOperationException($"Таблица «{sourceTable}» не найдена.");

        var rename = defs.Where(d => srcCols.Contains(d.Header))
                         .ToDictionary(d => d.Header, d => d.SqlName);
        string ColName(string c) => rename.TryGetValue(c, out var s) ? s : c;

        // ponytail: текстовые колонки тримим прямо в view (ведущие/хвостовые пробелы). Внешняя .sqlite
        // не проходит через Trim импортёра, иначе «F50.0703» и «  F50.0703 » стали бы двумя ключами.
        bool IsText(string c) =>
            rename.ContainsKey(c)
                ? defs.First(d => d.Header == c).SqlType == "TEXT"
                : srcTypes.TryGetValue(c, out var t) && t.Contains("TEXT");
        string ColExpr(string c) => IsText(c) ? $"TRIM({Q(c)})" : Q(c);

        var selectCols = string.Join(", ", srcCols.Select(c => $"{ColExpr(c)} AS {Q(ColName(c))}"));
        Exec(conn, $"CREATE VIEW {Q(viewName)} AS SELECT {selectCols} FROM {Q(sourceTable)};");
        conn.Close();
        SqliteConnection.ClearAllPools();
    }

    // ponytail: реальные колонки представления/таблицы `data` — источник истины для подготовленных БД
    public static List<string> OrderedColumns(string dbPath, string tableName = "data")
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        var cols = new List<string>();
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA table_info({Q(tableName)})";
            using var rdr = pragma.ExecuteReader();
            while (rdr.Read())
                cols.Add(rdr.GetString(1));
        }
        return cols;
    }

    public static HashSet<string> DataColumns(string dbPath, string tableName = "data")
        => new(OrderedColumns(dbPath, tableName), StringComparer.Ordinal);

    public static bool HasRequiredColumns(string dbPath, ColumnDef[] defs, string tableName = "data")
    {
        var present = DataColumns(dbPath, tableName);
        return defs.Where(d => d.Required).All(d => present.Contains(d.SqlName));
    }

    public static void CleanupDb(string dbPath)
    {
        if (string.IsNullOrEmpty(dbPath)) return;
        try
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) File.Delete(dbPath);
            foreach (var ext in new[] { "-wal", "-shm" })
            {
                var f = dbPath + ext;
                if (File.Exists(f)) File.Delete(f);
            }
        }
        catch { }
    }

    private static Dictionary<int, int> BuildColumnMap(ZipArchive zip, string sheetPath,
        string[] sharedStrings, ColumnDef[] defs, Dictionary<string, string> headerOverrides = null)
    {
        var map = new Dictionary<int, int>();
        var entry = zip.GetEntry(sheetPath);
        if (entry == null) return map;

        using var s = entry.Open();
        using var reader = XmlReader.Create(s);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row") continue;
            using var rowSub = reader.ReadSubtree();
            rowSub.Read();
            int seq = 0;
            while (rowSub.Read())
            {
                if (rowSub.NodeType != XmlNodeType.Element || rowSub.LocalName != "c") continue;
                string cellRef = rowSub.GetAttribute("r");
                string type = rowSub.GetAttribute("t");
                int col = ColIndex(cellRef, seq++);
                string value = ReadCellValue(rowSub, type, sharedStrings);
                for (int i = 0; i < defs.Length; i++)
                {
                    if (string.Equals(value?.Trim(), EffectiveHeader(defs[i], headerOverrides), StringComparison.Ordinal))
                    {
                        map[col] = i;
                        break;
                    }
                }
            }
            break;
        }
        return map;
    }

    private static object[] ReadDataRow(XmlReader rowSub, string[] sharedStrings,
        Dictionary<int, int> colMap, ColumnDef[] defs,
        Action<ColumnDef, string, int> onNonNumericValue = null, int rowIndex = 0)
    {
        var vals = new object[defs.Length];
        int seq = 0;
        while (rowSub.Read())
        {
            if (rowSub.NodeType != XmlNodeType.Element || rowSub.LocalName != "c") continue;
            string cellRef = rowSub.GetAttribute("r");
            string type = rowSub.GetAttribute("t");
            int col = ColIndex(cellRef, seq++);
            if (!colMap.TryGetValue(col, out int target)) continue;

            string value = ReadCellValue(rowSub, type, sharedStrings);
            vals[target] = Convert(value, defs[target], onNonNumericValue, rowIndex);
        }
        return vals;
    }

    private static object Convert(string value, ColumnDef def,
        Action<ColumnDef, string, int> onNonNumericValue = null, int rowIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return def.SqlType.ToUpperInvariant() switch
        {
            "INTEGER" => double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out double di)
                ? (int)di : FailNumber(def, value, onNonNumericValue, rowIndex),
            "REAL" => double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out double dt)
                ? dt : FailNumber(def, value, onNonNumericValue, rowIndex),
            _ => value.Trim()
        };
    }

    private static object FailNumber(ColumnDef def, string value,
        Action<ColumnDef, string, int> onNonNumericValue, int rowIndex)
    {
        onNonNumericValue?.Invoke(def, value, rowIndex);
        return null;
    }

    private static string ReadCellValue(XmlReader cReader, string type, string[] sharedStrings)
    {
        string raw = null;
        bool isInline = false;
        using (var sub = cReader.ReadSubtree())
        {
            sub.Read();
            while (sub.Read())
            {
                if (sub.NodeType != XmlNodeType.Element) continue;
                if (sub.LocalName == "v") raw = sub.ReadElementContentAsString();
                else if (sub.LocalName == "is") { raw = ReadInlineString(sub); isInline = true; }
            }
        }
        if (raw == null) return string.Empty;
        if (type == "s" && !isInline && int.TryParse(raw, out int idx) && idx >= 0 && idx < sharedStrings.Length)
            return sharedStrings[idx];
        return raw;
    }

    private static string ReadInlineString(XmlReader isReader)
    {
        var sb = new StringBuilder();
        using var sub = isReader.ReadSubtree();
        sub.Read();
        while (sub.Read())
        {
            if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "t")
                sb.Append(sub.ReadElementContentAsString());
        }
        return sb.ToString();
    }

    private static string[] LoadSharedStrings(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry == null) return Array.Empty<string>();
        var list = new List<string>();
        using var s = entry.Open();
        using var reader = XmlReader.Create(s);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") continue;
            var sb = new StringBuilder();
            using (var sub = reader.ReadSubtree())
            {
                sub.Read();
                while (sub.Read())
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "t")
                        sb.Append(sub.ReadElementContentAsString());
                }
            }
            list.Add(sb.ToString());
        }
        return list.ToArray();
    }

    private static string ResolveSheetPath(ZipArchive zip, string sheetName)
    {
        string rid = null;
        var wb = zip.GetEntry("xl/workbook.xml");
        if (wb == null) return null;
        using (var s = wb.Open())
        using (var reader = XmlReader.Create(s))
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "sheet"
                    || reader.GetAttribute("name") != sheetName)
                    continue;
                rid = reader.GetAttribute("id", RelNs) ?? reader.GetAttribute("r:id");
                break;
            }
        }
        if (string.IsNullOrEmpty(rid)) return null;

        string target = null;
        var rels = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (rels == null) return null;
        using (var s = rels.Open())
        using (var reader = XmlReader.Create(s))
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship"
                    || reader.GetAttribute("Id") != rid)
                    continue;
                target = reader.GetAttribute("Target");
                break;
            }
        }
        if (string.IsNullOrEmpty(target)) return null;
        target = target.Replace('\\', '/');
        if (target.StartsWith("/")) return target.TrimStart('/');
        if (target.StartsWith("xl/")) return target;
        return "xl/" + target;
    }

    private static int ColIndex(string cellRef, int fallback)
    {
        if (string.IsNullOrEmpty(cellRef)) return fallback;
        int col = 0; bool any = false;
        foreach (char ch in cellRef)
        {
            if (ch is >= 'A' and <= 'Z') { col = col * 26 + (ch - 'A' + 1); any = true; }
            else if (ch is >= 'a' and <= 'z') { col = col * 26 + (ch - 'a' + 1); any = true; }
            else break;
        }
        return any ? col - 1 : fallback;
    }

    private static string Q(string id) => "\"" + id.Replace("\"", "\"\"") + "\"";

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
