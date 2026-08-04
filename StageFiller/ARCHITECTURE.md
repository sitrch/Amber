# ARCHITECTURE — StageFiller

WPF (.NET 8, Windows), один проект, без MVVM-фреймворка и DI.
VM — hand-rolled `INotifyPropertyChanged`. Пакеты: ClosedXML (экспорт), Microsoft.Data.Sqlite (фильтрация).

## Модули

```
StageFiller/
├── App.xaml(.cs)                запуск, ресурсы
├── MainWindow.xaml(.cs)        главное окно: файл, правила, кнопка «Результат...»
├── ResultWindow.xaml(.cs)      немодальное окно: DataGrid результатов, save/refresh
├── RuleSetEditWindow.xaml(.cs) редактор набора правил (6 колонок + Popups)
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
- `Sets` → `set_name IN (...)`

Результат: `GROUP BY article, name` → `SUM(total)`, `ORDER BY article`.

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

`RuleSets` отображается через `CollectionView` с группировкой по свойству `Group`
и сортировкой по `Group` + `OrderInGroup`. Серые полосы-заголовки (GroupStyle с
Expander) позволяют сворачивать группы; состояние сохраняется в `layout.json`
(ключ `CollapsedGroups`). ПКМ → «Изменить группу...» открывает `GroupAssignWindow`.
Кнопки ▲▼ перемещают набор внутри группы (меняя `OrderInGroup`).

## Известные ограничения

- `ExcelService.ReadSheet` — мёртвый код (оставлен для совместимости).
- Рантайм-поведение UI (спиннеры, toast, undo/redo) — не реализовано.
