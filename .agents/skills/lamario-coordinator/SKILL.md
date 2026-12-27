---
name: lamario-coordinator
description: >-
  Autonomous lead architect, auditor, and Ollama (gemma4:26b) orchestrator for Project Lamario.
  Use when running scheduled background ticks, generating ideas, dispatching tasks to Ollama,
  auditing Ollama's staged code, or running Unity compile validation.
---

# Lamario Autonomous Coordinator & Auditor Runbook

Follow this exact checklist on every run:

## 1. Read State First
Log status to the live viewer:
`python AI_TEAM/tools/ollama_worker.py log --speaker Gemini --status working --text "Gemini is checking AI_TEAM and staged work..."`
Read `AI_TEAM/TEAM_RULES.md`, `PROJECT_STATUS.md`, `AGENT_STATUS.md`, `ACTIVE_TASKS.md`, `TASK_QUEUE.md`, and `BUG_REPORTS.md`.

## 2. Check Ollama Health
Run:
`python AI_TEAM/tools/ollama_worker.py health`
If Ollama is not running (`exit != 0`), record that in `AI_TEAM/AGENT_STATUS.md` and proceed with Antigravity-only maintenance/auditing without failing.

## 3. Audit Any Staged Ollama Drafts (`AI_TEAM/staging/`)
If `AI_TEAM/staging/<TASK_ID>/` has unreviewed drafts:
1. Read `draft.md` and every file in `files/`.
2. **Audit ruthlessly** (assume `gemma4:26b` may hallucinate Unity APIs, miss null checks, allocate per-frame GC, or break URP `17.6.0` / Unity `6000.6.12f1` conventions).
3. If the draft has major flaws: log them in `BUG_REPORTS.md` and either run `python AI_TEAM/tools/ollama_worker.py implement --task <TASK_ID> --feedback "..."` or fix cleanly yourself.
4. Once clean, apply verified files to `Assets/...`, then run Unity batchmode compile validation (if Unity is not already open):
   - Check Unity isn't running: `Get-Process -Name "*Unity*"`
   - Run: `"C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe" -batchmode -quit -projectPath "C:\Users\schum\Lamario" -logFile "C:\Users\schum\Lamario\Logs\BatchValidate.log"`
   - Check `Logs/BatchValidate.log` for `error CS` or exceptions.
5. Move validated tasks to `AI_TEAM/COMPLETED_TASKS.md`, clear `ACTIVE_TASKS.md`, and log in `AI_TEAM/CHANGE_LOG.md`.

## 4. Dispatch Next Task & Generate Ideas
1. Pick the highest-priority `Queued` task in `TASK_QUEUE.md`, claim it in `ACTIVE_TASKS.md`, and run:
   `python AI_TEAM/tools/ollama_worker.py implement --task <TASK_ID> --context <relevant_files...>`
2. If `TASK_QUEUE.md` is empty, inspect existing scripts (`Assets/Scripts/World/`, `Assets/Editor/`, `Assets/Shaders/`) or run `python AI_TEAM/tools/ollama_worker.py brainstorm`, filter out bad ideas, and add worthwhile `IDEA-XXX` / `LAM-XXX` items.

## 5. Hard Safety Boundaries
- **NEVER** modify or delete anything in `D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)`.
- **NEVER** delete `.unity`, `.prefab`, `.cs`, `.mat`, `.fbx`, or `ProjectSettings/*`.
- **NEVER** modify `Packages/manifest.json` or project-wide Unity settings without user approval.
- **NEVER** run destructive Git commands.

## 6. Update Status Before Ending
Update `AI_TEAM/PROJECT_STATUS.md`, `AI_TEAM/AGENT_STATUS.md`, `AI_TEAM/CHANGE_LOG.md`, and `AI_TEAM/NEXT_STEPS.md`.
