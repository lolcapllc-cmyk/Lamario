using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The meadow: grass whose every blade is geometry. The land is covered with square tiles in four rings round the eye, each ring with fewer
/// and wider blades than the one inside it. The shader stands the blades on the ground and gives them their height from two maps
/// (Tools > Lamario > Bake Meadow), so there is nothing to work out per blade here and a ring is a single draw.
/// </summary>
[ExecuteAlways]
public sealed class LamarioMeadow : MonoBehaviour
{
    public Texture2D ground, tall, wood, foot, hump;
    public Shader shader, undergrowth;
    public Texture2D leaves, relief;      // photographs of fern fronds and leaves (Tools/undergrowth)
    [HideInInspector] public float[] low, high, most;     // per 8 m cell of the map
    [Range(0.2f, 1.5f)] public float amount = 1f;
    public const int Cells = 250;
    /// <summary>Is there a meadow of blades? Then the old tufts stay away.</summary>
    public static bool Stands { get; private set; }

    struct Ring { public float tile, from, to, blendIn, blendOut, perMetre, width; public int segments; public bool shadows, wood; }
    static readonly Ring[] Rings =
    {
        new Ring { tile = 2f, from = 0f, to = 10f, blendOut = 3f, perMetre = 1080f, width = 1.08f, segments = 4, shadows = true },
        new Ring { tile = 5f, from = 10f, to = 32f, blendIn = 3f, blendOut = 9f, perMetre = 300f, width = 2.1f, segments = 2 },
        new Ring { tile = 14f, from = 32f, to = 95f, blendIn = 9f, blendOut = 25f, perMetre = 52f, width = 4.9f, segments = 1 },
        new Ring { tile = 40f, from = 95f, to = 300f, blendIn = 25f, blendOut = 90f, perMetre = 9f, width = 12f, segments = 1 },
        // The floor of the wood: low leafy plants and ferns. perMetre counts sprigs.
        new Ring { tile = 3f, from = 0f, to = 11f, blendOut = 4f, perMetre = 38f, width = 1f, segments = 3, shadows = true, wood = true },
        new Ring { tile = 7f, from = 11f, to = 34f, blendIn = 4f, blendOut = 10f, perMetre = 19f, width = 1.45f, segments = 2, wood = true },
        new Ring { tile = 18f, from = 34f, to = 100f, blendIn = 10f, blendOut = 30f, perMetre = 6f, width = 2.2f, segments = 1, wood = true }
    };
    const int Kinds = 3;
    Mesh[,] tiles; Material[] materials;
    readonly List<Matrix4x4>[] places = { new(), new(), new() };
    Matrix4x4[] page = new Matrix4x4[1024];
    readonly Plane[] planes = new Plane[6];
    static readonly int GroundId = Shader.PropertyToID("_LamMeadowGround"), TallId = Shader.PropertyToID("_LamMeadowTall"), WoodId = Shader.PropertyToID("_LamMeadowWood"), InfoId = Shader.PropertyToID("_LamMeadowInfo"), FootId = Shader.PropertyToID("_LamMeadowFoot"), HumpId = Shader.PropertyToID("_LamMeadowHump");

    void OnEnable() { Stands = ground != null && shader != null; RenderPipelineManager.beginCameraRendering -= Draw; RenderPipelineManager.beginCameraRendering += Draw; }
    void OnDisable()
    {
        Stands = false;
        RenderPipelineManager.beginCameraRendering -= Draw; Shader.SetGlobalVector(InfoId, Vector4.zero);
        if (tiles != null) foreach (var m in tiles) Drop(m);
        if (materials != null) foreach (var m in materials) Drop(m);
        tiles = null; materials = null;
    }
    static void Drop(Object o) { if (o == null) return; if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }

