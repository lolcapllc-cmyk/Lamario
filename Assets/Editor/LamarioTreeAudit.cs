using System.Collections.Generic; using System.IO; using System.Linq; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Which trees stand in rock, or reach into it? Those places are taken off the map (FarForest.banned). Report: Logs/Trees.txt</summary>
public static class LamarioTreeAudit
{
    [MenuItem("Tools/Lamario/Clear Trees Out Of Rock")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var forest = Object.FindAnyObjectByType<FarForest>(); var text = new StringBuilder(); int before = 0; var out_ = new HashSet<int>(forest.banned ?? new int[0]); int known = out_.Count;
        var rocks = new HashSet<Collider>(); var made = new List<Collider>();
        foreach (var f in Object.FindObjectsByType<MeshFilter>())
        {
            if (f.sharedMesh == null || f.GetComponent<MeshRenderer>() == null) continue; string n = f.name + "/" + (f.transform.parent != null ? f.transform.parent.name : ""); if (!n.StartsWith("Cliff_") && !new[] { "rock", "stone", "boulder", "cliff" }.Any(k => n.ToLowerInvariant().Contains(k))) continue;
            var c = f.GetComponent<MeshCollider>(); if (c == null || c.convex || !c.enabled) { c = f.gameObject.AddComponent<MeshCollider>(); c.sharedMesh = f.sharedMesh; made.Add(c); } rocks.Add(c);
        }
        Physics.SyncTransforms(); var hit = new Collider[64]; int inTrunk = 0, inCrown = 0;
        forest.EachStem((cell, m, kind) =>
        {
            before++; var k = forest.species[kind]; float s = m.lossyScale.y; Vector3 foot = m.MultiplyPoint3x4(new Vector3(k.trunk.x, 0f, k.trunk.y));
            bool Touch(float a, float b, float r) { int n = Physics.OverlapCapsuleNonAlloc(foot + Vector3.up * a, foot + Vector3.up * b, r, hit, ~0, QueryTriggerInteraction.Ignore); for (int i = 0; i < n; i++) if (rocks.Contains(hit[i])) return true; return false; }
            float stem = k.trunk.z * s; if (Touch(0.1f, 9f, stem + 0.55f)) { inTrunk++; out_.Add(cell); text.AppendLine(k.name + " trunk " + foot); }
            else if (!k.tall && Touch(1.6f, 4.5f * s, k.radius * s * 0.45f) || k.tall && Touch(k.crownHeight * s * 0.6f, k.crownHeight * s * 1.3f, k.radius * s * 0.45f)) { inCrown++; out_.Add(cell); text.AppendLine(k.name + " crown " + foot); }
        });
        foreach (var c in made) Object.DestroyImmediate(c);
        var at = new List<Vector2>(); forest.EachStem((cell, m, kind) => { if (!out_.Contains(cell)) { var k = forest.species[kind]; var p = m.MultiplyPoint3x4(new Vector3(k.trunk.x, 0f, k.trunk.y)); at.Add(new Vector2(p.x, p.z)); } });
        var grid = at.ToLookup(p => (Mathf.FloorToInt(p.x / 4f), Mathf.FloorToInt(p.y / 4f))); float nearest = 99f; foreach (var p in at) for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) foreach (var q in grid[(Mathf.FloorToInt(p.x / 4f) + a, Mathf.FloorToInt(p.y / 4f) + b)]) if (q != p) nearest = Mathf.Min(nearest, (p - q).magnitude);
        forest.banned = out_.OrderBy(c => c).ToArray(); EditorUtility.SetDirty(forest); EditorSceneManager.MarkSceneDirty(forest.gameObject.scene); EditorSceneManager.SaveOpenScenes(); File.WriteAllText("Logs/Trees.txt", text.ToString());
        Debug.Log($"LAMARIO: {before} trees, {rocks.Count} rocks; {inTrunk} trunks and {inCrown} crowns in rock taken away ({known} known before); closest two trunks {nearest:F2} m");
    }
}
