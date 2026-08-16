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
    // ponytail: механика таблицы наборов вынесена в общий Shared/UI/RuleSetsGridBehavior.cs.
    private static readonly string BehaviorPath = Path.Combine(RepoRoot, "..", "Shared", "UI", "RuleSetsGridBehavior.cs");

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

    // Регрессия: кнопка настройки пресетов наборов на главном окне.
    [Fact]
    public void MainWindow_HasPresetsButton()
    {
        var xaml = File.ReadAllText(XamlPath);
        Assert.Matches(@"Content=""Пресеты наборов\.\.\.""[^>]*Click=""OnPresetsClick""", xaml);
    }

    // Регрессия: клик по строке набора не должен прокручивать таблицу (скролл не центрируется).
    // Регрессия LinearCut: _alignLeftEdge должен потребляться однократно в ScrollChanged,
    // иначе драг горизонтального бегунка возвращает скролл к левому краю (строка «центруется»).
    // Логика живёт в общем RuleSetsGridBehavior (Shared), проверяем там.
    [Fact]
    public void RuleSetsGrid_DoesNotScrollOnRowClick()
    {
        var code = File.ReadAllText(BehaviorPath);
        Assert.Contains("RequestBringIntoView += OnRuleSetsRequestBringIntoView", code);
        Assert.Contains("_suppressRowScroll", code);
        Assert.Contains("ScrollToVerticalOffset(target)", code);
        Assert.Contains("ScrollChangedEvent", code);
        Assert.Contains("OnRuleSetsScrollChanged", code);
        Assert.Contains("ScrollToHorizontalOffset(0)", code);
        Assert.Contains("_alignLeftEdge", code);

        // ponytail: проверяем, что флаг ПОТРЕБЛЯЕТСЯ в ScrollChanged, а не просто проверяется.
        // Паттерн «if (!_alignLeftEdge || …) return» оставляет флаг true и ломает драг бегунка.
        var scrollChangedBody = Slice(code, "OnRuleSetsScrollChanged", "OnRuleSetsGridPreviewLeftDown");
        Assert.Contains("_alignLeftEdge = false", scrollChangedBody);
    }

    // Регрессия: при перетаскивании ветви/строки таблица автоскроллится у границ,
    // чтобы дотянуться до строк за пределами видимой области.
    [Fact]
    public void DragAndDrop_AutoScrollsTableNearEdges()
    {
        var code = File.ReadAllText(BehaviorPath);
        Assert.Contains("DragDrop.AddQueryContinueDragHandler", code);
        Assert.Contains("ScrollToVerticalOffset", code);
        Assert.Contains("InnerRows", code);
        Assert.Contains("MiddleRows", code);
        Assert.Contains("OuterRows", code);
    }

    // Регрессия: при дублировании набора правил view.Refresh() перегенерирует контейнеры групп;
    // шаблон выставляет IsExpanded=True до Loaded, синтетическое Expanded сбрасывало CollapsedGroups,
    // и все группы раскрывались. Обработчики должны игнорировать события незагруженного Expander.
    [Fact]
    public void GroupCollapseHandlers_GuardWithIsLoaded()
    {
        var code = File.ReadAllText(CodePath);
        var expanded = Slice(code, "private void OnGroupExpanded", "private void OnGroupCollapsed");
        var collapsed = Slice(code, "private void OnGroupCollapsed", "private void OnRuleSetEnabledChanged");
        Assert.Contains("exp.IsLoaded", expanded);
        Assert.Contains("exp.IsLoaded", collapsed);
    }

    private static string Slice(string text, string from, string to)
    {
        var i = text.IndexOf(from, System.StringComparison.Ordinal);
        var j = text.IndexOf(to, i, System.StringComparison.Ordinal);
        return text.Substring(i, j - i);
    }
}
