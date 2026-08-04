# RuleSetEditWindow

Окно редактирования набора правил. Открывается из MainWindow при добавлении/изменении набора.

- Файл: `StageFiller/RuleSetEditWindow.xaml(.cs)`

## Конструктор

```
(RuleSet, IList<string> planes, IList<string> floors, IList<string> racks,
 IList<string> placements, IList<string> sets)
```

Значения для dropdown берутся из `MainViewModel.GetDropdownSources()`.

## Колонки DataGrid

| Колонка | Элемент | Примечание |
|---------|---------|------------|
| Плоскость | ComboBox | `PlaneValues` |
| Этаж от | ComboBox | `FloorValues` |
| Этаж до | ComboBox | `FloorValues` |
| Стойка от | ComboBox | `RackValues` |
| Стойка до | ComboBox | `RackValues` |
| Размещения | Кнопка → Popup | Чекбоксы из `PlacementValues` |
| Наборы | Кнопка → Popup | Чекбоксы из `SetValues` |

## Методы

| Метод | Описание |
|-------|----------|
| `OnAddRuleClick` | Добавляет пустое `Rule` |
| `OnDeleteRuleClick` | Удаляет выбранное правило |
| `OnPlacementButtonClick` | Открывает Popup размещений |
| `OnPlacementOkClick` | Применяет выбранные размещения (`/`-joined) |
| `OnSetsButtonClick` | Открывает Popup наборов |
| `OnSetsOkClick` | Применяет выбранные наборы (`/`-joined) |
| `OnSaveClick` | `DialogResult = true`, закрытие |
| `OnClosing` | Проверка изменений (снапшот через `Snapshot()`) → диалог «Сохранить?» (Да/Нет/Отмена) |
| `GetResult()` | Возвращает новый `RuleSet` с отредактированными правилами |
