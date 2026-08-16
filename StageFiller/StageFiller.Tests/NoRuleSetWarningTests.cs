using System.Collections.Generic;
using Amber.Shared.Models;
using StageFiller;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Предупреждение при переходе к результатам: правила загружены, но ни один набор фильтров не включён.
/// </summary>
public class NoRuleSetWarningTests
{
    private static List<RuleSet> Sets(params (string Name, bool Enabled)[] items)
    {
        var list = new List<RuleSet>();
        foreach (var (name, enabled) in items)
            list.Add(new RuleSet { Name = name, IsEnabled = enabled });
        return list;
    }

    [Fact]
    public void NoRulesLoaded_NoWarning()
    {
        Assert.False(MainWindow.ShouldWarnNoRulesSelected(Sets()));
    }

    [Fact]
    public void RulesLoaded_NoneEnabled_Warns()
    {
        Assert.True(MainWindow.ShouldWarnNoRulesSelected(Sets(("A", false), ("B", false))));
    }

    [Fact]
    public void RulesLoaded_OneEnabled_NoWarning()
    {
        Assert.False(MainWindow.ShouldWarnNoRulesSelected(Sets(("A", true), ("B", false))));
    }

    [Fact]
    public void RulesLoaded_AllEnabled_NoWarning()
    {
        Assert.False(MainWindow.ShouldWarnNoRulesSelected(Sets(("A", true), ("B", true))));
    }
}
