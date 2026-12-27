using System.Collections.Generic;
using UnityEngine;

// The ground EXACTLY as the terrain mesh draws it.
//
// HillTerrain.HeightAt is the smooth analytic height. The ground mesh only has a vertex every 4 m (1 m beside water,
// 0.5 m in the meadow), so between its vertices it is made of flat triangles that sit up to a third of a metre above or
// below that smooth curve. Anything placed with HeightAt therefore floats or sinks into the real ground.
// Everything that stands on the ground (trees, logs, rocks, stumps, shrubs, grass) asks this class instead: it rebuilds the
// same quads, the same stitching between neighbouring chunks and the same triangles as LamarioRiver.BuildGround and
// BuildMeadow, so the height it returns is the height of the visible (and collidable) surface.
public static class GroundSurface
{
    public const float Span = 100f;           // one terrain chunk
    const float MeadowCell = 0.5f;
    const int MeadowCells = 160;

    static float[,] sizes;
    static readonly Dictionary<long, float> cache = new Dictionary<long, float>();

    // Forget everything (call after the terrain or the water layout has been rebuilt).
    public static void Reset()
    {
        sizes = null;
        cache.Clear();
    }

    // Quad size of every 100 m chunk: 4 m on rolling ground, finer on steep faces and near water.
    public static float[,] CellSizes()
    {
        if (sizes == null) sizes = Compute();
        return sizes;
    }

    static bool Shore(float x0, float z0)
    {
        bool above = false, below = false;
        for (int j = 0; j <= 20; j++)
            for (int i = 0; i <= 20; i++) { if (HillTerrain.CoastAt(x0 + i * 5f, z0 + j * 5f) > HillTerrain.SeaLevel) above = true; else below = true; }
        return above && below;
    }

