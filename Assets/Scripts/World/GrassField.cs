using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Draws the real grass from the pack with GPU instancing, over the meadow AND the hills around it.
// Every tuft stands on HillTerrain's height. Chunks are made on demand around the camera:
//   detail chunks (4 m)   : near / mid / far models, dense, out to detailEnd
//   distant chunks (32 m) : the lightest real models, widened, from detailEnd out to grassEnd
[ExecuteAlways]
public class GrassField : MonoBehaviour
{
    [Serializable]
    public class Part
    {
        public Mesh mesh;
        public int submesh;
        public Material material;
        public Matrix4x4 local;
    }

    [Serializable]
    public class Plant
    {
        public Part[] parts;
        public float width; // metres across, only used by the distant layer
        [Range(0f, 2f)] public float bendability = 1f;
    }

    public float size = 80f; // kept so the saved scene still loads; the field is no longer a fixed square
    public Plant[] near;
    public Plant[] mid;
    public Plant[] far;
    public Plant[] tall;
    // Light seed-head grass (foxtail) mixed through the lawn, like the reference render.
    public Plant[] seeds;
    // Lightest real models, used beyond detailEnd.
    public Plant[] distant;

    // Loose fallen leaves, lying on the litter under trees close to the eye.
    public Plant[] leaves;
    public float leafDistance = 20f;

