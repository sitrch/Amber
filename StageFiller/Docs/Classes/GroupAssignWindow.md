# GroupAssignWindow

Маленькое модальное окно для выбора или создания группы набора правил.

- Файл: `StageFiller/GroupAssignWindow.xaml(.cs)`
- База: `System.Windows.Window`
- DI: нет.

## Конструктор

`(string currentGroup, List<string> existingGroups)`

- `currentGroup` — текущая группа выбранного набора (подставляется в поле).
- `existingGroups` — список существующих групп для выпадающего списка.

## Структура

- `GroupCombo` — редактируемый `ComboBox` (`IsEditable="True"`). Можно выбрать существующую группу или ввести новую.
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
