# ExcelService

Утилиты для работы с .xlsx.

- Файл: `StageFiller/Services/ExcelService.cs`
- Пакет: `ClosedXML`.

## Методы

| Метод | Описание |
|-------|----------|
| `ReadSheet(byte[], string)` | Чтение листа в DataTable через ClosedXML. **Мёртвый код** — основной импорт идёт через `XlsxToSqliteImporter`. Оставлен для совместимости/тестов. |
| `IsFileLocked(string)` | Попытка эксклюзивного открытия файла; `true` при IOException |
