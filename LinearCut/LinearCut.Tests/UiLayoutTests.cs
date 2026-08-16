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

    // ponytail: механика таблицы наборов вынесена в общий Shared/UI/RuleSetsGridBehavior.cs.
    private static readonly string BehaviorPath = Path.Combine(RepoRoot, "..", "Shared", "UI", "RuleSetsGridBehavior.cs");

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

    // Регрессия: редактируемый ComboBox «Объект» не должен автоподставлять
    // совпавший пункт истории (регистронезависимый TextSearch), иначе введённая
    // заглавная буква затирается строчным значением сохранённого раскроя.
    [Fact]
    public void ObjectNameComboBox_DoesNotReplaceTypedCase()
    {
        var xaml = File.ReadAllText(Path.Combine(AppRoot, "Controls", "DataSettingsControl.xaml"));
        Assert.Matches(@"x:Name=""tbObjectName""[^>]*IsTextSearchEnabled=""False""", xaml);
    }

    // Регрессия: кнопка настройки пресетов наборов в панели RuleSetControl.
    [Fact]
    public void RuleSetControl_HasPresetsButton()
    {
        var xaml = File.ReadAllText(Path.Combine(AppRoot, "Controls", "RuleSetControl.xaml"));
        Assert.Matches(@"Content=""Пресеты""[^>]*Click=""OnPresetsClick""", xaml);
    }

    // Регрессия: клик по строке набора не должен центрировать её (WPF BringIntoView).
    // BringIntoView стреляет отложенно — Mouse.LeftButton уже Released, и старый чек
    // «Pressed» пропускал центрирование. Тест требует флаг + таймер, а не статическую кнопку.
    // Логика живёт в общем RuleSetsGridBehavior (Shared), проверяем там.
    [Fact]
    public void RuleSetGrid_DoesNotScrollOnRowClick()
    {
        var code = File.ReadAllText(BehaviorPath);

        // Обработчик подключён.
        Assert.Contains("RequestBringIntoView += OnRuleSetsRequestBringIntoView", code);

        // Флаг подавления вместо статической кнопки: покрывает отложенный bring-into-view.
        Assert.Contains("_suppressRowScroll", code);
        Assert.Contains("_suppressRowScroll = true", code);
        Assert.Contains("_clickScrollSuppress", code);

        // Ловим регрессию: возврат к хрупкому чеку «Mouse.LeftButton == Pressed» ломает фикс.
        Assert.DoesNotContain("Mouse.LeftButton == MouseButtonState.Pressed", code);

        // Горизонтальный align-left (порт из StageFiller): флаг потребляется однократно в ScrollChanged.
        Assert.Contains("ScrollChangedEvent", code);
        Assert.Contains("OnRuleSetsScrollChanged", code);
        Assert.Contains("ScrollToHorizontalOffset(0)", code);
        Assert.Contains("_alignLeftEdge", code);
        var scrollChangedBody = Slice(code, "OnRuleSetsScrollChanged", "OnRuleSetsGridPreviewLeftDown");
        Assert.Contains("_alignLeftEdge = false", scrollChangedBody);
    }

    // Port from StageFiller (drag&drop port): row/group drag&drop in RuleSetControl,
    // edge auto-scroll and group hover-expand during drag.
    [Fact]
    public void RuleSetControl_DragDropAndAutoScroll_AreWired()
    {
        var xaml = File.ReadAllText(Path.Combine(AppRoot, "Controls", "RuleSetControl.xaml"));
        var code = File.ReadAllText(Path.Combine(AppRoot, "Controls", "RuleSetControl.xaml.cs"));
        var behavior = File.ReadAllText(BehaviorPath);

        // Drag attributes on the group header.
        Assert.Contains("AllowDrop=\"True\"", xaml);
        Assert.Matches(@"DragEnter=""(\w+)""", xaml);
        Assert.Matches(@"DragOver=""(\w+)""", xaml);
        Assert.Matches(@"Drop=""(\w+)""", xaml);

        // Drag start: row (DataGrid) and group header (Border).
        Assert.Contains("PreviewMouseLeftButtonDown=\"OnRuleSetsGridPreviewLeftDown\"", xaml);
        Assert.Contains("MouseMove=\"OnRuleSetsGridMouseMove\"", xaml);
        Assert.Contains("MouseMove=\"OnGroupHeaderMouseMove\"", xaml);

        // Every drag/layout handler from XAML must have a method in code-behind (форвард в behavior).
        var handlerRegex = @"\b(?:DragEnter|DragOver|DragLeave|Drop|MouseMove|PreviewMouseLeftButtonDown)=""(\w+)""";
        var handlers = Regex.Matches(xaml, handlerRegex)
            .Cast<Match>()
            .Select(m => m.Groups[1].Value)
            .Distinct();
        foreach (var name in handlers)
            Assert.True(Regex.IsMatch(code, $@"\b(private|public|void|async)\s+[^;]*\b{name}\s*\("),
                $"XAML handler {name} has no method in code-behind");

        // Auto-scroll engine, zones, window hook and hover-expand — в общем behavior.
        Assert.Contains("DragDrop.DoDragDrop", behavior);
        Assert.Contains("QueryContinueDrag", behavior);
        Assert.Contains("AllowDrop = true", behavior);
        Assert.Contains("ScrollToVerticalOffset", behavior);
        Assert.Contains("_groupHoverExpand", behavior);
        Assert.Contains("ReparentGroup?.Invoke", behavior);
        Assert.Contains("AssignGroup?.Invoke", behavior);

        // Хост подключает колбэки бизнес-логики к behavior.
        Assert.Contains("AssignGroup = AssignGroup", code);
        Assert.Contains("ReparentGroup", code);
    }

    private static string Slice(string text, string from, string to)
    {
        var i = text.IndexOf(from, System.StringComparison.Ordinal);
        var j = text.IndexOf(to, i, System.StringComparison.Ordinal);
        return text.Substring(i, j - i);
    }
}
