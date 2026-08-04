using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Amber.Shared.Models;
using Amber.Shared.Services;
using LinearCut.Config;
using Microsoft.Data.Sqlite;

namespace LinearCut.Services;

// ponytail: queries SQLite with shared RuleFilter.BuildWhere, returns DataTable with display headers
public static class CutDataQuery
{
    private static string BuildSelectClause(Dictionary<string, string> headerOverrides = null,
        IEnumerable<string> includedSql = null)
        => LinearCutColumns.BuildSelectClause(headerOverrides, includedSql);

    // ponytail: manual build instead of DataTable.Load — GetSchemaTable() runs per-column
    // "SELECT typeof(col) FROM <table> GROUP BY typeof(col)" (full scans on large DBs, ~14s on 1M rows)
    private static DataTable BuildDataTable(SqliteDataReader rdr, int? limit = null)
    {
        var dt = new DataTable();
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rdr.FieldCount; i++)
        {
            // ponytail: SELECT может вернуть дубли имён (одинаковый display-заголовок после overrides,
            // напр. две колонки «Всего») — DataTable не допускает дублей, переименовываем как DataSet.
            string name = rdr.GetName(i);
            if (string.IsNullOrEmpty(name)) name = $"Column{i + 1}";
            string unique = name;
            for (int k = 1; !used.Add(unique); k++)
                unique = $"{name}{k}";
            dt.Columns.Add(unique, Nullable.GetUnderlyingType(rdr.GetFieldType(i)) ?? rdr.GetFieldType(i));
        }
        var values = new object[rdr.FieldCount];
        int n = 0;
        while (rdr.Read() && (limit == null || n < limit.Value))
        {
            rdr.GetValues(values);
            dt.Rows.Add((object[])values.Clone());
            n++;
        }
        return dt;
    }

    // ponytail: «Группа» проходит в view под своим именем (не def-колонка) → имя в БД всегда «Группа»
    public static string GroupColumnName(string dbPath, IEnumerable<string> includedSql = null)
    {
        var cols = includedSql != null
            ? new HashSet<string>(includedSql, StringComparer.Ordinal)
            : XlsxToSqliteImporter.DataColumns(dbPath, LinearCutColumns.ViewName);
        return cols.Contains("Группа") ? "Группа" : null;
    }

    public static List<string> DistinctGroups(string dbPath, string groupColumn)
    {
        if (string.IsNullOrEmpty(groupColumn)) return new List<string>();
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT DISTINCT {Q(groupColumn)} FROM {Dv} WHERE {Q(groupColumn)} IS NOT NULL AND TRIM({Q(groupColumn)}) != '' ORDER BY {Q(groupColumn)}";
        var result = new List<string>();
        using var rdr = cmd.ExecuteReader();
        while (rdr.Read())
            result.Add(rdr[0]?.ToString()?.Trim() ?? "");
        return result;
    }

    // ponytail: null group → фильтрации нет, все данные
    private static (string Where, List<SqliteParameter> Parms) GroupFilter(string groupColumn, string group)
    {
        if (string.IsNullOrEmpty(groupColumn) || string.IsNullOrEmpty(group)) return (null, new List<SqliteParameter>());
        var p = new SqliteParameter("@grp", group.Trim());
        return ($"{Q(groupColumn)} = @grp", new List<SqliteParameter> { p });
    }

    private static string Q(string id) => "\"" + id.Replace("\"", "\"\"") + "\"";
    private static string Dv => Q(LinearCutColumns.ViewName);

    public static DataTable ExecuteWithoutRules(string dbPath,
        Dictionary<string, string> headerOverrides = null, IEnumerable<string> includedSql = null,
        string groupColumn = null, string groupFilter = null)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        // ponytail: qty not present in source → no WHERE (avoid "no such column")
        var conds = new List<string>();
        if (includedSql == null || includedSql.Contains("qty"))
            conds.Add("qty IS NOT NULL");
        var (gWhere, gParms) = GroupFilter(groupColumn, groupFilter);
        if (gWhere != null) conds.Add(gWhere);
        cmd.CommandText = $"{BuildSelectClause(headerOverrides, includedSql)} FROM {Dv}" +
            (conds.Count > 0 ? " WHERE " + string.Join(" AND ", conds) : "");
        foreach (var p in gParms)
            cmd.Parameters.Add(p);
        using var rdr = cmd.ExecuteReader();
        return BuildDataTable(rdr);
    }

    public static DataTable Execute(string dbPath, List<RuleSet> ruleSets,
        Dictionary<string, string> headerOverrides = null, IEnumerable<string> includedSql = null,
        string groupColumn = null, string groupFilter = null)
    {
        var (where, parms) = RuleFilter.BuildWhere(ruleSets);
        var (gWhere, gParms) = GroupFilter(groupColumn, groupFilter);
        if (gWhere != null)
        {
            where = $"({where}) AND {gWhere}";
            parms.AddRange(gParms);
        }

        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"{BuildSelectClause(headerOverrides, includedSql)} FROM {Dv} WHERE {where}";
        foreach (var p in parms)
            cmd.Parameters.Add(p);

        using var rdr = cmd.ExecuteReader();
        return BuildDataTable(rdr);
    }

    // ponytail: preview only (LIMIT) — full load deferred to tab switch
    public static DataTable Preview(string dbPath, int limit,
        Dictionary<string, string> headerOverrides = null, IEnumerable<string> includedSql = null,
        string groupColumn = null, string groupFilter = null)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        var (gWhere, gParms) = GroupFilter(groupColumn, groupFilter);
        cmd.CommandText = $"{BuildSelectClause(headerOverrides, includedSql)} FROM {Dv}" +
            (gWhere != null ? " WHERE " + gWhere : "") + $" LIMIT {limit}";
        foreach (var p in gParms)
            cmd.Parameters.Add(p);
        using var rdr = cmd.ExecuteReader();
        return BuildDataTable(rdr, limit);
    }

    public static List<string> GetArticles(string dbPath, List<RuleSet> ruleSets)
    {
        var (where, parms) = RuleFilter.BuildWhere(ruleSets);

        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT DISTINCT article FROM {Dv} WHERE {where} ORDER BY article";
        foreach (var p in parms)
            cmd.Parameters.Add(p);

        var result = new List<string>();
        using var rdr = cmd.ExecuteReader();
        while (rdr.Read())
            result.Add(rdr[0]?.ToString()?.Trim() ?? "");
        return result;
    }
}
