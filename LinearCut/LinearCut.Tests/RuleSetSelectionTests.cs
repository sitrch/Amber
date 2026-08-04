using System.Collections.Generic;
using Amber.Shared.Models;
using LinearCut.Models;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Поведение режима «Несколько» для наборов правил (порт из StageFiller).
/// </summary>
public class RuleSetSelectionTests
{
    private static RuleSet Rs(string name) => new() { Name = name };

    private static RuleSetSelection CreateSelection(params RuleSet[] sets)
        => new(new List<RuleSet>(sets));

    [Fact]
    public void MultiSelect_IsOffByDefault()
    {
        var sel = CreateSelection(Rs("A"));
        Assert.False(sel.MultiSelectEnabled);
    }

    [Fact]
    public void SetEnabled_WithoutMultiSelect_ExcludesOtherSets()
    {
        var list = new List<RuleSet> { Rs("A"), Rs("B"), Rs("C") };
        var sel = new RuleSetSelection(list);

        sel.SetEnabled(list[0], true);
        sel.SetEnabled(list[1], true);

        Assert.Equal(1, sel.EnabledRuleSetCount);
        Assert.True(list[1].IsEnabled);
        Assert.False(list[2].IsEnabled);
        Assert.False(sel.HasMultipleRuleSetsEnabled);
    }

    [Fact]
    public void SetEnabled_WithMultiSelect_KeepsSeveralSets()
    {
        var list = new List<RuleSet> { Rs("A"), Rs("B"), Rs("C") };
        var sel = new RuleSetSelection(list);
        sel.MultiSelectEnabled = true;

        sel.SetEnabled(list[0], true);
        sel.SetEnabled(list[1], true);

        Assert.Equal(2, sel.EnabledRuleSetCount);
        Assert.True(sel.HasMultipleRuleSetsEnabled);
    }

    [Fact]
    public void DisablingOneSet_DoesNotAffectOthers()
    {
        var list = new List<RuleSet> { Rs("A"), Rs("B") };
        var sel = new RuleSetSelection(list);
        sel.MultiSelectEnabled = true;

        sel.SetEnabled(list[0], true);
        sel.SetEnabled(list[1], true);
        sel.SetEnabled(list[0], false);

        Assert.False(list[0].IsEnabled);
        Assert.True(list[1].IsEnabled);
    }

    [Fact]
    public void ResetMultiSelect_TurnsModeOff()
    {
        var list = new List<RuleSet> { Rs("A"), Rs("B") };
        var sel = new RuleSetSelection(list);
        sel.MultiSelectEnabled = true;
        sel.SetEnabled(list[0], true);
        sel.SetEnabled(list[1], true);

        sel.ResetMultiSelect();

        Assert.False(sel.MultiSelectEnabled);
        Assert.True(sel.HasMultipleRuleSetsEnabled);
    }
}
