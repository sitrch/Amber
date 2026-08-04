# Amber

Набор WPF-инструментов (.NET 8, Windows) для обработки производственных данных:

- **StageFiller** — фильтрация спецификаций из `.xlsx` по наборам правил и экспорт результата.
- **LinearCut** — линейный раскрой материалов (1D bin packing).
- **Shared** — общая библиотека: модели, сервисы и UI-окна, используемые обоими приложениями.
- **XlsxVerify** — консольная проверка импорта `.xlsx`.

## Структура репозитория

```
Amber/
├── Amber.sln                  # решение: LinearCut + StageFiller + Shared
├── check.cmd                  # полная проверка: dotnet test ×2 + мета-тест агента
├── validate_agent_behavior.py # мета-тест поведения ИИ-агента (см. ниже)
├── opencode.json              # конфиг агента: подключённые правила
├── Shared/                    # общая библиотека (Models, Services, UI)
├── StageFiller/               # приложение фильтрации спецификаций
├── LinearCut/                 # приложение линейного раскроя
├── XlsxVerify/                # консольный верификатор импорта xlsx
├── testdata/                  # тестовые данные (Раскрой_тест.xlsx, rulesets.json)
└── docs/
    └── img/                   # скриншоты с аннотациями и GIF-демонстрации
```

## StageFiller

Приложение для выбора строк спецификации по наборам правил: файл `.xlsx`
импортируется в SQLite (стриминг через `XmlReader`, константная память),
после чего наборы правил (артикулы, этажи, стеллажи, размещения, заказы)
фильтруют данные; результат группируется по артикулу/наименованию
(`SUM(total)`) и экспортируется обратно в `.xlsx`.

**Поток данных:** файл → лист → SQLite (`%TEMP%`) → фильтр по активным наборам
правил (OR между наборами, AND внутри правила) → таблица результата → экспорт.

![Главное окно StageFiller](docs/img/sf_overview.png)

*1 — «Открыть .xlsx» (загрузка данных), 2 — «Открыть правила…», 3 — «Добавить
набор / Изменить» (редактор), 4 — сетка наборов правил, 5 — чекбокс «Вкл»,
6 — «Результат…». Путь к файлу скрыт.*

![Редактор набора правил StageFiller](docs/img/sf_editor.png)

*1 — название набора, 2 — «Добавить правило» (новая строка), 3 — сетка правил
(условия фильтра), 4 — «Сохранить», 5 — «Отмена».*

![Окно результатов StageFiller](docs/img/sf_result.png)

*Окно результата: таблица (артикул, наименование, сумма) и кнопка
«Сохранить в Excel…».*

![Сохранение результата StageFiller](docs/img/sf_save.png)

*Диалог сохранения результата выборки в Excel-файл.*

![Рабочий процесс StageFiller](docs/img/sf_workflow.gif)

*Файл загружен → правила загружены → открыт редактор набора → правило
добавлено → набор включён → окно результата → диалог сохранения.*

## LinearCut

Приложение линейного раскроя. Данные (детали и доступные хлысты) загружаются
из Excel или вводятся вручную; раскрой выполняется алгоритмом 1D Bin Packing
(First Fit Decreasing). Работа ведётся во вкладках: **Данные → Настройка
артикулов → Группировка → Раскрой → Сохранение**. Есть режим ручного раскроя.

![Главное окно LinearCut](docs/img/lc_overview.png)

*1 — «Загрузить данные», 2 — вкладки модулей.*

![Вкладка «Раскрой» LinearCut](docs/img/lc_cut.png)

*Результаты оптимизации: распределение деталей по хлыстам и статистика.*

![Рабочий процесс LinearCut](docs/img/lc_workflow.gif)

*Файл загружен (40 строк данных) → вкладка «Группировка» → вкладка «Раскрой».*

## Shared

Общая библиотека `net8.0-windows`:

- **Models** — `RuleSet`/`Rule`, `ColumnDef`, `AllColumns`.
- **Services** — `RuleFilter` (SQL WHERE из правил + GROUP BY),
  `XlsxToSqliteImporter`, `XlsxFastReader`, `ResultExport` (ClosedXML),
  `RuleSetStore`, `LayoutStore`, `ExcludedColumnsStore`, `ExcelService`.
- **UI** — `RuleSetEditWindow`, `GroupAssignWindow`, `ExcludedColumnsWindow`,
  `DataGridAutoFit`.

## Сборка и проверка

```
dotnet build Amber.sln
```

Полная проверка (тесты обоих приложений + мета-проверка агента):

```
check.cmd
```

или по отдельности:

```
dotnet test StageFiller\StageFiller.Tests\StageFiller.Tests.csproj
dotnet test LinearCut\LinearCut.Tests\LinearCut.Tests.csproj
python validate_agent_behavior.py
```

## Enforcement (методика «промпт → тесты»)

Правила разработки (документация классов, запрет отладчика, UI/UX-требования,
поведение агента) закодированы не системным промптом, а принудительными
тестами — подробнее в `StageFiller/Docs/prompt-to-tests-methodology.md`.

- `StageFiller.Tests` — документация (`.md` ↔ `.cs`), запрет `Debugger`,
  контраст WCAG AA, XAML-привязки, индикатор загрузки.
- `LinearCut.Tests` — юнит-тесты сервисов раскроя и настроек.
- `validate_agent_behavior.py` — читает сессию opencode из `opencode.db`,
  проверяет детерминированные правила (план перед правкой, запрет записи
  в PLAN) и прогоняет транскрипт через LLM-судью (UX-ревью).
