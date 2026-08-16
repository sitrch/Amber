using System;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Amber.Shared.Models;
using StageFiller;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Регрессия: при дублировании набора правил view.Refresh() перегенерирует контейнеры групп.
/// В шаблоне StageFiller IsExpanded=True задан Style-setter'ом (применяется после подключения
/// обработчика Expanded), поэтому синтетическое событие Expanded сбрасывало CollapsedGroups,
/// и все группы раскрывались. Проверяем, что свёрнутые группы остаются свёрнутыми.
/// </summary>
public class GroupCollapseStateTests
{
    [Fact]
    public void DuplicateRuleSet_KeepsCollapsedGroups()
    {
        Exception? err = null;
        var ok = false;

        var thread = new Thread(() =>
        {
            try
            {
                var win = new MainWindow { Width = 800, Height = 600, ShowActivated = false };
                win.Show();
                win.UpdateLayout();
                Pump(win);

                var vm = GetVm(win);
                vm.CollapsedGroups.Clear();
                vm.RuleSets.Add(new RuleSet { Name = "A1", Group = "A", OrderInGroup = 0 });
                vm.RuleSets.Add(new RuleSet { Name = "A2", Group = "A", OrderInGroup = 1 });
                vm.RuleSets.Add(new RuleSet { Name = "B1", Group = "B", OrderInGroup = 0 });
                vm.RuleSets.Add(new RuleSet { Name = "B2", Group = "B", OrderInGroup = 1 });
                Pump(win);

                vm.CollapsedGroups.Add("A");
                vm.CollapsedGroups.Add("B");

                // путь дублирования: AddRuleSet -> view.Refresh() перегенерирует GroupItem
                vm.AddRuleSet(new RuleSet { Name = "A3", Group = "A" });
                Pump(win);

                ok = vm.CollapsedGroups.Contains("A") && vm.CollapsedGroups.Contains("B");
                win.Close();
            }
            catch (Exception ex) { err = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (err != null) throw err;
        Assert.True(ok,
            "После дублирования набора правил свернутые группы раскрылись (view.Refresh() затёр CollapsedGroups).");
    }

    private static MainViewModel GetVm(MainWindow win)
        => (MainViewModel)typeof(MainWindow)
            .GetField("_vm", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(win)!;

    private static void Pump(Window win)
    {
        var frame = new DispatcherFrame();
        win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        win.UpdateLayout();
    }
}
