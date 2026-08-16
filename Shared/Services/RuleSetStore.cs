using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Amber.Shared.Models;

namespace Amber.Shared.Services;

public static class RuleSetStore
{
    private static readonly string DefaultPath = Path.Combine(
        AppContext.BaseDirectory, "rulesets.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static List<RuleSet> LoadDefault() => Load(DefaultPath);

    public static List<RuleSet> Load(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new();
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<RuleSet>>(json) ?? new();
        }
        catch { return new(); }
    }

    public static void Save(string path, List<RuleSet> sets)
    {
        if (string.IsNullOrEmpty(path)) return;
        File.WriteAllText(path, JsonSerializer.Serialize(sets, Options));
    }

    private static readonly HashSet<string> RuleSetProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Name", "Description", "Group", "OrderInGroup", "IsEnabled", "Rules"
    };
    private static readonly HashSet<string> RuleProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Plane", "FloorStart", "FloorEnd", "RackStart", "RackEnd", "Placements", "PlacementType", "Sets",
        "SetPlacementTypes"
    };

    public static List<string> Validate(string path)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            errors.Add($"Файл не найден: {path}");
            return errors;
        }

        string json;
        try { json = File.ReadAllText(path); }
        catch (Exception ex) { errors.Add($"Не удалось прочитать файл: {ex.Message}"); return errors; }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"Корневой элемент должен быть массивом наборов правил, получен: {root.ValueKind}");
            return errors;
        }

        for (int i = 0; i < root.GetArrayLength(); i++)
        {
            var rs = root[i];
            if (rs.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Набор правил [{i}]: должен быть объектом, получен: {rs.ValueKind}");
                continue;
            }

            var extra = new List<string>();
            foreach (var prop in rs.EnumerateObject())
                if (!RuleSetProps.Contains(prop.Name)) extra.Add(prop.Name);
            if (extra.Count > 0)
            {
                var rsName = rs.TryGetProperty("Name", out var rn) ? rn.GetString() : "?";
                errors.Add($"Набор правил [{i}] («{rsName}»): неизвестные свойства: {string.Join(", ", extra)}");
            }

            if (!rs.TryGetProperty("Rules", out var rules))
            {
                errors.Add($"Набор правил [{i}]: отсутствует обязательное свойство «Rules»");
                continue;
            }
            if (rules.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"Набор правил [{i}]: «Rules» должен быть массивом");
                continue;
            }

            for (int j = 0; j < rules.GetArrayLength(); j++)
            {
                var rule = rules[j];
                if (rule.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"Набор правил [{i}], правило [{j}]: должно быть объектом");
                    continue;
                }
                var ruleExtra = new List<string>();
                foreach (var prop in rule.EnumerateObject())
                    if (!RuleProps.Contains(prop.Name)) ruleExtra.Add(prop.Name);
                if (ruleExtra.Count > 0)
                    errors.Add($"Набор правил [{i}], правило [{j}]: неизвестные свойства: {string.Join(", ", ruleExtra)}");
            }
        }

        return errors;
    }
}
