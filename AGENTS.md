# PROJECT LAMARIO — AGENT INSTRUCTIONS (`AGENTS.md`)

This repository is the **Lamario** Unity project (`Unity 6000.6.12f1`, Universal Render Pipeline `17.6.0`).
Development is powered by a **2-AI autonomous system**: **Antigravity** (Lead Architect, Idea Generator, Independent Auditor & Coordinator) + **Ollama `gemma4:26b`** (Local Worker).

## Shared Directories

- **Project Root (Read/Write):** `C:\Users\schum\Lamario`
- **External Asset Library (STRICTLY READ-ONLY):** `D:\Downloads\3D Assets & Models\Environment & Vegetation`
  - Inspect and copy/import assets into `Assets/` inside Lamario only when needed.
  - **NEVER** modify, rename, move, or delete anything inside `D:\Downloads\3D Assets & Models\Environment & Vegetation`, and never duplicate the entire folder into `Assets/`.

## Mandatory Pre-Work Protocol

Before starting ANY work, read these files in `AI_TEAM/`:
1. `AI_TEAM/TEAM_RULES.md`
2. `AI_TEAM/PROJECT_STATUS.md`
3. `AI_TEAM/AGENT_STATUS.md`
4. `AI_TEAM/ACTIVE_TASKS.md`
5. `AI_TEAM/TASK_QUEUE.md`
6. `AI_TEAM/BUG_REPORTS.md`

## Role Assignments

- **Antigravity (Lead Architect, Auditor & Coordinator):**
  - Generate and evaluate new ideas (`AI_TEAM/IDEAS.md`), decompose work into small `LAM-XXX` tasks (`AI_TEAM/TASK_QUEUE.md`), and drive the local `gemma4:26b` worker (`AI_TEAM/tools/ollama_worker.py`).
  - **Strictly audit** every file staged by `gemma4:26b` in `AI_TEAM/staging/` before anything is copied to `Assets/`. Never trust local-model code without line-by-line review and Unity compile validation.
  - Log defects in `AI_TEAM/BUG_REPORTS.md`, apply verified fixes, run Unity batchmode compile checks, and maintain `AI_TEAM/`.
  - Activate `.agents/skills/lamario-coordinator/SKILL.md` on coordination and scheduled autonomous runs.
- **Ollama (`gemma4:26b` — Local Worker via `AI_TEAM/tools/ollama_worker.py`):**
  - Generates staged C# drafts, refactors, and raw brainstorms strictly inside `AI_TEAM/staging/`.
  - Never writes directly to `Assets/` or `ProjectSettings/`.

## Safety & Quality Control Rules

- **Never** let `gemma4:26b` output touch `Assets/` without Antigravity's audit and Unity compile verification.
- **Never** automatically delete `.unity`, `.prefab`, `.cs`, `.mat`, `.fbx`, or `ProjectSettings/*` files.
- **Never** modify `Packages/manifest.json` or project-wide Unity settings without explicit user approval.
- **Never** run destructive Git commands (`git reset --hard`, `git clean -fd`, force-push) or commit `Library/`, `Temp/`, `Logs/`, `Obj/`, `Build/`, or `UserSettings/`.
- **Never** claim compilation or tests passed without actually running them after your final edit.
