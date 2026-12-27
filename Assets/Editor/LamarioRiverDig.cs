using System; using System.IO; using System.Collections.Generic; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Gives every river the bed its plan asks for where the shaped land left it too high (the bed then stands above the water and the river looks dry).
/// Moves only the ground corners concerned, in the meshes that are there. Safe to run again: a bed that is deep enough is left alone.</summary>
public static class LamarioRiverDig
{
    const int N = 2001;
    [MenuItem("Tools/Lamario/Dig Dry River Beds")]
    public static void Run()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity");
        const string path = "Assets/Ground/Resources/LamarioHeight.bytes";
        var bytes = File.ReadAllBytes(path); HillTerrain.Reload(); GroundSurface.Reset();
        var moved = new HashSet<int>(); var seen = new HashSet<int>(); float deepest = 0f;
        for (int j = 2; j < N - 2; j++) for (int i = 2; i < N - 2; i++)
        {
            float x = i - 1000, z = j - 1000, e = Waterways.RiverEdge(x, z);
            if (e > 0f || Waterways.LakeEdge(x, z) < 0f || !Waterways.Surface(x, z, out float level, out _, out _)) continue;
            // As deep as a river this wide is, shelving from the bank; pools and gravel humps of a few metres, always under water.
            float want = Depth(x, z, -e), now = HillTerrain.HeightAt(x, z);
            float hump = (Mathf.PerlinNoise(x * 0.07f + 3f, z * 0.07f + 9f) - 0.5f) * 0.8f + (Mathf.PerlinNoise(x * 0.19f, z * 0.19f + 40f) - 0.5f) * 0.4f;
            float bed = level - want * (1f + hump * 0.55f);
            if (now <= level - want * 0.55f) continue;
            deepest = Mathf.Max(deepest, now - bed); int k = j * N + i; moved.Add(k);
            int v = Mathf.Clamp(Mathf.RoundToInt((bed + 90f) / 220f * 65535f), 0, 65535); bytes[k * 2] = (byte)v; bytes[k * 2 + 1] = (byte)(v >> 8);
        }
        // The banks of the two outlets shelve down to the water; next to a bed dug deeper they would stand like a wall.
        foreach (var r in Waterways.Rivers)
        {
            if (!r.name.EndsWith("Outlet") || r.name[0] != 'N' && r.name[0] != 'S') continue;
            for (int p = 0; p < r.path.Length; p++) for (int b = -34; b <= 34; b++) for (int a = -34; a <= 34; a++)
            {
                int i = Mathf.RoundToInt(r.path[p].x) + 1000 + a, j = Mathf.RoundToInt(r.path[p].z) + 1000 + b; if (i < 2 || j < 2 || i > N - 3 || j > N - 3 || !seen.Add(j * N + i)) continue;
                float x = i - 1000, z = j - 1000, e = Waterways.RiverEdge(x, z); if (e < 0f || e > 16f || HillTerrain.RockAt(x, z) < 8f || Waterways.LakeEdge(x, z) < 4f || !Waterways.Surface(x, z, out float level, out _, out _)) continue;
                float wave = Mathf.PerlinNoise(x * 0.06f + 21f, z * 0.06f + 33f), top = level + 0.05f + e * Mathf.Lerp(0.07f, 0.24f, wave) + e * e * 0.018f, now = HillTerrain.HeightAt(x, z);
                if (now <= top + 0.02f) continue; moved.Add(j * N + i); int v = Mathf.Clamp(Mathf.RoundToInt((top + 90f) / 220f * 65535f), 0, 65535); bytes[(j * N + i) * 2] = (byte)v; bytes[(j * N + i) * 2 + 1] = (byte)(v >> 8);
            }
        }
        File.WriteAllBytes(path, bytes); AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport); HillTerrain.Reload(); GroundSurface.Reset();
        bool Near(float x, float z) { int i = Mathf.RoundToInt(x) + 1000, j = Mathf.RoundToInt(z) + 1000; for (int b = -2; b <= 2; b++) for (int a = -2; a <= 2; a++) if (moved.Contains((j + b) * N + i + a)) return true; return false; }
        int meshes = 0, corners = 0;
        foreach (var root in new[] { "ForestTerrain", "Ground" })
        {
            var go = GameObject.Find(root); if (go == null) continue;
            foreach (var f in go.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = f.sharedMesh; if (m == null || !AssetDatabase.GetAssetPath(m).Contains("Generated/Terrain")) continue;
                var v = m.vertices; var n = m.normals; bool any = false;
                for (int k = 0; k < v.Length; k++)
                {
                    var w = f.transform.TransformPoint(v[k]); if (!Near(w.x, w.z)) continue;
                    float y = HillTerrain.HeightAt(w.x, w.z); if (Mathf.Abs(y - w.y) < 0.001f) continue;
                    w.y = y; v[k] = f.transform.InverseTransformPoint(w); n[k] = HillTerrain.NormalAt(w.x, w.z); any = true; corners++;
                }
                if (!any) continue;
                m.vertices = v; m.normals = n; m.RecalculateBounds(); EditorUtility.SetDirty(m); meshes++;
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("LAMARIO: dug " + moved.Count + " m2 of river bed, up to " + deepest.ToString("F2") + " m, in " + meshes + " ground pieces (" + corners + " corners)");
    }

    static float Depth(float x, float z, float inside)
    {
        float half = 6f, best = float.MaxValue;
        foreach (var r in Waterways.Rivers) for (int i = 0; i < r.path.Length; i += 2) { float d = (r.path[i].x - x) * (r.path[i].x - x) + (r.path[i].z - z) * (r.path[i].z - z); if (d < best) { best = d; half = r.half[i]; } }
        float u = Mathf.Clamp01(inside / half); return (0.45f + half * 0.13f) * (1f - (1f - u) * (1f - u));
    }
}
