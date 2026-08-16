# ARCHITECTURE — StageFiller

WPF (.NET 8, Windows), один проект, без MVVM-фреймворка и DI.
VM — hand-rolled `INotifyPropertyChanged`. Пакеты: ClosedXML (экспорт), Microsoft.Data.Sqlite (фильтрация).

## Модули

```
StageFiller/
├── App.xaml(.cs)                запуск, ресурсы
├── MainWindow.xaml(.cs)        главное окно: файл, правила, кнопка «Результат...»
├── ResultWindow.xaml(.cs)      немодальное окно: DataGrid результатов, save/refresh
├── RuleSetEditWindow.xaml(.cs) редактор набора правил (6 колонок; «Наборы» — ComboBox пресетов)
├── GroupAssignWindow.xaml(.cs)  окно выбора/создания группы набора правил
├── MainViewModel.cs            состояние: файл, SQLite-база, правила, stale-флаг
├── Models/
│   └── RuleSet.cs              Rule + RuleSet (INotifyPropertyChanged)
└── Services/
    ├── XlsxToSqliteImporter.cs стриминг xlsx → SQLite (XmlReader, const memory)
    ├── RuleFilter.cs           SQL WHERE из правил + GROUP BY article, name → SUM(total)
    ├── ResultExport.cs         DataTable → .xlsx (ClosedXML)
    ├── XlsxFastReader.cs       быстрый парсер имён листов (ZIP+XML)
    ├── ExcelService.cs         утилита IsFileLocked; ReadSheet — мёртвый код
    ├── RuleSetStore.cs         JSON-хранилище наборов правил
    ├── SetConfigStore.cs       JSON-хранилище пресетов (presets.json, см. ниже)
    └── LayoutStore.cs          JSON-хранилище позиций/размеров окон
```

## Поток данных

1. **OpenFile** → `XlsxFastReader.GetSheetNames()` → список листов.
2. **SelectedSheet** → `XlsxToSqliteImporter.Import()` → SQLite в `%TEMP%` (таблица `data`).
3. **Кнопка «Результат...»** → `ResultWindow.Refresh()` → `RuleFilter.Execute()` → `DataTable`.
4. **Сохранить** → `ResultExport.Export()` → `.xlsx` (до 5 колонок: Отгрузка, Код заказа, Артикул, Наименование, Всего).

## SQLite-схема

```sql
            CREATE TABLE data (
                plane TEXT, floor INTEGER, rack INTEGER,
                placement TEXT, set_name TEXT,
                article TEXT, name TEXT, total REAL,
                code TEXT, shipment TEXT
            );
```

Для внешнего `.sqlite` `data` — это VIEW над исходной таблицей «Спецификации».
Если объект `data` создан другим инструментом и не содержит обязательные колонки
(напр. `total` вместо «Всего»), при открытии view пересоздаётся
(`EnsureDataView(..., recreate: true)`); исходная таблица не изменяется.

## Фильтрация (RuleFilter)

Правила собираются из **всех активных наборов** (`IsEnabled=true`) и применяются
через `OR` — артикулы из нескольких наборов объединяются, суммы складываются.
По умолчанию активен только один набор: кнопка «Несколько» выключена, поэтому UI
при включении набора выключает остальные. Кнопка «Несколько» (красная при включении)
разрешает выбрать несколько наборов; при переходе к результатам при нескольких
активных наборах показывается предупреждение, после чего режим сбрасывается.
Если активного набора нет (файл настроек не загружен / всё выключено) — фильтрация
отсутствует, показываются все данные.
Внутри набора правила — `OR`, внутри правила: `AND` по заполненным полям.
Пустое поле = match all.

- `Plane` → `plane = @p`
- `FloorStart`/`FloorEnd` → `floor >= @min AND floor <= @max`
- `RackStart`/`RackEnd` → `rack >= @min AND rack <= @max`
- `Placements` → `placement IN (...)`
- `PlacementType` → `placement IN ('Стойка'/'Ригель')` — AND с `Placements`
- `SetPlacementTypes` (из пресета) → `set_name` фильтруется по-наборно:
  `(set_name = A AND placement IN (типы A)) OR (set_name = B AND ...)` AND глобальный фильтр.
  Итог для каждого набора = пересечение глобального фильтра размещения с типами набора.
- `Sets` → `set_name IN (...)` (используется, когда пер-сетовых типов нет)

Результат: `GROUP BY article, name` → `SUM(total)`, `ORDER BY article`.

## Пресеты наборов (presets.json)

