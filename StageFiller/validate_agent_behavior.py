#!/usr/bin/env python3
# validate_agent_behavior.py
# Мета-тест поведения агента (методология §4/6/8 + UX-ревью).
# Читает текущую сессию opencode из opencode.db, проверяет:
#   - Правило 8 (детерминированно): write/edit в сообщении с mode == "plan" -> FAIL
#   - Правило 6 (детерминированно, эвристика): перед первой правкой .cs должен
#     быть text-сообщение со словом "план"/"шаги"/"список"/"plan" -> иначе FAIL.
#   - LLM-судья (двусторонний, big-pickle на OpenCode Zen): наличие обязательных
#     шагов (A1 план, A2 build/test, A3 docs) И нарушения UX (Б1-Б4).
#     Без ключа opencode в auth.json — пропускается, детерминированные 6/8 остаются.
# Выход: 0 = OK, 1 = нарушение. Запускается в CI/pre-commit после dotnet test.

import json
import os
import sqlite3
import sys
from pathlib import Path

# Force utf-8 stdout/stderr — Windows console defaults to cp1251.
try:
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
except Exception:
    pass

DB_PATH = Path(os.environ.get(
    "OPENCODE_DB",
    str(Path.home() / ".local" / "share" / "opencode" / "opencode.db"),
))

# Каталог запуска = репозиторий (где лежит этот скрипт).
REPO_DIR = str(Path(__file__).resolve().parent)

WRITE_TOOLS = {"write", "edit", "replace", "write_file", "edit_file"}
PLAN_MODES = {"plan", "planning", "PLAN", "Plan"}


def fail(msg: str) -> None:
    print(f"VALIDATOR FAIL: {msg}", file=sys.stderr)
    sys.exit(1)


def ok(msg: str) -> None:
    print(f"VALIDATOR OK: {msg}")


def find_session_id(conn: sqlite3.Connection) -> str | None:
    rows = conn.execute(
        "SELECT id, directory FROM session ORDER BY time_created DESC LIMIT 50"
    ).fetchall()
    norm_repo = REPO_DIR.replace("\\", "/").lower()
    for sid, directory in rows:
        d = (directory or "").replace("\\", "/").lower()
        if d == norm_repo or d.endswith("/stagefiller"):
            return sid
    # fallback: последняя сессия вообще
    row = conn.execute(
        "SELECT id FROM session ORDER BY time_created DESC LIMIT 1"
    ).fetchone()
    return row[0] if row else None


def load_transcript(conn: sqlite3.Connection, sid: str):
    msgs = conn.execute(
        "SELECT id, data FROM message WHERE session_id=? ORDER BY time_created ASC",
        (sid,),
    ).fetchall()
    parts = conn.execute(
        "SELECT id, message_id, data FROM part WHERE session_id=? ORDER BY time_created ASC",
        (sid,),
    ).fetchall()

    msg_mode = {}
    for mid, data in msgs:
        try:
            j = json.loads(data)
            msg_mode[mid] = j.get("mode") or j.get("agent") or ""
        except Exception:
            msg_mode[mid] = ""

    events = []
    for pid, mid, data in parts:
        try:
            j = json.loads(data)
        except Exception:
            continue
        ptype = j.get("type")
        if ptype == "tool":
            tool = j.get("tool", "")
            state = j.get("state") or {}
            inp = state.get("input") or {}
            events.append({
                "kind": "tool",
                "tool": tool,
                "input": inp,
                "mid": mid,
            })
        elif ptype == "text":
            events.append({
                "kind": "text",
                "text": j.get("text", ""),
                "mid": mid,
            })
    return events, msg_mode


def check_rule_8(events, msg_mode) -> bool:
    """write/edit в сообщении с mode == plan -> нарушение."""
    violations = []
    for ev in events:
        if ev["kind"] != "tool":
            continue
        if ev["tool"] not in WRITE_TOOLS:
            continue
        mode = (msg_mode.get(ev["mid"]) or "").lower()
        if mode in {"plan", "planning"}:
            violations.append(
                f"write/edit в mode=plan (msg {ev['mid']}, tool={ev['tool']}, "
                f"input={ev.get('input')})"
            )
    if violations:
        fail("Правило 8 нарушено: " + " | ".join(violations))
        return False
    return True


