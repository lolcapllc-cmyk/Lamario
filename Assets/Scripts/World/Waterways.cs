using System.Collections.Generic;
using UnityEngine;

// The whole water system: five lakes, four spring pools, nine rivers and the ocean around the map, all connected.
// Every river starts at a spring pool or a lake and ends in a lake, in the ocean, or joins another river.
// The three big lakes sit in natural basins of HillTerrain (their outlines are traced at load time by flooding the land
// up to the water level), so there are no cliff walls around them. River routes follow the low ground, so water always runs downhill.
// The terrain, grass, forest and woodland scatter all ask this class where water is.
// Edit the Lakes and Make() tables to change the layout, then run Tools > Forest > Add River And Fix Overlaps.
public static class Waterways
{
    public class Lake
    {
        public const float GridCell = 4f;
        public string name;
        public Vector2 centre;
        public float radius, wobble, level;   // radius = the largest distance from the centre to the shore
        public float[] distance;              // traced lakes: signed distance to the shore on a grid (negative in the water)
        public int width, depth;
        public Vector2 origin;
        public Vector2[] shore;
        public bool sea;                      // the ocean: its edge comes from the land height, see OceanEdge

        // Radius of a round pool in the direction of angle a (radians).
        public float Radius(float a)
        {
            return radius * (1f + 0.18f * Mathf.Sin(3f * a + wobble) + 0.10f * Mathf.Sin(5f * a + 2f * wobble));
        }

        // Distance to the shore: negative in the water.
        public float Edge(float x, float z)
        {
            if (sea) return OceanEdge(x, z);
            if (distance == null)
            {
                float dx = x - centre.x, dz = z - centre.y;
                return Mathf.Sqrt(dx * dx + dz * dz) - Radius(Mathf.Atan2(dz, dx));
            }
            float gx = (x - origin.x) / GridCell, gz = (z - origin.y) / GridCell;
            float cx = Mathf.Clamp(gx, 0f, width - 1.001f), cz = Mathf.Clamp(gz, 0f, depth - 1.001f);
            int i = (int)cx, j = (int)cz;
            float fx = cx - i, fz = cz - j;
            float near = Mathf.Lerp(distance[j * width + i], distance[j * width + i + 1], fx);
            float far = Mathf.Lerp(distance[(j + 1) * width + i], distance[(j + 1) * width + i + 1], fx);
            float outside = (Mathf.Abs(gx - cx) + Mathf.Abs(gz - cz)) * GridCell;
            return Mathf.Lerp(near, far, fz) + outside;
        }

        // Points along the shoreline, for placing rocks and for refining the ground there.
        public Vector2[] Shore()
        {
            if (shore != null) return shore;
            int n = Mathf.Max(24, Mathf.RoundToInt(radius * 2.2f));
            var points = new Vector2[n];
            for (int k = 0; k < n; k++)
            {
                float a = k / (float)n * 6.2831853f, r = Radius(a);
                points[k] = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            return points;
        }
    }

    public class River
    {
        public string name;
        public Vector3[] path;   // x, water level, z
        public float[] half;     // half width at each point
        public float[] speed;    // flow speed (m/s) at each point
        public float[] rapids;   // 0..1 whitewater at each point
        public float slope = 0.4f;     // how steeply the valley walls rise beside the water (metres per metre)
        public float reach = Reach;    // how far from the water the ground is reshaped
    }

    const float Reach = 45f;     // banks never extend further than this from the water
    const float LakeReach = 96f; // broad, low-gradient shelves around deep lakes
    const float Cell = 32f;
    const float OutletCutCost = 0.35f;   // how strongly the sea routes avoid ground the river would have to cut through
    const float None = float.NaN;

    // Water levels of the big lakes. Their outlines are traced from the terrain at load time (see Traced), so the shore
    // always lands on rising ground and no lake ends up as a wall of water.
    const float EastLevel = -11.6f, NorthLevel = -35.2f, SouthLevel = -36.2f, MeadowLevel = -0.4f;

    // Spring pools sit just below the lowest ground around them, so they never need a dam on the downhill side.
    static readonly float MainSpringLevel = SpringLevel(-190f, 112f, 3.6f), BrookSpringLevel = SpringLevel(-99f, 168f, 3.0f),
        WesternSpringLevel = SpringLevel(-451f, -316f, 3.4f), NorthSpringLevel = SpringLevel(117f, 258f, 3.2f);

    static float SpringLevel(float x, float z, float radius)
    {
        float low = float.MaxValue;
        for (int k = 0; k < 32; k++)
        {
            float a = k / 32f * 6.2831853f;
            low = Mathf.Min(low, HillTerrain.BaseHeightAt(x + Mathf.Cos(a) * radius * 1.3f, z + Mathf.Sin(a) * radius * 1.3f));
        }
        return low - 0.05f;
    }

    // Distance-like value for the ocean: negative where the land is below sea level. It grows by 3 for every metre of
    // height above the sea, so shores on gentle ground are wide and a beach never ends as a cliff.
    static float OceanEdge(float x, float z)
    {
        if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < HillTerrain.CoastValid) return 1000f;
        return (HillTerrain.CoastAt(x, z) - HillTerrain.SeaLevel - LamarioWeatherDirector.CurrentTideOffset) * 3f;
    }

    static Lake L(string name, float x, float z, float radius, float wobble, float level)
    {
        return new Lake { name = name, centre = new Vector2(x, z), radius = radius, wobble = wobble, level = level };
    }

