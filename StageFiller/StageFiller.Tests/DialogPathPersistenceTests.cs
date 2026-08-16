using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Правило персистентности диалогов: каждый диалог открытия/сохранения
/// запоминает (LayoutStore.SetString) и восстанавливает (LayoutStore.GetString
/// в InitialDirectory) свою директорию, причём у каждого диалога отдельный ключ —
/// пути не должны перезаписывать друг друга.
/// </summary>
public class DialogPathPersistenceTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));

    private static readonly string AppRoot = Path.Combine(RepoRoot, "StageFiller");

    private static readonly Regex DialogRegex = new(
        @"new\s+(?:Microsoft\.Win32\.)?(OpenFileDialog|SaveFileDialog)\s*\{",
        RegexOptions.Compiled);

    // Граница метода: строка с access modifier, заканчивается закрывающей скобкой.
    private static readonly Regex MethodSigRegex = new(
        @"^\s*(?:public|private|protected|internal)\b.*?\)\s*\{?",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex InitDirRegex = new(
        @"InitialDirectory\s*=\s*([^,\}\n]+)",
        RegexOptions.Compiled);

    private static readonly Regex GetStringKeyRegex = new(
        @"LayoutStore\.GetString\(\s*""([^""]+)""",
        RegexOptions.Compiled);

    private static readonly Regex SetStringKeyRegex = new(
        @"LayoutStore\.SetString\(\s*""([^""]+)""",
        RegexOptions.Compiled);

    [Fact]
    public void EveryDialog_SavesAndRestoresItsOwnUniquePath()
    {
        var files = Directory.GetFiles(AppRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "StageFiller.Tests" + Path.DirectorySeparatorChar))
            .ToList();
        Assert.NotEmpty(files);

        var problems = new System.Collections.Generic.List<string>();
        var keys = new System.Collections.Generic.List<string>();

        foreach (var file in files)
        {
            var src = File.ReadAllText(file);
            var dialogs = DialogRegex.Matches(src).Cast<Match>().ToList();
            for (int i = 0; i < dialogs.Count; i++)
            {
                var at = dialogs[i].Index;
                var line = src.Substring(0, at).Count(c => c == '\n') + 1;
                var where = $"{Path.GetFileName(file)}:{line}";

                var block = InitializerBlock(src, at);
                if (!InitDirRegex.IsMatch(block))
                {
                    problems.Add($"{where} -> диалог без InitialDirectory");
                    continue;
                }
                var initExpr = InitDirRegex.Match(block).Groups[1].Value.Trim();

                var methodStart = LastMethodStart(src, at);
                var methodEnd = NextMethodStart(src, at);
                var method = src.Substring(methodStart, methodEnd - methodStart);

                var key = ResolveKey(initExpr, method, out var resolvedFromVar);
                if (key == null)
                {
                    problems.Add($"{where} -> InitialDirectory не берётся из LayoutStore.GetString (выражение: {initExpr})");
                    continue;
                }

                var saveKeys = SetStringKeyRegex.Matches(method)
                    .Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .ToList();
                if (!saveKeys.Contains(key))
                {
                    problems.Add($"{where} -> нет LayoutStore.SetString(\"{key}\") в том же методе (восстановление без сохранения)");
                    continue;
                }

                var readKeys = GetStringKeyRegex.Matches(method)
                    .Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .ToList();
                if (resolvedFromVar && !readKeys.Contains(key))
                {
                    problems.Add($"{where} -> нет LayoutStore.GetString(\"{key}\") в том же методе");
                    continue;
                }

                keys.Add(key);
            }
        }

        var dupes = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dupes.Count == 0,
            "Ключи директорий должны быть уникальны на диалог (разные диалоги перезаписывают пути): " + string.Join(", ", dupes));

        Assert.True(problems.Count == 0,
            "Диалоги, не сохраняющие/восстанавливающие путь: " + string.Join("; ", problems));

        Assert.NotEmpty(keys);
    }

    private static string ResolveKey(string initExpr, string method, out bool fromVar)
    {
        fromVar = false;
        var direct = GetStringKeyRegex.Match(initExpr);
        if (direct.Success)
        {
            fromVar = false;
            return direct.Groups[1].Value;
        }
        var m = Regex.Match(method,
            $@"(?:var|string)\s+{Regex.Escape(initExpr)}\s*=\s*LayoutStore\.GetString\(\s*""([^""]+)""");
        if (m.Success)
        {
            fromVar = true;
            return m.Groups[1].Value;
        }
        return null;
    }

    private static string InitializerBlock(string src, int dialogStart)
    {
        int i = src.IndexOf('{', dialogStart);
        int depth = 0;
        for (; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}') { depth--; if (depth == 0) break; }
        }
        return src.Substring(dialogStart, i - dialogStart + 1);
    }

    private static int LastMethodStart(string src, int at)
    {
        int best = 0;
        foreach (Match m in MethodSigRegex.Matches(src))
        {
            if (m.Index >= at) break;
            best = m.Index;
        }
        return best;
    }

    private static int NextMethodStart(string src, int at)
    {
        foreach (Match m in MethodSigRegex.Matches(src))
            if (m.Index > at) return m.Index;
        return src.Length;
    }
}
