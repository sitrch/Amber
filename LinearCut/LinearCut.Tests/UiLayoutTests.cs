using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller (§1/§9 ui-interaction-rules): каждый XAML-обработчик
/// (Click, SelectionChanged, PreviewKeyDown и т.п.) имеет парный метод
/// в code-behind. Проверяются все .xaml проекта LinearCut.
/// </summary>
public class UiLayoutTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));

    private static readonly string AppRoot = RepoRoot;

    private static readonly string HandlerRegex =
        @"(?:Click|MouseDoubleClick|MouseDown|SelectionChanged|PreviewKeyDown|KeyDown)=""(\w+)""";

    [Fact]
    public void EveryXamlHandler_HasMatchingMethodInCodeBehind()
    {
        var xamlFiles = Directory.GetFiles(AppRoot, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToList();
        Assert.NotEmpty(xamlFiles);

        var missing = new System.Collections.Generic.List<string>();
        foreach (var xamlFile in xamlFiles)
        {
            var codeFile = xamlFile + ".cs";
            if (!File.Exists(codeFile))
            {
                missing.Add($"{Path.GetFileName(xamlFile)} (нет code-behind)");
                continue;
            }

            var xaml = File.ReadAllText(xamlFile);
            var code = File.ReadAllText(codeFile);
            var handlers = Regex.Matches(xaml, HandlerRegex)
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();

            foreach (var name in handlers)
            {
                var pattern = $@"\b(void|private|public|protected|internal)\s+(async\s+)?(Task\s+)?{name}\s*\(";
                if (!Regex.IsMatch(code, pattern))
                    missing.Add($"{Path.GetFileName(xamlFile)}::{name}");
            }
        }

        Assert.True(missing.Count == 0,
            "XAML-обработчики без парного метода в code-behind: " + string.Join(", ", missing));
    }

    [Fact]
    public void NoDuplicateHandlers_ForSameEvent()
    {
        var xamlFiles = Directory.GetFiles(AppRoot, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

        var dupes = new System.Collections.Generic.List<string>();
        foreach (var xamlFile in xamlFiles)
        {
            var xaml = File.ReadAllText(xamlFile);
            var handlers = Regex.Matches(xaml, @"(Click|SelectionChanged|MouseDoubleClick)=""(\w+)""")
                .Cast<Match>()
                .Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}")
                .ToList();
            dupes.AddRange(handlers.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key));
        }

        Assert.True(dupes.Count == 0, "Дубликаты обработчиков: " + string.Join(", ", dupes));
    }
}
