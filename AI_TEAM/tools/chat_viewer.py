"""Zero-dependency live chat viewer for Gemini (Antigravity) & Ollama (gemma4:26b).

Reads AI_TEAM/LIVE_CHAT.jsonl and serves a clean auto-updating web UI at
http://127.0.0.1:8765.
"""

from __future__ import annotations

import json
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

CHAT_FILE = Path(r"C:\Users\schum\Lamario\AI_TEAM\LIVE_CHAT.jsonl")
HOST = "127.0.0.1"
PORT = 8765

HTML_PAGE = """<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>Lamario — Gemini & Ollama Live Chat</title>
<style>
  * { box-sizing: border-box; }
  body { margin: 0; font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif; background: #0f1117; color: #e6edf3; display: flex; flex-direction: column; height: 100vh; }
  header { padding: 14px 20px; background: #161b22; border-bottom: 1px solid #30363d; display: flex; align-items: center; justify-content: space-between; }
  h1 { margin: 0; font-size: 16px; font-weight: 600; }
  #status { font-size: 13px; padding: 5px 12px; border-radius: 999px; background: #21262d; color: #8b949e; border: 1px solid #30363d; }
  #status.active { background: #1f2d3d; color: #79c0ff; border-color: #388bfd; }
  #feed { flex: 1; overflow-y: auto; padding: 20px; display: flex; flex-direction: column; gap: 12px; max-width: 900px; width: 100%; margin: 0 auto; }
  .msg { padding: 12px 16px; border-radius: 12px; background: #161b22; border: 1px solid #30363d; line-height: 1.5; white-space: pre-wrap; word-wrap: break-word; }
  .msg.Gemini { border-left: 4px solid #58a6ff; }
  .msg.Ollama { border-left: 4px solid #3fb950; }
  .msg.System { border-left: 4px solid #8b949e; opacity: 0.85; }
  .meta { font-size: 12px; font-weight: 600; margin-bottom: 6px; display: flex; justify-content: space-between; }
  .Gemini .speaker { color: #58a6ff; }
  .Ollama .speaker { color: #3fb950; }
  .System .speaker { color: #8b949e; }
  .time { color: #6e7681; font-weight: 400; }
  .empty { text-align: center; color: #6e7681; margin-top: 60px; font-size: 14px; }
</style>
</head>
<body>
<header>
  <h1>Lamario — Gemini &amp; Ollama Live Chat</h1>
  <div id="status">Idle — waiting for next message</div>
</header>
<div id="feed"><div class="empty">No messages yet. Start Ollama and turn on Lamario Autonomous Coordinator.</div></div>
<script>
let lastCount = -1;
async function poll() {
  try {
    const res = await fetch('/events', { cache: 'no-store' });
    const data = await res.json();
    const statusEl = document.getElementById('status');
    if (data.active_status) {
      statusEl.textContent = data.active_status;
      statusEl.className = 'active';
    } else {
      statusEl.textContent = 'Idle — waiting for next message';
      statusEl.className = '';
    }
    if (data.messages.length !== lastCount) {
      lastCount = data.messages.length;
      const feed = document.getElementById('feed');
      if (data.messages.length === 0) return;
      feed.innerHTML = '';
      for (const m of data.messages) {
        const div = document.createElement('div');
        div.className = 'msg ' + (m.speaker || 'System');
        const meta = document.createElement('div');
        meta.className = 'meta';
        const sp = document.createElement('span');
        sp.className = 'speaker';
        sp.textContent = 'Said by ' + (m.speaker || 'System');
        const tm = document.createElement('span');
        tm.className = 'time';
        tm.textContent = m.ts || '';
        meta.appendChild(sp);
        meta.appendChild(tm);
        const body = document.createElement('div');
        body.textContent = m.text || '';
        div.appendChild(meta);
        div.appendChild(body);
        feed.appendChild(div);
      }
      feed.scrollTop = feed.scrollHeight;
    }
  } catch (e) {}
}
poll();
setInterval(poll, 1500);
</script>
</body>
</html>
"""


def _read_events() -> dict:
    messages = []
    active_status = ""
    if CHAT_FILE.exists():
        for line in CHAT_FILE.read_text(encoding="utf-8", errors="replace").splitlines():
            line = line.strip()
            if not line:
                continue
            try:
                item = json.loads(line)
            except json.JSONDecodeError:
                continue
            if item.get("status") == "working":
                active_status = item.get("text", "")
            else:
                active_status = ""
                messages.append(item)
    return {"active_status": active_status, "messages": messages[-200:]}


class Handler(BaseHTTPRequestHandler):
    def do_GET(self) -> None:
        if self.path == "/events":
            body = json.dumps(_read_events()).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
        else:
            body = HTML_PAGE.encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

    def log_message(self, format: str, *args) -> None:
        return


def main() -> None:
    url = f"http://{HOST}:{PORT}"
    try:
        server = ThreadingHTTPServer((HOST, PORT), Handler)
    except OSError:
        webbrowser.open(url)
        return
    print(f"Lamario Live Chat Viewer running at {url} (Ctrl+C to stop)")
    webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
