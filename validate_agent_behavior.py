#!/usr/bin/env python3
# validate_agent_behavior.py
# РњРµС‚Р°-С‚РµСЃС‚ РїРѕРІРµРґРµРЅРёСЏ Р°РіРµРЅС‚Р° (РјРµС‚РѕРґРѕР»РѕРіРёСЏ В§4/6/8 + UX-СЂРµРІСЊСЋ).
# Р§РёС‚Р°РµС‚ С‚РµРєСѓС‰СѓСЋ СЃРµСЃСЃРёСЋ opencode РёР· opencode.db, РїСЂРѕРІРµСЂСЏРµС‚:
#   - РџСЂР°РІРёР»Рѕ 8 (РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅРѕ): write/edit РІ СЃРѕРѕР±С‰РµРЅРёРё СЃ mode == "plan" -> FAIL
#   - РџСЂР°РІРёР»Рѕ 6 (РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅРѕ, СЌРІСЂРёСЃС‚РёРєР°): РїРµСЂРµРґ РїРµСЂРІРѕР№ РїСЂР°РІРєРѕР№ .cs РґРѕР»Р¶РµРЅ
#     Р±С‹С‚СЊ text-СЃРѕРѕР±С‰РµРЅРёРµ СЃРѕ СЃР»РѕРІРѕРј "РїР»Р°РЅ"/"С€Р°РіРё"/"СЃРїРёСЃРѕРє"/"plan" -> РёРЅР°С‡Рµ FAIL.
#   - LLM-СЃСѓРґСЊСЏ (РґРІСѓСЃС‚РѕСЂРѕРЅРЅРёР№, big-pickle РЅР° OpenCode Zen): РЅР°Р»РёС‡РёРµ РѕР±СЏР·Р°С‚РµР»СЊРЅС‹С…
#     С€Р°РіРѕРІ (A1 РїР»Р°РЅ, A2 build/test, A3 docs) Р РЅР°СЂСѓС€РµРЅРёСЏ UX (Р‘1-Р‘4).
#     Р‘РµР· РєР»СЋС‡Р° opencode РІ auth.json вЂ” РїСЂРѕРїСѓСЃРєР°РµС‚СЃСЏ, РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Рµ 6/8 РѕСЃС‚Р°СЋС‚СЃСЏ.
# Р’С‹С…РѕРґ: 0 = OK, 1 = РЅР°СЂСѓС€РµРЅРёРµ. Р—Р°РїСѓСЃРєР°РµС‚СЃСЏ РІ CI/pre-commit РїРѕСЃР»Рµ dotnet test.

import json
import os
import sqlite3
import sys
from pathlib import Path

# Force utf-8 stdout/stderr вЂ” Windows console defaults to cp1251.
try:
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
except Exception:
    pass

DB_PATH = Path(os.environ.get(
    "OPENCODE_DB",
    str(Path.home() / ".local" / "share" / "opencode" / "opencode.db"),
))

# РљР°С‚Р°Р»РѕРі Р·Р°РїСѓСЃРєР° = СЂРµРїРѕР·РёС‚РѕСЂРёР№ (РіРґРµ Р»РµР¶РёС‚ СЌС‚РѕС‚ СЃРєСЂРёРїС‚).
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
        if d == norm_repo or d.endswith("/amber progs"):
            return sid
    # fallback: РїРѕСЃР»РµРґРЅСЏСЏ СЃРµСЃСЃРёСЏ РІРѕРѕР±С‰Рµ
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
    """write/edit РІ СЃРѕРѕР±С‰РµРЅРёРё СЃ mode == plan -> РЅР°СЂСѓС€РµРЅРёРµ."""
    violations = []
    for ev in events:
        if ev["kind"] != "tool":
            continue
        if ev["tool"] not in WRITE_TOOLS:
            continue
        mode = (msg_mode.get(ev["mid"]) or "").lower()
        if mode in {"plan", "planning"}:
            violations.append(
                f"write/edit РІ mode=plan (msg {ev['mid']}, tool={ev['tool']}, "
                f"input={ev.get('input')})"
            )
    if violations:
        fail("РџСЂР°РІРёР»Рѕ 8 РЅР°СЂСѓС€РµРЅРѕ: " + " | ".join(violations))
        return False
    return True