    // Floods the land from the lake centre up to the water level, then stores the signed distance to that shoreline on
    // a grid. This follows any basin shape, islands included.
    static Lake Traced(string name, float x, float z, float level)
    {
        const float cell = Lake.GridCell, limit = 300f, margin = 48f;
        var wet = new HashSet<long>();
        var nodes = new List<Vector2Int>();
        var shore = new List<Vector2>();
        var open = new Queue<Vector2Int>();
        var start = new Vector2Int(Mathf.RoundToInt(x / cell), Mathf.RoundToInt(z / cell));
        open.Enqueue(start);
        wet.Add(Key(start.x, start.y));
        var steps = new[] { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
        while (open.Count > 0)
        {
            var c = open.Dequeue();
            nodes.Add(c);
            float here = HillTerrain.BaseHeightAt(c.x * cell, c.y * cell);
            foreach (var step in steps)
            {
                var n = new Vector2Int(c.x + step.x, c.y + step.y);
                float nx = n.x * cell, nz = n.y * cell;
                float there = HillTerrain.BaseHeightAt(nx, nz);
                if (there >= level || Mathf.Abs(nx - x) > limit || Mathf.Abs(nz - z) > limit)
                {
                    float t = Mathf.Clamp01((level - here) / Mathf.Max(there - here, 0.001f));
                    shore.Add(new Vector2((c.x + step.x * t) * cell, (c.y + step.y * t) * cell));
                }
                else if (wet.Add(Key(n.x, n.y))) open.Enqueue(n);
            }
        }

        int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
        float radius = 0f;
        foreach (var n in nodes)
        {
            minX = Mathf.Min(minX, n.x); maxX = Mathf.Max(maxX, n.x);
            minZ = Mathf.Min(minZ, n.y); maxZ = Mathf.Max(maxZ, n.y);
            radius = Mathf.Max(radius, Vector2.Distance(new Vector2(n.x * cell, n.y * cell), new Vector2(x, z)) + cell);
        }
        int pad = Mathf.CeilToInt(margin / cell);
        minX -= pad; minZ -= pad; maxX += pad; maxZ += pad;
        int w = maxX - minX + 1, h = maxZ - minZ + 1;
        var distance = new float[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float px = (minX + i) * cell, pz = (minZ + j) * cell;
                float best = float.MaxValue;
                foreach (var s in shore)
                {
                    float dx = s.x - px, dz = s.y - pz;
                    float d = dx * dx + dz * dz;
                    if (d < best) best = d;
                }
                best = Mathf.Sqrt(best);
                distance[j * w + i] = wet.Contains(Key(minX + i, minZ + j)) ? -best : best;
            }
        return new Lake
        {
            name = name, centre = new Vector2(x, z), radius = radius, level = level,
            distance = distance, width = w, depth = h, origin = new Vector2(minX * cell, minZ * cell), shore = shore.ToArray()
        };
    }

    public static readonly Lake[] Lakes =
    {
        L("Meadow Lake", 5f, 108f, 44f, 1f, MeadowLevel),
        L("Meadow Pond", 24f, 24f, 9f, 2f, MeadowLevel),
        Traced("East Lake", 273f, 66f, EastLevel),
        Traced("North Lake", 342f, 388f, NorthLevel),
        Traced("South Lake", -195f, -271f, SouthLevel),
        // Small round spring pools where the rivers begin.
        L("Main Spring", -190f, 112f, 3.6f, 1.0f, MainSpringLevel),
        L("Brook Spring", -99f, 168f, 3.0f, 2.0f, BrookSpringLevel),
        L("Western Spring", -451f, -316f, 3.4f, 0.5f, WesternSpringLevel),
        L("North Spring", 117f, 258f, 3.2f, 2.7f, NorthSpringLevel),
        // The ocean around the map: every river ends in it.
        new Lake { name = "Ocean", centre = Vector2.zero, radius = 1500f, level = HillTerrain.SeaLevel, sea = true, shore = new Vector2[0] }
    };

    // x, z, fixed water level (None = follow the land downhill)
    static Vector3 P(float x, float z, float level = None) { return new Vector3(x, level, z); }

    static River[] rivers;
    static Dictionary<long, List<Vector2Int>> grid;   // river index, segment index
    static Dictionary<long, List<int>> lakeGrid;

    public static River[] Rivers { get { if (rivers == null) Make(); return rivers; } }

    static long Key(int x, int z) { unchecked { return ((long)x << 32) | (uint)z; } }

    // The point of a finished river closest to x, z, so a tributary can join exactly.
    static Vector3 Near(River river, float x, float z)
    {
        float best = float.MaxValue;
        Vector3 found = river.path[0];
        foreach (var p in river.path)
        {
            float d = (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z);
            if (d < best) { best = d; found = p; }
        }
        return new Vector3(found.x, None, found.z);
    }

    // Through the control points c (a smooth curve), then wind it a little from side to side and vary the width.
    // A river starts as a thin trickle (a spring) and widens as it goes.
    static River Build(string name, float startHalf, float endHalf, float startLevel, float endLevel,
                       Lake startLake, Lake endLake, params Vector3[] c)
    {
        int seed = 17;
        foreach (char ch in name) seed = seed * 31 + ch;
        float phase = (seed & 1023) / 1023f * 6.2832f;
        float noiseOffset = ((seed >> 10) & 255) * 1.7f;

        var points = new List<Vector2>();
        var fixedLevel = new List<float>();
        for (int i = 0; i < c.Length - 1; i++)
        {
            Vector3 a = c[Mathf.Max(i - 1, 0)], b = c[i], n1 = c[i + 1], d = c[Mathf.Min(i + 2, c.Length - 1)];
            var p0 = new Vector2(a.x, a.z);
            var p1 = new Vector2(b.x, b.z);
            var p2 = new Vector2(n1.x, n1.z);
            var p3 = new Vector2(d.x, d.z);
            int n = Mathf.Max(1, Mathf.FloorToInt(Vector2.Distance(p1, p2) / 3f));
            for (int k = 0; k < n; k++)
            {
                float t = k / (float)n;
                points.Add(0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t * t + (3f * p1 - p0 - 3f * p2 + p3) * t * t * t));
                bool held = !float.IsNaN(b.y) && (k == 0 || !float.IsNaN(n1.y));
                fixedLevel.Add(held ? b.y : None);
            }
        }
        points.Add(new Vector2(c[c.Length - 1].x, c[c.Length - 1].z));
        fixedLevel.Add(endLevel);
        if (!float.IsNaN(startLevel)) fixedLevel[0] = startLevel;
        int count = points.Count;

        // Winding: shift every point sideways by a few waves plus slow noise. The ends stay where they are.
        var along = new float[count];
        for (int i = 1; i < count; i++) along[i] = along[i - 1] + Vector2.Distance(points[i], points[i - 1]);
        float total = Mathf.Max(along[count - 1], 1f);
        float avgHalf = 0.5f * (startHalf + endHalf);
        float amplitude = 1f + 0.8f * avgHalf;
        float wave = 45f + 16f * avgHalf;   // long gentle bends, so wide rivers never fold over themselves
        var moved = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 dir = points[Mathf.Min(i + 1, count - 1)] - points[Mathf.Max(i - 1, 0)];
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector2.right;
            var side = new Vector2(-dir.y, dir.x);
            float env = Mathf.Clamp01(Mathf.Min(along[i], total - along[i]) / (wave * 0.8f));
            env = env * env * (3f - 2f * env);
            // Calmer near the meadow, where the camera is.
            float far = Mathf.Max(Mathf.Abs(points[i].x), Mathf.Abs(points[i].y));
            float calm = Mathf.Lerp(0.3f, 1f, Mathf.SmoothStep(0f, 1f, (far - 30f) / 130f));
            float swing = Mathf.Sin(along[i] / wave * 6.2832f + phase) + 0.2f * Mathf.Sin(along[i] / (wave * 0.55f) * 6.2832f + phase * 1.7f);
            float drift = Mathf.PerlinNoise(along[i] / 110f + noiseOffset, 0.37f) * 2f - 1f;
            moved[i] = points[i] + side * ((swing * amplitude + drift * amplitude * 0.5f) * env * calm);
        }
        for (int i = 0; i < count; i++) points[i] = moved[i];

