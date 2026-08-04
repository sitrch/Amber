using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Amber.Shared.UI;
using LinearCut.Models;
using Microsoft.Win32;

namespace LinearCut.Controls
{
    public partial class RuleSetControl : UserControl
    {
        public ObservableCollection<RuleSet> RuleSets { get; } = new();

        private readonly RuleSetSelection _selection;

        private string _rulesFilePath = "";
        public string RulesFilePath => _rulesFilePath;
        public bool HasRules => RuleSets.Count > 0;

        public event EventHandler? RulesChanged;

        private string _dbPath = "";
        public string DbPath
        {
            get => _dbPath;
            set
            {
                _dbPath = value ?? "";
                SyncGroupOrder();
                CollectionViewSource.GetDefaultView(RuleSets).Refresh();
            }
        }

        private readonly HashSet<string> _selectedGroups = new();
        private readonly Dictionary<string, Border> _groupHeaderBorders = new();
        private static readonly Brush SelectedGroupBrush = new SolidColorBrush(Color.FromRgb(0xCA, 0xE5, 0xFF));

        private readonly List<string> _groupOrder = new();
        public HashSet<string> CollapsedGroups { get; } = new();

        public RuleSetControl()
        {
            InitializeComponent();
            dgRuleSets.ItemsSource = RuleSets;

            LoadCollapsedGroups();
            LoadGroupOrder();

            var view = CollectionViewSource.GetDefaultView(RuleSets);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            ((ListCollectionView)view).CustomSort = new RuleSetComparer(this);

            dgRuleSets.SelectionChanged += OnRuleSetsSelectionChanged;
            _selection = new RuleSetSelection(RuleSets);
        }

        public List<RuleSet> GetEnabledRuleSets() => RuleSets.Where(rs => rs.IsEnabled).ToList();
        public List<RuleSet> GetAllRuleSets() => RuleSets.ToList();

        // --- Режим «Несколько» ---

        public bool MultiSelectEnabled => _selection.MultiSelectEnabled;
        public int EnabledRuleSetCount => _selection.EnabledRuleSetCount;
        public bool HasMultipleRuleSetsEnabled => _selection.HasMultipleRuleSetsEnabled;

        public void ResetMultiSelect()
        {
            _selection.ResetMultiSelect();
            UpdateMultiButtonVisual();
        }

        private static readonly Brush MultiOnBrush = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

        private void OnMultiSelectToggleClick(object sender, RoutedEventArgs e)
        {
            _selection.MultiSelectEnabled = !_selection.MultiSelectEnabled;
            UpdateMultiButtonVisual();
        }

        private void UpdateMultiButtonVisual()
        {
            if (MultiSelectButton == null) return;
            var on = _selection.MultiSelectEnabled;
            MultiSelectButton.Background = on ? MultiOnBrush : Brushes.White;
            MultiSelectButton.Foreground = on ? Brushes.White : Brushes.Black;
            MultiSelectButton.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
        }

        // --- Group ordering ---

        private class RuleSetComparer(RuleSetControl ctrl) : System.Collections.IComparer
        {
            public int Compare(object x, object y)
            {
                if (x is not RuleSet a || y is not RuleSet b) return 0;
                var cmp = ctrl.GroupOrderIndex(a.Group ?? "")
                           .CompareTo(ctrl.GroupOrderIndex(b.Group ?? ""));
                return cmp != 0 ? cmp : a.OrderInGroup.CompareTo(b.OrderInGroup);
            }
        }

