using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The forest, made of the real trees from the asset packs (hornbeam, alder, maple). Close trees are the full models, further
// ones reduced versions, and the ones on far hills are photographs of the model from the nearest direction, so every hill you
// can see is wooded. Everything is GPU instanced. The trees placed by hand around the meadow are drawn by the same code
// (see "placed"), so they get the same detail levels. Tree data is built by LamarioTrees (editor).
[ExecuteAlways]
public class FarForest : MonoBehaviour
{
    [Serializable]
    public class Part
    {
        public Mesh mesh;
        public int submesh;
        public Material material;
        public Matrix4x4 local;
        public Vector4 barkUV;          // branches: scan per picture unit around and along, z = 1 when the picture runs along u
    }

    [Serializable]
    public class Lod
    {
        public Part[] parts;
        public float maxDistance;
    }

    [Serializable]
    public class Species
    {
        public string name;
        public Lod[] lods;
        public float weight = 1f;
        public float radius = 9f;       // size of the crown, for culling
        public float crownHeight = 8f;  // height of the crown's middle above the base
        public bool needles;            // a conifer: drops no leaves
        public bool tall;               // grown among others: long bare trunk, crown high up
        public Vector4 trunk;           // where the stem stands at chest height and its radius (x, z, radius)
        public Vector4[] stem;          // the line the stem follows: x, z, radius at twelve heights up to stemTop
        public float stemTop, barkRound = 1f;   // how often the bark scan goes round
        public Vector3[] leaves;        // places in the crown where leaves hang
        public Material far;            // photographs of the tree (Lamario/TreeFar), used beyond the last level
    }

    public Species[] species;
    public float spacing = 9f;
    public float drawDistance = 1500f;
    public Transform[] placed;          // hand-placed trees: this component draws them, their own renderers are off
    public int[] placedKind;
    public float shadowDistance = 150f;
    public float treeLine = 38f;        // above this the forest thins out
    public float maxSlope = 0.62f;      // normal.y below this (about 52 degrees) is too steep for trees
    public int seed = 7;
    public int[] banned;                // places where a trunk would stand in rock or reach into it (LamarioTreeAudit)
    public Vector3[] avoid;             // (x, z, radius) circles to keep clear, such as the cliff rocks

    static FarForest active;

    // Adds every hill tree trunk inside the rectangle, so the woodland floor can keep clear of them.
    public static void Trunks(float x0, float z0, float span, List<Footprint.Disc> output)
    {
        if (active == null) return;
        foreach (var chunk in active.chunks)
        {
            var min = chunk.bounds.min;
            var max = chunk.bounds.max;
            if (max.x < x0 || min.x > x0 + span || max.z < z0 || min.z > z0 + span) continue;
            for (int i = 0; i < chunk.positions.Length; i++)
            {
                var p = chunk.positions[i];
                if (Lies(chunk.cells[i]))
                {
                    var m = chunk.matrices[i]; float reach = active.species[chunk.kinds[i]].crownHeight * 1.8f;
                    for (float y = 0f; y < reach; y += 0.8f) { var q = m.MultiplyPoint3x4(Vector3.up * y); if (q.x >= x0 && q.x <= x0 + span && q.z >= z0 && q.z <= z0 + span) output.Add(new Footprint.Disc { p = new Vector2(q.x, q.z), r = 0.65f, rank = Footprint.Tree }); }
                    continue;
                }
                if (p.x >= x0 && p.x <= x0 + span && p.z >= z0 && p.z <= z0 + span)
                    output.Add(new Footprint.Disc { p = new Vector2(p.x, p.z), r = chunk.cells[i] >= Young ? 0.5f : chunk.cells[i] >= Giant ? 2.4f : 1.8f, rank = Footprint.Tree });
            }
        }
    }

    /// <summary>One tree: where it stands and where its leaves hang, measured from there.</summary>
    public struct Standing { public Matrix4x4 root; public Vector3[] leaves; public int kind; public bool needles; }

    /// <summary>All trees whose foot is within a distance, the planted ones too.</summary>
    public static void Near(Vector3 at, float distance, List<Standing> output)
    {
        if (active == null) return;
        float d2 = distance * distance;
        foreach (var chunk in active.chunks)
        {
            if (HorizontalDistanceToBounds(chunk.bounds, at) > distance) continue;
            for (int i = 0; i < chunk.positions.Length; i++)
            {
                float x = chunk.positions[i].x - at.x, z = chunk.positions[i].z - at.z;
                if (x * x + z * z < d2 && !Lies(chunk.cells[i])) output.Add(new Standing { root = chunk.matrices[i], leaves = active.species[chunk.kinds[i]].leaves, kind = chunk.kinds[i], needles = active.species[chunk.kinds[i]].needles });
            }
        }
        if (active.placed == null || active.placedKind == null) return;
        for (int i = 0; i < active.placed.Length && i < active.placedKind.Length; i++)
        {
            var t = active.placed[i];
            if (t == null || active.placedKind[i] >= active.species.Length) continue;
            float x = t.position.x - at.x, z = t.position.z - at.z;
            var kind = active.species[active.placedKind[i]];
            if (x * x + z * z < d2) output.Add(new Standing { root = t.localToWorldMatrix * kind.lods[0].parts[0].local.inverse, leaves = kind.leaves, kind = active.placedKind[i] });
        }
    }

    /// <summary>Visits every hill tree: its foot and the radius of its crown.</summary>
    public void EachTree(Action<Vector3, float> visit)
    {
        foreach (var chunk in chunks)
            for (int t = 0; t < chunk.positions.Length; t++)
                if (!Lies(chunk.cells[t])) visit(chunk.positions[t], Mathf.Max(1.5f, species[chunk.kinds[t]].radius - 1f) * chunk.matrices[t].lossyScale.x);
    }

