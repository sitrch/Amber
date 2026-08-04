# Настройка делегирования файловых операций

## Зачем

Основная модель (дорогая) не должна тратить токены на чтение файлов.
Все операции с файлами и веб-поиск передаются дешёвому субагенту.

## Архитектура

```
build (основной, выбрана в интерфейсе)
  ├── НЕ может: read, glob, grep, list, webfetch, websearch
  ├── МОЖЕТ: edit, write, bash, task
  └── делегирует через task(subagent_type="researcher", ...)

researcher (субагент, Big Pickle)
  ├── МОЖЕТ: read, glob, grep, list, webfetch, websearch, bash
  └── НЕ может: edit, todowrite, question, skill

explore (встроенный агент, Big Pickle)
  ├── вызывается как: task(subagent_type="explore", ...)
  └── МОЖЕТ: read, glob, grep, list, webfetch, websearch
```

## Файлы

```
opencode.json
Docs/delegation-rules.md
.opencode/agent/researcher.md
```

## opencode.json

```json
{
  "$schema": "https://opencode.ai/config.json",
  "instructions": [
    "Docs/prompt-to-tests-methodology.md",
    "Docs/ui-interaction-rules.md",
    "Docs/delegation-rules.md"
  ],
  "agent": {
    "build": {
      "permission": {
        "read": "deny",
        "glob": "deny",
        "grep": "deny",
        "list": "deny",
        "webfetch": "deny",
        "websearch": "deny"
      }
    },
    "explore": {
      "model": "opencode/big-pickle"
    }
  }
}
```

### Что делает каждый блок

- **`agent.build.permission`** — запрещает основной модели прямой доступ к файлам и вебу. Вызов инструмента блокируется на уровне runtime.
- **`agent.explore`** — переопределяет встроенный агент Explore на дешёвую модель. Вызов `task(subagent_type="explore", ...)` теперь работает на Big Pickle.
- **`instructions`** — добавляет `delegation-rules.md`, где описано как делегировать через `task`.

## .opencode/agent/researcher.md

```markdown
---
description: File research agent. Reads files, searches code, finds functions, greps patterns, fetches web content. Use for ALL file reading, code exploration, and web search tasks.
mode: subagent
model: opencode/big-pickle
permission:
  read: allow
  glob: allow
  grep: allow
  list: allow
  webfetch: allow
  websearch: allow
  edit: deny
  bash: deny
  todowrite: deny
  question: deny
  skill: deny
steps: 20
---

You are a file research agent. Your ONLY job is to read files, search codebases, and fetch web content.

## What you do
- Read files and return their contents
- Search for patterns in code (grep/glob)
- Find function definitions, class declarations, usages
- Fetch and summarize web content
- List directory structures

## Rules
1. NEVER edit files. NEVER run bash commands. NEVER write code.
2. Return raw file contents with line numbers when reading files.
3. When searching, return file paths with line numbers and surrounding context.
4. For large files, read only the relevant sections unless explicitly asked for the full file.
5. Be concise in summaries — prefer returning the actual content over describing it.
6. If a file doesn't exist, say so clearly and suggest alternatives.
```

## Docs/delegation-rules.md

```markdown
# Delegation Rules

## Denied Tools — Use Researcher Subagent

These tools are DISABLED for you. Calling them will fail:

- `read` → use `task` with `researcher`
- `glob` → use `task` with `researcher`
- `grep` → use `task` with `researcher`
- `list` → use `task` with `researcher`
- `webfetch` → use `task` with `researcher`
- `websearch` → use `task` with `researcher`

## How to delegate

task(subagent_type="researcher", description="short label", prompt="what to find or read")

## Examples

Read a file:
task(subagent_type="researcher", description="read MyClass", prompt="Read file src/MyClass.cs and return full contents with line numbers")

Search code:
task(subagent_type="researcher", description="find SaveChanges", prompt="Find all usages of 'SaveChanges' across the codebase")

Explore directory:
task(subagent_type="researcher", description="list src dir", prompt="List all files in src/ directory recursively")

## What you CAN do directly
- edit, write, bash, todowrite, question, skill, task
```

## Как это работает

1. Основная модель пытается вызвать `read` → opencode блокирует (permission deny)
2. Модель видит ошибку, читает `delegation-rules.md` в контексте
3. Модель вызывает `task(subagent_type="researcher", prompt="Read file ...")`
4. Субагент researcher (Big Pickle) читает файл и возвращает содержимое
5. Основная модель работает с полученным содержимым

## Как добавить в другой проект

1. Скопировать `opencode.json` (секцию `agent` и `instructions`)
2. Скопировать `.opencode/agent/researcher.md`
3. Скопировать `Docs/delegation-rules.md`
4. Заменить модели если нужно другое соответствие
5. Перезапустить opencode
