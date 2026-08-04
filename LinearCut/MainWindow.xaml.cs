using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.ObjectModel;
using System.Linq;
using System.Data;
using LinearCut.Controls;
using LinearCut.Config;
using LinearCut.Models;
using LinearCut.Services;
using Amber.Shared.Models;
using Amber.Shared.Services;

namespace LinearCut
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            
            // Подписываемся на событие изменения настроек
            dataSettingsControl.SettingsChanged += OnSettingsChanged;
            
            // Подписываемся на событие загрузки данных из Excel
            dataSettingsControl.DataLoaded += OnDataLoaded;

            // Подписываемся на изменение набора правил
            dataSettingsControl.RulesChanged += OnRulesChanged;

            // Переназначение роли колонки → реимпорт Excel в SQLite
            dataSettingsControl.ColumnMappingChanged += OnColumnMappingChanged;

            // Подписываемся на событие применения настроек из GroupingControl
            groupingControl.SettingsApplied += OnGroupingSettingsApplied;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var settings = Services.CutSettingsProvider.LoadWindowSettings();
            
            if (!double.IsNaN(settings.Left) && !double.IsNaN(settings.Top))
            {
                this.Left = settings.Left;
                this.Top = settings.Top;
            }
            if (settings.Width > 0) this.Width = settings.Width;
            if (settings.Height > 0) this.Height = settings.Height;

            if (System.Enum.TryParse(settings.WindowState, out WindowState state))
            {
                this.WindowState = state;
            }
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Сохраняем данные о высотах профилей при закрытии программы
            SaveProfileHeights();
            
            var settings = new Services.CutSettingsProvider.WindowSettings
            {
                Left = this.WindowState == WindowState.Normal ? this.Left : this.RestoreBounds.Left,
                Top = this.WindowState == WindowState.Normal ? this.Top : this.RestoreBounds.Top,
                Width = this.WindowState == WindowState.Normal ? this.Width : this.RestoreBounds.Width,
                Height = this.WindowState == WindowState.Normal ? this.Height : this.RestoreBounds.Height,
                WindowState = this.WindowState.ToString()
            };
            
            Services.CutSettingsProvider.SaveWindowSettings(settings);
        }

        private void OnDataLoaded(object sender, System.EventArgs e)
        {
            InvalidatePipeline();
            UpdateArticleSettings();
        }
        private void OnSettingsChanged(object sender, System.EventArgs e)
        {
            InvalidatePipeline();

            if (dataSettingsControl.ColumnConfigTable != null)
            {
                DataStoreService.Instance.UpdateColumnConfig(dataSettingsControl.ColumnConfigTable);
            }
            
            UpdateArticleSettings();
            _articleSettingsInitialized = true;
        }

        private void UpdateArticleSettings()
        {
            var articleSettingsControl = (ArticleSettingsControl)FindName("articleSettingsControl");
            if (articleSettingsControl == null || dataSettingsControl.MainDataTable == null)
                return;

            var currentSettings = articleSettingsControl.GetSettings();

            articleSettingsControl.Initialize(
                dataSettingsControl.MainDataTable,
                dataSettingsControl.GetCheckedCols("IsKey"),
                dataSettingsControl.GetCheckedCols("IsName"),
                dataSettingsControl.GetCheckedCols("IsQty"),
                dataSettingsControl.GetCheckedCols("IsVal"),
                new ObservableCollection<StockLengthModel>(dataSettingsControl.StockLengths),
                new ObservableCollection<PresetModel>(dataSettingsControl.Presets),
                currentSettings,
                dataSettingsControl.DefaultBarLength,
                dataSettingsControl.DefaultPreset
            );
        }

        private void UpdateGrouping()
        {
            if (groupingControl == null || dataSettingsControl.MainDataTable == null)
                return;

            var articleSettingsControl = (ArticleSettingsControl)FindName("articleSettingsControl");
            var articleSettings = articleSettingsControl?.GetSettings() ?? new System.Collections.Generic.Dictionary<string, ArticleSettings>();

            groupingControl.Initialize(
                dataSettingsControl.DefaultBarLength,
                dataSettingsControl.DefaultPreset,
                new ObservableCollection<StockLengthModel>(dataSettingsControl.StockLengths),
                dataSettingsControl.Presets,
                dataSettingsControl.MainDataTable,
                dataSettingsControl.GetCheckedCols,
                dataSettingsControl.InvalidRows
            );

            // Pass article settings to GroupingControl if needed, or apply them
            foreach (var setting in articleSettings)
            {
                var articleRow = groupingControl.GetOrCreateArticleSettings(setting.Key);
                articleRow.BarLength = setting.Value.BarLength;
                articleRow.Preset = setting.Value.Preset;
                articleRow.ArticleDescription = setting.Value.ArticleDescription;
            }

            groupingControl.RunGroupingWithTabs();
        }

        private void OnGroupingSettingsApplied(object sender, System.Collections.Generic.Dictionary<string, ArticleSettings> settings)
        {
            dataSettingsControl.UpdateArticleSettings(settings);
        }

        // Изменение набора правил → сразу перефильтровываем (без оверлея и кнопки «Пересчёт»)
        private void OnRulesChanged(object sender, System.EventArgs e)
        {
            InvalidatePipeline();
            if (string.IsNullOrEmpty(dataSettingsControl.DbPath) || dataSettingsControl.ColumnConfigTable == null)
                return;
            ApplyRuleFilter(showAlert: false);
            UpdateArticleSettings();
            _articleSettingsInitialized = true;
        }

        // Переназначена роль колонки → нужен полный реимпорт Excel в SQLite
        private async void OnColumnMappingChanged(object sender, System.EventArgs e)
        {
            InvalidatePipeline();
            if (!dataSettingsControl.IsImported) return;
            await dataSettingsControl.PerformImport();
        }

        /// <summary>
        /// Перечитывает данные из SQLite с учётом включённых правил.
        /// Не перезагружает Excel — только фильтрует уже импортированную базу.
        /// </summary>
        private bool ApplyRuleFilter(bool showAlert)
        {
            if (string.IsNullOrEmpty(dataSettingsControl.DbPath) || dataSettingsControl.ColumnConfigTable == null)
                return true;

            var ruleSets = dataSettingsControl.GetAllRuleSets();
            var headerOverrides = LinearCutColumns.BuildHeaderOverrides(dataSettingsControl.ColumnConfigTable);
            var includedSql = dataSettingsControl.PresentSqlCols;
            var groupColumn = dataSettingsControl.GroupColumn;
            var groupFilter = dataSettingsControl.SelectedGroupFilter;
            DataTable filteredTable;
            if (ruleSets.Count > 0 && ruleSets.Any(rs => rs.IsEnabled))
                filteredTable = CutDataQuery.Execute(dataSettingsControl.DbPath, ruleSets, headerOverrides, includedSql, groupColumn, groupFilter);
            else
                filteredTable = CutDataQuery.ExecuteWithoutRules(dataSettingsControl.DbPath, headerOverrides, includedSql, groupColumn, groupFilter);

            if (filteredTable == null || filteredTable.Rows.Count == 0)
            {
                if (showAlert)
                    MessageBox.Show("Нет данных после применения фильтров. Проверьте набор правил.",
                        "Нет данных", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            ColumnPresenceGuard.AssertOnlySourceColumns(filteredTable, headerOverrides, includedSql, dataSettingsControl.DbPath);

            DataStoreService.Instance.Initialize(filteredTable, dataSettingsControl.ColumnConfigTable, "");
            return true;
        }

        private bool _isRevertingTab = false;

        private bool _articleSettingsInitialized;
        private bool _groupingInitialized;
        private bool _optimizationRun;

        private void EnsurePipelineUpTo(string targetTab)
        {
            if (dataSettingsControl.MainDataTable == null) return;

            if ((targetTab is "Группировка" or "Раскрой" or "Сохранение") && !_articleSettingsInitialized)
            {
                SaveProfileHeights();
                UpdateArticleSettings();
                _articleSettingsInitialized = true;
            }

            if ((targetTab is "Раскрой" or "Сохранение") && !_groupingInitialized)
            {
                UpdateGrouping();
                _groupingInitialized = true;
            }
        }

        private void InvalidatePipeline()
        {
            _articleSettingsInitialized = false;
            _groupingInitialized = false;
            _optimizationRun = false;
        }

        /// <summary>
        /// Предупреждение при переходе к раскрою, если включено несколько наборов правил.
        /// Режим «Несколько» сбрасывается после каждого перехода на страницу результатов.
        /// </summary>
        private void WarnAboutMultipleRuleSets()
        {
            var count = dataSettingsControl.EnabledRuleSetCount;
            if (count > 1)
                MessageBox.Show(
                    $"Выбрано несколько наборов фильтров ({count} шт.). Раскрой выполнится по объединению всех включённых наборов (ИЛИ).",
                    "Несколько наборов", MessageBoxButton.OK, MessageBoxImage.Warning);
            dataSettingsControl.ResetRuleSetMultiSelect();
        }

        private async void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source is TabControl tabControl && tabControl.Name == "tabControl")
            {
                if (_isRevertingTab) return;

                // Сохраняем высоты профилей при любом переключении вкладок
                if (_articleSettingsInitialized)
                {
                    SaveProfileHeights();
                }

                if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is TabItem removedTab2 && removedTab2.Header?.ToString() == "Данные")
                {
                    var keys = dataSettingsControl.GetCheckedCols("IsKey");
                    var vals = dataSettingsControl.GetCheckedCols("IsVal");
                    var qtys = dataSettingsControl.GetCheckedCols("IsQty");

                    if (!keys.Any())
                    {
                        MessageBox.Show("Не назначен столбец «Артикул» (ключевой столбец). Переход на другую вкладку невозможен.", "Настройка колонок", MessageBoxButton.OK, MessageBoxImage.Warning);
                        _isRevertingTab = true;
                        Dispatcher.BeginInvoke(new System.Action(() => { tabControl.SelectedItem = removedTab2; _isRevertingTab = false; }));
                        return;
                    }
                    if (!vals.Any())
                    {
                        MessageBox.Show("Не назначен столбец «Длина». Переход на другую вкладку невозможен.", "Настройка колонок", MessageBoxButton.OK, MessageBoxImage.Warning);
                        _isRevertingTab = true;
                        Dispatcher.BeginInvoke(new System.Action(() => { tabControl.SelectedItem = removedTab2; _isRevertingTab = false; }));
                        return;
                    }
                    if (!qtys.Any())
                    {
                        MessageBox.Show("Не назначен столбец «Количество». Переход на другую вкладку невозможен.", "Настройка колонок", MessageBoxButton.OK, MessageBoxImage.Warning);
                        _isRevertingTab = true;
                        Dispatcher.BeginInvoke(new System.Action(() => { tabControl.SelectedItem = removedTab2; _isRevertingTab = false; }));
                        return;
                    }

                    // ponytail: async import — revert tab, await import, then re-advance
                    if (!dataSettingsControl.IsImported)
                    {
                        string targetTabHeader = (tabControl.SelectedItem as TabItem)?.Header?.ToString();
                        _isRevertingTab = true;
                        tabControl.SelectedItem = removedTab2;

                        bool ok = await dataSettingsControl.PerformImport();
                        _isRevertingTab = false;

                        if (!ok) return;

                        if (!dataSettingsControl.ValidateData())
                            return;

                        // Re-advance to the tab the user wanted
                        for (int i = 0; i < tabControl.Items.Count; i++)
                        {
                            if ((tabControl.Items[i] as TabItem)?.Header?.ToString() == targetTabHeader)
                            {
                                tabControl.SelectedIndex = i;
                                break;
                            }
                        }
                        return;
                    }
                    else
                    {
                        if (!dataSettingsControl.ValidateData())
                        {
                            _isRevertingTab = true;
                            Dispatcher.BeginInvoke(new System.Action(() => { tabControl.SelectedItem = removedTab2; _isRevertingTab = false; }));
                            return;
                        }
                    }
                }

                if (tabControl.SelectedItem is TabItem selectedTab)
                {
                    if (selectedTab.Header?.ToString() == "Настройка артикулов")
                    {
                        LoadProfileHeights();
                        _articleSettingsInitialized = true;
                    }
                    else if (selectedTab.Header?.ToString() == "Группировка")
                    {
                        EnsurePipelineUpTo("Группировка");
                        UpdateGrouping();
                        _groupingInitialized = true;
                    }
                    else if (selectedTab.Header?.ToString() == "Раскрой")
                    {
                        EnsurePipelineUpTo("Раскрой");
                        WarnAboutMultipleRuleSets();
                        RunOptimization();
                        _optimizationRun = true;
                    }
                    else if (selectedTab.Header?.ToString() == "Сохранение")
                    {
                        EnsurePipelineUpTo("Сохранение");
                        if (!_optimizationRun)
                        {
                            RunOptimization();
                            _optimizationRun = true;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Сохраняет данные о высоте профилей в файл.
        /// </summary>
        private void SaveProfileHeights()
        {
            var articleSettingsControl = (ArticleSettingsControl)FindName("articleSettingsControl");
            if (articleSettingsControl != null)
            {
                // Сохранение теперь происходит в ArticleSettingsControl.GetSettings()
                var settings = articleSettingsControl.GetSettings();
            }
        }

        /// <summary>
        /// Загружает данные о высоте профилей из файла.
        /// </summary>
        private void LoadProfileHeights()
        {
            var articleSettingsControl = (ArticleSettingsControl)FindName("articleSettingsControl");
            if (articleSettingsControl != null)
            {
                // Получаем текущие настройки перед реинициализацией, чтобы сохранить выбор пользователя в текущей сессии
                var currentSettings = articleSettingsControl.GetSettings();

                // Обновляем настройки в ArticleSettingsControl (загрузка происходит внутри Initialize)
                articleSettingsControl.Initialize(
                    dataSettingsControl.MainDataTable,
                    dataSettingsControl.GetCheckedCols("IsKey"),
                    dataSettingsControl.GetCheckedCols("IsName"),
                    dataSettingsControl.GetCheckedCols("IsQty"),
                    dataSettingsControl.GetCheckedCols("IsVal"),
                    new ObservableCollection<StockLengthModel>(dataSettingsControl.StockLengths),
                    new ObservableCollection<PresetModel>(dataSettingsControl.Presets),
                    currentSettings,
                    dataSettingsControl.DefaultBarLength,
                    dataSettingsControl.DefaultPreset
                );
            }
        }

        private void RunOptimization()
        {
            if (dataSettingsControl.MainDataTable == null || groupingControl.GroupingTabControl.Items.Count == 0)
                return;

            // ponytail: apply rule filter to SQLite data, re-initialize DataStoreService
            if (!ApplyRuleFilter(showAlert: true))
                return;


            if (groupingControl.HasAnyManualErrors())
            {
                MessageBox.Show("Есть ошибки в ручном раскрое!\r\nИсправьте их перед запуском автоматического раскроя.", "Ошибка валидации", MessageBoxButton.OK, MessageBoxImage.Warning);
                tabControl.SelectedIndex = 2; // Возвращаемся на вкладку группировки
                return;
            }

            var keys = dataSettingsControl.GetCheckedCols("IsKey");
            var vals = dataSettingsControl.GetCheckedCols("IsVal");
            var qtyList = dataSettingsControl.GetCheckedCols("IsQty");
            var nameCols = dataSettingsControl.GetCheckedCols("IsName");
            var colorCols = dataSettingsControl.GetCheckedCols("IsColor");
            var qtyCol = qtyList.FirstOrDefault();

            if (!keys.Any() || !vals.Any() || !qtyList.Any()) return;

            var optimizer = new Services.CuttingService();
            var results = new System.Collections.Generic.List<Services.CuttingService.OptimizationResult>();
            var allGroupsForVerification = new System.Collections.Generic.List<Services.CuttingService.GroupData>();

            var uniqueArticles = DataStoreService.Instance.GetUniqueArticles();

            foreach (var groupKey in uniqueArticles)
            {
                if (string.IsNullOrWhiteSpace(groupKey)) continue;

                var articleView = DataStoreService.Instance.GetArticleView(groupKey);
                var sourceTable = DataStoreService.Instance.GroupedAndCleanDataTable ?? dataSettingsControl.MainDataTable;
                var dt = sourceTable.Clone();
                foreach (DataRowView drv in articleView)
                    dt.ImportRow(drv.Row);

                Diagnostic.LogDtBuildDiagnostics(articleView, dt, vals.First(), qtyCol, groupKey);

                var articleSettings = groupingControl.GetOrCreateArticleSettings(groupKey);
                var preset = groupingControl.GetEffectivePreset(groupKey);

                var groupList = new System.Collections.Generic.List<Services.CuttingService.GroupData>
                {
                    new Services.CuttingService.GroupData
                    {
                        GroupKey = groupKey,
                        ValueColumnName = vals.FirstOrDefault(),
                        QtyColumnName = qtyCol,
                        Table = dt
                    }
                };

                allGroupsForVerification.AddRange(groupList);

                // Выбираем только те хлысты, которые разрешены для данного артикула
                var enabledStocks = new System.Collections.Generic.List<StockLengthModel>();
                if (articleSettings.BarLength != null)
                {
                    enabledStocks.Add(new StockLengthModel { Length = articleSettings.BarLength.Value, IsEnabled = true });
                }
                else
                {
                    enabledStocks = dataSettingsControl.StockLengths.Where(s => s.IsEnabled).ToList();
                }

                // Формируем описание артикула (наименование + цвет) из первой строки группы
                var descriptionParts = new System.Collections.Generic.List<string>();
                DataRow firstRow = dt.Rows.Count > 0 ? dt.Rows[0] : null;
                if (firstRow != null)
                {
                    foreach (var nameCol in nameCols)
                    {
                        if (firstRow.Table.Columns.Contains(nameCol))
                        {
                            var val = firstRow[nameCol];
                            if (val != DBNull.Value && !string.IsNullOrWhiteSpace(val?.ToString()))
                                descriptionParts.Add(val.ToString());
                        }
                    }
                    foreach (var colorCol in colorCols)
                    {
                        if (firstRow.Table.Columns.Contains(colorCol))
                        {
                            var val = firstRow[colorCol];
                            if (val != DBNull.Value && !string.IsNullOrWhiteSpace(val?.ToString()))
                                descriptionParts.Add(val.ToString());
                        }
                    }
                }
                string articleDescription = descriptionParts.Count > 0 ? string.Join(" | ", descriptionParts) : null;

                // Здесь берется коллекция ManualCuts из настроек конкретной группы/артикула
                var groupResults = optimizer.OptimizeAllGroups(
                    groupList,
                    enabledStocks,
                    articleSettings.ManualCuts,
                    preset
                );

                // Назначаем описание артикула каждому результату
                foreach (var res in groupResults)
                    res.ArticleDescription = articleDescription;

                results.AddRange(groupResults);
            }

            if (!optimizer.VerifyOptimization(allGroupsForVerification, results))
            {
                int inC = 0; double inL = 0;
                foreach (var grp in allGroupsForVerification)
                {
                    if (grp.Table != null)
                    {
                        foreach (DataRow r in grp.Table.Rows)
                        {
                            var v = r[grp.ValueColumnName];
                            var q = string.IsNullOrEmpty(grp.QtyColumnName) ? null : r[grp.QtyColumnName];
                            
                            string valStr = v?.ToString().Replace('.', ',');
                            double l = string.IsNullOrWhiteSpace(valStr) ? 0 : (double.TryParse(valStr, out double dp) ? dp : 0);
                            
                            if (l > 0)
                            {
                                string qtyStr = q?.ToString().Replace('.', ',');
                                int c = 1;
                                if (!string.IsNullOrWhiteSpace(qtyStr))
                                {
                                    if (double.TryParse(qtyStr, out double dq) && dq > 0)
                                        c = (int)dq;
                                }
                                
                                inC += c;
                                inL += l * c;
                            }
                        }
                    }
                }
                int outC = results.Sum(r => r.TotalPartsCount);
                double outL = results.Sum(r => r.TotalPartsLength);
                
                MessageBox.Show($"Внимание: Количество или длина деталей в раскрое не совпадает с исходными данными!\r\nВход: {inC} шт, {inL} мм\r\nВыход: {outC} шт, {outL} мм", 
                                "Ошибка проверки", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            // Проверка целостности перемещения хлыстов ручного раскроя
            var defaultCutWidth = dataSettingsControl.DefaultPreset?.CutWidth ?? 4;
            var integrityErrors = optimizer.VerifyManualBarsIntegrity(results, allGroupsForVerification, defaultCutWidth);
            if (integrityErrors.Count > 0)
            {
                MessageBox.Show($"Ошибка целостности ручного раскроя:\r\n\r\n{string.Join("\r\n", integrityErrors)}", 
                                "Ошибка проверки целостности", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            var resultsControlObj = (ResultsControl)FindName("resultsControl");
            if (resultsControlObj != null)
            {
                resultsControlObj.DisplayResults(results);
            }

            var exportControlObj = (ExportControl)FindName("exportControl");
            if (exportControlObj != null)
            {
                string nameColumnName = dataSettingsControl.GetCheckedCols("IsName").FirstOrDefault();
                var keyColumnNames = keys.ToList();
                string valColumnName = vals.FirstOrDefault();
                string objectName = dataSettingsControl.ObjectName;
                dataSettingsControl.AddRecentObject();
                string leftAngleCol = dataSettingsControl.GetCheckedCols("IsLeftAngle").FirstOrDefault();
                string rightAngleCol = dataSettingsControl.GetCheckedCols("IsRightAngle").FirstOrDefault();
                string colorCol = dataSettingsControl.GetCheckedCols("IsColor").FirstOrDefault();
                var groupedTable = DataStoreService.Instance.GroupedAndCleanDataTable ?? dataSettingsControl.MainDataTable;
                // Строим groupedData напрямую из GroupedAndCleanDataTable (единый источник)
                var groupedData = new Dictionary<string, DataRow[]>();
                if (DataStoreService.Instance.GroupedAndCleanDataTable != null)
                {
                    foreach (var article in uniqueArticles)
                    {
                        var articleView = DataStoreService.Instance.GetArticleView(article);
                        var rows = articleView.Cast<DataRowView>().Select(drv => drv.Row).ToArray();
                        if (rows.Length > 0)
                            groupedData[article] = rows;

                        Diagnostic.LogArticleViewDiagnostics(articleView, valColumnName, qtyCol, article);
                    }
                }
                else
                {
                    groupedData = groupingControl.GetGroupedData();
                }
                // Собираем ручной раскрой по артикулам для валидации
                var manualCutsByArticle = new Dictionary<string, ObservableCollection<ManualCutRow>>();
                foreach (var article in uniqueArticles)
                {
                    var articleSettings = groupingControl.GetOrCreateArticleSettings(article);
                    if (articleSettings.ManualCuts != null && articleSettings.ManualCuts.Any())
                        manualCutsByArticle[article] = articleSettings.ManualCuts;
                }
                exportControlObj.LoadData(results, groupedTable, keyColumnNames, nameColumnName, valColumnName, qtyCol, objectName, leftAngleCol, rightAngleCol, colorCol, groupedData, dataSettingsControl.DefaultPreset?.CutWidth ?? 4, manualCutsByArticle);
            }
        }
    }
}

