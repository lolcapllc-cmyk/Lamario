using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the trees that FarForest draws from the real tree models in the asset packs. For every tree:
///   level 0  the full model                       (a few steps away)
///   level 1  every leaf, each as one textured card, and simplified wood
///   level 2, 3  a share of the leaves, slightly larger so the crown keeps its density
///   far      a card with photographs of the model from 32 directions
/// The Carpinus models are small trees enlarged 2.6 times, which made their leaves 25 cm long; here each leaf becomes three
/// of natural size.
/// </summary>
public static class LamarioTrees
{
    const string Folder = "Assets/Forest/Trees";
    const int Cell = 512, Columns = 8, Rows = 4;
    static readonly float[] Distances = { 7f, 22f, 60f, 130f };

    class Source { public string name, prefab, model; public float scale, weight, fallScale = 1f; public int only = -1, leafSplit = 1; public float leafScale = 1f; }

    static readonly Source[] Sources =
    {
        new Source { name = "Hornbeam_A", prefab = "Assets/Forest/Prefabs/Carpinus_Tree.prefab", model = "Assets/Forest/Models/Carpinus_Tree.fbx", scale = 1f, weight = 1.7f, only = 0, leafSplit = 3, leafScale = 0.50f },
        new Source { name = "Hornbeam_B", prefab = "Assets/Forest/Prefabs/Carpinus_Tree.prefab", model = "Assets/Forest/Models/Carpinus_Tree.fbx", scale = 1f, weight = 1.7f, only = 1, leafSplit = 3, leafScale = 0.50f },
    };

