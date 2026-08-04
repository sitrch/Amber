using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Amber.Shared.Services;

// ponytail: load once at startup, mutate cache in-memory, persist whole cache on Save.
public static class LayoutStore
{
    // ponytail: AppContext.BaseDirectory is a temp dir for single-file apps; use exe dir instead
    private static readonly string FilePath = Path.Combine(
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "layout.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Dictionary<string, string> _cache = LoadFromDisk();

    public static double GetDouble(string key, double defaultValue = 0)
        => _cache.TryGetValue(key, out var s) && double.TryParse(s, out var v) ? v : defaultValue;

    public static void SetDouble(string key, double value)
        => _cache[key] = value.ToString();

    public static string GetString(string key, string defaultValue = "")
        => _cache.TryGetValue(key, out var s) ? s : defaultValue;

    public static void SetString(string key, string value)
        => _cache[key] = value;

    public static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(_cache, Options)); }
        catch { }
    }

    private static Dictionary<string, string> LoadFromDisk()
    {
        if (!File.Exists(FilePath)) return new();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(FilePath)) ?? new();
        }
        catch { return new(); }
    }
}
