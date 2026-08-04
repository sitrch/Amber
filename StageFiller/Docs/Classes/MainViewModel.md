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
| `CollapsedGroups` | `HashSet<string>` | Имена свёрнутых групп (persist в `layout.json`) |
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

CollectionView по умолчанию для `RuleSets` настроен в конструкторе: `GroupDescriptions` по свойству `Group`, `CustomSort` — `RuleSetComparer` (порядок групп по `_groupOrder` + `OrderInGroup`). Порядок групп — пользовательский (не алфавитный), персистится в `layout.json` (ключ `GroupOrder`).

| Метод | Описание |
|-------|----------|
| `GetGroups() : List<string>` | Существующие имена групп (без пустых) |
| `AddRuleSet(RuleSet)` | Добавляет набор, назначая `OrderInGroup` в конец группы |
| `AssignGroup(List<RuleSet>, string)` | Назначает группу выбранным наборам (в конец новой группы), обновляет view |
| `MoveItems(List<RuleSet>, int direction)` | Меняет выделенные наборы местами с соседом в группе (-1 вверх, +1 вниз); работает с мультивыделением как с блоком |
| `MoveGroups(List<string>, int direction)` | Перемещает выделенные группы целиком (-1 вверх, +1 вниз); порядок сохраняется в `layout.json` (ключ `GroupOrder`) |
| `SaveCollapsedGroups()` | Сохраняет `CollapsedGroups` в `layout.json` |
| `LoadCollapsedGroups()` | Загружает `CollapsedGroups` из `layout.json` при старте |

## DI

Нет. ExcelService, XlsxFastReader, XlsxToSqliteImporter, RuleFilter, RuleSetStore — статические вызовы.