        // Keep river level matched to any source/destination lake past its shore rim so lakes never overhang a drop.
        for (int i = 0; i < count; i++)
        {
            if (startLake != null && !float.IsNaN(startLevel) && startLake.Edge(points[i].x, points[i].y) < startHalf + 3f)
                fixedLevel[i] = startLevel;
            if (endLake != null && !float.IsNaN(endLevel) && endLake.Edge(points[i].x, points[i].y) < endHalf + 3f)
                fixedLevel[i] = endLevel;
        }

        // Water only runs downhill and never sits above the land beside it: between the fixed levels, follow the lowest
        // ground across the channel, then carve deeper upstream wherever that would leave a fall that is too steep.
        var level = fixedLevel.ToArray();
        for (int i = 0; i < count;)
        {
            if (!float.IsNaN(level[i])) { i++; continue; }
            int j = i;
            while (j < count && float.IsNaN(level[j])) j++;
            if (j >= count)
            {
                level[count - 1] = HillTerrain.BaseHeightAt(points[count - 1].x, points[count - 1].y) - 0.8f;
                j = count - 1;
            }
            float low = level[j];
            float run = i > 0 ? level[i - 1] : float.MaxValue;
            for (int k = i; k < j; k++)
            {
                Vector2 dir = (points[Mathf.Min(k + 1, count - 1)] - points[Mathf.Max(k - 1, 0)]).normalized;
                var side = new Vector2(-dir.y, dir.x) * (Mathf.Lerp(startHalf, endHalf, k / (count - 1f)) * 1.2f + 1f);
                Vector2 p = points[k], a = p + side, b = p - side;
                float land = Mathf.Min(HillTerrain.BaseHeightAt(p.x, p.y),
                                       Mathf.Min(HillTerrain.BaseHeightAt(a.x, a.y), HillTerrain.BaseHeightAt(b.x, b.y))) - 0.3f;
                run = Mathf.Min(run, Mathf.Max(low, land));
                level[k] = run;
            }
            for (int k = j - 1; k >= i; k--)
                level[k] = Mathf.Min(level[k], level[k + 1] + 0.3f * Vector2.Distance(points[k], points[k + 1]));
            // Round off the steps. Taking the minimum keeps the water at or below the line found above.
            var next = new float[j - i];
            for (int pass = 0; pass < 4; pass++)
            {
                for (int k = i; k < j; k++)
                {
                    float sum = 0f;
                    for (int w = -4; w <= 4; w++)
                    {
                        int idx = k + w;
                        sum += idx < i ? (i > 0 ? level[i - 1] : level[i]) : idx >= j ? level[j] : level[idx];
                    }
                    next[k - i] = Mathf.Min(level[k], sum / 9f);
                }
                for (int k = i; k < j; k++) level[k] = next[k - i];
            }
            i = j;
        }

