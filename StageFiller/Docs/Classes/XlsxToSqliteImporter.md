# XlsxToSqliteImporter

Статический сервис. Стриминговый импорт .xlsx → SQLite (одна таблица `data`).

- Файл: `StageFiller/Services/XlsxToSqliteImporter.cs`
- Пакеты: `Microsoft.Data.Sqlite`, `System.IO.Compression` (стандарт).

## Поток

1. Читает .xlsx как ZIP-архив.
2. Загружает `sharedStrings.xml` (кэш строковых значений).
3. Определяет путь к листу через `workbook.xml` → `workbook.xml.rels`.
4. Строит `colMap`: столбцы заголовка → индексы целевых полей.
5. Стриминг через `XmlReader` по строкам, INSERT параметризованными командами.
6. Транзакция коммитится каждые 10 000 строк (для баланса скорость/память).
7. Возвращает путь к temp-файлу `.db` в `%TEMP%`.

## Схема SQLite

```sql
CREATE TABLE data (
    plane TEXT, floor INTEGER, rack INTEGER,
    placement TEXT, set_name TEXT,
    article TEXT, name TEXT, total REAL,
    code TEXT
);
```

PRAGMA: `journal_mode = WAL`, `synchronous = NORMAL`.

## Столбцы

| Заголовок xlsx | SQLite колонка | Тип |
|----------------|---------------|-----|
| Плоскость | plane | TEXT |
| Этаж | floor | INTEGER |
| Стойка | rack | INTEGER |
| Размещение | placement | TEXT |
| Набор | set_name | TEXT |
| Артикул | article | TEXT |
| Наименование | name | TEXT |
| Всего | total | REAL |
| Код заказа | code | TEXT |

## Методы

| Метод | Описание |
|-------|----------|
| `Import(string xlsxPath, string sheetName, IProgress<int>, CancellationToken)` | Импорт листа, путь к .db |
| `CleanupDb(string dbPath)` | Удаление .db + WAL/SHM файлов |
| `NeedsDataView(string dbPath)` | Есть ли объект `data` в внешней БД |
| `EnsureDataView(string dbPath, defs, sourceTable, bool recreate)` | CREATE VIEW `data` над исходной таблицей; `recreate=true` — заменить существующий `data` (чужой view / старую конвертацию), исходная таблица не трогается. Текстовые колонки (TEXT из defs или объявленные TEXT в источнике) тримятся через `TRIM()` прямо в view — ведущие/хвостовые пробелы внешней .sqlite не рождают дубликаты ключей и не теряют строки в фильтрах; числовые колонки не трогаются |
| `HasRequiredColumns(string dbPath, defs)` | Есть ли в `data` все обязательные колонки (`SqlName` из defs, `Required`) |
| `DataColumns(string dbPath)` | Реальные колонки представления/таблицы `data` |

## Память

~const: XmlReader стримит одну строку за раз, sharedStrings — единственный кэш в памяти.
