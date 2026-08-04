# XlsxFastReader

Быстрый парсер .xlsx (ZIP+XML), без ClosedXML. Только чтение структуры/заголовков/счётчика строк.

- Файл: `StageFiller/Services/XlsxFastReader.cs`
- Статический класс. DI: нет.
- Зависимости: `System.IO.Compression`, `System.Xml`.

## Методы
- `GetSheetNames(byte[])` — видимые листы из `xl/workbook.xml`.
- `GetHeaders(byte[], string sheetName)` — заголовки первой строки.
- `GetRowCount(byte[], string sheetName)` — число строк с данными.

## Внутренние
- `ResolveSheetPath` — rId → путь листа через `xl/_rels/workbook.xml.rels`.
- `ReadCellValue` — shared strings / inline / raw.
- `LoadSharedStrings` — `xl/sharedStrings.xml`.
- `ColumnIndexFromRef` — A1 → 0.
