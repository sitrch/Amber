using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Xunit;
using Rule = Amber.Shared.Models.Rule;

namespace StageFiller.Tests;

// ponytail: раунд-трип пресетов (имя + описание + таблица «Набор × Стойка/Ригель»)
// в presets.json и логика свёртки пресета в правило.
public class SetConfigTests
{
    [Fact]
    public void SaveLoad_RoundTripsConfigs()
    {
        var path = Path.Combine(Path.GetTempPath(), $"presets_{Path.GetRandomFileName()}.json");
        try
        {
            var original = new List<SetConfig>
            {
                new()
                {
                    Name = "Тип 8 стойки",
                    Description = "Стойки типа 8",
                    Items = new ObservableCollection<SetConfigItem>
                    {
                        new() { SetName = "Тип 8", IsStand = true },
                        new() { SetName = "Тип 10", IsString = true },
                        new() { SetName = "Тип 12" }
                    }
                }
            };
            SetConfigStore.Save(path, original);
            var loaded = SetConfigStore.Load(path);
            var cfg = Assert.Single(loaded);
            Assert.Equal("Тип 8 стойки", cfg.Name);
            Assert.Equal("Стойки типа 8", cfg.Description);
            Assert.Equal(3, cfg.Items.Count);
            Assert.True(cfg.Items[0].IsStand);
            Assert.False(cfg.Items[0].IsString);
            Assert.True(cfg.Items[1].IsString);
            Assert.False(cfg.Items[2].IsStand);
            Assert.Empty(SetConfigStore.Validate(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmpty()
    {
        var list = SetConfigStore.Load(Path.Combine(Path.GetTempPath(), $"nope_{Path.GetRandomFileName()}.json"));
        Assert.Empty(list);
    }

    [Fact]
    public void ActiveSets_SkipsRowsWithoutCheckmarks()
    {
        var preset = new SetConfig
        {
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "A", IsStand = true },
                new() { SetName = "B" },
                new() { SetName = "C", IsString = true }
            }
        };
        Assert.Equal(new[] { "A", "C" }, preset.ActiveSets);
        Assert.Equal("A/C", preset.SetsJoined);
    }

    [Fact]
    public void ApplyTo_SetsSetsAndPlacementType()
    {
        var preset = new SetConfig
        {
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "Тип 8", IsStand = true },
                new() { SetName = "Тип 10", IsStand = true },
                new() { SetName = "Тип 12", IsString = true },
                new() { SetName = "Тип 14" }
            }
        };
        var rule = new Rule();
        preset.ApplyTo(rule);
        Assert.Equal("Тип 8/Тип 10/Тип 12", rule.Sets);
        Assert.Equal("Стойка/Ригель", rule.PlacementType);
        Assert.Equal("Тип 8:Стойка|Тип 10:Стойка|Тип 12:Ригель", rule.SetPlacementTypes);
    }

    [Fact]
    public void ApplyTo_EmptyPreset_ClearsRule()
    {
        var rule = new Rule { Sets = "A/B", PlacementType = "Стойка", SetPlacementTypes = "A:Стойка" };
        var preset = new SetConfig { Items = new ObservableCollection<SetConfigItem>() };
        preset.ApplyTo(rule);
        Assert.Equal("", rule.Sets);
        Assert.Equal("", rule.PlacementType);
        Assert.Equal("", rule.SetPlacementTypes);
    }

    // Резервные символы формата (/, |, :) в имени набора ломают парсинг
    // SetPlacementTypes в RuleFilter — падаем рано, а не фильтруем молча неверно.
    [Fact]
    public void ApplyTo_SetNameWithReservedChar_Throws()
    {
        var preset = new SetConfig
        {
            Name = "П",
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "A/B", IsStand = true },
                new() { SetName = "C", IsString = true }
            }
        };
        Assert.Throws<InvalidOperationException>(() => preset.ApplyTo(new Rule()));
    }

    [Fact]
    public void Matches_TrueWhenRuleComesFromPreset()
    {
        var preset = new SetConfig
        {
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "Тип 8", IsStand = true },
                new() { SetName = "Тип 10", IsString = true }
            }
        };
        var rule = new Rule();
        preset.ApplyTo(rule);
        Assert.True(preset.Matches(rule));
    }

    [Fact]
    public void Matches_FalseWhenSetsDiffer()
    {
        var preset = new SetConfig
        {
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "Тип 8", IsStand = true }
            }
        };
        var rule = new Rule { Sets = "Тип 8/Тип 9", PlacementType = "Стойка" };
        Assert.False(preset.Matches(rule));
    }

    [Fact]
    public void Matches_FalseWhenPlacementTypeDiffers()
    {
        var preset = new SetConfig
        {
            Items = new ObservableCollection<SetConfigItem>
            {
                new() { SetName = "Тип 8", IsStand = true }
            }
        };
        var rule = new Rule { Sets = "Тип 8", PlacementType = "Ригель" };
        Assert.False(preset.Matches(rule));
    }

    [Fact]
    public void Matches_EmptyPreset_NeverMatches()
    {
        var preset = new SetConfig { Items = new ObservableCollection<SetConfigItem>() };
        Assert.False(preset.Matches(new Rule()));
    }

    [Fact]
    public void Clone_IsIndependentCopy()
    {
        var preset = new SetConfig
        {
            Name = "P",
            Description = "D",
            Items = new ObservableCollection<SetConfigItem> { new() { SetName = "A", IsStand = true } }
        };
        var clone = preset.Clone();
        clone.Name = "P2";
        clone.Items[0].IsStand = false;
        Assert.Equal("P", preset.Name);
        Assert.True(preset.Items[0].IsStand);
    }
}
