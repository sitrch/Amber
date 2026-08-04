# RuleSetStore

Статический класс для загрузки/сохранения наборов правил в JSON.

## Методы

| Метод | Назначение |
|-------|-----------|
| `Load() : List<RuleSet>` | Читает `rulesets.json` из каталога приложения. При отсутствии или ошибке возвращает пустой список. |
| `Save(List<RuleSet>)` | Сериализует наборы в `rulesets.json` с отступами и без экранирования кириллицы. |

## Файл

`rulesets.json` рядом с исполняемым файлом (`AppContext.BaseDirectory`).
Допустимые свойства RuleSet: `Name`, `Description`, `Group`, `OrderInGroup`, `IsEnabled`, `Rules`.
