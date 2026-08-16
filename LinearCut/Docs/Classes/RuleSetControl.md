# RuleSetControl

Пользовательский элемент управления (WPF `UserControl`) — таблица наборов правил фильтрации данных. Встраивается в `DataSettingsControl` на вкладке «Данные».

- Файл: `Controls/RuleSetControl.xaml.cs` (+ `Controls/RuleSetControl.xaml`)
- База: `System.Windows.Controls.UserControl`
- DI: нет. Хранит собственную `ObservableCollection<RuleSet>` и `RuleSetSelection`.
- Архитектура: механика грида и доменная логика порядка групп вынесены в общий код (Shared), чтобы не дублировать со StageFiller:
  - `Amber.Shared.UI.RuleSetsGridBehavior` — drag&drop строк/ветвей, автопрокрутка у краёв при перетаскивании, подавление прокрутки при клике по строке, горизонтальный align-left, выделение ветвей с подсветкой заголовков, hover-expand ветки при драге. `RuleSetControl` держит `_behavior`, в конструкторе настраивает колбэки (`AllGroups`, `AssignGroup`, `ReparentGroup`), `Attach`/`Detach` на `Loaded`/`Unloaded` окна.
  - `Amber.Shared.Services.RuleSetGrouping` — порядок групп (`GroupOrder`), `SyncGroupOrder`, `GetGroups`, `AddRuleSet`, `AssignGroup`, `MoveGroups`, `MoveItems`, `ReparentGroup`, `CanReparent`, path-хелперы (`PathAtLevel`/`ParentOf`/`DepthOf`), компарер для `CollectionView.CustomSort`.
- Публичный API (используется `DataSettingsControl` и `MainWindow`):
  - `RuleSets` (`ObservableCollection<RuleSet>`), `DbPath` (сеттер синхронизирует порядок групп и обновляет view), `RulesFilePath`, `HasRules`, `event RulesChanged`.
  - `GetEnabledRuleSets()`, `GetAllRuleSets()`.
  - Режим «Несколько»: `MultiSelectEnabled`, `EnabledRuleSetCount`, `HasMultipleRuleSetsEnabled`, `ResetMultiSelect()` — делегируют в `RuleSetSelection`.
  - `PersistOrderAndState()` — сохраняет порядок наборов в файл правил, порядок/свёртку групп в `LayoutStore`.
  - `AddRuleSet`, `AssignGroup`, `MoveGroups`, `MoveItems`, `ReparentGroup`, `GetGroups` — делегируют в `_grouping` (+ `RefreshView`/`AutoSaveRules`).
- Обработчики (app-specific):
  - `OnOpenRulesClick` / `OnSaveRulesClick` — открытие/сохранение файла правил `.json` (`RuleSetStore`). Сохранение только для открытого файла (`SaveRulesIfOpen`).
  - `OnPresetsClick` — `PresetsWindow` (менеджер пресетов наборов, требует открытый файл данных).
  - `OnAddClick` / `OnEditClick` / `OnDeleteClick` / `DuplicateSelectedRuleSets` — CRUD наборов с `RuleSetEditWindow`, подтверждение удаления.
  - `OnContextCreate/Edit/Duplicate/Delete/AssignGroup` — контекстное меню таблицы.
  - `OnRuleSetsPreviewKeyDown` (`Delete` → удалить), `OnRuleSetsPreviewRightMouseDown` (выделение строки под ПКМ).
  - `OnMoveUpClick` / `OnMoveDownClick` — кнопки ▲▼: если выделена группа (`_behavior.SelectedGroupsCount > 0`) — перемещают ветвь, иначе — строку в группе.
  - `OnRuleSetEnabledChanged` — чекбокс `IsEnabled` → `RuleSetSelection.SetEnabled` + `RulesChanged`.
  - `OnMultiSelectToggleClick` — тумблер режима «Несколько» + `UpdateMultiButtonVisual`.
  - `OnGroupHeaderLoaded` / `OnGroupExpanded` / `OnGroupCollapsed` — сворачивание ветвей; персистентность в `CollapsedGroups` (guard `exp.IsLoaded` + sentinel-guard).
  - `OnGroupHeader*` / `OnRuleSetsGrid*` — однострочные форварды в `_behavior`.
- Состояние:
  - `_rulesFilePath`, `_dbPath`, `CollapsedGroups` (HashSet, персистится в `LayoutStore`), `_grouping.GroupOrder` (персистится в `LayoutStore`).
  - `RuleSetSelection _selection` — эксклюзивность/мультивыбор включённых наборов.
- Таблица: `SelectionMode="Extended"`, `CanUserSortColumns="False"`, `ContextMenu`, `DataGrid.GroupStyle` с шаблоном `NestedGroupExpander` (многоуровневые группы по `Group0`/`Group1`/`Group2`, sentinel-уровни скрыты). Колонки: чекбокс «Вкл», «Набор» (`FullName`), «Описание».
