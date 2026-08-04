# LayoutStore

JSON-хранилище пар строк-ключей для сохранения настроек интерфейса между сессиями.

- Источник: `StageFiller/Services/LayoutStore.cs`
- Тип: `static class`
- DI: нет.

## Методы

| Метод | Назначение |
|-------|------------|
| `GetDouble(key, default=0) : double` | Чтение числового значения из кэша (`TryParse` строки). |
| `SetDouble(key, value)` | Запись числа в кэш (как строка). |
| `GetString(key, default="") : string` | Чтение строкового значения из кэша. |
| `SetString(key, value)` | Запись строки в кэш. |
| `Save()` | Сериализация всего кэша в `layout.json` (Unicode-safe, как `RuleSetStore`). |
| `LoadFromDisk() : Dictionary<string,string>` (private) | Разовый стартовый загрузчик; вызывается один раз в static-инициализаторе `_cache`. Не затирает кэш при каждом обращении. |

## Жизненный цикл кэша

`_cache` — `static readonly`, инициализируется из `layout.json` **один раз** при первом
обращении к классу. Дальше `Get/Set` читают/мутируют кэш в памяти; `Save()` сбрасывает
весь кэш целиком. Перечитывания диска в рантайме нет — это исключает гонку, когда
`Load()` затирал накопленные за сессию изменения.

## Ключи

| Ключ | Тип | Кто пишет | Назначение |
|------|-----|-----------|------------|
| `XlsxDir` | string | `MainWindow.OnOpenFileClick` | Последняя папка диалога выбора .xlsx. |
| `RulesDir` | string | `MainWindow.OnOpenRulesClick` | Последняя папка диалога выбора правил .json. |
| `ExportDir` | string | `ResultWindow.OnSaveClick` | Последняя папка диалога сохранения результата. |
| `RuleSets` | double | `MainWindow.OnClosing` | Высота строки сетки наборов правил. |
| `ResultLeft/Top/Width/Height` | double | `ResultWindow.OnClosing` | Геометрия окна результата. |
| `CollapsedGroups` | string | `MainViewModel` | Имена свёрнутых групп (`\n`-separated). |
| `GroupOrder` | string | `MainViewModel` | Пользовательский порядок групп (`\n`-separated). |

## Использование

`MainWindow.RestoreLayout` / `ResultWindow.RestoreLayout` — в конструкторе после
`InitializeComponent` читают сохранённые значения через `Get*`.

`MainWindow.OnClosing` / `ResultWindow.OnClosing` — перед закрытием пишут текущие
значения через `Set*`, затем вызывают `Save()`.

## Заметки

`layout.json` — рядом с исполняемым (`AppContext.BaseDirectory`).
