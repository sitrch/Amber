using System.Collections.Generic;
using System.Collections.ObjectModel;
using Amber.Shared.Models;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Текстовое представление правил (шаблон): «{Плоскость} (2-13 эт), ст 3-17,
/// тип: Стойка/Ригель, Наборы: … (Имя пресета)». Общий префикс
/// «плоскость+этажи» в названии набора не повторяется.
/// </summary>
public class RuleDescriptionTests
{
    [Fact]
    public void Rule_Description_FullTemplate()
    {
        var rule = new Rule
        {
            Plane = "П-1",
            FloorStart = "2",
            FloorEnd = "13",
            RackStart = "3",
            RackEnd = "17",
            Placements = "Стойка",
            Sets = "Тип 8/Тип 10"
        };

        Assert.Equal("П-1 (2-13 эт), ст 3-17, тип: Стойка, Наборы: Тип 8, Тип 10",
            rule.Description);
    }

    [Fact]
    public void Rule_Description_BothPlacements_TypeShown()
    {
        var rule = new Rule
        {
            RackStart = "3",
            RackEnd = "17",
            Placements = "Ригель/Стойка"
        };

        Assert.Equal("ст 3-17, тип: Ригель/Стойка", rule.Description);
    }

    [Fact]
    public void Rule_Description_OnlyPlacement_TypeStandalone()
    {
        var rule = new Rule { Placements = "Стойка" };
        Assert.Equal("тип: Стойка", rule.Description);
    }

    [Fact]
    public void Rule_Description_PresetName_InParentheses()
    {
        var rule = new Rule { Sets = "Тип 8/Тип 10" };
        Assert.Equal("Наборы: Тип 8, Тип 10 (Стойки типа 8)", rule.GetDescription("Стойки типа 8"));
    }

    [Theory]
    [InlineData("2", "10", "(2-10 эт)")]
    [InlineData("2", "", "(от 2 эт)")]
    [InlineData("", "10", "(до 10 эт)")]
    [InlineData("19", "19", "(19 эт)")]
    public void Rule_Description_FloorRange(string start, string end, string expected)
    {
        var rule = new Rule { FloorStart = start, FloorEnd = end };
        Assert.Equal(expected, rule.Description);
    }

    [Fact]
    public void Rule_Description_EqualRackBounds_SingleNumber()
    {
        var rule = new Rule { RackStart = "16", RackEnd = "16" };
        Assert.Equal("ст 16", rule.Description);
    }

    [Fact]
    public void Rule_Description_PlaneOnly()
    {
        var rule = new Rule { Plane = "(5-1)-(5-6)" };
        Assert.Equal("(5-1)-(5-6)", rule.Description);
    }

    [Fact]
    public void Rule_Description_SetsOnly()
    {
        var rule = new Rule { Sets = "Тип 8" };
        Assert.Equal("Наборы: Тип 8", rule.Description);
    }

    [Fact]
    public void RuleSet_AutoName_CommonPrefix_NotRepeated()
    {
        var set = new RuleSet();
        set.Rules.Add(new Rule
        {
            Plane = "П-1", FloorStart = "2", FloorEnd = "13",
            RackStart = "3", RackEnd = "17", Placements = "Стойка", Sets = "Тип 8"
        });
        set.Rules.Add(new Rule
        {
            Plane = "П-1", FloorStart = "2", FloorEnd = "13",
            RackStart = "18", RackEnd = "20", Placements = "Стойка", Sets = "Тип 8"
        });

        Assert.Equal(
            "П-1 (2-13 эт): ст 3-17, тип: Стойка, Наборы: Тип 8 + ст 18-20, тип: Стойка, Наборы: Тип 8",
            set.AutoName);
    }

    [Fact]
    public void RuleSet_AutoName_SingleRules()
    {
        var set = new RuleSet();
        set.Rules.Add(new Rule { FloorStart = "2", FloorEnd = "10" });
        set.Rules.Add(new Rule { RackStart = "1", RackEnd = "15" });
        set.Rules.Add(new Rule { Plane = "(5-1)-(5-6)" });
        set.Rules.Add(new Rule { Sets = "ОК-1/ОК-1.1" });

        Assert.Equal("(2-10 эт) + ст 1-15 + (5-1)-(5-6) + Наборы: ОК-1, ОК-1.1", set.AutoName);
    }

    [Fact]
    public void RuleSet_AutoName_WithPresetName()
    {
        var rule = new Rule
        {
            Plane = "П-1", FloorStart = "2", FloorEnd = "13",
            RackStart = "3", RackEnd = "17",
            PlacementType = "Стойка", Sets = "Тип 8"
        };
        var preset = new SetConfig
        {
            Name = "Стойки типа 8",
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "Тип 8", IsStand = true }
            }
        };

        var name = RuleSet.BuildAutoName(new List<Rule> { rule }, new List<SetConfig> { preset });

        Assert.Equal("П-1 (2-13 эт): ст 3-17, тип: Стойка, Наборы: Тип 8 (Стойки типа 8)", name);
    }

    [Fact]
    public void RuleSet_FullName_NamePlusAutoName()
    {
        var set = new RuleSet { Name = "ОК" };
        set.Rules.Add(new Rule { Sets = "ОК-1/ОК-1.1" });

        Assert.Equal("ОК_Наборы: ОК-1, ОК-1.1", set.FullName);
    }

    [Fact]
    public void RuleSet_FullName_EmptyParts()
    {
        var noName = new RuleSet();
        noName.Rules.Add(new Rule { Plane = "(5-1)-(5-6)" });
        Assert.Equal("(5-1)-(5-6)", noName.FullName);

        var noRules = new RuleSet { Name = "Только имя" };
        Assert.Equal("Только имя", noRules.FullName);

        Assert.Equal("", new RuleSet().FullName);
    }
}