    public static List<FarForest.Species> Build(IEnumerable<FarForest.Species> old, StringBuilder report)
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Forest", "Trees");
        var result = new List<FarForest.Species>();
        foreach (var s in Sources) result.Add(Hornbeam(s, report));
        foreach (var kind in old)
            if (!kind.name.StartsWith("Carpinus", StringComparison.Ordinal) && !kind.name.StartsWith("Hornbeam", StringComparison.Ordinal))
                result.Add(Make(kind.name, kind.lods[0].parts, kind.weight * (kind.name.Contains("autumn") ? 0.12f : kind.name.StartsWith("Acer", StringComparison.Ordinal) ? 0.5f : 1.2f), 2, 0.64f, report));
        AssetDatabase.SaveAssets();
        return result;
    }

    // ------------------------------------------------------------------ trees grown in the shade of others

    /// <summary>
    /// A tree standing alone keeps its branches down to the ground; among others it races for the light, sheds everything
    /// below and carries a small crown on a long bare trunk. Made from the finished trees, which stay as they are.
    /// </summary>
    public static List<FarForest.Species> Tall(IEnumerable<FarForest.Species> free, StringBuilder report)
    {
        var result = new List<FarForest.Species>();
        foreach (var kind in free)
        {
            if (kind.name.EndsWith("_Tall", StringComparison.Ordinal) || kind.name.StartsWith("Fir", StringComparison.Ordinal) || kind.name.StartsWith("Dead", StringComparison.Ordinal)) continue;
            var box = new Bounds(); bool first = true;
            foreach (var part in kind.lods[1].parts) Grow(ref box, ref first, part);
            float height = box.max.y, cut = height * 0.34f, stretch = Mathf.Clamp((21f - height) / cut + 1f, 1.7f, 3.4f);
            var lods = new List<FarForest.Lod>();
            var bounds = new Bounds(); first = true;
            var line = new StringBuilder(kind.name + "_Tall:");
            for (int level = 0; level < kind.lods.Length; level++)
            {
                var parts = new List<FarForest.Part>(); long total = 0;
                // Only the full model still knows which piece of bark is a branch: reduced wood is made from the finished full one.
                var whole = level == 0 ? null : lods[0].parts.Where(p => !IsLeaf(p.material) && !IsStalk(p.material)).ToArray();
                long woodAll = whole == null ? 0 : whole.Sum(p => (long)p.mesh.GetIndexCount(0) / 3);
                foreach (var part in kind.lods[level].parts.Where(p => level == 0 || IsLeaf(p.material) || IsStalk(p.material)).Concat(whole ?? new FarForest.Part[0]))
                {
                    bool green = IsLeaf(part.material) || IsStalk(part.material);
                    var mesh = level > 0 && !green ? Simplify(part, Mathf.Max(300, (int)(Wood[level] * (part.mesh.GetIndexCount(0) / 3 / (double)woodAll))))
                                                   : Lift(part, cut, stretch, height, green);
                    if (mesh == null) continue;
                    mesh = Store(mesh, kind.name + "_Tall_" + level + "_" + parts.Count);
                    parts.Add(new FarForest.Part { mesh = mesh, submesh = 0, material = part.material, local = Matrix4x4.identity });
                    Grow(ref bounds, ref first, parts[parts.Count - 1]);
                    total += mesh.GetIndexCount(0) / 3;
                }
                lods.Add(new FarForest.Lod { parts = parts.ToArray(), maxDistance = TallDistances[level] });
                line.Append(" " + total);
            }
            float radius = Mathf.Max(bounds.extents.x + Mathf.Abs(bounds.center.x), bounds.extents.z + Mathf.Abs(bounds.center.z));
            var tall = new FarForest.Species { name = kind.name + "_Tall", lods = lods.ToArray(), weight = kind.weight, radius = radius + 1f, crownHeight = bounds.max.y * 0.68f, tall = true };
            Photograph(tall, bounds);
            report.AppendLine(line + " height " + height.ToString("F1") + " -> " + bounds.max.y.ToString("F1") + " radius " + radius.ToString("F1"));
            result.Add(tall);
        }
        AssetDatabase.SaveAssets();
        return result;
    }

    /// <summary>Makes the wood of every reduced level again from the full models (the leaves stay as they are), and the far photographs from that.</summary>
    public static void Rewood(FarForest.Species[] all, StringBuilder report)
    {
        var jobs = new List<(FarForest.Species kind, int level, FarForest.Part like, Vector3[] p, Vector3[] n, Vector2[] uv, int[] t, int target)>();
        var firs = new Dictionary<string, Mesh>();
        foreach (var kind in all)
        {
            if (kind.name.StartsWith("Dead", StringComparison.Ordinal) || LamarioConifers.Grown(kind)) continue;
            bool fir = kind.name.StartsWith("Fir", StringComparison.Ordinal);
            int[] budget = fir ? new[] { 60000, 9000, 3000, 900 } : kind.tall ? Wood : new[] { int.MaxValue, 24000, 8000, 2400 };
            var source = kind.lods[0].parts.Where(p => IsWood(p.material)).Select(p => new FarForest.Part { mesh = p.mesh, submesh = p.submesh, material = p.material, local = p.local }).ToArray();
            if (fir) source[0].mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Folder + "/" + kind.name.Replace("_Tall", "") + (kind.tall ? "_WoodBare" : "_Wood") + ".asset");
            long whole = source.Sum(s => (long)s.mesh.GetIndexCount(s.submesh) / 3);
            bool lumpy = kind.name.StartsWith("Alnus", StringComparison.Ordinal) || kind.name == "Hornbeam_A";
            if (lumpy) Bark(kind);           // the line of the stem as it is measured now
            report.AppendLine("  stem " + kind.name + " to " + kind.stemTop.ToString("F1") + " m: " + string.Join(" ", kind.stem.Select(s => s.z.ToString("F2"))));
            for (int level = fir || lumpy ? 0 : 1; level < 4; level++)
                foreach (var part in source)
                {
                    var mesh = Extract(part); var u = mesh.uv; if (u.Length != mesh.vertexCount) u = new Vector2[mesh.vertexCount];
                    Vector3[] vp = mesh.vertices, vn = mesh.normals;
                    if (lumpy) Even(vp, vn, part.local, kind.stem, kind.stemTop);
                    var tri = mesh.triangles;
                    if (fir && kind.tall)
                    {
                        // Dead branches below the crown break off: stubs stay, not bare rods five metres long.
                        float h = mesh.bounds.max.y, arm = h * 0.035f; var left = new List<int>();
                        for (int k = 0; k < tri.Length; k += 3) { bool far = false; for (int c = 0; c < 3; c++) { var q = vp[tri[k + c]]; if (q.y < h * 0.40f && q.x * q.x + q.z * q.z > arm * arm) far = true; } if (!far) { left.Add(tri[k]); left.Add(tri[k + 1]); left.Add(tri[k + 2]); } }
                        tri = left.ToArray();
                    }
                    jobs.Add((kind, level, part, vp, vn, u, tri, Mathf.Max(60, (int)(budget[level] * (part.mesh.GetIndexCount(part.submesh) / 3 / (double)whole)))));
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
        }
        var made = new Data[jobs.Count];
        Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var (_, _, _, p, n, uv, t, target) = jobs[i];
            if (t.Length / 3 > target) LamarioReduce.Run(ref p, ref n, ref uv, ref t, target);
            var d = new Data(); d.p.AddRange(p); d.n.AddRange(n); d.uv.AddRange(uv); d.t.AddRange(t); made[i] = d;
        });
        foreach (var kind in all)
        {
            var line = new StringBuilder("  wood " + kind.name + ":");
            if (kind.name.StartsWith("Dead", StringComparison.Ordinal)) continue;
            for (int level = 0; level < 4; level++)
            {
                var mine = Enumerable.Range(0, jobs.Count).Where(i => jobs[i].kind == kind && jobs[i].level == level).ToArray();
                if (mine.Length > 0)
                {
                    var parts = kind.lods[level].parts.Where(p => IsLeaf(p.material)).ToList(); int at = 0; long sum = 0;
                    foreach (int i in mine)
                    {
                        if (made[i].t.Count == 0) continue;
                        var mesh = Store(ToMesh(made[i]), kind.name + "_Wood" + level + "_" + at++); sum += made[i].t.Count / 3;
                        parts.Add(new FarForest.Part { mesh = mesh, submesh = 0, material = jobs[i].like.material, local = jobs[i].like.local });
                    }
                    kind.lods[level].parts = parts.ToArray(); line.Append(" " + sum);
                }
                if (!LamarioConifers.Grown(kind)) kind.lods[level].maxDistance = kind.name.StartsWith("Fir", StringComparison.Ordinal) && kind.tall ? new[] { 9f, 26f, 65f, 130f }[level] : kind.tall ? TallDistances[level] : Distances[level];
            }
            report.AppendLine(line.ToString());
        }
        foreach (var kind in all)
        {
            if (kind.name.StartsWith("Dead", StringComparison.Ordinal))
            {
                var alive = all.First(s => "Dead_" + s.name == kind.name);
                kind.lods = alive.lods.Select(l => new FarForest.Lod { maxDistance = l.maxDistance, parts = l.parts.Where(p => IsWood(p.material)).Select(p => new FarForest.Part { mesh = p.mesh, submesh = p.submesh, material = p.material, local = p.local }).ToArray() }).ToArray();
            }
            var box = new Bounds(); bool first = true;
            foreach (var part in kind.lods[1].parts) Grow(ref box, ref first, part);
            Photograph(kind, box);
        }
        AssetDatabase.SaveAssets();
    }

    // The model of the alder has its swellings carved in, every hand's breadth one: the outline of the stem wobbles. Its bark is the scan's
    // business; the stem itself keeps its bend, its taper and the flare of its foot, and loses everything smaller.
    static void Even(Vector3[] p, Vector3[] n, Matrix4x4 local, Vector4[] stem, float top)
    {
        const float Step = 0.10f; const int Turn = 16; int rows = Mathf.CeilToInt((top + 1f) / Step) + 1;
        var sum = new float[rows, Turn]; var weight = new float[rows, Turn]; var back = local.inverse;
        Vector3 Line(float y) { float t = Mathf.Clamp01(y / top) * 11f; int i = Mathf.Min((int)t, 10); return Vector4.Lerp(stem[i], stem[i + 1], t - i); }
        bool On(Vector3 q, out Vector2 d, out float r) { var s = Line(q.y); d = new Vector2(q.x - s.x, q.z - s.y); r = d.magnitude; return q.y < top && r < s.z * 1.7f && r > s.z * 0.4f; }
        foreach (var v in p)
        {
            var q = local.MultiplyPoint3x4(v); if (!On(q, out var d, out float r)) continue;
            int y = Mathf.Clamp(Mathf.RoundToInt((q.y + 1f) / Step), 0, rows - 1), a = (Mathf.RoundToInt(Mathf.Atan2(d.y, d.x) / 6.2831853f * Turn) + Turn) % Turn;
            sum[y, a] += r; weight[y, a] += 1f;
        }
        var soft = new float[rows, Turn];
        for (int y = 0; y < rows; y++) for (int a = 0; a < Turn; a++)
        {
            float s = 0f, w = 0f;
            for (int j = -8; j <= 8; j++) for (int i = -5; i <= 5; i++)
            {
                int yy = y + j, aa = (a + i + Turn) % Turn; if (yy < 0 || yy >= rows || weight[yy, aa] == 0f) continue;
                float g = Mathf.Exp(-j * j / 18f - i * i / 6f); s += sum[yy, aa] / weight[yy, aa] * g; w += g;
            }
            soft[y, a] = w > 0f ? s / w : 0f;
        }
        float At(float y, float a)
        {
            y = Mathf.Clamp((y + 1f) / Step, 0f, rows - 1.001f); a = Mathf.Repeat(a / 6.2831853f * Turn, Turn); int i = (int)y, k = (int)a % Turn; float u = y - i, v = a - (int)a;
            return Mathf.Lerp(Mathf.Lerp(soft[i, k], soft[i, (k + 1) % Turn], v), Mathf.Lerp(soft[i + 1, k], soft[i + 1, (k + 1) % Turn], v), u);
        }
        for (int i = 0; i < p.Length; i++)
        {
            var q = local.MultiplyPoint3x4(p[i]); if (!On(q, out var d, out float r)) continue;
            float a = Mathf.Atan2(d.y, d.x), want = At(q.y, a); if (want <= 0f) continue;
            float w = Mathf.InverseLerp(top, top * 0.85f, q.y); var s = Line(q.y); d *= Mathf.Lerp(1f, want / r, w);
            p[i] = back.MultiplyPoint3x4(new Vector3(s.x + d.x, q.y, s.y + d.y));
            var m = new Vector3(d.x, 0f, d.y).normalized; m.y = -(At(q.y + 0.1f, a) - At(q.y - 0.1f, a)) / 0.2f;
            n[i] = Vector3.Slerp(n[i], back.MultiplyVector(m).normalized, w).normalized;
        }
    }

    static readonly int[] Wood = { int.MaxValue, 14000, 4500, 1500 };
    // The crown is never closer than its height, so it needs less detail than one at eye level.
    public static readonly float[] TallDistances = { 6f, 16f, 42f, 100f };

    static Mesh Lift(FarForest.Part part, float cut, float stretch, float height, bool leaves)
    {
        var source = part.mesh;
        var tris = source.GetTriangles(part.submesh);
        var v = source.vertices; var n = source.normals; var uv = source.uv;
        var turn = part.local.inverse.transpose;
        var parent = new int[v.Length]; for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        for (int t = 0; t < tris.Length; t += 3) { parent[Find(tris[t + 1])] = Find(tris[t]); parent[Find(tris[t + 2])] = Find(tris[t]); }
        var p = new Vector3[v.Length]; var low = new float[v.Length]; var high = new float[v.Length]; var wide = new Vector4[v.Length]; var used = new bool[v.Length];
        for (int i = 0; i < v.Length; i++) { low[i] = 1e9f; high[i] = -1e9f; wide[i] = new Vector4(1e9f, -1e9f, 1e9f, -1e9f); }
        foreach (int i in tris)
        {
            if (used[i]) continue;
            used[i] = true;
            p[i] = part.local.MultiplyPoint3x4(v[i]);
            int r = Find(i);
            low[r] = Mathf.Min(low[r], p[i].y); high[r] = Mathf.Max(high[r], p[i].y);
        }
        // How fast the bark picture runs up the trunk, so that it is not stretched along with it.
        Vector2 along = Vector2.zero;
        if (!leaves && uv.Length == v.Length)
        {
            double sy = 0, syy = 0, su = 0, sv = 0, suy = 0, svy = 0; int c = 0;
            for (int i = 0; i < v.Length; i++)
            {
                if (!used[i] || p[i].y > cut || p[i].y < 0.2f || low[Find(i)] > cut * 0.3f) continue;
                sy += p[i].y; syy += p[i].y * p[i].y; su += uv[i].x; sv += uv[i].y; suy += uv[i].x * p[i].y; svy += uv[i].y * p[i].y; c++;
            }
            double d = c * syy - sy * sy;
            if (c > 10 && d > 1e-9) along = new Vector2((float)((c * suy - su * sy) / d), (float)((c * svy - sv * sy) / d));
            if (Mathf.Abs(along.x) < Mathf.Abs(along.y)) along.x = 0f; else along.y = 0f;
        }
        var data = new Data();
        var map = new int[v.Length]; for (int i = 0; i < map.Length; i++) map[i] = -1;
        for (int t = 0; t < tris.Length; t += 3)
        {
            int r = Find(tris[t]);
            if (leaves)
            {
                float y = (low[r] + high[r]) * 0.5f, bare = cut * 1.10f;
                float chance = Mathf.InverseLerp(bare, bare + height * 0.16f, y);
                uint h = unchecked((uint)(Mathf.RoundToInt(p[r].x * 997f) * 73856093 ^ Mathf.RoundToInt(p[r].z * 991f) * 19349663 ^ Mathf.RoundToInt(p[r].y * 983f) * 83492791)); h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                if ((h & 0xffff) / 65535f >= chance) continue;
            }
            else if (high[r] < cut * 0.95f && low[r] > cut * 0.08f) continue;            // a branch that died in the shade and fell
            for (int k = 0; k < 3; k++)
            {
                int i = tris[t + k];
                if (map[i] < 0)
                {
                    map[i] = data.p.Count;
                    // The stretch fades out around the foot of the crown, so no trunk has a kink there.
                    float y = p[i].y, f = Mathf.Clamp(y, 0f, cut), lift = (stretch - 1f) * (f - f * f / (2f * cut)) * 1.35f;
                    float slope = y > 0f && y < cut ? 1f + (stretch - 1f) * (1f - f / cut) * 1.35f : 1f;
                    float narrow = Mathf.Lerp(1f, 0.82f, Mathf.InverseLerp(cut * 0.5f, height * 0.7f, y));
                    data.p.Add(new Vector3(p[i].x * narrow, y + lift, p[i].z * narrow));
                    var m = turn.MultiplyVector(n[i]); m.y /= slope;
                    data.n.Add(m.normalized);
                    data.uv.Add(uv.Length > i ? uv[i] + along * lift : Vector2.zero);
                }
                data.t.Add(map[i]);
            }
        }
        return data.t.Count == 0 ? null : ToMesh(data);
    }

    /// <summary>Where the trunk stands at chest height, how thick it is there: x, z, radius, in the tree's own metres.</summary>
    public static Vector4 Trunk(FarForest.Species kind)
    {
        var at = new List<Vector2>();
        foreach (var part in kind.lods[0].parts)
        {
            if (IsLeaf(part.material) || IsStalk(part.material)) continue;
            var v = part.mesh.vertices; var seen = new HashSet<int>();
            var tri = part.mesh.GetTriangles(part.submesh);
            // Points where the bark crosses a plane 1.1 m up.
            for (int t = 0; t < tri.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    Vector3 a = part.local.MultiplyPoint3x4(v[tri[t + k]]), b = part.local.MultiplyPoint3x4(v[tri[t + (k + 1) % 3]]);
                    if ((a.y - 1.1f) * (b.y - 1.1f) >= 0f) continue;
                    var c = Vector3.Lerp(a, b, (1.1f - a.y) / (b.y - a.y)); at.Add(new Vector2(c.x, c.z));
                }
        }
        if (at.Count < 4) return new Vector4(0f, 0f, 0.2f, 0f);
        // The stem nearest the foot; side branches at that height are left out by taking the middle value.
        Vector2 centre = Vector2.zero; float radius = 0.3f;
        for (int round = 0; round < 6; round++)
        {
            var near = at.Where(q => (q - centre).magnitude < Mathf.Max(0.12f, radius * 1.8f)).ToList();
            if (near.Count < 4) break;
            var xs = near.Select(q => q.x).OrderBy(q => q).ToList(); var ys = near.Select(q => q.y).OrderBy(q => q).ToList();
            centre = new Vector2((xs[near.Count / 20] + xs[near.Count - 1 - near.Count / 20]) * 0.5f, (ys[near.Count / 20] + ys[near.Count - 1 - near.Count / 20]) * 0.5f);
            var c = centre; var ds = near.Select(q => (q - c).magnitude).OrderBy(q => q).ToList(); radius = ds[ds.Count / 2];
        }
        return new Vector4(centre.x, centre.y, Mathf.Clamp(radius, 0.05f, 0.8f), at.Count);
    }

    // ------------------------------------------------------------------ bark

    static bool IsWood(Material m) { return !IsLeaf(m) && !IsStalk(m) && !m.name.Contains("Cap"); }

    /// <summary>Gives a tree its scanned bark and measures the line of its stem, which the shader wraps the scan around.</summary>
    public static string Bark(FarForest.Species kind)
    {
        // scan, width and height (m) and relief (m) of it, how many trees carry moss, tint
        var (scan, wide, tall, relief, mossy, tint) =
            kind.name.StartsWith("Hornbeam", StringComparison.Ordinal) ? ("BarkZelkova", 0.75f, 0.75f, 0.006f, 0.55f, new Color(0.62f, 0.60f, 0.56f)) :
            kind.name.StartsWith("Bush", StringComparison.Ordinal) ? ("BarkZelkova", 0.75f, 0.75f, 0.006f, 0.55f, new Color(0.62f, 0.60f, 0.56f)) : kind.name.StartsWith("Alnus", StringComparison.Ordinal) ? ("BarkOld", 1.25f, 1.25f, 0.017f, 0.7f, new Color(0.78f, 0.74f, 0.70f)) :
            kind.name.StartsWith("Acer", StringComparison.Ordinal) ? ("BarkOak", 0.95f, 1.9f, 0.022f, 0.8f, new Color(0.80f, 0.78f, 0.74f)) :
            kind.name.StartsWith("Fir", StringComparison.Ordinal) ? ("BarkPine", 0.85f, 0.85f, 0.022f, 0.4f, new Color(0.60f, 0.62f, 0.63f)) : ("BarkMaple", 0.9f, 0.9f, 0.006f, 0.5f, Color.white);
        string name = scan.Replace("Bark", "Bark_"), path = Folder + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Lamario/Bark");
        if (shader == null) throw new Exception("shader Lamario/Bark did not compile");
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        m.shader = shader;
        foreach (var part in new[] { "_CH", "_NOS" })
        {
            m.SetTexture("_Bark" + part, AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Ground/Textures/" + scan + part + ".png"));
            m.SetTexture("_Moss" + part, AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Ground/Textures/Moss" + part + ".png"));
        }
        m.SetVector("_Wind", new Vector4(0.30f, 0f, 0f, 0f));
        m.SetVector("_Tile", new Vector4(wide, tall, relief, mossy));
        m.SetVector("_Tint", tint);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);

        // The line of the stem, found ring by ring on the full model.
        var big = kind.lods[0].parts.Where(p => IsWood(p.material)).OrderByDescending(p => p.mesh.GetIndexCount(p.submesh)).ToArray();
        float top = big.Max(p => p.local.MultiplyPoint3x4(p.mesh.bounds.max).y) * (kind.tall ? 0.62f : 0.42f);
        var rings = new List<Vector2>[12];
        for (int i = 0; i < 12; i++) rings[i] = new List<Vector2>();
        foreach (var part in big)
        {
            var v = part.mesh.vertices; var tri = part.mesh.GetTriangles(part.submesh);
            for (int i = 0; i < v.Length; i++) v[i] = part.local.MultiplyPoint3x4(v[i]);
            for (int t = 0; t < tri.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    Vector3 a = v[tri[t + k]], b = v[tri[t + (k + 1) % 3]];
                    float lo = Mathf.Min(a.y, b.y), hi = Mathf.Max(a.y, b.y);
                    if (hi < 0.1f || lo > top) continue;
                    for (int i = 0; i < 12; i++)
                    {
                        float y = i == 0 ? 0.3f : top * i / 11f;
                        if (y <= lo || y >= hi) continue;
                        var c = Vector3.Lerp(a, b, (y - a.y) / (b.y - a.y)); rings[i].Add(new Vector2(c.x, c.z));
                    }
                }
        }
        kind.stem = new Vector4[12];
        // Each ring: the circle that is there most of the way round, near the one below. A stub beside the stem is a small circle or half a one.
        Vector2 centre = new Vector2(kind.trunk.x, kind.trunk.y); float radius = 0f; bool lost = false; var draw = new System.Random(5); var bins = new bool[24];
        for (int i = 0; i < 12; i++)
        {
            var from = centre; float reach = i == 0 ? 0.35f : radius * 0.6f + 0.12f, most = i == 0 ? 0.6f : Mathf.Max(radius * 1.25f, kind.stem[0].z * 1.05f), best = 0f; var found = centre; float broad = 0f;
            var near = lost ? new List<Vector2>() : rings[i].Where(q => (q - from).magnitude < reach + most).ToList();
            for (int k = 0; k < 900 && near.Count > 8; k++)
            {
                Vector2 a = near[draw.Next(near.Count)], b = near[draw.Next(near.Count)] - a, c = near[draw.Next(near.Count)] - a; float det = 2f * (b.x * c.y - b.y * c.x);
                if (Mathf.Abs(det) < 1e-5f) continue;
                var mid = new Vector2(c.y * b.sqrMagnitude - b.y * c.sqrMagnitude, b.x * c.sqrMagnitude - c.x * b.sqrMagnitude) / det; float r = mid.magnitude; mid += a;
                if (r < 0.03f || r > most || (mid - from).magnitude > reach) continue;
                Array.Clear(bins, 0, 24); int round = 0; float off = 0f; int hits = 0;
                foreach (var q in near) { var d = q - mid; float e = Mathf.Abs(d.magnitude - r) / r; if (e > 0.14f) continue; hits++; off += e; int s = (int)((Mathf.Atan2(d.y, d.x) / 6.2831853f + 0.5f) * 23.99f); if (!bins[s]) { bins[s] = true; round++; } }
                float score = round - 40f * off / Mathf.Max(hits, 1) + 5f * Mathf.Min(r / (i == 0 ? 0.12f : radius), 1f);
                if (round >= 14 && score > best) { best = score; found = mid; broad = r; }
            }
            if (best <= 0f) lost = true; else { centre = found; radius = broad; }            // no such circle: the stem has forked, each limb with a bark of its own
            kind.stem[i] = new Vector4(centre.x, centre.y, lost ? 0f : radius, 0f);
        }
        kind.stemTop = top;
        float thick = kind.stem[1].z > 0f ? kind.stem[1].z : 0.25f;
        kind.barkRound = Mathf.Max(1f, Mathf.Round(thick * 6.2832f / wide));

        // Branches keep the picture coordinates of the model; how many metres one of them spans is measured.
        foreach (var lod in kind.lods)
            foreach (var part in lod.parts)
            {
                if (!IsWood(part.material)) continue;
                var v = part.mesh.vertices; var uv = part.mesh.uv; var tri = part.mesh.GetTriangles(part.submesh);
                var us = new List<float>(); var vs = new List<float>();
                float scale = part.local.lossyScale.x; int step = Mathf.Max(3, tri.Length / 9000 * 3);
                for (int t = 0; uv.Length == v.Length && t + 2 < tri.Length; t += step)
                {
                    Vector3 e1 = v[tri[t + 1]] - v[tri[t]], e2 = v[tri[t + 2]] - v[tri[t]]; Vector2 d1 = uv[tri[t + 1]] - uv[tri[t]], d2 = uv[tri[t + 2]] - uv[tri[t]];
                    var n = Vector3.Cross(e1, e2); float area = n.magnitude; if (area < 1e-10f) continue;
                    // Slope of u and v along the surface.
                    var gu = (Vector3.Cross(n, e1) * d2.x - Vector3.Cross(n, e2) * d1.x) / (area * area); var gv = (Vector3.Cross(n, e1) * d2.y - Vector3.Cross(n, e2) * d1.y) / (area * area);
                    us.Add(gu.magnitude / scale); vs.Add(gv.magnitude / scale);
                }
                us.Sort(); vs.Sort();
                float perU = us.Count > 0 ? Mathf.Clamp(us[us.Count / 2], 0.02f, 60f) : 1f, perV = vs.Count > 0 ? Mathf.Clamp(vs[vs.Count / 2], 0.02f, 60f) : 1f;
                // The picture is long along the branch: fewer pictures per metre that way.
                bool alongU = perU < perV;
                part.barkUV = alongU ? new Vector4(1f / (perV * wide), 1f / (perU * tall), 1f, 0f) : new Vector4(1f / (perU * wide), 1f / (perV * tall), 0f, 0f);
                part.material = m;
            }
        // Where leaves hang: seen by LamarioLeaves and LamarioDrips.
        var hang = new List<Vector3>(); var pick = new System.Random(3);
        foreach (var part in kind.lods[kind.lods.Length - 1].parts)
        {
            if (IsWood(part.material)) continue;
            var v = part.mesh.vertices; var tri = part.mesh.GetTriangles(part.submesh);
            for (int i = 0; i < 260 && tri.Length > 0; i++) hang.Add(part.local.MultiplyPoint3x4(v[tri[pick.Next(tri.Length)]]));
        }
        kind.needles = kind.name.StartsWith("Fir", StringComparison.Ordinal);
        kind.leaves = hang.OrderBy(_ => pick.Next()).Take(260).ToArray();
        return "  bark " + string.Join(" ", kind.stem.Select(q => q.z.ToString("F2"))) + " " + kind.name + ": " + name + ", stem to " + top.ToString("F1") + " m, radius " + thick.ToString("F2") + ", rings " + kind.stem.Count(q => q.z > 0f) + ", around " + kind.barkRound;
    }

    /// <summary>
    /// Three scanned firs, for the open and, larger, for the wood; and dead trees that still stand, bare. They keep company with
    /// the broadleaf trees already there.
    /// </summary>
    public static List<FarForest.Species> More(List<FarForest.Species> have, StringBuilder report)
    {
        bool again = Environment.GetCommandLineArgs().Contains("-rebuildFirs");
        var result = have.Where(s => !again || !(s.name.StartsWith("Fir", StringComparison.Ordinal) || s.name.StartsWith("Dead", StringComparison.Ordinal))).ToList();
        // Deep in a wood the lowest boughs get no light: their needles are gone, the dead twigs stay.
        Mesh Shed(Mesh sprigs, float below)
        {
            var v = sprigs.vertices; var t = sprigs.triangles; var keep = new List<int>(); var ragged = new System.Random(9);
            for (int i = 0; i + 5 < t.Length; i += 6) if (v[t[i]].y > below * (0.6f + 0.8f * (float)ragged.NextDouble())) for (int k = 0; k < 6; k++) keep.Add(t[i + k]);
            var mesh = UnityEngine.Object.Instantiate(sprigs); mesh.triangles = keep.ToArray(); mesh.RecalculateBounds();
            return Store(mesh, sprigs.name + "_Shed");
        }
        if (!result.Any(s => s.name.StartsWith("Fir", StringComparison.Ordinal)))
        {
            string[] names = { "Fir_A", "Fir_B", "Fir_C" }; int at = 0;
            // The scan has no picture coordinates; Tools/landscape/firs_split.py and firs.py measured every shoot and twig and set photographed sprigs there.
            var look = LamarioScans.Get("fir_sapling_medium")[0].materials;
            Material sprig = look.First(IsLeaf), wood = look.First(m => !IsLeaf(m));
            using var file = new BinaryReader(File.OpenRead("Tools/landscape/data/firs.bin"));
            T[] Read<T>(int count) where T : struct
            {
                return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, T>(file.ReadBytes(count * System.Runtime.InteropServices.Marshal.SizeOf<T>())).ToArray();
            }
            Mesh Next(string name)
            {
                int nv = file.ReadInt32(), nt = file.ReadInt32();
                var mesh = new Mesh { indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(Read<Vector3>(nv)); mesh.SetNormals(Read<Vector3>(nv)); mesh.SetUVs(0, Read<Vector2>(nv)); mesh.SetTriangles(Read<int>(nt * 3), 0);
                mesh.RecalculateTangents(); mesh.RecalculateBounds();
                return Store(mesh, name);
            }
            for (int trees = file.ReadInt32(); at < trees;)
            {
                Mesh free = Next(names[at] + "_Wood"), bare = Next(names[at] + "_WoodBare"), sprigs = Next(names[at] + "_Sprigs");
                FarForest.Part[] Grown(Mesh stem, Mesh green, float k)
                {
                    var size = Matrix4x4.Scale(Vector3.one * k);
                    return new[] { new FarForest.Part { mesh = stem, material = wood, local = size }, new FarForest.Part { mesh = green, material = sprig, local = size } };
                }
                foreach (var m in new[] { sprig })
                {
                    // Moves with the wood it hangs on; needles let little light through and are darker than leaves.
                    m.SetVector("_Wind", new Vector4(0.30f, 0.006f, 0f, 0f)); m.SetVector("_Look", new Vector4(0.45f, 0.78f, 0f, 1f)); m.SetFloat("_Translucency", 0.18f);
                    m.SetFloat("_Cutoff", 0.35f); m.SetColor("_BaseColor", new Color(0.62f, 0.72f, 0.60f).gamma);
                    EditorUtility.SetDirty(m);
                }
                result.Add(Make(names[at], Grown(free, sprigs, 1.25f), 1.1f, 1, 1f, report, true));
                var tall = Make(names[at] + "_Tall", Grown(bare, Shed(sprigs, bare.bounds.max.y * 0.36f), new[] { 2.4f, 2.8f, 3.2f }[at]), 0.9f, 1, 1f, report, true);
                tall.tall = true; tall.crownHeight *= 1.15f;
                for (int l = 0; l < 4; l++) tall.lods[l].maxDistance = new[] { 9f, 26f, 65f, 130f }[l];
                result.Add(tall);
                at++;
            }
        }
        if (!result.Any(s => s.name.StartsWith("Dead", StringComparison.Ordinal)))
            foreach (var kind in result.Where(s => s.tall && s.name.StartsWith("Alnus", StringComparison.Ordinal)).ToArray())
            {
                var dead = new FarForest.Species { name = "Dead_" + kind.name, tall = true, weight = 0.10f, radius = kind.radius, crownHeight = kind.crownHeight };
                dead.lods = kind.lods.Select(l => new FarForest.Lod { maxDistance = l.maxDistance, parts = l.parts.Where(p => IsWood(p.material))
                    .Select(p => new FarForest.Part { mesh = p.mesh, submesh = p.submesh, material = p.material, local = p.local }).ToArray() }).ToArray();
                var box = new Bounds(); bool first = true;
                foreach (var part in dead.lods[1].parts) Grow(ref box, ref first, part);
                Photograph(dead, box);
                result.Add(dead);
            }
        AssetDatabase.SaveAssets();
        return result;
    }

    static FarForest.Species Hornbeam(Source s, StringBuilder report)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(s.model);
        if (!importer.isReadable) { importer.isReadable = true; importer.SaveAndReimport(); }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(s.prefab);
        // Two different trees share this file, seven metres apart; each stands on its own foot here.
        var filters = prefab.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && f.sharedMesh.name.StartsWith("Carpinus", StringComparison.Ordinal))
                            .OrderBy(f => f.sharedMesh.name.Contains("Broadleaf") ? 1 : 0).ToArray();
        var filter = filters[s.only];
        var local = Matrix4x4.Scale(Vector3.one * s.scale) * filter.transform.localToWorldMatrix;
        local.SetColumn(3, new Vector4(0f, 0f, 0f, 1f));
        var materials = filter.GetComponent<MeshRenderer>().sharedMaterials;
        var parts = new List<FarForest.Part>();
        for (int k = 0; k < filter.sharedMesh.subMeshCount; k++)
            parts.Add(new FarForest.Part { mesh = filter.sharedMesh, submesh = k, material = materials[Mathf.Min(k, materials.Length - 1)], local = local });
        return Make(s.name, parts.ToArray(), s.weight, s.leafSplit, s.leafScale, report);
    }

    static bool IsLeaf(Material m) { return m.name.Contains("Leaf") || m.name.Contains("twigs"); }
    static bool IsStalk(Material m) { return m.name.Contains("Petiole"); }

    class Data
    {
        public readonly List<Vector3> p = new List<Vector3>(), n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int> t = new List<int>();
    }

    static FarForest.Species Make(string name, FarForest.Part[] full, float weight, int split, float leafScale, StringBuilder report, bool light = false)
    {
        full = full.Where(p => p.mesh != null && p.material != null).ToArray();
        var line = new StringBuilder(name + ":");
        var lods = new List<FarForest.Lod>();
        // share of the leaves, how much wider each becomes, triangles for trunk and branches, share of the leaf stalks
        var levels = new[] { (1f, 1f, 140000, 1f), (1f, 1f, 24000, 0f), (0.42f, 1.45f, 8000, 0f), (0.13f, 2.3f, 2400, 0f) };
        if (light) levels = new[] { (1f, 1f, 60000, 1f), (0.66f, 1.18f, 7000, 0f), (0.32f, 1.6f, 2200, 0f), (0.11f, 2.6f, 700, 0f) };      // sprigs, a hundred times a leaf
        var bounds = new Bounds(); bool first = true;
        for (int level = 0; level < levels.Length; level++)
        {
            var (keep, grow, wood, stalks) = levels[level];
            var parts = new List<FarForest.Part>();
            long total = 0, woodAll = full.Where(p => !IsLeaf(p.material) && !IsStalk(p.material)).Sum(p => (long)p.mesh.GetIndexCount(p.submesh) / 3);
            foreach (var part in full)
            {
                Mesh mesh;
                if (IsLeaf(part.material))
                {
                    if (level == 0 && split == 1) { parts.Add(part); total += part.mesh.GetIndexCount(part.submesh) / 3; Grow(ref bounds, ref first, part); continue; }
                    mesh = Leaves(part, level > 0 || light, keep, grow, split, leafScale);
                }
                else if (level == 0 && !light && part.mesh.GetIndexCount(part.submesh) / 3 < 60000) { parts.Add(part); total += part.mesh.GetIndexCount(part.submesh) / 3; Grow(ref bounds, ref first, part); continue; }
                else if (IsStalk(part.material))
                {
                    if (stalks <= 0f) continue;
                    mesh = Simplify(part, Mathf.Max(2000, (int)(part.mesh.GetIndexCount(part.submesh) / 3 * 0.12f)));
                }
                else mesh = Simplify(part, Mathf.Max(300, (int)(wood * ((part.mesh.GetIndexCount(part.submesh) / 3) / (double)woodAll))));
                if (mesh == null || mesh.GetIndexCount(0) == 0) continue;
                mesh = Store(mesh, name + "_" + level + "_" + parts.Count);
                parts.Add(new FarForest.Part { mesh = mesh, submesh = 0, material = part.material, local = part.local });
                Grow(ref bounds, ref first, parts[parts.Count - 1]);
                total += mesh.GetIndexCount(0) / 3;
            }
            lods.Add(new FarForest.Lod { parts = parts.ToArray(), maxDistance = Distances[level] });
            line.Append(" " + total);
        }
        float radius = Mathf.Max(bounds.extents.x + Mathf.Abs(bounds.center.x), bounds.extents.z + Mathf.Abs(bounds.center.z));
        var species = new FarForest.Species
        {
            name = name, lods = lods.ToArray(), weight = weight, radius = radius + 1f, crownHeight = bounds.max.y * 0.55f
        };
        Photograph(species, bounds);
        report.AppendLine(line + " height " + bounds.max.y.ToString("F1") + " radius " + radius.ToString("F1"));
        return species;
    }

    internal static void Grow(ref Bounds b, ref bool first, FarForest.Part part)
    {
        var m = part.mesh.bounds;
        for (int i = 0; i < 8; i++)
        {
            var c = part.local.MultiplyPoint3x4(m.center + Vector3.Scale(m.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
            if (first) { b = new Bounds(c, Vector3.zero); first = false; } else b.Encapsulate(c);
        }
    }

    internal static Mesh Store(Mesh mesh, string name)
    {
        string path = Folder + "/" + name + ".asset";
        mesh.name = name; if (name.StartsWith("Grown", StringComparison.Ordinal) || name.StartsWith("Spruce", StringComparison.Ordinal)) MeshUtility.SetMeshCompression(mesh, ModelImporterMeshCompression.Low);
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
        EditorUtility.CopySerialized(mesh, old);
        old.MarkModified(); old.UploadMeshData(false);      // the graphics card would go on drawing the old one, also in the photographs
        EditorUtility.SetDirty(old);
        return old;
    }

    // ------------------------------------------------------------------ wood

    static Mesh Extract(FarForest.Part part)
    {
        var source = part.mesh;
        var tris = source.GetTriangles(part.submesh);
        var v = source.vertices; var n = source.normals; var u = source.uv;
        var map = new int[v.Length]; for (int i = 0; i < map.Length; i++) map[i] = -1;
        var d = new Data();
        foreach (int old in tris)
        {
            if (map[old] < 0) { map[old] = d.p.Count; d.p.Add(v[old]); d.n.Add(n[old]); d.uv.Add(u.Length > old ? u[old] : Vector2.zero); }
            d.t.Add(map[old]);
        }
        return ToMesh(d);
    }

    static Mesh ToMesh(Data d)
    {
        var mesh = new Mesh { indexFormat = d.p.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(d.p); mesh.SetNormals(d.n); mesh.SetUVs(0, d.uv); mesh.SetTriangles(d.t, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh Simplify(FarForest.Part part, int target)
    {
        var mesh = Extract(part);
        if (mesh.GetIndexCount(0) / 3 <= target) return mesh;
        var p = mesh.vertices; var n = mesh.normals; var u = mesh.uv; var t = mesh.triangles;
        if (u.Length != p.Length) u = new Vector2[p.Length];
        LamarioReduce.Run(ref p, ref n, ref u, ref t, target);
        UnityEngine.Object.DestroyImmediate(mesh);
        var data = new Data(); data.p.AddRange(p); data.n.AddRange(n); data.uv.AddRange(u); data.t.AddRange(t);
        return ToMesh(data);
    }

    // ------------------------------------------------------------------ leaves

    // Every leaf is its own island of triangles. As a card, the island is replaced by the one parallelogram that puts each
    // point of the leaf picture where the leaf had it, so size, place and direction are unchanged.
    static Mesh Leaves(FarForest.Part part, bool cards, float keep, float grow, int split, float leafScale)
    {
        var source = part.mesh;
        var tris = source.GetTriangles(part.submesh);
        var v = source.vertices; var n = source.normals; var uv = source.uv;
        var parent = new int[v.Length]; for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        for (int t = 0; t < tris.Length; t += 3) { parent[Find(tris[t + 1])] = Find(tris[t]); parent[Find(tris[t + 2])] = Find(tris[t]); }
        var islands = new Dictionary<int, List<int>>();
        for (int t = 0; t < tris.Length; t++) { int r = Find(tris[t]); if (!islands.TryGetValue(r, out var l)) islands[r] = l = new List<int>(); l.Add(tris[t]); }

        var random = new System.Random(5);
        float Next() { return (float)random.NextDouble() * 2f - 1f; }
        var d = new Data();
        var map = new Dictionary<int, int>();
        foreach (var island in islands.Values)
        {
            Vector3 centre = Vector3.zero, normal = Vector3.zero;
            Vector2 lo = Vector2.one * 1e9f, hi = -lo, middle = Vector2.zero;
            foreach (int i in island) { centre += v[i]; normal += n[i]; middle += uv[i]; lo = Vector2.Min(lo, uv[i]); hi = Vector2.Max(hi, uv[i]); }
            centre /= island.Count; middle /= island.Count; normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up;
            float size = 0f; foreach (int i in island) size = Mathf.Max(size, (v[i] - centre).magnitude);

            // least squares: position = centre + a * (u - mean u) + b * (v - mean v)
            float uu = 0f, vv = 0f, u_v = 0f; Vector3 pu = Vector3.zero, pv = Vector3.zero;
            foreach (int i in island) { var q = uv[i] - middle; var p = v[i] - centre; uu += q.x * q.x; vv += q.y * q.y; u_v += q.x * q.y; pu += p * q.x; pv += p * q.y; }
            float det = uu * vv - u_v * u_v;
            bool flat = det > 1e-12f;
            Vector3 a = flat ? (pu * vv - pv * u_v) / det : Vector3.zero, b = flat ? (pv * uu - pu * u_v) / det : Vector3.zero;

            for (int copy = 0; copy < split; copy++)
            {
                if (keep < 1f && random.NextDouble() > keep) continue;
                float scale = leafScale * grow * (split > 1 ? 1f + Next() * 0.18f : 1f);
                Vector3 move = Vector3.zero; Quaternion turn = Quaternion.identity;
                if (split > 1)
                {
                    move = new Vector3(Next(), Next(), Next()) * size * 0.75f;
                    turn = Quaternion.AngleAxis(Next() * 70f, normal) * Quaternion.Euler(Next() * 22f, Next() * 22f, Next() * 22f);
                }
                Vector3 Place(Vector3 p) { return centre + move + turn * (p * scale); }
                if (cards && flat)
                {
                    int at = d.p.Count;
                    Vector3 face = turn * normal, wide = (turn * a).normalized;
                    for (int c = 0; c < 4; c++)
                    {
                        var corner = new Vector2((c & 1) == 0 ? lo.x : hi.x, c < 2 ? lo.y : hi.y);
                        var q = corner - middle;
                        d.p.Add(Place(a * q.x + b * q.y));
                        d.n.Add((face + wide * ((c & 1) == 0 ? -0.3f : 0.3f)).normalized);   // a leaf is a shallow trough, not a mirror
                        d.uv.Add(corner);
                    }
                    bool up = Vector3.Dot(Vector3.Cross(d.p[at + 2] - d.p[at], d.p[at + 1] - d.p[at]), face) > 0f;
                    d.t.AddRange(up ? new[] { at, at + 2, at + 1, at + 1, at + 2, at + 3 } : new[] { at, at + 1, at + 2, at + 1, at + 3, at + 2 });
                }
                else
                {
                    map.Clear();
                    foreach (int i in island)
                    {
                        if (!map.TryGetValue(i, out int id)) { map[i] = id = d.p.Count; d.p.Add(Place(v[i] - centre)); d.n.Add(turn * n[i]); d.uv.Add(uv[i]); }
                        d.t.Add(id);
                    }
                }
            }
        }
        return ToMesh(d);
    }

    // ------------------------------------------------------------------ photographs for the distance

    internal static void Photograph(FarForest.Species species, Bounds bounds)
    {
        const int Fine = 2, big = Cell * Fine;
        float middle = bounds.max.y * 0.5f;
        float half = Mathf.Max(middle, species.radius - 1f) * 1.04f;
        var shader = Shader.Find("Hidden/Lamario/TreeBake");
        var target = new RenderTexture(big, big, 32, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var read = new Texture2D(big, big, TextureFormat.RGBA32, false, true);
        int w = Cell * Columns, h = Cell * Rows;
        var colour = new Vector4[w * h]; var normal = new Vector4[w * h];
        var used = new List<Material>();
        var parts = species.lods[1].parts;
        foreach (var part in parts)
        {
            var m = new Material(shader);
            bool bark = !part.material.HasProperty("_BaseMap");
            m.SetTexture("_BaseMap", part.material.GetTexture(bark ? "_Bark_CH" : "_BaseMap"));
            m.SetColor("_BaseColor", bark ? new Color(0.55f, 0.52f, 0.48f).gamma : part.material.GetColor("_BaseColor"));
            m.SetFloat("_Cut", bark ? 0f : part.material.GetFloat("_AlphaClip"));
            m.SetFloat("_Cutoff", bark ? 0f : part.material.GetFloat("_Cutoff") * (species.name.StartsWith("Fir", StringComparison.Ordinal) ? 0.30f : 1f));   // needles are thinner than a point of the photograph
            m.SetVector("_Middle", new Vector4(0f, bounds.max.y * 0.58f, 0f, Mathf.Max(species.radius - 1f, bounds.max.y * 0.45f)));
            used.Add(m);
        }
        for (int row = 0; row < Rows; row++)
            for (int col = 0; col < Columns; col++)
            {
                float az = col / (float)Columns * Mathf.PI * 2f, el = row * 22f * Mathf.Deg2Rad;
                var eye = new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el));
                var centre = new Vector3(0f, middle, 0f);
                var view = Matrix4x4.TRS(centre + eye * 60f, Quaternion.LookRotation(-eye, Vector3.up), new Vector3(1f, 1f, -1f)).inverse;
                var projection = Matrix4x4.Ortho(-half, half, -half, half, 1f, 120f);
                for (int pass = 0; pass < 2; pass++)
                {
                    var cmd = new CommandBuffer();
                    cmd.SetRenderTarget(target);
                    cmd.ClearRenderTarget(true, true, Color.clear);
                    cmd.SetViewProjectionMatrices(view, projection);
                    for (int k = 0; k < parts.Length; k++)
                    {
                        used[k].SetVector("_Eye", eye);
                        cmd.DrawMesh(parts[k].mesh, parts[k].local, used[k], parts[k].submesh, pass);
                    }
                    Graphics.ExecuteCommandBuffer(cmd);
                    cmd.Release();
                    RenderTexture.active = target;
                    read.ReadPixels(new Rect(0, 0, big, big), 0, 0, false);
                    RenderTexture.active = null;
                    var px = read.GetPixels32();
                    var output = pass == 0 ? colour : normal;
                    int cx = col * Cell, cy = row * Cell, which = pass;
                    Parallel.For(0, Cell, y =>
                    {
                        for (int x = 0; x < Cell; x++)
                        {
                            Vector4 sum = Vector4.zero; float n = 0f;
                            for (int j = 0; j < Fine; j++) for (int i = 0; i < Fine; i++)
                            {
                                var c = px[(y * Fine + j) * big + x * Fine + i];
                                if (c.a == 0) continue;
                                // the shader wrote linear light; average that, not the screen code
                                sum += new Vector4(c.r, c.g, c.b, which == 0 ? 0f : c.a) / 255f; n += 1f;
                            }
                            if (n > 0f) { sum /= n; }
                            if (which == 0) sum.w = n / (Fine * Fine); else if (n == 0f) sum = Vector4.zero;
                            output[(cy + y) * w + cx + x] = sum;
                        }
                    });
                }
            }
        // Spread the leaf colour into the empty surroundings, or the edges would darken in the distance.
        for (int pass = 0; pass < 12; pass++) { Spread(colour, normal, w, h); }
        Save(Folder + "/" + species.name + "_Far_Color.png", colour, w, h, true);
        Save(Folder + "/" + species.name + "_Far_Normal.png", normal, w, h, false);
        foreach (var m in used) UnityEngine.Object.DestroyImmediate(m);
        UnityEngine.Object.DestroyImmediate(read); target.Release(); UnityEngine.Object.DestroyImmediate(target);

        string path = Folder + "/" + species.name + "_Far.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) { material = new Material(Shader.Find("Lamario/TreeFar")); AssetDatabase.CreateAsset(material, path); }
        material.shader = Shader.Find("Lamario/TreeFar");
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + species.name + "_Far_Color.png"));
        material.SetTexture("_NormalMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + species.name + "_Far_Normal.png"));
        material.SetVector("_Size", new Vector4(half, middle, species.lods[1].parts[0].mesh.name.StartsWith("Grown", StringComparison.Ordinal) ? 1f : 0f, 0f));
        bool autumn = species.name.Contains("autumn");
        material.SetVector("_Look", new Vector4(0.45f, 0.88f, 0f, 1f));
        material.SetColor("_Translucency", autumn ? new Color(0.16f, 0.06f, 0.015f) : new Color(0.075f, 0.10f, 0.022f));
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        species.far = material;
    }

    static void Spread(Vector4[] colour, Vector4[] normal, int w, int h)
    {
        var c0 = (Vector4[])colour.Clone(); var n0 = (Vector4[])normal.Clone();
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int at = y * w + x;
                if (c0[at].x + c0[at].y + c0[at].z > 0f) continue;
                Vector4 c = Vector4.zero, m = Vector4.zero; float n = 0f;
                for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++)
                {
                    int xx = x + i, yy = y + j;
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h || xx / Cell != x / Cell || yy / Cell != y / Cell) continue;
                    var q = c0[yy * w + xx];
                    if (q.x + q.y + q.z <= 0f) continue;
                    c += q; m += n0[yy * w + xx]; n += 1f;
                }
                if (n == 0f) continue;
                c /= n; c.w = 0f; colour[at] = c; normal[at] = m / n;
            }
        });
    }

    static void Save(string path, Vector4[] data, int w, int h, bool colour)
    {
        var image = new Texture2D(w, h, TextureFormat.RGBA32, false, !colour);
        var px = new Color32[data.Length];
        for (int i = 0; i < px.Length; i++)
        {
            var d = data[i];
            if (colour) { d.x = Mathf.LinearToGammaSpace(d.x); d.y = Mathf.LinearToGammaSpace(d.y); d.z = Mathf.LinearToGammaSpace(d.z); }
            px[i] = new Color(d.x, d.y, d.z, d.w);
        }
        image.SetPixels32(px);
        File.WriteAllBytes(path, image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);
        AssetDatabase.ImportAsset(path);
        var t = (TextureImporter)AssetImporter.GetAtPath(path);
        t.sRGBTexture = colour; t.wrapMode = TextureWrapMode.Clamp; t.anisoLevel = 1; t.mipmapEnabled = true; t.alphaIsTransparency = false;
        t.mipMapsPreserveCoverage = colour; t.alphaTestReferenceValue = 0.36f; t.maxTextureSize = 4096;
        var p = t.GetPlatformTextureSettings("Standalone"); p.overridden = true; p.format = TextureImporterFormat.BC7; p.maxTextureSize = 4096;
        t.SetPlatformTextureSettings(p);
        t.SaveAndReimport();
    }
}
