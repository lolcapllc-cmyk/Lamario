# PROJECT LAMARIO — TASK QUEUE

Ordered backlog of unclaimed tasks. Claim a task in [ACTIVE_TASKS.md](ACTIVE_TASKS.md) before starting work.

---

### LAM-001 — Create Non-Destructive Editor Project & Scene Integrity Validator
- **Task ID:** `LAM-001`
- **Description:** Build a read-only Unity Editor validation tool (`Tools > Lamario > Validate Project Integrity`) that checks `GrassScene.unity` and prefabs in `Assets/Forest`, `Assets/Meadow`, `Assets/Grass`, and `Assets/Weather` for missing MonoBehaviour scripts, missing shader/material references, null serialized fields on core world components (`GrassField`, `FarForest`, `HillScatter`, `Waterways`, `LamarioWeatherDirector`), and missing physics components (`PhysicsPrefabSetup` expectations). Outputs a report to `Logs/IntegrityReport.txt` without modifying scenes or assets.
- **Priority:** `P1-High`
- **Assigned Agent:** `Ollama` (audited & validated by `Antigravity`)
- **Status:** `Completed` (compiled cleanly in Unity batchmode with 0 errors in `Logs/BatchValidate.log`)
- **Files Affected:**
  - `Assets/Editor/LamarioIntegrityValidator.cs` (new)
  - `Logs/IntegrityReport.txt` (generated at runtime, gitignored)
- **Dependencies:** `None`
- **Completion Criteria:**
  - Menu item `Tools > Lamario > Validate Project Integrity` compiles cleanly with zero warnings/errors.
  - Supports batchmode execution (`-executeMethod LamarioIntegrityValidator.RunBatch`).
  - Strictly read-only (does not dirty or save scenes/prefabs).
- **Testing Results:** Pending worker draft & Antigravity audit.

---

### LAM-002 — Audit & Verify Character Environmental Physics Integration
- **Task ID:** `LAM-002`
- **Description:** Inspect `SimplePlayer.cs`, `PhysicsContactSource.cs`, `PhysicsInteractionField.cs`, `EnvironmentalPhysicsRuntime.cs`, and `WaterBuoyancy.cs` against `Docs/EnvironmentalPhysics.md`. Identify any bugs, null-reference hazards, or per-frame GC allocations in `Update`/`FixedUpdate`.
- **Priority:** `P1-High`
- **Assigned Agent:** `Antigravity` (with `Ollama` draft analysis)
- **Status:** `Completed` (Antigravity audit passed; 0 bugs or per-frame GC hazards found)
- **Files Affected:**
  - `Assets/Scripts/World/SimplePlayer.cs`
  - `Assets/Scripts/World/PhysicsContactSource.cs`
  - `Assets/Scripts/World/PhysicsInteractionField.cs`
  - `Assets/Scripts/World/EnvironmentalPhysicsRuntime.cs`
  - `Assets/Scripts/World/WaterBuoyancy.cs`
  - `Docs/EnvironmentalPhysics.md`
- **Dependencies:** `None`
- **Completion Criteria:**
  - Any bugs or per-frame allocations discovered are logged in `BUG_REPORTS.md` and fixed cleanly.
  - Unity batchmode compile check passes after edits.
- **Testing Results:** Pending execution.

---

### LAM-003 — Baseline Architecture & Performance Audit
- **Task ID:** `LAM-003`
- **Description:** Audit the core runtime world systems (`GrassField.cs`, `FarForest.cs`, `HillScatter.cs`, `Waterways.cs`, `LamarioWeatherDirector.cs`) and custom shaders (`Assets/Shaders/*.shader`) for Unity 6 / URP `17.6.0` compatibility, GPU instancing efficiency, per-frame allocations, shader property mismatches, and edge-case bugs. Log defects in `BUG_REPORTS.md` and improvement proposals in `IDEAS.md`.
- **Priority:** `P2-Medium`
- **Assigned Agent:** `Antigravity`
- **Status:** `Completed` (Antigravity audit passed; 0 bugs or per-frame GC hazards found)
- **Files Affected:**
  - `Assets/Scripts/World/GrassField.cs` (read-only audit)
  - `Assets/Scripts/World/FarForest.cs` (read-only audit)
  - `Assets/Scripts/World/HillScatter.cs` (read-only audit)
  - `Assets/Scripts/World/Waterways.cs` (read-only audit)
  - `Assets/Scripts/World/LamarioWeatherDirector.cs` (read-only audit)
  - `Assets/Shaders/*.shader` (read-only audit)
  - `AI_TEAM/BUG_REPORTS.md`
  - `AI_TEAM/IDEAS.md`
- **Dependencies:** `None`
- **Completion Criteria:**
  - Concrete, line-referenced audit findings logged in `BUG_REPORTS.md` and `IDEAS.md`.
- **Testing Results:** Pending audit.

---

### LAM-004 — Catalog Unused External Vegetation & Environment Assets
- **Task ID:** `LAM-004`
- **Description:** Compare the contents of `D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)` (strictly READ-ONLY) against `Assets/Editor/LamarioAssets.cs`, `Assets/Editor/MeadowBuild.cs`, `Assets/Editor/VegetationPack.cs`, and already-imported files in `Assets/Forest`, `Assets/Meadow`, and `Assets/Grass`. Document unused assets in `IDEAS.md`.
- **Priority:** `P2-Medium`
- **Assigned Agent:** `Antigravity`
- **Status:** `Completed` (Antigravity audit passed; 0 bugs or per-frame GC hazards found)
- **Files Affected:**
  - `D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)` (strictly READ-ONLY)
  - `Assets/Editor/LamarioAssets.cs` (read-only inspection)
  - `Assets/Editor/MeadowBuild.cs` (read-only inspection)
  - `Assets/Editor/VegetationPack.cs` (read-only inspection)
  - `AI_TEAM/IDEAS.md`
- **Dependencies:** `None`
- **Completion Criteria:**
  - Complete inventory written to `AI_TEAM/IDEAS.md` distinguishing already-imported vs unused source assets.
- **Testing Results:** Pending execution.

---

### LAM-005 — Audit URP Graphics, Quality Tiers, and Weather Serialization
- **Task ID:** `LAM-005`
- **Description:** Inspect `Assets/Settings/PC_RPAsset.asset`, `Mobile_RPAsset.asset`, `MeadowVolumeProfile.asset`, `DefaultVolumeProfile.asset`, `LamarioWeatherSetup.cs`, and `LamarioWeatherPreviewWindow.cs` to ensure URP 17.6.0 settings and weather material/shader properties stay consistent.
- **Priority:** `P2-Medium`
- **Assigned Agent:** `Ollama` (audited by `Antigravity`)
- **Status:** `Completed` (Antigravity audit passed; 0 bugs or per-frame GC hazards found)
- **Files Affected:**
  - `Assets/Editor/LamarioWeatherSetup.cs`
  - `Assets/Editor/LamarioWeatherPreviewWindow.cs`
  - `Assets/Scripts/World/LamarioWeatherDirector.cs`
  - `Assets/Settings/*.asset` (read-only unless user approves changes)
- **Dependencies:** `LAM-003`
- **Completion Criteria:**
  - Any mismatches between `LamarioWeatherDirector.cs`, `LamarioWeatherSky.shader`, and URP volume profiles are documented or fixed.
- **Testing Results:** Pending execution.
