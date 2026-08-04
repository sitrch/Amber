using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// §1/§9 ui-interaction-rules: XAML не содержит лишних/неописанных
/// обработчиков событий. Каждый Click="..." должен иметь парный метод
/// в code-behind.
/// </summary>
public class UiLayoutTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));
    private static readonly string XamlPath = Path.Combine(RepoRoot, "StageFiller", "MainWindow.xaml");
    private static readonly string CodePath = Path.Combine(RepoRoot, "StageFiller", "MainWindow.xaml.cs");

    [Fact]
    public void EveryXamlHandler_HasMatchingMethodInCodeBehind()
    {
        var xaml = File.ReadAllText(XamlPath);
        var code = File.ReadAllText(CodePath);

        var handlerMatches = Regex.Matches(xaml, @"(?:Click|MouseDoubleClick|MouseDown|SelectionChanged|PreviewKeyDown|KeyDown)=""(\w+)""");
        Assert.NotEmpty(handlerMatches);

        var missing = new System.Collections.Generic.List<string>();
        foreach (Match m in handlerMatches)
        {
            var name = m.Groups[1].Value;
            var pattern = $@"\b(void|private|public|protected|internal)\s+(async\s+)?(Task\s+)?{name}\s*\(";
            if (!Regex.IsMatch(code, pattern))
                missing.Add(name);
        }

        Assert.True(missing.Count == 0,
            "XAML-обработчики без парного метода в code-behind: " + string.Join(", ", missing));
    }

    [Fact]
    public void NoDuplicateHandlers_ForSameEvent()
    {
        var xaml = File.ReadAllText(XamlPath);
        var handlers = Regex.Matches(xaml, @"(Click|MouseDoubleClick|SelectionChanged)=""(\w+)""")
            .Cast<Match>()
            .Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}")
            .ToList();
        var dupes = handlers.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dupes.Count == 0, "Дубликаты обработчиков: " + string.Join(", ", dupes));
    }
}