        private void LoadCollapsedGroups()
        {
            var saved = LayoutStore.GetString("LinearCutCollapsedGroups", "");
            if (!string.IsNullOrEmpty(saved))
                foreach (var g in saved.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    CollapsedGroups.Add(g);
        }

        public void SaveCollapsedGroups()
        {
            LayoutStore.SetString("LinearCutCollapsedGroups", string.Join("\n", CollapsedGroups));
            LayoutStore.Save();
        }

        private void LoadGroupOrder()
        {
            var saved = LayoutStore.GetString("LinearCutGroupOrder", "");
            if (!string.IsNullOrEmpty(saved))
                _groupOrder.AddRange(saved.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }

        private void SaveGroupOrder()
        {
            LayoutStore.SetString("LinearCutGroupOrder", string.Join("\n", _groupOrder));
            LayoutStore.Save();
        }

        private void SyncGroupOrder()
        {
            var existing = RuleSets.Select(rs => rs.Group ?? "").Distinct().ToHashSet();
            _groupOrder.RemoveAll(g => !existing.Contains(g));
            foreach (var g in existing.Where(g => !_groupOrder.Contains(g)).OrderBy(g => g))
                _groupOrder.Add(g);
        }

        internal int GroupOrderIndex(string g)
        {
            var idx = _groupOrder.IndexOf(g);
            return idx >= 0 ? idx : _groupOrder.Count;
        }

        public List<string> GetGroups()
        {
            SyncGroupOrder();
            return _groupOrder.Where(g => !string.IsNullOrEmpty(g)).ToList();
        }

        private int NextOrderInGroup(string group) =>
            RuleSets.Where(r => r.Group == group)
                    .Select(r => r.OrderInGroup)
                    .DefaultIfEmpty(-1)
                    .Max() + 1;

        private void RefreshView()
        {
            SyncGroupOrder();
            CollectionViewSource.GetDefaultView(RuleSets).Refresh();
        }

        public void AddRuleSet(RuleSet rs)
        {
            rs.OrderInGroup = NextOrderInGroup(rs.Group ?? "");
            RuleSets.Add(rs);
            RefreshView();
        }

        public void AssignGroup(List<RuleSet> items, string groupName)
        {
            var changed = items.Where(i => i.Group != groupName).ToList();
            if (changed.Count == 0) return;
            var baseOrder = NextOrderInGroup(groupName);
            for (int i = 0; i < changed.Count; i++)
            {
                changed[i].Group = groupName;
                changed[i].OrderInGroup = baseOrder + i;
            }
            RefreshView();
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        public void MoveGroups(List<string> groups, int direction)
        {
            SyncGroupOrder();
            var ordered = direction < 0
                ? groups.OrderBy(GroupOrderIndex).ToList()
                : groups.OrderByDescending(GroupOrderIndex).ToList();
            var changed = false;
            foreach (var g in ordered)
            {
                var idx = _groupOrder.IndexOf(g);
                var newIdx = idx + direction;
                if (newIdx < 0 || newIdx >= _groupOrder.Count) continue;
                if (groups.Contains(_groupOrder[newIdx])) continue;
                (_groupOrder[idx], _groupOrder[newIdx]) = (_groupOrder[newIdx], _groupOrder[idx]);
                changed = true;
            }
            if (changed)
            {
                RefreshView();
                SaveGroupOrder();
                RulesChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void MoveItems(List<RuleSet> selected, int direction)
        {
            var changed = false;
            foreach (var grp in selected.GroupBy(i => i.Group ?? ""))
            {
                var groupItems = RuleSets
                    .Where(rs => (rs.Group ?? "") == grp.Key)
                    .OrderBy(rs => rs.OrderInGroup)
                    .ToList();

                var ordered = direction < 0
                    ? grp.OrderBy(i => i.OrderInGroup).ToList()
                    : grp.OrderByDescending(i => i.OrderInGroup).ToList();

                foreach (var item in ordered)
                {
                    var idx = groupItems.IndexOf(item);
                    var newIdx = idx + direction;
                    if (newIdx < 0 || newIdx >= groupItems.Count) continue;
                    if (selected.Contains(groupItems[newIdx])) continue;
                    (item.OrderInGroup, groupItems[newIdx].OrderInGroup) =
                        (groupItems[newIdx].OrderInGroup, item.OrderInGroup);
                    (groupItems[idx], groupItems[newIdx]) = (groupItems[newIdx], groupItems[idx]);
                    changed = true;
                }
            }
            if (changed)
            {
                RefreshView();
                RulesChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // --- Rule set file open/save ---

        private void OnOpenRulesClick(object sender, RoutedEventArgs e)
        {
            var dir = LayoutStore.GetString("LinearCutRulesDir", "");
            var dlg = new OpenFileDialog { Filter = "JSON|*.json|Все файлы|*.*", InitialDirectory = dir };
            if (dlg.ShowDialog() != true) return;

            var errors = RuleSetStore.Validate(dlg.FileName);
            if (errors.Count > 0)
            {
                MessageBox.Show(
                    "Ошибки в файле правил:\n\n" +
                    string.Join("\n", errors.Select((er, i) => $"{i + 1}. {er}")),
                    "Предупреждение", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _rulesFilePath = dlg.FileName;

            // ponytail: IsEnabled не персистится (JsonIgnore) → открытие не применяет правила.
            // Пересчёт нужен только если был активный фильтр — его надо снять.
            var wasFiltering = RuleSets.Any(rs => rs.IsEnabled);
            RuleSets.Clear();
            foreach (var rs in RuleSetStore.Load(dlg.FileName))
                RuleSets.Add(rs);
            RefreshView();
            if (wasFiltering)
                RulesChanged?.Invoke(this, EventArgs.Empty);

            LayoutStore.SetString("LinearCutRulesDir", Path.GetDirectoryName(dlg.FileName));
            LayoutStore.Save();
        }

        private void OnSaveRulesClick(object sender, RoutedEventArgs e)
        {
            string path = _rulesFilePath;
            if (string.IsNullOrEmpty(path))
            {
                var dir = LayoutStore.GetString("LinearCutRulesDir", "");
                var dlg = new SaveFileDialog { Filter = "JSON|*.json", FileName = "rulesets.json", InitialDirectory = dir };
                if (dlg.ShowDialog() != true) return;
                path = dlg.FileName;
                _rulesFilePath = path;
                LayoutStore.SetString("LinearCutRulesDir", Path.GetDirectoryName(path));
                LayoutStore.Save();
            }
            RuleSetStore.Save(path, RuleSets.ToList());
            MessageBox.Show("Правила сохранены.", "Сохранение", MessageBoxButton.OK, MessageBoxImage.Information);
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        // --- Dropdown sources ---

        private (List<string> planes,
                 List<string> floors,
                 List<string> racks,
                 List<string> placements,
                 List<string> sets) GetDropdownSources()
        {
            if (string.IsNullOrEmpty(_dbPath))
                return (new(), new(), new(), new(), new());
            return (RuleFilter.Distinct(_dbPath, "plane"),
                    RuleFilter.Distinct(_dbPath, "floor"),
                    RuleFilter.Distinct(_dbPath, "rack"),
                    RuleFilter.Distinct(_dbPath, "placement"),
                    RuleFilter.Distinct(_dbPath, "set_name"));
        }

        // --- CRUD ---

        private void AddNewRuleSet()
        {
            if (string.IsNullOrEmpty(_dbPath))
            {
                MessageBox.Show("Сначала откройте файл данных.", "Нет данных", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var src = GetDropdownSources();
            var win = new RuleSetEditWindow(new RuleSet(),
                src.planes, src.floors, src.racks, src.placements, src.sets)
            { Owner = Window.GetWindow(this) };
            if (win.ShowDialog() == true)
            {
                var result = win.GetResult();
                AddRuleSet(result);
                RulesChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void EditSelected()
        {
            if (dgRuleSets.SelectedItem is not RuleSet selected) return;
            if (string.IsNullOrEmpty(_dbPath))
            {
                MessageBox.Show("Сначала откройте файл данных.", "Нет данных", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var src = GetDropdownSources();
            var clone = selected.Clone();
            var win = new RuleSetEditWindow(clone,
                src.planes, src.floors, src.racks, src.placements, src.sets)
            { Owner = Window.GetWindow(this) };
            if (win.ShowDialog() == true)
            {
                var result = win.GetResult();
                var idx = RuleSets.IndexOf(selected);
                RuleSets[idx] = result;
                RefreshView();
                RulesChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void DeleteSelectedRuleSets()
        {
            var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
            if (selected.Count == 0) return;
            var msg = selected.Count == 1
                ? $"Удалить набор правил «{selected[0].Name}»?"
                : $"Удалить выбранные наборы правил ({selected.Count} шт.)?";
            if (MessageBox.Show(msg, "Подтверждение удаления",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            foreach (var rs in selected)
                RuleSets.Remove(rs);
            RefreshView();
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        private void DuplicateSelectedRuleSets()
        {
            var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
            if (selected.Count == 0) return;
            foreach (var rs in selected)
            {
                var clone = rs.Clone();
                clone.Name = rs.Name + " (копия)";
                AddRuleSet(clone);
            }
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        // --- Button handlers ---

        private void OnAddClick(object sender, RoutedEventArgs e) => AddNewRuleSet();
        private void OnEditClick(object sender, RoutedEventArgs e) => EditSelected();
        private void OnDeleteClick(object sender, RoutedEventArgs e) => DeleteSelectedRuleSets();

        private void OnMoveUpClick(object sender, RoutedEventArgs e)
        {
            if (_selectedGroups.Count > 0)
                MoveGroups(_selectedGroups.ToList(), -1);
            else
            {
                var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
                if (selected.Count > 0)
                    MoveItems(selected, -1);
            }
        }

        private void OnMoveDownClick(object sender, RoutedEventArgs e)
        {
            if (_selectedGroups.Count > 0)
                MoveGroups(_selectedGroups.ToList(), 1);
            else
            {
                var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
                if (selected.Count > 0)
                    MoveItems(selected, 1);
            }
        }

        // --- Context menu ---

        private void OnContextCreate(object sender, RoutedEventArgs e) => AddNewRuleSet();
        private void OnContextEdit(object sender, RoutedEventArgs e) => EditSelected();
        private void OnContextDuplicate(object sender, RoutedEventArgs e) => DuplicateSelectedRuleSets();
        private void OnContextDelete(object sender, RoutedEventArgs e) => DeleteSelectedRuleSets();

        private void OnContextAssignGroup(object sender, RoutedEventArgs e)
        {
            var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
            if (selected.Count == 0) return;
            var currentGroup = selected[0].Group ?? "";
            var win = new GroupAssignWindow(currentGroup, GetGroups()) { Owner = Window.GetWindow(this) };
            if (win.ShowDialog() == true)
                AssignGroup(selected, win.SelectedGroup);
        }

        // --- Keyboard / right-click ---

        private void OnRuleSetsPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete && dgRuleSets.SelectedItems.Count > 0)
            {
                DeleteSelectedRuleSets();
                e.Handled = true;
            }
        }

        private void OnRuleSetsPreviewRightMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source) return;
            var row = FindAncestor<DataGridRow>(source);
            if (row?.Item is not RuleSet rs) return;
            if (dgRuleSets.SelectedItems.Contains(rs)) return;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                return;
            dgRuleSets.SelectedItems.Clear();
            dgRuleSets.SelectedItem = rs;
        }

        private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null && d is not T)
                d = VisualTreeHelper.GetParent(d);
            return d as T;
        }

        // --- Group header selection / collapse ---

        private void OnGroupHeaderBorderLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not Border border) return;
            var exp = FindAncestor<Expander>(border);
            if (exp?.DataContext is not CollectionViewGroup cvg) return;
            var name = cvg.Name as string ?? "";
            _groupHeaderBorders[name] = border;
            border.Background = _selectedGroups.Contains(name) ? SelectedGroupBrush : Brushes.Transparent;
            border.Unloaded += OnGroupHeaderBorderUnloaded;
        }

        private void OnGroupHeaderBorderUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is not Border border) return;
            var exp = FindAncestor<Expander>(border);
            if (exp?.DataContext is CollectionViewGroup cvg)
                _groupHeaderBorders.Remove(cvg.Name as string ?? "");
            border.Unloaded -= OnGroupHeaderBorderUnloaded;
        }

        private void OnGroupHeaderClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border border) return;
            var exp = FindAncestor<Expander>(border);
            if (exp?.DataContext is not CollectionViewGroup cvg) return;
            var name = cvg.Name as string ?? "";

            e.Handled = true;
            dgRuleSets.SelectedItems.Clear();

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (!_selectedGroups.Remove(name))
                    _selectedGroups.Add(name);
            }
            else
            {
                _selectedGroups.Clear();
                _selectedGroups.Add(name);
            }
            UpdateGroupVisuals();
        }

        private void OnRuleSetsSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count > 0 && _selectedGroups.Count > 0)
            {
                _selectedGroups.Clear();
                UpdateGroupVisuals();
            }
        }

        private void UpdateGroupVisuals()
        {
            foreach (var (name, border) in _groupHeaderBorders)
                if (border != null)
                    border.Background = _selectedGroups.Contains(name) ? SelectedGroupBrush : Brushes.Transparent;
        }

        private void OnGroupHeaderLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Expander exp && exp.DataContext is CollectionViewGroup cvg)
            {
                var name = cvg.Name as string ?? "";
                exp.IsExpanded = !CollapsedGroups.Contains(name);
            }
        }

        private void OnGroupExpanded(object sender, RoutedEventArgs e)
        {
            if (sender is Expander exp && exp.DataContext is CollectionViewGroup cvg)
            {
                var name = cvg.Name as string ?? "";
                if (CollapsedGroups.Remove(name))
                    SaveCollapsedGroups();
            }
        }

        private void OnGroupCollapsed(object sender, RoutedEventArgs e)
        {
            if (sender is Expander exp && exp.DataContext is CollectionViewGroup cvg)
            {
                var name = cvg.Name as string ?? "";
                if (CollapsedGroups.Add(name))
                    SaveCollapsedGroups();
            }
        }

        private void OnRuleSetEnabledChanged(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.DataContext is RuleSet rs)
                _selection.SetEnabled(rs, cb.IsChecked == true);
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
