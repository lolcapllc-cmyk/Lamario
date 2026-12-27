using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Woodland floor on the hills: shrubs, flowers, tall grasses and fallen logs, all real models from the
// asset packs, scattered in chunks around the camera with GPU instancing. The hand-placed meadow
// (the square inside HillTerrain.ClearHalf) is left alone. Layers are set up by ForestHills.
[ExecuteAlways]
public class HillScatter : MonoBehaviour
{
    [Serializable]
    public class Layer
    {
        public string name;
        public GrassField.Plant[] plants;
        public float spacing = 10f;      // one candidate per spacing x spacing square
        public float chance = 0.5f;      // share of candidates actually planted
        public float minScale = 0.8f;
        public float maxScale = 1.3f;
        public float drawDistance = 120f;
        public float maxGround = 60f;    // not planted above this height
        public float maxSlope = 0.7f;    // minimum normal.y
        [Range(-1f, 1f)] public float shade;   // -1: only in the open, 1: only under trees, 0: anywhere
        public bool patchy;              // grow in clumps instead of evenly
        public bool upright = true;      // false: lie flat, rotated randomly (logs)
        public bool dynamicPhysics;      // promote this GPU-scattered layer to real rigidbody props near gameplay
        public bool collisionProxies;    // invisible static colliders for scattered stumps and solid landmarks
    }

    public Layer[] layers;
    public int chunksPerFrame = 6;
    // Chunk builds are also limited by time: the first one each frame always goes ahead, more follow only while the
    // frame's build time is under this many milliseconds. Same approach as GrassField, so turning the camera cannot hitch.
    public float buildMillisecondsPerFrame = 2.5f;
    readonly System.Diagnostics.Stopwatch buildClock = new System.Diagnostics.Stopwatch();

    const float ChunkSize = 16f;
    const int Batch = 1023;

    class Group
    {
        public GrassField.Part part;
        public Matrix4x4[] matrices;
        public Matrix4x4[] roots;
        public Matrix4x4[] renderedMatrices;
        public Matrix4x4 partLocal;
        public WorldPhysicsProp[] physicsProps;
        public float bendability;
        public int layer;
    }

    class Solid { public GrassField.Plant plant; public Matrix4x4[] roots; public WorldPhysicsProp[] props; public bool logs, rocks; }

    class Chunk
    {
        public Bounds bounds;
        public Group[][] groups; // per layer
        public int lastUsed;
        public bool hasPersistentPhysics;
        public readonly List<WorldPhysicsProp> physicsProps = new List<WorldPhysicsProp>();
        public readonly List<Solid> solids = new List<Solid>(); public bool solid;
        public int asked = -1; public bool stirred;        // has anything here been touched or moved? asked again when some prop changes
    }

