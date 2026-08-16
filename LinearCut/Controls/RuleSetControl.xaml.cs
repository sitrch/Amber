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
using System.Windows.Controls.Primitives;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Amber.Shared.UI;
using LinearCut.Config;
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

        public HashSet<string> CollapsedGroups { get; } = new();

        // ponytail: порядок групп/мутации и механика грида — в общих классах (Shared).
        private readonly RuleSetGrouping _grouping;
        private readonly RuleSetsGridBehavior _behavior;

        public RuleSetControl()
        {
            InitializeComponent();
            dgRuleSets.ItemsSource = RuleSets;

            _grouping = new RuleSetGrouping(() => RuleSets);
            LoadCollapsedGroups();
            LoadGroupOrder();

            var view = CollectionViewSource.GetDefaultView(RuleSets);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group0"));
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group1"));
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group2"));
            ((ListCollectionView)view).CustomSort = _grouping.CreateComparer();

            _selection = new RuleSetSelection(RuleSets);

            _behavior = new RuleSetsGridBehavior(dgRuleSets)
            {
                AllGroups = () => RuleSets.Select(rs => rs.Group ?? "").Distinct().ToList(),
                AssignGroup = AssignGroup,
                ReparentGroup = (src, tgt) => ReparentGroup(src, tgt),
            };

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        // ponytail: поведение грида подключается к окну при первой загрузке и отключается при выгрузке.
        private void OnLoaded(object sender, RoutedEventArgs e) => _behavior.Attach(Window.GetWindow(this));
        private void OnUnloaded(object sender, RoutedEventArgs e) => _behavior.Detach();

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

        // --- Group ordering (делегировано в RuleSetGrouping) ---

        private void LoadCollapsedGroups()
        {
            var saved = LayoutStore.GetString("CollapsedGroups", "");
            if (!string.IsNullOrEmpty(saved))
                foreach (var g in saved.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    CollapsedGroups.Add(g);
        }

        public void SaveCollapsedGroups()
        {
            LayoutStore.SetString("CollapsedGroups", string.Join("\n", CollapsedGroups));
            LayoutStore.Save();
        }

        private void LoadGroupOrder()
        {
            var saved = LayoutStore.GetString("GroupOrder", "");
            if (!string.IsNullOrEmpty(saved))
                foreach (var g in saved.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    _grouping.GroupOrder.Add(g);
        }

        private void SaveGroupOrder()
        {
            LayoutStore.SetString("GroupOrder", string.Join("\n", _grouping.GroupOrder));
            LayoutStore.Save();
        }

        private void SyncGroupOrder() => _grouping.SyncGroupOrder();

        public List<string> GetGroups() => _grouping.GetGroups();

        private void RefreshView()
        {
            _grouping.SyncGroupOrder();
            CollectionViewSource.GetDefaultView(RuleSets).Refresh();
        }

        public void AddRuleSet(RuleSet rs)
        {
            _grouping.AddRuleSet(rs);
            RuleSets.Add(rs);
            RefreshView();
        }

        public void AssignGroup(List<RuleSet> items, string path)
        {
            if (_grouping.AssignGroup(items, path))
            {
                RefreshView();
                AutoSaveRules();
            }
        }

        // ponytail: nested group move. Siblings = groups with same parent, swap within siblings.
        public void MoveGroups(List<string> groupPaths, int direction)
        {
            if (_grouping.MoveGroups(groupPaths, direction))
            {
                RefreshView();
                SaveGroupOrder();
                AutoSaveRules();
            }
        }

        public void MoveItems(List<RuleSet> selected, int direction)
        {
            if (_grouping.MoveItems(selected, direction))
            {
                RefreshView();
                AutoSaveRules();
            }
        }

        public void ReparentGroup(string sourcePath, string targetParentPath)
        {
            if (_grouping.ReparentGroup(sourcePath, targetParentPath))
            {
                RefreshView();
                AutoSaveRules();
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

        // Сохранение разрешено только для открытого файла: без «Открыть» перезапись запрещена.
        private void OnSaveRulesClick(object sender, RoutedEventArgs e)
        {
            if (!SaveRulesIfOpen())
            {
                MessageBox.Show(
                    "Сначала откройте файл правил (кнопка «Открыть»).\nБез открытого файла сохранение запрещено.",
                    "Нет файла правил", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            MessageBox.Show("Правила сохранены.", "Сохранение", MessageBoxButton.OK, MessageBoxImage.Information);
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        // Сохраняет правки только если файл правил открыт (иначе — no-op).
        internal bool SaveRulesIfOpen()
        {
            if (string.IsNullOrEmpty(_rulesFilePath)) return false;
            RuleSetStore.Save(_rulesFilePath, RuleSets.ToList());
            return true;
        }

        private void AutoSaveRules() => SaveRulesIfOpen();

        private void OnPresetsClick(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_dbPath))
            {
                MessageBox.Show(
                    "Сначала откройте файл данных (.xlsx / .sqlite) — кнопка «Открыть файл».\n" +
                    "Справочник наборов берётся из него.",
                    "Нет файла данных", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var src = GetDropdownSources();
            var win = new PresetsWindow(src.sets, null, SetConfigStore.DefaultPath) { Owner = Window.GetWindow(this) };
            win.ShowDialog();
        }

        // Сохраняет порядок наборов (OrderInGroup → файл правил, порядок/свёртка групп → LayoutStore).
        // Вызывается при переключении вкладок и закрытии программы, чтобы порядок не терялся.
        public void PersistOrderAndState()
        {
            SaveRulesIfOpen();
            SyncGroupOrder();
            SaveGroupOrder();
            SaveCollapsedGroups();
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
            return (RuleFilter.Distinct(_dbPath, "plane", LinearCutColumns.ViewName),
                    RuleFilter.Distinct(_dbPath, "floor", LinearCutColumns.ViewName),
                    RuleFilter.Distinct(_dbPath, "rack", LinearCutColumns.ViewName),
                    RuleFilter.Distinct(_dbPath, "placement", LinearCutColumns.ViewName),
                    RuleFilter.Distinct(_dbPath, "set_name", LinearCutColumns.ViewName));
        }

        // --- CRUD ---

        private void AddNewRuleSet()
        {
            if (string.IsNullOrEmpty(_dbPath))
            {
                MessageBox.Show(
                    "Сначала откройте файл данных (.xlsx / .sqlite) — кнопка «Открыть файл».\n" +
                    "Справочники плоскостей, этажей, стоек и наборов берутся из него.",
                    "Нет файла данных", MessageBoxButton.OK, MessageBoxImage.Information);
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
                AutoSaveRules();
            }
        }

        private void EditSelected()
        {
            if (dgRuleSets.SelectedItem is not RuleSet selected) return;
            if (string.IsNullOrEmpty(_dbPath))
            {
                MessageBox.Show(
                    "Сначала откройте файл данных (.xlsx / .sqlite) — кнопка «Открыть файл».\n" +
                    "Справочники плоскостей, этажей, стоек и наборов берутся из него.",
                    "Нет файла данных", MessageBoxButton.OK, MessageBoxImage.Information);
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
                AutoSaveRules();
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
            AutoSaveRules();
        }

        private void DuplicateSelectedRuleSets()
        {
            var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
            if (selected.Count == 0) return;
            foreach (var rs in selected)
            {
                var clone = rs.Clone();
                clone.Name = rs.Name + " (копия)";
                clone.IsEnabled = false;
                AddRuleSet(clone);
            }
            RulesChanged?.Invoke(this, EventArgs.Empty);
            AutoSaveRules();
        }

        // --- Button handlers ---

        private void OnAddClick(object sender, RoutedEventArgs e) => AddNewRuleSet();
        private void OnEditClick(object sender, RoutedEventArgs e) => EditSelected();
        private void OnDeleteClick(object sender, RoutedEventArgs e) => DeleteSelectedRuleSets();

        private void OnMoveUpClick(object sender, RoutedEventArgs e)
        {
            if (_behavior.SelectedGroupsCount > 0)
                MoveGroups(_behavior.SelectedGroups.ToList(), -1);
            else
            {
                var selected = dgRuleSets.SelectedItems.Cast<RuleSet>().ToList();
                if (selected.Count > 0)
                    MoveItems(selected, -1);
            }
        }

        private void OnMoveDownClick(object sender, RoutedEventArgs e)
        {
            if (_behavior.SelectedGroupsCount > 0)
                MoveGroups(_behavior.SelectedGroups.ToList(), 1);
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
            var row = RuleSetsGridBehavior.FindAncestor<DataGridRow>(source);
            if (row?.Item is not RuleSet rs) return;
            if (dgRuleSets.SelectedItems.Contains(rs)) return;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                return;
            dgRuleSets.SelectedItems.Clear();
            dgRuleSets.SelectedItem = rs;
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

        // --- сворачивание ветвей: персистентность в CollapsedGroups ---

        private void OnGroupHeaderLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Expander exp && !RuleSetsGridBehavior.IsSentinelGroup(exp))
            {
                var path = RuleSetsGridBehavior.GetGroupPath(exp);
                exp.IsExpanded = !CollapsedGroups.Contains(path);
            }
        }

        private void OnGroupExpanded(object sender, RoutedEventArgs e)
        {
            if (sender is Expander exp && exp.IsLoaded && !RuleSetsGridBehavior.IsSentinelGroup(exp))
            {
                var path = RuleSetsGridBehavior.GetGroupPath(exp);
                if (CollapsedGroups.Remove(path))
                    SaveCollapsedGroups();
            }
        }

        private void OnGroupCollapsed(object sender, RoutedEventArgs e)
        {
            if (sender is Expander exp && exp.IsLoaded && !RuleSetsGridBehavior.IsSentinelGroup(exp))
            {
                var path = RuleSetsGridBehavior.GetGroupPath(exp);
                if (CollapsedGroups.Add(path))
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
