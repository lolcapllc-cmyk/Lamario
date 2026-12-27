using System.Collections.Generic; using System.IO; using System.Linq; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Do neighbouring pieces of ground agree where they meet? Compares normals and water data of corners that share a place.</summary>
public static class LamarioSeamAudit
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var seen = new Dictionary<Vector3Int, (Vector3 n, Vector4 w, string who)>(); var text = new StringBuilder(); int shared = 0, bad = 0, wet = 0; float worst = 0f;
        var list = new List<(float, string)>();
        foreach (var r in Object.FindObjectsByType<MeshRenderer>().Where(r => r.sharedMaterial != null && r.sharedMaterial.shader.name.Contains("Ground")))
        {
            var mesh = r.GetComponent<MeshFilter>().sharedMesh; var v = mesh.vertices; var n = mesh.normals; var u = new List<Vector4>(); mesh.GetUVs(0, u); var m = r.localToWorldMatrix; text.AppendLine(r.name + " " + r.bounds + " " + v.Length + " uv0 " + u.Count);
            for (int i = 0; i < v.Length; i++)
            {
                var p = m.MultiplyPoint3x4(v[i]); var key = Vector3Int.RoundToInt(p * 50f); var normal = m.MultiplyVector(n[i]).normalized; var water = u.Count > i ? u[i] : Vector4.zero;
                if (!seen.TryGetValue(key, out var o)) { seen[key] = (normal, water, r.name); continue; }
                shared++; float a = Vector3.Angle(normal, o.n), w = (water - o.w).magnitude; worst = Mathf.Max(worst, a); if (a > 2f || w > 0.3f) { if (a > 2f) bad++; if (w > 0.3f) wet++; list.Add((a + w * 10f, r.name + "/" + o.who + " " + p + " angle " + a.ToString("F1") + " water " + water + " " + o.w)); }
            }
        }
        foreach (var r in Object.FindObjectsByType<MeshRenderer>())
        {
            if (!r.bounds.Contains(new Vector3(-309.8f, r.bounds.center.y, 723.9f)) || r.bounds.size.x < 8f) continue; var mesh = r.GetComponent<MeshFilter>().sharedMesh; var v = mesh.vertices; var n = mesh.normals; var t = mesh.triangles; var m = r.localToWorldMatrix;
            for (int i = 0; i < t.Length; i += 3) { var a = m.MultiplyPoint3x4(v[t[i]]); var b = m.MultiplyPoint3x4(v[t[i + 1]]); var c = m.MultiplyPoint3x4(v[t[i + 2]]); var g = (a + b + c) / 3f; if (Mathf.Abs(g.x + 309.8f) < 1.6f && Mathf.Abs(g.z - 723.9f) < 1.6f) text.AppendLine("NEAR " + r.name + " " + r.sharedMaterial.name + " " + a + b + c + " n " + n[t[i]] + n[t[i + 1]] + n[t[i + 2]]); }
        }
        text.AppendLine("shared " + shared + ", normals differ " + bad + ", water differs " + wet + ", worst angle " + worst); foreach (var l in list.OrderByDescending(l => l.Item1).Take(25)) text.AppendLine(l.Item2);
        File.WriteAllText("Logs/Seams.txt", text.ToString()); Debug.Log("LAMARIO seams written");
    }
}