    readonly Dictionary<long, Chunk> chunks = new Dictionary<long, Chunk>();
    readonly List<long> stale = new List<long>();
    readonly Plane[] planes = new Plane[6];
    int budgetFrame = -1;
    int budget;
    int lastSweep;
    float farthest;

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        chunks.Clear();
        batches.Clear(); ring.Clear(); at.x = int.MinValue; next = 0;
        if (layers == null || layers.Length == 0) return;
        farthest = 0f;
        foreach (var layer in layers)
        {
            if (layer == null || layer.plants == null || layer.plants.Length == 0) return;
            if (Application.isPlaying)
            {
                // Seen until it is about five pixels tall on a 1080p screen, then it eases out (LamPlace in LamarioCommon.hlsl). Rocks, logs
                // and shrubs used to stop at 170 m, which left the far hills bare and smooth, as if painted.
                float tall = 0f;
                foreach (var plant in layer.plants) if (Usable(plant)) { var size = BoxOf(plant).size; tall = Mathf.Max(tall, Mathf.Max(size.y, Mathf.Min(size.x, size.z))); }
                layer.drawDistance = Mathf.Clamp(tall * layer.maxScale * 935f / 5f, 40f, 280f);
            }
            farthest = Mathf.Max(farthest, layer.drawDistance);
        }
        if (Application.isPlaying)
        {
            chunksPerFrame = Mathf.Clamp(chunksPerFrame, 6, 8);
            buildMillisecondsPerFrame = Mathf.Min(buildMillisecondsPerFrame, 2.0f);
        }
        RenderPipelineManager.beginCameraRendering += Draw;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        foreach (var chunk in chunks.Values)
            ReleasePhysicsProps(chunk);
        chunks.Clear();
    }

    const float SolidWithin = 36f, SolidUntil = 60f;
    static readonly Unity.Profiling.ProfilerMarker Solids = new Unity.Profiling.ProfilerMarker("Lamario Solids");

    // Every stick and stone has a body, but only around those who could touch it. What was moved stays as it lies.
    void Update()
    {
        if (!Application.isPlaying || chunks.Count == 0) return;
        using var timed = Solids.Auto();
        var main = Camera.main; var sources = PhysicsContactSource.Active; bool made = false;
        foreach (var chunk in chunks.Values)
        {
            if (chunk.solids.Count == 0) continue;
            float near = main != null ? Flat(chunk.bounds, main.transform.position) : float.MaxValue;
            for (int i = 0; i < sources.Count; i++) if (sources[i] != null) near = Mathf.Min(near, Flat(chunk.bounds, sources[i].transform.position));
            if (!chunk.solid && near < SolidWithin && (!made || near < 10f)) { Solidify(chunk); made = true; }      // one square a frame, at once when it is underfoot
            else if (chunk.solid && near > SolidUntil) Loosen(chunk);
        }
    }

    static float Flat(Bounds b, Vector3 p)
    {
        float x = Mathf.Max(Mathf.Abs(b.center.x - p.x) - b.extents.x, 0f), z = Mathf.Max(Mathf.Abs(b.center.z - p.z) - b.extents.z, 0f);
        return Mathf.Sqrt(x * x + z * z);
    }

    void Solidify(Chunk chunk)
    {
        chunk.solid = true;
        foreach (var some in chunk.solids)
        {
            Bounds modelBounds = BoxOf(some.plant);
            for (int i = 0; i < some.roots.Length; i++)
            {
                if (some.props[i] != null) continue;              // moved earlier, and still where it was left
                // Its own shape and weight. The box, ball or post is only for a model nobody has measured yet.
                var prop = WorldPhysicsProp.CreateFitted(some.logs ? "Fallen Log Physics" : some.rocks ? "Loose Rock Physics" : "Environmental Collider",
                    transform, some.roots[i], some.plant, some.logs ? EnvironmentalPropKind.WoodLog : some.rocks ? EnvironmentalPropKind.LooseRock : EnvironmentalPropKind.Static);
                if (prop == null)
                    prop = some.logs ? WorldPhysicsProp.CreateLogProxy(transform, some.roots[i], modelBounds)
                         : some.rocks ? WorldPhysicsProp.CreateRockProxy(transform, some.roots[i], modelBounds, some.plant.parts[0].mesh, some.plant.parts[0].local)
                         : WorldPhysicsProp.CreateStaticProxy(transform, some.roots[i], modelBounds);
                some.props[i] = prop; chunk.physicsProps.Add(prop);
            }
        }
        chunk.asked = -1;
    }

    static void Loosen(Chunk chunk)
    {
        chunk.solid = false;
        foreach (var some in chunk.solids)
            for (int i = 0; i < some.props.Length; i++)
                if (some.props[i] != null && !some.props[i].HasPersistentState) { chunk.physicsProps.Remove(some.props[i]); DestroyProp(some.props[i].gameObject); some.props[i] = null; }
        chunk.asked = -1;
    }

    static void ReleasePhysicsProps(Chunk chunk)
    {
        foreach (var prop in chunk.physicsProps)
            if (prop != null) DestroyProp(prop.gameObject);
        chunk.physicsProps.Clear();
    }

    static bool HasMovedPhysicsProps(Chunk chunk)
    {
        if (chunk.asked == WorldPhysicsProp.Changes) return chunk.stirred;
        chunk.asked = WorldPhysicsProp.Changes; chunk.stirred = false;
        foreach (var prop in chunk.physicsProps)
            if (prop != null && prop.HasPersistentState) { chunk.stirred = true; break; }
        return chunk.stirred;
    }

    static Bounds PhysicsBounds(Chunk chunk)
    {
        Bounds bounds = chunk.bounds;
        if (!HasMovedPhysicsProps(chunk)) return bounds;
        foreach (var prop in chunk.physicsProps)
            if (prop != null && prop.HasPersistentState) bounds.Encapsulate(prop.PhysicsBounds);
        return bounds;
    }

    static void DestroyProp(GameObject go)
    {
        if (Application.isPlaying) Destroy(go);
        else DestroyImmediate(go);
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

    Chunk Make(int cx, int cz)
    {
        var origin = transform.position;
        float x0 = cx * ChunkSize;
        float z0 = cz * ChunkSize;
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i <= 2; i++)
            for (int j = 0; j <= 2; j++)
            {
                float h = HillTerrain.HeightAt(origin.x + x0 + i * ChunkSize * 0.5f, origin.z + z0 + j * ChunkSize * 0.5f);
                low = Mathf.Min(low, h);
                high = Mathf.Max(high, h);
            }
        var chunk = new Chunk
        {
            bounds = new Bounds(origin + new Vector3(x0 + ChunkSize * 0.5f, (low + high) * 0.5f + 1f, z0 + ChunkSize * 0.5f),
                                new Vector3(ChunkSize + 6f, high - low + 8f, ChunkSize + 6f)),
            groups = new Group[layers.Length][]
        };

        // Trees first, then logs and rocks, then ever smaller things, each keeping clear of what is already there.
        var taken = new List<Footprint.Disc>();
        var candidate = new List<Footprint.Disc>();
        FarForest.Trunks(origin.x + x0 - 4f, origin.z + z0 - 4f, ChunkSize + 8f, taken);
        var order = new int[layers.Length];
        for (int l = 0; l < order.Length; l++) order[l] = l;
        Array.Sort(order, (a, b) =>
        {
            int byRank = Rank(layers[a]).CompareTo(Rank(layers[b]));
            return byRank != 0 ? byRank : a.CompareTo(b);
        });

        foreach (int l in order)
        {
            var layer = layers[l];
            int rank = Rank(layer);
            var r = new System.Random(SeedFor(cx, cz, 10 + l));
            var placed = new List<Matrix4x4>[layer.plants.Length];
            for (int p = 0; p < placed.Length; p++) placed[p] = new List<Matrix4x4>();
            int perSide = Mathf.Max(1, Mathf.RoundToInt(ChunkSize / layer.spacing));
            float step = ChunkSize / perSide;
            for (int i = 0; i < perSide * perSide; i++)
            {
                float x = x0 + (i % perSide + Next(r, 0.1f, 0.9f)) * step;
                float z = z0 + (i / perSide + Next(r, 0.1f, 0.9f)) * step;
                double roll = r.NextDouble();
                float yaw = Next(r, 0f, 360f);
                float scale = Next(r, layer.minScale, layer.maxScale);
                int kind = r.Next(layer.plants.Length);
                if (!Usable(layer.plants[kind])) continue;   // its models were deleted or are missing: leave a gap rather than throw

                float wx = origin.x + x, wz = origin.z + z;
                if (Mathf.Abs(wx) < HillTerrain.ClearHalf && Mathf.Abs(wz) < HillTerrain.ClearHalf) continue;
                float chance = layer.chance;
                if (layer.patchy)
                    chance *= Mathf.InverseLerp(0.35f, 0.7f, Mathf.PerlinNoise(wx * 0.025f + l * 17f, wz * 0.025f + 300f));
                if (layer.shade != 0f)
                {
                    float cover = LamarioWorldData.Cover(wx, wz);
                    chance *= Mathf.Lerp(1f, layer.shade > 0f ? Mathf.InverseLerp(0.15f, 0.55f, cover) : Mathf.InverseLerp(0.62f, 0.25f, cover), Mathf.Abs(layer.shade));
                }
                if (roll > chance) continue;
                float ground = GroundSurface.Sample(wx, wz, out float meshNormalY);
                if (ground > layer.maxGround || HillTerrain.RockAt(wx, wz) < 1.6f) continue;
                var normal = HillTerrain.NormalAt(wx, wz);
                string candidateLayerName = layer.name ?? "";
                bool stumpLayer = candidateLayerName.IndexOf("stump", StringComparison.OrdinalIgnoreCase) >= 0;
                bool rockLayer = candidateLayerName.IndexOf("rock", StringComparison.OrdinalIgnoreCase) >= 0;
                bool logLayer = candidateLayerName.IndexOf("log", StringComparison.OrdinalIgnoreCase) >= 0;
                bool rubbleLayer = candidateLayerName.IndexOf("rubble", StringComparison.OrdinalIgnoreCase) >= 0;
                bool vegetationLayer = rank == Footprint.Small || rank == Footprint.Bush;
                float minimumNormal = Mathf.Max(layer.maxSlope, vegetationLayer ? 0.68f : 0f);
                // Loose solids must stay on terrain that can actually support them. Earlier layer
                // values let rocks onto 60-degree faces and allowed logs onto slopes where gravity
                // would roll them off as soon as their Rigidbody woke up.
                if (rockLayer || rubbleLayer || stumpLayer) minimumNormal = Mathf.Max(minimumNormal, 0.95f);
                if (logLayer) minimumNormal = Mathf.Max(minimumNormal, 0.97f);
                if (Mathf.Min(normal.y, meshNormalY) < minimumNormal) continue;

                Quaternion rotation = layer.upright
                    ? Quaternion.Euler(0f, yaw, 0f)
                    : Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, yaw, 0f);
                if (Waterways.Edge(wx, wz) < Waterways.Margin(rank)) continue;

                var box = BoxOf(layer.plants[kind]);
                float supportRadius = Mathf.Max(box.extents.x, box.extents.z) * scale;
                if (rockLayer || logLayer || stumpLayer || rubbleLayer)
                {
                    float reliefLimit = logLayer ? 0.30f : stumpLayer ? 0.40f : 0.55f;
                    if (supportRadius < 0.1f || SupportRelief(wx, wz, supportRadius) > reliefLimit) continue;
                }
                Vector3 offset = rotation * (box.center * scale);
                bool alongX = box.size.x >= box.size.z;
                Vector3 axis = rotation * (alongX ? Vector3.right : Vector3.forward);
                candidate.Clear();
                Footprint.Add(candidate, new Vector2(wx + offset.x, wz + offset.z), new Vector2(axis.x, axis.z).normalized,
                              Mathf.Max(box.extents.x, box.extents.z) * scale, Mathf.Min(box.extents.x, box.extents.z) * scale, rank);
                // Big solid things stay inside their own chunk, so neighbouring chunks cannot collide.
                if (rank == Footprint.Solid && !Inside(candidate, origin.x + x0, origin.z + z0)) continue;
                if (!Footprint.Clear(taken, candidate)) continue;
                if (rank != Footprint.Litter) taken.AddRange(candidate);

                // Stand it on the real ground mesh (not the smooth curve it was cut from, which can be a third of a metre
                // different between the mesh's vertices). Logs, rocks and stumps are laid on a plane fitted to the ground under
                // them and sunk a little; shrubs and plants stand on the lowest ground under their footprint.
                var along = new Vector2(axis.x, axis.z).normalized;
                float halfLong = Mathf.Max(box.extents.x, box.extents.z) * scale;
                float halfShort = Mathf.Min(box.extents.x, box.extents.z) * scale;
                var footCentre = new Vector2(wx + offset.x, wz + offset.z);
                float rest;
                if (rank == Footprint.Solid)
                {
                    float mean = HillTerrain.Fit(footCentre.x, footCentre.y, along, halfLong * 0.8f, Mathf.Max(halfShort * 0.8f, 0.15f),
                                                 out Vector3 fitted, out float lowest);
                    if (!layer.upright) rotation = Quaternion.FromToRotation(Vector3.up, fitted) * Quaternion.Euler(0f, yaw, 0f);
                    float height = Mathf.Max(box.size.y * scale, 0.1f);
                    rest = mean - Mathf.Clamp(height * 0.2f, 0.06f, 0.45f);
                    rest = Mathf.Max(rest, lowest - 0.6f);
                    float place = rest - BottomOffset(box, rotation, Vector3.one * scale);
                    if (Seat(layer.plants[kind], rotation, scale, wx, wz, height, out float seat))
                    {
                        if (float.IsNaN(seat)) continue;                // no way to lay it here without air under it
                        place = seat;
                    }
                    placed[kind].Add(Matrix4x4.TRS(origin + new Vector3(x, place, z), rotation, Vector3.one * scale));
                    continue;
                }
                else
                {
                    var across = new Vector2(-along.y, along.x);
                    rest = Resting(footCentre, along, across, halfLong, halfShort) - 0.05f;
                    rest = Mathf.Max(rest, ground - 1f);
                }
                float bottomOffset = BottomOffset(box, rotation, Vector3.one * scale);
                placed[kind].Add(Matrix4x4.TRS(origin + new Vector3(x, rest - bottomOffset, z),
                                               rotation, Vector3.one * scale));
            }

            var groups = new List<Group>();
            string layerName = layer.name ?? "";
            for (int p = 0; p < layer.plants.Length; p++)
            {
                if (placed[p].Count == 0) continue;
                var roots = placed[p].ToArray();
                WorldPhysicsProp[] physicsProps = null;
                bool rocks = layerName.IndexOf("rock", StringComparison.OrdinalIgnoreCase) >= 0;
                bool logs = layerName.IndexOf("log", StringComparison.OrdinalIgnoreCase) >= 0 || (layer.dynamicPhysics && !rocks);
                bool staticColliders = layer.collisionProxies || layerName.IndexOf("stump", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       layerName.IndexOf("rubble", StringComparison.OrdinalIgnoreCase) >= 0;
                if ((logs || rocks || staticColliders) && Application.isPlaying)
                {
                    // Made solid only while someone is near enough to touch it: see Solidify.
                    physicsProps = new WorldPhysicsProp[roots.Length];
                    chunk.solids.Add(new Solid { plant = layer.plants[p], roots = roots, props = physicsProps, logs = logs, rocks = rocks });
                    if (roots.Length > 0) chunk.hasPersistentPhysics = true;
                }
                foreach (var part in layer.plants[p].parts)
                {
                    if (!Valid(part)) continue;
                    var matrices = new Matrix4x4[roots.Length];
                    for (int i = 0; i < matrices.Length; i++) matrices[i] = roots[i] * part.local;
                    groups.Add(new Group
                    {
                        part = part,
                        matrices = matrices,
                        roots = roots,
                        renderedMatrices = new Matrix4x4[roots.Length],
                        partLocal = part.local,
                        physicsProps = physicsProps,
                        layer = l,
                        bendability = rank == Footprint.Small || rank == Footprint.Bush ? 0.92f :
                                      rank == Footprint.Litter ? 0.52f : 0f
                    });
                }
            }
            chunk.groups[l] = groups.ToArray();
        }
        return chunk;
    }

    /// <summary>Everything standing in one 16 m square, for the checks.</summary>
    public IEnumerable<(Layer layer, GrassField.Plant plant, Matrix4x4 root)> Census(int cx, int cz)
    {
        var chunk = Make(cx, cz);
        for (int l = 0; l < layers.Length; l++)
        {
            Matrix4x4[] last = null;
            foreach (var g in chunk.groups[l])
            {
                if (ReferenceEquals(g.roots, last)) continue;       // the next part of the same models
                last = g.roots; GrassField.Plant plant = null;
                foreach (var p in layers[l].plants) if (Array.IndexOf(p.parts, g.part) >= 0) plant = p;
                foreach (var m in g.roots) yield return (layers[l], plant, m);
            }
        }
    }

    static int Rank(Layer layer)
    {
        string n = layer.name ?? "";
        if (n.Contains("log") || n.Contains("rocks") || n.Contains("stumps") || n.Contains("rubble"))
            return Footprint.Solid;
        if (n.Contains("shrubs")) return Footprint.Bush;
        if (n.Contains("sticks") || n.Contains("litter")) return Footprint.Litter;
        return Footprint.Small;
    }

    // The lowest ground under a model's footprint, on the real ground mesh: the middle and points along its length and width.
    static float Resting(Vector2 centre, Vector2 along, Vector2 across, float length, float width)
    {
        float low = HillTerrain.SurfaceAt(centre.x, centre.y);
        for (int s = -1; s <= 1; s += 2)
        {
            var a = centre + along * (length * 0.85f * s);
            var b = centre + across * (width * 0.85f * s);
            var c = centre + along * (length * 0.45f * s);
            var d = centre + across * (width * 0.45f * s);
            low = Mathf.Min(low, Mathf.Min(HillTerrain.SurfaceAt(a.x, a.y), HillTerrain.SurfaceAt(b.x, b.y)));
            low = Mathf.Min(low, Mathf.Min(HillTerrain.SurfaceAt(c.x, c.y), HillTerrain.SurfaceAt(d.x, d.y)));
        }
        return low;
    }

    // The real underside of a model, from its solid shape: points in the model's own space.
    readonly Dictionary<GrassField.Plant, Vector3[]> undersides = new Dictionary<GrassField.Plant, Vector3[]>();
    readonly float[] rim = new float[12];

    Vector3[] Underside(GrassField.Plant plant)
    {
        if (undersides.TryGetValue(plant, out var known)) return known;
        var points = new List<Vector3>();
        foreach (var part in plant.parts)
        {
            if (!Valid(part)) continue;
            var shape = LamarioShapes.Of(part.mesh);
            if (shape != null)
                foreach (var hull in shape.hulls) foreach (var v in hull.vertices) points.Add(part.local.MultiplyPoint3x4(v * shape.unit));
            if (part.mesh.isReadable)
            {
                var all = part.mesh.vertices; int step = Mathf.Max(1, all.Length / 700);
                for (int i = 0; i < all.Length; i += step) points.Add(part.local.MultiplyPoint3x4(all[i]));
            }
        }
        return undersides[plant] = points.ToArray();
    }

    // How high a solid thing must lie so that it sits in the ground all the way round. NaN: the ground is too uneven for it here.
    bool Seat(GrassField.Plant plant, Quaternion rotation, float scale, float wx, float wz, float height, out float seat)
    {
        seat = 0f; var points = Underside(plant);
        if (points.Length < 8) return false;
        float lowest = float.MaxValue; for (int s = 0; s < 12; s++) rim[s] = float.MaxValue;
        var middle = rotation * (BoxOf(plant).center * scale); var half = BoxOf(plant).extents * scale; float wide = Mathf.Max(half.x, half.z), slim = Mathf.Max(Mathf.Min(half.x, half.z), 0.02f);
        foreach (var point in points)
        {
            var p = rotation * (point * scale);
            float gap = p.y - HillTerrain.SurfaceAt(wx + p.x, wz + p.z);
            lowest = Mathf.Min(lowest, gap);
            float dx = p.x - middle.x, dz = p.z - middle.z;
            if (dx * dx + dz * dz < slim * slim * 0.2f) continue;
            int s = Mathf.Clamp((int)((Mathf.Atan2(dz, dx) / (2f * Mathf.PI) + 0.5f) * 12f), 0, 11);
            rim[s] = Mathf.Min(rim[s], gap);
        }
        for (int s = 0; s < 12; s++) if (rim[s] == float.MaxValue) rim[s] = lowest;
        Array.Sort(rim);
        // Ten of twelve directions go a little into the earth; it is never buried by more than half.
        float sink = Mathf.Max(rim[9] + 0.03f, lowest + Mathf.Clamp(height * 0.12f, 0.03f, 0.25f));
        if (sink - lowest > height * 0.62f) { seat = float.NaN; return true; }
        seat = -sink;
        return true;
    }

    static float SupportRelief(float x, float z, float radius)
    {
        float low = HillTerrain.SurfaceAt(x, z), high = low;
        for (int i = 0; i < 8; i++)
        {
            float angle = i * Mathf.PI * 0.25f;
            float y = HillTerrain.SurfaceAt(x + Mathf.Cos(angle) * radius, z + Mathf.Sin(angle) * radius);
            low = Mathf.Min(low, y);
            high = Mathf.Max(high, y);
        }
        return high - low;
    }

    static bool Inside(List<Footprint.Disc> discs, float x0, float z0)
    {
        foreach (var d in discs)
            if (d.p.x - d.r < x0 || d.p.x + d.r > x0 + ChunkSize || d.p.y - d.r < z0 || d.p.y + d.r > z0 + ChunkSize)
                return false;
        return true;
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

    readonly Dictionary<GrassField.Plant, Bounds> boxes = new Dictionary<GrassField.Plant, Bounds>();

    // A part can be drawn only while its mesh and material still exist (Unity's == also catches destroyed objects).
    static bool Valid(GrassField.Part part)
    {
        if (part == null || part.mesh == null || part.material == null) return false;
        string meshName = part.mesh.name;
        if (meshName.IndexOf("Stone_10", StringComparison.OrdinalIgnoreCase) >= 0 ||
            meshName.IndexOf("Rock_Stone10", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        return true;
    }

    static bool Usable(GrassField.Plant plant)
    {
        if (plant == null || plant.parts == null) return false;
        foreach (var part in plant.parts)
            if (Valid(part)) return true;
        return false;
    }

    // The space a model really takes up, measured from its meshes.
    Bounds BoxOf(GrassField.Plant plant)
    {
        if (boxes.TryGetValue(plant, out var box)) return box;
        bool first = true;
        foreach (var part in plant.parts)
        {
            if (!Valid(part)) continue;
            var b = part.mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = part.local.MultiplyPoint3x4(corner);
                if (first) { box = new Bounds(p, Vector3.zero); first = false; }
                else box.Encapsulate(p);
            }
        }
        boxes[plant] = box;
        return box;
    }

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

    static readonly Unity.Profiling.ProfilerMarker Drawing = new Unity.Profiling.ProfilerMarker("Lamario Scatter");

    readonly List<Vector2Int> ring = new List<Vector2Int>();
    Vector2Int at = new Vector2Int(int.MinValue, 0);
    int next, preparedFrame = -1;

    /// <summary>Squares around the eye still to be planted (for the checks).</summary>
    public int Waiting { get { return Mathf.Max(ring.Count - next, 0); } }

    // Plants the squares around the walker ahead of time, nearest first and on every side, so that nothing is made while it is in view.
    void Prepare(int cx, int cz, int reach)
    {
        if (preparedFrame == Time.frameCount) return;
        preparedFrame = Time.frameCount;
        if (ring.Count == 0)
        {
            for (int z = -reach; z <= reach; z++) for (int x = -reach; x <= reach; x++) if (x * x + z * z <= reach * reach) ring.Add(new Vector2Int(x, z));
            ring.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
        }
        bool jumped = Mathf.Abs((long)cx - at.x) > 3 || Mathf.Abs((long)cz - at.y) > 3;
        if (at.x != cx || at.y != cz) { at = new Vector2Int(cx, cz); next = 0; }
        buildClock.Restart();
        for (; next < ring.Count; next++)
        {
            long key = Key(cx + ring[next].x, cz + ring[next].y);
            if (chunks.ContainsKey(key)) continue;
            bool near = ring[next].sqrMagnitude <= 16;            // after a jump the first 64 m are planted before the picture is shown
            if (!(jumped && near) && buildClock.Elapsed.TotalMilliseconds > buildMillisecondsPerFrame) return;
            var chunk = Make(cx + ring[next].x, cz + ring[next].y); chunk.lastUsed = Time.frameCount; chunks[key] = chunk;
        }
    }

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        using var timed = Drawing.Auto();
        if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var eye = cam.transform.position;
        var origin = transform.position;
        float ex = eye.x - origin.x;
        float ez = eye.z - origin.z;

        if (Time.frameCount - lastSweep > 240)
        {
            lastSweep = Time.frameCount;
            stale.Clear();
            foreach (var pair in chunks)
                if (Time.frameCount - pair.Value.lastUsed > 600 && pair.Value.bounds.SqrDistance(eye) > (farthest + 60f) * (farthest + 60f) &&
                    (!pair.Value.hasPersistentPhysics || !HasMovedPhysicsProps(pair.Value))) stale.Add(pair.Key);
            foreach (var key in stale)
            {
                ReleasePhysicsProps(chunks[key]);
                chunks.Remove(key);
            }
        }

        int reach = Mathf.CeilToInt(farthest / ChunkSize) + 1;
        int ecx = Mathf.FloorToInt(ex / ChunkSize);
        int ecz = Mathf.FloorToInt(ez / ChunkSize);
        if (Application.isPlaying) Prepare(ecx, ecz, reach + 1);
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            int cx = ecx + dx, cz = ecz + dz;
            float mx = (cx + 0.5f) * ChunkSize - ex;
            float mz = (cz + 0.5f) * ChunkSize - ez;
            float centre = Mathf.Sqrt(mx * mx + mz * mz);
            long key = Key(cx, cz);
            bool hasChunk = chunks.TryGetValue(key, out var chunk);
            if (centre > farthest + ChunkSize &&
                (!hasChunk || !chunk.hasPersistentPhysics || PhysicsBounds(chunk).SqrDistance(eye) > farthest * farthest)) continue;

            var rough = new Bounds(origin + new Vector3((cx + 0.5f) * ChunkSize, 0f, (cz + 0.5f) * ChunkSize),
                                   new Vector3(ChunkSize + 6f, 200f, ChunkSize + 6f));
            if (!GeometryUtility.TestPlanesAABB(planes, rough) &&
                (!hasChunk || !chunk.hasPersistentPhysics || !GeometryUtility.TestPlanesAABB(planes, PhysicsBounds(chunk)))) continue;

            if (!hasChunk)
            {
                if (Application.isPlaying || !CanBuild()) continue;      // in the game Prepare builds, whether or not anyone looks
                chunk = Make(cx, cz);
                chunks[key] = chunk;
            }
            chunk.lastUsed = Time.frameCount;
            Bounds renderBounds = PhysicsBounds(chunk);
            if (!GeometryUtility.TestPlanesAABB(planes, renderBounds)) continue;

            float distance = Mathf.Sqrt(renderBounds.SqrDistance(eye));
            for (int l = 0; l < layers.Length; l++)
            {
                if (distance > layers[l].drawDistance) continue;
                bool affected = LamarioTouch.Map == null && PhysicsInteractionField.Affects(renderBounds, 2f);
                foreach (var group in chunk.groups[l])
                {
                    Matrix4x4[] matrices = MatricesFor(group, affected, HasMovedPhysicsProps(chunk), out int count);
                    if (count == 0) continue;
                    int detail = DetailFor(group.part.mesh, distance / Mathf.Max(layers[group.layer].maxScale, 0.05f), group.bendability > 0f);
                    Collect(cam, new BatchKey { part = group.part, detail = detail, small = group.bendability > 0f, fade = Application.isPlaying ? layers[l].drawDistance : 0f, shadows = distance < Mathf.Clamp(Height(group.part.mesh) * layers[group.layer].maxScale * 28f, 9f, 55f) }, matrices, count, renderBounds);
                }
            }
        }

        foreach (var pair in batches) Send(cam, pair.Key, pair.Value);
        DrawMovedPhysicsProps(cam, eye);
        LamarioDraw.Flush();
    }

    // The same model at the same level of detail is drawn in one go, however many chunks it stands in.
    struct BatchKey : IEquatable<BatchKey>
    {
        public GrassField.Part part; public int detail; public bool shadows, small; public float fade;
        public bool Equals(BatchKey o) { return ReferenceEquals(part, o.part) && detail == o.detail && shadows == o.shadows && fade == o.fade; }
        public override bool Equals(object o) { return o is BatchKey k && Equals(k); }
        public override int GetHashCode() { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(part) * 31 + detail * 2 + (shadows ? 1 : 0); }
    }

    class Pile { public readonly Matrix4x4[] matrices = new Matrix4x4[Batch]; public int count; public Bounds bounds; }

    readonly Dictionary<BatchKey, Pile> batches = new Dictionary<BatchKey, Pile>();

    void Collect(Camera cam, BatchKey key, Matrix4x4[] from, int count, Bounds bounds)
    {
        if (!batches.TryGetValue(key, out var pile)) batches[key] = pile = new Pile();
        for (int at = 0; at < count;)
        {
            if (pile.count == 0) pile.bounds = bounds; else pile.bounds.Encapsulate(bounds);
            int take = Mathf.Min(count - at, Batch - pile.count);
            Array.Copy(from, at, pile.matrices, pile.count, take);
            pile.count += take; at += take;
            if (pile.count == Batch) Send(cam, key, pile);
        }
    }

    void Send(Camera cam, BatchKey key, Pile pile)
    {
        if (pile.count == 0) return;
        var parameters = new RenderParams(key.small ? LamarioDraw.Shallow(key.part.material) : key.part.material)
        {
            camera = cam, layer = gameObject.layer, worldBounds = pile.bounds, receiveShadows = true,
            shadowCastingMode = key.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
            forceMeshLod = key.detail, lightProbeUsage = LightProbeUsage.Off
        };
        LamarioDraw.Instanced(parameters, key.part.mesh, key.part.submesh, pile.matrices, pile.count, 0, key.fade);
        pile.count = 0;
    }

    static readonly Dictionary<Mesh, Vector3> heavy = new Dictionary<Mesh, Vector3>();     // levels, triangles, size

    // The shadow of a herb is lost among the leaves a few steps away; that of a log is not.
    static readonly Dictionary<Mesh, float> heights = new Dictionary<Mesh, float>();
    static float Height(Mesh mesh) { if (!heights.TryGetValue(mesh, out float h)) { var size = mesh.bounds.size; heights[mesh] = h = Mathf.Max(size.y, Mathf.Min(size.x, size.z)); } return h; }

    /// <summary>Which of a model's automatic detail levels to draw: each level has about half the triangles of the one before.</summary>
    public static int DetailFor(Mesh mesh, float distance, bool thin = false)
    {
        if (!heavy.TryGetValue(mesh, out var m))
        {
            long triangles = 0;
            for (int s = 0; s < mesh.subMeshCount; s++) triangles += (mesh.lodCount > 1 ? mesh.GetLod(s, 0).indexCount : mesh.GetIndexCount(s)) / 3;
            heavy[mesh] = m = new Vector3(mesh.lodCount, triangles, mesh.bounds.extents.magnitude * 2f);
        }
        if (m.x <= 1f) return -1;
        float size = m.z;
        // Triangles worth drawing: about one per 10 pixels of a model this big at this distance on a 1080p screen.
        float pixels = size * 935f / Mathf.Max(distance, 1.5f);
        float wanted = Mathf.Max(60f, pixels * pixels / (thin ? 3f : 10f));
        int level = Mathf.FloorToInt(Mathf.Log(Mathf.Max(m.y / wanted, 1f), 2f));
        if (level > 1) level = level <= 3 ? (thin ? 2 : 3) : thin ? 4 : 6;       // fewer different levels: more plants to a draw call
        return Mathf.Clamp(level, 0, Mathf.Min((int)m.x - 1, 6));
    }

    Matrix4x4[] MatricesFor(Group group, bool affected, bool stirred, out int count)
    {
        if (!affected && (group.physicsProps == null || !stirred))
        {
            count = group.matrices.Length;
            return group.matrices;
        }
        count = 0;
        for (int i = 0; i < group.matrices.Length; i++)
        {
            if (group.physicsProps != null && group.physicsProps[i] != null && group.physicsProps[i].HasMoved) continue;
            Matrix4x4 root = group.physicsProps != null && group.physicsProps[i] != null
                ? group.physicsProps[i].transform.localToWorldMatrix
                : group.roots[i];
            if (affected && group.bendability > 0f)
            {
                Vector3 position = root.MultiplyPoint3x4(Vector3.zero);
                Vector3 bend = PhysicsInteractionField.EvaluateBend(position, group.bendability);
                if (bend.sqrMagnitude > 0.0001f)
                {
                    Quaternion lean = Quaternion.FromToRotation(Vector3.up, (Vector3.up + bend).normalized);
                    root = Matrix4x4.TRS(position, lean * root.rotation, root.lossyScale);
                }
            }
            group.renderedMatrices[count++] = root * group.partLocal;
        }
        return group.renderedMatrices;
    }

    void DrawMovedPhysicsProps(Camera cam, Vector3 eye)
    {
        float drawLimit = farthest * farthest;
        foreach (var chunk in chunks.Values)
        {
            if (!chunk.hasPersistentPhysics || !HasMovedPhysicsProps(chunk)) continue;
            for (int layer = 0; layer < chunk.groups.Length; layer++)
            {
                if (layer >= layers.Length) continue;
                foreach (var group in chunk.groups[layer])
                {
                    if (group.physicsProps == null) continue;
                    int count = 0;
                    Bounds bounds = default;
                    bool hasBounds = false;
                    for (int i = 0; i < group.physicsProps.Length; i++)
                    {
                        var prop = group.physicsProps[i];
                        if (prop == null || !prop.HasMoved) continue;
                        Bounds propBounds = prop.PhysicsBounds;
                        if (propBounds.SqrDistance(eye) > drawLimit || !GeometryUtility.TestPlanesAABB(planes, propBounds)) continue;
                        group.renderedMatrices[count++] = prop.transform.localToWorldMatrix * group.partLocal;
                        if (!hasBounds) { bounds = propBounds; hasBounds = true; }
                        else bounds.Encapsulate(propBounds);
                    }
                    if (count == 0) continue;
                    bounds.Expand(3f);
                    var parameters = new RenderParams(group.part.material)
                    {
                        camera = cam,
                        layer = gameObject.layer,
                        worldBounds = bounds,
                        receiveShadows = true,
                        shadowCastingMode = ShadowCastingMode.On,
                        lightProbeUsage = LightProbeUsage.Off
                    };
                    for (int start = 0; start < count; start += Batch)
                        LamarioDraw.Instanced(parameters, group.part.mesh, group.part.submesh, group.renderedMatrices,
                            Mathf.Min(Batch, count - start), start);
                }
            }
        }
    }
}