    // Little grass grows where trees take the light: it keeps to loose colonies, with bare leaf litter between them.
    static bool Shaded(float x, float z, System.Random r)
    {
        float shade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.62f, LamarioWorldData.Cover(x, z)));
        if (shade <= 0f) return false;
        float colony = Mathf.PerlinNoise(x * 0.19f + 211f, z * 0.19f + 97f) * 0.7f + Mathf.PerlinNoise(x * 0.62f + 31f, z * 0.62f + 5f) * 0.3f;
        float keep = Mathf.Lerp(1f, Mathf.SmoothStep(0.02f, 0.75f, Mathf.InverseLerp(0.56f, 0.78f, colony)) * 0.45f, shade);
        return r.NextDouble() > keep;
    }

    Group[] ScatterLeaves(System.Random r, float x0, float z0)
    {
        var placed = new List<Matrix4x4>[leaves.Length];
        for (int p = 0; p < placed.Length; p++) placed[p] = new List<Matrix4x4>();
        const int perSide = 8;
        const float step = ChunkSize / perSide;
        var origin = transform.position;
        for (int i = 0; i < perSide * perSide; i++)
        {
            float x = origin.x + x0 + (i % perSide + Next(r, 0f, 1f)) * step, z = origin.z + z0 + (i / perSide + Next(r, 0f, 1f)) * step;
            double roll = r.NextDouble();
            float yaw = Next(r, 0f, 360f), scale = Next(r, 0.8f, 1.2f);
            int kind = r.Next(leaves.Length);
            float drift = (Mathf.PerlinNoise(x * 0.4f + 71f, z * 0.4f + 13f) - 0.5f) * 0.7f;
            if (roll > Mathf.InverseLerp(0.25f, 0.75f, LamarioWorldData.Cover(x, z) + drift)) continue;
            float y = GroundSurface.Sample(x, z, out float flat);
            if (flat < 0.70f || Blocked(x, z)) continue;
            // Lie on the ground as it really runs here.
            const float d = 0.3f;
            var normal = new Vector3(GroundSurface.Height(x - d, z) - GroundSurface.Height(x + d, z), 2f * d,
                                     GroundSurface.Height(x, z - d) - GroundSurface.Height(x, z + d)).normalized;
            placed[kind].Add(Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale));
        }
        return ToGroups(leaves, placed);
    }

    // Logs, rocks and trunks the grass must not poke through: x, z, radius. Set by LamarioRiver.
    public Vector3[] solids;
    readonly List<Vector3> nearby = new List<Vector3>();

    void Gather(float x0, float z0, float span)
    {
        nearby.Clear();
        if (solids == null) return;
        foreach (var s in solids)
            if (s.x + s.z > x0 - 1f && s.x - s.z < x0 + span + 1f && s.y + s.z > z0 - 1f && s.y - s.z < z0 + span + 1f)
                nearby.Add(s);
    }

    bool Blocked(float x, float z)
    {
        if (Waterways.Edge(x, z) < 0.25f || HillTerrain.RockAt(x, z) < 1.2f) return true;
        foreach (var s in nearby)
            if ((x - s.x) * (x - s.x) + (z - s.y) * (z - s.y) < s.z * s.z) return true;
        return false;
    }

    [Header("Distances in metres")]
    public float nearDistance = 18f;
    public float midDistance = 55f;
    public float tallDistance = 55f;
    public float seedDistance = 45f;
    public float shadowDistance = 0f;
    public float detailEnd = 55f;
    public float grassEnd = 180f;

    [Header("Density")]
    public float farSpacing = 0.60f;
    public float farWiden = 2.2f;
    public float distantSpacing = 1.15f;
    public float distantTuftWidth = 0.85f;
    public int chunksPerFrame = 10;

    [Header("Horizon grass: very large, light tufts from grassEnd out to horizonEnd, so hills far away are still green")]
    public float horizonEnd = 420f;
    public float horizonSpacing = 2.6f;
    public float horizonTuftWidth = 1.6f;

    const float ChunkSize = 4f;
    const float DistantChunk = 32f;
    const int Batch = 1023;
    const float MinHeight = -300f;
    const float MaxHeight = 600f;
    const float HorizonChunk = 64f;

    class Group
    {
        public Part part;
        public Matrix4x4[] matrices;
        public Matrix4x4[] interactionMatrices;
        public Matrix4x4 partInverse;
        public Vector3 pivot;   // the plant's root in the part's own space
        public float bendability;
    }

    class Chunk
    {
        public Bounds bounds;
        public Group[] near, mid, far, tall, seed, leaves;
        public Group[] distant;
        public int lastUsed;
    }

    readonly Dictionary<long, Chunk> detail = new Dictionary<long, Chunk>();
    readonly Dictionary<long, Chunk> distantChunks = new Dictionary<long, Chunk>();
    readonly Dictionary<long, Chunk> horizonChunks = new Dictionary<long, Chunk>();
    readonly Dictionary<Plant, Bounds> modelBounds = new Dictionary<Plant, Bounds>();
    readonly List<long> stale = new List<long>();
    readonly Plane[] planes = new Plane[6];
    int budgetFrame = -1;
    int budget;
    int lastSweep;

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        if (Empty(near) || Empty(mid) || Empty(far) || Empty(tall)) return;
        if (Application.isPlaying)
        {
            nearDistance = Mathf.Max(nearDistance, 18f);
            midDistance = Mathf.Max(midDistance, 55f);
            detailEnd = Mathf.Max(detailEnd, 55f);
            tallDistance = Mathf.Max(tallDistance, 55f);
            seedDistance = Mathf.Max(seedDistance, 45f);
            shadowDistance = 20f;
            grassEnd = Mathf.Max(grassEnd, 180f);
            horizonEnd = Mathf.Min(Mathf.Max(horizonEnd, 350f), 360f);
            horizonSpacing = Mathf.Max(horizonSpacing, 3.2f);
            farWiden = Mathf.Min(farWiden, 2.2f);
            distantTuftWidth = Mathf.Min(distantTuftWidth, 0.85f);
            horizonTuftWidth = Mathf.Min(horizonTuftWidth, 1.6f);
            chunksPerFrame = Mathf.Clamp(chunksPerFrame, 8, 12);
            buildMillisecondsPerFrame = Mathf.Min(buildMillisecondsPerFrame, 2.0f);
        }
        detail.Clear();
        distantChunks.Clear();
        horizonChunks.Clear();
        modelBounds.Clear();
        RenderPipelineManager.beginCameraRendering += Draw;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        detail.Clear();
        distantChunks.Clear();
        horizonChunks.Clear();
    }

    static bool Empty(Plant[] plants)
    {
        return plants == null || plants.Length == 0;
    }

    static float Next(System.Random r, float min, float max)
    {
        return min + (float)r.NextDouble() * (max - min);
    }

    static long Key(int cx, int cz)
    {
        unchecked { return ((long)cx << 32) | (uint)cz; }
    }

    static int SeedFor(int cx, int cz, int salt)
    {
        unchecked { return cx * 73856093 ^ cz * 19349663 ^ salt * 83492791; }
    }

    // Broad patches of taller and shorter grass. Forest floor: no clearing, grass everywhere.
    static float PatchHeight(float x, float z)
    {
        float patch = Mathf.PerlinNoise(x * 0.3f + 50f + 1000f, z * 0.3f + 50f + 1000f);
        return Mathf.Lerp(0.8f, 1.6f, Mathf.InverseLerp(0.25f, 0.75f, patch));
    }

    static Group[] ToGroups(Plant[] plants, List<Matrix4x4>[] placed)
    {
        var groups = new List<Group>();
        for (int p = 0; p < plants.Length; p++)
        {
            if (placed[p].Count == 0) continue;
            foreach (var part in plants[p].parts)
            {
                var matrices = new Matrix4x4[placed[p].Count];
                for (int i = 0; i < matrices.Length; i++) matrices[i] = placed[p][i] * part.local;
                groups.Add(new Group
                {
                    part = part,
                    matrices = matrices,
                    interactionMatrices = new Matrix4x4[matrices.Length],
                    partInverse = part.local.inverse,
                    pivot = part.local.inverse.MultiplyPoint3x4(Vector3.zero),
                    bendability = plants[p].bendability
                });
            }
        }
        return groups.ToArray();
    }

    Bounds ModelBounds(Plant plant)
    {
        if (modelBounds.TryGetValue(plant, out var cached)) return cached;
        Bounds bounds = default;
        bool first = true;
        foreach (var part in plant.parts)
        {
            if (part == null || part.mesh == null || part.material == null) continue;
            Bounds meshBounds = part.mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = part.local.MultiplyPoint3x4(corner);
                if (first) { bounds = new Bounds(point, Vector3.zero); first = false; }
                else bounds.Encapsulate(point);
            }
        }
        modelBounds[plant] = bounds;
        return bounds;
    }

    static float BottomOffset(Bounds bounds, Quaternion rotation, Vector3 scale)
    {
        float lowest = float.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            lowest = Mathf.Min(lowest, (rotation * Vector3.Scale(corner, scale)).y);
        }
        return lowest == float.MaxValue ? 0f : lowest;
    }

    // Tufts lean a little towards the slope so they do not look pinned to a hillside.
    static Quaternion Lean(float x, float z)
    {
        return Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, HillTerrain.NormalAt(x, z)), 0.45f);
    }

    Group[] Scatter(System.Random r, Plant[] plants, float x0, float z0, float span, float spacing, float widen,
                    float taller, Quaternion lean)
    {
        var placed = new List<Matrix4x4>[plants.Length];
        for (int p = 0; p < placed.Length; p++) placed[p] = new List<Matrix4x4>();
        int perSide = Mathf.Max(1, Mathf.RoundToInt(span / spacing));
        float step = span / perSide;
        var origin = transform.position;
        for (int i = 0; i < perSide * perSide; i++)
        {
            float x = x0 + (i % perSide + Next(r, 0f, 1f)) * step;
            float z = z0 + (i / perSide + Next(r, 0f, 1f)) * step;
            float ground = GroundSurface.Sample(origin.x + x, origin.z + z, out float flat) - 0.03f;
            float height = PatchHeight(x, z) * Next(r, 0.8f, 1.2f);
            var scale = new Vector3(widen, height * taller, widen) * Next(r, 0.9f, 1.15f);
            if (flat < 0.74f) continue;   // bare rock on the cliffs, no grass
            if (Blocked(origin.x + x, origin.z + z)) continue;
            if (Shaded(origin.x + x, origin.z + z, r)) continue;
            int kind = r.Next(plants.Length);
            Quaternion rotation = lean * Quaternion.Euler(0f, Next(r, 0f, 360f), 0f);
            float y = ground - BottomOffset(ModelBounds(plants[kind]), rotation, scale);
            placed[kind].Add(Matrix4x4.TRS(origin + new Vector3(x, y, z), rotation, scale));
        }
        return ToGroups(plants, placed);
    }

    // Distant tufts are sized by each model's real width so the light models cover the ground evenly.
    Group[] ScatterDistant(System.Random r, float x0, float z0, Quaternion lean, float chunkSize, float spacing, float tuftWidth)
    {
        var placed = new List<Matrix4x4>[distant.Length];
        for (int p = 0; p < placed.Length; p++) placed[p] = new List<Matrix4x4>();
        int perSide = Mathf.Max(1, Mathf.RoundToInt(chunkSize / spacing));
        float step = chunkSize / perSide;
        var origin = transform.position;
        for (int i = 0; i < perSide * perSide; i++)
        {
            float x = x0 + (i % perSide + Next(r, 0f, 1f)) * step;
            float z = z0 + (i / perSide + Next(r, 0f, 1f)) * step;
            int kind = r.Next(distant.Length);
            float width = Mathf.Max(distant[kind].width, 0.05f);
            float s = tuftWidth / width * Next(r, 0.85f, 1.2f);
            var scale = new Vector3(s, s * 0.75f * PatchHeight(x, z), s);
            Quaternion rotation = lean * Quaternion.Euler(0f, Next(r, 0f, 360f), 0f);
            float y = GroundSurface.Sample(origin.x + x, origin.z + z, out float flat) - 0.03f;
            if (flat < 0.74f) continue;   // bare rock on the cliffs, no grass
            if (Waterways.Edge(origin.x + x, origin.z + z) < 0.8f || HillTerrain.RockAt(origin.x + x, origin.z + z) < 1.2f) continue;
            if (Shaded(origin.x + x, origin.z + z, r)) continue;
            y -= BottomOffset(ModelBounds(distant[kind]), rotation, scale);
            placed[kind].Add(Matrix4x4.TRS(origin + new Vector3(x, y, z), rotation, scale));
        }
        return ToGroups(distant, placed);
    }

    Bounds BoundsFor(float x0, float z0, float span, float margin)
    {
        var origin = transform.position;
        float lo = float.MaxValue, hi = float.MinValue;
        // Large chunks span hills, so sample the height on a finer grid or the culling box would miss the peaks.
        int n = span > 40f ? 6 : 2;
        for (int i = 0; i <= n; i++)
            for (int j = 0; j <= n; j++)
            {
                float h = HillTerrain.HeightAt(origin.x + x0 + span * i / n, origin.z + z0 + span * j / n);
                lo = Mathf.Min(lo, h);
                hi = Mathf.Max(hi, h);
            }
        lo -= 0.3f;
        hi += margin;
        return new Bounds(origin + new Vector3(x0 + span * 0.5f, (lo + hi) * 0.5f, z0 + span * 0.5f),
                          new Vector3(span + 1f, hi - lo, span + 1f));
    }

    Chunk MakeDetail(int cx, int cz)
    {
        var r = new System.Random(SeedFor(cx, cz, 1));
        float x0 = cx * ChunkSize;
        float z0 = cz * ChunkSize;
        var lean = Lean(transform.position.x + x0 + ChunkSize * 0.5f, transform.position.z + z0 + ChunkSize * 0.5f);
        Gather(transform.position.x + x0, transform.position.z + z0, ChunkSize);
        var chunk = new Chunk
        {
            bounds = BoundsFor(x0, z0, ChunkSize, 1.8f),
            // Consistent tuft proportions across near and mid so grass never shrinks or pops as you approach.
            near = LamarioMeadow.Stands ? new Group[0] : Scatter(r, near, x0, z0, ChunkSize, 0.22f, 1.25f, 1.3f, lean),
            mid = LamarioMeadow.Stands ? new Group[0] : Scatter(r, mid, x0, z0, ChunkSize, 0.42f, 1.6f, 1.3f, lean),
            far = LamarioMeadow.Stands || midDistance >= detailEnd ? new Group[0] : Scatter(r, far, x0, z0, ChunkSize, farSpacing, farWiden, 1.3f, lean),
            seed = LamarioMeadow.Stands || Empty(seeds) ? new Group[0] : Scatter(r, seeds, x0, z0, ChunkSize, 0.60f, 1.3f, 1f, lean)
        };

        // Seed heads and tall tufts grow in loose groups.
        var placed = new List<Matrix4x4>[tall.Length];
        for (int p = 0; p < placed.Length; p++) placed[p] = new List<Matrix4x4>();
        if (!LamarioMeadow.Stands && r.NextDouble() < 0.55)
        {
            float gx = x0 + Next(r, 0.5f, 3.5f);
            float gz = z0 + Next(r, 0.5f, 3.5f);
            int kind = r.Next(tall.Length);
            int count = r.Next(4, 12);
            var origin = transform.position;
            for (int i = 0; i < count; i++)
            {
                float px = gx + Next(r, -0.7f, 0.7f);
                float pz = gz + Next(r, -0.7f, 0.7f);
                float scale = Next(r, 0.75f, 1.2f);
                Quaternion rotation = lean * Quaternion.Euler(0f, Next(r, 0f, 360f), 0f);
                float py = GroundSurface.Sample(origin.x + px, origin.z + pz, out float flat) - 0.03f;
                if (flat < 0.74f || Waterways.Edge(origin.x + px, origin.z + pz) < 0.8f ||
                    Blocked(origin.x + px, origin.z + pz) || Shaded(origin.x + px, origin.z + pz, r)) continue;
                py -= BottomOffset(ModelBounds(tall[kind]), rotation, Vector3.one * scale);
                placed[kind].Add(Matrix4x4.TRS(origin + new Vector3(px, py, pz),
                    rotation, Vector3.one * scale));
            }
        }
        chunk.tall = ToGroups(tall, placed);
        chunk.leaves = Empty(leaves) ? new Group[0] : ScatterLeaves(new System.Random(SeedFor(cx, cz, 9)), x0, z0);
        return chunk;
    }

    Chunk MakeDistant(int cx, int cz, float chunkSize, int salt, float spacing, float tuftWidth)
    {
        var r = new System.Random(SeedFor(cx, cz, salt));
        float x0 = cx * chunkSize;
        float z0 = cz * chunkSize;
        var lean = Lean(transform.position.x + x0 + chunkSize * 0.5f, transform.position.z + z0 + chunkSize * 0.5f);
        return new Chunk
        {
            bounds = BoundsFor(x0, z0, chunkSize, chunkSize > 40f ? 6f : 1.6f),
            distant = ScatterDistant(r, x0, z0, lean, chunkSize, spacing, tuftWidth)
        };
    }

    // Chunk builds are limited by time as well as count: the first chunk each frame always goes ahead, and more follow only
    // while the frame's build time is still under buildMillisecondsPerFrame. Walking stays smooth instead of hitching.
    public float buildMillisecondsPerFrame = 5f;
    readonly System.Diagnostics.Stopwatch buildClock = new System.Diagnostics.Stopwatch();

    bool CanBuild()
    {
        if (budgetFrame != Time.frameCount)
        {
            budgetFrame = Time.frameCount;
            budget = chunksPerFrame;
            buildClock.Restart();
        }
        else if (buildClock.Elapsed.TotalMilliseconds > buildMillisecondsPerFrame) return false;
        if (budget <= 0) return false;
        budget--;
        return true;
    }

    void Sweep()
    {
        if (Time.frameCount - lastSweep < 240) return;
        lastSweep = Time.frameCount;
        SweepMap(detail);
        SweepMap(distantChunks);
        SweepMap(horizonChunks);
    }

    void SweepMap(Dictionary<long, Chunk> map)
    {
        stale.Clear();
        foreach (var pair in map)
            if (Time.frameCount - pair.Value.lastUsed > 400) stale.Add(pair.Key);
        foreach (var key in stale) map.Remove(key);
    }

    struct BatchKey : IEquatable<BatchKey>
    {
        public Part part;
        public bool shadows;
        public bool receive;
        public int detail;
        public bool Equals(BatchKey other) => ReferenceEquals(part, other.part) && shadows == other.shadows && receive == other.receive && detail == other.detail;
        public override bool Equals(object obj) => obj is BatchKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int h = part != null ? part.GetHashCode() : 0;
                h = (h * 397) ^ (shadows ? 1 : 0) ^ ((detail + 1) << 4);
                return (h * 397) ^ (receive ? 1 : 0);
            }
        }
    }

    class BatchBucket
    {
        public readonly List<Matrix4x4[]> pages = new List<Matrix4x4[]>(4);
        public int pageIndex;
        public int countInPage;
        public Bounds bounds;
        public bool hasBounds;

        public void Reset()
        {
            pageIndex = 0;
            countInPage = 0;
            hasBounds = false;
        }

        public void AddRange(Matrix4x4[] src, int len, Bounds chunkBounds)
        {
            if (len == 0) return;
            if (!hasBounds) { bounds = chunkBounds; hasBounds = true; }
            else bounds.Encapsulate(chunkBounds);

            int offset = 0;
            while (offset < len)
            {
                if (pageIndex >= pages.Count) pages.Add(new Matrix4x4[Batch]);
                var dst = pages[pageIndex];
                int space = Batch - countInPage;
                int take = Mathf.Min(space, len - offset);
                Array.Copy(src, offset, dst, countInPage, take);
                countInPage += take;
                offset += take;
                if (countInPage == Batch)
                {
                    pageIndex++;
                    countInPage = 0;
                }
            }
        }
    }

    readonly Dictionary<BatchKey, BatchBucket> frameBatches = new Dictionary<BatchKey, BatchBucket>(64);

    void FlushBatches(Camera cam)
    {
        foreach (var pair in frameBatches)
        {
            var bucket = pair.Value;
            if (!bucket.hasBounds) continue;
            var key = pair.Key;
            var parameters = new RenderParams(LamarioDraw.Shallow(key.part.material))
            {
                camera = cam,
                layer = gameObject.layer,
                worldBounds = bucket.bounds,
                receiveShadows = key.receive,
                forceMeshLod = key.detail,
                shadowCastingMode = key.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                lightProbeUsage = LightProbeUsage.Off
            };
            for (int p = 0; p < bucket.pageIndex; p++)
                LamarioDraw.Instanced(parameters, key.part.mesh, key.part.submesh, bucket.pages[p], Batch, 0);
            if (bucket.countInPage > 0)
                LamarioDraw.Instanced(parameters, key.part.mesh, key.part.submesh, bucket.pages[bucket.pageIndex], bucket.countInPage, 0);
            bucket.Reset();
        }
    }

    static readonly Unity.Profiling.ProfilerMarker Drawing = new Unity.Profiling.ProfilerMarker("Lamario Grass");

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        using var timed = Drawing.Auto();
        if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var eye = cam.transform.position;
        var origin = transform.position;
        float ex = eye.x - origin.x;
        float ez = eye.z - origin.z;
        Sweep();
        foreach (var bucket in frameBatches.Values) bucket.Reset();

        // Where the meadow of blades (LamarioMeadow) stands, only fallen leaves are drawn from here.
        bool blades = LamarioMeadow.Stands;
        float detailEnd = blades ? leafDistance + ChunkSize : this.detailEnd;
        // Detail chunks around the camera.
        int reach = Mathf.CeilToInt(detailEnd / ChunkSize) + 1;
        int ecx = Mathf.FloorToInt(ex / ChunkSize);
        int ecz = Mathf.FloorToInt(ez / ChunkSize);
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            int cx = ecx + dx, cz = ecz + dz;
            float mx = (cx + 0.5f) * ChunkSize - ex;
            float mz = (cz + 0.5f) * ChunkSize - ez;
            float centre = Mathf.Sqrt(mx * mx + mz * mz);
            if (centre >= detailEnd) continue;

            var rough = new Bounds(origin + new Vector3((cx + 0.5f) * ChunkSize, 0f, (cz + 0.5f) * ChunkSize),
                                   new Vector3(ChunkSize + 1f, MaxHeight - MinHeight, ChunkSize + 1f));
            if (!GeometryUtility.TestPlanesAABB(planes, rough)) continue;

            long key = Key(cx, cz);
            if (!detail.TryGetValue(key, out var chunk))
            {
                if (!CanBuild()) continue;
                chunk = MakeDetail(cx, cz);
                detail[key] = chunk;
            }
            chunk.lastUsed = Time.frameCount;
            if (!GeometryUtility.TestPlanesAABB(planes, chunk.bounds)) continue;

            float distance = Mathf.Sqrt(chunk.bounds.SqrDistance(eye));
            var grass = distance < nearDistance ? chunk.near : distance < midDistance ? chunk.mid : chunk.far;
            bool shadows = distance < shadowDistance;
            if (!blades) Submit(cam, chunk, grass, shadows, true, true, distance);
            if (distance < leafDistance) Submit(cam, chunk, chunk.leaves, distance < 9f, true, false, distance);
            if (!blades && distance < tallDistance) Submit(cam, chunk, chunk.tall, shadows, true, true, distance);
            if (!blades && distance < seedDistance) Submit(cam, chunk, chunk.seed, shadows, true, true, distance);
        }

        // Distant chunks: the lightest real models, widened. A chunk is drawn when ANY part of it lies beyond the range it
        // continues from (it used to be dropped by its centre alone, which left bare patches just past detailEnd).
        if (!blades && !Empty(distant))
        {
            DrawRing(cam, eye, origin, ex, ez, DistantChunk, detailEnd, grassEnd, distantChunks, 2, Mathf.Min(distantSpacing, 1f), distantTuftWidth);
            // Horizon: huge light tufts so far-away hills are still covered, out to horizonEnd.
            DrawRing(cam, eye, origin, ex, ez, HorizonChunk, grassEnd, horizonEnd, horizonChunks, 3, horizonSpacing, horizonTuftWidth);
        }
        FlushBatches(cam);
        LamarioDraw.Flush();
    }

    void DrawRing(Camera cam, Vector3 eye, Vector3 origin, float ex, float ez, float chunkSize, float from, float to,
                  Dictionary<long, Chunk> map, int salt, float spacing, float tuftWidth)
    {
        float corner = chunkSize * 0.7072f;
        int reach = Mathf.CeilToInt(to / chunkSize) + 1;
        int cx0 = Mathf.FloorToInt(ex / chunkSize);
        int cz0 = Mathf.FloorToInt(ez / chunkSize);
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            int cx = cx0 + dx, cz = cz0 + dz;
            float mx = (cx + 0.5f) * chunkSize - ex;
            float mz = (cz + 0.5f) * chunkSize - ez;
            float centre = Mathf.Sqrt(mx * mx + mz * mz);
            if (centre + corner < from || centre - corner > to) continue;

            var rough = new Bounds(origin + new Vector3((cx + 0.5f) * chunkSize, 0f, (cz + 0.5f) * chunkSize),
                                   new Vector3(chunkSize + 1f, MaxHeight - MinHeight, chunkSize + 1f));
            if (!GeometryUtility.TestPlanesAABB(planes, rough)) continue;

            long key = Key(cx, cz);
            if (!map.TryGetValue(key, out var chunk))
            {
                if (!CanBuild()) continue;
                chunk = MakeDistant(cx, cz, chunkSize, salt, spacing, tuftWidth);
                map[key] = chunk;
            }
            chunk.lastUsed = Time.frameCount;
            if (!GeometryUtility.TestPlanesAABB(planes, chunk.bounds)) continue;
            Submit(cam, chunk, chunk.distant, false, true, false, Mathf.Sqrt(chunk.bounds.SqrDistance(eye)));
        }
    }

    void Submit(Camera cam, Chunk chunk, Group[] groups, bool shadows, bool receive, bool contactResponse, float distance)
    {
        bool affected = contactResponse && LamarioTouch.Map == null && PhysicsInteractionField.Affects(chunk.bounds, 2f);
        foreach (var group in groups)
        {
            Matrix4x4[] matrices = affected && group.bendability > 0f
                ? InteractingMatrices(group)
                : group.matrices;
            if (matrices.Length == 0) continue;
            var key = new BatchKey { part = group.part, shadows = shadows, receive = receive, detail = HillScatter.DetailFor(group.part.mesh, distance) };
            if (!frameBatches.TryGetValue(key, out var bucket))
            {
                bucket = new BatchBucket();
                frameBatches[key] = bucket;
            }
            bucket.AddRange(matrices, matrices.Length, chunk.bounds);
        }
    }

    static Matrix4x4[] InteractingMatrices(Group group)
    {
        for (int i = 0; i < group.matrices.Length; i++)
        {
            Matrix4x4 original = group.matrices[i];
            Vector3 position = original.MultiplyPoint3x4(group.pivot);
            Vector3 bend = PhysicsInteractionField.EvaluateBend(position, group.bendability);
            if (bend.sqrMagnitude < 0.0001f)
            {
                group.interactionMatrices[i] = original;
                continue;
            }

            Matrix4x4 root = original * group.partInverse;   // only needed for the tufts that actually bend
            Quaternion lean = Quaternion.FromToRotation(Vector3.up, (Vector3.up + bend).normalized);
            group.interactionMatrices[i] = Matrix4x4.TRS(position, lean * root.rotation, root.lossyScale) * group.part.local;
        }
        return group.interactionMatrices;
    }
}
