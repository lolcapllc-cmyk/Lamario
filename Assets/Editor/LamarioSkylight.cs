using System; using System.Collections.Generic; using System.Linq; using System.Threading.Tasks; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>
/// How much of the sky does each place in the world see, and from which side? Leaves of every tree are counted into a grid that follows the
/// ground, and light is followed from each cell to the sky in 28 directions. Shaders: LamSky() in LamarioLighting.hlsl. Run again after trees change.
/// </summary>
public static class LamarioSkylight
{
    const int N = 512, Layers = 16, Dense = 24; const float Size = 2000f, Top = 48f;     // light layers sit at Top * w^2, leaf layers every 2 m
    [MenuItem("Tools/Lamario/Bake Light Under Trees")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); var clock = System.Diagnostics.Stopwatch.StartNew();
        var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>(); var data = UnityEngine.Object.FindAnyObjectByType<LamarioWorldData>();
        const float cell = Size / N; var ground = new float[N * N];
        for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) ground[j * N + i] = HillTerrain.HeightAt((i + 0.5f) * cell - Size / 2, (j + 0.5f) * cell - Size / 2);
        // Where the leaves of each kind hang, and how many square metres of them there are.
        var kinds = new List<(Vector3[] at, float area)>(); var random = new System.Random(5);
        foreach (var k in forest.species)
        {
            var points = new List<Vector3>();
            foreach (var part in k.lods[Mathf.Min(2, k.lods.Length - 1)].parts)
            {
                if (part.mesh == null || part.material == null || !part.material.HasProperty("_AlphaClip") || part.material.GetFloat("_AlphaClip") < 0.5f) continue;
                var v = part.mesh.vertices; var use = part.mesh.GetIndices(Mathf.Min(part.submesh, part.mesh.subMeshCount - 1)); if (use.Length == 0) continue;
                for (int s = 0; s < 260; s++) points.Add(part.local.MultiplyPoint3x4(v[use[random.Next(use.Length)]]));
            }
            float r = Mathf.Max(1f, k.radius - 1f); kinds.Add((points.ToArray(), Mathf.PI * r * r * (k.needles ? 5.5f : 4.2f)));
            Debug.Log($"LAMARIO: skylight {k.name}: {points.Count} leaf places, crown {r:F1} m, leaf area {kinds[^1].area:F0} m2");
        }
        var leaf = new float[N * N * Dense]; int trees = 0;
        void Add(Matrix4x4 m, int kind)
        {
            trees++; var (at, area) = kinds[kind]; if (at.Length == 0) return; float s = m.lossyScale.x, one = area * s * s / at.Length / (cell * cell * Top / Dense);
            foreach (var q in at)
            {
                var p = m.MultiplyPoint3x4(q); int i = Mathf.FloorToInt((p.x + Size / 2) / cell), j = Mathf.FloorToInt((p.z + Size / 2) / cell); if (i < 0 || j < 0 || i >= N || j >= N) continue;
                int h = Mathf.FloorToInt((p.y - ground[j * N + i]) / Top * Dense); if (h >= 0 && h < Dense) leaf[(h * N + j) * N + i] += one;
            }
        }
        forest.EachStem((c, m, kind) => Add(m, kind));
        for (int i = 0; i < forest.placed.Length; i++) if (forest.placed[i] != null && forest.placedKind[i] < forest.species.Length) Add(forest.placed[i].localToWorldMatrix * forest.species[forest.placedKind[i]].lods[0].parts[0].local.inverse, forest.placedKind[i]);

        var way = new Vector3[28]; for (int d = 0; d < way.Length; d++) { float y = (d + 0.5f) / way.Length, a = d * 2.3999632f, r = Mathf.Sqrt(1 - y * y); way[d] = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r); }
        var picture = new Color32[N * N * Layers]; double floorSum = 0; long floorCount = 0; float darkest = 1f; var gate = new object();
        Parallel.For(0, N, j =>
        {
            double sum = 0; float low = 1f;
            for (int i = 0; i < N; i++) for (int l = 0; l < Layers; l++)
            {
                float w = (l + 0.5f) / Layers, h0 = Top * w * w + 0.3f, a = 0f; Vector3 b = Vector3.zero; float x0 = i + 0.5f, z0 = j + 0.5f, y0 = ground[j * N + i] + h0;
                foreach (var d in way)
                {
                    float thick = 0f, t = 0f, step = 1.5f;
                    while (t < 130f)
                    {
                        t += step; int u = (int)(x0 + d.x * t / cell), v = (int)(z0 + d.z * t / cell); if (u < 0 || v < 0 || u >= N || v >= N) break;
                        float h = y0 + d.y * t - ground[v * N + u]; if (h < -2.5f) { thick = 99f; break; }
                        if (h < Top) thick += leaf[(Mathf.Clamp((int)(h / Top * Dense), 0, Dense - 1) * N + v) * N + u] * step * 0.5f; else if (d.y > 0.5f) break;
                        if (thick > 7f) break; if (t > 12f) step = 3f; if (t > 45f) step = 7f;
                    }
                    float through = Mathf.Exp(-thick); a += through; b += d * through;
                }
                a *= 0.5f / way.Length; b *= 1.5f / way.Length;                       // half of all directions look down
                if (l == 0) { sum += a * 2f; low = Mathf.Min(low, a * 2f); }
                byte Pack(float f) => (byte)Mathf.Clamp(Mathf.RoundToInt((f * 0.5f + 0.5f) * 255f), 0, 255);
                picture[(l * N + j) * N + i] = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(a * 2f) * 255f), 0, 255), Pack(b.x), Pack(b.y), Pack(b.z));
            }
            lock (gate) { floorSum += sum; floorCount += N; darkest = Mathf.Min(darkest, low); }
        });
        // Texture3D wants x, y, z = east, up, north.
        var turned = new Color32[picture.Length]; for (int l = 0; l < Layers; l++) for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) turned[(j * Layers + l) * N + i] = picture[(l * N + j) * N + i];
        T Keep<T>(T fresh, string path) where T : Texture { var old = AssetDatabase.LoadAssetAtPath<T>(path); if (old == null) { AssetDatabase.CreateAsset(fresh, path); return fresh; } EditorUtility.CopySerialized(fresh, old); EditorUtility.SetDirty(old); return old; }
        var volume = new Texture3D(N, Layers, N, TextureFormat.RGBA32, false, true) { name = "Skylight", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; volume.SetPixels32(turned); volume.Apply(false, false);
        var heights = new Texture2D(N, N, TextureFormat.RFloat, false, true) { name = "SkylightGround", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear }; heights.SetPixelData(ground, 0); heights.Apply(false, false);
        data.skylight = Keep(volume, "Assets/Forest/Generated/Skylight.asset"); data.skylightGround = Keep(heights, "Assets/Forest/Generated/SkylightGround.asset");
        EditorUtility.SetDirty(data); EditorSceneManager.MarkSceneDirty(data.gameObject.scene); EditorSceneManager.SaveOpenScenes(); AssetDatabase.SaveAssets();
        Debug.Log($"LAMARIO: skylight of {trees} trees in {clock.Elapsed.TotalSeconds:F0} s; ground sees {floorSum / floorCount:P0} of the sky on average, {darkest:P1} at the darkest");
    }
}
