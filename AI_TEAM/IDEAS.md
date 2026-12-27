# PROJECT LAMARIO — IDEAS & IMPROVEMENT PROPOSALS

Structured backlog of gameplay mechanics, visual upgrades, tooling, and technical debt proposals.  
Agents must **not** implement large or settings-changing proposals without moving an approved, scoped task into `TASK_QUEUE.md`.

---

### IDEA-001 — Read-Only Scene & Prefab Integrity Validator
- **Idea ID:** `IDEA-001`
- **Category:** `Tooling / QA`
- **Proposed By:** `Antigravity`
- **Status:** `Queued` (`LAM-001`)
- **Rationale:** With multiple agents editing C# scripts and editor tools, a one-click (and batchmode-callable) validator that detects missing script references, broken shader/material links, and missing physics components catches regressions before Play Mode.
- **Affected Systems:** `Assets/Editor/`, `GrassScene.unity`, `Assets/Forest`, `Assets/Meadow`, `Assets/Grass`, `Assets/Weather`
- **Estimated Effort:** `Small`

---

### IDEA-002 — Initialize Git Alongside Unity SmartMerge (`UnityYAMLMerge`)
- **Idea ID:** `IDEA-002`
- **Category:** `Version Control / Safety`
- **Proposed By:** `Antigravity`
- **Status:** `Proposed` (Awaiting user approval for `git init`)
- **Rationale:** `.gitignore` is now prepared, and Git (`2.56.1.2`) is installed, while `.plastic/` is also present. Initializing a local Git repo (after user review) enables safe per-agent feature branches/worktrees and clean rollback diffs without touching `Library/` or `Temp/`.
- **Affected Systems:** `.gitignore`, `.git/` (proposed)
- **Estimated Effort:** `Small`

---

### IDEA-003 — Add Unity EditMode Test Assembly (`com.unity.test-framework`)
- **Idea ID:** `IDEA-003`
- **Category:** `Testing / Reliability`
- **Proposed By:** `Antigravity`
- **Status:** `Proposed` (Requires user approval to modify `Packages/manifest.json`)
- **Rationale:** `Footprint.cs`, `HillTerrain.cs`, `GroundSurface.cs`, and `Waterways.cs` contain pure math and spatial queries ideal for fast EditMode unit tests. Per `TEAM_RULES.md`, package dependency changes require user approval first.
- **Affected Systems:** `Packages/manifest.json`, `Assets/Tests/EditMode/`
- **Estimated Effort:** `Medium`

---

### Template
```markdown
### IDEA-XXX — Short Title
- **Idea ID:** `IDEA-XXX`
- **Category:** `Gameplay` | `Rendering` | `Physics` | `Audio` | `UI` | `Performance` | `Tooling / QA`
- **Proposed By:** `Claude` | `ChatGPT` | `Antigravity` | `User`
- **Status:** `Proposed` | `Approved` | `Queued` | `Rejected`
- **Rationale:** Why this matters for Lamario and what problem/opportunity it addresses.
- **Affected Systems:** Relevant scripts, scenes, shaders, or assets.
- **Estimated Effort:** `Small` | `Medium` | `Large`
```
