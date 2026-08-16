using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Amber.Shared.UI;

namespace StageFiller;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private ResultWindow _resultWindow;

    // ponytail: вся механика таблицы наборов (drag&drop, автопрокрутка, подавление клик-скролла,
    // align-left, выделение ветвей, hover-expand) — в общем RuleSetsGridBehavior (Shared).
    private readonly RuleSetsGridBehavior _behavior;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;
        RestoreLayout();

        _behavior = new RuleSetsGridBehavior(RuleSetsGrid)
        {
            AllGroups = () => _vm.RuleSets.Select(rs => rs.Group ?? "").Distinct().ToList(),
            AssignGroup = _vm.AssignGroup,
            ReparentGroup = _vm.ReparentGroup,
        };
        _behavior.Attach(this);
    }

    private void ColumnSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (mainGrid.ColumnDefinitions.Count > 0)
        {
            LayoutStore.SetDouble("LeftColumnWidth", mainGrid.ColumnDefinitions[0].Width.Value);
            LayoutStore.Save();
        }
    }

    private void RestoreLayout()
    {
        var h0 = LayoutStore.GetDouble("RuleSets", 0);
        if (h0 > 0)
            ContentGrid.RowDefinitions[1].Height = new GridLength(h0);

        var lw = LayoutStore.GetDouble("LeftColumnWidth", 0);
        if (lw > 0 && mainGrid.ColumnDefinitions.Count > 0)
            mainGrid.ColumnDefinitions[0].Width = new GridLength(lw);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.HasUnsavedChanges)
            SaveRules();
        LayoutStore.SetDouble("RuleSets", ContentGrid.RowDefinitions[1].Height.Value);
        if (mainGrid.ColumnDefinitions.Count > 0)
            LayoutStore.SetDouble("LeftColumnWidth", mainGrid.ColumnDefinitions[0].Width.Value);
        LayoutStore.Save();
        base.OnClosing(e);
    }

    private void OnOpenFileClick(object sender, RoutedEventArgs e)
    {
        var dir = LayoutStore.GetString("XlsxDir", "");
        var dlg = new OpenFileDialog { Filter = "Файлы данных|*.xlsx;*.sqlite|Excel|*.xlsx|SQLite|*.sqlite|Все файлы|*.*", InitialDirectory = dir };
        if (dlg.ShowDialog() == true)
        {
            _vm.OpenFile(dlg.FileName);
            LayoutStore.SetString("XlsxDir", Path.GetDirectoryName(dlg.FileName));
            LayoutStore.Save();
        }
    }

    private void OnOpenRulesClick(object sender, RoutedEventArgs e)
    {
        var dir = LayoutStore.GetString("RulesDir", "");
        var dlg = new OpenFileDialog { Filter = "JSON|*.json|Все файлы|*.*", InitialDirectory = dir };
        if (dlg.ShowDialog() == true)
        {
            _vm.OpenRulesFile(dlg.FileName);
            LayoutStore.SetString("RulesDir", Path.GetDirectoryName(dlg.FileName));
            LayoutStore.Save();
        }
    }

    private void OnSaveRulesClick(object sender, RoutedEventArgs e) => SaveRules();

    private void OnPresetsClick(object sender, RoutedEventArgs e)
    {
        var src = _vm.GetDropdownSources();
        var win = new PresetsWindow(src.Sets, null, SetConfigStore.DefaultPath) { Owner = this };
        win.ShowDialog();
    }

    private void SaveRules()
    {
        if (!_vm.HasRulesFilePath)
        {
            MessageBox.Show(
                "Сначала откройте файл правил (кнопка «Открыть правила…»).\nБез открытого файла сохранение запрещено.",
                "Нет файла правил", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _vm.SaveRules();
    }

    private void OnAddRuleSetClick(object sender, RoutedEventArgs e) => AddNewRuleSet();

    private void AddNewRuleSet()
    {
        var src = _vm.GetDropdownSources();
        var win = new RuleSetEditWindow(new RuleSet(),
            src.Planes, src.Floors, src.Racks, src.Placements, src.Sets)
        { Owner = this };
        if (win.ShowDialog() == true)
        {
            var result = win.GetResult();
            _vm.AddRuleSet(result);
            _vm.SelectedRuleSet = result;
            _vm.MarkDirty();
        }
    }

    private void OnEditRuleSetClick(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedRuleSet == null) return;
        var src = _vm.GetDropdownSources();
        var clone = _vm.SelectedRuleSet.Clone();
        var win = new RuleSetEditWindow(clone,
            src.Planes, src.Floors, src.Racks, src.Placements, src.Sets)
        { Owner = this };
        if (win.ShowDialog() == true)
        {
            var result = win.GetResult();
            var idx = _vm.RuleSets.IndexOf(_vm.SelectedRuleSet);
            _vm.RuleSets[idx] = result;
            _vm.SelectedRuleSet = result;
            _vm.MarkDirty();
        }
    }

    private void OnDeleteRuleSetClick(object sender, RoutedEventArgs e) => DeleteSelectedRuleSets();

    private void DeleteSelectedRuleSets()
    {
        var selected = RuleSetsGrid.SelectedItems.Cast<RuleSet>().ToList();
        if (selected.Count == 0) return;
        var msg = selected.Count == 1
            ? $"Удалить набор правил «{selected[0].Name}»?"
            : $"Удалить выбранные наборы правил ({selected.Count} шт.)?";
        if (MessageBox.Show(msg, "Подтверждение удаления",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        foreach (var rs in selected)
            _vm.RuleSets.Remove(rs);
        _vm.SelectedRuleSet = null;
        _vm.MarkDirty();
    }

    private void DuplicateSelectedRuleSets()
    {
        var selected = RuleSetsGrid.SelectedItems.Cast<RuleSet>().ToList();
        if (selected.Count == 0) return;
        foreach (var rs in selected)
        {
            var clone = rs.Clone();
            clone.Name = rs.Name + " (копия)";
            _vm.AddRuleSet(clone);
        }
        _vm.MarkDirty();
    }

    private void OnRuleSetsPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && RuleSetsGrid.SelectedItems.Count > 0)
        {
            DeleteSelectedRuleSets();
            e.Handled = true;
        }
    }

    private void OnRuleSetsPreviewRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        var row = RuleSetsGridBehavior.FindAncestor<DataGridRow>(source);
        if (row?.Item is not RuleSet rs) return;
        if (RuleSetsGrid.SelectedItems.Contains(rs)) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            return;
        RuleSetsGrid.SelectedItems.Clear();
        RuleSetsGrid.SelectedItem = rs;
    }

    private void OnContextCreate(object sender, RoutedEventArgs e) => AddNewRuleSet();
    private void OnContextEdit(object sender, RoutedEventArgs e) => OnEditRuleSetClick(sender, e);
    private void OnContextDuplicate(object sender, RoutedEventArgs e) => DuplicateSelectedRuleSets();
    private void OnContextDelete(object sender, RoutedEventArgs e) => DeleteSelectedRuleSets();

    private void OnContextAssignGroup(object sender, RoutedEventArgs e)
    {
        var selected = RuleSetsGrid.SelectedItems.Cast<RuleSet>().ToList();
        if (selected.Count == 0) return;
        var currentGroup = selected[0].Group ?? "";
        var win = new GroupAssignWindow(currentGroup, _vm.GetGroups()) { Owner = this };
        if (win.ShowDialog() == true)
            _vm.AssignGroup(selected, win.SelectedGroup);
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e)
    {
        if (_behavior.SelectedGroupsCount > 0)
            _vm.MoveGroups(_behavior.SelectedGroups.ToList(), -1);
        else
        {
            var selected = RuleSetsGrid.SelectedItems.Cast<RuleSet>().ToList();
            if (selected.Count > 0)
                _vm.MoveItems(selected, -1);
        }
    }

    private void OnMoveDownClick(object sender, RoutedEventArgs e)
    {
        if (_behavior.SelectedGroupsCount > 0)
            _vm.MoveGroups(_behavior.SelectedGroups.ToList(), 1);
        else
        {
            var selected = RuleSetsGrid.SelectedItems.Cast<RuleSet>().ToList();
            if (selected.Count > 0)
                _vm.MoveItems(selected, 1);
        }
    }

    // --- форварды XAML-хендлеров в общий RuleSetsGridBehavior ---

    private void OnGroupHeaderClick(object sender, MouseButtonEventArgs e) => _behavior.OnGroupHeaderClick(sender, e);
    private void OnGroupHeaderMouseMove(object sender, MouseEventArgs e) => _behavior.OnGroupHeaderMouseMove(sender, e);
    private void OnGroupHeaderDragEnter(object sender, DragEventArgs e) => _behavior.OnGroupHeaderDragEnter(sender, e);
    private void OnGroupHeaderDragOver(object sender, DragEventArgs e) => _behavior.OnGroupHeaderDragOver(sender, e);
    private void OnGroupHeaderDragLeave(object sender, DragEventArgs e) => _behavior.OnGroupHeaderDragLeave(sender, e);
    private void OnGroupHeaderDrop(object sender, DragEventArgs e) => _behavior.OnGroupHeaderDrop(sender, e);
    private void OnGroupHeaderBorderLoaded(object sender, RoutedEventArgs e) => _behavior.OnGroupHeaderBorderLoaded(sender, e);
    private void OnRuleSetsGridPreviewLeftDown(object sender, MouseButtonEventArgs e) => _behavior.OnRuleSetsGridPreviewLeftDown(sender, e);
    private void OnRuleSetsGridMouseMove(object sender, MouseEventArgs e) => _behavior.OnRuleSetsGridMouseMove(sender, e);

    // --- сворачивание ветвей: персистентность в MainViewModel.CollapsedGroups ---

    private void OnGroupHeaderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander exp && !RuleSetsGridBehavior.IsSentinelGroup(exp))
        {
            var path = RuleSetsGridBehavior.GetGroupPath(exp);
            exp.IsExpanded = !_vm.CollapsedGroups.Contains(path);
        }
    }

    private void OnGroupExpanded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander exp && exp.IsLoaded && !RuleSetsGridBehavior.IsSentinelGroup(exp))
        {
            var path = RuleSetsGridBehavior.GetGroupPath(exp);
            if (_vm.CollapsedGroups.Remove(path))
                _vm.SaveCollapsedGroups();
        }
    }

    private void OnGroupCollapsed(object sender, RoutedEventArgs e)
    {
        if (sender is Expander exp && exp.IsLoaded && !RuleSetsGridBehavior.IsSentinelGroup(exp))
        {
            var path = RuleSetsGridBehavior.GetGroupPath(exp);
            if (_vm.CollapsedGroups.Add(path))
                _vm.SaveCollapsedGroups();
        }
    }

    private void OnRuleSetEnabledChanged(object sender, RoutedEventArgs e)
    {
        // ТЗ: эксклюзивность и stale-флаг — в VM (тестируется).
        // В режиме «Несколько» остальные наборы не выключаются.
        if (sender is CheckBox { DataContext: RuleSet rs })
            _vm.SetRuleSetEnabled(rs, rs.IsEnabled);
    }

    private void OnMultiSelectToggleClick(object sender, RoutedEventArgs e)
    {
        _vm.MultiSelectEnabled = !_vm.MultiSelectEnabled;
        UpdateMultiButton();
    }

    private static readonly Brush MultiOnBrush = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

    private void UpdateMultiButton()
    {
        if (_vm.MultiSelectEnabled)
        {
            MultiSelectButton.Background = MultiOnBrush;
            MultiSelectButton.Foreground = Brushes.White;
        }
        else
        {
            // ponytail: null убирает текст кнопки (TextBlock.Foreground становится null) — ClearValue возвращает дефолт темы.
            MultiSelectButton.ClearValue(Button.BackgroundProperty);
            MultiSelectButton.ClearValue(Button.ForegroundProperty);
        }
    }

    private void OnShowResultClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasData)
        {
            MessageBox.Show("Сначала откройте файл .xlsx и выберите лист.", "Нет данных",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ShouldWarnNoRulesSelected(_vm.RuleSets)
            && MessageBox.Show(
                "Правила загружены, но не выбран ни один набор фильтров.\r\nБудет показан результат по всем данным.\r\nОтмена — вернуться и выбрать набор.",
                "Фильтры не выбраны", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }
        if (_vm.EnabledRuleSetCount > 1)
        {
            MessageBox.Show($"Выбрано несколько наборов фильтров ({_vm.EnabledRuleSetCount} шт.).",
                "Предупреждение", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        _vm.OnResultsShown();
        UpdateMultiButton();
        if (_resultWindow == null || !_resultWindow.IsLoaded)
        {
            _resultWindow = new ResultWindow(_vm) { Owner = null };
            _resultWindow.Show();
        }
        else
        {
            _resultWindow.Activate();
        }
    }

    // Правила загружены, но ни один набор фильтров не включён — результат пойдёт по всем данным.
    internal static bool ShouldWarnNoRulesSelected(System.Collections.Generic.IReadOnlyCollection<RuleSet> ruleSets)
        => ruleSets.Count > 0 && !ruleSets.Any(rs => rs.IsEnabled);
}
