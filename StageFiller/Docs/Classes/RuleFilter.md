# RuleFilter

Фильтр отбора строк. Формирует SQL-WHERE в SQLite по правилам (RuleSet'ы).

- Файл: `Shared/Services/RuleFilter.cs`
- Драйвер: `Microsoft.Data.Sqlite`.

## Состав WHERE

WHERE строится из включённых RuleSet'ов (IsEnabled=true). Правила внутри одного набора объединяются через `OR`.
Условия внутри одного правила объединяются через `AND`:

- `Plane` — точное совпадение (пусто = любая)
- `FloorStart`/`FloorEnd` — `floor >= min AND floor <= max` (пусто = любой)
- `RackStart`/`RackEnd` — `rack >= min AND rack <= max` (пусто = любой)
- `Placements` — `placement IN (...)` (пусто = любые)
- `PlacementType` — `placement IN (...)` (пусто = без фильтра). Глобальный AND-фильтр той же колонки `placement`. Пересечение с `Placements`: если выбрано только `Стойка` → исключаются строки, где `placement = Ригель`.
- `SetPlacementTypes` (из пресета) — пер-сетовый маппинг «набор → его типы». Если он задан, колонка `set_name` фильтруется **по-наборно**: `(set_name = A AND placement IN (типы A)) OR (set_name = B AND placement IN (типы B))`, и это пересекается (`AND`) с глобальным фильтром `Placements`/`PlacementType`. Итог для каждого набора = **пересечение** глобального фильтра с типами этого набора. Пусто = прежнее поведение (`set_name IN (Sets)`).
- `Sets` — `set_name IN (...)` (пусто = все)

Дополнительно — фильтр по колонке «группа» (pass-through колонка во внешнем .sqlite):
- `groupFilters` с одним значением → `"группа" = @grp`;
- с несколькими → `"группа" IN (...)` (поддерживается комбинация «грузы (стойки+рифы)»);
- `null`/пусто → фильтр не применяется.

Агрегация: `GROUP BY code, article, name` → `SUM(total)`, `ORDER BY article`.

Сумма для группы `materialSumGroup` (задаётся «стойка»): в итоговой колонке сумма
для стоек уже умножена на целое (ROUND(…)), поэтому считается точно
`длина(м)/1000*количество` и округляется до десятых:
`ROUND(SUM(CASE WHEN "группа" = @matGroup THEN COALESCE("длина",0)/1000.0*COALESCE("количество",0) ELSE total END), 1)`.
Применяется только когда заданы и `groupColumn`, и `materialSumGroup`; иначе — `SUM(total)` для всего.

Итоговые столбцы: `<код>`, `<артикул>`, `<наименование>`, `<сумма>`.

## Методы

| Метод | Описание |
|-------|----------|
| `Execute(string dbPath, List<RuleSet>, string shipmentFilter = null, string groupColumn = null, List<string> groupFilters = null, string materialSumGroup = null)` | Возвращает `DataTable` (код, артикул, наименование, сумма) |
| `Distinct(string dbPath, string sqlColumn, string tableName = "data")` | Уникальные значения колонки (для dropdown). `tableName` — таблица (в LinearCut — `data_cut`) |
| `RowCount(string dbPath, string tableName = "data")` | Общее количество строк |
| `BuildWhere(List<RuleSet>, string extraColumn = null, string extraValue = null)` | Составной WHERE + параметры |

## Пустые правила

Если ни один RuleSet не включён или ни одно правило не задаёт условий — возвращается весь DataTable без фильтра.