    static float[,] Compute()
    {
        int chunks = Mathf.RoundToInt(2f * HillTerrain.TerrainHalf / Span);
        var size = new float[chunks, chunks];
        for (int zz = 0; zz < chunks; zz++)
            for (int xx = 0; xx < chunks; xx++)
            {
                float x0 = -HillTerrain.TerrainHalf + xx * Span, z0 = -HillTerrain.TerrainHalf + zz * Span;
                float high = float.MinValue, steep = 0f; bool rock = false;
                for (int j = 0; j <= 50; j++)
                    for (int i = 0; i <= 50; i++)
                    {
                        float x = x0 + i * 2f, z = z0 + j * 2f, h = HillTerrain.HeightAt(x, z);
                        high = Mathf.Max(high, h);
                        rock |= HillTerrain.RockAt(x, z) < 1f;
                        steep = Mathf.Max(steep, Mathf.Abs(HillTerrain.HeightAt(x + 2f, z) - h), Mathf.Abs(HillTerrain.HeightAt(x, z + 2f) - h));
                    }
                // The open sea bed is coarse, land has a corner every 2 m, cliffs, shores and steep ground every metre.
                size[xx, zz] = rock || steep > 1.9f ? 1f : high < HillTerrain.SeaLevel - 3f ? 4f : 2f;
                if (high > HillTerrain.SeaLevel - 1f && Shore(x0, z0)) size[xx, zz] = 1f;
            }

        void Mark(float px, float pz, float margin, float detail)
        {
            int xa = Mathf.Clamp(Mathf.FloorToInt((px - margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            int xb = Mathf.Clamp(Mathf.FloorToInt((px + margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            int za = Mathf.Clamp(Mathf.FloorToInt((pz - margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            int zb = Mathf.Clamp(Mathf.FloorToInt((pz + margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            for (int zz = za; zz <= zb; zz++)
                for (int xx = xa; xx <= xb; xx++) size[xx, zz] = Mathf.Min(size[xx, zz], detail);
        }

        foreach (var river in Waterways.Rivers)
            for (int k = 0; k < river.path.Length; k++) Mark(river.path[k].x, river.path[k].z, river.half[k] + 8f, 1f);
        foreach (var lake in Waterways.Lakes)
            foreach (var point in lake.Shore()) Mark(point.x, point.y, 10f, 1f);
        return size;
    }

    // Height of a chunk edge vertex that borders a coarser chunk: the straight line between the coarse neighbour's vertices.
    static float Stitched(float x, float z, bool alongZ, float step)
    {
        float v = alongZ ? z : x;
        float a = Mathf.Floor(v / step) * step;
        float ha = alongZ ? HillTerrain.HeightAt(x, a) : HillTerrain.HeightAt(a, z);
        float hb = alongZ ? HillTerrain.HeightAt(x, a + step) : HillTerrain.HeightAt(a + step, z);
        return Mathf.Lerp(ha, hb, (v - a) / step);
    }

    static long Key(int cx, int cz, int i, int j)
    {
        return (((long)(cx + 2) * 64 + (cz + 2)) << 24) | ((long)i << 12) | (long)j;
    }

    static float Remember(long key, float value)
    {
        if (cache.Count > 1500000) cache.Clear();
        cache[key] = value;
        return value;
    }

    static float MeadowVertex(int i, int j, float x, float z)
    {
        long key = Key(-1, -1, i, j);
        return cache.TryGetValue(key, out float h) ? h : Remember(key, HillTerrain.HeightAt(x, z));
    }

    static float ChunkVertex(int cx, int cz, int i, int j, float cell, int n, float x0, float z0, float[,] size)
    {
        long key = Key(cx, cz, i, j);
        if (cache.TryGetValue(key, out float cached)) return cached;
        int chunks = size.GetLength(0);
        float left = cx > 0 && size[cx - 1, cz] > cell ? size[cx - 1, cz] : 0f;
        float right = cx < chunks - 1 && size[cx + 1, cz] > cell ? size[cx + 1, cz] : 0f;
        float back = cz > 0 && size[cx, cz - 1] > cell ? size[cx, cz - 1] : 0f;
        float front = cz < chunks - 1 && size[cx, cz + 1] > cell ? size[cx, cz + 1] : 0f;
        float x = x0 + i * cell, z = z0 + j * cell;
        float y = (i == 0 && left > 0f) ? Stitched(x, z, true, left)
            : (i == n && right > 0f) ? Stitched(x, z, true, right)
            : (j == 0 && back > 0f) ? Stitched(x, z, false, back)
            : (j == n && front > 0f) ? Stitched(x, z, false, front)
            : HillTerrain.HeightAt(x, z);
        return Remember(key, y);
    }

    public static float Height(float x, float z)
    {
        return Sample(x, z, out _);
    }

    // Height of the drawn ground at x, z, and the y component of its (flat triangle) normal: 1 = level, 0 = vertical.
    public static float Sample(float x, float z, out float normalY)
    {
        float half = HillTerrain.TerrainHalf;
        float m = HillTerrain.MeadowHalf;
        float ha, hb, hc, hd, cell, u, v;

        if (x >= -m && x <= m && z >= -m && z <= m)
        {
            cell = MeadowCell;
            float gx = (x + m) / cell, gz = (z + m) / cell;
            int i = Mathf.Clamp(Mathf.FloorToInt(gx), 0, MeadowCells - 1);
            int j = Mathf.Clamp(Mathf.FloorToInt(gz), 0, MeadowCells - 1);
            u = gx - i;
            v = gz - j;
            float x0 = -m + i * cell, z0 = -m + j * cell;
            ha = MeadowVertex(i, j, x0, z0);
            hb = MeadowVertex(i, j + 1, x0, z0 + cell);
            hc = MeadowVertex(i + 1, j + 1, x0 + cell, z0 + cell);
            hd = MeadowVertex(i + 1, j, x0 + cell, z0);
        }
        else if (x < -half || x > half || z < -half || z > half)
        {
            normalY = HillTerrain.NormalAt(x, z).y;
            return HillTerrain.HeightAt(x, z);
        }
        else
        {
            var size = CellSizes();
            int chunks = size.GetLength(0);
            int cx = Mathf.Clamp(Mathf.FloorToInt((x + half) / Span), 0, chunks - 1);
            int cz = Mathf.Clamp(Mathf.FloorToInt((z + half) / Span), 0, chunks - 1);
            cell = size[cx, cz];
            int n = Mathf.RoundToInt(Span / cell);
            float x0 = -half + cx * Span, z0 = -half + cz * Span;
            float gx = (x - x0) / cell, gz = (z - z0) / cell;
            int i = Mathf.Clamp(Mathf.FloorToInt(gx), 0, n - 1);
            int j = Mathf.Clamp(Mathf.FloorToInt(gz), 0, n - 1);
            u = gx - i;
            v = gz - j;
            ha = ChunkVertex(cx, cz, i, j, cell, n, x0, z0, size);
            hb = ChunkVertex(cx, cz, i, j + 1, cell, n, x0, z0, size);
            hc = ChunkVertex(cx, cz, i + 1, j + 1, cell, n, x0, z0, size);
            hd = ChunkVertex(cx, cz, i + 1, j, cell, n, x0, z0, size);
        }

        // The mesh splits every quad into (a, b, c) and (a, c, d), with a = (i, j), b = (i, j + 1), c = (i + 1, j + 1), d = (i + 1, j).
        float height, slopeX, slopeZ;
        if (v >= u)
        {
            height = ha + (hb - ha) * v + (hc - hb) * u;
            slopeX = (hc - hb) / cell;
            slopeZ = (hb - ha) / cell;
        }
        else
        {
            height = ha + (hd - ha) * u + (hc - hd) * v;
            slopeX = (hd - ha) / cell;
            slopeZ = (hc - hd) / cell;
        }
        normalY = 1f / Mathf.Sqrt(1f + slopeX * slopeX + slopeZ * slopeZ);
        return height;
    }
}
