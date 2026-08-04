# ResultExport

Статический сервис. Экспорт DataTable → .xlsx через ClosedXML.

- Файл: `StageFiller/Services/ResultExport.cs`
- Пакет: `ClosedXML`.

## Метод

`Export(DataTable result, string filePath, bool includeCode)` — создаёт workbook, добавляет лист «Результат», вставляет данные из DataTable, автоподбор ширины колонок.

- `includeCode=false` → колонка «Код заказа» отбрасывается (экспорт Артикул, Наименование, Всего).
- `includeCode=true` → все 4 колонки (Код заказа, Артикул, Наименование, Всего).

## Стиль шапки

Первая строка (заголовки): серый фон (`XLColor.LightGray`), выравнивание по центру, жирный шрифт. Автоширина колонок (`AdjustToContents`).

## Ограничения

Результат всегда маленький (агрегированные данные). ClosedXML sufficiency.
