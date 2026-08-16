# MainWindow

Главное окно WPF. Содержит панель файла, таблицу наборов правил, таблицу правил выбранного набора и таблицу когорт с галочками выбора.

- Файл: `StageFiller/MainWindow.xaml.cs`
- База: `System.Windows.Window`
- DI: нет. `MainViewModel` создаётся в конструкторе, назначается `DataContext`.
- Механика таблицы наборов правил (drag&drop строк/ветвей, автопрокрутка у краёв, подавление прокрутки при клике, горизонтальный align-left, выделение ветвей, hover-expand, подсветка заголовков) вынесена в общий `Amber.Shared.UI.RuleSetsGridBehavior` (Shared). `MainWindow` держит экземпляр `_behavior`, в конструкторе настраивает колбэки (`AllGroups`, `AssignGroup`, `ReparentGroup`) и вызывает `_behavior.Attach(this)`. XAML-хендлеры группы/грида (`OnGroupHeader*`, `OnRuleSetsGrid*`) — однострочные форварды в `_behavior`. Утилиты визуального дерева (`FindAncestor`, `GetGroupPath`, `IsSentinelGroup`) — статические методы `RuleSetsGridBehavior`.
- Доменная логика порядка групп/мутаций (порядок групп, `AssignGroup`/`MoveGroups`/`MoveItems`/`ReparentGroup`/`CanReparent`, path-хелперы) — в `Amber.Shared.Services.RuleSetGrouping`; `MainViewModel` делегирует туда и держит `public static`-forwarders (`PathAtLevel`, `ParentOf`, `DepthOf`, `CanReparent`) для тестов.
- Обработчики (app-specific):
  - `OnOpenFileClick` — `OpenFileDialog` → `MainViewModel.OpenFile`
  - `OnOpenRulesClick` — `OpenFileDialog` → `MainViewModel.OpenRulesFile`
  - `OnSaveRulesClick` — сохранение правил (делегирует в `SaveRules()`)
  - `OnPresetsClick` — открывает `PresetsWindow` (менеджер пресетов наборов, `presets.json`)
  - `OnAddRuleSetClick` — открывает `RuleSetEditWindow` для нового набора (делегирует в `AddNewRuleSet`)
  - `OnEditRuleSetClick` — открывает `RuleSetEditWindow` для выбранного набора
  - `OnDeleteRuleSetClick` — удаляет выделенные наборы (делегирует в `DeleteSelectedRuleSets`)
  - `DeleteSelectedRuleSets` — мультивыделение, подтверждение через `MessageBox`, удаляет всё из `RuleSetsGrid.SelectedItems`
  - `DuplicateSelectedRuleSets` — дублирует выделенные наборы (копия после оригинала, суффикс « (копия)»)
  - `OnRuleSetsPreviewKeyDown` — `Delete` → `DeleteSelectedRuleSets`
  - `OnRuleSetsPreviewRightMouseDown` — выделение строки под курсором при ПКМ (если без Ctrl/Shift)
  - `OnContextCreate` / `OnContextDuplicate` / `OnContextDelete` — контекстное меню таблицы наборов
  - `OnContextAssignGroup` — открывает `GroupAssignWindow` для выбранных наборов
  - `OnContextEdit` — делегирует в `OnEditRuleSetClick`
  - `OnMoveUpClick` / `OnMoveDownClick` — кнопки ▲▼: если выделена группа (`_behavior.SelectedGroupsCount > 0`) — перемещают ветвь среди соседей, если строка — перемещают строку в группе
  - `OnGroupHeaderLoaded` / `OnGroupExpanded` / `OnGroupCollapsed` — сворачивание ветвей; персистентность в `MainViewModel.CollapsedGroups` (guard `exp.IsLoaded` + sentinel-guard). Механика hover-expand — в `RuleSetsGridBehavior`.
  - `OnRuleSetEnabledChanged` — чекбокс `IsEnabled` → `MainViewModel.SetRuleSetEnabled`
  - `OnShowResultClick` — открывает `ResultWindow`; если правила загружены, но ни один набор фильтров не включён (`ShouldWarnNoRulesSelected`) — предупреждение `OK/Cancel`: «Отмена» прерывает переход к результатам.
- Таблица наборов правил: `SelectionMode="Extended"` (мультивыделение через Ctrl/Shift), `CanUserSortColumns="False"`, `ContextMenu` (Создать/Изменить/Дублировать/Удалить/Изменить группу...), горячая клавиша `Delete`. `GroupStyle` — один, переиспользуется на всех уровнях; `Expander` через шаблон `NestedGroupExpander` (без штатного chrome, заголовок = `ToggleButton`-стрелка + имя), `ItemsPresenter Margin="16"` даёт авто-отступ по уровням. Отсутствующие уровни (`NoGroupSentinel`) скрываются `DataTrigger`-ом. Создать подгруппу: выделить наборы → «Изменить группу...» → ввести путь (`"A/B/C"`, ограничено `MaxGroupDepth`); пустых веток нет.
- Привязки XAML: `Sheets`, `SelectedSheet`, `RuleSets`, `SelectedRuleSet`, `CurrentRules`, `ExcelFileName` (подпись имени .xlsx), `RulesFileName` (подпись имени файла правил), `StatusText`, `WindowTitle`, `IsLoading`, `HasUnsavedChanges` (кнопка «Сохранить правила...»).
- Layout: высоты строк `ContentGrid` (наборы правил, правила набора) сохраняются через `LayoutStore` (`layout.json`), восстанавливаются при старте.
- Закрытие: `OnClosing` проверяет `HasUnsavedChanges` → диалог «Сохранить?» (Да/Нет/Отмена).
- Все правки наборов правил (add/edit/delete/duplicate/toggle) вызывают `MarkDirty()` вместо автосохранения.
