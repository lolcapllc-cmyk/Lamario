# PROJECT LAMARIO — BUG REPORTS

Independent findings from Claude audits, Antigravity validations, and ChatGPT diagnostics.  
Do **not** delete resolved entries—mark them `Resolved` with verification notes.

---

## Baseline Environment Observations (2026-12-13)

- `Logs/Editor.log` (tail 120 lines at setup time) showed **0** compile errors or C# exceptions.
- No automated Unity Test Framework assembly (`Assets/Tests/`) or `com.unity.test-framework` package is currently configured in `Packages/manifest.json`.
- Git is installed (`2.56.1.2`) but not yet initialized in `C:\Users\schum\Lamario` (currently only `.plastic` is present).

---

## Open Bugs

### BUG-001 — `gemma4:26b` Staged Draft Defects in `LamarioIntegrityValidator.cs` (`LAM-001`)
- **Bug ID:** `BUG-001`
- **Related Task:** `LAM-001`
- **Severity:** `High`
- **Status:** `Resolved`
- **Found By:** `Antigravity`
- **Assigned To:** `Antigravity`
- **Affected Files:** `AI_TEAM/staging/LAM-001/files/Assets/Editor/LamarioIntegrityValidator.cs`, `Assets/Editor/LamarioIntegrityValidator.cs`
- **Evidence / Reproduction:**
  1. Line 27: `[MenuItem("Tools > Lamario > Validate Project Integrity")]` uses ` > ` instead of `/` (Unity requires forward slashes).
  2. Line 88: `Path.Combine(Application.dataPath.Replace("Assets", ""), folder.Replace("Assets", ""))` produces `"/Forest"` because the second argument starts with `/`, causing `Directory.Exists` to always return `false`.
  3. Lines 70–79: `OpenScene(..., OpenSceneMode.Additive)` + `CloseScene(..., true)` throws or closes the active scene if `GrassScene.unity` is already open or is the only scene in batchmode.
  4. Lines 100–106: Missing `try/finally` around `PrefabUtility.LoadPrefabContents` / `UnloadPrefabContents`.
  5. Lines 187–238: `CheckPhysicsExpectations` runs recursively on all child GameObjects and all prefab folders instead of only prefab roots in `Assets/Forest/Prefabs` and `Assets/Forest/Pack2/Prefabs`, causing false positives.
- **Recommended Fix:** Fix all 5 issues during Antigravity audit before applying to `Assets/Editor/LamarioIntegrityValidator.cs`.
- **Verification:** Fixed in `Assets/Editor/LamarioIntegrityValidator.cs`. Unity batchmode compile check (`-batchmode -quit`) exited with code `0` and 0 `error CS` / exceptions in `Logs/BatchValidate.log`.

### Template
```markdown
### BUG-XXX — Short Title
- **Bug ID:** `BUG-XXX`
- **Related Task:** `LAM-XXX` (or `Baseline Audit`)
- **Severity:** `Critical` | `High` | `Medium` | `Low`
- **Status:** `Open` | `In Progress` | `Fixed - Pending Review` | `Resolved` | `Won't Fix`
- **Found By:** `Claude` | `Antigravity` | `ChatGPT` | `User`
- **Assigned To:** `ChatGPT` | `Antigravity` | `Unassigned`
- **Affected Files:** `Assets/...`
- **Evidence / Reproduction:** Exact file, line range, and failure mechanism.
- **Recommended Fix:** Minimal safe fix direction.
- **Verification:** Actual test/compile result after fix.
```