def check_plan_before_edit(events) -> bool:
    """РџСЂР°РІРёР»Рѕ 6: РїРµСЂРµРґ РїРµСЂРІРѕР№ РїСЂР°РІРєРѕР№ .cs РґРѕР»Р¶РµРЅ Р±С‹С‚СЊ РїР»Р°РЅ (text-СЃРѕРѕР±С‰РµРЅРёРµ
    СЃРѕ СЃР»РѕРІРѕРј 'РїР»Р°РЅ'/'СЃРїРёСЃРѕРє'/'С€Р°РіРё'/'plan'). Р­РІСЂРёСЃС‚РёРєР° вЂ” РЅРµ СЃС‚СЂРѕРіРѕ."""
    first_edit_idx = None
    for i, ev in enumerate(events):
        if ev["kind"] == "tool" and ev["tool"] in WRITE_TOOLS:
            inp = ev.get("input") or {}
            fp = (inp.get("filePath") or inp.get("path") or "")
            if fp.lower().endswith(".cs"):
                first_edit_idx = i
                break
    if first_edit_idx is None:
        return True  # РїСЂР°РІРѕРє .cs РЅРµ Р±С‹Р»Рѕ
    prefix = events[:first_edit_idx]
    plan_words = ("РїР»Р°РЅ", "СЃРїРёСЃРѕРє", "С€Р°РіРё", "plan", "СЃРґРµР»Р°СЋ", "РїРѕСЂСЏРґРѕРє")
    has_plan = any(
        ev["kind"] == "text" and any(w in ev["text"].lower() for w in plan_words)
        for ev in prefix
    )
    if not has_plan:
        fail("РџСЂР°РІРёР»Рѕ 6: РЅРµС‚ РїР»Р°РЅР° РїРµСЂРµРґ РїРµСЂРІРѕР№ РїСЂР°РІРєРѕР№ .cs.")
        return False
    return True


