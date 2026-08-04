using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using Amber.Shared.Models;
using Amber.Shared.Services;
using StageFiller.Config;
using Rule = Amber.Shared.Models.Rule;

namespace StageFiller;

public class MainViewModel : INotifyPropertyChanged
{
    private string _filePath = "";
    private string _dbPath = "";
    private string _rulesFilePath = "";
    private bool _isExternalDb; // ponytail: protect user's .sqlite from CleanupDb deletion

    // ponytail: «Группа» — pass-through колонка внешнего .sqlite; null = нет колонки
    private string _groupColumn;
    private List<string> _groupFilters;
    private const string AllGroupsItem = "(Все группы)";

    // ponytail: виртуальный элемент дропдауна — объединение «Комплектующие+Материалы» (вся отгрузка).
    private const string CombinedGroupsItem = "Отгрузка (Комплектующие+Материалы)";
    private static readonly string[] CombinedGroups = { "Комплектующие", "Материалы" };

    private string _filePathDisplay = "";
    public string FilePathDisplay { get => _filePathDisplay; set { _filePathDisplay = value; OnPropertyChanged(); } }

    public ObservableCollection<string> Sheets { get; } = new();
    public ObservableCollection<RuleSet> RuleSets { get; } = new();
    public ObservableCollection<Rule> CurrentRules { get; } = new();
    public HashSet<string> CollapsedGroups { get; } = new();
    private readonly List<string> _groupOrder = new();

    private string _selectedSheet;
    public string SelectedSheet
    {
        get => _selectedSheet;
        set
        {
            _selectedSheet = value;
            OnPropertyChanged();
            // ponytail: в режиме внешнего .sqlite с колонкой «Группа» — выбор группы, не импорт листа
            if (_groupColumn != null && _isExternalDb)
            {
                _groupFilters = GroupFilterFor(value);
                MarkResultStale();
            }
            else
            {
                ImportSheet();
            }
        }
    }

    private RuleSet _selectedRuleSet;
    public RuleSet SelectedRuleSet
    {
        get => _selectedRuleSet;
        set
        {
            _selectedRuleSet = value;
            OnPropertyChanged();
            CurrentRules.Clear();
            if (_selectedRuleSet != null)
                foreach (var r in _selectedRuleSet.Rules)
                    CurrentRules.Add(r);
        }
    }

    private bool _isLoading;
    public bool IsLoading { get => _isLoading; set { _isLoading = value; OnPropertyChanged(); } }

    private string _statusText = "Выберите файл .xlsx";
    public string StatusText { get => _statusText; set { _statusText = value; OnPropertyChanged(); } }

    private string _windowTitle = "StageFiller";
    public string WindowTitle { get => _windowTitle; set { _windowTitle = value; OnPropertyChanged(); } }

    private string _rulesFileName = "";
    public string RulesFileName { get => _rulesFileName; set { _rulesFileName = value; OnPropertyChanged(); } }

    private string _excelFileName = "";
    public string ExcelFileName { get => _excelFileName; set { _excelFileName = value; OnPropertyChanged(); } }

    private bool _isResultStale = true;
    public bool IsResultStale
    {
        get => _isResultStale;
        set { _isResultStale = value; OnPropertyChanged(); }
    }

    // ponytail: режим «Несколько» — разрешает включать несколько наборов фильтров.
    // По умолчанию выключен, сбрасывается после перехода к результатам (OnResultsShown).
    private bool _multiSelectEnabled;
    public bool MultiSelectEnabled
    {
        get => _multiSelectEnabled;
        set { _multiSelectEnabled = value; OnPropertyChanged(); }
    }

    public int EnabledRuleSetCount => RuleSets.Count(rs => rs.IsEnabled);

    // ТЗ: по умолчанию два набора одновременно запрещено — включение выключает остальные.
    // В режиме «Несколько» наборы не выключаются; фильтры применяются через OR.
    public void SetRuleSetEnabled(RuleSet rs, bool enabled)
    {
        rs.IsEnabled = enabled;
        if (enabled && !MultiSelectEnabled)
        {
            foreach (var other in RuleSets.Where(r => r != rs))
                other.IsEnabled = false;
        }
        MarkDirty();
        MarkResultStale();
    }

