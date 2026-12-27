using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Does every stone, log and stump touch the ground? Measures, for each one on the map, the air under it. Report: Logs/Seats.txt</summary>
public static class LamarioSeatAudit
{
    static readonly Dictionary<Mesh, Vector3[]> points = new Dictionary<Mesh, Vector3[]>();
    static Vector3[] Points(Mesh m)
    {
        if (points.TryGetValue(m, out var v)) return v;
        v = m.vertices; int step = Mathf.Max(1, v.Length / 1500); return points[m] = v.Where((p, i) => i % step == 0).ToArray();
    }
    /// <summary>touch: lowest point above the ground (negative = in it). open: share of the 12 directions around it in which the lower edge hangs higher than a fifth of its height.</summary>
    public static void Measure(List<(Mesh, Matrix4x4)> parts, out float touch, out float open, out float height, out Vector3 middle)
    {
        var min = Vector3.one * 1e9f; var max = -min; var all = new List<Vector3>();
        foreach (var (mesh, at) in parts) foreach (var p in Points(mesh)) { var w = at.MultiplyPoint3x4(p); all.Add(w); min = Vector3.Min(min, w); max = Vector3.Max(max, w); }
        middle = (min + max) * 0.5f; height = max.y - min.y; touch = 1e9f; var low = Enumerable.Repeat(1e9f, 12).ToArray();
        foreach (var w in all)
        {
            float gap = w.y - HillTerrain.SurfaceAt(w.x, w.z); touch = Mathf.Min(touch, gap);
            float dx = (w.x - middle.x) / Mathf.Max(max.x - min.x, 0.01f), dz = (w.z - middle.z) / Mathf.Max(max.z - min.z, 0.01f); if (dx * dx + dz * dz < 0.05f) continue;
            int s = Mathf.Clamp((int)((Mathf.Atan2(dz, dx) / (2f * Mathf.PI) + 0.5f) * 12f), 0, 11); low[s] = Mathf.Min(low[s], gap);
        }
        float limit = Mathf.Max(height * 0.2f, 0.04f); open = low.Count(g => g > limit && g < 1e8f) / 12f;
    }
    public static bool Solid(string n) { return new[] { "rock", "stone", "brick", "log", "stump", "boulder", "rubble" }.Any(k => n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0); }
    /// <summary>Lowers the solid things placed by hand that hang in the air or over an edge.</summary>
    public static void SeatPlaced()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); int n = 0; var done = new HashSet<GameObject>();
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>())
        {
            if (f.sharedMesh == null || f.name.StartsWith("Cliff_")) continue; var root = PrefabUtility.GetOutermostPrefabInstanceRoot(f.gameObject) ?? f.gameObject; if (!Solid(root.name) || !done.Add(root)) continue;
            for (int step = 0; step < 12; step++)
            {
                Measure(root.GetComponentsInChildren<MeshFilter>().Where(q => q.sharedMesh != null).Select(q => (q.sharedMesh, q.transform.localToWorldMatrix)).ToList(), out float touch, out float open, out float h, out _);
                if (touch <= -0.02f && open < 0.25f) break;
                root.transform.position += Vector3.down * Mathf.Max(touch + 0.03f, h * 0.05f); if (step == 0) n++;
            }
        }
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); EditorSceneManager.SaveOpenScenes(); Debug.Log("LAMARIO: lowered " + n);
    }
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var text = new StringBuilder(); var worst = new List<(float, string)>(); var sums = new SortedDictionary<string, int[]>();
        void Note(string kind, List<(Mesh, Matrix4x4)> parts)
        {
            if (parts.Count == 0) return; Measure(parts, out float touch, out float open, out float h, out var c);
            if (!sums.TryGetValue(kind, out var n)) sums[kind] = n = new int[3];
            n[0]++; if (touch > 0.01f) n[1]++; else if (open >= 0.25f) n[2]++;
            if (touch > 0.01f || open >= 0.25f) worst.Add((Mathf.Max(touch, 0f) * 10f + open * h, string.Format("{0} at {1:F1} {2:F2} {3:F1}  height {4:F2}  lowest point {5:F2} above ground, {6:P0} of its edge hangs", kind, c.x, c.y, c.z, h, touch, open)));
        }
        var done = new HashSet<GameObject>();
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>())
        {
            if (f.sharedMesh == null || f.GetComponent<MeshRenderer>() == null || f.name.StartsWith("Cliff_")) continue;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(f.gameObject) ?? f.gameObject; if (!Solid(root.name) || !done.Add(root)) continue;
            var lods = root.GetComponentInChildren<LODGroup>(); var use = lods != null ? lods.GetLODs()[0].renderers.Where(r => r != null).Select(r => r.GetComponent<MeshFilter>()) : root.GetComponentsInChildren<MeshFilter>();
            Note("placed: " + new string(root.name.TakeWhile(ch => ch != '(' && !char.IsDigit(ch)).ToArray()).Trim() + (root.transform.parent != null ? " / " + root.transform.parent.name : ""), use.Where(q => q != null && q.sharedMesh != null).Select(q => (q.sharedMesh, q.transform.localToWorldMatrix)).ToList());
        }
        var hills = UnityEngine.Object.FindAnyObjectByType<HillScatter>();
        for (int cz = -62; cz < 62; cz++) for (int cx = -62; cx < 62; cx++)
            foreach (var (layer, plant, at) in hills.Census(cx, cz)) if (Solid(layer.name) && plant != null) Note("scattered: " + layer.name, plant.parts.Where(p => p.mesh != null).Select(p => (p.mesh, at * p.local)).ToList());
        foreach (var s in sums) text.AppendLine(string.Format("{0}: {1} in all, {2} in the air, {3} hanging over", s.Key, s.Value[0], s.Value[1], s.Value[2]));
        text.AppendLine(); foreach (var w in worst.OrderByDescending(q => q.Item1).Take(60)) text.AppendLine(w.Item2);
        File.WriteAllText("Logs/Seats.txt", text.ToString()); Debug.Log("LAMARIO: seats measured");
    }
}