    bool Ready()
    {
        if (ground == null || tall == null || wood == null || shader == null || undergrowth == null || leaves == null || low == null || low.Length != Cells * Cells) return false;
        Shader.SetGlobalTexture(GroundId, ground); Shader.SetGlobalTexture(TallId, tall); Shader.SetGlobalTexture(WoodId, wood); Shader.SetGlobalTexture(FootId, foot != null ? foot : Texture2D.blackTexture); Shader.SetGlobalTexture(HumpId, hump != null ? hump : Texture2D.blackTexture); Shader.SetGlobalVector(InfoId, new Vector4(1f, 2000f, 0f, 0f));
        if (tiles != null && tiles[0, 0] != null && materials[0] != null) return true;
        tiles = new Mesh[Rings.Length, Kinds]; materials = new Material[Rings.Length];
        for (int r = 0; r < Rings.Length; r++)
        {
            var g = Rings[r];
            materials[r] = new Material(g.wood ? undergrowth : shader) { hideFlags = HideFlags.DontSave, enableInstancing = true };
            materials[r].SetVector("_Band", new Vector4(g.from, g.to, Mathf.Max(g.blendIn, 0.01f), g.blendOut)); materials[r].SetFloat("_Width", g.width); if (g.wood) { materials[r].SetTexture("_Leaves", leaves); materials[r].SetTexture("_Relief", relief); }
            for (int k = 0; k < Kinds; k++) tiles[r, k] = g.wood ? Floor(g, 100 * r + k) : Tile(g, r, 100 * r + k);
        }
        return true;
    }

    // ---- one square of meadow
    Mesh Tile(Ring g, int ring, int seed)
    {
        var dice = new System.Random(seed + 7); float R() => (float)dice.NextDouble();
        var root = new List<Vector3>(); var off = new List<Vector3>(); var plant = new List<Vector4>(); var kind = new List<Vector2>(); var tri = new List<int>();
        float half = g.tile * 0.5f;
        void Corner(float x, float z, float t, Vector3 o, Vector4 p, float k, float w) { root.Add(new Vector3(x, t, z)); off.Add(o); plant.Add(p); kind.Add(new Vector2(k, w)); }
        void Blade(float x, float z, Vector4 p, float k, float w, int seg, float taper)
        {
            int b = root.Count;
            for (int s = 0; s < seg; s++) { float t = (float)s / seg, c = Mathf.Lerp(0.72f, 1f, Mathf.Min(1f, t * 4f)) * Mathf.Pow(1f - t * taper, 0.65f); Corner(x, z, t, new Vector3(-c, 0, 0), p, k, w); Corner(x, z, t, new Vector3(c, 0, 0), p, k, w); }
            Corner(x, z, 1f, Vector3.zero, p, k, w);
            for (int s = 0; s < seg - 1; s++) { int a = b + s * 2; tri.Add(a); tri.Add(a + 2); tri.Add(a + 1); tri.Add(a + 1); tri.Add(a + 2); tri.Add(a + 3); }
            int e = b + (seg - 1) * 2; tri.Add(e); tri.Add(e + 2); tri.Add(e + 1);
        }
        void Flat(float x, float z, float t, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector4 p, float k, float w)
        { int i = root.Count; Corner(x, z, t, a, p, k, w); Corner(x, z, t, b, p, k, w); Corner(x, z, t, c, p, k, w); Corner(x, z, t, d, p, k, w); tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i); tri.Add(i + 2); tri.Add(i + 3); }

