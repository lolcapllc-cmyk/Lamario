using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Cuts each solid model into a few convex pieces that together follow its real outline, and measures its volume.</summary>
public static class LamarioShapeBaker
{
    const string Path = "Assets/Forest/Generated/LamarioShapes.asset";
    const int Directions = 120, Depth = 4;

    public static LamarioShapes Bake(IEnumerable<Mesh> models, bool again, StringBuilder log)
    {
        var asset = AssetDatabase.LoadAssetAtPath<LamarioShapes>(Path);
        if (asset == null) { asset = ScriptableObject.CreateInstance<LamarioShapes>(); AssetDatabase.CreateAsset(asset, Path); }
        var kept = asset.shapes.Where(s => s.mesh != null && !again && s.hulls != null && s.hulls.Length > 0 && s.hulls.All(h => h != null)).ToList();
        foreach (var old in AssetDatabase.LoadAllAssetsAtPath(Path))
            if (old is Mesh m && !kept.Any(s => s.hulls.Contains(m))) Object.DestroyImmediate(m, true);
        int made = 0;
        foreach (var model in models.Where(m => m != null).Distinct())
        {
            if (kept.Any(s => s.mesh == model)) continue;
            var pieces = new List<Hull>();
            // Some models are kept in hundreds of metres, some in fractions of a millimetre: measured at about one metre instead.
            var soup = Soup(model);
            var size = model.bounds.size;
            float unit = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            for (int i = 0; i < soup.Count; i++) soup[i] /= unit;
            Split(soup, Depth, pieces);
            if (pieces.Count == 0) { log.AppendLine("  no solid shape for " + model.name); continue; }
            var shape = new LamarioShapes.Shape { mesh = model, unit = unit, volume = (float)(pieces.Sum(h => h.volume) * unit * unit * unit), hulls = new Mesh[pieces.Count] };
            for (int i = 0; i < pieces.Count; i++)
            {
                var hull = new Mesh { name = model.name + " hull " + i };
                hull.SetVertices(pieces[i].points);
                hull.SetTriangles(pieces[i].triangles, 0);
                hull.RecalculateNormals();
                hull.RecalculateBounds();
                AssetDatabase.AddObjectToAsset(hull, asset);
                shape.hulls[i] = hull;
            }
            kept.Add(shape);
            made++;
            log.AppendLine("  solid shape: " + model.name + ", " + pieces.Count + " pieces, volume " + shape.volume.ToString("G3") + ", " +
                           (100f * shape.volume / Mathf.Max(1e-30f, size.x * size.y * size.z)).ToString("F0") + "% of its box");
        }
        asset.shapes = kept.ToArray();
        asset.Changed();
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();
        LamarioShapes.Current = asset;
        log.AppendLine("solid shapes: " + asset.shapes.Length + " (" + made + " new)");
        return asset;
    }

    static List<Vector3> Soup(Mesh mesh)
    {
        var v = mesh.vertices;
        var soup = new List<Vector3>();
        for (int s = 0; s < mesh.subMeshCount; s++)
            foreach (int i in mesh.GetTriangles(s)) soup.Add(v[i]);
        return soup;
    }

    static Hull Around(List<Vector3> soup)
    {
        // The outermost points in some fifty directions are enough to describe the outline.
        var best = new Dictionary<int, bool>();
        for (int k = 0; k < Directions; k++)
        {
            float y = 1f - 2f * (k + 0.5f) / Directions, r = Mathf.Sqrt(1f - y * y), a = k * 2.399963f;
            float dx = Mathf.Cos(a) * r, dz = Mathf.Sin(a) * r, far = float.MinValue;
            int at = -1;
            for (int i = 0; i < soup.Count; i++)
            {
                var p = soup[i];
                float d = p.x * dx + p.y * y + p.z * dz;
                if (d > far) { far = d; at = i; }
            }
            if (at >= 0) best[at] = true;
        }
        return Hull.Of(best.Keys.Select(i => soup[i]).Distinct().ToList());
    }

    static void Split(List<Vector3> soup, int depth, List<Hull> result)
    {
        var whole = Around(soup);
        if (whole == null) return;
        if (depth > 0)
        {
            var b = new Bounds(soup[0], Vector3.zero);
            foreach (var p in soup) b.Encapsulate(p);
            float longest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            List<Vector3> bestLow = null, bestHigh = null;
            double least = double.MaxValue;
            for (int axis = 0; axis < 3; axis++)
            {
                if (b.size[axis] < longest * 0.4f) continue;
                Cut(soup, axis, b.center[axis], out var low, out var high);
                Hull a = low.Count > 0 ? Around(low) : null, c = high.Count > 0 ? Around(high) : null;
                if (a == null || c == null) continue;
                if (a.volume + c.volume < least) { least = a.volume + c.volume; bestLow = low; bestHigh = high; }
            }
            if (bestLow != null && least < whole.volume * 0.90)
            {
                Split(bestLow, depth - 1, result);
                Split(bestHigh, depth - 1, result);
                return;
            }
        }
        result.Add(whole);
    }

