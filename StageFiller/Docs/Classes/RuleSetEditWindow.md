# RuleSetEditWindow

Окно редактирования набора правил. Открывается из MainWindow по кнопкам создания/изменения набора.

- Файл: `Shared/UI/RuleSetEditWindow.xaml(.cs)`

## Конструктор

```
(RuleSet, IList<string> planes, IList<string> floors, IList<string> racks,
 IList<string> placements, IList<string> sets)
```

Значения dropdowns берутся из `MainViewModel.GetDropdownSources()`.

## Таблица правил

| Колонка | Элемент | dropdown-источник |
|---------|---------|------------|
| Плоскость | ComboBox | `PlaneValues` |
| Этаж от | ComboBox | `FloorValues` |
| Этаж до | ComboBox | `FloorValues` |
| Стеллаж от | ComboBox | `RackValues` |
| Стеллаж до | ComboBox | `RackValues` |
| Размещение | кнопка → Popup | `PlacementValues` |
| Наборы | ComboBox пресетов | `presets.json` (см. `SetConfig`, `PresetsWindow`) |

Попап правит только глобальный фильтр колонки `placement` (`Placements`).
Пер-сетовые типы «Стойка»/«Ригель» задаются в пресете (`SetPlacementTypes`)
и пересекаются с глобальным фильтром в `RuleFilter` (см. `RuleFilter.md`).

Колонка **Наборы** — выпадающий список пресетов из `presets.json` (пункт
«— Без пресета —» сбрасывает наборы). Выбор пресета применяет к правилу его
`Sets` + `PlacementType` + пер-сетовый маппинг `SetPlacementTypes`
(`SetConfig.ApplyTo`). Текущее правило, совпадающее с
пресетом (`SetConfig.Matches`), подсвечивается в дропдауне. Пресеты настраиваются
кнопкой **Пресеты** → `PresetsWindow` (Добавить / Дублировать / Удалить + ПКМ).

## Методы

| Метод | Описание |
|-------|----------|
| `OnAddRuleClick` | Добавить пустое `Rule` |
| `OnDeleteRuleClick` | Удалить выбранное правило |
| `OnPlacementButtonClick` | Открыть Popup размещения (восстанавливает `Placements`) |
| `OnPlacementOkClick` | Сохранить выбранные размещения (`Placements`) |
| `ApplyPreset` | Применить пресет к правилу (`ApplyTo`); при `InvalidOperationException` (резервный символ в имени набора) — `MessageBox` вместо падения |
| `OnSetsComboDataContextChanged` | Синхронизирует дропдаун «Наборы» с текущим состоянием правила |
| `OnSetsComboSelectionChanged` | Применяет выбранный пресет к правилу (`ApplyTo`); «Без пресета» сбрасывает `Sets` |
| `OnPresetsClick` | Открыть `PresetsWindow` (менеджер пресетов); применить пресет к текущей строке |
| `OnSaveClick` | `DialogResult = true`, закрытие. При ошибке диапазонов (Этаж/Стойка «до» < «от») — `MessageBox`-предупреждение, сохранение блокируется |
| `HasRangeErrors` | Собирает ошибки `Rule.ValidateRanges()` по всем правилам; `out message` — текст для предупреждения |
| `OnClosing` | Проверка «несохранённые изменения» через `Snapshot()`; при ошибке диапазонов закрытие отменяется с предупреждением |
| `GetResult()` | Возвращает `RuleSet` с правилами. Группа, порядок и `IsEnabled` сохраняются из исходного. |
