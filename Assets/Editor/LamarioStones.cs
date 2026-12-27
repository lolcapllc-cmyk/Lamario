using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes the stones of the rivers and slopes: real three-dimensional bodies, worn round by water or broken by frost. Every
/// shape is made at four levels of detail from the same formula, one metre long and centred on its middle, thin side up.
/// </summary>
public static class LamarioStones
{
    public const string Folder = "Assets/Ground/Stones";
    public const int Round = 9, Broken = 5;
    static readonly int[] Splits = { 4, 3, 2, 1 };      // 5120, 1280, 320, 80 triangles

    public static Mesh[] Build(bool again)
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Ground", "Stones");
        var all = new List<Mesh>();
        for (int kind = 0; kind < Round + Broken; kind++)
            for (int level = 0; level < Splits.Length; level++)
            {
                string path = Folder + "/Stone_" + kind.ToString("00") + "_" + level + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh == null || again)
                {
                    bool made = mesh == null;
                    if (made) mesh = new Mesh();
                    Shape(mesh, kind, Splits[level]);
                    mesh.name = "Stone_" + kind.ToString("00") + "_" + level;
                    if (made) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
                }
                all.Add(mesh);
            }
        return all.ToArray();
    }

    static float Hash(int n) { unchecked { uint h = (uint)n * 747796405u + 2891336453u; h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u; return ((h >> 22) ^ h) / 4294967295f; } }

    static float Noise(Vector3 p, int seed)
    {
        int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
        float u = p.x - x, v = p.y - y, w = p.z - z;
        u = u * u * u * (u * (u * 6 - 15) + 10); v = v * v * v * (v * (v * 6 - 15) + 10); w = w * w * w * (w * (w * 6 - 15) + 10);
        float At(int i, int j, int k) { return Hash(seed * 7919 + (x + i) * 73856093 ^ (y + j) * 19349663 ^ (z + k) * 83492791); }
        return Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(At(0, 0, 0), At(1, 0, 0), u), Mathf.Lerp(At(0, 1, 0), At(1, 1, 0), u), v),
                          Mathf.Lerp(Mathf.Lerp(At(0, 0, 1), At(1, 0, 1), u), Mathf.Lerp(At(0, 1, 1), At(1, 1, 1), u), v), w) * 2f - 1f;
    }

    static Vector3 Point(Vector3 d, int kind)
    {
        bool broken = kind >= Round;
        float R(int k) { return Hash(kind * 101 + k + 17); }
        // Half axes: river stones are flattened, about 3 : 2.3 : 1.6 (Wentworth); broken ones are blockier.
        var axes = broken ? new Vector3(0.5f, 0.27f + 0.13f * R(1), 0.35f + 0.10f * R(2)) : new Vector3(0.5f, 0.17f + 0.15f * R(1), 0.33f + 0.12f * R(2));
        // Radius of a slightly squared-off ellipsoid in this direction.
        float e = broken ? 2.6f : 2.1f + 0.5f * R(3);
        float r = Mathf.Pow(Mathf.Pow(Mathf.Abs(d.x) / axes.x, e) + Mathf.Pow(Mathf.Abs(d.y) / axes.y, e) + Mathf.Pow(Mathf.Abs(d.z) / axes.z, e), -1f / e);
        // Old breaks: planes that cut the body, their edges rounded by wear.
        int cuts = broken ? 11 : 4;
        float wear = broken ? 0.018f : 0.10f;
        for (int k = 0; k < cuts; k++)
        {
            var n = new Vector3(R(k * 5 + 10) - 0.5f, (R(k * 5 + 11) - 0.5f) * 1.2f, R(k * 5 + 12) - 0.5f).normalized;
            float reach = Mathf.Sqrt(n.x * n.x * axes.x * axes.x + n.y * n.y * axes.y * axes.y + n.z * n.z * axes.z * axes.z);
            float c = Vector3.Dot(n, d);
            if (c <= 0.05f) continue;
            float cut = reach * (broken ? 0.66f + 0.24f * R(k * 5 + 13) : 0.80f + 0.16f * R(k * 5 + 13)) / c;
            float h = Mathf.Clamp01(0.5f + 0.5f * (cut - r) / wear);            // smooth minimum
            r = Mathf.Lerp(cut, r, h) - wear * h * (1f - h);
        }
        r *= 1f + (broken ? 0.05f : 0.07f) * Noise(d * 1.6f, kind) + (broken ? 0.035f : 0.018f) * Noise(d * 4.3f, kind + 50) + (broken ? 0.018f : 0.005f) * Noise(d * 11f, kind + 90);
        return d * r;
    }

    static void Shape(Mesh mesh, int kind, int splits)
    {
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        var points = new List<Vector3> { new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0), new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t), new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1) };
        for (int i = 0; i < points.Count; i++) points[i] = points[i].normalized;
        var tris = new List<int> { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
        for (int s = 0; s < splits; s++)
        {
            var half = new Dictionary<long, int>();
            int Middle(int a, int b)
            {
                long key = ((long)Mathf.Min(a, b) << 32) | (uint)Mathf.Max(a, b);
                if (half.TryGetValue(key, out int m)) return m;
                points.Add(((points[a] + points[b]) * 0.5f).normalized);
                return half[key] = points.Count - 1;
            }
            var next = new List<int>(tris.Count * 4);
            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = tris[i], b = tris[i + 1], c = tris[i + 2], ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
                next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            tris = next;
        }
        var vertices = new Vector3[points.Count];
        var normals = new Vector3[points.Count];
        for (int i = 0; i < vertices.Length; i++)
        {
            var d = points[i];
            var side = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var other = Vector3.Cross(d, side);
            const float step = 0.02f;
            vertices[i] = Point(d, kind);
            normals[i] = Vector3.Cross(Point((d + side * step).normalized, kind) - Point((d - side * step).normalized, kind),
                                       Point((d + other * step).normalized, kind) - Point((d - other * step).normalized, kind)).normalized;
            if (Vector3.Dot(normals[i], d) < 0f) normals[i] = -normals[i];
        }
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(false);
    }
}
