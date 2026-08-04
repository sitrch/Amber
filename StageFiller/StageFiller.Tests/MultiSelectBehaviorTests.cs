using System.Collections.Generic;
using Amber.Shared.Models;
using Xunit;
using Rule = Amber.Shared.Models.Rule;

namespace StageFiller.Tests;

/// <summary>
/// Кнопка «Несколько» (методология §3, ТЗ):
/// 1) по умолчанию выключена; 2) вкл — разрешено несколько наборов фильтров;
/// 3) несколько наборов → предупреждение (EnabledRuleSetCount &gt; 1);
/// 4) сбрасывается после перехода к результатам (OnResultsShown).
/// Эксклюзивность (вкл. одного набора выключает остальные) — по умолчанию.
/// </summary>
public class MultiSelectBehaviorTests
{
    private static MainViewModel NewVm() => new();

    private static RuleSet Set(string name) => new()
    {
        Name = name,
        Rules = new List<Rule> { new Rule { Plane = "A1" } }
    };

    [Fact]
    public void MultiSelect_OffByDefault()
    {
        var vm = NewVm();
        Assert.False(vm.MultiSelectEnabled);
    }

    [Fact]
    public void MultiSelect_Off_EnablingSecondSet_DisablesFirst()
    {
        var vm = NewVm();
        var a = Set("A");
        var b = Set("B");
        vm.RuleSets.Add(a);
        vm.RuleSets.Add(b);

        vm.SetRuleSetEnabled(a, true);
        vm.SetRuleSetEnabled(b, true);

        Assert.False(a.IsEnabled);
        Assert.True(b.IsEnabled);
        Assert.Equal(1, vm.EnabledRuleSetCount);
    }

    [Fact]
    public void MultiSelect_On_KeepsMultipleSetsEnabled()
    {
        var vm = NewVm();
        vm.MultiSelectEnabled = true;
        var a = Set("A");
        var b = Set("B");
        vm.RuleSets.Add(a);
        vm.RuleSets.Add(b);

        vm.SetRuleSetEnabled(a, true);
        vm.SetRuleSetEnabled(b, true);

        Assert.True(a.IsEnabled);
        Assert.True(b.IsEnabled);
        Assert.Equal(2, vm.EnabledRuleSetCount); // триггер предупреждения
    }

    [Fact]
    public void MultiSelect_On_DisablingSet_DoesNotTouchOthers()
    {
        var vm = NewVm();
        vm.MultiSelectEnabled = true;
        var a = Set("A");
        var b = Set("B");
        vm.RuleSets.Add(a);
        vm.RuleSets.Add(b);
        vm.SetRuleSetEnabled(a, true);
        vm.SetRuleSetEnabled(b, true);

        vm.SetRuleSetEnabled(a, false);

        Assert.False(a.IsEnabled);
        Assert.True(b.IsEnabled);
    }

    [Fact]
    public void ResultsShown_ResetsMultiSelect()
    {
        var vm = NewVm();
        vm.MultiSelectEnabled = true;
        vm.OnResultsShown();
        Assert.False(vm.MultiSelectEnabled);
    }
}