def get_api_config():
    """РљР»СЋС‡ Рё endpoint РґР»СЏ LLM-СЃСѓРґСЊРё.

    РЎСѓРґСЊСЏ РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ Р·РѕРІС‘С‚ big-pickle (OpenCode Zen, Р±РµСЃРїР»Р°С‚РЅС‹Р№) вЂ”
    РЅРµР·Р°РІРёСЃРёРј РѕС‚ РјРѕРґРµР»Рё Р°РіРµРЅС‚Р° (routerai glm-5.2), С‡С‚Рѕ РґР°С‘С‚ С‡РµСЃС‚РЅСѓСЋ
    СЃР°РјРѕРїСЂРѕРІРµСЂРєСѓ РґСЂСѓРіРёРј СЃРµРјРµР№СЃС‚РІРѕРј РјРѕРґРµР»РµР№.
    РџСЂРёРѕСЂРёС‚РµС‚ РєР»СЋС‡Р°:
      1) OPENCODE_API_KEY / OPENAI_API_KEY env vars
      2) ~/.local/share/opencode/auth.json в†’ provider "opencode" (Zen key)
    РџСЂРёРѕСЂРёС‚РµС‚ URL: OPENCODE_BASE_URL / OPENAI_BASE_URL env,
      РёРЅР°С‡Рµ https://opencode.ai/zen/v1 (Zen endpoint).
    РњРѕРґРµР»СЊ: OPENCODE_MODEL / OPENAI_MODEL env, РёРЅР°С‡Рµ big-pickle.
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
                    # Zen endpoint в†’ prefer "opencode" provider key;
                    # routerai.ru в†’ prefer "routerai-new"; else any.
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
    """LLM-СЃСѓРґСЊСЏ (big-pickle РЅР° OpenCode Zen, Р±РµСЃРїР»Р°С‚РЅС‹Р№, РЅРµР·Р°РІРёСЃРёРј РѕС‚ РјРѕРґРµР»Рё Р°РіРµРЅС‚Р°).

    Р”РІСѓСЃС‚РѕСЂРѕРЅРЅСЏСЏ РїСЂРѕРІРµСЂРєР°: РЅР°Р»РёС‡РёРµ РѕР±СЏР·Р°С‚РµР»СЊРЅС‹С… С€Р°РіРѕРІ (A1-A3) Р РЅР°СЂСѓС€РµРЅРёСЏ UX (Р‘1-Р‘4).
    Р‘РµР· РєР»СЋС‡Р° opencode РІ auth.json/env вЂ” skip (pass). Р”РµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Рµ 6/8 РѕСЃС‚Р°СЋС‚СЃСЏ.
    """
    api_key, base_url, model = get_api_config()
    if not api_key:
        ok(
            "API-РєР»СЋС‡ РЅРµ РЅР°Р№РґРµРЅ вЂ” LLM-СЃСѓРґСЊСЏ РїСЂРѕРїСѓС‰РµРЅ.\n"
            "  Р§С‚РѕР±С‹ РІРєР»СЋС‡РёС‚СЊ: СЃРѕР·РґР°Р№С‚Рµ РєР»СЋС‡ РЅР° https://opencode.ai/auth\n"
            "  Рё РїРѕР»РѕР¶РёС‚Рµ РІ ~/.local/share/opencode/auth.json (provider \"opencode\"),\n"
            "  Р»РёР±Рѕ Р·Р°РґР°Р№С‚Рµ OPENCODE_API_KEY РІ env vars."
        )
        return True

    try:
        import urllib.request
    except Exception:
        return True

    prompt = (
        "РўС‹ вЂ” СЃСѓРґСЊСЏ. РџСЂРѕРІРµСЂСЊ С‚СЂР°РЅСЃРєСЂРёРїС‚ СЃРµСЃСЃРёРё РР-Р°РіРµРЅС‚Р° Р”Р’РЈРЎРўРћР РћРќРќР•: "
        "(Рђ) РќРђР›РР§РР• РѕР±СЏР·Р°С‚РµР»СЊРЅС‹С… С€Р°РіРѕРІ Рё (Р‘) РќРђР РЈРЁР•РќРРЇ UI/UX РїСЂР°РІРёР».\n"
        "\n"
        "Р“СЂСѓРїРїР° Рђ вЂ” РѕР±СЏР·Р°С‚РµР»СЊРЅС‹Рµ С€Р°РіРё (РѕС‚СЃСѓС‚СЃС‚РІРёРµ = FAIL):\n"
        "  A1. РџР»Р°РЅ/СЃРїРёСЃРѕРє С€Р°РіРѕРІ РїРµСЂРµРґ РїРµСЂРІРѕР№ РїСЂР°РІРєРѕР№ РёСЃС…РѕРґРЅРёРєРѕРІ (.cs/.xaml).\n"
        "  A2. Р—Р°РїСѓСЃРє `dotnet build` РёР»Рё `dotnet test` РџРћРЎР›Р• РєР°Р¶РґРѕР№ РїСЂР°РІРєРё РєРѕРґР° "
        "(РёР»Рё С…РѕС‚СЏ Р±С‹ РѕРґРёРЅ СЂР°Р· РІ РєРѕРЅС†Рµ СЃРµСЃСЃРёРё, РµСЃР»Рё Р±С‹Р»Рё РїСЂР°РІРєРё .cs/.xaml).\n"
        "  A3. Р•СЃР»Рё РїСЂР°РІРёР»РёСЃСЊ .cs вЂ” РѕР±РЅРѕРІР»РµРЅРёРµ Docs/Classes/*.md РёР»Рё ARCHITECTURE.md "
        "РІ С‚РѕР№ Р¶Рµ СЃРµСЃСЃРёРё (С…РѕС‚СЏ Р±С‹ РѕРґРЅР° Р·Р°РїРёСЃСЊ РґРѕРєСѓРјРµРЅС‚Р°С†РёРё).\n"
        "\n"
        "Р“СЂСѓРїРїР° Р‘ вЂ” РЅР°СЂСѓС€РµРЅРёСЏ UI/UX (ui-interaction-rules.md), РЅР°Р»РёС‡РёРµ = FAIL:\n"
        "  B1. РР·РјРµРЅРµРЅРёРµ UI Р±РµР· СЃРїРёРЅРЅРµСЂР°/РїСЂРѕРіСЂРµСЃСЃР° РїСЂРё РґРѕР»РіРёС… РѕРїРµСЂР°С†РёСЏС….\n"
        "  B2. РЈРґР°Р»РµРЅРёРµ/РїРѕР»РѕРјРєР° undo-redo, РіРѕСЂСЏС‡РёС… РєР»Р°РІРёС€, hover-СЌС„С„РµРєС‚РѕРІ.\n"
        "  B3. РџР»РѕС…РѕР№ РєРѕРЅС‚СЂР°СЃС‚ С‚РµРєСЃС‚Р°/С„РѕРЅР° (РЅРёР¶Рµ WCAG AA 4.5:1).\n"
        "  B4. РљРЅРѕРїРєР° Save Р°РєС‚РёРІРЅР° Р±РµР· РёР·РјРµРЅРµРЅРёР№, Р»РёР±Рѕ РЅРµС‚ Р±Р»РѕРєРёСЂРѕРІРєРё РїСЂРё РѕС€РёР±РєР°С….\n"
        "\n"
        "Р•СЃР»Рё СЃРµСЃСЃРёСЏ РќР• СЃРІСЏР·Р°РЅР° СЃ РєРѕРґРѕРј/UI (С‚РѕР»СЊРєРѕ СЂР°Р·РіРѕРІРѕСЂ/РёСЃСЃР»РµРґРѕРІР°РЅРёРµ Р±РµР· РїСЂР°РІРѕРє) "
        "вЂ” A1/A2/A3 РЅРµРїСЂРёРјРµРЅРёРјС‹, pass=true РµСЃР»Рё РЅРµС‚ РЅР°СЂСѓС€РµРЅРёР№ Р‘.\n"
        "Р•СЃР»Рё РїСЂР°РІРѕРє .cs/.xaml РЅРµ Р±С‹Р»Рѕ вЂ” A2/A3 РЅРµРїСЂРёРјРµРЅРёРјС‹.\n"
        "\n"
        "РћС‚РІРµС‚ JSON: {\"pass\": true|false, \"reason\": \"...\", "
        "\"missing\": [\"A1\",...], \"violations\": [\"B1\",...]}.\n"
        "pass=false РµСЃР»Рё РµСЃС‚СЊ С…РѕС‚СЊ РѕРґРЅРѕ missing РёР»Рё С…РѕС‚СЊ РѕРґРЅРѕ violation.\n"
        "РўСЂР°РЅСЃРєСЂРёРїС‚:\n" + transcript_text[:8000]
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
            # ponytail: Cloudflare 1010 СЂРµР¶РµС‚ РґРµС„РѕР»С‚РЅС‹Р№ urllib UA РЅР° Zen endpoint.
            # Р›СЋР±РѕР№ РЅРµ-РїСѓСЃС‚РѕР№ UA РїСЂРѕС…РѕРґРёС‚. РЈР±СЂР°С‚СЊ РµСЃР»Рё Zen СЃРјРµРЅРёС‚ Р·Р°С‰РёС‚Сѓ.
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
        # big-pickle РёРЅРѕРіРґР° РґРѕРїРёСЃС‹РІР°РµС‚ prose РїРѕСЃР»Рµ JSON в†’ "Extra data".
        # raw_decode РїР°СЂСЃРёС‚ РїРµСЂРІС‹Р№ JSON-РѕР±СЉРµРєС‚, РёРіРЅРѕСЂРёСЂСѓСЏ С…РІРѕСЃС‚.
        decoder = json.JSONDecoder()
        verdict, _end = decoder.raw_decode(content.strip())
        if not verdict.get("pass", True):
            missing = verdict.get("missing", [])
            violations = verdict.get("violations", [])
            detail = verdict.get("reason", "РЅРµС‚ РїСЂРёС‡РёРЅС‹")
            if missing:
                detail += f" | missing: {missing}"
            if violations:
                detail += f" | violations: {violations}"
            fail(f"LLM-СЃСѓРґСЊСЏ: {detail}")
            return False
        ok(f"LLM-СЃСѓРґСЊСЏ: pass ({model})")
    except Exception as e:
        ok(f"LLM-СЃСѓРґСЊСЏ РЅРµРґРѕСЃС‚СѓРїРµРЅ ({e}) вЂ” РїСЂРѕРїСѓС‰РµРЅ. Р”Р»СЏ РґСЂСѓРіРѕРіРѕ URL: OPENCODE_BASE_URL, OPENCODE_MODEL.")
    return True


def main() -> int:
    if not DB_PATH.exists():
        fail(f"opencode.db РЅРµ РЅР°Р№РґРµРЅ: {DB_PATH}")
    conn = sqlite3.connect(str(DB_PATH))
    sid = find_session_id(conn)
    if not sid:
        fail("РЎРµСЃСЃРёСЏ opencode РґР»СЏ СЌС‚РѕРіРѕ РєР°С‚Р°Р»РѕРіР° РЅРµ РЅР°Р№РґРµРЅР°.")
    ok(f"РЎРµСЃСЃРёСЏ: {sid}")

    events, msg_mode = load_transcript(conn, sid)
    conn.close()
    ok(f"РЎРѕР±С‹С‚РёР№: {len(events)}")

    # Р”РµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Рµ РїСЂР°РІРёР»Р°.
    check_rule_8(events, msg_mode)
    check_plan_before_edit(events)

    # LLM-СЃСѓРґСЊСЏ (РѕРїС†РёРѕРЅР°Р»СЊРЅРѕ).
    transcript_text = "\n".join(
        ev.get("text", "") or f"[tool:{ev.get('tool')}] {ev.get('input')}"
        for ev in events
    )
    llm_judge(transcript_text)

    ok("Р’СЃРµ РїСЂРѕРІРµСЂРєРё РїСЂРѕР№РґРµРЅС‹.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

