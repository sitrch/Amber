using System.Collections.Generic;
using Amber.Shared.Models;
using StageFiller;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Вложенные группы (max RuleSet.MaxGroupDepth): сегментация пути,
/// ограничение глубины, реподчинение ветвей (drag&drop) и циклы.
/// </summary>
public class NestedGroupsTests
{
    // --- сегментация ---

    [Fact]
    public void GroupSegment_ProducesSentinelForMissingLevels()
    {
        var rs = new RuleSet { Group = "A/B" };
        Assert.Equal("A", rs.Group0);
        Assert.Equal("B", rs.Group1);
        Assert.Equal(RuleSet.NoGroupSentinel, rs.Group2);
    }

    [Fact]
    public void GroupSegment_EmptyGroup_OnlyLevel0Empty()
    {
        var rs = new RuleSet { Group = "" };
        Assert.Equal("", rs.Group0);
        Assert.Equal(RuleSet.NoGroupSentinel, rs.Group1);
        Assert.Equal(RuleSet.NoGroupSentinel, rs.Group2);
    }

    [Fact]
    public void GroupSegment_DeepPath_FillsAllLevels()
    {
        var rs = new RuleSet { Group = "Этаж/Север/1 подача" };
        Assert.Equal("Этаж", rs.Group0);
        Assert.Equal("Север", rs.Group1);
        Assert.Equal("1 подача", rs.Group2);
    }

    // --- ограничение глубины ---

    [Theory]
    [InlineData("A/B/C/D/E", "A/B/C")]
    [InlineData(" A / / B ", "A/B")]
    [InlineData("A//B", "A/B")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void NormalizeGroup_ClampsAndCleans(string input, string expected)
    {
        Assert.Equal(expected, RuleSet.NormalizeGroup(input));
    }

    // --- PathAtLevel / ParentOf / DepthOf ---

    [Fact]
    public void PathAtLevel_ReturnsPrefix()
    {
        Assert.Equal("A", MainViewModel.PathAtLevel("A/B/C", 0));
        Assert.Equal("A/B", MainViewModel.PathAtLevel("A/B/C", 1));
        Assert.Equal("A/B/C", MainViewModel.PathAtLevel("A/B/C", 2));
    }

    [Fact]
    public void ParentOf_And_DepthOf()
    {
        Assert.Equal("A/B", MainViewModel.ParentOf("A/B/C"));
        Assert.Equal("", MainViewModel.ParentOf("A"));
        Assert.Equal("", MainViewModel.ParentOf(""));
        Assert.Equal(3, MainViewModel.DepthOf("A/B/C"));
        Assert.Equal(0, MainViewModel.DepthOf(""));
    }

    // --- реподчинение ---

    [Fact]
    public void CanReparent_RejectsCycleAndSelf()
    {
        var groups = new[] { "A", "A/B", "A/B/C" };
        Assert.False(MainViewModel.CanReparent("A", "A", groups));       // self
        Assert.False(MainViewModel.CanReparent("A", "A/B", groups));     // into descendant
        Assert.False(MainViewModel.CanReparent("A/B", "A/B/C", groups)); // into deeper descendant
        Assert.False(MainViewModel.CanReparent("", "A", groups));        // can't move root-less
    }

    [Fact]
    public void CanReparent_RejectsDepthOverflow()
    {
        // source "A" contains deep descendant "A/B/C" (depth 3);
        // moving A under "X" → X/A/B/C (depth 4) > MaxGroupDepth.
        var groups = new[] { "X", "A", "A/B", "A/B/C" };
        Assert.False(MainViewModel.CanReparent("A", "X", groups));
    }

    [Fact]
    public void CanReparent_AllowsValidMove()
    {
        var groups = new[] { "A", "A/B", "X" };
        Assert.True(MainViewModel.CanReparent("A/B", "X", groups)); // X/B depth 2 ≤ 3
    }

    [Fact]
    public void ReparentGroup_RewritesOwnAndDescendantPaths()
    {
        var vm = new MainViewModel();
        var r1 = new RuleSet { Group = "A/B" };
        var r2 = new RuleSet { Group = "A/B/C" };
        var keep = new RuleSet { Group = "A" };
        vm.RuleSets.Add(r1);
        vm.RuleSets.Add(r2);
        vm.RuleSets.Add(keep);

        vm.ReparentGroup("A/B", "X"); // → X/B, X/B/C

        Assert.Equal("X/B", r1.Group);
        Assert.Equal("X/B/C", r2.Group);
        Assert.Equal("A", keep.Group); // untouched sibling
    }

    [Fact]
    public void ReparentGroup_ToRoot_DropsParent()
    {
        var vm = new MainViewModel();
        var r = new RuleSet { Group = "A/B" };
        vm.RuleSets.Add(r);

        vm.ReparentGroup("A/B", ""); // → B

        Assert.Equal("B", r.Group);
    }

    [Fact]
    public void ReparentGroup_Invalid_Nop()
    {
        var vm = new MainViewModel();
        var deep = new RuleSet { Group = "A/B/C" };
        var root = new RuleSet { Group = "A" };
        vm.RuleSets.Add(deep);
        vm.RuleSets.Add(root);

        // moving "A" (contains A/B/C) under "X" → depth 4 overflow → rejected
        vm.ReparentGroup("A", "X");

        Assert.Equal("A", root.Group);
        Assert.Equal("A/B/C", deep.Group);
    }

    [Fact]
    public void AssignGroup_NormalizesAndClamps()
    {
        var vm = new MainViewModel();
        var r = new RuleSet { Group = "" };
        vm.RuleSets.Add(r);

        vm.AssignGroup(new List<RuleSet> { r }, "L1/L2/L3/L4/L5");

        Assert.Equal("L1/L2/L3", r.Group);
    }
}
