using System; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine; using UnityEngine.Rendering;
/// <summary>Brings in the spruces grown by Tools/conifers/trees.py, with needle sprays modelled and photographed in Blender by Tools/conifers/spray.py. They take the
/// names and places of the old firs. Menu: Tools > Lamario > Plant Spruces.</summary>
public static class LamarioConifers
{
    const string Pictures = "Assets/Forest/Spruce";
    public static bool Grown(FarForest.Species kind) { return kind.name.StartsWith("Fir", StringComparison.Ordinal) && kind.lods[0].parts.Any(p => p.material != null && p.material.name.StartsWith("Spruce", StringComparison.Ordinal)); }

    static Texture2D Picture(string part, bool colour, string sheet = "Spruce")
    {
        string path = Pictures + "/" + sheet + "_" + part + ".png"; AssetDatabase.ImportAsset(path); var i = (TextureImporter)AssetImporter.GetAtPath(path);
        i.textureType = part == "Normal" ? TextureImporterType.NormalMap : TextureImporterType.Default; i.sRGBTexture = colour; i.maxTextureSize = 4096; i.anisoLevel = 4; i.wrapMode = TextureWrapMode.Clamp;
        i.textureCompression = TextureImporterCompression.CompressedHQ; i.mipmapEnabled = true; i.streamingMipmaps = false; i.alphaIsTransparency = false; if (part == "Color") { i.mipMapsPreserveCoverage = false; }
        i.SaveAndReimport(); return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    [MenuItem("Tools/Lamario/Plant Spruces")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>(FindObjectsInactive.Include); var report = new StringBuilder();
        var like = AssetDatabase.LoadAssetAtPath<Material>("Assets/Scans/fir_sapling_medium/fir_sapling_medium_twigs.mat"); var bark = AssetDatabase.LoadAssetAtPath<Material>("Assets/Forest/Trees/Bark_Maple.mat");
        Texture2D c = Picture("Color", true), n = Picture("Normal", false), t = Picture("Through", true), s = Picture("Smooth", false), o = Picture("AO", false);
        Texture2D c1 = Picture("Color", true, "Shoot"), n1 = Picture("Normal", false, "Shoot"), t1 = Picture("Through", true, "Shoot"), s1 = Picture("Smooth", false, "Shoot"), o1 = Picture("AO", false, "Shoot");
        using var file = new BinaryReader(File.OpenRead("Tools/conifers/trees.bin")); T[] Read<T>(int count) where T : struct { return MemoryMarshal.Cast<byte, T>(file.ReadBytes(count * Marshal.SizeOf<T>())).ToArray(); }
        for (int left = file.ReadInt32(); left > 0; left--)
        {
            string name = Encoding.UTF8.GetString(file.ReadBytes(file.ReadInt32())); float height = file.ReadSingle(), crown = file.ReadSingle(), foot = file.ReadSingle(); file.ReadSingle(); var kind = forest.species.First(k => k.name == name);
            string path = Pictures + "/Spruce_" + name.Substring(4) + "_Leaf.mat"; var leaf = AssetDatabase.LoadAssetAtPath<Material>(path); if (leaf == null) { leaf = new Material(like); AssetDatabase.CreateAsset(leaf, path); }
            leaf.CopyPropertiesFromMaterial(like); leaf.SetTexture("_BaseMap", c); leaf.SetTexture("_BumpMap", n); leaf.SetTexture("_TranslucencyMap", t); leaf.SetTexture("_MetallicGlossMap", s); leaf.SetTexture("_OcclusionMap", o);
            leaf.SetColor("_BaseColor", Color.white); leaf.SetFloat("_Cutoff", 0.42f); leaf.SetFloat("_Translucency", 0.05f); leaf.SetFloat("_Smoothness", 0.22f); leaf.SetFloat("_BumpScale", 0.8f); leaf.SetFloat("_OcclusionStrength", 0.6f);
            leaf.SetVector("_Wind", new Vector4(0.30f, 0.004f, 0f, 0f)); leaf.SetVector("_Look", new Vector4(0.45f, 0.95f, -1f, 0.95f)); leaf.SetVector("_Crown", new Vector4((height + foot) * 0.5f, crown, (height - foot) * 0.55f, 0f)); leaf.enableInstancing = true; EditorUtility.SetDirty(leaf);
            // Whole branches seen from further off: finer than a pixel, so neither glossy nor as light as a single spray.
            path = Pictures + "/Spruce_" + name.Substring(4) + "_LeafFar.mat"; var far = AssetDatabase.LoadAssetAtPath<Material>(path); if (far == null) { far = new Material(leaf); AssetDatabase.CreateAsset(far, path); }
            far.CopyPropertiesFromMaterial(leaf); far.SetFloat("_Smoothness", 0.05f); far.SetFloat("_Cutoff", 0.32f); far.SetVector("_Look", new Vector4(0.45f, 0.95f, -1f, 0.95f)); far.enableInstancing = true; EditorUtility.SetDirty(far);
            leaf.SetTexture("_BaseMap", c1); leaf.SetTexture("_BumpMap", n1); leaf.SetTexture("_TranslucencyMap", t1); leaf.SetTexture("_MetallicGlossMap", s1); leaf.SetTexture("_OcclusionMap", o1); leaf.SetFloat("_Cutoff", 0.38f); leaf.SetFloat("_Smoothness", 0.30f);
            kind.lods = new FarForest.Lod[4]; var box = new Bounds(); bool first = true;
            for (int l = 0; l < 4; l++)
            {
                var parts = new FarForest.Part[2];
                for (int k = 0; k < 2; k++)
                {
                    int nv = file.ReadInt32(), nt = file.ReadInt32(); var v = Read<Vector3>(nv); var m = Read<Vector3>(nv); var u = Read<Vector2>(nv); var tri = Read<int>(nt * 3);
                    if (k == 0) for (int i = 0; i < tri.Length; i += 3) if (Vector3.Dot(Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]), m[tri[i]] + m[tri[i + 1]] + m[tri[i + 2]]) < 0f) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]);
                    if (k == 1) for (int i = 0; i < tri.Length; i += 3) if (Vector3.Dot(Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]), m[tri[i]]) < 0f) (tri[i + 1], tri[i + 2]) = (tri[i + 2], tri[i + 1]);
                    var mesh = new Mesh { indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 }; mesh.vertices = v; mesh.normals = m; mesh.uv = u; mesh.triangles = tri; mesh.RecalculateTangents(); mesh.RecalculateBounds();
                    mesh = LamarioTrees.Store(mesh, "Spruce_" + name.Substring(4) + "_" + l + (k == 0 ? "_Wood" : "_Needles"));
                    parts[1 - k] = new FarForest.Part { mesh = mesh, material = k == 0 ? bark : l > 1 ? far : leaf, local = Matrix4x4.identity };
                }
                kind.lods[l] = new FarForest.Lod { parts = parts, maxDistance = (kind.tall ? new[] { 18f, 46f, 90f, 150f } : new[] { 11f, 34f, 70f, 140f })[l] };
                if (l == 1) foreach (var p in parts) LamarioTrees.Grow(ref box, ref first, p);
            }
            kind.radius = Mathf.Max(box.extents.x, box.extents.z) + 1f; kind.crownHeight = kind.tall ? height * 0.68f : height * 0.5f; kind.trunk = LamarioTrees.Trunk(kind);
            report.AppendLine(name + " trunk " + kind.trunk + LamarioTrees.Bark(kind)); LamarioTrees.Photograph(kind, box);
        }
        EditorUtility.SetDirty(forest); EditorSceneManager.MarkSceneDirty(forest.gameObject.scene); AssetDatabase.SaveAssets(); EditorSceneManager.SaveOpenScenes(); Debug.Log("LAMARIO: spruces planted\n" + report);
    }
}
