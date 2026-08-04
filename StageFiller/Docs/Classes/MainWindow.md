# MainWindow

Главное окно WPF. Содержит панель файла, таблицу наборов правил, таблицу правил выбранного набора и таблицу когорт с галочками выбора.

- Файл: `StageFiller/MainWindow.xaml.cs`
- База: `System.Windows.Window`
- DI: нет. `MainViewModel` создаётся в конструкторе, назначается `DataContext`.
- Обработчики:
  - `OnOpenFileClick` — `OpenFileDialog` → `MainViewModel.OpenFile`
  - `OnOpenRulesClick` — `OpenFileDialog` → `MainViewModel.OpenRulesFile`
  - `OnSaveRulesClick` — сохранение правил (делегирует в `SaveRules()`)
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
  - `OnMoveUpClick` / `OnMoveDownClick` — кнопки ▲▼: если выделена группа — перемещают группу, если строка — перемещают строку в группе
  - `OnGroupHeaderClick` — клик по заголовку группы выделяет её (со снятием выделения строк); Ctrl+клик — мультивыбор групп
  - `OnGroupHeaderBorderLoaded` — регистрирует Border заголовка для подсветки
  - `OnRuleSetsSelectionChanged` — снимает выделение групп при выделении строк
  - `UpdateGroupVisuals` — подсветка выбранных групп (голубой фон)
  - `OnGroupHeaderLoaded` / `OnGroupExpanded` / `OnGroupCollapsed` — управление сворачиванием групп
  - `OnRuleSetEnabledChanged` — чекбокс `IsEnabled` → `MarkDirty` + `MarkResultStale`
  - `OnShowResultClick` — открывает `ResultWindow`
- Таблица наборов правил: `SelectionMode="Extended"` (мультивыделение через Ctrl/Shift), `CanUserSortColumns="False"` (порядок задаётся группами), `ContextMenu` (Создать/Изменить/Дублировать/Удалить/Изменить группу...), горячая клавиша `Delete`, `GroupStyle` с серыми полосами-заголовками (Expander для сворачивания, отступ 16px для элементов группы), колонка кнопок вверх/вниз.
- Привязки XAML: `Sheets`, `SelectedSheet`, `RuleSets`, `SelectedRuleSet`, `CurrentRules`, `ExcelFileName` (подпись имени .xlsx), `RulesFileName` (подпись имени файла правил), `StatusText`, `WindowTitle`, `IsLoading`, `HasUnsavedChanges` (кнопка «Сохранить правила...»).
- Layout: высоты строк `ContentGrid` (наборы правил, правила набора) сохраняются через `LayoutStore` (`layout.json`), восстанавливаются при старте.
- Закрытие: `OnClosing` проверяет `HasUnsavedChanges` → диалог «Сохранить?» (Да/Нет/Отмена).
- Все правки наборов правил (add/edit/delete/duplicate/toggle) вызывают `MarkDirty()` вместо автосохранения.
