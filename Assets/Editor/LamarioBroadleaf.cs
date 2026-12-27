using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine; using UnityEngine.Rendering;
/// <summary>Brings in the broadleaf trees and bushes grown by Tools/broadleaf (cut.py, twigs.py, trees.py). They take the names and places of the old
/// ones; kinds the forest did not have are added at the end. Menu: Tools > Lamario > Plant Broadleaf Trees.</summary>
public static class LamarioBroadleaf
{
    const string Pictures = "Assets/Forest/Broadleaf";
    static Texture2D Picture(string part)
    {
        string path = Pictures + "/" + part + ".png"; AssetDatabase.ImportAsset(path); var i = (TextureImporter)AssetImporter.GetAtPath(path); bool colour = part.EndsWith("Color") || part.EndsWith("Through");
        i.textureType = part.EndsWith("Normal") ? TextureImporterType.NormalMap : TextureImporterType.Default; i.sRGBTexture = colour; i.maxTextureSize = 2048; i.anisoLevel = 4; i.wrapMode = TextureWrapMode.Clamp;
        i.textureCompression = TextureImporterCompression.CompressedHQ; i.mipmapEnabled = true; i.streamingMipmaps = false; i.alphaIsTransparency = false; i.SaveAndReimport(); return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    [MenuItem("Tools/Lamario/Plant Broadleaf Trees")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>(FindObjectsInactive.Include); var report = new StringBuilder();
        var like = AssetDatabase.LoadAssetAtPath<Material>("Assets/Forest/Materials/Carpinus_Betulus_LeafA.mat"); var bark = AssetDatabase.LoadAssetAtPath<Material>("Assets/Forest/Trees/Bark_Maple.mat"); var sheets = new Dictionary<string, Texture2D[]>();
        var all = forest.species.ToList(); var byHand = new HashSet<int>(forest.placedKind ?? new int[0]);
        using var file = new BinaryReader(File.OpenRead("Tools/broadleaf/" + (Environment.GetCommandLineArgs().Contains("-oldTrees") ? "giants.bin" : "trees.bin"))); T[] Read<T>(int count) where T : struct { return MemoryMarshal.Cast<byte, T>(file.ReadBytes(count * Marshal.SizeOf<T>())).ToArray(); }
        string Word() { return Encoding.UTF8.GetString(file.ReadBytes(file.ReadInt32())); }
        for (int left = file.ReadInt32(); left > 0; left--)
        {
            string name = Word(), family = Word(); family = char.ToUpper(family[0]) + family.Substring(1); float height = file.ReadSingle(), crown = file.ReadSingle(), foot = file.ReadSingle(); file.ReadSingle(); var line = Read<Vector4>(file.ReadInt32());
            all.RemoveAll(k => k.name.Contains("_Fallen_"));      // always the last ones: no number in use changes
            int at = all.FindIndex(k => k.name == name); bool bush = name.StartsWith("Bush", StringComparison.Ordinal), dead = name.StartsWith("Dead", StringComparison.Ordinal);
            if (at < 0) { at = all.Count; all.Add(new FarForest.Species { name = name }); }
            var kind = all[at]; kind.tall = name.EndsWith("_Tall", StringComparison.Ordinal);
            // Trees placed by hand stand in the scene with the turn of their old model.
            var local = byHand.Contains(at) ? kind.lods[0].parts[0].local : Matrix4x4.identity; var back = local.inverse; if (byHand.Contains(at)) report.AppendLine(name + " keeps " + local.ToString("F2").Replace("\n", " / "));
            if (!sheets.TryGetValue(family, out var s)) sheets[family] = s = new[] { "_Color", "_Normal", "_Through", "_AO" }.Select(p => Picture(family + p)).ToArray();
            string path = Pictures + "/" + name + "_Leaf.mat"; var leaf = AssetDatabase.LoadAssetAtPath<Material>(path); if (leaf == null && !dead) { leaf = new Material(like); AssetDatabase.CreateAsset(leaf, path); }
            if (!dead)
            {
                leaf.CopyPropertiesFromMaterial(like); leaf.SetTexture("_BaseMap", s[0]); leaf.SetTexture("_BumpMap", s[1]); leaf.SetTexture("_TranslucencyMap", s[2]); leaf.SetTexture("_MetallicGlossMap", s[3]); leaf.SetTexture("_OcclusionMap", s[3]);
                leaf.SetColor("_BaseColor", new Color(0.80f, 0.80f, 0.86f)); leaf.SetFloat("_Cutoff", 0.40f); leaf.SetFloat("_Translucency", 0.34f); leaf.SetFloat("_Smoothness", 0.34f); leaf.SetFloat("_BumpScale", 0.9f); leaf.SetFloat("_OcclusionStrength", 0.7f);
                leaf.SetVector("_Wind", new Vector4(0.30f, 0.018f, 0f, 0f)); leaf.SetVector("_Look", new Vector4(0.85f, 0.86f, 0f, 1f)); leaf.SetVector("_Crown", new Vector4((height + foot) * 0.5f, crown * 1.1f, (height - foot) * 0.58f, 0f)); leaf.enableInstancing = true; EditorUtility.SetDirty(leaf);
            }
            kind.lods = new FarForest.Lod[4]; var box = new Bounds(); bool first = true;
            for (int l = 0; l < 4; l++)
            {
                var parts = new List<FarForest.Part>();
                for (int k = 0; k < 2; k++)
                {
                    int nv = file.ReadInt32(), nt = file.ReadInt32(); var v = Read<Vector3>(nv); var m = Read<Vector3>(nv); var u = Read<Vector2>(nv); var tri = Read<int>(nt * 3); if (nt == 0) continue;
                    for (int i = 0; i < tri.Length; i += 3) if (Vector3.Dot(Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]), m[tri[i]] + m[tri[i + 1]] + m[tri[i + 2]]) < 0f) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]);
                    if (byHand.Contains(at)) { for (int i = 0; i < nv; i++) { v[i] = back.MultiplyPoint3x4(v[i]); m[i] = back.MultiplyVector(m[i]).normalized; } if (back.determinant < 0f) for (int i = 0; i < tri.Length; i += 3) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]); }
                    var mesh = new Mesh { indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 }; mesh.vertices = v; mesh.normals = m; mesh.uv = u; mesh.triangles = tri; mesh.RecalculateTangents(); mesh.RecalculateBounds();
                    mesh = LamarioTrees.Store(mesh, "Grown_" + name + "_" + l + (k == 0 ? "_Wood" : "_Leaves"));
                    parts.Insert(0, new FarForest.Part { mesh = mesh, material = k == 0 ? bark : leaf, local = local });
                }
                kind.lods[l] = new FarForest.Lod { parts = parts.ToArray(), maxDistance = (bush ? new[] { 6f, 18f, 45f, 90f } : kind.tall || name.Contains("_Old_") || name.Contains("_Fallen_") ? new[] { 13f, 32f, 70f, 125f } : new[] { 8f, 28f, 65f, 125f })[l] };
                if (l == 1) foreach (var p in parts) LamarioTrees.Grow(ref box, ref first, p);
            }
            kind.radius = Mathf.Max(box.extents.x + Mathf.Abs(box.center.x), box.extents.z + Mathf.Abs(box.center.z)) + (bush ? 0.3f : 1f); kind.crownHeight = height * 0.55f; kind.trunk = LamarioTrees.Trunk(kind);
            kind.weight = bush || name.Contains("_Old_") || name.Contains("_Fallen_") ? 0f : dead ? 0.16f : name.StartsWith("Hornbeam", StringComparison.Ordinal) ? 1.15f : name.StartsWith("Alnus", StringComparison.Ordinal) ? 1.05f : kind.weight;
            report.AppendLine(name + " trunk " + kind.trunk + LamarioTrees.Bark(kind));
            // The grower knows its stem better than any measuring can find it.
            for (int i = 0; line.Length > 1 && i < 12; i++)
            {
                float y = i == 0 ? 0.3f : kind.stemTop * i / 11f; int j = Array.FindIndex(line, q => q.y >= y); if (j < 1) { kind.stem[i] = new Vector4(kind.stem[i - 1].x, kind.stem[i - 1].y, 0f, 0f); continue; }
                var q0 = Vector4.Lerp(line[j - 1], line[j], Mathf.InverseLerp(line[j - 1].y, line[j].y, y)); kind.stem[i] = new Vector4(q0.x, q0.z, q0.w * (i == 0 ? 1.15f : 1f), 0f);
            }
            LamarioTrees.Photograph(kind, box);
        }
        forest.species = all.ToArray(); EditorUtility.SetDirty(forest); EditorSceneManager.MarkSceneDirty(forest.gameObject.scene); AssetDatabase.SaveAssets(); EditorSceneManager.SaveOpenScenes(); Debug.Log("LAMARIO: broadleaf trees planted " + all.Count + "\n" + report);
    }
}