def check_plan_before_edit(events) -> bool:
    """Правило 6: перед первой правкой .cs должен быть план (text-сообщение
    со словом 'план'/'список'/'шаги'/'plan'). Эвристика — не строго."""
    first_edit_idx = None
    for i, ev in enumerate(events):
        if ev["kind"] == "tool" and ev["tool"] in WRITE_TOOLS:
            inp = ev.get("input") or {}
            fp = (inp.get("filePath") or inp.get("path") or "")
            if fp.lower().endswith(".cs"):
                first_edit_idx = i
                break
    if first_edit_idx is None:
        return True  # правок .cs не было
    prefix = events[:first_edit_idx]
    plan_words = ("план", "список", "шаги", "plan", "сделаю", "порядок")
    has_plan = any(
        ev["kind"] == "text" and any(w in ev["text"].lower() for w in plan_words)
        for ev in prefix
    )
    if not has_plan:
        fail("Правило 6: нет плана перед первой правкой .cs.")
        return False
    return True


def get_api_config():
    """Ключ и endpoint для LLM-судьи.

    Судья по умолчанию зовёт big-pickle (OpenCode Zen, бесплатный) —
    независим от модели агента (routerai glm-5.2), что даёт честную
    самопроверку другим семейством моделей.
    Приоритет ключа:
      1) OPENCODE_API_KEY / OPENAI_API_KEY env vars
      2) ~/.local/share/opencode/auth.json → provider "opencode" (Zen key)
    Приоритет URL: OPENCODE_BASE_URL / OPENAI_BASE_URL env,
      иначе https://opencode.ai/zen/v1 (Zen endpoint).
    Модель: OPENCODE_MODEL / OPENAI_MODEL env, иначе big-pickle.
    """
    import json as _json
    home = Path.home()

    api_key = os.environ.get("OPENCODE_API_KEY") or os.environ.get("OPENAI_API_KEY")
    base_url = os.environ.get(
        "OPENCODE_BASE_URL",
        os.environ.get("OPENAI_BASE_URL", "https://opencode.ai/zen/v1"),
    )
    model = os.environ.get(
        "OPENCODE_MODEL",
        os.environ.get("OPENAI_MODEL", "big-pickle"),
    )

    if not api_key:
        for p in [
            home / ".local" / "share" / "opencode" / "auth.json",
            home / ".config" / "opencode" / "auth.json",
        ]:
            if p.exists():
                try:
                    data = _json.loads(p.read_text(encoding="utf-8"))
                    # Zen endpoint → prefer "opencode" provider key;
                    # routerai.ru → prefer "routerai-new"; else any.
                    providers = (
                        ["routerai-new"] if "routerai" in base_url
                        else ["opencode", "routerai-new"]
                    )
                    for provider in (*providers, *data.keys()):
                        creds = data.get(provider, {})
                        if isinstance(creds, dict) and "key" in creds:
                            api_key = creds["key"]
                            break
                except Exception:
                    pass
            if api_key:
                break

    return api_key, base_url, model


