using UnityEngine;

// Height of the rolling hills around the meadow, with the lakes and rivers (Waterways) cut into it.
// The terrain builder, FarForest, HillScatter and GrassField all call this, so everything stands exactly on the ground.
public static class HillTerrain
{
    public const float MeadowHalf = 40f;   // half-width of the meadow ground that carries the grass
    public const float FlatEnd = 56f;      // ground is completely flat out to here (apart from the water)
    public const float HillsFull = 150f;   // hills reach full strength from here
    public const float TerrainHalf = 1000f; // the ground mesh covers 2 km x 2 km
    public const float ForestHalf = 940f;  // trees are planted out to here (well past the fog)
    public const float ClearHalf = 42f;    // the hand-placed forest around the meadow owns this square
    public const float SeaLevel = -42f;    // the ocean that ends the map; every river runs down to it
    public const float CoastValid = 540f;  // the sea is never closer to the middle than this (square distance)

    static uint Hash(int x, int z, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393) + (uint)(z * 668265263) + (uint)(seed * 982451653);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return h & 0xFFFFFFu;
        }
    }

    // Smooth value noise in 0..1.
    static float Noise(float x, float z, int seed)
    {
        int xi = Mathf.FloorToInt(x);
        int zi = Mathf.FloorToInt(z);
        float fx = x - xi;
        float fz = z - zi;
        float u = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        float v = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);
        float a = Hash(xi, zi, seed) / 16777215f;
        float b = Hash(xi + 1, zi, seed) / 16777215f;
        float c = Hash(xi, zi + 1, seed) / 16777215f;
        float d = Hash(xi + 1, zi + 1, seed) / 16777215f;
        float ab = a + (b - a) * u;
        float cd = c + (d - c) * u;
        return ab + (cd - ab) * v;
    }

    // The land before any water is cut into it.
    public static float BaseHeightAt(float x, float z)
    {
        float d = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
        float m = Mathf.Clamp01((d - FlatEnd) / (HillsFull - FlatEnd));
        m = m * m * (3f - 2f * m);
        if (m <= 0f) return 0f;

        // Big rolling mountains: the swell is sharpened so peaks are tall and valleys broad and low.
        float swell = Noise(x / 330f + 3.1f, z / 330f + 7.7f, 11) * 2f - 1f;
        float h = 46f * (Mathf.Sign(swell) * Mathf.Pow(Mathf.Abs(swell), 0.8f));
        // Ridges and ravines across the big shapes.
        float ridge = 1f - Mathf.Abs(Noise(x / 140f + 1.3f, z / 140f + 9.1f, 23) * 2f - 1f);
        h += 17f * (ridge * ridge - 0.45f);
        h += 7f * (Noise(x / 60f + 4.4f, z / 60f + 6.6f, 29) - 0.5f) * 2f;     // knolls and folds
        h += 1.6f * (Noise(x / 24f + 5.5f, z / 24f + 2.2f, 37) - 0.5f) * 2f;   // small bumps
        h *= m;

        // The coast: near the edges of the map the land first loses any hollows that would hold stray ponds, then falls
        // away below sea level, so the ocean is one body of water that surrounds the map.
        if (d > 560f)
        {
            float lift = Mathf.Clamp01((d - 560f) / 80f);
            lift = lift * lift * (3f - 2f * lift);
            h = Mathf.Max(h, Mathf.Lerp(-200f, SeaLevel + 4f, lift));
            float fall = Mathf.Clamp01((d - 640f) / 280f);
            fall = fall * fall * (3f - 2f * fall);
            h = Mathf.Lerp(h, -70f, fall);
        }
        return h;
    }

    // The lowest ground under a model that is radius metres wide: the middle and eight points around it. Standing a model
    // here (sunk a little) means no edge of it hangs in the air on a slope or a bump.
    public static float LowestUnder(float x, float z, float radius)
    {
        float low = SurfaceAt(x, z);
        for (int k = 0; k < 8; k++)
        {
            float angle = k * 0.7853982f;
            low = Mathf.Min(low, SurfaceAt(x + Mathf.Cos(angle) * radius, z + Mathf.Sin(angle) * radius));
        }
        // And half way out, so a hollow under the middle of a wide model is found too.
        for (int k = 0; k < 4; k++)
        {
            float angle = k * 1.5707963f + 0.3926991f;
            low = Mathf.Min(low, SurfaceAt(x + Mathf.Cos(angle) * radius * 0.5f, z + Mathf.Sin(angle) * radius * 0.5f));
        }
        return low;
    }

    // The ground as the terrain MESH really draws it (flat triangles between its vertices), not the smooth curve that
    // HeightAt gives. Everything that stands on the ground uses this, so nothing floats above it or sinks into it.
    public static float SurfaceAt(float x, float z)
    {
        return GroundSurface.Height(x, z);
    }

    // Fits a plane through the ground under a footprint (a centre, the direction of its long side, and half its length and
    // width). Returns the average height, the upward normal of the plane and the lowest ground found, all measured on the
    // real mesh. A log or a rock is laid on that plane and sunk a little, so it neither hangs in the air nor pokes through.
    public static float Fit(float x, float z, Vector2 along, float halfLong, float halfShort, out Vector3 normal, out float lowest)
    {
        if (along.sqrMagnitude < 1e-6f) along = Vector2.right;
        along.Normalize();
        var across = new Vector2(-along.y, along.x);
        halfLong = Mathf.Max(halfLong, 0.05f);
        halfShort = Mathf.Max(halfShort, 0.05f);
        float centre = SurfaceAt(x, z);
        float a0 = SurfaceAt(x - along.x * halfLong, z - along.y * halfLong);
        float a1 = SurfaceAt(x + along.x * halfLong, z + along.y * halfLong);
        float b0 = SurfaceAt(x - across.x * halfShort, z - across.y * halfShort);
        float b1 = SurfaceAt(x + across.x * halfShort, z + across.y * halfShort);
        float dAlong = (a1 - a0) / (2f * halfLong);
        float dAcross = (b1 - b0) / (2f * halfShort);
        var gradient = along * dAlong + across * dAcross;
        normal = new Vector3(-gradient.x, 1f, -gradient.y).normalized;
        lowest = Mathf.Min(centre, Mathf.Min(Mathf.Min(a0, a1), Mathf.Min(b0, b1)));
        return (centre + a0 + a1 + b0 + b1) / 5f;
    }

    // ---- the land as it is: worn by rain and creeks for a few hundred thousand years (Tools/landscape), one sample a metre.
    // BaseHeightAt is only the first sketch of it, from which Waterways laid out the rivers and lakes.

    const int Side = 2001;
    static float[] land, coast;
    static byte[] rock;

    static byte[] Bytes(string name)
    {
        var file = Resources.Load<TextAsset>(name);
        if (file != null) { var bytes = file.bytes; Resources.UnloadAsset(file); return bytes; }
#if UNITY_EDITOR
        // While Unity is still importing a new version of the project it does not know this file yet, but it is there.
        string path = OnDisk(name);
        if (System.IO.File.Exists(path)) return System.IO.File.ReadAllBytes(path);
#endif
        throw new System.IO.FileNotFoundException("Assets/Ground/Resources/" + name + ".bytes is missing");
    }

