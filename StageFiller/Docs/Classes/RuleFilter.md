# RuleFilter

Статический сервис. Параметризованный SQL-запрос к SQLite по правилам фильтрации.

- Файл: `Shared/Services/RuleFilter.cs`
- Пакет: `Microsoft.Data.Sqlite`.

## Логика

Собирает WHERE из активных RuleSet'ов (IsEnabled=true). Все правила объединяются через `OR`.
Внутри каждого правила условия объединяются через `AND`:

- `Plane` — точное совпадение (пусто = любая)
- `FloorStart`/`FloorEnd` — `floor >= min AND floor <= max` (пусто = любой)
- `RackStart`/`RackEnd` — `rack >= min AND rack <= max` (пусто = любой)
- `Placements` — `IN (...)` (пусто = любые)
- `Sets` — `IN (...)` (пусто = любые)

Дополнительно — фильтр по «Группе» (pass-through колонка внешнего .sqlite):
- `groupFilters` с одним значением → `"Группа" = @grp`;
- с несколькими → `"Группа" IN (...)` (виртуальный пункт «Отгрузка (Комплектующие+Материалы)»);
- `null`/пусто → фильтр отсутствует.

Результат: `GROUP BY code, article, name` → `SUM(total)`, `ORDER BY article`.

Сумма для группы `materialSumGroup` (передаётся «Материалы»): в исходнике «Всего» у
материалов уже округлён до целого (ROUND(м×кол-во)), поэтому считаем точно
`Длина(мм)/1000*Количество` и округляем итог до десятых:
`ROUND(SUM(CASE WHEN "Группа" = @matGroup THEN COALESCE("Длина",0)/1000.0*COALESCE("Количество",0) ELSE total END), 1)`.
Применяется только когда задан и `groupColumn`, и `materialSumGroup`; иначе — `SUM(total)` как раньше.

Выходные колонки: «Код заказа», «Артикул», «Наименование», «Всего».

## Методы

| Метод | Описание |
|-------|----------|
| `Execute(string dbPath, List<RuleSet>, string shipmentFilter = null, string groupColumn = null, List<string> groupFilters = null, string materialSumGroup = null)` | Возвращает `DataTable` (Код заказа, Артикул, Наименование, Всего) |
| `Distinct(string dbPath, string sqlColumn)` | Уникальные значения столбца (для dropdown) |
| `RowCount(string dbPath)` | Общее количество строк |

## Пустые правила

Если ни один RuleSet не включён или ни одно правило не содержит условий — возвращается пустая DataTable с правильными колонками.