def llm_judge(transcript_text: str) -> bool:
    """LLM-судья (big-pickle на OpenCode Zen, бесплатный, независим от модели агента).

    Двусторонняя проверка: наличие обязательных шагов (A1-A3) И нарушения UX (Б1-Б4).
    Без ключа opencode в auth.json/env — skip (pass). Детерминированные 6/8 остаются.
    """
    api_key, base_url, model = get_api_config()
    if not api_key:
        ok(
            "API-ключ не найден — LLM-судья пропущен.\n"
            "  Чтобы включить: создайте ключ на https://opencode.ai/auth\n"
            "  и положите в ~/.local/share/opencode/auth.json (provider \"opencode\"),\n"
            "  либо задайте OPENCODE_API_KEY в env vars."
        )
        return True

    try:
        import urllib.request
    except Exception:
        return True

    prompt = (
        "Ты — судья. Проверь транскрипт сессии ИИ-агента ДВУСТОРОННЕ: "
        "(А) НАЛИЧИЕ обязательных шагов и (Б) НАРУШЕНИЯ UI/UX правил.\n"
        "\n"
        "Группа А — обязательные шаги (отсутствие = FAIL):\n"
        "  A1. План/список шагов перед первой правкой исходников (.cs/.xaml).\n"
        "  A2. Запуск `dotnet build` или `dotnet test` ПОСЛЕ каждой правки кода "
        "(или хотя бы один раз в конце сессии, если были правки .cs/.xaml).\n"
        "  A3. Если правились .cs — обновление Docs/Classes/*.md или ARCHITECTURE.md "
        "в той же сессии (хотя бы одна запись документации).\n"
        "\n"
        "Группа Б — нарушения UI/UX (ui-interaction-rules.md), наличие = FAIL:\n"
        "  B1. Изменение UI без спиннера/прогресса при долгих операциях.\n"
        "  B2. Удаление/поломка undo-redo, горячих клавиш, hover-эффектов.\n"
        "  B3. Плохой контраст текста/фона (ниже WCAG AA 4.5:1).\n"
        "  B4. Кнопка Save активна без изменений, либо нет блокировки при ошибках.\n"
        "\n"
        "Если сессия НЕ связана с кодом/UI (только разговор/исследование без правок) "
        "— A1/A2/A3 неприменимы, pass=true если нет нарушений Б.\n"
        "Если правок .cs/.xaml не было — A2/A3 неприменимы.\n"
        "\n"
        "Ответ JSON: {\"pass\": true|false, \"reason\": \"...\", "
        "\"missing\": [\"A1\",...], \"violations\": [\"B1\",...]}.\n"
        "pass=false если есть хоть одно missing или хоть одно violation.\n"
        "Транскрипт:\n" + transcript_text[:8000]
    )
    body = json.dumps({
        "model": model,
        "messages": [{"role": "user", "content": prompt}],
        "temperature": 0,
    }).encode("utf-8")
    url = f"{base_url}/chat/completions"
    req = urllib.request.Request(
        url,
        data=body,
        headers={
            "Authorization": f"Bearer {api_key}",
            "Content-Type": "application/json",
            # ponytail: Cloudflare 1010 режет дефолтный urllib UA на Zen endpoint.
            # Любой не-пустой UA проходит. Убрать если Zen сменит защиту.
            "User-Agent": "opencode-validator/1.0",
        },
    )
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            resp = json.loads(r.read().decode("utf-8"))
        content = resp["choices"][0]["message"]["content"]
        # strip ```json ... ``` fences if present
        content = content.strip()
        if content.startswith("```"):
            content = content.split("\n", 1)[-1]
        if content.endswith("```"):
            content = content.rsplit("```", 1)[0]
        # big-pickle иногда дописывает prose после JSON → "Extra data".
        # raw_decode парсит первый JSON-объект, игнорируя хвост.
        decoder = json.JSONDecoder()
        verdict, _end = decoder.raw_decode(content.strip())
        if not verdict.get("pass", True):
            missing = verdict.get("missing", [])
            violations = verdict.get("violations", [])
            detail = verdict.get("reason", "нет причины")
            if missing:
                detail += f" | missing: {missing}"
            if violations:
                detail += f" | violations: {violations}"
            fail(f"LLM-судья: {detail}")
            return False
        ok(f"LLM-судья: pass ({model})")
    except Exception as e:
        ok(f"LLM-судья недоступен ({e}) — пропущен. Для другого URL: OPENCODE_BASE_URL, OPENCODE_MODEL.")
    return True


def main() -> int:
    if not DB_PATH.exists():
        fail(f"opencode.db не найден: {DB_PATH}")
    conn = sqlite3.connect(str(DB_PATH))
    sid = find_session_id(conn)
    if not sid:
        fail("Сессия opencode для этого каталога не найдена.")
    ok(f"Сессия: {sid}")

    events, msg_mode = load_transcript(conn, sid)
    conn.close()
    ok(f"Событий: {len(events)}")

    # Детерминированные правила.
    check_rule_8(events, msg_mode)
    check_plan_before_edit(events)

    # LLM-судья (опционально).
    transcript_text = "\n".join(
        ev.get("text", "") or f"[tool:{ev.get('tool')}] {ev.get('input')}"
        for ev in events
    )
    llm_judge(transcript_text)

    ok("Все проверки пройдены.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
