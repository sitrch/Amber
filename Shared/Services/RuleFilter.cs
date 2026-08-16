using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using Amber.Shared.Models;
using Microsoft.Data.Sqlite;

namespace Amber.Shared.Services;

// ponytail: builds parameterized WHERE (rules OR'd), GROUP BY article+name, SUM(total).
public static class 
    
    RuleFilter
{
    public static DataTable Execute(string dbPath, List<RuleSet> ruleSets,
        string shipmentFilter = null, string groupColumn = null, List<string> groupFilters = null,
        string materialSumGroup = null)
    {
        ruleSets ??= new();
        bool hasShipment = !string.IsNullOrWhiteSpace(shipmentFilter);

        // ponytail: все активные наборы применяются через OR — данные складываются
        // (SUM по артикулу). Нет активного набора (нет файла настроек / всё выключено)
        // => фильтрации нет, все данные. BuildWhere сам фильтрует rs.IsEnabled.
        var (whereClause, parms) = BuildWhere(ruleSets,
            hasShipment ? "shipment" : null,
            hasShipment ? shipmentFilter : null);

        // ponytail: group filter (e.g. «Группа» pass-through column in external .sqlite).
        // Один элемент → = @grp, несколько → IN (...). null/пусто = без фильтра.
        bool hasGroup = !string.IsNullOrWhiteSpace(groupColumn) && groupFilters is { Count: > 0 };
        if (hasGroup)
        {
            if (groupFilters.Count == 1)
            {
                whereClause = $"({whereClause}) AND \"{groupColumn}\" = @grp";
                parms.Add(new SqliteParameter("@grp", groupFilters[0].Trim()));
            }
            else
            {
                var phs = new List<string>();
                for (int i = 0; i < groupFilters.Count; i++)
                {
                    var p = $"@grp{i}";
                    phs.Add(p);
                    parms.Add(new SqliteParameter(p, groupFilters[i].Trim()));
                }
                whereClause = $"({whereClause}) AND \"{groupColumn}\" IN ({string.Join(",", phs)})";
            }
        }

        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();

        var shipmentCol = hasShipment ? "shipment AS \"Отгрузка\", " : "";
        var groupBy = hasShipment ? "GROUP BY shipment, code, article, name" : "GROUP BY code, article, name";

        // ponytail: в исходнике «Всего» для материалов = ROUND(м*кол-во) — уже без десятых.
        // Для группы materialSumGroup считаем точно: Длина(мм)/1000*Количество, итог ROUND до 1 знака.
        bool useMaterialSum = !string.IsNullOrWhiteSpace(materialSumGroup) && groupColumn != null;
        var sumExpr = useMaterialSum
            ? $"""ROUND(SUM(CASE WHEN "{groupColumn}" = @matGroup THEN COALESCE("Длина",0)/1000.0*COALESCE("Количество",0) ELSE total END), 1)"""
            : "SUM(total)";
        if (useMaterialSum)
            parms.Add(new SqliteParameter("@matGroup", materialSumGroup.Trim()));

        cmd.CommandText = $"""
            SELECT {shipmentCol}code AS "Код заказа", article AS "Артикул", name AS "Наименование", {sumExpr} AS "Всего"
            FROM data
            WHERE {whereClause}
            {groupBy}
            ORDER BY article
            """;

        foreach (var p in parms)
            cmd.Parameters.Add(p);

        var dt = new DataTable();
        using var rdr = cmd.ExecuteReader();
        dt.Load(rdr);
        return dt;
    }

    public static List<string> Distinct(string dbPath, string sqlColumn, string tableName = "data")
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT DISTINCT {sqlColumn} FROM {tableName} WHERE {sqlColumn} IS NOT NULL ORDER BY {sqlColumn}";
        var result = new List<string>();
        using var rdr = cmd.ExecuteReader();
        while (rdr.Read())
            result.Add(rdr[0]?.ToString()?.Trim() ?? "");
        return result;
    }

    public static int RowCount(string dbPath, string tableName = "data")
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {tableName}";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // ponytail: shared WHERE builder — each app provides its own SELECT/GROUP BY
    public static (string Sql, List<SqliteParameter> Parameters) BuildWhere(
        List<RuleSet> ruleSets, string extraColumn = null, string extraValue = null)
    {
        var rules = ruleSets.Where(rs => rs.IsEnabled).SelectMany(rs => rs.Rules).ToList();
        if (rules.Count == 0 && string.IsNullOrEmpty(extraColumn))
            return ("1=1", new List<SqliteParameter>());

        var whereParts = new List<string>();
        var parms = new List<SqliteParameter>();
        int pi = 0;

        foreach (var rule in rules)
        {
            var conds = new List<string>();

            if (!string.IsNullOrWhiteSpace(rule.Plane))
            {
                var p = $"@c{pi++}";
                conds.Add($"plane = {p}");
                parms.Add(new SqliteParameter(p, rule.Plane.Trim()));
            }

            if (TryInt(rule.FloorStart, out int fMin)) { var p = $"@c{pi++}"; conds.Add($"floor >= {p}"); parms.Add(new SqliteParameter(p, fMin)); }
            if (TryInt(rule.FloorEnd,   out int fMax)) { var p = $"@c{pi++}"; conds.Add($"floor <= {p}"); parms.Add(new SqliteParameter(p, fMax)); }
            if (TryInt(rule.RackStart,  out int rMin)) { var p = $"@c{pi++}"; conds.Add($"rack >= {p}"); parms.Add(new SqliteParameter(p, rMin)); }
            if (TryInt(rule.RackEnd,    out int rMax)) { var p = $"@c{pi++}"; conds.Add($"rack <= {p}"); parms.Add(new SqliteParameter(p, rMax)); }

            var placements = SplitSlash(rule.Placements);

            // ponytail: тип размещения (Стойка/Ригель) — глобальный AND-фильтр колонки placement.
            // Пересечение с Placements: "Стойка" исключает "Ригель". Пусто = без фильтра.
            var placementTypes = SplitSlash(rule.PlacementType);

            var setMap = ParseSetPlacements(rule.SetPlacementTypes);
            if (setMap.Count > 0)
            {
                // Пер-сетовый фильтр из пресета: каждый набор — свой placement.
                // Итог = пересечение глобального фильтра (Placements/PlacementType) с типами набора:
                // (set_name = A AND placement IN (типы A)) OR (set_name = B AND ...) AND placement IN (глобальные).
                var perSetParts = new List<string>();
                foreach (var (setName, types) in setMap)
                {
                    var c = new List<string>();
                    var sp = $"@c{pi++}";
                    c.Add($"set_name = {sp}");
                    parms.Add(new SqliteParameter(sp, setName));
                    if (types.Count > 0) c.Add(InClause(parms, "placement", types, ref pi));
                    perSetParts.Add($"({string.Join(" AND ", c)})");
                }
                conds.Add($"({string.Join(" OR ", perSetParts)})");
                if (placements.Count > 0) conds.Add(InClause(parms, "placement", placements, ref pi));
                if (placementTypes.Count > 0) conds.Add(InClause(parms, "placement", placementTypes, ref pi));
            }
            else
            {
                if (placements.Count > 0) conds.Add(InClause(parms, "placement", placements, ref pi));
                if (placementTypes.Count > 0) conds.Add(InClause(parms, "placement", placementTypes, ref pi));
                var sets = SplitSlash(rule.Sets);
                if (sets.Count > 0) conds.Add(InClause(parms, "set_name", sets, ref pi));
            }

            whereParts.Add(conds.Count > 0 ? $"({string.Join(" AND ", conds)})" : "1=1");
        }

        var whereClause = rules.Count > 0 ? string.Join(" OR ", whereParts) : "1=1";

        if (!string.IsNullOrWhiteSpace(extraColumn) && !string.IsNullOrWhiteSpace(extraValue))
        {
            whereClause = $"({whereClause}) AND {extraColumn} = @extraFilter";
            parms.Add(new SqliteParameter("@extraFilter", extraValue.Trim()));
        }

        return (whereClause, parms);
    }

    private static string InClause(List<SqliteParameter> parms, string column, List<string> values, ref int pi)
    {
        var phs = new List<string>();
        foreach (var v in values)
        {
            var p = $"@c{pi++}";
            phs.Add(p);
            parms.Add(new SqliteParameter(p, v));
        }
        return $"{column} IN ({string.Join(",", phs)})";
    }

    private static List<string> SplitSlash(string value)
        => string.IsNullOrWhiteSpace(value)
            ? new()
            : value.Split('/', StringSplitOptions.RemoveEmptyEntries)
                   .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    // ponytail: "Набор:Типы" через "|", типы внутри — "/". Формат SetConfig.SetPlacementTypesJoined.
    // ceiling: имена наборов с "|"/":"/"/" сломают парсинг (как и "/" в Sets).
    private static List<(string SetName, List<string> Types)> ParseSetPlacements(string value)
    {
        var result = new List<(string, List<string>)>();
        if (string.IsNullOrWhiteSpace(value)) return result;
        foreach (var entry in value.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = entry.IndexOf(':');
            if (idx <= 0) continue;
            var setName = entry[..idx].Trim();
            if (setName.Length == 0) continue;
            result.Add((setName, SplitSlash(entry[(idx + 1)..])));
        }
        return result;
    }

    private static bool TryInt(string s, out int v)
        => int.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v);
}
