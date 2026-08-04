using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using ClosedXML.Excel;
using Amber.Shared.Services;
using LinearCut.Config;
using LinearCut.Models;
using LinearCut.Services;
using Amber.Shared.Models;
using Amber.Shared.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace LinearCut.Controls
{
    /// <summary>
    /// Контрол для импорта данных (Excel) и настройки глобальных параметров раскроя.
    /// Отвечает за маппинг колонок (ролей: Ключ, Имя, Длина, Количество, Углы), 
    /// выбор длины хлыста и пресета по умолчанию, а также за управление списком хлыстов и пресетов.
    /// </summary>
    public partial class DataSettingsControl : UserControl
    {
        private string _currentFilePath;
        private string _dbPath = "";
        private bool _externalDb; // ponytail: dbPath указывает на файл пользователя — не удалять при повторном импорте
        private HashSet<int> _invalidRows = new HashSet<int>();
        private bool _isLoading = false;
        private CancellationTokenSource _loadCts;
        private byte[] _fileBytes;
        private DataStoreService _dataStore => DataStoreService.Instance;
        private readonly Dictionary<string, ColumnRoleSelector> _columnRoleSelectors = new Dictionary<string, ColumnRoleSelector>();

        private double _defaultBarLength = 6000;
        private PresetModel _defaultPreset = null;

        private List<PresetModel> _presets = new List<PresetModel>();
        private List<StockLengthModel> _stockLengths = new List<StockLengthModel>();

        private DataTable _columnConfigTable;

        private DataTable _previewTable;
        private bool _imported = false;
        public bool IsImported => _imported;

        // ponytail: скрытые столбцы предпросмотра, состояние сохраняется по пути файла
        private readonly HashSet<string> _hiddenColumns = new HashSet<string>();
        private DataTable _mainDataCache;
        private DataTable _mainDataSource;

        // ponytail: sql-names of defs present in the source (null → all defs, e.g. already-converted db)
        private HashSet<string> _presentSqlCols;
        public IEnumerable<string> PresentSqlCols => _presentSqlCols;

        // ponytail: «Группа» — pass-through колонка источника; фильтр при открытии .sqlite
        private const string AllGroupsItem = "(Все группы)";
        private string _groupColumn;

        public List<RuleSet> GetAllRuleSets() => ruleSetControl.GetAllRuleSets();

        public bool RuleSetMultiSelectEnabled => ruleSetControl.MultiSelectEnabled;
        public int EnabledRuleSetCount => ruleSetControl.EnabledRuleSetCount;
        public void ResetRuleSetMultiSelect() => ruleSetControl.ResetMultiSelect();

        public double DefaultBarLength => _defaultBarLength;
        public PresetModel DefaultPreset => _defaultPreset;
        public List<PresetModel> Presets => _presets;
        public List<StockLengthModel> StockLengths => _stockLengths;
        public DataTable MainDataTable
        {
            get
            {
                var source = _imported ? _dataStore.ProcessedDataTable : _previewTable;
                if (source == null) return null;
                if (_hiddenColumns.Count == 0) return source;
                if (_mainDataCache == null || !ReferenceEquals(_mainDataSource, source))
                {
                    _mainDataSource = source;
                    _mainDataCache = StripHiddenColumns(source);
                }
                return _mainDataCache;
            }
        }
        public DataTable ColumnConfigTable => _columnConfigTable;
        public HashSet<int> InvalidRows => _invalidRows;
        public string ObjectName => tbObjectName.Text.Trim();
        public string DbPath => _dbPath;

        /// <summary>
        /// Добавляет текущее значение поля "Объект" в историю сохранённых раскроев.
        /// Список содержит только уникальные значения, не более <see cref="CutSettingsProvider.MaxRecentObjects"/>.
        /// Если такое значение уже есть в истории — добавление не производится.
        /// </summary>
        public void AddRecentObject()
        {
            string name = ObjectName;
            if (string.IsNullOrWhiteSpace(name)) return;

            var list = CutSettingsProvider.LoadRecentObjects();
            if (list.Any(o => string.Equals(o, name, StringComparison.OrdinalIgnoreCase)))
                return;

            list.Insert(0, name);
            if (list.Count > CutSettingsProvider.MaxRecentObjects)
                list = list.Take(CutSettingsProvider.MaxRecentObjects).ToList();

            CutSettingsProvider.SaveRecentObjects(list);
            tbObjectName.ItemsSource = list;
        }

        /// <summary>
        /// Событие, вызываемое после успешной загрузки и первичной обработки данных из файла.
        /// </summary>
        public event EventHandler DataLoaded;

        public event EventHandler RulesChanged;

        public event EventHandler ColumnMappingChanged;
        
        /// <summary>
        /// Событие, вызываемое при изменении глобальных настроек (длины хлыста или пресета) или конфигурации столбцов.
        /// </summary>
        public event EventHandler SettingsChanged;

        /// <summary>
        /// Инициализирует новый экземпляр <see cref="DataSettingsControl"/> и загружает сохраненные настройки.
        /// </summary>
        public DataSettingsControl()
        {
            InitializeComponent();
            LoadInitialData();
            
            // Подписываемся на изменения обработанных данных
            _dataStore.ProcessedDataChanged += OnProcessedDataChanged;
            
            // ponytail: forward rule toggles so MainWindow can re-apply filter
            ruleSetControl.RulesChanged += (s, e) => RulesChanged?.Invoke(this, EventArgs.Empty);

            this.Unloaded += (s, e) =>
            {
                _dataStore.ProcessedDataChanged -= OnProcessedDataChanged;
                _loadCts?.Cancel();
            };
        }

        private void OnProcessedDataChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_imported) return;
                if (_dataStore.ProcessedDataTable != null)
                {
                    dgInput.ItemsSource = _dataStore.ProcessedDataTable.DefaultView;
                    InitializeColumnRoleSelectors();
                    RefreshColumnsVisuals();
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void LoadInitialData()
        {
            double savedWidth = CutSettingsProvider.LoadLeftPanelWidth();
            if (savedWidth > 0)
                LeftColumn.Width = new GridLength(savedWidth);

            double savedRuleSetHeight = LayoutStore.GetDouble("RuleSetPanelHeight", 0);
            if (savedRuleSetHeight > 0 && leftPanelGrid.RowDefinitions.Count > 2)
                leftPanelGrid.RowDefinitions[2].Height = new GridLength(savedRuleSetHeight);

            _presets = CutSettingsProvider.LoadAll();
            dgPresets.ItemsSource = _presets;

            _stockLengths = CutSettingsProvider.LoadStockLengths();
            _defaultBarLength = CutSettingsProvider.LoadDefaultStockLength();
            UpdateDefaultCombos();

            // История значений поля "Объект" (поле остаётся пустым при открытии)
            tbObjectName.ItemsSource = CutSettingsProvider.LoadRecentObjects();
        }

        private void GridSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            CutSettingsProvider.SaveLeftPanelWidth(LeftColumn.Width.Value);
        }

        private void RowSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (leftPanelGrid.RowDefinitions.Count > 2)
                LayoutStore.SetDouble("RuleSetPanelHeight", leftPanelGrid.RowDefinitions[2].Height.Value);
            LayoutStore.Save();
        }

        private void UpdateDefaultCombos()
        {
            cbDefaultStock.ItemsSource = _stockLengths.Select(s => s.Length).ToList();
            if (_stockLengths.Count > 0)
            {
                int idx = _stockLengths.FindIndex(s => s.Length == _defaultBarLength);
                cbDefaultStock.SelectedIndex = idx >= 0 ? idx : 0;
                _defaultBarLength = (double)cbDefaultStock.SelectedItem;
            }

            var presetItems = new List<object> { "(Нет)" };
            presetItems.AddRange(_presets);
            cbDefaultPreset.ItemsSource = presetItems;
            cbDefaultPreset.DisplayMemberPath = "Name";

            string savedPresetName = CutSettingsProvider.LoadDefaultPresetName();
            if (!string.IsNullOrEmpty(savedPresetName))
            {
                int idx = _presets.FindIndex(p => p.Name == savedPresetName);
                cbDefaultPreset.SelectedIndex = idx >= 0 ? idx + 1 : 0;
            }
            else
            {
                cbDefaultPreset.SelectedIndex = 0;
            }
        }

        private async void OnOpenFileClick(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Filter = "Файлы данных|*.xlsx;*.sqlite|Excel|*.xlsx|SQLite|*.sqlite|Все файлы|*.*",
                InitialDirectory = LayoutStore.GetString("LinearCutDataDir", "")
            };
            if (ofd.ShowDialog() != true) return;

            LayoutStore.SetString("LinearCutDataDir", Path.GetDirectoryName(ofd.FileName));
            LayoutStore.Save();

            if (string.Equals(Path.GetExtension(ofd.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase)
                && IsFileLocked(ofd.FileName))
            {
                MessageBox.Show($"Файл \"{ofd.FileName}\" занят другим приложением.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.Equals(Path.GetExtension(ofd.FileName), ".sqlite", StringComparison.OrdinalIgnoreCase))
            {
                await OpenSqliteDb(ofd.FileName);
                return;
            }

            // Отменяем возможную предыдущую фоновую загрузку данных
            _loadCts?.Cancel();

            _currentFilePath = ofd.FileName;
            _isLoading = true;
            _imported = false;
            _externalDb = false;
            _groupColumn = null;
            cbSheetSelector.Items.Clear();
            _columnConfigTable = null;
            _invalidRows.Clear();
            _fileBytes = null;
            LoadHiddenColumnsForCurrentFile();

            loadingIndicator.Visibility = Visibility.Visible;
            loadingText.Text = "Открытие файла…";

            string filePath = _currentFilePath;
            List<string> sheetNames = null;

            try
            {
                await Task.Run(() =>
                {
                    // 1) Читаем файл в оперативную память один раз (диск/сеть — самый долгий этап)
                    var bytes = System.IO.File.ReadAllBytes(filePath);
                    _fileBytes = bytes;

                    // 2-3) Распаковываем архив в памяти и читаем список листов из xl/workbook.xml
                    //      (без полного разбора книги через ClosedXML — почти мгновенно)
                    sheetNames = XlsxFastReader.GetSheetNames(bytes);
                });
            }
            catch (Exception ex)
            {
                loadingIndicator.Visibility = Visibility.Collapsed;
                MessageBox.Show($"Не удалось загрузить файл Excel: {ex.Message}\n\nФайл может содержать неисправные сводные таблицы.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
                _currentFilePath = null;
                _fileBytes = null;
                _isLoading = false;
                return;
            }

            foreach (var name in sheetNames)
                cbSheetSelector.Items.Add(name);

            loadingIndicator.Visibility = Visibility.Collapsed;
            _isLoading = false;

            if (cbSheetSelector.Items.Count > 0)
            {
                int raskroyIdx = -1;
                for (int i = 0; i < cbSheetSelector.Items.Count; i++)
                {
                    if (cbSheetSelector.Items[i].ToString() == "Раскрой")
                    {
                        raskroyIdx = i;
                        break;
                    }
                }
                cbSheetSelector.SelectedIndex = raskroyIdx >= 0 ? raskroyIdx : 0;
            }
        }

        /// <summary>
        /// Открывает существующую базу SQLite (созданную импортом) напрямую, минуя Excel.
        /// Файл читается только на чтение, сам файл пользователя не изменяется.
        /// </summary>
        private async Task OpenSqliteDb(string filePath)
        {
            _loadCts?.Cancel();
            _currentFilePath = filePath;
            _isLoading = true;
            _imported = false;
            cbSheetSelector.Items.Clear();
            _columnConfigTable = null;
            _invalidRows.Clear();
            _fileBytes = null;
            _externalDb = true;
            LoadHiddenColumnsForCurrentFile();

            loadingIndicator.Visibility = Visibility.Visible;
            loadingText.Text = "Открытие базы данных…";

            try
            {
                bool needsView = XlsxToSqliteImporter.NeedsDataView(filePath, LinearCutColumns.ViewName);
                if (needsView)
                {
                    // ponytail: колонки источника — до создания view (view их не удаляет)
                    _presentSqlCols = XlsxToSqliteImporter.PresentSqlNames(filePath, LinearCutColumns.Definitions, "Спецификации");
                    var sizeMb = new FileInfo(filePath).Length / 1024 / 1024;
                    if (MessageBox.Show(
                        $"Будет создано представление «{LinearCutColumns.ViewName}» с переименованием колонок на английские\n" +
                        $"(исходная таблица «Спецификации» не изменяется).\n" +
                        $"Размер: {sizeMb} МБ. Это займёт несколько секунд.\n\n" +
                        $"Продолжить?",
                        "Подготовка базы данных",
                        MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    {
                        _externalDb = false;
                        _presentSqlCols = null;
                        return;
                    }
                    loadingText.Text = "Создание представления данных…";
                    await Task.Run(() =>
                        XlsxToSqliteImporter.EnsureDataView(filePath, LinearCutColumns.Definitions, "Спецификации",
                            viewName: LinearCutColumns.ViewName));
                }
                else
                {
                    // уже подготовленная БД — берём реальные колонки представления
                    _presentSqlCols = XlsxToSqliteImporter.DataColumns(filePath, LinearCutColumns.ViewName);
                }

                // ponytail: «Группа» из источника — включаем в выборку и фильтруем по ней
                _groupColumn = XlsxToSqliteImporter.SourceHasColumn(filePath, "Спецификации", "Группа") ? "Группа" : null;
                if (_groupColumn != null)
                    _presentSqlCols.Add("Группа");

                // ponytail: preview 50 rows (all columns) → mapping; full load deferred to tab switch
                _dbPath = filePath;
                var headers = await Task.Run(() => GetColumnHeaders(filePath, _presentSqlCols));
                EnsureColumnConfig(headers);

                PopulateGroupSelector();

                var headerOverrides = LinearCutColumns.BuildHeaderOverrides(_columnConfigTable);
                var selectedGroup = SelectedGroup();
                _previewTable = await Task.Run(() => CutDataQuery.Preview(filePath, 50, headerOverrides, _presentSqlCols, _groupColumn, selectedGroup));

                ColumnPresenceGuard.AssertOnlySourceColumns(_previewTable, headerOverrides, _presentSqlCols, Path.GetFileName(filePath));

                _imported = false;
                _dataStore.Initialize(_previewTable, _columnConfigTable, filePath);
                ruleSetControl.DbPath = _dbPath;

                dgInput.ItemsSource = _previewTable.DefaultView;
                InitializeColumnRoleSelectors();
                RefreshColumnsVisuals();
            }
            catch (Exception ex)
            {
                _currentFilePath = null;
                _dbPath = "";
                _externalDb = false;
                MessageBox.Show($"Не удалось загрузить базу данных: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                loadingIndicator.Visibility = Visibility.Collapsed;
                _isLoading = false;
            }
        }

        private bool IsFileLocked(string filePath)
        {
            try
            {
                using (var stream = System.IO.File.Open(filePath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                {
                    return false;
                }
            }
            catch (System.IO.IOException)
            {
                return true;
            }
        }

        private void OnSheetSelected(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading || cbSheetSelector.SelectedItem == null) return;
            if (_externalDb)
            {
                ReloadSqlitePreview();
                return;
            }
            if (_fileBytes != null)
                LoadPreviewFromSheet(cbSheetSelector.SelectedItem.ToString());
        }

        /// <summary>
        /// Заполняет выпадающий список значениями столбца «Группа» (для .sqlite) —
        /// вместо списка листов Excel. По умолчанию ищется группа «Раскрой».
        /// </summary>
        private void PopulateGroupSelector()
        {
            cbSheetSelector.Items.Clear();
            cbSheetSelector.Items.Add(AllGroupsItem);
            if (_groupColumn != null)
            {
                foreach (var g in CutDataQuery.DistinctGroups(_dbPath, _groupColumn))
                    cbSheetSelector.Items.Add(g);
            }
            int raskroyIdx = cbSheetSelector.Items.IndexOf("Раскрой");
            cbSheetSelector.SelectedIndex = raskroyIdx >= 0 ? raskroyIdx : 0;
        }

        private string SelectedGroup()
            => cbSheetSelector.SelectedItem is string s && s != AllGroupsItem ? s : null;

        public string GroupColumn => _groupColumn;
        public string SelectedGroupFilter => _externalDb ? SelectedGroup() : null;

        /// <summary>
        /// Перечитывает превью .sqlite при смене выбранной группы.
        /// </summary>
        private async void ReloadSqlitePreview()
        {
            if (string.IsNullOrEmpty(_dbPath) || _columnConfigTable == null) return;
            loadingIndicator.Visibility = Visibility.Visible;
            loadingText.Text = "Загрузка…";
            _imported = false;
            try
            {
                var headerOverrides = LinearCutColumns.BuildHeaderOverrides(_columnConfigTable);
                var group = SelectedGroup();
                _previewTable = await Task.Run(() =>
                    CutDataQuery.Preview(_dbPath, 50, headerOverrides, _presentSqlCols, _groupColumn, group));
                _dataStore.Initialize(_previewTable, _columnConfigTable, _currentFilePath);
                dgInput.ItemsSource = _previewTable.DefaultView;
                InitializeColumnRoleSelectors();
                RefreshColumnsVisuals();
                DataLoaded?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                loadingIndicator.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// Вычисляет количество строк, помещающихся в видимую область таблицы (одна "страница").
        /// </summary>
        private int CalculatePageSize()
        {
            const double rowHeight = 22.0;
            double height = dgInput.ActualHeight;
            if (height <= 0) height = dgInput.RenderSize.Height;
            int size = height > 0 ? (int)(height / rowHeight) : 0;
            return Math.Max(size, 50);
        }

        /// <summary>
        /// Создаёт конфигурацию столбцов на основе заголовков (если ещё не создана)
        /// и выполняет автоназначение ролей.
        /// </summary>
        private void EnsureColumnConfig(List<string> headers)
        {
            if (_columnConfigTable != null) return;

            _columnConfigTable = new DataTable();
            _columnConfigTable.Columns.Add("ColName", typeof(string));
            _columnConfigTable.Columns.Add("IsKey", typeof(bool));
            _columnConfigTable.Columns.Add("IsName", typeof(bool));
            _columnConfigTable.Columns.Add("IsVal", typeof(bool));
            _columnConfigTable.Columns.Add("IsQty", typeof(bool));
            _columnConfigTable.Columns.Add("IsLeftAngle", typeof(bool));
            _columnConfigTable.Columns.Add("IsRightAngle", typeof(bool));
            _columnConfigTable.Columns.Add("IsColor", typeof(bool));

            foreach (var h in headers)
                _columnConfigTable.Rows.Add(h, false, false, false, false, false, false, false);

            AutoAssignFromDefinitions(_columnConfigTable);
        }

        /// <summary>
        /// Строит DataTable из прочитанных в память заголовков и строк.
        /// </summary>
        private static DataTable BuildDataTable(List<string> headers, List<string[]> rows)
        {
            var dt = new DataTable();
            foreach (var h in headers)
                dt.Columns.Add(h);

            foreach (var cells in rows)
            {
                var dr = dt.NewRow();
                for (int i = 0; i < headers.Count; i++)
                    dr[i] = cells[i] == null ? (object)DBNull.Value : cells[i];
                dt.Rows.Add(dr);
            }
            return dt;
        }

        /// <summary>
        /// Загружает первые 50 строк листа для предпросмотра и настройки столбцов (без импорта в SQLite).
        /// </summary>
        private void LoadPreviewFromSheet(string sheetName)
        {
            if (string.IsNullOrEmpty(_currentFilePath) || _fileBytes == null) return;

            var headers = XlsxFastReader.GetHeaders(_fileBytes, sheetName);
            var rows = XlsxFastReader.ReadRows(_fileBytes, sheetName, 50);

            // ponytail: only columns the sheet actually has (no synthetic/empty role columns)
            _presentSqlCols = XlsxToSqliteImporter.MatchedSqlNames(_fileBytes, sheetName, LinearCutColumns.Definitions);

            _previewTable = BuildPreviewDataTable(headers, rows);

            EnsureColumnConfig(_previewTable.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList());

            ColumnPresenceGuard.AssertOnlySourceColumns(_previewTable, null, _presentSqlCols, _currentFilePath);

            _imported = false;
            _dataStore.Initialize(_previewTable, _columnConfigTable, _currentFilePath);
            dgInput.ItemsSource = _previewTable.DefaultView;
            InitializeColumnRoleSelectors();
            RefreshColumnsVisuals();
        }

        private static DataTable BuildPreviewDataTable(List<string> headers, List<string[]> rows)
        {
            int maxCols = Math.Min(headers.Count, 100);
            var dt = new DataTable();
            for (int i = 0; i < maxCols; i++)
                dt.Columns.Add(headers[i] ?? $"Column{i + 1}");

            foreach (var cells in rows)
            {
                var dr = dt.NewRow();
                for (int i = 0; i < maxCols; i++)
                    dr[i] = (i < cells.Length && cells[i] != null) ? (object)cells[i] : DBNull.Value;
                dt.Rows.Add(dr);
            }
            return dt;
        }

        /// <summary>
        /// Выполняет полный импорт листа в SQLite и заменяет preview на полные данные.
        /// Вызывается при переходе на другую вкладку.
        /// </summary>
        public async System.Threading.Tasks.Task<bool> PerformImport()
        {
            if (string.IsNullOrEmpty(_currentFilePath)) return true;

            // ponytail: SQLite branch — no Excel import, just re-query with rules + overrides
            if (_externalDb)
            {
                loadingIndicator.Visibility = Visibility.Visible;
                loadingText.Text = "Загрузка данных…";
                dgInput.IsEnabled = false;
                try
                {
                    var headerOverrides = LinearCutColumns.BuildHeaderOverrides(_columnConfigTable);
                    var ruleSets = GetAllRuleSets();
                    var group = SelectedGroup();
                    var dt = await Task.Run(() =>
                    {
                        if (ruleSets.Count > 0 && ruleSets.Any(rs => rs.IsEnabled))
                            return CutDataQuery.Execute(_dbPath, ruleSets, headerOverrides, _presentSqlCols, _groupColumn, group);
                        return CutDataQuery.ExecuteWithoutRules(_dbPath, headerOverrides, _presentSqlCols, _groupColumn, group);
                    });

                    if (dt == null || dt.Rows.Count == 0)
                    {
                        Dispatcher.Invoke(() => MessageBox.Show("Нет данных после применения фильтров. Проверьте набор правил.",
                            "Нет данных", MessageBoxButton.OK, MessageBoxImage.Warning));
                        return false;
                    }

                    ColumnPresenceGuard.AssertOnlySourceColumns(dt, headerOverrides, _presentSqlCols, Path.GetFileName(_currentFilePath));

                    EnsureColumnConfig(dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList());
                    _dataStore.Initialize(dt, _columnConfigTable, _currentFilePath);
                    _imported = true;

                    Dispatcher.Invoke(() =>
                    {
                        dgInput.ItemsSource = _dataStore.ProcessedDataTable.DefaultView;
                        InitializeColumnRoleSelectors();
                        RefreshColumnsVisuals();
                        DataLoaded?.Invoke(this, EventArgs.Empty);
                    });
                    return true;
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => MessageBox.Show("Ошибка загрузки: " + ex.Message));
                    return false;
                }
                finally
                {
                    Dispatcher.Invoke(() =>
                    {
                        dgInput.IsEnabled = true;
                        loadingIndicator.Visibility = Visibility.Collapsed;
                    });
                }
            }

            if (_fileBytes == null || cbSheetSelector.SelectedItem == null) return true;

            // ponytail: allow re-import when column mapping changed
            _imported = false;

            string filePath = _currentFilePath;
            string sheet = cbSheetSelector.SelectedItem.ToString();

            loadingIndicator.Visibility = Visibility.Visible;
            loadingText.Text = "Импорт в базу данных…";
            dgInput.IsEnabled = false;

            try
            {
                if (!string.IsNullOrEmpty(_dbPath) && !_externalDb)
                    XlsxToSqliteImporter.CleanupDb(_dbPath);

                var progressInt = new Progress<int>(rows =>
                    Dispatcher.Invoke(() => loadingText.Text = $"Импорт… {rows:N0} строк"));

                var qtyWarnings = new System.Collections.Concurrent.ConcurrentQueue<(int Row, string Value)>();
                var qtyDef = LinearCutColumns.Definitions.FirstOrDefault(d => d.SqlName == "qty");
                var headerOverrides = LinearCutColumns.BuildHeaderOverrides(_columnConfigTable);

                _dbPath = await Task.Run(() =>
                    XlsxToSqliteImporter.Import(filePath, sheet, LinearCutColumns.Definitions,
                        (IProgress<int>)progressInt,
                        System.Threading.CancellationToken.None,
                        (def, val, row) =>
                        {
                            if (def.SqlName == "qty")
                                qtyWarnings.Enqueue((row, val));
                        },
                        headerOverrides,
                        LinearCutColumns.ViewName));

                _externalDb = false;

                if (qtyDef != null && !qtyWarnings.IsEmpty)
                {
                    Dispatcher.Invoke(() =>
                    {
                        MessageBox.Show(
                            $"В столбце «{LinearCutColumns.HeaderFor(qtyDef, headerOverrides)}» обнаружены нечисловые значения ({qtyWarnings.Count} шт.).\n" +
                            "Эти строки будут загружены с пустым количеством.",
                            "Предупреждение", MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                }

                // ponytail: only columns the sheet actually has (no synthetic/empty role columns)
                _presentSqlCols = XlsxToSqliteImporter.MatchedSqlNames(_fileBytes, sheet, LinearCutColumns.Definitions);

                // ponytail: load filtered rows, not the full table
                var ruleSets = GetAllRuleSets();
                var dt = await Task.Run(() =>
                {
                    if (ruleSets.Count > 0 && ruleSets.Any(rs => rs.IsEnabled))
                        return CutDataQuery.Execute(_dbPath, ruleSets, headerOverrides, _presentSqlCols);
                    return CutDataQuery.ExecuteWithoutRules(_dbPath, headerOverrides, _presentSqlCols);
                });

                EnsureColumnConfig(dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList());
                ColumnPresenceGuard.AssertOnlySourceColumns(dt, headerOverrides, _presentSqlCols, filePath);
                _dataStore.Initialize(dt, _columnConfigTable, filePath);
                _imported = true;

                ruleSetControl.DbPath = _dbPath;

                Dispatcher.Invoke(() =>
                {
                    dgInput.ItemsSource = _dataStore.ProcessedDataTable.DefaultView;
                    InitializeColumnRoleSelectors();
                    RefreshColumnsVisuals();
                    DataLoaded?.Invoke(this, EventArgs.Empty);
                });

                return true;
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    MessageBox.Show("Ошибка импорта: " + ex.Message);
                });
                return false;
            }
            finally
            {
                Dispatcher.Invoke(() =>
                {
                    dgInput.IsEnabled = true;
                    loadingIndicator.Visibility = Visibility.Collapsed;
                });
            }
        }

        // ponytail: headers only (LIMIT 0) — build column config without loading row data
        private static List<string> GetColumnHeaders(string dbPath, IEnumerable<string> includedSql = null)
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = LinearCutColumns.BuildSelectClause(null, includedSql) + $" FROM {LinearCutColumns.ViewName} LIMIT 0";
            using var rdr = cmd.ExecuteReader();
            var headers = new List<string>(rdr.FieldCount);
            for (int i = 0; i < rdr.FieldCount; i++)
                headers.Add(rdr.GetName(i));
            return headers;
        }

public List<string> GetCheckedCols(string colType)
        {
            if (_columnConfigTable == null) return new List<string>();
            var result = _columnConfigTable.AsEnumerable()
                .Where(r => r[colType] != DBNull.Value && (bool)r[colType])
                .Select(r => r["ColName"].ToString())
                .ToList();
            return result;
        }

        /// <summary>
        /// Загружает сохранённое состояние видимости столбцов для текущего файла.
        /// </summary>
        private void LoadHiddenColumnsForCurrentFile()
        {
            _hiddenColumns.Clear();
            _mainDataCache = null;
            if (string.IsNullOrEmpty(_currentFilePath)) return;
            foreach (var name in CutSettingsProvider.LoadHiddenColumns(_currentFilePath))
                _hiddenColumns.Add(name);
        }

        /// <summary>
        /// Сохраняет состояние видимости столбцов для текущего файла.
        /// </summary>
        private void SaveHiddenColumns()
        {
            if (string.IsNullOrEmpty(_currentFilePath)) return;
            CutSettingsProvider.SaveHiddenColumns(_currentFilePath, _hiddenColumns.ToList());
        }

        /// <summary>
        /// Истина, если столбцу назначена роль (его нельзя скрыть — он нужен на следующих вкладках).
        /// </summary>
        private bool HasRole(string colName)
        {
            if (_columnConfigTable == null) return false;
            var row = _columnConfigTable.AsEnumerable().FirstOrDefault(r => r["ColName"]?.ToString() == colName);
            if (row == null) return false;
            foreach (var roleCol in new[] { "IsKey", "IsName", "IsVal", "IsQty", "IsLeftAngle", "IsRightAngle", "IsColor" })
            {
                if (row.Table.Columns.Contains(roleCol) && row[roleCol] != DBNull.Value && (bool)row[roleCol])
                    return true;
            }
            return false;
        }

        private static string ColumnNameOf(DataGridColumn col)
        {
            return col.Header is ColumnRoleSelector s ? s.ColumnName : col.Header?.ToString();
        }

        /// <summary>
        /// Открывает меню выбора отображаемых столбцов таблицы предпросмотра.
        /// Меню остаётся открытым при изменении нескольких столбцов и закрывается по потере фокуса.
        /// </summary>
        private void OnColumnMenuClick(object sender, RoutedEventArgs e)
        {
            var panel = new StackPanel();
            foreach (var col in dgInput.Columns)
            {
                string colName = ColumnNameOf(col);
                if (string.IsNullOrEmpty(colName) || colName == "_ArticleKey_") continue;

                bool hasRole = HasRole(colName);
                var cb = new CheckBox
                {
                    Content = colName,
                    IsChecked = !_hiddenColumns.Contains(colName),
                    IsEnabled = !hasRole,
                    Margin = new Thickness(2),
                    Tag = col
                };
                cb.Checked += OnColumnVisibilityToggled;
                cb.Unchecked += OnColumnVisibilityToggled;
                panel.Children.Add(cb);
            }

            columnsPopup.Child = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                Child = new ScrollViewer { MaxHeight = 300, Content = panel }
            };
            columnsPopup.IsOpen = true;
        }

        private void OnColumnVisibilityToggled(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox cb || cb.Tag is not DataGridColumn col) return;
            string colName = ColumnNameOf(col);
            if (string.IsNullOrEmpty(colName)) return;

            bool visible = cb.IsChecked == true;
            if (visible)
                _hiddenColumns.Remove(colName);
            else
                _hiddenColumns.Add(colName);

            _mainDataCache = null;
            col.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            SaveHiddenColumns();
        }

        /// <summary>
        /// Возвращает копию таблицы без скрытых столбцов. Если скрытых столбцов нет — исходную таблицу.
        /// </summary>
        private DataTable StripHiddenColumns(DataTable source)
        {
            if (source == null || _hiddenColumns.Count == 0) return source;

            var dt = source.Clone();
            foreach (var h in _hiddenColumns)
            {
                if (dt.Columns.Contains(h))
                    dt.Columns.Remove(h);
            }

            foreach (DataRow r in source.Rows)
            {
                var nr = dt.NewRow();
                foreach (DataColumn c in dt.Columns)
                    nr[c.ColumnName] = r[c.ColumnName];
                dt.Rows.Add(nr);
            }
            return dt;
        }

        /// <summary>
        /// Автоматически назначает роли столбцам на основе их заголовков.
        /// Правила: "Артикул" → IsKey, "Длина" → IsVal, "Наименование" → IsName,
        /// "Цвет" → IsColor, содержит "лев" и "угол" → IsLeftAngle, содержит "прав" и "угол" → IsRightAngle.
        /// Для взаимоисключающих ролей назначается только первому совпавшему столбцу.
        /// </summary>
        private void AutoAssignFromDefinitions(DataTable columnConfig)
        {
            if (columnConfig == null) return;
            var assigned = new HashSet<string>();
            foreach (DataRow row in columnConfig.Rows)
            {
                string colName = row["ColName"]?.ToString();
                if (string.IsNullOrEmpty(colName)) continue;

                var def = LinearCutColumns.Definitions.FirstOrDefault(d => d.Header == colName);
                if (def == null) continue;

                if (def.SqlName == "article"     && !assigned.Contains("IsKey"))       { row["IsKey"] = true; assigned.Add("IsKey"); }
                if (def.SqlName == "name"        && !assigned.Contains("IsName"))      { row["IsName"] = true; assigned.Add("IsName"); }
                if (def.SqlName == "length"      && !assigned.Contains("IsVal"))       { row["IsVal"] = true; assigned.Add("IsVal"); }
                // Количество (qty) назначается только вручную — автоназначение убрано
                if (def.SqlName == "left_angle"  && !assigned.Contains("IsLeftAngle")) { row["IsLeftAngle"] = true; assigned.Add("IsLeftAngle"); }
                if (def.SqlName == "right_angle" && !assigned.Contains("IsRightAngle")){ row["IsRightAngle"] = true; assigned.Add("IsRightAngle"); }
                if (def.SqlName == "color"       && !assigned.Contains("IsColor"))     { row["IsColor"] = true; assigned.Add("IsColor"); }
            }
        }

private void AutoAssignColumnRoles(DataTable columnConfig)
        {
            if (columnConfig == null) return;

            // Отслеживаем, какие роли уже назначены
            var assignedRoles = new HashSet<string>();

            foreach (DataRow row in columnConfig.Rows)
            {
                string colName = row["ColName"]?.ToString();
                if (string.IsNullOrEmpty(colName)) continue;

                string lower = colName.ToLowerInvariant();

                // Артикул → IsKey
                if (lower.Contains("артикул") && !assignedRoles.Contains("IsKey"))
                {
                    row["IsKey"] = true;
                    assignedRoles.Add("IsKey");
                }

                // Наименование → IsName
                if (lower.Contains("наименование") && !assignedRoles.Contains("IsName"))
                {
                    row["IsName"] = true;
                    assignedRoles.Add("IsName");
                }

                // Длина → IsVal
                if (lower.Contains("длина") && !assignedRoles.Contains("IsVal"))
                {
                    row["IsVal"] = true;
                    assignedRoles.Add("IsVal");
                }

                // Цвет → IsColor
                if (lower.Contains("цвет") && !assignedRoles.Contains("IsColor"))
                {
                    row["IsColor"] = true;
                    assignedRoles.Add("IsColor");
                }

                // Левый угол: содержит "лев" и "угол"
                if (lower.Contains("лев") && lower.Contains("угол") && !assignedRoles.Contains("IsLeftAngle"))
                {
                    row["IsLeftAngle"] = true;
                    assignedRoles.Add("IsLeftAngle");
                }

                // Правый угол: содержит "прав" и "угол"
                if (lower.Contains("прав") && lower.Contains("угол") && !assignedRoles.Contains("IsRightAngle"))
                {
                    row["IsRightAngle"] = true;
                    assignedRoles.Add("IsRightAngle");
                }
            }
        }

        private void OnDgInputLoadingRow(object sender, DataGridRowEventArgs e)
        {
            if (_dataStore.ProcessedDataTable == null) return;
            var row = e.Row;
            int rowIndex = e.Row.GetIndex();

            bool isInvalid = _invalidRows.Contains(rowIndex);
            
            if (isInvalid)
            {
                row.Background = Brushes.LightCoral;
                row.Foreground = Brushes.White;
                return;
            }

            // Подсвечиваем только ячейки, где ключи были автозаполнены
            var autoFilledCols = new List<string>();
            foreach (var key in _dataStore.AutoFilledKeys)
            {
                if (key.row == rowIndex)
                    autoFilledCols.Add(key.colName);
            }

            if (autoFilledCols.Count > 0)
            {
                row.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var presenter = FindVisualChild<DataGridCellsPresenter>(row);
                    if (presenter == null) return;

                    foreach (var col in dgInput.Columns)
                    {
                        string colName = col.Header is ColumnRoleSelector selector ? selector.ColumnName : col.Header?.ToString();
                        if (string.IsNullOrEmpty(colName)) continue;

                        if (autoFilledCols.Contains(colName))
                        {
                            var cell = presenter.ItemContainerGenerator.ContainerFromIndex(dgInput.Columns.IndexOf(col)) as DataGridCell;
                            if (cell != null)
                            {
                                cell.Foreground = Brushes.Red;
                            }
                        }
                    }
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        private void OnDgInputAutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            string colName = e.PropertyName;

            // Скрываем служебный столбец _ArticleKey_
            if (colName == "_ArticleKey_")
            {
                e.Cancel = true;
                return;
            }

            // Применяем сохранённую видимость столбца
            e.Column.Visibility = _hiddenColumns.Contains(colName) ? Visibility.Collapsed : Visibility.Visible;

            var selector = new ColumnRoleSelector
            {
                ColumnName = colName
            };
            selector.RoleChanged += OnColumnRoleChanged;

            // Сохраняем ссылку на селектор
            _columnRoleSelectors[colName] = selector;

            // Устанавливаем кастомный заголовок
            e.Column.Header = selector;

            // Раскраска ячеек по ролям будет применена в RefreshColumnsVisuals
        }

        private void OnDgInputLoaded(object sender, RoutedEventArgs e)
        {
            dgInput.Dispatcher.BeginInvoke(new Action(() =>
            {
                InitializeColumnRoleSelectors();
                RefreshColumnsVisuals();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// Инициализирует состояние селекторов ролей из _columnConfigTable.
        /// </summary>
        private void InitializeColumnRoleSelectors()
        {
            if (_columnConfigTable == null) return;

            foreach (DataRow row in _columnConfigTable.Rows)
            {
                string colName = row["ColName"]?.ToString();
                if (string.IsNullOrEmpty(colName)) continue;

                if (_columnRoleSelectors.TryGetValue(colName, out var selector))
                {
                    string[] roleCols = { "IsKey", "IsName", "IsVal", "IsQty", "IsLeftAngle", "IsRightAngle", "IsColor" };
                    foreach (var roleCol in roleCols)
                    {
                        if (row.Table.Columns.Contains(roleCol) && row[roleCol] != DBNull.Value && (bool)row[roleCol])
                        {
                            selector.SetRoleChecked(roleCol, true);
                        }
                    }
                }
            }
        }

        private void OnColumnRoleChanged(object sender, RoleChangedEventArgs e)
        {
            if (_columnConfigTable == null) return;

            // Обновляем _columnConfigTable
            var row = _columnConfigTable.AsEnumerable().FirstOrDefault(r => r["ColName"]?.ToString() == e.ColumnName);
            if (row != null)
            {
                if (row.Table.Columns.Contains(e.RoleKey))
                {
                    row[e.RoleKey] = e.IsChecked;
                }
            }

            // Распространяем изменение на все остальные селекторы: если другой столбец имел эту же роль — снимаем
            if (e.IsChecked)
            {
                foreach (var kvp in _columnRoleSelectors)
                {
                    if (kvp.Key != e.ColumnName)
                    {
                        var otherSelector = kvp.Value;
                        if (otherSelector.GetCheckedRole() == e.RoleKey)
                        {
                            otherSelector.SetRoleChecked(e.RoleKey, false);

                            // Обновляем DataTable
                            var otherRow = _columnConfigTable.AsEnumerable().FirstOrDefault(r => r["ColName"]?.ToString() == kvp.Key);
                            if (otherRow != null && otherRow.Table.Columns.Contains(e.RoleKey))
                            {
                                otherRow[e.RoleKey] = false;
                            }
                        }
                    }
                }
            }

            // Обновляем хранилище и UI
            _dataStore.UpdateColumnConfig(_columnConfigTable);
            RefreshColumnsVisuals();

            if (_imported)
                ColumnMappingChanged?.Invoke(this, EventArgs.Empty);
            else
                SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void RefreshColumnsVisuals()
        {
            if (_columnConfigTable == null || dgInput.Columns.Count == 0) return;

            // Цвета ролей
            var roleColors = new Dictionary<string, Brush>
            {
                { "IsKey", Brushes.LightGreen },
                { "IsName", Brushes.LightPink },
                { "IsVal", Brushes.LightYellow },
                { "IsQty", Brushes.LightCyan },
                { "IsLeftAngle", Brushes.LightBlue },
                { "IsRightAngle", Brushes.Lavender },
                { "IsColor", Brushes.LightSalmon }
            };

            var baseHeaderStyle = FindResource(typeof(DataGridColumnHeader)) as Style;
            var baseCellStyle = FindResource(typeof(DataGridCell)) as Style;

            foreach (var col in dgInput.Columns)
            {
                string colName = col.Header is ColumnRoleSelector selector ? selector.ColumnName : col.Header?.ToString();
                if (string.IsNullOrEmpty(colName)) continue;

                var row = _columnConfigTable.AsEnumerable().FirstOrDefault(r => r["ColName"]?.ToString() == colName);
                if (row == null) continue;

                Brush roleBrush = null;
                foreach (var kvp in roleColors)
                {
                    if (row.Table.Columns.Contains(kvp.Key) && row[kvp.Key] != DBNull.Value && (bool)row[kvp.Key])
                    {
                        roleBrush = kvp.Value;
                        break; // первый найденный цвет
                    }
                }

                if (roleBrush != null)
                {
                    // Стиль заголовка
                    var headerStyle = new Style(typeof(DataGridColumnHeader), baseHeaderStyle);
                    headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, roleBrush));
                    col.HeaderStyle = headerStyle;

                    // Стиль ячеек — раскрашивает весь столбец
                    var cellStyle = new Style(typeof(DataGridCell), baseCellStyle);
                    cellStyle.Setters.Add(new Setter(Control.BackgroundProperty, roleBrush));
                    cellStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Normal));
                    col.CellStyle = cellStyle;
                }
                else
                {
                    col.ClearValue(DataGridColumn.HeaderStyleProperty);
                    col.ClearValue(DataGridColumn.CellStyleProperty);
                }
            }
        }

        private void OnDefaultStockChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cbDefaultStock.SelectedItem != null)
            {
                _defaultBarLength = (double)cbDefaultStock.SelectedItem;
                CutSettingsProvider.SaveDefaultStockLength(_defaultBarLength);
                SettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void OnDefaultPresetChanged(object sender, SelectionChangedEventArgs e)
        {
            _defaultPreset = cbDefaultPreset.SelectedItem as PresetModel;
            CutSettingsProvider.SaveDefaultPresetName(_defaultPreset?.Name);
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnAddStock(object sender, RoutedEventArgs e)
        {
            var inputWindow = new Window
            {
                Title = "Добавить хлыст",
                Width = 300,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new StackPanel { Margin = new Thickness(10) };
            panel.Children.Add(new TextBlock { Text = "Длина хлыста (мм):" });
            var tb = new TextBox { Text = "6000", Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tb);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var btnOk = new Button { Content = "OK", Width = 70, Margin = new Thickness(0, 0, 5, 0) };
            var btnCancel = new Button { Content = "Отмена", Width = 70 };
            btnOk.Click += (s, ev) => { inputWindow.DialogResult = true; inputWindow.Close(); };
            btnCancel.Click += (s, ev) => { inputWindow.DialogResult = false; inputWindow.Close(); };
            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            panel.Children.Add(btnPanel);
            inputWindow.Content = panel;

            if (inputWindow.ShowDialog() == true && double.TryParse(tb.Text, out double len) && len > 0)
            {
                _stockLengths.Add(new StockLengthModel { Length = len, IsEnabled = true });
                UpdateDefaultCombos();
                cbDefaultStock.SelectedIndex = cbDefaultStock.Items.Count - 1;
                CutSettingsProvider.SaveStockLengths(_stockLengths);
            }
        }

        private void OnRemoveStock(object sender, RoutedEventArgs e)
        {
            if (_stockLengths.Count <= 1) { MessageBox.Show("Должен остаться хотя бы один хлыст!"); return; }
            if (cbDefaultStock.SelectedIndex >= 0)
            {
                int idx = cbDefaultStock.SelectedIndex;
                _stockLengths.RemoveAt(idx);
                UpdateDefaultCombos();
                if (cbDefaultStock.Items.Count > 0)
                    cbDefaultStock.SelectedIndex = Math.Min(idx, cbDefaultStock.Items.Count - 1);
                CutSettingsProvider.SaveStockLengths(_stockLengths);
            }
        }

        private void OnAddPreset(object sender, RoutedEventArgs e)
        {
            var inputWindow = new Window
            {
                Title = "Добавить пресет",
                Width = 350,
                Height = 280,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new Grid { Margin = new Thickness(10) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            panel.Children.Add(new TextBlock { Text = "Название:", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow((panel.Children[^1] as TextBlock), 0); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbName = new TextBox { Text = "Новый пресет", Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbName); Grid.SetRow(tbName, 0); Grid.SetColumn(tbName, 1);

            panel.Children.Add(new TextBlock { Text = "Обрезка начало:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow((panel.Children[^1] as TextBlock), 1); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbTrimStart = new TextBox { Text = "10", Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbTrimStart); Grid.SetRow(tbTrimStart, 1); Grid.SetColumn(tbTrimStart, 1);

            panel.Children.Add(new TextBlock { Text = "Обрезка конец:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow((panel.Children[^1] as TextBlock), 2); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbTrimEnd = new TextBox { Text = "10", Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbTrimEnd); Grid.SetRow(tbTrimEnd, 2); Grid.SetColumn(tbTrimEnd, 1);

            panel.Children.Add(new TextBlock { Text = "Ширина реза:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow((panel.Children[^1] as TextBlock), 3); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbCutWidth = new TextBox { Text = "4", Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbCutWidth); Grid.SetRow(tbCutWidth, 3); Grid.SetColumn(tbCutWidth, 1);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var btnOk = new Button { Content = "OK", Width = 70, Margin = new Thickness(0, 0, 5, 0) };
            var btnCancel = new Button { Content = "Отмена", Width = 70 };
            btnOk.Click += (s, ev) => { inputWindow.DialogResult = true; inputWindow.Close(); };
            btnCancel.Click += (s, ev) => { inputWindow.DialogResult = false; inputWindow.Close(); };
            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            panel.Children.Add(btnPanel); Grid.SetRow(btnPanel, 4); Grid.SetColumnSpan(btnPanel, 2);
            inputWindow.Content = panel;

            if (inputWindow.ShowDialog() == true)
            {
                _presets.Add(new PresetModel
                {
                    Name = tbName.Text,
                    TrimStart = double.TryParse(tbTrimStart.Text, out var ts) ? ts : 10,
                    TrimEnd = double.TryParse(tbTrimEnd.Text, out var te) ? te : 10,
                    CutWidth = double.TryParse(tbCutWidth.Text, out var cw) ? cw : 4
                });
                dgPresets.Items.Refresh();
                UpdateDefaultCombos();
                CutSettingsProvider.SaveAll(_presets);
            }
        }

        private void OnPresetRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            var dep = (DependencyObject)e.OriginalSource;
            while (dep != null && dep is not DataGridRow)
                dep = VisualTreeHelper.GetParent(dep);

            if (dep is DataGridRow row)
            {
                dgPresets.SelectedIndex = row.GetIndex();
                var menu = new ContextMenu();
                var editItem = new MenuItem { Header = "Редактировать" };
                editItem.Click += (s, ev) => EditPreset(row.GetIndex());
                var deleteItem = new MenuItem { Header = "Удалить" };
                deleteItem.Click += (s, ev) => DeletePreset(row.GetIndex());
                menu.Items.Add(editItem);
                menu.Items.Add(deleteItem);
                menu.IsOpen = true;
            }
        }

        private void EditPreset(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _presets.Count) return;
            var preset = _presets[rowIndex];

            var inputWindow = new Window
            {
                Title = "Редактировать пресет",
                Width = 350,
                Height = 280,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new Grid { Margin = new Thickness(10) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            panel.Children.Add(new TextBlock { Text = "Название:", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow((panel.Children[^1] as TextBlock), 0); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbName = new TextBox { Text = preset.Name, Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbName); Grid.SetRow(tbName, 0); Grid.SetColumn(tbName, 1);

            panel.Children.Add(new TextBlock { Text = "Обрезка начало:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow((panel.Children[^1] as TextBlock), 1); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbTrimStart = new TextBox { Text = preset.TrimStart.ToString(), Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbTrimStart); Grid.SetRow(tbTrimStart, 1); Grid.SetColumn(tbTrimStart, 1);

            panel.Children.Add(new TextBlock { Text = "Обрезка конец:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow((panel.Children[^1] as TextBlock), 2); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbTrimEnd = new TextBox { Text = preset.TrimEnd.ToString(), Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbTrimEnd); Grid.SetRow(tbTrimEnd, 2); Grid.SetColumn(tbTrimEnd, 1);

            panel.Children.Add(new TextBlock { Text = "Ширина реза:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow((panel.Children[^1] as TextBlock), 3); Grid.SetColumn((panel.Children[^1] as TextBlock), 0);
            var tbCutWidth = new TextBox { Text = preset.CutWidth.ToString(), Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(tbCutWidth); Grid.SetRow(tbCutWidth, 3); Grid.SetColumn(tbCutWidth, 1);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var btnOk = new Button { Content = "OK", Width = 70, Margin = new Thickness(0, 0, 5, 0) };
            var btnCancel = new Button { Content = "Отмена", Width = 70 };
            btnOk.Click += (s, ev) => { inputWindow.DialogResult = true; inputWindow.Close(); };
            btnCancel.Click += (s, ev) => { inputWindow.DialogResult = false; inputWindow.Close(); };
            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            panel.Children.Add(btnPanel); Grid.SetRow(btnPanel, 4); Grid.SetColumnSpan(btnPanel, 2);
            inputWindow.Content = panel;

            if (inputWindow.ShowDialog() == true)
            {
                preset.Name = tbName.Text;
                preset.TrimStart = double.TryParse(tbTrimStart.Text, out var ts) ? ts : preset.TrimStart;
                preset.TrimEnd = double.TryParse(tbTrimEnd.Text, out var te) ? te : preset.TrimEnd;
                preset.CutWidth = double.TryParse(tbCutWidth.Text, out var cw) ? cw : preset.CutWidth;
                dgPresets.Items.Refresh();
                CutSettingsProvider.SaveAll(_presets);
                UpdateDefaultCombos();
            }
        }

        private void DeletePreset(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _presets.Count) return;
            var preset = _presets[rowIndex];
            if (MessageBox.Show($"Удалить пресет \"{preset.Name}\"?", "Подтверждение", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _presets.RemoveAt(rowIndex);
                dgPresets.Items.Refresh();
                CutSettingsProvider.SaveAll(_presets);
                UpdateDefaultCombos();
            }
        }

        public void LoadSettings(DataTable mainDataTable, double defaultBarLength, PresetModel defaultPreset,
            List<StockLengthModel> stockLengths, List<PresetModel> presets, DataTable columnConfig)
        {
            _defaultBarLength = defaultBarLength;
            _defaultPreset = defaultPreset;
            _stockLengths = stockLengths;
            _presets = presets;
            dgPresets.ItemsSource = _presets;
            UpdateDefaultCombos();

            if (defaultPreset != null)
            {
                int idx = presets.FindIndex(p => p.Name == defaultPreset.Name);
                if (idx >= 0)
                {
                    _defaultPreset = presets[idx];
                    cbDefaultPreset.SelectedIndex = idx + 1;
                    CutSettingsProvider.SaveDefaultPresetName(_defaultPreset.Name);
                }
            }

            if (columnConfig != null)
            {
                _columnConfigTable = columnConfig;
            }
            
            // Обновляем обработанные данные через DataStoreService (OnProcessedDataChanged обновит UI)
            if (mainDataTable != null && columnConfig != null)
            {
                _dataStore.Initialize(mainDataTable, columnConfig, null);
            }
        }

        public bool ValidateData()
        {
            if (_dataStore.ProcessedDataTable == null) return true;

            var vals = GetCheckedCols("IsVal");
            var qtys = GetCheckedCols("IsQty");
            
            if (!vals.Any()) return true;

            _invalidRows.Clear();
            
            DataTable errorsTable = _dataStore.ProcessedDataTable.Clone();
            errorsTable.Columns.Add("Описание ошибки", typeof(string));

            for (int i = 0; i < _dataStore.ProcessedDataTable.Rows.Count; i++)
            {
                var row = _dataStore.ProcessedDataTable.Rows[i];
                List<string> errors = new List<string>();

                foreach (var valCol in vals)
                {
                    if (row[valCol] == DBNull.Value || string.IsNullOrWhiteSpace(row[valCol].ToString()))
                    {
                        errors.Add($"Длина '{valCol}' пустая");
                    }
                    else if (!double.TryParse(row[valCol].ToString().Replace('.', ','), out double v) || v <= 0)
                    {
                        errors.Add($"Длина '{valCol}' ({row[valCol]}) не является положительным числом");
                    }
                }

                foreach (var qtyCol in qtys)
                {
                    if (row[qtyCol] != DBNull.Value && !string.IsNullOrWhiteSpace(row[qtyCol].ToString()))
                    {
                        if (!double.TryParse(row[qtyCol].ToString().Replace('.', ','), out double q) || q <= 0)
                        {
                            errors.Add($"Кол-во '{qtyCol}' ({row[qtyCol]}) не является положительным числом");
                        }
                    }
                }

                if (errors.Count > 0)
                {
                    _invalidRows.Add(i);
                    var newRow = errorsTable.NewRow();
                    for (int c = 0; c < _dataStore.ProcessedDataTable.Columns.Count; c++)
                    {
                        newRow[c] = row[c];
                    }
                    newRow["Описание ошибки"] = string.Join("; ", errors);
                    errorsTable.Rows.Add(newRow);
                }
            }

            if (errorsTable.Rows.Count > 0)
            {
                var dialog = new ValidationDialog(errorsTable);
                dialog.Owner = Window.GetWindow(this);
                if (dialog.ShowDialog() == true && dialog.Ignored)
                {
                    RefreshDataGridVisuals();
                    return true;
                }
                
                _invalidRows.Clear();
                RefreshDataGridVisuals();
                return false;
            }

            RefreshDataGridVisuals();
            return true;
        }

        private void RefreshDataGridVisuals()
        {
            if (dgInput != null)
            {
                dgInput.Items.Refresh();
            }
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                    return typedChild;

                var result = FindVisualChild<T>(child);
                if (result != null)
                    return result;
            }
            return null;
        }

        public void UpdateArticleSettings(Dictionary<string, ArticleSettings> articleSettings)
        {
            if (articleSettings != null && articleSettings.Count > 0)
            {
                var firstSettings = articleSettings.Values.First();
                
                if (firstSettings.BarLength.HasValue)
                {
                    _defaultBarLength = firstSettings.BarLength.Value;
                    CutSettingsProvider.SaveDefaultStockLength(_defaultBarLength);
                }
                
                if (firstSettings.Preset != null)
                {
                    _defaultPreset = firstSettings.Preset;
                    CutSettingsProvider.SaveDefaultPresetName(_defaultPreset.Name);
                }
                
                UpdateDefaultCombos();
                SettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}