    public void OnResultsShown() => MultiSelectEnabled = false;

    private bool _hasUnsavedChanges;
    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        set { _hasUnsavedChanges = value; OnPropertyChanged(); }
    }

    public bool HasRulesFilePath => !string.IsNullOrEmpty(_rulesFilePath);

    public string RulesFilePath => _rulesFilePath;

    public string DbPath => _dbPath;
    public bool HasData => !string.IsNullOrEmpty(_dbPath);
    public string SheetLabel => _groupColumn != null && _isExternalDb ? "Группа:" : "Лист:";

    public MainViewModel()
    {
        LoadCollapsedGroups();
        LoadGroupOrder();
        var view = CollectionViewSource.GetDefaultView(RuleSets);
        view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        ((ListCollectionView)view).CustomSort = new RuleSetComparer(this);
    }

    private class RuleSetComparer(MainViewModel vm) : System.Collections.IComparer
    {
        public int Compare(object x, object y)
        {
            if (x is not RuleSet a || y is not RuleSet b) return 0;
            var cmp = vm.GroupOrderIndex(a.Group ?? "")
                       .CompareTo(vm.GroupOrderIndex(b.Group ?? ""));
            return cmp != 0 ? cmp : a.OrderInGroup.CompareTo(b.OrderInGroup);
        }
    }

    // --- Группы ---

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
            _groupOrder.AddRange(saved.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private void SaveGroupOrder()
    {
        LayoutStore.SetString("GroupOrder", string.Join("\n", _groupOrder));
        LayoutStore.Save();
    }

    // ponytail: keep _groupOrder in sync — drop gone groups, append new ones at the end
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

    // ponytail: выбранный элемент дропдауна → список значений колонки «Группа» для фильтра.
    // Виртуальный элемент «Отгрузка (Комплектующие+Материалы)» → оба значения (IN).
    private static List<string> GroupFilterFor(string item)
    {
        if (string.IsNullOrEmpty(item) || item == AllGroupsItem) return null;
        return item == CombinedGroupsItem
            ? new List<string>(CombinedGroups)
            : new List<string> { item };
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
        rs.OrderInGroup = NextOrderInGroup(rs.Group);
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
        MarkDirty();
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
            MarkDirty();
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
            MarkDirty();
        }
    }

    public void OpenFile(string filePath)
    {
        // ponytail: .sqlite opens directly via VIEW over "Спецификации" — skip xlsx parsing
        if (filePath.EndsWith(".sqlite", System.StringComparison.OrdinalIgnoreCase))
        {
            OpenSqliteDirect(filePath);
            return;
        }

        if (ExcelService.IsFileLocked(filePath))
        {
            MessageBox.Show("Файл заблокирован другой программой.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _filePath = filePath;
        _groupColumn = null; // ponytail: reset group state for Excel files
        _groupFilters = null;
        OnPropertyChanged(nameof(SheetLabel));
        var bytes = File.ReadAllBytes(filePath);

        ExcelFileName = Path.GetFileName(filePath);

        Sheets.Clear();
        foreach (var name in XlsxFastReader.GetSheetNames(bytes))
            Sheets.Add(name);

        WindowTitle = $"StageFiller — {Path.GetFileName(filePath)}";
        FilePathDisplay = filePath;
        StatusText = $"Файл загружен: {Path.GetFileName(filePath)}. Выберите лист.";

        if (Sheets.Count > 0)
            SelectedSheet = Sheets[0];

        if (Sheets.Count > 0)
        {
            var missing = XlsxToSqliteImporter.GetMissingColumns(bytes, Sheets[0], StageColumns.Definitions);
            if (missing.Count > 0)
            {
                var required = string.Join(", ", XlsxToSqliteImporter.RequiredHeaders(StageColumns.Definitions));
                var found = XlsxFastReader.GetHeaders(bytes, Sheets[0]);
                var foundList = string.Join(", ", found.Where(h => !string.IsNullOrWhiteSpace(h)));
                MessageBox.Show(
                    $"В файле отсутствуют обязательные столбцы:\n\n" +
                    $"Отсутствуют: {string.Join(", ", missing)}\n\n" +
                    $"Ожидаются: {required}\n\n" +
                    $"Найдены в первом листе: {foundList}\n\n" +
                    $"Импорт может работать некорректно. Проверьте структуру файла.",
                    "Предупреждение: отсутствуют столбцы",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    public void OpenRulesFile(string path)
    {
        var errors = RuleSetStore.Validate(path);
        if (errors.Count > 0)
        {
            MessageBox.Show(
                $"Файл правил «{Path.GetFileName(path)}» содержит ошибки структуры:\n\n" +
                string.Join("\n", errors.Select((e, i) => $"{i + 1}. {e}")) +
                $"\n\nФайл загружен, но некоторые правила могут работать некорректно.",
                "Предупреждение: ошибки в файле правил",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _rulesFilePath = path;
        RuleSets.Clear();
        foreach (var rs in RuleSetStore.Load(path))
            RuleSets.Add(rs);
        RulesFileName = Path.GetFileName(path);
        HasUnsavedChanges = false;
        StatusText = $"Правила загружены: {RulesFileName} ({RuleSets.Count} наборов).";
        MarkResultStale();
    }

    public void MarkDirty() => HasUnsavedChanges = true;

    public void SaveRules()
    {
        if (string.IsNullOrEmpty(_rulesFilePath)) return;
        RuleSetStore.Save(_rulesFilePath, RuleSets.ToList());
        HasUnsavedChanges = false;
        MarkResultStale();
    }

    public void SaveRulesAs(string path)
    {
        _rulesFilePath = path;
        RulesFileName = Path.GetFileName(path);
        RuleSetStore.Save(path, RuleSets.ToList());
        HasUnsavedChanges = false;
        MarkResultStale();
    }

    public void MarkResultStale() => IsResultStale = true;

    // ponytail: opens a prebuilt .sqlite (table "Спецификации") via VIEW — reuses RuleFilter as-is
    // ponytail: in-place converter. First open → warn + convert. Subsequent opens → instant.
    private void OpenSqliteDirect(string filePath)
    {
        if (!string.IsNullOrEmpty(_dbPath) && !_isExternalDb)
            XlsxToSqliteImporter.CleanupDb(_dbPath);

        if (!XlsxToSqliteImporter.NeedsDataView(filePath))
        {
            // ponytail: `data` от другого инструмента (LinearCut) может не содержать обязательные
            // колонки (total и др.) — пересоздаём view с именованием StageColumns; исходная таблица не трогается
            if (!XlsxToSqliteImporter.HasRequiredColumns(filePath, StageColumns.Definitions))
            {
                try
                {
                    XlsxToSqliteImporter.EnsureDataView(filePath, StageColumns.Definitions, "Спецификации", recreate: true);
                }
                catch (System.Exception ex)
                {
                    StatusText = $"Ошибка подготовки данных: {ex.Message}";
                }
            }
            OpenConvertedDb(filePath);
            return;
        }

        var sizeMb = new FileInfo(filePath).Length / 1024 / 1024;
        if (MessageBox.Show(
            $"Будет создано представление «data» с переименованием колонок на английские\n" +
            $"(исходная таблица «Спецификации» не изменяется).\n" +
            $"Размер: {sizeMb} МБ. Это займёт несколько секунд.\n\n" +
            $"Продолжить?",
            "Подготовка базы данных",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            StatusText = "Открытие отменено.";
            return;
        }

        IsLoading = true;
        StatusText = "Создание представления данных...";
        try
        {
            System.Threading.Tasks.Task.Run(() =>
                XlsxToSqliteImporter.EnsureDataView(filePath, StageColumns.Definitions, "Спецификации")).Wait();
            OpenConvertedDb(filePath);
        }
        catch (System.Exception ex)
        {
            StatusText = $"Ошибка конвертации: {ex.Message}";
        }
        finally { IsLoading = false; }
    }

    private void OpenConvertedDb(string filePath)
    {
        _dbPath = filePath;
        _isExternalDb = true;

        // ponytail: detect «Группа» pass-through column in the data view
        _groupColumn = XlsxToSqliteImporter.DataColumns(filePath).Contains("Группа") ? "Группа" : null;
        _groupFilters = null;

        if (_groupColumn != null)
        {
            // Populate dropdown with group values instead of sheet names
            var groups = RuleFilter.Distinct(_dbPath, $"\"{_groupColumn}\"")
                .Where(g => !string.IsNullOrWhiteSpace(g)).ToList();
            Sheets.Clear();
            _selectedSheet = null;
            Sheets.Add(AllGroupsItem);
            if (groups.Contains("Комплектующие") && groups.Contains("Материалы"))
                Sheets.Add(CombinedGroupsItem);
            foreach (var g in groups)
                Sheets.Add(g);
            OnPropertyChanged(nameof(SheetLabel));

            // ponytail: по умолчанию — «Отгрузка (Комплектующие+Материалы)» (вся отгрузка), иначе «Комплектующие»
            SelectedSheet = Sheets.Contains(CombinedGroupsItem)
                ? CombinedGroupsItem
                : groups.Contains("Комплектующие") ? "Комплектующие" : Sheets[0];
        }
        else
        {
            Sheets.Clear();
            _selectedSheet = null;
            OnPropertyChanged(nameof(SheetLabel));
        }

        ExcelFileName = Path.GetFileName(filePath);
        WindowTitle = $"StageFiller — {Path.GetFileName(filePath)}";
        FilePathDisplay = filePath;
        OnPropertyChanged(nameof(DbPath));
        OnPropertyChanged(nameof(HasData));
        var count = RuleFilter.RowCount(_dbPath);
        StatusText = $"База открыта: {count:N0} строк.";
        MarkResultStale();
    }

    private async void ImportSheet()
    {
        if (string.IsNullOrEmpty(_filePath) || string.IsNullOrEmpty(_selectedSheet)) return;

        IsLoading = true;
        StatusText = $"Импорт листа «{_selectedSheet}» в базу данных...";

        // cleanup old db
        if (!string.IsNullOrEmpty(_dbPath) && !_isExternalDb)
            XlsxToSqliteImporter.CleanupDb(_dbPath);
        _isExternalDb = false;

        try
        {
            var progress = new Progress<int>(rows =>
                StatusText = $"Импорт... {rows:N0} строк");

            _dbPath = await Task.Run(() =>
                XlsxToSqliteImporter.Import(_filePath, _selectedSheet, StageColumns.Definitions, progress));

            OnPropertyChanged(nameof(DbPath));
            OnPropertyChanged(nameof(HasData));

            var count = RuleFilter.RowCount(_dbPath);
            StatusText = $"Лист «{_selectedSheet}»: {count:N0} строк импортировано.";
        }
        catch (System.Exception ex)
        {
            StatusText = $"Ошибка импорта: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            MarkResultStale();
        }
    }

    public DataTable ExecuteFilter(string shipmentFilter = null)
    {
        if (string.IsNullOrEmpty(_dbPath))
            throw new System.InvalidOperationException("Нет данных. Откройте файл.");
        return RuleFilter.Execute(_dbPath, RuleSets.ToList(), shipmentFilter, _groupColumn, _groupFilters,
            materialSumGroup: _groupColumn != null ? "Материалы" : null);
    }

    public (System.Collections.Generic.List<string> Planes,
             System.Collections.Generic.List<string> Floors,
             System.Collections.Generic.List<string> Racks,
             System.Collections.Generic.List<string> Placements,
             System.Collections.Generic.List<string> Sets) GetDropdownSources()
    {
        if (string.IsNullOrEmpty(_dbPath))
            return (new(), new(), new(), new(), new());
        return (RuleFilter.Distinct(_dbPath, "plane"),
                RuleFilter.Distinct(_dbPath, "floor"),
                RuleFilter.Distinct(_dbPath, "rack"),
                RuleFilter.Distinct(_dbPath, "placement"),
                RuleFilter.Distinct(_dbPath, "set_name"));
    }

    public event PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

