# PROJECT LAMARIO — AI TEAM RULES & WORKFLOW

## 1. Mission & Shared Directories

Project Lamario (`Unity 6000.6.12f1`, Universal Render Pipeline `17.6.0`) runs on a **2-AI Autonomous System**: **Antigravity** + **Ollama (`gemma4:26b`)**.

- **Unity Project Root (Read/Write with Safety Rules):** `C:\Users\schum\Lamario`
- **External Asset & Model Library (STRICTLY READ-ONLY):** `D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)`
  - **NEVER** modify, rename, move, or delete any file in this directory, and never duplicate the entire folder into `Assets/`.

---

## 2. Team Roster & Responsibilities

| Agent | Role | Responsibilities | Output Locations |
| :--- | :--- | :--- | :--- |
| **Antigravity** | Lead Architect, Idea Generator, Independent Auditor & Coordinator | Generates ideas, decomposes tasks, dispatches `gemma4:26b`, ruthlessly audits every line of staged code, fixes/rejects hallucinations, runs Unity batchmode compile checks, and maintains `AI_TEAM/`. | `Assets/`, `AI_TEAM/`, `Docs/` |
| **Ollama (`gemma4:26b`)** | Local Junior Worker | Runs locally via `AI_TEAM/tools/ollama_worker.py` (`http://127.0.0.1:11434`). Produces initial C# drafts and raw brainstorms **strictly inside `AI_TEAM/staging/`**. | `AI_TEAM/staging/` only |

---

## 3. Mandatory Pre-Work Protocol

Before starting any run, read:
1. `AI_TEAM/TEAM_RULES.md`
2. `AI_TEAM/PROJECT_STATUS.md`
3. `AI_TEAM/AGENT_STATUS.md`
4. `AI_TEAM/ACTIVE_TASKS.md`
5. `AI_TEAM/TASK_QUEUE.md`
6. `AI_TEAM/BUG_REPORTS.md`

---

## 4. Standard Task Schema (`LAM-XXX`)

Every task in `TASK_QUEUE.md`, `ACTIVE_TASKS.md`, and `COMPLETED_TASKS.md` MUST include:
- **Task ID:** `LAM-XXX`
- **Description:** Clear, scoped objective
- **Priority:** `P0-Critical` | `P1-High` | `P2-Medium` | `P3-Low`
- **Assigned Agent:** `Ollama` | `Antigravity`
- **Status:** `Queued` | `In Progress` | `In Review` | `Needs Fixes` | `Validating` | `Completed` | `Blocked`
- **Files Affected:** Exact workspace-relative file paths
- **Dependencies:** Prerequisite `LAM-XXX` / `BUG-XXX` IDs, or `None`
- **Completion Criteria:** Verifiable conditions for done
- **Testing Results:** Exact commands/checks executed and observed outcome (never fabricated)

---

## 5. Quality Control Pipeline (Worker -> Auditor -> Unity Compile)

1. **Draft (`In Progress` -> `In Review`):** `ollama_worker.py` runs `gemma4:26b` and writes staged files to `AI_TEAM/staging/<LAM-XXX>/`.
2. **Audit (`In Review` -> `Needs Fixes` or `Validating`):** Antigravity inspects every line for hallucinated APIs, null-safety, GC allocations, and Unity lifecycle bugs. Defects go in `BUG_REPORTS.md`.
3. **Corrections & Apply:** Antigravity either feeds `--feedback` back to `gemma4:26b` or fixes and applies the clean files into `Assets/`.
4. **Validation (`Validating` -> `Completed`):** Antigravity runs Unity batchmode compilation when Unity isn't open and verifies zero errors in `Logs/BatchValidate.log`.
5. **Documentation:** Move task to `COMPLETED_TASKS.md` and update `PROJECT_STATUS.md`, `CHANGE_LOG.md`, and `NEXT_STEPS.md`.

---

## 6. Project Safety & Git Rules

- **Never** let `gemma4:26b` write directly to `Assets/` or `ProjectSettings/`.
- **Never** modify or delete files in `D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)`.
- **Never** automatically delete `.unity`, `.prefab`, `.cs`, `.mat`, `.fbx`, or `ProjectSettings/*`.
- **Never** modify `Packages/manifest.json` or project-wide Unity settings without explicit user approval.
- **Never** run destructive Git commands or commit `Library/`, `Temp/`, `Logs/`, `Obj/`, `Build/`, or `UserSettings/`.
