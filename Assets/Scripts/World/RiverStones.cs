using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Loose stones, from walnut to boulder: worn round in and beside the water, broken and angular on slopes and in the woods.
/// Every one is a real body lying in the ground. Those within reach of the player also have weight and can be kicked;
/// where they end up, they stay.
/// </summary>
[ExecuteAlways]
public sealed class RiverStones : MonoBehaviour
{
    public Mesh[] meshes;              // LamarioStones: every shape at four levels of detail
    public int roundShapes = 9, brokenShapes = 5;
    public Material round, broken;

    const float ChunkSize = 4f;
    const int Levels = 4, Batch = 1023;

    // Sizes in metres (longest side), stones per square metre of gravel, and how far each class is drawn.
    struct Size { public float small, large, density, range; }
    static readonly Size[] Sizes =
    {
        new Size { small = 0.035f, large = 0.075f, density = 24f, range = 8f },
        new Size { small = 0.075f, large = 0.16f, density = 7f, range = 21f },
        new Size { small = 0.16f, large = 0.34f, density = 0.95f, range = 60f },
        new Size { small = 0.34f, large = 0.85f, density = 0.028f, range = 150f }
    };

    class Chunk
    {
        public Matrix4x4[][] stones;       // per shape
        public int[] kinds;                // the shapes there are any of
        public Bounds bounds;
        public int used;
    }

    struct Loose { public Vector3 lay; public WorldPhysicsProp prop; public long key; public int shape, index; }

    readonly Dictionary<long, Chunk>[] chunks = { new(), new(), new(), new() };
    readonly List<Loose> loose = new List<Loose>();
    readonly HashSet<long> taken = new HashSet<long>();
    readonly List<long> stale = new List<long>();
    readonly Plane[] planes = new Plane[6];
    readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
    MaterialPropertyBlock[] blocks;
    float[] volumes;
    int budgetFrame = -1, lastSweep;
    bool built;
    static readonly int RangeId = Shader.PropertyToID("_StoneRange");

    /// <summary>How many stones have weight right now, and how many are on hand (for the checks).</summary>
    public int Shifted { get; private set; }
    public float Fastest { get; set; }
    public int LooseCount { get { return loose.Count; } }
    public int StoneCount { get { int n = 0; foreach (var set in chunks) foreach (var c in set.Values) foreach (var s in c.stones) n += s.Length; return n; } }

    void OnEnable()
    {
        foreach (var set in chunks) set.Clear();
        views.Clear();
        blocks = null; volumes = null;
        RenderPipelineManager.beginCameraRendering -= Draw;
        RenderPipelineManager.beginCameraRendering += Draw;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        foreach (var l in loose) if (l.prop != null) Destroy(l.prop.gameObject);
        loose.Clear(); taken.Clear();
    }

    static long Key(int x, int z) { return ((long)x << 32) ^ (uint)z; }

    struct Dice
    {
        uint s;
        public Dice(int x, int z, int k) { unchecked { s = (uint)x * 73856093u ^ (uint)z * 19349663u ^ (uint)(k + 1) * 83492791u; } Next(); Next(); }
        public float Next() { unchecked { s = s * 747796405u + 2891336453u; uint w = ((s >> (int)((s >> 28) + 4)) ^ s) * 277803737u; return ((w >> 22) ^ w) * 2.3283064e-10f; } }
    }