    /// <summary>Visits every hill tree: the number of its place, where it stands, its kind.</summary>
    public void EachStem(Action<int, Matrix4x4, int> visit)
    {
        foreach (var chunk in chunks) for (int t = 0; t < chunk.cells.Length; t++) if (!Lies(chunk.cells[t])) visit(chunk.cells[t], chunk.matrices[t], chunk.kinds[t]);
    }

    /// <summary>Visits every fallen tree with its parts, for what must keep clear of it.</summary>
    public IEnumerable<(Matrix4x4 at, Species kind)> Fallen()
    {
        foreach (var chunk in chunks) for (int t = 0; t < chunk.cells.Length; t++) if (Lies(chunk.cells[t])) yield return (chunk.matrices[t], species[chunk.kinds[t]]);
    }

    /// <summary>Numbers from here on are bushes, saplings and young spruces.</summary>
    public const int Young = 1 << 25;
    /// <summary>From here on stand the old giants, and from Down on lie the trees that fell.</summary>
    public const int Giant = 1 << 24, Down = (1 << 24) + (1 << 23);
    static bool Lies(int cell) { return cell >= Down && cell < Young; }
    static bool IsBush(Species s) { return s.name.StartsWith("Bush", StringComparison.Ordinal); }

    const float ChunkSize = 100f;
    const int Batch = 1023;

    class Chunk
    {
        public Bounds bounds;
        public Vector3[] positions;
        public Matrix4x4[] matrices;
        public int[] kinds, cells;
        public GameObject physicsTrunks;
        public KeyValuePair<Material, Matrix4x4[]>[] asCards;     // all its trees, sorted by photograph: for when the whole square is far away
    }

    readonly List<Chunk> chunks = new List<Chunk>();
    readonly Plane[] planes = new Plane[6];

