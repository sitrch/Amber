using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Amber.Shared.Models;

namespace Amber.Shared.Services;

// ponytail: хранит пресеты конфигураций наборов в presets.json рядом с исполняемым файлом.
public static class SetConfigStore
{
    public static string DefaultPath { get; } =
        Path.Combine(AppContext.BaseDirectory, "presets.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };

    public static List<SetConfig> Load(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new();
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<SetConfig>>(json) ?? new();
        }
        catch { return new(); }
    }

    public static void Save(string path, List<SetConfig> configs)
    {
        if (string.IsNullOrEmpty(path)) return;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(configs ?? new(), Options));
    }

    public static List<string> Validate(string path)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return errors;
        try
        {
            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                errors.Add("presets.json: корень должен быть массивом конфигураций");
        }
        catch (Exception ex) { errors.Add($"presets.json: {ex.Message}"); }
        return errors;
    }
}
