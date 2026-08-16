using System;
using System.Collections.Generic;
using System.Threading;
using Amber.Shared.Models;
using Amber.Shared.UI;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Редактирование правил не должно затирать группу набора (общий баг Shared:
/// GetResult создавал RuleSet только из Name/Description/Rules).
/// </summary>
public class RuleSetEditWindowTests
{
    [Fact]
    public void GetResult_PreservesGroupAndOrder()
    {
        Exception? err = null;
        RuleSet? result = null;

        var thread = new Thread(() =>
        {
            try
            {
                var src = new RuleSet
                {
                    Name = "N",
                    Description = "D",
                    Group = "G",
                    OrderInGroup = 2,
                    IsEnabled = false
                };
                src.Rules.Add(new Rule { Plane = "П-1" });
                var win = new RuleSetEditWindow(src,
                    new List<string>(), new List<string>(), new List<string>(),
                    new List<string>(), new List<string>());
                result = win.GetResult();
            }
            catch (Exception ex) { err = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (err != null) throw err;
        Assert.Equal("G", result!.Group);
        Assert.Equal(2, result.OrderInGroup);
        Assert.False(result.IsEnabled);
        Assert.Single(result.Rules);
    }

    // Диапазон «до» не может быть меньше «от» (этажи/стойки) — Rule.ValidateRanges.
    [Fact]
    public void Rule_ValidateRanges_FloorEndBelowStart_ReturnsError()
    {
        var rule = new Rule { FloorStart = "7", FloorEnd = "3" };
        var errors = rule.ValidateRanges();
        Assert.Contains(errors, e => e.Contains("Этаж"));
    }

    [Fact]
    public void Rule_ValidateRanges_RackEndBelowStart_ReturnsError()
    {
        var rule = new Rule { RackStart = "12", RackEnd = "4" };
        var errors = rule.ValidateRanges();
        Assert.Contains(errors, e => e.Contains("Стойка"));
    }

    [Theory]
    [InlineData("3", "7", "4", "12")]
    [InlineData("", "", "", "")]
    [InlineData("", "5", "2", "")]
    public void Rule_ValidateRanges_ValidOrEmpty_NoErrors(string fs, string fe, string rs, string re)
    {
        var rule = new Rule { FloorStart = fs, FloorEnd = fe, RackStart = rs, RackEnd = re };
        Assert.Empty(rule.ValidateRanges());
    }
}