    readonly Dictionary<Part, MaterialPropertyBlock> blocks = new Dictionary<Part, MaterialPropertyBlock>();
    static readonly int TreeFromPartId = Shader.PropertyToID("_TreeFromPart"), PartFromTreeId = Shader.PropertyToID("_PartFromTree"),
        StemId = Shader.PropertyToID("_Stem"), StemInfoId = Shader.PropertyToID("_StemInfo"), BranchId = Shader.PropertyToID("_BranchUV");

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        if (species == null || species.Length == 0) return;
        foreach (var kind in species)
        {
            if (kind == null || kind.lods == null || kind.lods.Length == 0) return;
            foreach (var lod in kind.lods)
            {
                if (lod == null || lod.parts == null || lod.parts.Length == 0) return;
                foreach (var part in lod.parts) if (part.mesh == null || part.material == null) return;
            }
        }
        blocks.Clear();
        foreach (var kind in species)
            if (kind.stem != null && kind.stem.Length == 12)
                foreach (var lod in kind.lods)
                    foreach (var part in lod.parts)
                        if (part.barkUV != Vector4.zero || part.material.HasProperty("_Crown"))      // leaves need the stem too: the wind is measured from it
                        {
                            var block = new MaterialPropertyBlock();
                            block.SetMatrix(TreeFromPartId, part.local); block.SetMatrix(PartFromTreeId, part.local.inverse);
                            block.SetVectorArray(StemId, kind.stem);
                            block.SetVector(StemInfoId, new Vector4(kind.stemTop, kind.barkRound, 0f, 0f));
                            block.SetVector(BranchId, part.barkUV);
                            blocks[part] = block;
                        }
        Generate();
        active = this;
        RenderPipelineManager.beginCameraRendering += Draw;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        foreach (var chunk in chunks) RemoveTrunks(chunk);
        chunks.Clear();
        if (active == this) active = null;
    }

    static void RemoveTrunks(Chunk chunk)
    {
        if (chunk.physicsTrunks == null) return;
        if (Application.isPlaying) Destroy(chunk.physicsTrunks);
        else DestroyImmediate(chunk.physicsTrunks);
        chunk.physicsTrunks = null;
    }

    /// <summary>Only nearby tree trunks get collider proxies; the canopy remains GPU-instanced.</summary>
    public static void RefreshCollisionSources(IReadOnlyList<PhysicsContactSource> sources)
    {
        if (!Application.isPlaying || active == null || active.chunks.Count == 0) return;
        Camera main = Camera.main;
        const float activateRadius = 72f;
        const float releaseRadius = 94f;
        foreach (var chunk in active.chunks)
        {
            bool near = main != null && HorizontalDistanceToBounds(chunk.bounds, main.transform.position) < activateRadius;
            if (!near && sources != null)
                for (int i = 0; i < sources.Count; i++)
                    if (sources[i] != null && HorizontalDistanceToBounds(chunk.bounds, sources[i].transform.position) < activateRadius)
                    { near = true; break; }

            if (near && chunk.physicsTrunks == null) active.BuildTrunkColliders(chunk);
            else if (!near && chunk.physicsTrunks != null)
            {
                bool stillNear = main != null && HorizontalDistanceToBounds(chunk.bounds, main.transform.position) < releaseRadius;
                if (!stillNear && sources != null)
                    for (int i = 0; i < sources.Count; i++)
                        if (sources[i] != null && HorizontalDistanceToBounds(chunk.bounds, sources[i].transform.position) < releaseRadius)
                        { stillNear = true; break; }
                if (!stillNear) RemoveTrunks(chunk);
            }
        }
    }

    static float HorizontalDistanceToBounds(Bounds bounds, Vector3 point)
    {
        Vector3 closest = bounds.ClosestPoint(point);
        float dx = closest.x - point.x;
        float dz = closest.z - point.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    void BuildTrunkColliders(Chunk chunk)
    {
        var root = new GameObject("Nearby Tree Trunks");
        root.transform.SetParent(transform, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;

        for (int i = 0; i < chunk.matrices.Length; i++)
        {
            Matrix4x4 matrix = chunk.matrices[i];
            if (chunk.cells[i] >= Young && chunk.kinds[i] < species.Length && IsBush(species[chunk.kinds[i]])) continue;      // one walks through a bush
            if (Lies(chunk.cells[i])) { AddLog(root, matrix, species[chunk.kinds[i]]); continue; }
            AddTrunk(root, matrix, species[chunk.kinds[i]].trunk);
        }
        chunk.physicsTrunks = root;
    }

    // A fallen stem is solid along its whole length: pieces that follow its bends and its taper.
    static void AddLog(GameObject root, Matrix4x4 tree, Species kind)
    {
        float s = tree.lossyScale.y; var holder = new GameObject("Fallen Stem"); holder.transform.SetParent(root.transform, false);
        for (int i = 0; i < 11 && kind.stem != null && kind.stem.Length == 12; i++)
        {
            Vector4 a = kind.stem[i], b = kind.stem[i + 1]; if (b.z < 0.03f) break;
            Vector3 p = tree.MultiplyPoint3x4(new Vector3(a.x, kind.stemTop * i / 11f, a.y)), q = tree.MultiplyPoint3x4(new Vector3(b.x, kind.stemTop * (i + 1) / 11f, b.y));
            var piece = new GameObject("Piece"); piece.transform.SetParent(holder.transform, false); piece.transform.SetPositionAndRotation((p + q) * 0.5f, Quaternion.FromToRotation(Vector3.up, q - p));
            var c = piece.AddComponent<CapsuleCollider>(); c.radius = (a.z + b.z) * 0.5f * s; c.height = (q - p).magnitude + c.radius * 2f;
        }
    }

    // A post exactly where the drawn stem is, as thick as it is.
    static void AddTrunk(GameObject root, Matrix4x4 tree, Vector4 trunk)
    {
        var s = tree.lossyScale;
        Vector3 at = root.transform.InverseTransformPoint(tree.MultiplyPoint3x4(new Vector3(trunk.x, 1.1f, trunk.y)));
        var post = root.AddComponent<CapsuleCollider>();
        post.direction = 1;
        post.radius = Mathf.Clamp((trunk.z > 0f ? trunk.z : 0.24f) * (s.x + s.z) * 0.5f, 0.04f, 1.2f);
        post.height = 5.2f * s.y;
        post.center = at + Vector3.up * (post.height * 0.5f - 1.1f * s.y - 0.4f);
    }

    GameObject placedTrunks;

    // The trees placed by hand came with a post in the middle of their crowns, metres beside the stem.
    void PlacedTrunks()
    {
        if (!Application.isPlaying || placed == null || placedKind == null || placedTrunks != null) return;
        placedTrunks = new GameObject("Placed Tree Trunks");
        placedTrunks.transform.SetParent(transform, false);
        for (int i = 0; i < placed.Length && i < placedKind.Length; i++)
        {
            if (placed[i] == null || !placed[i].gameObject.activeInHierarchy || placedKind[i] >= species.Length) continue;
            for (var t = placed[i]; t != null; t = t.parent)
                if (t == placed[i] || t.name.StartsWith("Carpinus_Tree", StringComparison.OrdinalIgnoreCase))
                    foreach (var c in t.GetComponentsInChildren<Collider>()) c.enabled = false;
            var kind = species[placedKind[i]];
            AddTrunk(placedTrunks, placed[i].localToWorldMatrix * kind.lods[0].parts[0].local.inverse, kind.trunk);
        }
    }

    void Start() { PlacedTrunks(); }

    // Trunks stand as deep as the lowest ground around them, or a slope would show a gap under the downhill side.
    public static float Rest(float x, float z, float radius)
    {
        float low = HillTerrain.SurfaceAt(x, z);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.0472f;
            low = Mathf.Min(low, HillTerrain.SurfaceAt(x + Mathf.Cos(a) * radius, z + Mathf.Sin(a) * radius));
        }
        return low - 0.06f;
    }

    static float Next(System.Random r, float min, float max)
    {
        return min + (float)r.NextDouble() * (max - min);
    }

    // Trees of a kind keep together: seedlings come up near their parents, firs on the cooler ground, maples along the edges.
    static float Company(string name, float x, float z)
    {
        float Patch(float scale, float shift) { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.40f, 0.62f, Mathf.PerlinNoise(x * scale + shift, z * scale - shift * 0.7f))); }
        if (name.StartsWith("Fir", StringComparison.Ordinal)) return 0.10f + 5.5f * Patch(0.0068f, 210f);
        if (name.StartsWith("Acer", StringComparison.Ordinal)) return 0.25f + 2.6f * Patch(0.0110f, 95f);
        if (name.StartsWith("Alnus", StringComparison.Ordinal)) return 0.35f + 2.0f * Patch(0.0085f, 400f);
        return 1f;
    }

    readonly List<float> odds = new List<float>();

    int PickSpecies(float roll, bool tall, float x, float z)
    {
        float total = 0f;
        odds.Clear();
        foreach (var kind in species) odds.Add(kind.weight * Company(kind.name, x, z));
        bool any = false;
        for (int i = 0; i < species.Length; i++) if (species[i].tall == tall) { total += odds[i]; any = true; }
        if (!any) return PickSpecies(roll, !tall, x, z);
        roll *= total;
        for (int i = 0; i < species.Length; i++)
        {
            if (species[i].tall != tall) continue;
            roll -= odds[i];
            if (roll <= 0f) return i;
        }
        return System.Array.FindLastIndex(species, s => s.tall == tall && s.weight > 0f);
    }

    void Generate()
    {
        chunks.Clear();
        var r = new System.Random(seed);
        float half = HillTerrain.ForestHalf;
        int perSide = Mathf.CeilToInt(2f * half / ChunkSize);
        var lists = new List<Matrix4x4>[perSide * perSide];
        var spots = new List<Vector3>[perSide * perSide];
        var kinds = new List<int>[perSide * perSide];
        var cells = new List<int>[perSide * perSide];
        var out_ = new HashSet<int>(banned ?? new int[0]);
        var stems = new Dictionary<long, List<Vector3>>();      // x, z, room it needs, by 4 m square

        Elders(half, perSide, lists, spots, kinds, cells, out_, stems);
        int steps = Mathf.FloorToInt(2f * half / spacing);
        for (int iz = 0; iz <= steps; iz++)
        for (int ix = 0; ix <= steps; ix++)
        {
            float x = -half + (ix + Next(r, 0.12f, 0.88f)) * spacing;
            float z = -half + (iz + Next(r, 0.12f, 0.88f)) * spacing;
            double gap = r.NextDouble();
            double line = r.NextDouble();      // ragged tree line
            float roll = (float)r.NextDouble();
            float size = Mathf.Lerp(0.55f, 1.3f, Mathf.Pow((float)r.NextDouble(), 0.7f));     // young trees among the old
            float yaw = Next(r, 0f, 360f);
            float sx = Next(r, 0.92f, 1.08f);
            float sy = Next(r, 0.9f, 1.12f);
            float sz = Next(r, 0.92f, 1.08f);
            float broadPatch = Mathf.PerlinNoise(x * 0.009f + 31f, z * 0.009f - 17f);
            float finePatch = Mathf.PerlinNoise(x * 0.031f - 83f, z * 0.031f + 59f);
            float groveDensity = Mathf.Lerp(0.04f, 0.97f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.26f, 0.50f, broadPatch)));
            groveDensity *= Mathf.Lerp(0.55f, 1f, Mathf.InverseLerp(0.2f, 0.6f, finePatch));
            // Trees come up in groups where one fell and let in the light, and leave gaps where the shade was too deep.
            float group = Mathf.PerlinNoise(x * 0.083f + 7f, z * 0.083f + 141f);
            groveDensity *= Mathf.Lerp(0.16f, 1.06f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.30f, 0.62f, group)));
            if (gap > groveDensity) continue;
            // Inside the wood trees are tall and bare below, with a few young ones under them; at its edge they are leafy to the ground.
            bool inside = broadPatch > 0.38f + 0.06f * (float)line && roll * 37.31f % 1f > 0.27f;
            if (inside) size = Mathf.Lerp(0.82f, 1.5f, Mathf.InverseLerp(0.55f, 1.3f, size));
            else if (broadPatch > 0.44f) size *= 0.52f;
            if (Mathf.Abs(x) < HillTerrain.ClearHalf && Mathf.Abs(z) < HillTerrain.ClearHalf) continue;
            if (Waterways.Edge(x, z) < Waterways.Margin(Footprint.Tree)) continue;   // no trunks or roots near water
            if (avoid != null)
            {
                bool blocked = false;
                foreach (var a in avoid)
                {
                    float dx = x - a.x, dz = z - a.y;
                    if (dx * dx + dz * dz < a.z * a.z) { blocked = true; break; }
                }
                if (blocked) continue;
            }

            if (HillTerrain.RockAt(x, z) < 2.2f) continue;
            float ground = HillTerrain.HeightAt(x, z);
            if (ground < HillTerrain.SeaLevel + 5f) continue;   // never on the beach or in the surf: roots would hang over the water
            if (ground > treeLine + (float)line * 14f) continue;
            // Even if the saved scene allows steeper ground, trees stand only where roots can grip: about 40 degrees at most.
            if (HillTerrain.NormalAt(x, z).y < Mathf.Max(maxSlope, 0.76f)) continue;

            if (out_.Contains(iz * 4096 + ix)) continue;
            // Trunks never touch: grown trees stand two or three metres apart at least, and one with branches to the ground needs room for them.
            float room = inside ? (group > 0.60f ? 0.62f : 1.25f) * Mathf.Max(size, 0.9f) : 2.3f * size;
            int sx0 = Mathf.FloorToInt(x * 0.25f), sz0 = Mathf.FloorToInt(z * 0.25f); bool crowded = false;
            for (int a = -2; a <= 2 && !crowded; a++) for (int b = -2; b <= 2 && !crowded; b++)
                if (stems.TryGetValue(((long)(sx0 + a) << 32) | (uint)(sz0 + b), out var there)) foreach (var o in there)
                    if ((o.x - x) * (o.x - x) + (o.y - z) * (o.y - z) < (o.z + room) * (o.z + room)) { crowded = true; break; }
            if (crowded) continue;
            long square = ((long)sx0 << 32) | (uint)sz0; if (!stems.TryGetValue(square, out var here)) stems[square] = here = new List<Vector3>(); here.Add(new Vector3(x, z, room));

            int cx = Mathf.Clamp(Mathf.FloorToInt((x + half) / ChunkSize), 0, perSide - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt((z + half) / ChunkSize), 0, perSide - 1);
            int key = cz * perSide + cx;
            if (lists[key] == null)
            {
                lists[key] = new List<Matrix4x4>();
                spots[key] = new List<Vector3>();
                kinds[key] = new List<int>();
                cells[key] = new List<int>();
            }
            // Match the trunk foot to the exact rendered terrain height at the trunk, not a low sample out at the root flare.
            // A slight lean lets the root flare follow uneven ground without making the whole tree lie on the slope.
            float rest = HillTerrain.SurfaceAt(x, z) - 0.05f;      // the roots bend to the slope in the shader (LamRoots)
            Vector3 normal = HillTerrain.NormalAt(x, z);
            Quaternion lean = Quaternion.FromToRotation(Vector3.up,
                Vector3.Slerp(Vector3.up, normal, 0.05f)) *                       // stems grow towards the light, not out of the slope
                Quaternion.Euler((yaw * 7.13f % 1f - 0.5f) * 4f, 0f, (yaw * 3.71f % 1f - 0.5f) * 4f);         // none stands perfectly straight
            Quaternion rotation = lean * Quaternion.Euler(0f, yaw, 0f);
            var position = transform.position + new Vector3(x, rest, z);
            spots[key].Add(position);
            cells[key].Add(iz * 4096 + ix);
            kinds[key].Add(PickSpecies(roll, inside, x, z));
            lists[key].Add(Matrix4x4.TRS(position, rotation,
                                         new Vector3(size * sx, size * sy, size * sz)));
        }

        Scrub(half, perSide, lists, spots, kinds, cells, out_, stems);

        for (int cz = 0; cz < perSide; cz++)
        for (int cx = 0; cx < perSide; cx++)
        {
            int key = cz * perSide + cx;
            if (lists[key] == null) continue;
            float low = float.MaxValue, high = float.MinValue;
            foreach (var p in spots[key])
            {
                low = Mathf.Min(low, p.y);
                high = Mathf.Max(high, p.y);
            }
            high += 40f;
            chunks.Add(new Chunk
            {
                bounds = new Bounds(new Vector3(transform.position.x - half + (cx + 0.5f) * ChunkSize, (low + high) * 0.5f,
                                                transform.position.z - half + (cz + 0.5f) * ChunkSize),
                                    new Vector3(ChunkSize + 40f, high - low, ChunkSize + 40f)),
                positions = spots[key].ToArray(),
                matrices = lists[key].ToArray(),
                kinds = kinds[key].ToArray(),
                cells = cells[key].ToArray()
            });
        }
    }

    // The old ones came first: everything else grew up around them. They stand to the water's edge. (What lies on the ground are scans of real trunks: HillScatter.)
    void Elders(float half, int perSide, List<Matrix4x4>[] lists, List<Vector3>[] spots, List<int>[] kinds, List<int>[] cells, HashSet<int> out_, Dictionary<long, List<Vector3>> stems)
    {
        int[] old = Enumerable.Range(0, species.Length).Where(i => species[i].name.Contains("_Old_")).ToArray();
        if (old.Length == 0) return;
        void Claim(float x, float z, float room) { long k = ((long)Mathf.FloorToInt(x * 0.25f) << 32) | (uint)Mathf.FloorToInt(z * 0.25f); if (!stems.TryGetValue(k, out var l)) stems[k] = l = new List<Vector3>(); l.Add(new Vector3(x, z, room)); }
        bool Free(float x, float z, float room)
        {
            int a0 = Mathf.FloorToInt(x * 0.25f), b0 = Mathf.FloorToInt(z * 0.25f);
            for (int a = -3; a <= 3; a++) for (int b = -3; b <= 3; b++) if (stems.TryGetValue(((long)(a0 + a) << 32) | (uint)(b0 + b), out var l)) foreach (var o in l) if ((o.x - x) * (o.x - x) + (o.y - z) * (o.y - z) < (o.z + room) * (o.z + room)) return false;
            if (avoid != null) foreach (var a in avoid) if ((x - a.x) * (x - a.x) + (z - a.y) * (z - a.y) < a.z * a.z) return false;
            return true;
        }
        void Put(Vector3 at, Quaternion turn, Vector3 size, int kind, int id)
        {
            int key = Mathf.Clamp(Mathf.FloorToInt((at.z + half) / ChunkSize), 0, perSide - 1) * perSide + Mathf.Clamp(Mathf.FloorToInt((at.x + half) / ChunkSize), 0, perSide - 1);
            if (lists[key] == null) { lists[key] = new List<Matrix4x4>(); spots[key] = new List<Vector3>(); kinds[key] = new List<int>(); cells[key] = new List<int>(); }
            var p = transform.position + at; spots[key].Add(p); cells[key].Add(id); kinds[key].Add(kind); lists[key].Add(Matrix4x4.TRS(p, turn, size));
        }
        float Wood(float x, float z) { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.26f, 0.50f, Mathf.PerlinNoise(x * 0.009f + 31f, z * 0.009f - 17f))); }
        var hand = new List<Vector2>(); if (placed != null) foreach (var t in placed) if (t != null && t.gameObject.activeInHierarchy) { hand.Add(new Vector2(t.position.x, t.position.z)); Claim(t.position.x, t.position.z, 0.6f); }
        bool Home(float x, float z) { return Mathf.Abs(x) < HillTerrain.ClearHalf && Mathf.Abs(z) < HillTerrain.ClearHalf; }
        bool Ground(float x, float z, float water) { float y = HillTerrain.HeightAt(x, z); return Waterways.Edge(x, z) > water && HillTerrain.RockAt(x, z) > 2.4f && y > HillTerrain.SeaLevel + 5f && y < treeLine; }

        var r = new System.Random(seed + 4001); const float wide = 14f; int n = Mathf.FloorToInt(2f * half / wide);
        for (int iz = 0; iz <= n; iz++) for (int ix = 0; ix <= n; ix++)
        {
            float x = -half + (ix + Next(r, 0f, 1f)) * wide, z = -half + (iz + Next(r, 0f, 1f)) * wide, odds = Next(r, 0f, 1f), pick = Next(r, 0f, 1f), size = Mathf.Lerp(0.72f, 1.12f, Next(r, 0f, 1f)), yaw = Next(r, 0f, 360f), sy = Next(r, 0.9f, 1.08f), la = Next(r, -5f, 5f), lb = Next(r, -5f, 5f);
            float shore = Waterways.Edge(x, z), chance = 0.10f + 0.50f * Wood(x, z) + (shore < 9f ? 0.18f : 0f);
            if (Home(x, z)) { bool grove = false; foreach (var h in hand) if ((h.x - x) * (h.x - x) + (h.y - z) * (h.y - z) < 120f) { grove = true; break; } chance = grove ? 0.62f : 0.10f; }
            int id = Giant + iz * 2048 + ix; if (odds > chance || out_.Contains(id) || !Ground(x, z, 1.7f) || HillTerrain.NormalAt(x, z).y < 0.80f || !Free(x, z, 2.6f)) continue;
            Claim(x, z, 2.7f); Put(new Vector3(x, HillTerrain.SurfaceAt(x, z) - 0.05f, z), Quaternion.Euler(la, 0f, lb) * Quaternion.Euler(0f, yaw, 0f), new Vector3(size, size * sy, size), old[Mathf.Min((int)(pick * old.Length), old.Length - 1)], id);
        }
    }

    // No hill between two woods is bare: bushes come up in thickets, single saplings and young spruces beside them, and hazel under the trees.
    void Scrub(float half, int perSide, List<Matrix4x4>[] lists, List<Vector3>[] spots, List<int>[] kinds, List<int>[] cells, HashSet<int> out_, Dictionary<long, List<Vector3>> stems)
    {
        int a = Array.FindIndex(species, s => s.name == "Bush_A"), b = Array.FindIndex(species, s => s.name == "Bush_B"), c = Array.FindIndex(species, s => s.name == "Bush_C");
        int f1 = Array.FindIndex(species, s => s.name == "Fir_C"), f2 = Array.FindIndex(species, s => s.name == "Fir_A");
        if (a < 0 || b < 0 || c < 0 || f1 < 0 || f2 < 0) return;
        var r = new System.Random(seed + 911); const float step = 4.2f; int steps = Mathf.FloorToInt(2f * half / step);
        for (int iz = 0; iz <= steps; iz++)
        for (int ix = 0; ix <= steps; ix++)
        {
            float x = -half + (ix + Next(r, 0f, 1f)) * step, z = -half + (iz + Next(r, 0f, 1f)) * step, odds = (float)r.NextDouble(), pick = (float)r.NextDouble(), grown = (float)r.NextDouble(), yaw = Next(r, 0f, 360f), sx = Next(r, 0.85f, 1.18f), sy = Next(r, 0.82f, 1.15f);
            float broad = Mathf.PerlinNoise(x * 0.009f + 31f, z * 0.009f - 17f), wood = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.26f, 0.50f, broad));
            float thicket = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.52f, 0.70f, Mathf.PerlinNoise(x * 0.027f + 211f, z * 0.027f + 67f))), group = Mathf.InverseLerp(0.38f, 0.66f, Mathf.PerlinNoise(x * 0.11f - 41f, z * 0.11f + 13f));
            // most where the wood ends, little under its closed roof
            float edge = 1f - Mathf.Abs(wood - 0.45f) * 1.3f, slope = Mathf.InverseLerp(0.985f, 0.90f, HillTerrain.NormalAt(x, z).y), chance = (0.075f + 0.26f * slope * (0.35f + 0.65f * group) + 0.44f * thicket * group + 0.12f * Mathf.Clamp01(edge) * group) * Mathf.Lerp(1f, 0.60f, wood);      // slopes too steep to mow or graze grow over
            if (odds > chance) continue;
            int id = Young + iz * 2048 + ix; if (out_.Contains(id)) continue;
            if (Mathf.Abs(x) < HillTerrain.ClearHalf && Mathf.Abs(z) < HillTerrain.ClearHalf || Waterways.Edge(x, z) < Waterways.Margin(Footprint.Tree) * 0.7f || HillTerrain.RockAt(x, z) < 1.6f) continue;
            bool blocked = false; if (avoid != null) foreach (var k in avoid) if ((x - k.x) * (x - k.x) + (z - k.y) * (z - k.y) < k.z * k.z) { blocked = true; break; }
            float ground = HillTerrain.HeightAt(x, z);
            if (blocked || ground < HillTerrain.SeaLevel + 4f || ground > treeLine + 30f || HillTerrain.NormalAt(x, z).y < 0.58f) continue;
            bool spruce = pick > 0.72f + 0.16f * wood; int kind = spruce ? (pick * 57f % 1f > 0.5f ? f1 : f2) : pick < 0.27f ? a : pick < 0.55f ? b : c;
            float size = spruce ? Mathf.Lerp(0.10f, 0.42f, grown * grown) : Mathf.Lerp(0.45f, 1.30f, grown), room = spruce ? size * 1.6f : size * 0.75f;
            int sx0 = Mathf.FloorToInt(x * 0.25f), sz0 = Mathf.FloorToInt(z * 0.25f);
            for (int i = -1; i <= 1 && !blocked; i++) for (int j = -1; j <= 1 && !blocked; j++)
                if (stems.TryGetValue(((long)(sx0 + i) << 32) | (uint)(sz0 + j), out var there)) foreach (var o in there)
                    if ((o.x - x) * (o.x - x) + (o.y - z) * (o.y - z) < (o.z * 0.6f + room) * (o.z * 0.6f + room)) { blocked = true; break; }
            if (blocked) continue;
            long square = ((long)sx0 << 32) | (uint)sz0; if (!stems.TryGetValue(square, out var here)) stems[square] = here = new List<Vector3>(); here.Add(new Vector3(x, z, room));
            int key = Mathf.Clamp(Mathf.FloorToInt((z + half) / ChunkSize), 0, perSide - 1) * perSide + Mathf.Clamp(Mathf.FloorToInt((x + half) / ChunkSize), 0, perSide - 1);
            if (lists[key] == null) { lists[key] = new List<Matrix4x4>(); spots[key] = new List<Vector3>(); kinds[key] = new List<int>(); cells[key] = new List<int>(); }
            var position = transform.position + new Vector3(x, HillTerrain.SurfaceAt(x, z) - 0.04f, z);
            spots[key].Add(position); cells[key].Add(id); kinds[key].Add(kind);
            lists[key].Add(Matrix4x4.TRS(position, Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, HillTerrain.NormalAt(x, z), 0.25f)) * Quaternion.Euler(0f, yaw, 0f), new Vector3(size * sx, size * sy, size * sx)));
        }
    }

    // The detail level for a distance; lods.Length means "use the photograph".
    static int LodFor(Species kind, float sqrDistance)
    {
        for (int i = 0; i < kind.lods.Length; i++)
        {
            // The near levels hand over a little sooner, the last one lasts longer: real leaves beat a photograph of them.
            float reach = kind.lods[i].maxDistance * (i == kind.lods.Length - 1 ? 1.35f : 0.85f);
            if (sqrDistance < reach * reach) return i;
        }
        return kind.far != null ? kind.lods.Length : kind.lods.Length - 1;
    }

    bool Visible(Vector3 p, float radius)
    {
        for (int i = 0; i < 6; i++)
            if (planes[i].GetDistanceToPoint(p) < -radius) return false;
        return true;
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

        public void Add(Matrix4x4[] many, Bounds chunkBounds)
        {
            if (!hasBounds) { bounds = chunkBounds; hasBounds = true; }
            else bounds.Encapsulate(chunkBounds);
            for (int from = 0; from < many.Length;)
            {
                if (pageIndex >= pages.Count) pages.Add(new Matrix4x4[Batch]);
                int take = Mathf.Min(Batch - countInPage, many.Length - from);
                Array.Copy(many, from, pages[pageIndex], countInPage, take);
                from += take; countInPage += take;
                if (countInPage == Batch) { pageIndex++; countInPage = 0; }
            }
        }

        public void Add(Matrix4x4 matrix, Bounds chunkBounds)
        {
            if (!hasBounds) { bounds = chunkBounds; hasBounds = true; }
            else bounds.Encapsulate(chunkBounds);

            if (pageIndex >= pages.Count) pages.Add(new Matrix4x4[Batch]);
            pages[pageIndex][countInPage++] = matrix;
            if (countInPage == Batch)
            {
                pageIndex++;
                countInPage = 0;
            }
        }
    }

    // Past this distance every tree is a photograph, whatever its kind (the last model level ends at 135 x 1.35 m, plus half a crown).
    const float CardsOnly = 205f;
    KeyValuePair<Material, Matrix4x4[]>[] Sorted(Chunk chunk)
    {
        var lists = new Dictionary<Material, List<Matrix4x4>>();
        for (int t = 0; t < chunk.matrices.Length; t++)
        {
            if (Lies(chunk.cells[t])) continue;      // too low to be seen from there
            var far = species[chunk.kinds[t]].far;
            if (!lists.TryGetValue(far, out var list)) lists[far] = list = new List<Matrix4x4>();
            list.Add(chunk.matrices[t]);
        }
        var sorted = new KeyValuePair<Material, Matrix4x4[]>[lists.Count]; int at = 0;
        foreach (var pair in lists) sorted[at++] = new KeyValuePair<Material, Matrix4x4[]>(pair.Key, pair.Value.ToArray());
        return sorted;
    }

    readonly Dictionary<Part, BatchBucket> frameBatches = new Dictionary<Part, BatchBucket>(64);
    readonly Dictionary<Part, BatchBucket> shadowBatches = new Dictionary<Part, BatchBucket>(64);
    readonly Dictionary<Material, BatchBucket> farBatches = new Dictionary<Material, BatchBucket>(16);
    static Mesh card;

    static Mesh Card()
    {
        if (card == null)
            card = new Mesh
            {
                name = "Tree Card", hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { new Vector3(-1, -1), new Vector3(1, -1), new Vector3(-1, 1), new Vector3(1, 1) },
                triangles = new[] { 0, 2, 1, 1, 2, 3 }, bounds = new Bounds(Vector3.zero, Vector3.one * 30f)
            };
        return card;
    }

    static BatchBucket For<T>(Dictionary<T, BatchBucket> map, T key)
    {
        if (!map.TryGetValue(key, out var bucket)) map[key] = bucket = new BatchBucket();
        return bucket;
    }

    bool mirrored;      // drawing for the image in the water: no shadows of its own, and fewer leaves will do
    void Submit(Species kind, Matrix4x4 tree, Vector3 foot, Vector3 eye, Vector3 sun, Bounds around, bool lies = false)
    {
        float scale = tree.GetColumn(1).magnitude;
        var axis = lies ? (Vector3)tree.GetColumn(1) / scale : Vector3.up;
        float along = kind.crownHeight * scale * 0.5f; if (lies) along = Mathf.Clamp(Vector3.Dot(eye - foot, axis), 0f, along * 3.4f);      // the nearest point of a stem that lies
        float sqr = (foot + axis * along - eye).sqrMagnitude;
        // Trees are tall: test the middle of the crown, not the base.
        var crown = foot + axis * kind.crownHeight * scale;
        float size = Mathf.Max(kind.radius, kind.crownHeight) * scale;
        bool seen = Visible(crown, size);
        int lod = LodFor(kind, mirrored ? sqr * 2.6f : sqr);
        if (mirrored) lod = Mathf.Max(lod, Mathf.Min(2, kind.lods.Length - 1));

        // A tree behind the camera still throws its shadow into the picture.
        if (!mirrored && sqr < shadowDistance * shadowDistance && sun.y > 0.02f)
        {
            float reach = kind.crownHeight * 2f * scale / Mathf.Max(sun.y, 0.18f);
            var fall = new Vector3(-sun.x, 0f, -sun.z) * (reach * 0.5f);
            if (seen || Visible(crown + fall, size + reach * 0.5f))
                // A crown twelve metres up throws a soft-edged shadow: fewer, larger leaves give the same one.
                foreach (var part in kind.lods[Mathf.Clamp(kind.tall ? (sqr < 900f ? 2 : 3) : sqr < 144f ? 1 : sqr < 1600f ? 2 : Mathf.Max(lod, 3), 0, kind.lods.Length - 1)].parts)
                    For(shadowBatches, part).Add(tree * part.local, around);
        }
        if (!seen) return;
        if (lies && lod >= kind.lods.Length) return;
        if (lod >= kind.lods.Length) { For(farBatches, kind.far).Add(tree, around); return; }
        foreach (var part in kind.lods[lod].parts) For(frameBatches, part).Add(tree * part.local, around);
    }

    static readonly Unity.Profiling.ProfilerMarker Drawing = new Unity.Profiling.ProfilerMarker("Lamario Trees");

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        using var timed = Drawing.Auto();
        if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection && cam != LamarioMirror.Eye) return;
        if (chunks.Count == 0) return;
        mirrored = cam == LamarioMirror.Eye;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var eye = cam.transform.position;
        var light = RenderSettings.sun;
        Vector3 sun = light != null ? -light.transform.forward : Vector3.up;
        float limit = drawDistance * drawDistance, shadows = shadowDistance * shadowDistance;
        foreach (var bucket in frameBatches.Values) bucket.Reset();
        foreach (var bucket in shadowBatches.Values) bucket.Reset();
        foreach (var bucket in farBatches.Values) bucket.Reset();

        foreach (var chunk in chunks)
        {
            float away = chunk.bounds.SqrDistance(eye);
            if (away > limit) continue;
            if ((mirrored || away > shadows) && !GeometryUtility.TestPlanesAABB(planes, chunk.bounds)) continue;
            if (mirrored ? away > 60f * 60f : away > shadows && away > CardsOnly * CardsOnly)
            {
                chunk.asCards ??= Sorted(chunk);
                foreach (var pair in chunk.asCards) For(farBatches, pair.Key).Add(pair.Value, chunk.bounds);
                continue;
            }
            for (int t = 0; t < chunk.matrices.Length; t++)
                Submit(species[chunk.kinds[t]], chunk.matrices[t], chunk.positions[t], eye, sun, chunk.bounds, Lies(chunk.cells[t]));
        }
        if (placed != null && placedKind != null)
            for (int i = 0; i < placed.Length && i < placedKind.Length; i++)
            {
                if (placed[i] == null || !placed[i].gameObject.activeInHierarchy || placedKind[i] >= species.Length) continue;
                var foot = placed[i].position;
                var kind = species[placedKind[i]];
                Submit(kind, placed[i].localToWorldMatrix * kind.lods[0].parts[0].local.inverse, foot, eye, sun, new Bounds(foot + Vector3.up * 8f, new Vector3(30f, 40f, 30f)));
            }

        foreach (var pair in frameBatches) Flush(cam, pair.Key.mesh, pair.Key.submesh, pair.Key.material, blocks.GetValueOrDefault(pair.Key), pair.Value, ShadowCastingMode.Off);
        foreach (var pair in shadowBatches) Flush(cam, pair.Key.mesh, pair.Key.submesh, pair.Key.material, blocks.GetValueOrDefault(pair.Key), pair.Value, ShadowCastingMode.ShadowsOnly);
        foreach (var pair in farBatches) Flush(cam, Card(), 0, pair.Key, null, pair.Value, ShadowCastingMode.Off);
        LamarioDraw.Flush();
    }

    void Flush(Camera cam, Mesh mesh, int submesh, Material material, MaterialPropertyBlock block, BatchBucket bucket, ShadowCastingMode shadows)
    {
        if (!bucket.hasBounds) return;
        var parameters = new RenderParams(material)
        {
            camera = cam, layer = gameObject.layer, worldBounds = bucket.bounds, receiveShadows = true,
            shadowCastingMode = shadows, lightProbeUsage = LightProbeUsage.Off, matProps = block
        };
        for (int p = 0; p < bucket.pageIndex; p++) LamarioDraw.Instanced(parameters, mesh, submesh, bucket.pages[p], Batch, 0);
        if (bucket.countInPage > 0) LamarioDraw.Instanced(parameters, mesh, submesh, bucket.pages[bucket.pageIndex], bucket.countInPage, 0);
    }
}
