using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Amber.Shared.Services;

public static class ExcludedColumnsStore
{
    private static readonly string FilePath = Path.Combine(
        AppContext.BaseDirectory, "excluded-columns.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static List<string> Load()
    {
        if (!File.Exists(FilePath)) return DefaultExcluded();
        try
        {
            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<List<string>>(json) ?? DefaultExcluded();
        }
        catch { return DefaultExcluded(); }
    }

    public static void Save(List<string> columns)
        => File.WriteAllText(FilePath, JsonSerializer.Serialize(columns, Options));

    // ponytail: structural columns never indicate an applied rule — sane default out of the box
    private static List<string> DefaultExcluded()
        => new() { "Плоскость", "Этаж", "Стойка", "Размещение" };
}
