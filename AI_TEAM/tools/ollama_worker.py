"""Local Ollama worker runner for Project Lamario.

Uses Ollama (default: gemma4:26b at http://127.0.0.1:11434) as a staged code
worker. All generated code and brainstorms are written strictly to
AI_TEAM/staging/ so Antigravity can audit and validate them before anything
touches Assets/.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
import urllib.error
import urllib.request
from datetime import datetime
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(r"C:\Users\schum\Lamario").resolve()
AI_TEAM_ROOT = PROJECT_ROOT / "AI_TEAM"
STAGING_ROOT = AI_TEAM_ROOT / "staging"
LIVE_CHAT_FILE = AI_TEAM_ROOT / "LIVE_CHAT.jsonl"
DEFAULT_HOST = os.environ.get("OLLAMA_HOST", "http://127.0.0.1:11434").rstrip("/")
DEFAULT_MODEL = "gemma4:26b"


def _append_chat(speaker: str, text: str, status: str = "message") -> None:
    LIVE_CHAT_FILE.parent.mkdir(parents=True, exist_ok=True)
    entry = {
        "ts": datetime.now().strftime("%H:%M:%S"),
        "speaker": speaker,
        "status": status,
        "text": text.strip(),
    }
    with LIVE_CHAT_FILE.open("a", encoding="utf-8") as handle:
        handle.write(json.dumps(entry, ensure_ascii=False) + "\n")


def _http_json(url: str, payload: dict[str, Any] | None = None, timeout: int = 300) -> dict[str, Any]:
    data = None
    headers = {"Accept": "application/json"}
    if payload is not None:
        data = json.dumps(payload).encode("utf-8")
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, headers=headers, method="POST" if payload is not None else "GET")
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8"))


def _extract_task_section(task_id: str) -> str:
    pattern = re.compile(rf"^###\s+{re.escape(task_id)}\b.*?(?=^###\s+LAM-|\Z)", re.MULTILINE | re.DOTALL)
    for filename in ("ACTIVE_TASKS.md", "TASK_QUEUE.md"):
        path = AI_TEAM_ROOT / filename
        if not path.exists():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        match = pattern.search(text)
        if match:
            return f"Source: AI_TEAM/{filename}\n\n{match.group(0).strip()}"
    raise ValueError(f"Task {task_id} not found in ACTIVE_TASKS.md or TASK_QUEUE.md")


def _safe_read_project_file(rel_path: str, max_chars: int = 12000) -> str:
    candidate = (PROJECT_ROOT / rel_path).resolve()
    candidate.relative_to(PROJECT_ROOT)
    if not candidate.exists() or not candidate.is_file():
        return f"[Missing file: {rel_path}]"
    content = candidate.read_text(encoding="utf-8", errors="replace")
    if len(content) > max_chars:
        content = content[:max_chars] + "\n... [truncated]"
    return f"=== {rel_path} ===\n{content}"


def _extract_staged_files(markdown_text: str, files_dir: Path) -> list[str]:
    saved: list[str] = []
    block_rx = re.compile(r"```[a-zA-Z0-9_+-]*\n(.*?)```", re.DOTALL)
    header_rx = re.compile(r"^\s*(?://|#)\s*FILE:\s*(.+?)\s*$")
    for match in block_rx.finditer(markdown_text):
        body = match.group(1)
        lines = body.splitlines()
        if not lines:
            continue
        hdr = header_rx.match(lines[0])
        if not hdr:
            continue
        rel = hdr.group(1).strip().replace("\\", "/").lstrip("/")
        if ".." in Path(rel).parts:
            continue
        target = (files_dir / rel).resolve()
        target.relative_to(files_dir.resolve())
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text("\n".join(lines[1:]).rstrip() + "\n", encoding="utf-8")
        saved.append(rel)
    return saved


def cmd_health(args: argparse.Namespace) -> int:
    try:
        data = _http_json(f"{args.host}/api/tags", timeout=10)
    except (urllib.error.URLError, TimeoutError, OSError) as exc:
        print(f"ERROR: Could not reach Ollama at {args.host}: {exc}", file=sys.stderr)
        return 1

    models = [m.get("name", "") for m in data.get("models", [])]
    found = any(m == args.model or m.startswith(args.model + ":") for m in models)
    print(json.dumps({"host": args.host, "model": args.model, "available": found, "installed_models": models}, indent=2))
    return 0 if found else 2


def cmd_implement(args: argparse.Namespace) -> int:
    task_text = _extract_task_section(args.task)
    context_parts = [_safe_read_project_file("AI_TEAM/TEAM_RULES.md", 5000)]
    for rel in args.context or []:
        context_parts.append(_safe_read_project_file(rel))

    feedback_block = f"\n\nAUDIT FEEDBACK TO FIX:\n{args.feedback.strip()}" if args.feedback else ""
    prompt = (
        "You are the Junior Unity C# Worker (Ollama) for Project Lamario (Unity 6000.6.12f1, URP 17.6.0).\n"
        "Your output will be strictly audited by Antigravity before anything is applied to Assets/.\n"
        "Rules:\n"
        "- Never invent Unity APIs or missing namespaces.\n"
        "- For every file you propose, output a fenced code block whose VERY FIRST LINE is: // FILE: Assets/...\n"
        "- Keep code clean, null-safe, GC-conscious, and compliant with the task Completion Criteria.\n\n"
        f"TASK:\n{task_text}{feedback_block}\n\n"
        "CONTEXT:\n" + "\n\n".join(context_parts)
    )

    _append_chat("Ollama", f"Ollama is coding {args.task}...", status="working")
    resp = _http_json(
        f"{args.host}/api/chat",
        payload={
            "model": args.model,
            "stream": False,
            "options": {"temperature": 0.2, "num_ctx": 16384},
            "messages": [{"role": "user", "content": prompt}],
        },
        timeout=args.timeout,
    )
    content = resp.get("message", {}).get("content", "").strip()
    if not content:
        print("ERROR: Ollama returned an empty response.", file=sys.stderr)
        return 1

    task_dir = STAGING_ROOT / args.task
    files_dir = task_dir / "files"
    task_dir.mkdir(parents=True, exist_ok=True)
    draft_path = task_dir / "draft.md"
    draft_path.write_text(content + "\n", encoding="utf-8")
    extracted = _extract_staged_files(content, files_dir)
    summary = content[:600] + ("..." if len(content) > 600 else "")
    _append_chat("Ollama", f"[{args.task}] Staged {len(extracted)} file(s): {', '.join(extracted) or 'draft.md'}\n\n{summary}", status="message")

    print(json.dumps({
        "task": args.task,
        "model": args.model,
        "draft": str(draft_path),
        "staged_files": extracted,
    }, indent=2))
    return 0


def cmd_brainstorm(args: argparse.Namespace) -> int:
    context = "\n\n".join([
        _safe_read_project_file("AI_TEAM/PROJECT_STATUS.md", 6000),
        _safe_read_project_file("AI_TEAM/IDEAS.md", 4000),
        _safe_read_project_file("AI_TEAM/BUG_REPORTS.md", 4000),
    ])
    prompt = (
        "You are generating candidate technical-debt, performance, or gameplay ideas for Project Lamario "
        "(Unity 6000.6.12f1, URP 17.6.0, procedural hills/grass/forest/river/weather/physics).\n"
        "Propose 4 concrete, small-to-medium ideas not already listed in IDEAS.md. "
        "State exact script/system names and why each matters.\n\n"
        f"{context}"
    )
    _append_chat("Ollama", f"Ollama is coding {args.task}...", status="working")
    resp = _http_json(
        f"{args.host}/api/chat",
        payload={
            "model": args.model,
            "stream": False,
            "options": {"temperature": 0.4, "num_ctx": 12288},
            "messages": [{"role": "user", "content": prompt}],
        },
        timeout=args.timeout,
    )
    content = resp.get("message", {}).get("content", "").strip()
    STAGING_ROOT.mkdir(parents=True, exist_ok=True)
    out_path = STAGING_ROOT / "brainstorm.md"
    out_path.write_text(content + "\n", encoding="utf-8")
    print(json.dumps({"model": args.model, "brainstorm": str(out_path)}, indent=2))
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Project Lamario Ollama Worker")
    parser.add_argument("--host", default=DEFAULT_HOST)
    parser.add_argument("--model", default=DEFAULT_MODEL)
    parser.add_argument("--timeout", type=int, default=300)
    sub = parser.add_subparsers(dest="cmd", required=True)

    sub.add_parser("health", help="Verify Ollama is reachable and the target model is installed")

    p_impl = sub.add_parser("implement", help="Generate a staged implementation draft for a LAM-XXX task")
    p_impl.add_argument("--task", required=True, help="Task ID, e.g. LAM-001")
    p_impl.add_argument("--context", nargs="*", default=[], help="Relative project files to include as context")
    p_impl.add_argument("--feedback", default="", help="Audit feedback from Antigravity for revision")

    sub.add_parser("brainstorm", help="Generate candidate ideas in AI_TEAM/staging/brainstorm.md")

    p_log = sub.add_parser("log", help="Append a message or working status to AI_TEAM/LIVE_CHAT.jsonl")
    p_log.add_argument("--speaker", required=True, choices=["Gemini", "Ollama", "System"])
    p_log.add_argument("--status", default="message", choices=["message", "working"])
    p_log.add_argument("--text", required=True)

    args = parser.parse_args()
    if args.cmd == "health":
        return cmd_health(args)
    if args.cmd == "implement":
        return cmd_implement(args)
    if args.cmd == "brainstorm":
        return cmd_brainstorm(args)
    if args.cmd == "log":
        _append_chat(args.speaker, args.text, status=args.status)
        return 0
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
