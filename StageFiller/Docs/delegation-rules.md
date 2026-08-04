# Delegation Rules

## Which Agent to Use

| Agent | Model | Reading |
|-------|-------|---------|
| `build` | Big Pickle | Read directly via `read`/`glob`/`grep`/`list` — subagent breaks caching |
| `plan` | Any | Read directly, no edits. Use for planning. |
| `build-agent` | Paid (routerai) | Delegate to `researcher` — cheap Big Pickle reads files for you |
| `plan-agent` | Paid | Delegate to `researcher`, no edits. |

## Denied Tools — Use Researcher Subagent

> Applies to `build-agent` and `plan-agent` ONLY. If you are in `build` or `plan`, you have `read`/`glob`/`grep`/`list` enabled — use them directly and skip this section.

These tools are DISABLED for you. Calling them will fail:

- `read` → use `task` with `researcher`
- `glob` → use `task` with `researcher`
- `grep` → use `task` with `researcher`
- `list` → use `task` with `researcher`
- `webfetch` → use `task` with `researcher`
- `websearch` → use `task` with `researcher`

**ALSO FORBIDDEN via `bash`** — do NOT use shell commands to read/search files:

- `Get-Content`, `cat`, `type` → use `researcher`
- `Select-String`, `grep`, `findstr` → use `researcher`
- `Get-ChildItem`, `ls`, `dir`, `tree` → use `researcher`

`bash` is ONLY for: `dotnet build`, `dotnet test`, `git`, `npm`, and other build/run commands.

## How to delegate

```
task(
  subagent_type="researcher",
  description="short label",
  prompt="what to find or read"
)
```

## Examples

Read a file:
```
task(subagent_type="researcher", description="read MyClass", prompt="Read file src/MyClass.cs and return full contents with line numbers")
```

Search code:
```
task(subagent_type="researcher", description="find SaveChanges", prompt="Find all usages of 'SaveChanges' across the codebase. Return file paths, line numbers, and context lines.")
```

Explore directory:
```
task(subagent_type="researcher", description="list src dir", prompt="List all files in src/ directory recursively")
```

Fetch web:
```
task(subagent_type="researcher", description="fetch docs", prompt="Fetch https://example.com/api-docs and return the content")
```

## What you CAN do directly
- `edit` — edit files (after getting content from researcher)
- `write` — create/write files
- `bash` — run shell commands (build, test, etc.)
- `todowrite`, `question`, `skill`, `task`