    static void Cut(List<Vector3> soup, int axis, float at, out List<Vector3> low, out List<Vector3> high)
    {
        low = new List<Vector3>(); high = new List<Vector3>();
        var side = new[] { new List<Vector3>(4), new List<Vector3>(4) };
        for (int i = 0; i < soup.Count; i += 3)
        {
            side[0].Clear(); side[1].Clear();
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = soup[i + k], q = soup[i + (k + 1) % 3];
                float a = p[axis] - at, b = q[axis] - at;
                side[a <= 0f ? 0 : 1].Add(p);
                if (a * b < 0f) { var m = Vector3.Lerp(p, q, a / (a - b)); side[0].Add(m); side[1].Add(m); }
            }
            for (int s = 0; s < 2; s++)
                for (int k = 2; k < side[s].Count; k++) { var to = s == 0 ? low : high; to.Add(side[s][0]); to.Add(side[s][k - 1]); to.Add(side[s][k]); }
        }
    }

    /// <summary>A convex hull, grown one point at a time.</summary>
    class Hull
    {
        public List<Vector3> points = new List<Vector3>();
        public List<int> triangles = new List<int>();
        public double volume;

        public static Hull Of(List<Vector3> p)
        {
            if (p.Count < 4) return null;
            // First a tetrahedron as large as can be found.
            int a = 0, b = 0, c = -1, d = -1;
            float far = 0f;
            for (int i = 0; i < p.Count; i++) for (int j = i + 1; j < p.Count; j++) { float s = (p[i] - p[j]).sqrMagnitude; if (s > far) { far = s; a = i; b = j; } }
            if (far <= 0f) return null;
            float size = Mathf.Sqrt(far), most = 0f;
            for (int i = 0; i < p.Count; i++) { float s = Vector3.Cross((p[b] - p[a]) / size, p[i] - p[a]).magnitude; if (s > most) { most = s; c = i; } }
            if (most < size * 1e-3f) return null;
            var n = Vector3.Cross(p[b] - p[a], p[c] - p[a]).normalized;
            most = 0f;
            for (int i = 0; i < p.Count; i++) { float s = Mathf.Abs(Vector3.Dot(n, p[i] - p[a])); if (s > most) { most = s; d = i; } }
            if (most < size * 1e-3f) return null;
            if (Vector3.Dot(n, p[d] - p[a]) > 0f) { int t = b; b = c; c = t; }
            var faces = new List<(int, int, int)> { (a, b, c), (a, d, b), (b, d, c), (c, d, a) };
            float skin = size * 1e-5f;
            for (int i = 0; i < p.Count; i++)
            {
                if (i == a || i == b || i == c || i == d) continue;
                var rim = new HashSet<(int, int)>();
                var keep = new List<(int, int, int)>();
                foreach (var f in faces)
                {
                    var m = Vector3.Cross(p[f.Item2] - p[f.Item1], p[f.Item3] - p[f.Item1]).normalized;
                    if (Vector3.Dot(m, p[i] - p[f.Item1]) <= skin) { keep.Add(f); continue; }
                    foreach (var e in new[] { (f.Item1, f.Item2), (f.Item2, f.Item3), (f.Item3, f.Item1) })
                        if (!rim.Remove((e.Item2, e.Item1))) rim.Add(e);
                }
                if (keep.Count == faces.Count) continue;
                foreach (var e in rim) keep.Add((e.Item1, e.Item2, i));
                faces = keep;
            }
            var hull = new Hull();
            var index = new Dictionary<int, int>();
            int Use(int i) { if (!index.TryGetValue(i, out int k)) { index[i] = k = hull.points.Count; hull.points.Add(p[i]); } return k; }
            foreach (var f in faces)
            {
                hull.triangles.Add(Use(f.Item1)); hull.triangles.Add(Use(f.Item2)); hull.triangles.Add(Use(f.Item3));
                hull.volume += Vector3.Dot(p[f.Item1] - p[a], Vector3.Cross(p[f.Item2] - p[a], p[f.Item3] - p[a])) / 6.0;
            }
            return hull.volume > 0 ? hull : null;
        }
    }
}
