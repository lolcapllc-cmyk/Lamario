using System.Collections.Generic; using System.Threading.Tasks; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Works out where grass grows and how tall, and puts the meadow in the scene.</summary>
public static class LamarioMeadowBake
{
    const string Folder = "Assets/Meadow/Blades";
    [MenuItem("Tools/Lamario/Bake Meadow")]
    public static void Run()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); Bake(); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); EditorSceneManager.SaveOpenScenes(); AssetDatabase.SaveAssets();
        Debug.Log("LAMARIO: meadow baked");
    }
    static Texture2D Leaf(string part)
    {
        string path = "Assets/Meadow/Undergrowth/Leaves_" + part + ".png"; AssetDatabase.ImportAsset(path); var i = (TextureImporter)AssetImporter.GetAtPath(path); bool colour = part == "Color";
        i.sRGBTexture = colour; i.maxTextureSize = 4096; i.anisoLevel = 6; i.wrapMode = TextureWrapMode.Clamp; i.textureCompression = TextureImporterCompression.CompressedHQ; i.mipmapEnabled = true; i.streamingMipmaps = false; i.alphaIsTransparency = false;
        i.mipMapsPreserveCoverage = colour; i.alphaTestReferenceValue = 0.4f; i.SaveAndReimport(); return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
    static readonly Dictionary<Mesh, Vector3[]> corners = new Dictionary<Mesh, Vector3[]>();
    static float Smooth(float a, float b, float x) { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x)); }
    public static void Bake()
    {
        const int G = 2001, T = 4000; HillTerrain.HeightAt(0, 0); Waterways.Edge(0, 0); GroundSurface.Reset();
        var h = new float[G * G]; var gb = new byte[G * G * 2];
        for (int j = 0; j < G; j++) for (int i = 0; i < G; i++) { float y = GroundSurface.Height(Mathf.Clamp(i - 1000f, -999.9f, 999.9f), Mathf.Clamp(j - 1000f, -999.9f, 999.9f)); h[j * G + i] = y; int v = Mathf.Clamp(Mathf.RoundToInt((y + 90f) / 220f * 65535f), 0, 65535); gb[(j * G + i) * 2] = (byte)v; gb[(j * G + i) * 2 + 1] = (byte)(v >> 8); }
        // Water distance once per metre, on all threads (the plan is only read).
        var edge = new float[G * G]; Parallel.For(0, G, j => { for (int i = 0; i < G; i++) edge[j * G + i] = Waterways.Edge(i - 1000f, j - 1000f); });
        float At(float[] a, float x, float z) { float u = Mathf.Clamp(x + 1000f, 0, G - 1.001f), v = Mathf.Clamp(z + 1000f, 0, G - 1.001f); int i = (int)u, j = (int)v, k = j * G + i; u -= i; v -= j; float p = a[k] + (a[k + 1] - a[k]) * u, q = a[k + G] + (a[k + G + 1] - a[k + G]) * u; return p + (q - p) * v; }
        var grow = new float[T * T]; var even = new float[T * T]; var wood = new float[T * T];
        for (int j = 0; j < T; j++) for (int i = 0; i < T; i++)
        {
            float x = (i + 0.5f) * 0.5f - 1000f, z = (j + 0.5f) * 0.5f - 1000f; float e = At(edge, x, z); if (e < -0.4f) continue; float bar = e < 9f ? Waterways.Beach(x, z) : 0f, turf = Smooth(0.4f, -0.8f, bar);
            float y = At(h, x, z), gx = (At(h, x + 1f, z) - At(h, x - 1f, z)) * 0.5f, gz = (At(h, x, z + 1f) - At(h, x, z - 1f)) * 0.5f, up = 1f / Mathf.Sqrt(1f + gx * gx + gz * gz);
            float n1 = Mathf.PerlinNoise(x * 0.021f + 71f, z * 0.021f + 13f), n2 = Mathf.PerlinNoise(x * 0.083f + 5f, z * 0.083f + 47f), n3 = Mathf.PerlinNoise(x * 0.31f + 25f, z * 0.31f + 9f), n4 = Mathf.PerlinNoise(x * 1.1f + 2f, z * 1.1f + 77f);
            // Knee-high in the open, waving between ankle and hip; short on dry knolls, long where water is near.
            float tall = 0.33f + 0.34f * (n1 - 0.35f) + 0.30f * (n2 - 0.5f) + 0.20f * (n3 - 0.5f) + 0.12f * (n4 - 0.5f) + 0.16f * Smooth(16f, 3f, e);
            tall = Mathf.Clamp(tall, 0.15f, 0.72f);
            // Paths of deer: narrow winding lines where it is trodden down.
            float way = Mathf.Abs(Mathf.PerlinNoise(x * 0.0125f + 300f, z * 0.0125f + 120f) - 0.5f) * 80f / 1.6f * 1.0f, trod = Smooth(0.35f, 1.1f, way + (n4 - 0.5f) * 0.5f); tall *= Mathf.Lerp(0.28f, 1f, trod);
            // Under trees only loose colonies of thin, short grass.
            float cover = LamarioWorldData.Cover(x, z), shade = Smooth(0.10f, 0.50f, cover + (n3 - 0.5f) * 0.55f + (n4 - 0.5f) * 0.35f), colony = Smooth(0.55f, 0.72f, n2 * 0.55f + n3 * 0.45f);
            tall = Mathf.Lerp(tall, tall * Mathf.Max(0.50f * colony * Smooth(0.9f, 0.4f, cover), 0.30f * Smooth(0.52f, 0.70f, n3 * 0.5f + n4 * 0.5f) * Smooth(0.9f, 0.4f, cover)), shade);
            float under = Mathf.Clamp01(0.30f + 0.9f * (n1 * 0.4f + n2 * 0.6f - 0.35f) + 0.35f * (n3 - 0.5f) + 0.2f * Smooth(14f, 3f, e)) * Smooth(0.12f, 0.42f, cover + (n3 - 0.5f) * 0.25f) * Mathf.Lerp(0.15f, 1f, trod);
            // Ferns and tall herbs crowd the damp bank of a wood.
            under = Mathf.Max(under, Smooth(11f, 4f, e) * Smooth(0.42f, 0.58f, n2 * 0.6f + n3 * 0.4f) * Smooth(0.04f, 0.22f, cover) * 0.95f);
            under *= Smooth(0.8f, 2.2f, e + (n3 - 0.5f)) * Smooth(1.2f, 3f, y + 42f) * Smooth(0.60f, 0.72f, up) * Smooth(1.0f, 3f, HillTerrain.RockAt(x, z)); 
            // In the open: thickets of bramble, dock and bracken, a few strides wide, with loose edges.
            float thicket = Smooth(0.50f, 0.70f, Mathf.PerlinNoise(x * 0.055f + 401f, z * 0.055f + 87f) * 0.72f + n3 * 0.28f) * Smooth(0.30f, 0.12f, cover) * Smooth(3f, 6f, e) * Smooth(1.2f, 3f, y + 42f) * Smooth(0.68f, 0.78f, up) * Smooth(1.0f, 3f, HillTerrain.RockAt(x, z));
            under = Mathf.Max(under, thicket * 0.75f); tall *= 1f - 0.45f * thicket; wood[j * T + i] = under < 0.10f ? 0f : under;
            // The bank: pebbles first, then blades between them, then the sward. The line wanders.
            tall += 0.26f * turf * Smooth(1.8f, 0.2f, e) * Smooth(0.35f, 0.6f, n3);       // sedge stands with its feet in the water
            tall *= Smooth(0.9f, 2.5f, e - bar + (n3 - 0.5f) * 1.2f);
            tall *= Smooth(0.7f, 2.3f, y + 42f + (n2 - 0.5f) * 1.2f);
            tall *= Smooth(0.66f, 0.80f, up + (n3 - 0.5f) * 0.06f) * Smooth(1.0f, 3.5f, HillTerrain.RockAt(x, z) + n3);
            // Old grassland is never smooth: tussock mounds, mole hills, and on slopes the little steps that creeping soil and sheep make.
            // Metres above the smooth land, never below it, so nothing that lies there ever floats.
            float on = Smooth(0.45f, 0.20f, cover) * Smooth(1.5f, 4f, e) * Smooth(1.2f, 3f, y + 42f) * Smooth(0.60f, 0.72f, up) * Smooth(1.0f, 3.5f, HillTerrain.RockAt(x, z));
            if (on > 0f)
            {
                float b = Mathf.PerlinNoise(x * 0.31f + 41f, z * 0.31f + 7f), step = Mathf.Repeat(y * 1.15f + b * 1.6f + n4 * 0.35f, 1f), tread = Smooth(0f, 0.75f, step) * Smooth(1f, 0.80f, step);
                even[j * T + i] = on * (0.10f * Smooth(0.42f, 0.80f, Mathf.PerlinNoise(x * 0.83f + 3f, z * 0.83f + 19f)) + 0.085f * b * b + 0.065f * tread * Smooth(0.98f, 0.93f, up));
            }
            grow[j * T + i] = tall < 0.03f ? 0f : tall;
        }
        // Nothing grows through logs, stones and trunks.
        void Clear(float x, float z, float r) { int a = Mathf.CeilToInt(r * 2f + 1f), ci = Mathf.RoundToInt((x + 1000f) * 2f), cj = Mathf.RoundToInt((z + 1000f) * 2f); for (int j = Mathf.Max(0, cj - a); j <= Mathf.Min(T - 1, cj + a); j++) for (int i = Mathf.Max(0, ci - a); i <= Mathf.Min(T - 1, ci + a); i++) { float d = Mathf.Sqrt((i - ci) * (i - ci) + (j - cj) * (j - cj)) * 0.5f; float m = Smooth(r * 0.75f, r + 0.35f, d); grow[j * T + i] *= m; wood[j * T + i] *= m; even[j * T + i] *= m; } }
        var field = Object.FindAnyObjectByType<GrassField>(); if (field != null && field.solids != null) foreach (var s in field.solids) Clear(s.x, s.y, s.z);
        // The very shape of everything solid that lies on the ground: whatever of it is less than half a metre up.
        var spots = new HashSet<long>(); void Shape(IEnumerable<(Mesh, Matrix4x4)> parts)
        {
            foreach (var (mesh, at) in parts) { if (mesh == null) continue; if (!corners.TryGetValue(mesh, out var v)) { v = mesh.vertices; int step = Mathf.Max(1, v.Length / 500); var few = new List<Vector3>(); for (int i = 0; i < v.Length; i += step) few.Add(v[i]); corners[mesh] = v = few.ToArray(); }
                foreach (var c in v) { var w = at.MultiplyPoint3x4(c); if (Mathf.Abs(w.x) > 998f || Mathf.Abs(w.z) > 998f) continue; float up = w.y - At(h, w.x, w.z); if (up > -0.25f && up < 0.5f) spots.Add(((long)Mathf.RoundToInt(w.x * 4f + 4000f) << 20) | (uint)Mathf.RoundToInt(w.z * 4f + 4000f)); } }
        }
        foreach (var f in Object.FindObjectsByType<MeshFilter>()) if (f.GetComponent<MeshRenderer>() != null && !f.name.StartsWith("Cliff_") && LamarioSeatAudit.Solid(f.transform.root.name + "/" + (f.transform.parent != null ? f.transform.parent.name : "") + "/" + f.name)) Shape(new[] { (f.sharedMesh, f.transform.localToWorldMatrix) });
        var hills = Object.FindAnyObjectByType<HillScatter>(); if (hills != null) for (int cz = -62; cz < 62; cz++) for (int cx = -62; cx < 62; cx++) foreach (var (layer, plant, at) in hills.Census(cx, cz)) if (LamarioSeatAudit.Solid(layer.name) && plant != null) foreach (var part in plant.parts) Shape(new[] { (part.mesh, at * part.local) });
        var wood_ = Object.FindAnyObjectByType<FarForest>(); if (wood_ != null) foreach (var (at, kind) in wood_.Fallen()) Shape(new[] { (kind.lods[0].parts[0].mesh, at * kind.lods[0].parts[0].local) });
        foreach (long s in spots) Clear((s >> 20) * 0.25f - 1000f, (s & 0xFFFFF) * 0.25f - 1000f, 0.10f);
        var stones = Object.FindAnyObjectByType<RiverStones>(); int big = 0; if (stones != null) for (int cz = -249; cz < 249; cz++) for (int cx = -249; cx < 249; cx++) { float mx = cx * 4f + 2f, mz = cz * 4f + 2f; foreach (var s in stones.Big(cx, cz)) if (s.z > 0.07f) { Clear(s.x, s.y, s.z * 0.9f); big++; } }
        Debug.Log("LAMARIO: no grass in " + spots.Count + " places under stones and logs, " + big + " loose stones");
        // How near the next trunk is: the ground is dark and full of leaves there.
        var foot = new float[T * T]; var forest = Object.FindAnyObjectByType<FarForest>(); int stems = 0;
        if (forest != null) forest.EachStem((cell, m, sort) =>
        {
            if (cell >= FarForest.Young) return;      // a bush keeps no bare circle
            var s = forest.species[sort]; var c = m.MultiplyPoint3x4(new Vector3(s.trunk.x, 0f, s.trunk.y)); float r = s.trunk.z * m.lossyScale.y; stems++;
            int ci = Mathf.RoundToInt((c.x + 1000f) * 2f), cj = Mathf.RoundToInt((c.z + 1000f) * 2f);
            for (int j = Mathf.Max(0, cj - 8); j <= Mathf.Min(T - 1, cj + 8); j++) for (int i = Mathf.Max(0, ci - 8); i <= Mathf.Min(T - 1, ci + 8); i++)
            { float dx = (i + 0.5f) * 0.5f - 1000f - c.x, dz = (j + 0.5f) * 0.5f - 1000f - c.z, d = Mathf.Sqrt(dx * dx + dz * dz) - r; foot[j * T + i] = Mathf.Max(foot[j * T + i], Mathf.Clamp01(1f - d / 3f)); }
        });
        var foot8 = new byte[T * T]; for (int k = 0; k < foot8.Length; k++) foot8[k] = (byte)Mathf.RoundToInt(foot[k] * 255f); Debug.Log("LAMARIO: shade round " + stems + " trunks");
        var hump8 = new byte[T * T]; for (int k = 0; k < hump8.Length; k++) hump8[k] = (byte)Mathf.RoundToInt(Mathf.Clamp01(even[k] * 4f) * 255f);
        var bytes = new byte[T * T]; for (int k = 0; k < bytes.Length; k++) bytes[k] = (byte)Mathf.RoundToInt(Mathf.Clamp01(grow[k]) * 255f);
        var low8 = new byte[T * T]; for (int k = 0; k < low8.Length; k++) low8[k] = (byte)Mathf.RoundToInt(Mathf.Clamp01(wood[k]) * 255f);
        Texture2D Store(string name, int n, TextureFormat f, byte[] data)
        {
            string path = Folder + "/" + name + ".asset"; var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path); bool made = t == null;
            var fresh = new Texture2D(n, n, f, false, true) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; fresh.LoadRawTextureData(data); fresh.Apply(false);
            if (f == TextureFormat.R8) EditorUtility.CompressTexture(fresh, TextureFormat.BC4, TextureCompressionQuality.Normal);
            if (made) { AssetDatabase.CreateAsset(fresh, path); return fresh; }
            EditorUtility.CopySerialized(fresh, t); Object.DestroyImmediate(fresh); EditorUtility.SetDirty(t); return t;
        }
        var meadow = Object.FindAnyObjectByType<LamarioMeadow>(FindObjectsInactive.Include); if (meadow == null) meadow = new GameObject("Meadow Blades").AddComponent<LamarioMeadow>();
        if (field != null) meadow.transform.SetParent(field.transform, false);      // the grass key switches both
        meadow.ground = Store("MeadowGround", G, TextureFormat.R16, gb); meadow.tall = Store("MeadowTall", T, TextureFormat.R8, bytes); meadow.foot = Store("MeadowFoot", T, TextureFormat.R8, foot8); meadow.hump = Store("MeadowHump", T, TextureFormat.R8, hump8); meadow.wood = Store("MeadowWood", T, TextureFormat.R8, low8); meadow.shader = Shader.Find("Lamario/Meadow"); meadow.undergrowth = Shader.Find("Lamario/Undergrowth"); meadow.leaves = Leaf("Color"); meadow.relief = Leaf("Relief");
        const int C = LamarioMeadow.Cells; meadow.low = new float[C * C]; meadow.high = new float[C * C]; meadow.most = new float[C * C];
        for (int j = 0; j < C; j++) for (int i = 0; i < C; i++)
        {
            float lo = float.MaxValue, hi = float.MinValue, m = 0f; for (int b = 0; b <= 8; b++) for (int a = 0; a <= 8; a++) { float y = h[(j * 8 + b) * G + i * 8 + a]; lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
            for (int b = 0; b < 16; b++) for (int a = 0; a < 16; a++) m = Mathf.Max(m, Mathf.Max(grow[(j * 16 + b) * T + i * 16 + a], wood[(j * 16 + b) * T + i * 16 + a])); int k = j * C + i; meadow.low[k] = lo; meadow.high[k] = hi; meadow.most[k] = m;
        }
        EditorUtility.SetDirty(meadow);
    }
}
