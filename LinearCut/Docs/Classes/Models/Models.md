# Models

**Namespace:** `LinearCut.Models`
**Path:** `Models/Models.cs`

## Описание
В файле `Models.cs` собраны основные структуры данных и модели (POCO), используемые в приложении для представления настроек, деталей, хлыстов и состояния UI. Многие классы реализуют интерфейс `INotifyPropertyChanged` для обеспечения двусторонней привязки данных (Data Binding) в WPF.

## Основные классы

### CutSettings
Глобальные настройки раскроя.
- **Свойства:** `TrimStart` (торцевание в начале), `TrimEnd` (торцевание в конце), `CutWidth` (толщина реза), `ItemStocks` (словарь доступных длин хлыстов по артикулам).

### PresetModel
Модель пресета настроек.
- **Свойства:** `Name`, `TrimStart`, `TrimEnd`, `CutWidth`, `Algorithm` (`CutAlgorithm`, по умолчанию `FFD`).
- **Свойство `AlgorithmName`** — read-only, короткое отображаемое имя алгоритма (через `CutAlgorithmExtensions.DisplayName()`), используется в таблице пресетов.
- **Метод `Clone()`** — поверхностная копия; используется `MainWindow` для подмены алгоритма на FFD без мутации оригинала.

### CutAlgorithm (enum)
Алгоритм раскроя. Сохраняется в `settings.xml` как int.
- `FFD = 0` — First Fit Decreasing (жадный, историческое поведение).
- `PatternEnumeration = 1` — перебор паттернов с откатом на FFD при взрыве (>5000 паттернов).
- `PatternEnumerationStrict = 2` — перебор паттернов без отката.

### CutAlgorithmExtensions
Короткие отображаемые имена алгоритмов (UI): `FFD` → "FFD", `PatternEnumeration` → "EnumQuick", `PatternEnumerationStrict` → "EnumStrict". Метод `DisplayName(this CutAlgorithm)` — единый источник имён для окна пресетов и таблицы.

### CutBar
Модель результата распила одного хлыста (базовая).
- **Свойства:** `StockLength` (длина исходного хлыста), `Parts` (строковое представление расположенных деталей), `Remainder` (остаток).

### CutBarDetailed
Детализированная модель распила хлыста. Используется на финальной стадии отображения результатов.
- **Свойства:** `StockLength`, `Remainder`, `Parts` (список объектов `PartItem`).

### PartItem
Модель конкретной детали на хлысте.
- **Свойства:** `Article`, `Length`, `Count`, `OriginalRowIndex` (индекс оригинальной строки данных для отслеживания).

### StockLengthModel
Модель доступной длины хлыста в настройках данных.
- **Свойства:** `Length`, `IsEnabled` (флаг активности для алгоритма).

### ManualCutRow
Сложная модель строки ручного ввода деталей для определенного хлыста.
- **Назначение:** Представляет одну строку в UI ручного раскроя. Содержит логику валидации (`HasLengthError`, `HasCountError` и др.) и динамический расчет доступного места (`AvailableSpaceForSize1` и т.д.).
- **Особенности:** Реализует `INotifyPropertyChanged`. Хранит списки `PartSizeAvailability` для выпадающих списков.

### ArticleSettings
Индивидуальные настройки для конкретного артикула, которые переопределяют глобальные.
- **Свойства:** `ArticleName`, `ArticleDescription`, `BarLength` (длина хлыста по умолчанию для этого артикула), `Preset`, `ManualCuts` (коллекция строк ручного раскроя).
- **Методы:** `HasCustomSettings` - проверяет, отличается ли настройка артикула от глобальных по умолчанию.

### ArticleGroupingRow
Строка группировки деталей по артикулу для UI (вкладка "Настройка артикулов").
- **Свойства:** `ArticleName`, `ArticleDescription`, `TotalCount`, `TotalLength`, `SelectedBarLength`, `SelectedPreset`, `SelectedVisibleHeight`, `IsDefaultValue`, `IsManuallyChanged`, `IsBarLengthDefaultValue`, `IsBarLengthManuallyChanged`, `IsPresetDefaultValue`, `DisplayDefaultBarLength`, `DisplayDefaultPresetName`.
- **Особенности:** Реализует `INotifyPropertyChanged`. Позволяет пользователю задавать индивидуальные настройки прямо из таблицы. Флаги `IsDefaultValue`/`IsManuallyChanged` отслеживают состояние высоты профиля, флаги `IsBarLengthDefaultValue`/`IsBarLengthManuallyChanged` — состояние длины хлыста, флаг `IsPresetDefaultValue` — состояние пресета.

### PartSizeAvailability
Модель для отображения доступности размера детали (подходит ли он по длине в оставшееся место хлыста) в выпадающих списках ручного ввода.

## Зависимости
- `System.ComponentModel` (`INotifyPropertyChanged`)
- Нет внешних зависимостей. Чистые структуры данных.

