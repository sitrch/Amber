# SetConfigStore

JSON-хранилище пресетов наборов (`List<SetConfig>` в файле `presets.json`).

- Файл: `Shared/Services/SetConfigStore.cs`

## Публичные члены

| Член | Описание |
|------|----------|
| `DefaultPath` | `Path.Combine(AppContext.BaseDirectory, "presets.json")` |
| `Load(path)` | Загружает `List<SetConfig>`; нет файла / ошибка чтения → пустой список |
| `Save(path, configs)` | Пишет `presets.json` (indented, Unicode без эскейпов) |
| `Validate(path)` | Проверяет, что корень JSON — массив; возвращает список ошибок |

Файл у каждого приложения свой (`AppContext.BaseDirectory`): StageFiller и
LinearCut хранят пресеты независимо.
