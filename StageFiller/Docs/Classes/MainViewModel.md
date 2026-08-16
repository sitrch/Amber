# MainViewModel

Состояние приложения. Hand-rolled INPC (без DI/фреймворка).

- Файл: `StageFiller/MainViewModel.cs`

## Ключевые свойства

| Свойство | Тип | Описание |
|----------|-----|----------|
| `Sheets` | `ObservableCollection<string>` | Листы текущего файла |
| `RuleSets` | `ObservableCollection<RuleSet>` | Загруженные наборы правил |
| `CurrentRules` | `ObservableCollection<Rule>` | Правила выбранного RuleSet |
| `SelectedSheet` | `string` | set → `ImportSheet()` |
| `SelectedRuleSet` | `RuleSet` | set → заполняет `CurrentRules` |
| `CollapsedGroups` | `HashSet<string>` | Пути свёрнутых групп (persist в `layout.json`) |
| `IsLoading` | `bool` | Флаг загрузки (привязка к спиннеру) |
| `StatusText` | `string` | Текст в статус-баре |
| `IsResultStale` | `bool` | Результат устарел → ResultWindow сереет |
| `HasUnsavedChanges` | `bool` | Есть несохранённые изменения правил |
| `HasRulesFilePath` | `bool` | Загружен ли файл правил (для кнопки «Сохранить») |
| `RulesFilePath` | `string` | Путь к текущему файлу правил |
| `ExcelFileName` | `string` | Имя открытого .xlsx (подпись под кнопкой «Открыть .xlsx») |
| `RulesFileName` | `string` | Имя открытого файла правил (подпись под кнопкой «Открыть правила...») |
| `DbPath` | `string` | Путь к текущему .db |
| `HasData` | `bool` | Есть ли данные в базе |

## Поток данных

1. `OpenFile(path)` → проверка блокировки → `XlsxFastReader.GetSheetNames()` → `Sheets`
2. `SelectedSheet` set → `ImportSheet()`:
   - `XlsxToSqliteImporter.Import()` async → `_dbPath`
   - `RuleFilter.RowCount()` → `StatusText`
   - `MarkResultStale()`
3. Кнопка «Результат...» → `ResultWindow.Refresh()` → `ExecuteFilter()` → `RuleFilter.Execute()`

## Открытие внешнего .sqlite

`OpenSqliteDirect`: если объект `data` уже есть, но `HasRequiredColumns` = false
(например, view создан другим инструментом — LinearCut — где колонка количества
называется «Всего», а не `total`), вызывается `EnsureDataView(recreate: true)`
для пересоздания view с именованием `StageColumns`. Исходная таблица
«Спецификации» не изменяется.

Если в `data` есть pass-through колонка «Группа», дропдаун «Лист» превращается
в «Группа:». Пункты: «(Все группы)» (без фильтра), виртуальный
«Отгрузка (Комплектующие+Материалы)» (если в данных есть обе группы — фильтр
`Группа IN ('Комплектующие','Материалы')`), затем реальные группы.
По умолчанию выбирается «Отгрузка (Комплектующие+Материалы)» — в результат
попадают обе группы; иначе «Комплектующие». Значение пункта → `_groupFilters`
(`List<string>`), которое `RuleFilter.Execute` превращает в `=` или `IN`.

Для группы «Материалы» сумма считается как `Длина(мм)/1000*Количество` с
округлением итога до десятых (в исходнике «Всего» уже округлён до целого):
`ExecuteFilter()` передаёт `materialSumGroup: "Материалы"` (только когда
`_groupColumn != null`, т.е. для внешнего .sqlite с pass-through «Группа»).

## Правила

| Метод | Описание |
|-------|----------|
| `OpenRulesFile(path)` | Загрузка rulesets.json → `RuleSets`, сброс `HasUnsavedChanges` |
| `SaveRules()` | Сохранение `RuleSets` → JSON + сброс `HasUnsavedChanges` + `MarkResultStale()` |
| `SaveRulesAs(path)` | Сохранение по новому пути + обновление `RulesFileName` + сброс dirty |
| `MarkDirty()` | `HasUnsavedChanges = true` |
| `MarkResultStale()` | `IsResultStale = true` → ResultWindow блокирует Save |
| `ExecuteFilter()` | `RuleFilter.Execute(_dbPath, RuleSets, shipmentFilter, _groupColumn, _groupFilters, materialSumGroup: _groupColumn != null ? "Материалы" : null)` |
| `GetDropdownSources()` | Уникальные значения из БД для 5 столбцов (Planes/Floors/Racks/Placements/Sets) |

## Группы

`Group` хранится как `/`-путь (`"A/B/C"`, до `RuleSet.MaxGroupDepth` = 3 уровней).
CollectionView в конструкторе настраивает **три** `PropertyGroupDescription`
по `Group0`/`Group1`/`Group2`; недостающие уровни дают `NoGroupSentinel` и
скрываются `DataTrigger`-ом в `GroupStyle` (вложенность переменной глубины).
`CustomSort` — `RuleSetComparer`: поблочно по `_groupOrder` для каждого
префикса пути (`PathAtLevel`) + `OrderInGroup`. `_groupOrder` хранит **все
префиксы** путей, персистится в `layout.json` (ключ `GroupOrder`);
`CollapsedGroups` — тоже пути.

| Метод | Описание |
|-------|----------|
| `GetGroups() : List<string>` | Существующие пути групп (без пустых) |
| `AddRuleSet(RuleSet)` | Добавляет набор, назначая `OrderInGroup` в конец группы |
| `AssignGroup(List<RuleSet>, string path)` | Назначает путь (`NormalizeGroup`) выбранным наборам (в конец), обновляет view |
| `MoveItems(List<RuleSet>, int direction)` | Меняет выделенные наборы местами с соседом в их группе |
| `MoveGroups(List<string> paths, int direction)` | Перемещает выделенные ветви среди соседей по тому же родителю (`ParentOf`) |
| `ReparentGroup(sourcePath, targetParentPath)` | Перенос ветви под другого родителя (drag&drop); переписывает свой и дочерние пути |
| `CanReparent(sourcePath, targetParentPath, allGroups)` | статический: запрет самопереселения/циклов и переполнения глубины (> `MaxGroupDepth`) |
| `PathAtLevel(group, level)` / `ParentOf(path)` / `DepthOf(path)` | статические хелперы путей |
| `SaveCollapsedGroups()` / `LoadCollapsedGroups()` | persist свёрнутых путей в `layout.json` |

## DI

Нет. ExcelService, XlsxFastReader, XlsxToSqliteImporter, RuleFilter, RuleSetStore — статические вызовы.