        int left = Mathf.RoundToInt(g.perMetre * g.tile * g.tile * amount);
        while (left > 0)
        {
            // Grass grows in tufts: blades of one root fan out from it. Some stand by themselves.
            float cx = (R() - 0.5f) * g.tile, cz = (R() - 0.5f) * g.tile, size = R() < 0.35f ? 1 : 5 + (int)(R() * R() * 26f), wide = Mathf.Lerp(0.02f, 0.075f, R()), high = Mathf.Lerp(0.55f, 1.15f, R());
            float lush = Mathf.Lerp(0.0013f, 0.0034f, R() * R());
            for (int i = 0; i < size && left > 0; i++, left--)
            {
                float a = R() * 6.2832f, d = Mathf.Sqrt(R()) * wide, x = Mathf.Repeat(cx + Mathf.Cos(a) * d + half, g.tile) - half, z = Mathf.Repeat(cz + Mathf.Sin(a) * d + half, g.tile) - half;
                bool dead = R() < 0.11f;
                var p = new Vector4(high * Mathf.Lerp(0.30f, 1.05f, R()) * (dead ? 0.6f : 1f), Mathf.Lerp(0.25f, 1.5f, R()) * (dead ? 1.5f : 1f), a + (R() - 0.5f) * 1.6f, R());
                Blade(x, z, p, dead ? 6 : 0, lush * Mathf.Lerp(0.8f, 1.3f, R()), g.segments, 0.85f);
            }
        }
        // Flowering stalks with their seed heads, a hand above the leaves.
        int stalks = Mathf.RoundToInt((ring == 0 ? 22f : ring == 1 ? 5f : ring == 2 ? 1.6f : 0f) * g.tile * g.tile * amount);
        for (int i = 0; i < stalks; i++)
        {
            float x = (R() - 0.5f) * g.tile, z = (R() - 0.5f) * g.tile;
            var p = new Vector4(Mathf.Lerp(1.15f, 1.75f, R()), Mathf.Lerp(0.08f, 0.55f, R()), R() * 6.2832f, R());
            Blade(x, z, p, 1, 0.0009f, ring == 0 ? 4 : 2, 0.4f);
            if (ring == 0)
            {
                // Two builds: an open panicle, and a dense spike.
                bool spike = R() < 0.4f; int n = spike ? 16 : 20; float len = spike ? 0.05f : 0.11f;
                for (int s = 0; s < n; s++)
                {
                    float q = (s + R() * 0.6f) / n, a = s * 2.4f, reach = spike ? 0.0028f : 0.024f * Mathf.Sin((q * 0.85f + 0.12f) * 3.1416f) * Mathf.Lerp(0.5f, 1.1f, R());
                    var c = new Vector3(Mathf.Cos(a) * reach, (q - 0.85f) * len + (spike ? 0f : reach * 0.35f), Mathf.Sin(a) * reach); float w = spike ? 0.0021f : 0.0013f, l = spike ? 0.0055f : 0.0045f; var sd = new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a)) * w;
                    Flat(x, z, 1f, c - Vector3.up * l, c + sd, c + Vector3.up * l, c - sd, p, 2, 0.001f);
                }
            }
            else { float w = ring == 1 ? 0.0034f : 0.009f, l = ring == 1 ? 0.085f : 0.11f; Flat(x, z, 1f, new Vector3(0, -l, 0), new Vector3(w, 0, 0), new Vector3(0, l, 0), new Vector3(-w, 0, 0), p, 2, 0.001f); }
        }
        // Daisies and buttercups. They keep to drifts (the shader decides where).
        int flowers = Mathf.RoundToInt((ring == 0 ? 16f : ring == 1 ? 11f : ring == 2 ? 4f : 0f) * g.tile * g.tile * amount);
        for (int i = 0; i < flowers; i++)
        {
            float x = (R() - 0.5f) * g.tile, z = (R() - 0.5f) * g.tile; bool white = R() < 0.55f;
            var p = new Vector4(Mathf.Lerp(0.85f, 1.35f, R()), Mathf.Lerp(0.05f, 0.4f, R()), R() * 6.2832f, R());
            float rad = white ? Mathf.Lerp(0.013f, 0.020f, R()) : Mathf.Lerp(0.008f, 0.012f, R()), cup = white ? 0.12f : 0.45f, k = white ? 3 : 4;
            if (ring > 0) { if (ring == 2) rad *= 1.9f; Flat(x, z, 1f, new Vector3(-rad, 0, 0), new Vector3(0, rad * 0.35f, rad), new Vector3(rad, 0, 0), new Vector3(0, -rad * 0.35f, -rad), p, k, -0.001f); if (ring == 2) continue; }
            Blade(x, z, p, 1, -0.0010f, ring == 0 ? 4 : 2, 0.3f);
            if (ring > 0) continue;
            int petals = white ? 14 : 5;
            for (int s = 0; s < petals; s++)
            {
                float a = s * 6.2832f / petals + (R() - 0.5f) * 0.12f, w = white ? 0.17f : 0.62f, r0 = rad * 0.22f, r1 = rad * Mathf.Lerp(0.9f, 1.06f, R()); float droop = cup + (R() - 0.5f) * 0.16f;
                Vector3 At(float ang, float r) => new Vector3(Mathf.Cos(ang) * r, r * droop, Mathf.Sin(ang) * r);
                Flat(x, z, 1f, At(a, r0), At(a - w, r1 * 0.72f), At(a, r1), At(a + w, r1 * 0.72f), p, k, -0.001f);
            }
            for (int s = 0; s < 4; s++) { float a = s * 1.5708f, h = rad * 0.30f; Flat(x, z, 1f, new Vector3(0, h * 1.15f, 0), new Vector3(Mathf.Cos(a) * h, h * 0.55f, Mathf.Sin(a) * h), new Vector3(Mathf.Cos(a + 0.785f) * h * 1.1f, h * 0.45f, Mathf.Sin(a + 0.785f) * h * 1.1f), new Vector3(Mathf.Cos(a + 1.5708f) * h, h * 0.55f, Mathf.Sin(a + 1.5708f) * h), p, 5, -0.001f); }
        }
        return Close(root, off, plant, kind, tri, ring);
    }

    // ---- one square of woodland floor: ferns and low leafy plants, their leaves cut from photographs. x = sideways, y = up, z = forward
    static Mesh Floor(Ring g, int seed)
    {
        var dice = new System.Random(seed + 7); float R() => (float)dice.NextDouble(); float B(float a, float b) => Mathf.Lerp(a, b, R());
        var root = new List<Vector3>(); var off = new List<Vector3>(); var plant = new List<Vector4>(); var kind = new List<Vector2>(); var uv = new List<Vector2>(); var normal = new List<Vector4>(); var tri = new List<int>();
        bool near = g.segments == 3, mid = g.segments == 2;
        void Corner(float x, float z, float t, Vector3 o, Vector3 n, Vector2 u, Vector4 p, Vector2 k) { root.Add(new Vector3(x, t, z)); off.Add(o); normal.Add(new Vector4(n.x, n.y, n.z, 1f)); uv.Add(u); plant.Add(p); kind.Add(k); }
        void Net(int first, int rows, int columns) { for (int i = 0; i < rows - 1; i++) for (int j = 0; j < columns - 1; j++) { int a = first + i * columns + j; tri.Add(a); tri.Add(a + columns); tri.Add(a + 1); tri.Add(a + 1); tri.Add(a + columns); tri.Add(a + columns + 1); } }
        // One leaf: from its foot along d, facing up n, folded a little along the middle and falling over towards the tip.
        void Leaf(float x, float z, Vector3 foot, Vector3 d, Vector3 n, float size, int cell, Vector4 p, Vector2 k, float droop = 0.35f, float fold = 0.16f)
        {
            d.Normalize(); var s = Vector3.Cross(n, d).normalized; n = Vector3.Cross(d, s); int rows = near ? 4 : 2, columns = near ? 3 : 2, first = root.Count; float u0 = 0.75f + 0.125f * (cell % 2), v0 = 0.75f - 0.25f * (cell / 2);
            var at = foot;
            for (int i = 0; i < rows; i++)
            {
                float t = i / (rows - 1f);
                for (int j = 0; j < columns; j++) { float q = j / (columns - 1f) * 2f - 1f; Corner(x, z, 0f, at + s * (q * size * 0.5f) + n * (Mathf.Abs(q) * size * 0.5f * fold), (n - s * (q * fold * 1.6f)).normalized, new Vector2(u0 + 0.125f * (q * 0.496f + 0.5f), v0 + 0.25f * (0.004f + t * 0.992f)), p, k); }
                at += d * (size / (rows - 1f)); var turn = Quaternion.AngleAxis(droop * 57.3f / (rows - 1f), s); d = turn * d; n = turn * n;
            }
            Net(first, rows, columns);
        }
        void Stalk(float x, float z, Vector3 a, Vector3 b, float w, Vector4 p, Vector2 k)
        {
            if (!near) return; int first = root.Count; var s = Vector3.Cross(b - a, Vector3.right + Vector3.forward * 0.3f).normalized * w;
            for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) Corner(x, z, 0f, (i == 0 ? a : b) + s * (j * 2 - 1), Vector3.up, new Vector2(0.1245f + 0.001f * j, 0.05f + 0.05f * i), p, k);
            Net(first, 2, 2);
        }
        int sprigs = Mathf.RoundToInt(g.perMetre * g.tile * g.tile);
        for (int i = 0; i < sprigs; i++)
        {
            float x = (R() - 0.5f) * g.tile, z = (R() - 0.5f) * g.tile, pick = R(); var p = new Vector4(B(0.75f, 1.25f), 0f, R() * 6.2832f, R());
            int sort = pick < 0.40f ? 0 : pick < 0.56f ? 1 : pick < 0.68f ? 2 : pick < 0.82f ? 3 : pick < 0.92f ? 4 : 5; var k = new Vector2(7f + sort * 0.1f, 0f);
            Vector3 Way(float a, float up) => new Vector3(Mathf.Cos(a), up, Mathf.Sin(a)); Vector3 Tilt() => new Vector3(B(-0.35f, 0.35f), 1f, B(-0.35f, 0.35f)).normalized;
            if (sort == 0)          // wood sorrel: a cushion of clover leaves, each on a thread of its own
                for (int s = 0, n = near ? 7 + (int)(R() * 6f) : mid ? 5 : 3; s < n; s++) { float a = R() * 6.2832f, d = B(0.01f, 0.085f), h = B(0.035f, 0.085f); var top = new Vector3(Mathf.Cos(a) * d, h, Mathf.Sin(a) * d); Stalk(x, z, top * 0.15f, top, 0.0006f, p, k); float l = B(0.040f, 0.062f); var w = Way(R() * 6.2832f, 0f); Leaf(x, z, top - w * l * 0.5f, w, Tilt(), l, 3, p, k, 0f, -0.10f); }
            else if (sort == 1)     // bramble: arching canes with three-part leaves
                for (int c = 0, n = near ? 2 : 1; c < n; c++) { float a = R() * 6.2832f, len = B(0.16f, 0.38f); Vector3 last = Vector3.zero; int m = near ? 5 : 3; for (int s = 1; s <= m; s++) { float t = s / (float)m; var q = new Vector3(Mathf.Cos(a) * len * t, len * (0.95f * t - 0.80f * t * t), Mathf.Sin(a) * len * t); Stalk(x, z, last, q, 0.0014f, p, k); last = q; float l = B(0.075f, 0.12f); Leaf(x, z, q, Way(a + (s % 2 == 0 ? 1f : -1f) * B(0.5f, 1.2f), B(0.1f, 0.5f)), Tilt(), l, 2, p, k, 0.6f, 0.22f); } }
            else if (sort == 2)     // seedlings of beech and hazel: a thin stem, leaves in two ranks
            {
                float h = B(0.10f, 0.30f), a = R() * 6.2832f; var top = new Vector3(B(-0.05f, 0.05f), h, B(-0.05f, 0.05f)); Stalk(x, z, Vector3.zero, top, 0.0012f, p, k); int m = near ? 3 + (int)(h * 14f) : 3, cell = R() < 0.7f ? 0 : 1;
                for (int s = 0; s < m; s++) { float t = Mathf.Lerp(0.35f, 1f, (s + 1f) / m); Leaf(x, z, top * t, Way(a + s * 2.9f + B(-0.4f, 0.4f), B(0.05f, 0.45f)), Tilt(), B(0.045f, 0.075f), cell, p, k, 0.45f, 0.14f); }
            }
            else if (sort == 3)     // bilberry: a low bushy shrub of many small leaves
                for (int s = 0, n = near ? 7 : mid ? 5 : 3; s < n; s++) { float a = s * 2.4f + B(-0.5f, 0.5f), h = B(0.02f, 0.13f); var foot = new Vector3(Mathf.Cos(a) * 0.03f, h, Mathf.Sin(a) * 0.03f); Stalk(x, z, Vector3.zero, foot, 0.0011f, p, k); Leaf(x, z, foot, Way(a, B(0.10f, 0.75f)), (Vector3.up + Tilt() * 0.5f).normalized, B(0.10f, 0.19f), R() < 0.85f ? 6 : 7, p, k, 0.45f, 0.18f); }
            else if (sort == 4)     // ivy: creeps, its leaves flat on the ground
            { float a = R() * 6.2832f; for (int s = 0, n = near ? 8 : 4; s < n; s++) { a += B(-0.4f, 0.4f); float d = 0.05f * s; Leaf(x, z, new Vector3(Mathf.Cos(a) * d, B(0.012f, 0.040f), Mathf.Sin(a) * d), Way(a + (s % 2 == 0 ? 1.1f : -1.1f), 0.15f), Tilt(), B(0.045f, 0.075f), 4, p, k, 0.3f, 0.10f); } }
            else                    // maple seedling: crossed pairs of lobed leaves
            {
                float h = B(0.09f, 0.22f), a = R() * 6.2832f; var top = new Vector3(B(-0.03f, 0.03f), h, B(-0.03f, 0.03f)); Stalk(x, z, Vector3.zero, top, 0.0011f, p, k);
                for (int s = 0; s < (near ? 6 : 4); s++) Leaf(x, z, top * (s < 4 ? 1f : 0.6f), Way(a + s * 1.5708f, B(0.05f, 0.4f)), Tilt(), B(0.055f, 0.095f), 5, p, k, 0.4f, 0.12f);
            }
        }
        // What has fallen: curled dead leaves, and sticks. They lie in wind rows under the trees and where water has left them (the shader decides).
        int fallen = Mathf.RoundToInt((near ? 95f : mid ? 42f : 9f) * g.tile * g.tile), sticks = Mathf.RoundToInt((near ? 7f : mid ? 3.5f : 0f) * g.tile * g.tile);
        for (int i = 0; i < fallen; i++)
        {
            float x = (R() - 0.5f) * g.tile, z = (R() - 0.5f) * g.tile, l = B(0.040f, 0.082f) * (near ? 1f : mid ? 1.35f : 1.9f), pick = R(); var p = new Vector4(1f, 0f, R() * 6.2832f, R());
            var up = new Vector3(B(-0.42f, 0.42f), 1f, B(-0.42f, 0.42f)).normalized; float curl = B(-0.9f, 1.3f);
            Leaf(x, z, new Vector3(0f, B(0.004f, 0.024f) + Mathf.Max(0f, -curl) * 0.004f, -l * 0.5f), new Vector3(B(-0.3f, 0.3f), B(-0.05f, 0.30f), 1f), up, l, pick < 0.45f ? 0 : pick < 0.80f ? 1 : 5, p, new Vector2(10f, 0f), curl, B(-0.35f, 0.45f));
        }
        for (int i = 0; i < sticks; i++)
        {
            float x = (R() - 0.5f) * g.tile, z = (R() - 0.5f) * g.tile, len = B(0.08f, 0.50f) * B(0.5f, 1f), thick = len * B(0.006f, 0.014f) + 0.0008f; var p = new Vector4(1f, 0f, R() * 6.2832f, R()); var k = new Vector2(11f, 0f);
            void Rod(Vector3 a, Vector3 b, Vector3 c, float w)
            {
                int first = root.Count; var s = Vector3.Cross(c - a, Vector3.up).normalized;
                for (int r = 0; r < 3; r++) for (int j = 0; j < 4; j++) { float q = j * 2.0944f, taper = r == 0 ? 1f : r == 1 ? 0.8f : 0.35f; var n = s * Mathf.Cos(q) + Vector3.up * Mathf.Sin(q); Corner(x, z, 0f, (r == 0 ? a : r == 1 ? b : c) + n * (w * taper), n, new Vector2(0.1245f + 0.0003f * j, 0.05f + 0.05f * r), p, k); }
                Net(first, 3, 4);
            }
            var foot = new Vector3(0f, thick * 0.6f, -len * 0.5f); var knee = new Vector3(B(-0.12f, 0.12f) * len, thick + B(0f, 0.03f) * len, B(-0.1f, 0.1f) * len); var tip = new Vector3(B(-0.12f, 0.12f) * len, thick * 0.6f + B(0f, 0.10f) * len, len * 0.5f); Rod(foot, knee, tip, thick);
            if (near && R() < 0.6f) { float side = R() < 0.5f ? -1f : 1f; var end = knee + new Vector3(side * B(0.12f, 0.28f), B(0f, 0.08f), B(0.12f, 0.30f)) * len; Rod(knee, (knee + end) * 0.5f, end, thick * 0.55f); }
        }
        // Ferns: a ring of fronds round one crown, steep at the foot and arching over; a few of last year lie brown underneath.
        int ferns = Mathf.RoundToInt((near ? 2.1f : mid ? 1.9f : 1.3f) * g.tile * g.tile), rowsF = near ? 11 : mid ? 7 : 4; float[] across = near ? new[] { -1f, -0.5f, 0f, 0.5f, 1f } : new[] { -1f, 0f, 1f };
        for (int i = 0; i < ferns; i++)
        {
            float x = (R() - 0.5f) * g.tile, z = (R() - 0.5f) * g.tile, high = B(0.65f, 1.35f), turn = R() * 6.2832f, own = R(); int fronds = 7 + (int)(R() * 5f), look = R() < 0.6f ? 0 : 1, old = R() < 0.5f ? 2 + (int)(R() * 3f) : 0;
            for (int f = 0; f < fronds + old; f++)
            {
                bool dead = f >= fronds; float rise = dead ? B(0.15f, 0.5f) : B(0.95f, 1.42f), bend = dead ? B(0.4f, 0.8f) : B(1.0f, 1.9f), a = turn + (dead ? R() * 6.2832f : f * 6.2832f / fronds + B(-0.28f, 0.28f));
                var p = new Vector4(high * (dead ? B(0.6f, 0.85f) : B(0.72f, 1.08f)), bend, a, own); var k = new Vector2(dead ? 9f : 8f, rise); int first = root.Count; float u0 = 0.25f * (dead ? 2 : look), roll = B(-0.35f, 0.35f);
                for (int s = 0; s < rowsF; s++) for (int j = 0; j < across.Length; j++)
                {
                    float t = s / (rowsF - 1f), q = across[j], w = q * 0.1736f, sag = -0.055f * q * q + 0.022f * Mathf.Abs(q) + B(-0.006f, 0.006f) * Mathf.Abs(q);
                    Corner(x, z, t, new Vector3(w, sag + w * roll * t, 0f), new Vector3(q * 0.42f - roll * t, 1f, 0f).normalized, new Vector2(u0 + 0.25f * (0.5f + q * 0.497f), 0.013f + 0.977f * t), p, k);
                }
                Net(first, rowsF, across.Length);
            }
        }
        var mesh = new Mesh { name = "Woodland floor", hideFlags = HideFlags.DontSave, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(root); mesh.SetNormals(off); mesh.SetTangents(normal); mesh.SetUVs(0, plant); mesh.SetUVs(1, kind); mesh.SetUVs(2, uv); mesh.SetTriangles(tri, 0); mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 400f); mesh.UploadMeshData(true);
        return mesh;
    }

    static Mesh Close(List<Vector3> root, List<Vector3> off, List<Vector4> plant, List<Vector2> kind, List<int> tri, int ring)
    {
        var mesh = new Mesh { name = "Meadow " + ring, hideFlags = HideFlags.DontSave, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(root); mesh.SetNormals(off); mesh.SetUVs(0, plant); mesh.SetUVs(1, kind); mesh.SetTriangles(tri, 0); mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 400f); mesh.UploadMeshData(false);
        return mesh;
    }

    /// <summary>Lowest and highest ground and the tallest grass within a square. False when nothing grows there.</summary>
    bool Look(float x0, float z0, float size, out float lo, out float hi)
    {
        lo = float.MaxValue; hi = float.MinValue; float any = 0f; const float cell = 2000f / Cells;
        int ia = Mathf.Clamp((int)((x0 + 1000f) / cell), 0, Cells - 1), ib = Mathf.Clamp((int)((x0 + size + 1000f) / cell), 0, Cells - 1), ja = Mathf.Clamp((int)((z0 + 1000f) / cell), 0, Cells - 1), jb = Mathf.Clamp((int)((z0 + size + 1000f) / cell), 0, Cells - 1);
        for (int j = ja; j <= jb; j++) for (int i = ia; i <= ib; i++) { int k = j * Cells + i; if (most[k] <= 0f) continue; any = Mathf.Max(any, most[k]); lo = Mathf.Min(lo, low[k]); hi = Mathf.Max(hi, high[k]); }
        return any > 0f;
    }

    static readonly Unity.Profiling.ProfilerMarker Drawing = new Unity.Profiling.ProfilerMarker("Lamario Meadow");

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        using var timed = Drawing.Auto();
        if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection || !Ready()) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var eye = cam.transform.position;
        for (int r = 0; r < Rings.Length; r++)
        {
            var g = Rings[r]; for (int k = 0; k < Kinds; k++) places[k].Clear();
            float reach = g.to + g.blendOut, near = g.from - g.blendIn; int span = Mathf.CeilToInt(reach / g.tile) + 1, ex = Mathf.FloorToInt(eye.x / g.tile), ez = Mathf.FloorToInt(eye.z / g.tile);
            var all = new Bounds(); bool first = true;
            for (int dz = -span; dz <= span; dz++) for (int dx = -span; dx <= span; dx++)
            {
                int cx = ex + dx, cz = ez + dz; float x0 = cx * g.tile, z0 = cz * g.tile;
                float nx = Mathf.Max(Mathf.Max(x0 - eye.x, eye.x - x0 - g.tile), 0f), nz = Mathf.Max(Mathf.Max(z0 - eye.z, eye.z - z0 - g.tile), 0f); if (nx * nx + nz * nz > reach * reach) continue;
                float fx = Mathf.Max(Mathf.Abs(x0 - eye.x), Mathf.Abs(x0 + g.tile - eye.x)), fz = Mathf.Max(Mathf.Abs(z0 - eye.z), Mathf.Abs(z0 + g.tile - eye.z)); if (near > 0f && fx * fx + fz * fz < near * near) continue;
                if (Mathf.Abs(x0) > 990f || Mathf.Abs(z0) > 990f || !Look(x0, z0, g.tile, out float lo, out float hi)) continue;
                var box = new Bounds(new Vector3(x0 + g.tile * 0.5f, (lo + hi) * 0.5f + 0.5f, z0 + g.tile * 0.5f), new Vector3(g.tile + 2f, hi - lo + 3f, g.tile + 2f));
                if (!GeometryUtility.TestPlanesAABB(planes, box)) continue;
                uint h = unchecked((uint)(cx * 73856093 ^ cz * 19349663)); h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                places[h % Kinds].Add(Matrix4x4.TRS(new Vector3(x0 + g.tile * 0.5f, 0f, z0 + g.tile * 0.5f), Quaternion.Euler(0f, 90f * ((h >> 8) & 3), 0f), Vector3.one));
                if (first) { all = box; first = false; } else all.Encapsulate(box);
            }
            if (first) continue;
            var with = new RenderParams(materials[r]) { camera = cam, layer = gameObject.layer, worldBounds = all, receiveShadows = true, shadowCastingMode = g.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off, lightProbeUsage = LightProbeUsage.Off };
            for (int k = 0; k < Kinds; k++)
            {
                int n = places[k].Count; if (n == 0) continue;
                if (page.Length < n) page = new Matrix4x4[n * 2];
                places[k].CopyTo(page); LamarioDraw.Instanced(with, tiles[r, k], 0, page, n);
            }
        }
        LamarioDraw.Flush();
    }
}
