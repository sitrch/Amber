using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Amber.Shared.Models;
using LinearCut.Controls;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Поведенческий тест: при дублировании набора правил view.Refresh() перегенерирует
/// контейнеры групп. Свёрнутые группы должны остаться свёрнутыми (CollapsedGroups не
/// должен затираться синтетическими событиями Expanded шаблона).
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
                var ctrl = new RuleSetControl();
                ctrl.CollapsedGroups.Clear();
                ctrl.RuleSets.Add(new RuleSet { Name = "A1", Group = "A", OrderInGroup = 0 });
                ctrl.RuleSets.Add(new RuleSet { Name = "A2", Group = "A", OrderInGroup = 1 });
                ctrl.RuleSets.Add(new RuleSet { Name = "B1", Group = "B", OrderInGroup = 0 });
                ctrl.RuleSets.Add(new RuleSet { Name = "B2", Group = "B", OrderInGroup = 1 });

                var win = new Window { Content = ctrl, Width = 800, Height = 600, ShowActivated = false };
                win.Show();
                win.UpdateLayout();
                Pump(win);

                ctrl.CollapsedGroups.Add("A");
                ctrl.CollapsedGroups.Add("B");

                // путь дублирования: AddRuleSet -> view.Refresh() перегенерирует GroupItem
                ctrl.AddRuleSet(new RuleSet { Name = "A3", Group = "A" });
                Pump(win);

                ok = ctrl.CollapsedGroups.Contains("A") && ctrl.CollapsedGroups.Contains("B");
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

    private static void Pump(Window win)
    {
        var frame = new DispatcherFrame();
        win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        win.UpdateLayout();
    }
}
