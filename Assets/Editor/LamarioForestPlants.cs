using System.Linq; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Takes garden and seaside plants out of the wood and puts what really comes up under spruces in their place: young fir, pine and wild shrubs.</summary>
public static class LamarioForestPlants
{
    [MenuItem("Tools/Lamario/Forest Plants Only")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var hills = Object.FindAnyObjectByType<HillScatter>(); var text = new StringBuilder();
        foreach (var l in hills.layers)
        {
            text.AppendLine($"{l.name}: every {l.spacing} m x {l.chance}, scale {l.minScale}-{l.maxScale}, shade {l.shade}, to {l.drawDistance} m, {l.plants.Length} kinds");
            if (l.name.Contains("ferns")) { int n = l.plants.Length; l.plants = l.plants.Where(p => !p.parts.Any(q => q.material != null && q.material.name.StartsWith("Fern_1"))).ToArray(); if (l.plants.Length < n) text.AppendLine("   flat fern taken out"); }
            if (l.name == "shrubs")
            {
                l.plants = Enumerable.Range(0, 5).Select(Seedling).ToArray(); l.minScale = 0.7f; l.maxScale = 1.5f; l.patchy = true; l.spacing = 7f; l.chance = 0.45f; l.drawDistance = 90f;
            }
            if (new[] { "mondo grass", "scan periwinkle", "pack2 rubble", "flowers" }.Contains(l.name)) { l.chance = 0f; text.AppendLine("   not of this wood"); }
        }
        // Placed by hand long ago: flat paper ferns and orange bricks. Switched off, not deleted.
        int off = 0; foreach (var r in Object.FindObjectsByType<MeshRenderer>()) if (r.sharedMaterial != null && (r.sharedMaterial.name == "Fern_1" || r.sharedMaterial.name == "Mossy_Brick")) { var top = r.transform; while (top.parent != null && !top.name.Contains("Fern_1") && !top.name.Contains("Mossy_Brick")) top = top.parent; if (top.parent == null) continue; while (top.parent.name.Contains("Fern_1") || top.parent.name.Contains("Mossy_Brick")) top = top.parent; top.gameObject.SetActive(false); off++; }
        text.AppendLine(off + " flat ferns and bricks switched off");
        foreach (var id in AssetDatabase.FindAssets("Rock_MossyForest t:Material")) { var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(id)); m.SetColor("_BaseColor", new Color(0.70f, 0.66f, 0.56f)); var look = m.GetVector("_Look"); look.y = 0.55f; m.SetVector("_Look", look); m.SetFloat("_Smoothness", Mathf.Min(m.GetFloat("_Smoothness"), 0.2f)); EditorUtility.SetDirty(m); text.AppendLine("darker " + m.name); }
        EditorUtility.SetDirty(hills); EditorSceneManager.MarkSceneDirty(hills.gameObject.scene); EditorSceneManager.SaveOpenScenes(); AssetDatabase.SaveAssets(); Debug.Log("LAMARIO: forest plants\n" + text);
    }

    /// <summary>A spruce of a few summers: whorls of real sprays round a thin stem, a couple of hundred triangles.</summary>
    static GrassField.Plant Seedling(int seed)
    {
        const string Folder = "Assets/Forest/Spruce/"; string path = Folder + "Spruce_Seedling.mat"; var like = AssetDatabase.LoadAssetAtPath<Material>(Folder + "Spruce_C_Leaf.mat"); var look = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (look == null) { look = new Material(like); AssetDatabase.CreateAsset(look, path); }
        look.CopyPropertiesFromMaterial(like); look.SetVector("_Crown", new Vector4(0.45f, 0.45f, 0.6f, 0f)); look.SetVector("_Wind", new Vector4(0.02f, 0.004f, 0f, 0f)); look.enableInstancing = true; EditorUtility.SetDirty(look);
        var dice = new System.Random(seed * 31 + 5); float B(float a, float b) => Mathf.Lerp(a, b, (float)dice.NextDouble());
        var p = new System.Collections.Generic.List<Vector3>(); var n = new System.Collections.Generic.List<Vector3>(); var u = new System.Collections.Generic.List<Vector2>(); var t = new System.Collections.Generic.List<int>();
        float high = B(0.45f, 1.05f), turn = B(0f, 6f); Vector3 Stem(float h) => new Vector3(Mathf.Sin(h * 3f + turn) * 0.02f, h, Mathf.Cos(h * 2.3f + turn) * 0.02f);
        for (int i = 0; i < 5; i++) for (int j = 0; j < 5; j++)
        {
            float h = -0.04f + (high + 0.02f) * i / 4f, a = j * 1.2566f; var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); p.Add(Stem(h) + o * Mathf.Lerp(0.011f, 0.003f, i / 4f)); n.Add(o); u.Add(new Vector2(0.125f, 0.04f));
            if (i < 4 && j < 4) { int k = i * 5 + j; t.AddRange(new[] { k, k + 5, k + 1, k + 1, k + 5, k + 6 }); }
        }
        void Spray(Vector3 o, Vector3 d, Vector3 up, float size)
        {
            d.Normalize(); var side = Vector3.Cross(d, up).normalized; int first = p.Count; float u0 = dice.Next(3) * 0.25f + 0.004f; var at = o - d * 0.07f * size;
            for (int i = 0; i < 3; i++) { var face = Vector3.Cross(side, d).normalized; if (face.y < 0f) face = -face; for (int j = 0; j < 2; j++) { p.Add(at + side * ((j - 0.5f) * 0.42f * size)); n.Add((face + d * 0.35f).normalized); u.Add(new Vector2(u0 + j * 0.242f, 0.002f + i * 0.248f)); } at += d * size * 0.5f; d = (d + Vector3.down * 0.20f).normalized; }
            for (int i = 0; i < 2; i++) { int k = first + i * 2; t.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 }); }
        }
        for (float h = B(0.05f, 0.12f); h < high - 0.06f; h += B(0.075f, 0.13f))
        {
            float q = h / high; int count = 4 + dice.Next(3); turn += 0.7f;
            for (int k = 0; k < count; k++) { float a = turn + k * 6.2832f / count + B(-0.25f, 0.25f), e = Mathf.Lerp(0.10f, 0.85f, q) + B(-0.15f, 0.15f); Spray(Stem(h), new Vector3(Mathf.Cos(a), e, Mathf.Sin(a)), new Vector3(B(-0.3f, 0.3f), 1f, B(-0.3f, 0.3f)), Mathf.Lerp(0.42f, 0.17f, q) * Mathf.Lerp(0.75f, 1.1f, high) * B(0.75f, 1.15f)); }
        }
        for (int k = 0; k < 3; k++) { float a = turn + k * 2.09f; Spray(Stem(high - 0.05f), new Vector3(Mathf.Cos(a) * 0.12f, 1f, Mathf.Sin(a) * 0.12f), new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), 0.20f); }
        path = Folder + "Seedling_" + seed + ".asset"; var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path); bool fresh = mesh == null; if (fresh) mesh = new Mesh(); else mesh.Clear();
        mesh.SetVertices(p); mesh.SetNormals(n); mesh.SetUVs(0, u); mesh.SetTriangles(t, 0); mesh.RecalculateTangents(); mesh.RecalculateBounds(); if (fresh) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
        return new GrassField.Plant { parts = new[] { new GrassField.Part { mesh = mesh, submesh = 0, material = look, local = Matrix4x4.identity } }, bendability = 1f, width = 0.7f };
    }
}