#if UNITY_EDITOR
    static string OnDisk(string name) { return Application.dataPath + "/Ground/Resources/" + name + ".bytes"; }
#endif

    static float[] Metres(string name)
    {
        var bytes = Bytes(name);
        var h = new float[Side * Side];
        for (int i = 0; i < h.Length; i++) h[i] = (bytes[i * 2] | bytes[i * 2 + 1] << 8) * (220f / 65535f) - 90f;
        return h;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Load()
    {
        if (land != null) return;
        coast = Metres("LamarioCoast");
        rock = Bytes("LamarioRock");
        land = Metres("LamarioHeight");
    }

    /// <summary>Reads the height files again (after Tools/landscape has written new ones).</summary>
    public static void Reload() { land = null; Load(); }

    static float Curve(float a, float b, float c, float d, float t)
    {
        return b + 0.5f * t * (c - a + t * (2f * a - 5f * b + 4f * c - d + t * (3f * (b - c) + d - a)));
    }

    public static float HeightAt(float x, float z)
    {
        if (land == null) Load();
        float u = Mathf.Clamp(x + TerrainHalf, 0f, Side - 1f), v = Mathf.Clamp(z + TerrainHalf, 0f, Side - 1f);
        int i = Mathf.Min((int)u, Side - 2), j = Mathf.Min((int)v, Side - 2);
        u -= i; v -= j;
        if (u == 0f && v == 0f) return land[j * Side + i];
        int i0 = Mathf.Max(i - 1, 0), i3 = Mathf.Min(i + 2, Side - 1);
        float Row(int r) { r = Mathf.Clamp(r, 0, Side - 1) * Side; return Curve(land[r + i0], land[r + i], land[r + i + 1], land[r + i3], u); }
        return Curve(Row(j - 1), Row(j), Row(j + 1), Row(j + 2), v);
    }

    /// <summary>The land as the sea sees it: rivers do not count as part of the ocean, however low they lie.</summary>
    public static float CoastAt(float x, float z)
    {
        if (land == null) Load();
        float u = Mathf.Clamp(x + TerrainHalf, 0f, Side - 1f), v = Mathf.Clamp(z + TerrainHalf, 0f, Side - 1f);
        int i = Mathf.Min((int)u, Side - 2), j = Mathf.Min((int)v, Side - 2), k = j * Side + i;
        return Mathf.Lerp(Mathf.Lerp(coast[k], coast[k + 1], u - i), Mathf.Lerp(coast[k + Side], coast[k + Side + 1], u - i), v - j);
    }

    /// <summary>Metres to the nearest cliff (0 = on it), up to 15. The cliffs are meshes of their own; nothing grows from the land map there.</summary>
    public static float RockAt(float x, float z)
    {
        if (land == null) Load();
        int i = Mathf.Clamp(Mathf.RoundToInt(x + TerrainHalf), 0, Side - 1), j = Mathf.Clamp(Mathf.RoundToInt(z + TerrainHalf), 0, Side - 1);
        return rock[j * Side + i] * 0.0625f;
    }

    public static Vector3 NormalAt(float x, float z)
    {
        const float e = 1f;
        float dx = HeightAt(x - e, z) - HeightAt(x + e, z);
        float dz = HeightAt(x, z - e) - HeightAt(x, z + e);
        return new Vector3(dx, 2f * e, dz).normalized;
    }
}