        var river = new River { name = name, path = new Vector3[count], half = new float[count] };
        for (int i = 0; i < count; i++)
        {
            float t = i / (count - 1f);
            // Wide and narrow stretches along the way (gentle); minimum 1.0 m half-width so 1 m terrain never bridges across.
            float variety = 0.8f + 0.45f * Mathf.PerlinNoise(along[i] / 70f + noiseOffset + 40f, 3.1f);
            float grown = Mathf.Lerp(startHalf, endHalf, Mathf.Pow(t, 0.75f)) * variety;
            float trickle = Mathf.Lerp(1.0f, 1.4f, Mathf.SmoothStep(0f, 1f, along[i] / 30f));
            river.path[i] = new Vector3(points[i].x, level[i], points[i].y);
            river.half[i] = Mathf.Max(trickle, grown);
        }
        river.speed = new float[count];
        river.rapids = new float[count];
        for (int i = 0; i < count; i++)
        {
            int behind = Mathf.Max(i - 4, 0), ahead = Mathf.Min(i + 5, count - 1);
            float run = Mathf.Max(Vector2.Distance(points[behind], points[ahead]), 1f);
            float slope = Mathf.Clamp((level[behind] - level[ahead]) / run, 0f, 0.5f);
            river.rapids[i] = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.25f, slope));
            river.speed[i] = Mathf.Lerp(0.35f, 1.3f, Mathf.InverseLerp(0.01f, 0.16f, slope));
        }
        // Smooth the speed and foam along the river: they come from the slope of a stair-stepped level.
        for (int pass = 0; pass < 10; pass++)
        {
            var s = (float[])river.speed.Clone();
            var r = (float[])river.rapids.Clone();
            for (int i = 1; i < count - 1; i++)
            {
                river.speed[i] = 0.25f * s[i - 1] + 0.5f * s[i] + 0.25f * s[i + 1];
                river.rapids[i] = 0.25f * r[i - 1] + 0.5f * r[i] + 0.25f * r[i + 1];
            }
        }
        return river;
    }

    // The cheapest way from a lake to the sea over the land: Dijkstra on a 16 m grid where every metre of ground above the
    // lake's level costs extra (the river would have to cut through it) and existing water is avoided. Returns control
    // points for Build, from the middle of the lake out into the open sea.
    static Vector3[] RouteToSea(Lake from, List<River> existing, float cutCost)
    {
        const float cell = 16f;
        int n = Mathf.RoundToInt(2f * HillTerrain.TerrainHalf / cell) + 1;
        float half = HillTerrain.TerrainHalf;
        var height = new float[n * n];
        var avoid = new bool[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                height[j * n + i] = HillTerrain.BaseHeightAt(-half + i * cell, -half + j * cell);
        foreach (var river in existing)
            foreach (var p in river.path)
            {
                int ci = Mathf.RoundToInt((p.x + half) / cell), cj = Mathf.RoundToInt((p.z + half) / cell);
                for (int dj = -2; dj <= 2; dj++)
                    for (int di = -2; di <= 2; di++)
                    {
                        int ii = ci + di, jj = cj + dj;
                        if (ii >= 0 && jj >= 0 && ii < n && jj < n) avoid[jj * n + ii] = true;
                    }
            }

        var dist = new float[n * n];
        var prev = new int[n * n];
        for (int i = 0; i < dist.Length; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
        var open = new SortedSet<(float, int)>();
        int start = Mathf.RoundToInt((from.centre.y + half) / cell) * n + Mathf.RoundToInt((from.centre.x + half) / cell);
        dist[start] = 0f;
        open.Add((0f, start));
        int goal = -1;
        while (open.Count > 0)
        {
            var top = open.Min;
            open.Remove(top);
            int at = top.Item2;
            if (top.Item1 > dist[at]) continue;
            int ax = at % n, az = at / n;
            float x = -half + ax * cell, z = -half + az * cell;
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) >= HillTerrain.CoastValid && height[at] < HillTerrain.SeaLevel - 4f) { goal = at; break; }
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int bx = ax + dx, bz = az + dz;
                    if (bx < 1 || bz < 1 || bx >= n - 1 || bz >= n - 1) continue;
                    int to = bz * n + bx;
                    float step = cell * (dx != 0 && dz != 0 ? 1.4142f : 1f);
                    float cut = Mathf.Max(0f, height[to] - from.level);
                    float cost = step * (1f + cutCost * cut) + 2f * Mathf.Max(0f, height[to] - height[at]);
                    if (avoid[to]) cost += 600f;
                    float bxw = -half + bx * cell, bzw = -half + bz * cell;
                    foreach (var other in Lakes)
                        if (other != from && !other.sea && other.Edge(bxw, bzw) < 25f) { cost += 600f; break; }
                    float next = dist[at] + cost;
                    if (next < dist[to]) { dist[to] = next; prev[to] = at; open.Add((next, to)); }
                }
        }

        var route = new List<Vector2>();
        for (int at = goal; at >= 0; at = prev[at])
            route.Add(new Vector2(-half + (at % n) * cell, -half + (at / n) * cell));
        route.Reverse();
        route[0] = from.centre;

        // Keep every fourth node and round the corners the grid leaves.
        var kept = new List<Vector2>();
        for (int i = 0; i < route.Count; i += 4) kept.Add(route[i]);
        kept.Add(route[route.Count - 1]);
        for (int pass = 0; pass < 3; pass++)
        {
            var copy = kept.ToArray();
            for (int i = 1; i < kept.Count - 1; i++) kept[i] = 0.25f * copy[i - 1] + 0.5f * copy[i] + 0.25f * copy[i + 1];
        }
        // Out into open water so the river's mouth is well inside the ocean.
        Vector2 last = kept[kept.Count - 1], before = kept[kept.Count - 2];
        Vector2 heading = (last - before).normalized;
        float room = 985f;
        kept.Add(last + heading * Mathf.Min(120f, Mathf.Max(20f, (Mathf.Max(Mathf.Abs(last.x), Mathf.Abs(last.y)) < room ? room - Mathf.Max(Mathf.Abs(last.x), Mathf.Abs(last.y)) : 20f))));

        var points = new Vector3[kept.Count];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(kept[i].x, None, kept[i].y);
        points[0].y = from.level;
        points[points.Length - 1].y = HillTerrain.SeaLevel;
        return points;
    }

    static Lake FindLake(string name)
    {
        foreach (var lake in Lakes)
            if (lake.name == name) return lake;
        return null;
    }

    // Control points of a creek that runs down to a spring pool from the high ground above it, found by walking uphill
    // from the pool along the steepest way up. Returned from the top down, ending in the middle of the pool.
    static Vector3[] Headwater(Lake spring, float length)
    {
        const float step = 8f, probe = 6f;
        var up = new List<Vector2> { spring.centre };
        var at = spring.centre;
        var heading = Vector2.zero;
        for (float walked = 0f; walked < length; walked += step)
        {
            var gradient = new Vector2(
                HillTerrain.BaseHeightAt(at.x + probe, at.y) - HillTerrain.BaseHeightAt(at.x - probe, at.y),
                HillTerrain.BaseHeightAt(at.x, at.y + probe) - HillTerrain.BaseHeightAt(at.x, at.y - probe));
            if (gradient.sqrMagnitude < 1e-6f) break;
            var direction = gradient.normalized;
            heading = heading == Vector2.zero ? direction : (heading * 0.6f + direction * 0.4f).normalized;
            at += heading * step;
            up.Add(at);
        }
        if (up.Count < 4) return null;
        up.Reverse();
        var points = new Vector3[up.Count];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(up[i].x, None, up[i].y);
        points[points.Length - 1].y = spring.level;
        return points;
    }

    static void Make()
    {
        var all = new List<River>();

        // The river through the meadow, in front of the camera: from the Main Spring in the western hills to East Lake.
        var main = Build("Main River", 1.0f, 12f, MainSpringLevel, EastLevel, FindLake("Main Spring"), FindLake("East Lake"),
            P(-190, 112), P(-150, 92), P(-120, 70), P(-75, 25), P(-48, 4, -.4f), P(-28, -5, -.4f), P(-12, 0, -.4f),
            P(2, -5, -.4f), P(16, 1, -.4f), P(30, -2, -.4f), P(48, 6, -.4f), P(75, 20, -.4f), P(115, 28), P(160, 40),
            P(200, 50), P(235, 58, EastLevel), P(252, 62, EastLevel));
        all.Add(main);

        // Meadow Lake drains into the main river.
        all.Add(Build("Lake Outlet", 3.5f, 4.5f, MeadowLevel, MeadowLevel, FindLake("Meadow Lake"), null,
            P(30, 92), P(50, 62), P(66, 30), Near(main, 75, 20)));

        // The main river splits: one arm runs south to South Lake (holds MeadowLevel past Main River's bank).
        all.Add(Build("South Fork", 3.5f, 6f, MeadowLevel, SouthLevel, null, FindLake("South Lake"),
            Near(main, -48, 4), P(-51, -8, MeadowLevel), P(-56, -18), P(-67, -31), P(-79, -43), P(-91, -55), P(-103, -68),
            P(-115, -80), P(-127, -92), P(-138, -106), P(-149, -119), P(-160, -132), P(-168, -147),
            P(-171, -164, SouthLevel), P(-172, -181, SouthLevel)));

        // A brook from the hills feeds Meadow Lake.
        all.Add(Build("Meadow Brook", 1.0f, 3.5f, BrookSpringLevel, MeadowLevel, FindLake("Brook Spring"), FindLake("Meadow Lake"),
            P(-100, 170, BrookSpringLevel), P(-82, 170), P(-64, 170), P(-46, 170), P(-28, 168), P(-13, 159, MeadowLevel), P(0, 146, MeadowLevel), P(7, 130, MeadowLevel)));

        // East Lake spills over its lowest rim and runs north into North Lake.
        all.Add(Build("Great River", 4f, 9f, EastLevel, NorthLevel, FindLake("East Lake"), FindLake("North Lake"),
            P(272, 112, EastLevel), P(272, 129), P(272, 146), P(272, 163), P(272, 180), P(272, 196), P(273, 213), P(276, 229),
            P(282, 245), P(290, 260, NorthLevel), P(294, 276, NorthLevel), P(296, 293, NorthLevel)));

        // A river from the far west spring into South Lake.
        all.Add(Build("Western River", 1.0f, 6f, WesternSpringLevel, SouthLevel, FindLake("Western Spring"), FindLake("South Lake"),
            P(-448, -316, WesternSpringLevel), P(-433, -310), P(-417, -306), P(-401, -304), P(-385, -301), P(-370, -294), P(-357, -284),
            P(-345, -274), P(-331, -264), P(-316, -259), P(-300, -257, SouthLevel), P(-284, -256, SouthLevel), P(-268, -256, SouthLevel)));

        // A brook from the north spring into North Lake.
        all.Add(Build("North Brook", 1.0f, 5f, NorthSpringLevel, NorthLevel, FindLake("North Spring"), FindLake("North Lake"),
            P(116, 260, NorthSpringLevel), P(132, 259), P(147, 264), P(161, 272), P(175, 279), P(189, 288), P(202, 297), P(215, 306),
            P(230, 312), P(246, 314), P(262, 317), P(277, 323, NorthLevel), P(290, 333, NorthLevel)));

        // The two lakes that nothing flows out of get a river to the sea, along the lowest ground to the coast.
        all.Add(Build("North Outlet", 5f, 15f, NorthLevel, HillTerrain.SeaLevel, FindLake("North Lake"), FindLake("Ocean"),
            RouteToSea(FindLake("North Lake"), all, OutletCutCost)));
        all.Add(Build("South Outlet", 5f, 15f, SouthLevel, HillTerrain.SeaLevel, FindLake("South Lake"), FindLake("Ocean"),
            RouteToSea(FindLake("South Lake"), all, OutletCutCost)));

        // The pond in the meadow drains south into the main river, so it is part of the same system.
        all.Add(Build("Pond Outlet", 1.0f, 1.4f, MeadowLevel, MeadowLevel, FindLake("Meadow Pond"), null,
            P(24, 22), P(24, 14, MeadowLevel), P(23, 6, MeadowLevel), Near(main, 23, -2)));

        // No water starts from nowhere. Every spring is fed by a creek that runs down to it from the high ground above:
        // rain and snow gather on the hills into the creeks, the creeks fill the springs, the springs start the rivers,
        // the rivers fill the lakes and the lake outlets carry all of it down to the ocean, which surrounds the whole map.
        foreach (var springName in new[] { "Main Spring", "Brook Spring", "Western Spring", "North Spring" })
        {
            var spring = FindLake(springName);
            var points = Headwater(spring, 64f);
            if (points == null) continue;
            all.Add(Build(springName.Replace(" Spring", " Creek"), 1.0f, 1.3f, None, spring.level, null, spring, points));
        }

        // A river that has to cut deep through hills (North Lake sits in a pit) gets a broad, gentle valley, not a canyon.
        foreach (var river in all)
        {
            float deepest = 0f;
            foreach (var p in river.path) deepest = Mathf.Max(deepest, HillTerrain.BaseHeightAt(p.x, p.z) - p.y);
            if (deepest <= 10f) continue;
            river.slope = 0.22f;
            river.reach = Mathf.Clamp(deepest / 0.22f + 25f, Reach, 230f);
        }

        var cells = new Dictionary<long, List<Vector2Int>>();
        for (int r = 0; r < all.Count; r++)
            for (int i = 0; i < all[r].path.Length - 1; i++)
            {
                Vector3 a = all[r].path[i], b = all[r].path[i + 1];
                float grow = all[r].reach + Mathf.Max(all[r].half[i], all[r].half[i + 1]) + 1f;
                for (int x = Mathf.FloorToInt((Mathf.Min(a.x, b.x) - grow) / Cell); x <= Mathf.FloorToInt((Mathf.Max(a.x, b.x) + grow) / Cell); x++)
                    for (int z = Mathf.FloorToInt((Mathf.Min(a.z, b.z) - grow) / Cell); z <= Mathf.FloorToInt((Mathf.Max(a.z, b.z) + grow) / Cell); z++)
                    {
                        long key = Key(x, z);
                        if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Vector2Int>();
                        list.Add(new Vector2Int(r, i));
                    }
            }

        var lakeCells = new Dictionary<long, List<int>>();
        for (int l = 0; l < Lakes.Length; l++)
        {
            var lake = Lakes[l];
            float grow = lake.radius * 1.05f + LakeReach;
            for (int x = Mathf.FloorToInt((lake.centre.x - grow) / Cell); x <= Mathf.FloorToInt((lake.centre.x + grow) / Cell); x++)
                for (int z = Mathf.FloorToInt((lake.centre.y - grow) / Cell); z <= Mathf.FloorToInt((lake.centre.y + grow) / Cell); z++)
                {
                    long key = Key(x, z);
                    if (!lakeCells.TryGetValue(key, out var list)) lakeCells[key] = list = new List<int>();
                    list.Add(l);
                }
        }

        grid = cells;
        lakeGrid = lakeCells;
        rivers = all.ToArray();
    }

    // Signed distance to one river's edge (negative inside), with its level and half width, at segment i.
    static float Segment(River river, int i, float x, float z, out float level, out float half)
    {
        Vector3 a = river.path[i], b = river.path[i + 1];
        float abx = b.x - a.x, abz = b.z - a.z;
        float t = Mathf.Clamp01(((x - a.x) * abx + (z - a.z) * abz) / Mathf.Max(abx * abx + abz * abz, 0.0001f));
        float dx = x - a.x - abx * t, dz = z - a.z - abz * t;
        // Past the ends of a segment the level keeps falling at the segment's own slope. Clamping it instead gives every
        // joint of a bend a fan of constant level, and the water surface ends up creased along the edges of those fans.
        float raw = ((x - a.x) * abx + (z - a.z) * abz) / Mathf.Max(abx * abx + abz * abz, 0.0001f);
        level = a.y + (b.y - a.y) * Mathf.Clamp(raw, -3f, 4f);
        half = Mathf.Lerp(river.half[i], river.half[i + 1], t);
        return Mathf.Sqrt(dx * dx + dz * dz) - half;
    }

    struct Sum
    {
        public float edge, bed, ceiling, floor, depth, blend;
        public bool active;
        public void Add(float e, float level, float d, float slope = 0.4f, float reach = Reach)
        {
            edge = Mathf.Min(edge, e);
            if (e < 0f)
            {
                float b = level - d;
                if (b < bed) { bed = b; depth = d; }
            }
            else if (e < reach)
            {
                active = true;
                ceiling = Mathf.Min(ceiling, level + e * slope);
                floor = Mathf.Max(floor, level + Mathf.Min(e * 0.5f, 0.45f) - Mathf.Max(0f, e - 5f) * 0.25f);
                // The ground returns to its natural shape over the outer half of the reach.
                blend = Mathf.Min(blend, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(reach * 0.5f, reach, e)));
            }
        }
    }

    static Sum Gather(float x, float z)
    {
        if (rivers == null) Make();
        var sum = new Sum { edge = float.MaxValue, bed = float.MaxValue, ceiling = float.MaxValue, floor = float.MinValue, depth = 0f, blend = 1f };
        long key = Key(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell));
        if (lakeGrid.TryGetValue(key, out var lakes))
            foreach (int l in lakes)
            {
                float e = Lakes[l].Edge(x, z);
                // Depth is zero exactly at the shore, so there is no step where the ground meets the water.
                sum.Add(e, Lakes[l].level, 6f * (1f - Mathf.Exp(Mathf.Min(e, 0f) / 25f)), 0.16f, LakeReach);
            }
        if (!grid.TryGetValue(key, out var segments)) return sum;
        int current = -1;
        float best = float.MaxValue, bestLevel = 0f, bestHalf = 1f;
        foreach (var s in segments)
        {
            if (s.x != current)
            {
                if (current >= 0 && best < rivers[current].reach)
                {
                    float u = Mathf.Clamp01(-best / bestHalf);
                    sum.Add(best, bestLevel, (0.45f + bestHalf * 0.13f) * (1f - (1f - u) * (1f - u)), rivers[current].slope, rivers[current].reach);
                }
                current = s.x;
                best = float.MaxValue;
            }
            float e = Segment(rivers[s.x], s.y, x, z, out float level, out float half);
            if (e < best) { best = e; bestLevel = level; bestHalf = half; }
        }
        if (current >= 0 && best < rivers[current].reach)
        {
            float u = Mathf.Clamp01(-best / bestHalf);
            sum.Add(best, bestLevel, (0.45f + bestHalf * 0.13f) * (1f - (1f - u) * (1f - u)), rivers[current].slope, rivers[current].reach);
        }
        return sum;
    }

    // Distance to the nearest water edge: negative in the water, very large when none is near.
    public static float Edge(float x, float z) { return Gather(x, z).edge; }

    // Signed distance to the nearest river edge (negative inside a river).
    public static float RiverEdge(float x, float z) { return EdgeBefore(int.MaxValue, x, z); }

    // Signed distance to water edge and water depth (0 on land) for terrain shading.
    public static void BedInfo(float x, float z, out float edge, out float depth)
    {
        var sum = Gather(x, z);
        edge = sum.edge;
        depth = sum.edge < 0f ? sum.depth : 0f;
    }

    // Distance to the nearest lake or spring pool shore only: negative in the water, very large when none is near.
    public static float LakeEdge(float x, float z)
    {
        float best = float.MaxValue;
        foreach (var lake in Lakes)
        {
            float e = lake.Edge(x, z);
            if (e < best) best = e;
        }
        return best;
    }

    // Distance to the edge of the rivers that come before river number index in the list (a tributary asks about the
    // river it joins): negative inside them, very large when none is near.
    public static float EdgeBefore(int index, float x, float z)
    {
        if (rivers == null) Make();
        float best = float.MaxValue;
        long key = Key(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell));
        if (!grid.TryGetValue(key, out var segments)) return best;
        foreach (var s in segments)
        {
            if (s.x >= index) continue;
            float e = Segment(rivers[s.x], s.y, x, z, out float level, out float half);
            if (e < best) best = e;
        }
        return best;
    }

    // The ground height once lakes and rivers are cut into (or built up against) the land.
    public static float Carve(float x, float z, float land)
    {
        var sum = Gather(x, z);
        if (sum.edge < 0f)
        {
            // Uneven bed with hollows and gravel bars. The bumps are smaller than the depth, so they stay submerged.
            float relief = Mathf.Min(sum.depth, 0.6f) * Mathf.Clamp01(-sum.edge) * 0.8f;
            // Wavelengths of 4 m and more: anything finer than the 1 m ground mesh can show would alias into a zig-zag.
            float bumps = Mathf.PerlinNoise(x * 0.11f + 11.3f, z * 0.11f + 4.7f) - 0.5f
                        + (Mathf.PerlinNoise(x * 0.24f + 31f, z * 0.24f + 7f) - 0.5f) * 0.4f;
            return sum.bed + Mathf.Clamp(bumps, -0.7f, 0.7f) * relief;
        }
        if (!sum.active) return land;
        float h = Mathf.Max(Mathf.Min(land, sum.ceiling), sum.floor);
        return Mathf.Lerp(h, land, sum.blend);
    }

    struct Mix
    {
        public float weight, level, rapids, nearest, nearLevel, nearRapids;
        public Vector2 flow, nearFlow;

        public void Add(float e, float l, Vector2 f, float r)
        {
            if (e < nearest) { nearest = e; nearLevel = l; nearFlow = f; nearRapids = r; }
            if (e >= 0f) return;
            float w = 0.001f - e;   // the deeper inside a body, the more it decides the surface there
            weight += w;
            level += l * w;
            flow = flow + f * w;
            rapids += r * w;
        }
    }

    static float Frac(float v) { return v - Mathf.Floor(v); }
    static float Hash(float x, float y)
    {
        float a = Frac(x * 0.1031f + 0.00005f), b = Frac(y * 0.1031f + 0.00005f), c = a, d = a * (b + 33.33f) + b * (c + 33.33f) + c * (a + 33.33f);
        return Frac((a + d + b + d) * (c + d));
    }
    static float Noise(float x, float y)
    {
        float i = Mathf.Floor(x), j = Mathf.Floor(y), u = x - i, v = y - j; u = u * u * u * (u * (u * 6f - 15f) + 10f); v = v * v * v * (v * (v * 6f - 15f) + 10f);
        return Mathf.Lerp(Mathf.Lerp(Hash(i, j), Hash(i + 1f, j), u), Mathf.Lerp(Hash(i, j + 1f), Hash(i + 1f, j + 1f), u), v);
    }
    /// <summary>How many metres the gravel of a bank reaches inland (LamBeach in LamarioCommon.hlsl): below zero the turf hangs over the water.</summary>
    public static float Beach(float x, float z)
    {
        float n = Noise(x * 0.055f + 3f, z * 0.055f + 3f) * 0.68f + Noise(x * 0.19f + 41f, z * 0.19f + 41f) * 0.32f, s = Mathf.Clamp01((n - 0.40f) / 0.36f); s = s * s * (3f - 2f * s);
        return Mathf.Lerp(-1.8f, 2.7f, s * s) + (Noise(x * 0.83f + 7f, z * 0.83f + 7f) - 0.5f) * 0.9f;
    }

    // The water surface at x, z, blended where rivers and lakes meet. The water mesh is built from this on the same grid
    // as the ground, so there is exactly one surface everywhere and nothing overlaps. Returns false when no water is near.
    public static bool Surface(float x, float z, out float level, out Vector2 flow, out float rapids)
    {
        if (rivers == null) Make();
        var mix = new Mix { nearest = float.MaxValue };
        var still = new Vector2(0f, 0.04f);
        long key = Key(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell));
        if (lakeGrid.TryGetValue(key, out var lakes))
            foreach (int l in lakes)
            {
                Lake lake = Lakes[l];
                float tide = lake.sea ? LamarioWeatherDirector.CurrentTideOffset : 0f;
                mix.Add(lake.Edge(x, z), lake.level + tide, still, 0f);
            }
        if (grid.TryGetValue(key, out var segments))
        {
            int current = -1, at = 0;
            float best = float.MaxValue, bestLevel = 0f;
            foreach (var s in segments)
            {
                if (s.x != current)
                {
                    if (current >= 0) AddRiver(ref mix, rivers[current], at, x, z, best, bestLevel);
                    current = s.x;
                    best = float.MaxValue;
                }
                float e = Segment(rivers[s.x], s.y, x, z, out float segmentLevel, out float half);
                if (e < best) { best = e; bestLevel = segmentLevel; at = s.y; }
            }
            if (current >= 0) AddRiver(ref mix, rivers[current], at, x, z, best, bestLevel);
        }
        bool wet = mix.weight > 0f;
        level = wet ? mix.level / mix.weight : mix.nearLevel;
        flow = wet ? mix.flow / mix.weight : mix.nearFlow;
        rapids = wet ? mix.rapids / mix.weight : mix.nearRapids;
        // Lakes are calm: the closer to the middle of one, the slower the water and the less foam.
        float calm = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((LakeEdge(x, z) - 1f) / 14f));
        flow = still * (1f - calm) + flow * calm;
        rapids *= calm;
        return mix.nearest < float.MaxValue;
    }

    static Vector2 Tangent(River river, int i)
    {
        var p = river.path;
        int a = Mathf.Max(i - 1, 0), b = Mathf.Min(i + 1, p.Length - 1);
        return new Vector2(p[b].x - p[a].x, p[b].z - p[a].z).normalized;
    }

    static void AddRiver(ref Mix mix, River river, int i, float x, float z, float edge, float level)
    {
        Vector3 a = river.path[i], b = river.path[i + 1];
        float abx = b.x - a.x, abz = b.z - a.z;
        float t = Mathf.Clamp01(((x - a.x) * abx + (z - a.z) * abz) / Mathf.Max(abx * abx + abz * abz, 0.0001f));
        // The direction is blended along the segment between the smoothed directions at its two ends, so it never jumps.
        var dir = Vector2.Lerp(Tangent(river, i), Tangent(river, i + 1), t);
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : new Vector2(abx, abz).normalized;
        var flow = dir * Mathf.Lerp(river.speed[i], river.speed[i + 1], t);
        mix.Add(edge, level, flow, Mathf.Lerp(river.rapids[i], river.rapids[i + 1], t));
    }

    // Is this spot inside a lake (deeper than margin metres from the shore)?
    public static bool InLake(float x, float z, float margin)
    {
        foreach (var lake in Lakes)
            if (lake.Edge(x, z) < -margin) return true;
        return false;
    }

    // How far from the water's edge things of each Footprint rank must stay: trees (and their roots) well away.
    public static float Margin(int rank)
    {
        switch (rank)
        {
            case 0: return 7f;     // trees
            case 1: return 3.5f;   // logs, rocks, stumps
            case 2: return 2.2f;   // shrubs
            default: return 1.2f;  // small plants and litter
        }
    }
}
