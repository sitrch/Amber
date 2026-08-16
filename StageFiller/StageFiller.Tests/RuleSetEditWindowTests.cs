using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Amber.Shared.Models;
using Amber.Shared.UI;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Редактирование правил не должно затирать группу набора (баг: GetResult
/// создавал RuleSet только из Name/Description/Rules — группа сбивалась).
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

    // Регрессия: колонка «Наборы» — выпадающий список пресетов, а не попап уникальных значений.
    [Fact]
    public void SetsColumn_UsesPresetComboBox()
    {
        Exception? err = null;
        var isComboBox = false;

        var thread = new Thread(() =>
        {
            try
            {
                var win = new RuleSetEditWindow(new RuleSet(),
                    new List<string>(), new List<string>(), new List<string>(),
                    new List<string>(), new List<string>());
                var grid = FindLogical<DataGrid>(win);
                var column = grid!.Columns.OfType<DataGridTemplateColumn>()
                    .First(c => (string)c.Header == "Наборы");
                isComboBox = column.CellTemplate.LoadContent() is ComboBox;
            }
            catch (Exception ex) { err = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (err != null) throw err;
        Assert.True(isComboBox, "Колонка «Наборы» должна открывать выпадающий список пресетов.");
    }

    // Оставшиеся чекбоксы попапа «Размещение» (значения из PlacementValues) пишут Rule.Placements.
    // Реальные хендлеры OnPlacementButtonClick/OnPlacementOkClick гоняются через reflection:
    // это UI-поведение без показа окна, хендлеры private.
    [Fact]
    public void PlacementPopup_ValueCheckBoxes_WritePlacements()
    {
        Exception? err = null;
        string? placements = null;

        var thread = new Thread(() =>
        {
            try
            {
                var src = new RuleSet { Name = "N" };
                src.Rules.Add(new Rule());
                var win = new RuleSetEditWindow(src,
                    new List<string>(), new List<string>(), new List<string>(),
                    new List<string> { "Стойка", "Ригель" }, new List<string>());
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var rule = win.GetResult().Rules[0];

                // Клик по кнопке «Размещение»: сеет список значений из PlacementValues.
                typeof(RuleSetEditWindow).GetMethod("OnPlacementButtonClick", flags)!
                    .Invoke(win, new object[] { new Button { DataContext = rule }, new RoutedEventArgs() });

                // Отмечаем одну галочку «Стойка» в списке значений.
                var list = (ItemsControl)typeof(RuleSetEditWindow).GetField("PlacementList", flags)!.GetValue(win)!;
                foreach (var item in (System.Collections.IEnumerable)list.ItemsSource!)
                {
                    var type = item.GetType();
                    if ((string)type.GetProperty("Value")!.GetValue(item)! == "Стойка")
                        type.GetProperty("IsChecked")!.SetValue(item, true);
                }

                // OK: отмеченные значения складываются в Rule.Placements.
                typeof(RuleSetEditWindow).GetMethod("OnPlacementOkClick", flags)!
                    .Invoke(win, new object[] { new Button(), new RoutedEventArgs() });

                placements = win.GetResult().Rules[0].Placements;
            }
            catch (Exception ex) { err = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (err != null) throw err;
        Assert.Equal("Стойка", placements);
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

    private static T? FindLogical<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T t) return t;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject d)
            {
                var found = FindLogical<T>(d);
                if (found != null) return found;
            }
        return null;
    }
}