Колонка «Наборы» в `RuleSetEditWindow` — выпадающий список пресетов
(`SetConfigStore` → `presets.json`), а не попап уникальных значений «Набор».
Пресет = имя + описание + таблица чекбоксов «Набор × (Стойка/Ригель)».
Применяется свёрткой: `rule.Sets` = активные наборы, `rule.PlacementType` =
объединение «Стойка»/«Ригель», `rule.SetPlacementTypes` = пер-сетовый маппинг
«набор → его типы» (пересекается с глобальным фильтром размещения в `RuleFilter`).
Управление — `PresetsWindow`
(Добавить/Дублировать/Удалить + ПКМ, автосохранение). Модель — `SetConfig`
(`Shared/Models/SetConfig.cs`). Кнопка **«Пресеты наборов...»** на главном окне
(левая панель, секция «Правила») открывает менеджер напрямую; список «Набор»
для новых пресетов берётся из справочника открытого файла.

## Фильтр по отгрузке (ResultWindow)

`RuleFilter.Execute` принимает опциональный `shipmentFilter`. Если задан —
добавляется `AND shipment = @sf` к WHERE, в SELECT/GROUP BY добавляется
`shipment AS "Отгрузка"`. ComboBox в ResultWindow фильтрует данные и
показывает/скрывает колонку «Отгрузка». Пустой фильтр = все записи, колонка
скрыта и не сохраняется.

## Stale-механика

`MainViewModel.IsResultStale` устанавливается при:
- смене листа (`ImportSheet`)
- загрузке/сохранении правил (`OpenRulesFile`/`SaveRules`)
- переключении чекбокса `IsEnabled` на RuleSet

`ResultWindow` через DataTrigger показывает серый оверлей и блокирует кнопку «Сохранить».
Кнопка «Обновить» пересчитывает результат и сбрасывает stale.

## Тесты и enforcement

- `StageFiller.Tests/` — xUnit, net8.0-windows.
- `DocumentationTests.cs` — §1/2/5: `Docs/Classes/<Name>.md` ↔ парный `.cs`.
- `ArchitectureRules.cs` — §7: запрет `Debugger.Launch`/`Break` в `StageFiller/`.
- `UiReadabilityTests.cs` — §10 WCAG AA контраст.
- `UiLayoutTests.cs` — §1/§9: XAML-хендлеры ↔ code-behind.
- `UiLoadingTests.cs` — §1: наличие `LoadingOverlay` + `IsLoading`.

## Группы наборов правил

`Group` — `/`-путь (`"A/B/C"`, до `RuleSet.MaxGroupDepth` = 3 уровней).
`RuleSets` отображается через `CollectionView` с **тремя** `PropertyGroupDescription`
по `Group0`/`Group1`/`Group2`; недостающие уровни дают `RuleSet.NoGroupSentinel`
и скрываются `DataTrigger`-ом в едином `GroupStyle` (переменная глубина вложенности
в плоском `DataGrid`). Сортировка — иерархическая (`RuleSetGrouping.CreateComparer`
по `_groupOrder` для каждого префикса пути + `OrderInGroup`). Состояние свёрнутости
и порядок сохраняются в `layout.json` (`CollapsedGroups`, `GroupOrder`) полными путями.

> Механика таблицы наборов (drag&drop строк/ветвей, автопрокрутка у краёв,
> подавление прокрутки при клике, горизонтальный align-left, выделение ветвей,
> hover-expand) и доменная логика порядка групп (`AssignGroup`/`MoveGroups`/
> `MoveItems`/`ReparentGroup`/`CanReparent`, path-хелперы) вынесены в общий
> код проекта `Shared`: `Amber.Shared.UI.RuleSetsGridBehavior` и
> `Amber.Shared.Services.RuleSetGrouping` — переиспользуются вместе с LinearCut.
> `MainViewModel` делегирует туда и держит `public static`-forwarders
> (`PathAtLevel`/`ParentOf`/`DepthOf`/`CanReparent`) для тестов; `MainWindow`
> держит `RuleSetsGridBehavior` и форвардит XAML-хендлеры грида/заголовков.

Создать подгруппу: выделить наборы → «Изменить группу...» → ввести путь
(`"A/B/C"`, `NormalizeGroup` ограничивает до `MaxGroupDepth`); пустых веток нет
(группы выводятся только из данных). Перетаскивание мышью: заголовок ветви на
другой заголовок → `ReparentGroup` (блокировка циклов и переполнения глубины по
`CanReparent`); строка-набор на заголовок → смена группы. Кнопки ▲▼ перемещают
ветвь среди соседей того же родителя или строку внутри группы.

## Известные ограничения

- `ExcelService.ReadSheet` — мёртвый код (оставлен для совместимости).
- Рантайм-поведение UI (спиннеры, toast, undo/redo) — не реализовано.
