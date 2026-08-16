# GroupAssignWindow

Маленькое модальное окно для выбора или создания группы набора правил.

- Файл: `StageFiller/GroupAssignWindow.xaml(.cs)`
- База: `System.Windows.Window`
- DI: нет.

## Конструктор

`(string currentGroup, List<string> existingGroups)`

- `currentGroup` — текущая группа (полный `/`-путь) выбранного набора (подставляется в поле).
- `existingGroups` — список существующих путей групп (`MainViewModel.GetGroups()`) для выпадающего списка.

## Структура

- `GroupCombo` — редактируемый `ComboBox` (`IsEditable="True"`). Можно выбрать существующий путь или ввести новый (`"A/B/C"`). Глубина ограничивается `RuleSet.NormalizeGroup` (`MaxGroupDepth` = 3) в `MainViewModel.AssignGroup`.
- Кнопки OK / Отмена.

## Методы

| Метод | Описание |
|-------|----------|
| `OnOkClick` | `SelectedGroup` = введённый текст (обрезанный), `DialogResult = true` |
| `OnCancelClick` | `DialogResult = false` |

## Свойства

| Свойство | Тип | Описание |
|----------|-----|----------|
| `SelectedGroup` | `string` | Выбранное/введённое имя группы (доступно после `ShowDialog() == true`) |