    readonly List<Footprint.Disc> trunksNear = new List<Footprint.Disc>();
    Chunk Build(int cx, int cz, int size)
    {
        var chunk = new Chunk { stones = new Matrix4x4[roundShapes + brokenShapes][] };
        var lists = new List<Matrix4x4>[chunk.stones.Length];
        for (int i = 0; i < lists.Length; i++) lists[i] = new List<Matrix4x4>();
        float x0 = cx * ChunkSize, z0 = cz * ChunkSize;
        var s = Sizes[size];
        // Distance to the water and the lie of the land at the corners of a 2 m grid.
        var edge = new float[9]; var high = new float[9];
        float nearest = float.MaxValue, lowest = float.MaxValue, highest = float.MinValue;
        for (int i = 0; i < 9; i++)
        {
            float x = x0 + (i % 3) * 2f, z = z0 + (i / 3) * 2f;
            edge[i] = Waterways.Edge(x, z); high[i] = HillTerrain.SurfaceAt(x, z);
            nearest = Mathf.Min(nearest, edge[i]); lowest = Mathf.Min(lowest, high[i]); highest = Mathf.Max(highest, high[i]);
        }
        float At(float[] g, float u, float v)
        {
            int i = u >= 2f ? 1 : 0, j = v >= 2f ? 1 : 0; u = u * 0.5f - i; v = v * 0.5f - j; int k = j * 3 + i;
            return Mathf.Lerp(Mathf.Lerp(g[k], g[k + 1], u), Mathf.Lerp(g[k + 3], g[k + 4], u), v);
        }
        const float sea = -42f;
        bool wet = nearest < 7f || lowest < sea + 4f;
        float land = size == 0 ? 0f : size == 1 ? 0.055f : size == 2 ? 0.013f : 0.0025f;     // broken stones per square metre of woodland
        float screes = land * 8f;
        float cliff = HillTerrain.RockAt(x0 + 2f, z0 + 2f);
        if (size == 3) screes = Mathf.Max(screes, cliff < 14f ? 0.022f : 0f);
        var dice = new Dice(cx, cz, size);
        float most = wet ? Mathf.Max(s.density * 1.9f, screes) : screes;
        float expected = most * ChunkSize * ChunkSize;
        int tries = Mathf.FloorToInt(expected) + (dice.Next() < expected - Mathf.Floor(expected) ? 1 : 0);
        bool asked = false; var near = trunksNear;
        for (int t = 0; t < tries; t++)
        {
            float u = dice.Next() * ChunkSize, v = dice.Next() * ChunkSize, roll = dice.Next() * most, a = dice.Next(), b = dice.Next(), c = dice.Next(), d = dice.Next(), k = dice.Next();
            float x = x0 + u, z = z0 + v;
            if (Mathf.Abs(x) > HillTerrain.TerrainHalf - 4f || Mathf.Abs(z) > HillTerrain.TerrainHalf - 4f) continue;
            float e = At(edge, u, v), h = At(high, u, v);
            float gx = (At(high, Mathf.Min(u + 0.5f, 4f), v) - At(high, Mathf.Max(u - 0.5f, 0f), v)), gz = (At(high, u, Mathf.Min(v + 0.5f, 4f)) - At(high, u, Mathf.Max(v - 0.5f, 0f)));
            float slope = Mathf.Sqrt(gx * gx + gz * gz);
            // The current sorts stones: they lie in bars and trains, with bare gravel between.
            float bars = Mathf.PerlinNoise(x * 0.31f + 90f, z * 0.31f + 40f), drift = Mathf.PerlinNoise(x * 0.07f + 10f, z * 0.07f + 70f);
            float gravel = e > 7f ? 0f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.0f, 1.5f, e - Waterways.Beach(x, z)));
            gravel = Mathf.Max(gravel, (1f - Mathf.InverseLerp(sea + 0.4f, sea + 2.4f, h)) * Mathf.InverseLerp(0.42f, 0.6f, drift));
            float density = s.density * gravel * Mathf.Lerp(0.12f, 1.9f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.30f, 0.72f, bars)));
            bool isBroken = false;
            if (roll > density)
            {
                float loosened = Mathf.InverseLerp(0.36f, 0.65f, slope) * Mathf.InverseLerp(1.3f, 0.85f, slope);
                float under = HillTerrain.RockAt(x, z);
                if (under < 1f) continue;
                loosened = Mathf.Max(loosened, Mathf.InverseLerp(13f, 3f, under + (drift - 0.5f) * 9f) * Mathf.Lerp(0.15f, 1f, bars));
                density += (1f - gravel) * Mathf.Lerp(land * Mathf.InverseLerp(0.4f, 0.65f, drift) * 2f, screes, loosened);
                if (roll > density) continue;
                isBroken = true;
            }
            if (slope > 1.3f) continue;
            // Many small, few large: the share falls with the square of the size.
            float long_ = s.small * s.large / Mathf.Lerp(s.large, s.small, a);
            // No stone lies inside a trunk or a fallen stem: it would be pushed out of it for ever.
            if (!asked) { asked = true; near.Clear(); FarForest.Trunks(x0 - 3f, z0 - 3f, ChunkSize + 6f, near); }
            bool inWood = false; foreach (var w in near) { float reach = w.r * 0.5f + long_ * 0.6f + 0.1f; if ((w.p.x - x) * (w.p.x - x) + (w.p.y - z) * (w.p.y - z) < reach * reach) { inWood = true; break; } }
            if (inWood) continue;
            int shape = isBroken ? roundShapes + (int)(k * brokenShapes * 0.9999f) : (int)(k * roundShapes * 0.9999f);
            var scale = new Vector3(long_, long_ * Mathf.Lerp(0.82f, 1.22f, b), long_ * Mathf.Lerp(0.88f, 1.12f, c));
            // The shader tells stones apart by their exact size: kept in the middle of a step, so rounding never changes a colour.
            scale.x = (Mathf.Floor(scale.x * 9173f) + 0.5f) / 9173f; scale.z = (Mathf.Floor(scale.z * 9173f) + 0.5f) / 9173f; scale.y = (Mathf.Floor(scale.y * 7919f) + 0.5f) / 7919f;
            float ground = GroundSurface.Sample(x, z, out _);
            float tall = long_ * 0.5f * scale.y / long_;
            var up = new Vector3(-gx, 1f, -gz).normalized;
            var turn = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler((d - 0.5f) * 34f, k * 7919f % 360f, (b - 0.5f) * 34f);
            float sunk = Mathf.Lerp(-0.10f, 0.35f, c * c + (size >= 2 ? 0.25f : 0f) + (isBroken ? 0.35f : 0f));          // share of its height in the ground
            var where = new Vector3(x, ground + tall * (0.5f - sunk), z);
            lists[shape].Add(Matrix4x4.TRS(where, turn, scale));
        }
        var some = new List<int>();
        for (int i = 0; i < lists.Length; i++) { chunk.stones[i] = lists[i].ToArray(); if (lists[i].Count > 0) some.Add(i); }
        chunk.kinds = some.ToArray();
        chunk.bounds = new Bounds(new Vector3(x0 + 2f, (lowest + highest) * 0.5f, z0 + 2f), new Vector3(5.5f, highest - lowest + 2.5f, 5.5f));
        return chunk;
    }

    /// <summary>The stones of a 4 m square that are big enough to keep grass away: x, z, half their width.</summary>
    public IEnumerable<Vector3> Big(int cx, int cz)
    {
        for (int size = 1; size < Sizes.Length; size++)
            foreach (var set in Build(cx, cz, size).stones) foreach (var m in set) yield return new Vector3(m.m03, m.m23, m.GetColumn(0).magnitude * 0.5f);
    }

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection) return;
        if (meshes == null || meshes.Length < (roundShapes + brokenShapes) * Levels || round == null || broken == null) return;
        if (blocks == null)
        {
            blocks = new MaterialPropertyBlock[Sizes.Length];
            for (int i = 0; i < blocks.Length; i++) { blocks[i] = new MaterialPropertyBlock(); blocks[i].SetFloat(RangeId, Sizes[i].range); }
        }
        int frame = Time.frameCount;
        if (budgetFrame != frame) { budgetFrame = frame; clock.Reset(); built = false; }
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var eye = cam.transform.position;
        int ex = Mathf.FloorToInt(eye.x / ChunkSize), ez = Mathf.FloorToInt(eye.z / ChunkSize);
        float zoom = cam.pixelHeight * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);

        if (!views.TryGetValue(cam, out var view)) views[cam] = view = new View();
        for (int size = 0; size < Sizes.Length; size++)
        {
            var s = Sizes[size];
            // Which chunks are in reach only changes when the eye enters another one.
            if (!view.complete[size] || view.cell[size] != new Vector2Int(ex, ez))
            {
                int reach = Mathf.CeilToInt(s.range / ChunkSize);
                var list = view.near[size];
                list.Clear();
                bool complete = true;
                for (int ring = 0; ring <= reach; ring++)                 // nearest first, so what is close is there first
                    for (int dz = -ring; dz <= ring; dz++)
                        for (int dx = -ring; dx <= ring; dx += Mathf.Abs(dz) == ring ? 1 : Mathf.Max(1, 2 * ring))
                        {
                            if ((dx * dx + dz * dz) * ChunkSize * ChunkSize > (s.range + 6f) * (s.range + 6f)) continue;
                            long key = Key(ex + dx, ez + dz);
                            if (!chunks[size].TryGetValue(key, out var chunk))
                            {
                                if (built && clock.Elapsed.TotalMilliseconds > 1.5) { complete = false; continue; }
                                clock.Start(); chunk = chunks[size][key] = Build(ex + dx, ez + dz, size); clock.Stop();
                                built = true;
                            }
                            chunk.used = frame;
                            if (chunk.kinds.Length > 0) list.Add(chunk);
                        }
                view.complete[size] = complete; view.cell[size] = new Vector2Int(ex, ez);
            }
            foreach (var chunk in view.near[size])
            {
                chunk.used = frame;
                float distance = Mathf.Max(0.4f, Mathf.Sqrt(chunk.bounds.SqrDistance(eye)));
                if (distance > s.range) continue;
                var b = chunk.bounds;
                if (size >= 1 && distance < 40f) b.Expand(6f);             // their shadows reach into the picture
                if (!GeometryUtility.TestPlanesAABB(planes, b)) continue;
                float pixels = s.large * zoom / distance;
                int level = pixels > 420f ? 0 : pixels > 150f ? 1 : pixels > 36f ? 2 : 3;
                foreach (int shape in chunk.kinds)
                {
                    int slot = shape * Levels + level;
                    var pile = piles[slot] ??= new Pile();
                    var stones = chunk.stones[shape];
                    for (int at = 0; at < stones.Length;)
                    {
                        if (pile.count == 0) pile.bounds = chunk.bounds; else pile.bounds.Encapsulate(chunk.bounds);
                        int take = Mathf.Min(stones.Length - at, Batch - pile.count);
                        Array.Copy(stones, at, pile.matrices, pile.count, take);
                        at += take; pile.count += take;
                        if (pile.count == Batch) Send(cam, size, shape, level, pile);
                    }
                }
            }
            // One call per shape and level of detail, whatever the number of chunks.
            for (int slot = 0; slot < piles.Length; slot++)
                if (piles[slot] != null && piles[slot].count > 0) Send(cam, size, slot / Levels, slot % Levels, piles[slot]);
        }
        LamarioDraw.Flush();
        if (frame - lastSweep > 120)
        {
            lastSweep = frame;
            for (int size = 0; size < chunks.Length; size++)
            {
                stale.Clear();
                foreach (var pair in chunks[size]) if (frame - pair.Value.used > 600) stale.Add(pair.Key);
                foreach (var key in stale) chunks[size].Remove(key);
                if (stale.Count > 0) foreach (var v in views.Values) v.complete[size] = false;       // never draw a list that names a dropped chunk
            }
        }
    }

    class Pile { public readonly Matrix4x4[] matrices = new Matrix4x4[Batch]; public int count; public Bounds bounds; }
    class View
    {
        public readonly List<Chunk>[] near = { new(), new(), new(), new() };
        public readonly Vector2Int[] cell = new Vector2Int[4];
        public readonly bool[] complete = new bool[4];
    }

    readonly Pile[] piles = new Pile[64 * Levels];
    readonly Dictionary<Camera, View> views = new Dictionary<Camera, View>();

    void Send(Camera cam, int size, int shape, int level, Pile pile)
    {
        var parameters = new RenderParams(shape < roundShapes ? round : broken)
        {
            camera = cam, layer = gameObject.layer, worldBounds = pile.bounds, receiveShadows = true, matProps = blocks[size],
            shadowCastingMode = level < 3 || size == 3 ? ShadowCastingMode.On : ShadowCastingMode.Off,
            lightProbeUsage = LightProbeUsage.Off
        };
        LamarioDraw.Instanced(parameters, meshes[shape * Levels + level], 0, pile.matrices, pile.count, 0);
        pile.count = 0;
    }

    // ---- weight ------------------------------------------------------------------------------------------------------

    const float Reach = 2.4f, LetGo = 4.5f, Underfoot = 1.15f, LetPebbleGo = 1.9f;
    int step;

    static long Id(int size, long chunk, int shape, int index) { unchecked { return ((chunk * 31 + size) * 31 + shape) * 4099 + index; } }

    void FixedUpdate()
    {
        if (!Application.isPlaying || meshes == null) return;
        // Moved stones are drawn where their bodies are; the ones left behind keep that place and lose their body.
        for (int i = loose.Count - 1; i >= 0; i--)
        {
            var l = loose[i];
            int size = (int)(l.key >> 60) & 3;
            bool gone = l.prop == null || !chunks[size].TryGetValue(ChunkKey(l.key), out _);
            if (!gone)
            {
                var chunk = chunks[size][ChunkKey(l.key)];
                if (!l.prop.Body.isKinematic && !l.prop.Body.IsSleeping()) { Fastest = Mathf.Max(Fastest, l.prop.Body.linearVelocity.magnitude); if (l.lay.x < 1e5f && (l.prop.transform.position - l.lay).sqrMagnitude > 0.0001f) { Shifted++; l.lay = Vector3.one * 1e6f; loose[i] = l; } }
                if (!l.prop.Body.isKinematic) { var m = l.prop.transform.localToWorldMatrix; chunk.stones[l.shape][l.index] = m; chunk.bounds.Encapsulate(new Bounds(m.GetColumn(3), Vector3.one)); }
                bool near = false; float let = chunk.stones[l.shape][l.index].GetColumn(0).sqrMagnitude < 0.09f * 0.09f ? LetPebbleGo : LetGo;
                foreach (var source in PhysicsContactSource.Active) if (source != null && (source.transform.position - l.prop.transform.position).sqrMagnitude < let * let) { near = true; break; }
                if (near || (!l.prop.Body.isKinematic && !l.prop.Body.IsSleeping())) continue;
            }
            taken.Remove(Id(size, ChunkKey(l.key), l.shape, l.index));
            if (l.prop != null) Destroy(l.prop.gameObject);
            loose.RemoveAt(i);
        }
        if (++step % 4 != 0) return;
        int given = 0;
        foreach (var source in PhysicsContactSource.Active)
        {
            if (source == null) continue;
            var at = source.transform.position;
            int cx = Mathf.FloorToInt(at.x / ChunkSize), cz = Mathf.FloorToInt(at.z / ChunkSize);
            for (int size = 0; size < Sizes.Length; size++)
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        long key = Key(cx + dx, cz + dz);
                        // Solid whether or not anyone is looking.
                        if (!chunks[size].TryGetValue(key, out var chunk)) chunk = chunks[size][key] = Build(cx + dx, cz + dz, size);
                        chunk.used = Time.frameCount;
                        for (int shape = 0; shape < chunk.stones.Length; shape++)
                            for (int i = 0; i < chunk.stones[shape].Length; i++)
                            {
                                Vector3 p = chunk.stones[shape][i].GetColumn(3);
                                bool small = chunk.stones[shape][i].GetColumn(0).sqrMagnitude < 0.09f * 0.09f;
                                float r = small ? Underfoot : Reach + Sizes[size].large * 0.5f;          // pebbles only where the feet are
                                if ((p - at).sqrMagnitude > r * r || loose.Count >= (small ? 260 : 200) || given >= 24) continue;
                                given++;
                                if (!taken.Add(Id(size, key, shape, i))) continue;
                                var prop = Give(chunk.stones[shape][i], shape);
                                if (small) { prop.ActivateSimulation(); prop.Body.maxLinearVelocity = 3.2f; prop.Body.Sleep(); }        // lies still until a sole touches it
                                loose.Add(new Loose { lay = p, prop = prop, key = Pack(size, key), shape = shape, index = i });
                            }
                    }
        }
    }

    // Two bits for the size, thirty each for the chunk.
    static long Pack(int size, long chunk) { return ((long)size << 60) | ((((chunk >> 32) + (1 << 28)) & 0x3fffffff) << 30) | (((long)(int)(uint)chunk + (1 << 28)) & 0x3fffffff); }
    static long ChunkKey(long packed) { return Key((int)((packed >> 30) & 0x3fffffff) - (1 << 28), (int)(packed & 0x3fffffff) - (1 << 28)); }

    WorldPhysicsProp Give(Matrix4x4 m, int shape)
    {
        var hull = meshes[shape * Levels + Levels - 1];
        if (volumes == null) volumes = new float[roundShapes + brokenShapes];
        if (volumes[shape] <= 0f)
        {
            var v = hull.vertices; var t = hull.triangles;
            for (int i = 0; i < t.Length; i += 3) volumes[shape] += Vector3.Dot(v[t[i]], Vector3.Cross(v[t[i + 1]], v[t[i + 2]])) / 6f;
            volumes[shape] = Mathf.Abs(volumes[shape]) * 1.06f;       // the coarse shape lies a little inside the fine one
        }
        var scale = m.lossyScale;
        return WorldPhysicsProp.CreateStone(transform, m, hull, volumes[shape] * scale.x * scale.y * scale.z);
    }
}
