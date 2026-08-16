using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Amber.Shared.Models;

namespace LinearCut.Config;

// ponytail: structural columns (plane/floor/rack/...) shared with StageFiller for rule filtering,
// plus LinearCut-specific columns (length, qty, angles, color).
// Adjust header names to match your actual Excel file.
public static class LinearCutColumns
{
    public const string ViewName = "data_cut";

    public static readonly ColumnDef[] Definitions =
    {
        new("Плоскость",    "plane",       "TEXT"),
        new("Этаж",         "floor",       "INTEGER"),
        new("Стойка",       "rack",        "INTEGER"),
        new("Размещение",   "placement",   "TEXT"),
        new("Набор",        "set_name",    "TEXT"),
        new("Артикул",      "article",     "TEXT"),
        new("Наименование", "name",        "TEXT"),
        new("Длина",        "length",      "REAL"),
        new("Количество",   "qty",         "REAL"),
        new("Левый угол",   "left_angle",  "TEXT"),
        new("Правый угол",  "right_angle", "TEXT"),
        new("Цвет",         "color",       "TEXT"),
        new("Код заказа",   "code",        "TEXT", Required: false),
        new("Отгрузка",     "shipment",    "TEXT", Required: false),
    };

    // ponytail: single-column role → SqlName; each role is exclusive across columns
    private static readonly (string Role, string SqlName)[] SingleRoles =
    {
        ("IsName", "name"),
        ("IsVal", "length"),
        ("IsQty", "qty"),
        ("IsLeftAngle", "left_angle"),
        ("IsRightAngle", "right_angle"),
        ("IsColor", "color"),
    };

    public static Dictionary<string, string> BuildHeaderOverrides(DataTable columnConfig)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (columnConfig == null) return map;
        foreach (var (role, sql) in SingleRoles)
        {
            var row = columnConfig.AsEnumerable()
                .FirstOrDefault(r => columnConfig.Columns.Contains(role)
                    && r[role] != DBNull.Value && (bool)r[role]);
            var colName = row?["ColName"]?.ToString();
            if (!string.IsNullOrWhiteSpace(colName))
                map[sql] = colName;
        }
        return map;
    }

    public static string HeaderFor(ColumnDef def, Dictionary<string, string> overrides)
        => overrides != null && overrides.TryGetValue(def.SqlName, out var h) && !string.IsNullOrWhiteSpace(h)
            ? h : def.Header;

    // ponytail: includedSql null → all defs (backward compat); else only source columns,
    // in source order. Def-колонки → алиас по display-заголовку; несовпавшие колонки
    // view (напр. «Группа») проходят под своими именами.
    public static string BuildSelectClause(Dictionary<string, string> headerOverrides = null,
        IEnumerable<string> includedSql = null)
    {
        IEnumerable<string> cols;
        if (includedSql == null)
        {
            cols = Definitions.Select(d =>
            {
                var hdr = HeaderFor(d, headerOverrides).Replace("\"", "\"\"");
                return $"{d.SqlName} AS \"{hdr}\"";
            });
        }
        else
        {
            var byName = Definitions.ToDictionary(d => d.SqlName, StringComparer.Ordinal);
            // ponytail: заголовки, которые дают def-колонки после переопределения ролей.
            // Колонка-проходняк источника с таким же именем — дубль заголовка (напр. роль
            // «Количество» на столбце «Всего») → исключаем её, оставляя def-колонку.
            var defHeaders = new HashSet<string>(
                includedSql.Where(c => byName.ContainsKey(c))
                           .Select(c => HeaderFor(byName[c], headerOverrides)),
                StringComparer.Ordinal);
            cols = includedSql.Select(c =>
            {
                var q = c.Replace("\"", "\"\"");
                if (byName.TryGetValue(c, out var d))
                    return $"{d.SqlName} AS \"{HeaderFor(d, headerOverrides).Replace("\"", "\"\"")}\"";
                return defHeaders.Contains(c) ? null : $"\"{q}\" AS \"{q}\"";
            }).Where(s => s != null);
        }
        return "SELECT " + string.Join(", ", cols);
    }
}
