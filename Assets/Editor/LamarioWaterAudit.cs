using System; using System.IO; using System.Threading.Tasks; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Compares, metre by metre, where the river plan says there is water with the ground that is really there and the water meshes in the scene. Writes Logs/Water/*.raw (2001 x 2001 floats).</summary>
public static class LamarioWaterAudit
{
    const int N = 2001;
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); Directory.CreateDirectory("Logs/Water");
        var edge = new float[N * N]; var level = new float[N * N]; var ground = new float[N * N]; var mesh = new float[N * N];
        HillTerrain.HeightAt(0, 0); Waterways.Edge(0, 0); GroundSurface.Height(0, 0);
        for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
        {
            float x = i - 1000, z = j - 1000; int k = j * N + i; mesh[k] = float.NaN;
            edge[k] = Mathf.Min(Waterways.Edge(x, z), 999f); ground[k] = HillTerrain.HeightAt(x, z);
            level[k] = edge[k] < 12f && Waterways.Surface(x, z, out float l, out _, out _) ? l : float.NaN;
        }
        var text = new StringBuilder();
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>())
        {
            var r = f.GetComponent<MeshRenderer>(); if (r == null || r.sharedMaterial == null || r.sharedMaterial.shader.name != "Lamario/StreamWater" || f.sharedMesh == null) continue;
            var v = f.sharedMesh.vertices; var t = f.sharedMesh.triangles; var m = f.transform.localToWorldMatrix; text.AppendLine(f.name + " " + r.bounds.min + " " + r.bounds.max + " " + v.Length + " active " + (r.enabled && f.gameObject.activeInHierarchy));
            for (int k = 0; k < v.Length; k++) v[k] = m.MultiplyPoint3x4(v[k]);
            for (int k = 0; k < t.Length; k += 3)
            {
                Vector3 a = v[t[k]], b = v[t[k + 1]], c = v[t[k + 2]]; float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z); if (Mathf.Abs(det) < 1e-7f) continue;
                for (int z = Mathf.CeilToInt(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - 1e-3f); z <= Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + 1e-3f; z++) for (int x = Mathf.CeilToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - 1e-3f); x <= Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + 1e-3f; x++)
                {
                    if (x < -1000 || z < -1000 || x > 1000 || z > 1000) continue;
                    float p = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / det, q = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / det; if (p < -1e-3f || q < -1e-3f || p + q > 1.001f) continue;
                    float y = p * a.y + q * b.y + (1 - p - q) * c.y; int at = (z + 1000) * N + x + 1000; mesh[at] = float.IsNaN(mesh[at]) ? y : Mathf.Max(mesh[at], y);
                }
            }
        }
        void Save(string n, float[] a) { var b = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, b, 0, b.Length); File.WriteAllBytes("Logs/Water/" + n + ".raw", b); }
        Save("edge", edge); Save("level", level); Save("ground", ground); Save("mesh", mesh); File.WriteAllText("Logs/Water/meshes.txt", text.ToString());
        var rivers = new StringBuilder(); foreach (var r in Waterways.Rivers) for (int i = 0; i < r.path.Length; i += 2) rivers.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0},{1:F1},{2:F2},{3:F1},{4:F1}", r.name, r.path[i].x, r.path[i].y, r.path[i].z, r.half[i]));
        File.WriteAllText("Logs/Water/rivers.csv", rivers.ToString()); Debug.Log("LAMARIO: water audit written");
    }
}
