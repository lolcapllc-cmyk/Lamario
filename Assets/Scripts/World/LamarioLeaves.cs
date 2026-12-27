using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Single leaves as things of their own. Some lie on the floor of the wood, some hang on until a gust tears them off; they flutter
/// down through real air (a flat thing falls slowly and slips sideways), come to rest, float off on water, and are kicked up again
/// by feet and strong gusts.
/// </summary>
[DefaultExecutionOrder(150)]
public sealed class LamarioLeaves : MonoBehaviour
{
    public Mesh[] shapes;                  // one curled leaf each
    public Material[] coats;               // brown, golden, still green

    const float Reach = 13f, Cell = 2f;
    const int Most = 9000, Batch = 1023;
    enum State : byte { Lying, Flying, Floating }

    struct Leaf
    {
        public Vector3 at, speed, spin; public Quaternion turn; public float size, floor, look, age; public short slot; public State state; public long cell;
    }

    readonly List<Leaf> leaves = new List<Leaf>(Most);
    readonly List<Matrix4x4> places = new List<Matrix4x4>(Most);
    readonly HashSet<long> cells = new HashSet<long>();
    readonly List<FarForest.Standing> trees = new List<FarForest.Standing>();
    readonly List<long> gone = new List<long>();
    Matrix4x4[][] batches;
    int[] counts;
    float nextTrees, owed;
    System.Random dice = new System.Random(11);

    public static LamarioLeaves Instance { get; private set; }
    public int Lying { get; private set; }
    public int Flying { get; private set; }
    public int Floating { get; private set; }
    public int Torn { get; private set; }
    public int Kicked { get; private set; }

    float R(float a, float b) { return a + (float)dice.NextDouble() * (b - a); }
    Vector3 Any() { return new Vector3(R(-1f, 1f), R(-1f, 1f), R(-1f, 1f)); }

    void OnEnable() { Instance = this; leaves.Clear(); places.Clear(); cells.Clear(); Torn = Kicked = 0; }
    void OnDisable() { if (Instance == this) Instance = null; }

    /// <summary>Wind at a place and height above the ground, in m/s: the gusts that the grass and trees are bent by.</summary>
    public static Vector3 Wind(Vector3 p, float above, out float gust)
    {
        var w = Shader.GetGlobalVector(WindId);
        float t = Time.time, along = p.x * w.x + p.z * w.y - t * w.w, across = -p.x * w.y + p.z * w.x;
        float front = Mathf.Sin(along * 0.045f + Mathf.Sin(across * 0.021f) * 1.7f) * 0.5f + 0.5f;
        float eddy = Mathf.Sin(along * 0.19f + across * 0.11f + Mathf.Sin(across * 0.07f) * 2f) * 0.5f + 0.5f;
        gust = Mathf.Clamp01(front * 0.7f + eddy * 0.3f);
        float speed = 14f * w.z * Mathf.Lerp(0.35f, 1.35f, gust) * Mathf.Clamp(0.25f + above * 0.075f, 0.25f, 1.1f);
        return new Vector3(w.x * speed, 0f, w.y * speed);
    }
    static readonly int WindId = Shader.PropertyToID("_LamarioWind");

    static long Key(int x, int z) { return ((long)x << 32) ^ (uint)z; }

    void Update()
    {
        if (!Application.isPlaying || shapes == null || shapes.Length == 0 || coats == null || coats.Length == 0) return;
        var cam = Camera.main; if (cam == null) return;
        var eye = cam.transform.position;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        Strew(eye);
        Tear(eye, dt);
        Kick();
        Move(eye, dt);
        Draw(eye);
    }

    // The floor of the wood: leaves that fell earlier.
    void Strew(Vector3 eye)
    {
        int cx = Mathf.FloorToInt(eye.x / Cell), cz = Mathf.FloorToInt(eye.z / Cell), n = Mathf.CeilToInt(Reach / Cell), made = 0;
        for (int ring = 0; ring <= n && made < 6; ring++)
            for (int dz = -ring; dz <= ring && made < 6; dz++)
                for (int dx = -ring; dx <= ring && made < 6; dx += Mathf.Abs(dz) == ring ? 1 : Mathf.Max(1, 2 * ring))
                {
                    if (dx * dx + dz * dz > n * n) continue;
                    long key = Key(cx + dx, cz + dz);
                    if (!cells.Add(key)) continue;
                    made++;
                    var own = new System.Random(unchecked((cx + dx) * 73856093 ^ (cz + dz) * 19349663));
                    float Q(float a, float b) { return a + (float)own.NextDouble() * (b - a); }
                    float x0 = (cx + dx) * Cell, z0 = (cz + dz) * Cell, cover = LamarioWorldData.Cover(x0 + 1f, z0 + 1f);
                    int want = Mathf.RoundToInt(Mathf.Lerp(0.5f, 62f, Mathf.InverseLerp(0.12f, 0.75f, cover)) * Mathf.Lerp(0.35f, 1.5f, Mathf.PerlinNoise(x0 * 0.23f + 7f, z0 * 0.23f + 90f)) * Q(0.7f, 1.2f));
                    for (int i = 0; i < want && leaves.Count < Most - 700; i++)
                    {
                        float x = x0 + Q(0f, Cell), z = z0 + Q(0f, Cell), y = GroundSurface.Sample(x, z, out float flat);
                        if (flat < 0.72f || HillTerrain.RockAt(x, z) < 0.8f || Waterways.Edge(x, z) < 0.15f) continue;
                        var l = new Leaf { at = new Vector3(x, y + 0.012f + Q(0f, 0.012f), z), size = Q(0.032f, 0.10f), floor = y, slot = Pick((float)own.NextDouble(), (float)own.NextDouble(), 0.75f, 0.95f), cell = key, state = State.Lying };
                        l.turn = Lie(x, z, Q(0f, 360f), Q(-22f, 22f), Q(-22f, 22f));
                        leaves.Add(l); places.Add(Matrix4x4.TRS(l.at, l.turn, Vector3.one * l.size));
                    }
                }
        if (made > 0) return;
        gone.Clear();
        foreach (long key in cells)
        {
            float x = ((int)(key >> 32) + 0.5f) * Cell - eye.x, z = ((int)(uint)key + 0.5f) * Cell - eye.z;
            if (x * x + z * z > (Reach + 5f) * (Reach + 5f)) gone.Add(key);
        }
        foreach (long key in gone) cells.Remove(key);
    }

    short Pick(float a, float b, float brown, float golden)
    {
        int coat = b < brown ? 0 : b < golden ? 1 : 2;
        return (short)(Mathf.Min(coat, coats.Length - 1) * shapes.Length + (int)(a * shapes.Length * 0.9999f));
    }

    static Quaternion Lie(float x, float z, float yaw, float a, float b)
    {
        const float d = 0.25f;
        var up = new Vector3(GroundSurface.Height(x - d, z) - GroundSurface.Height(x + d, z), 2f * d, GroundSurface.Height(x, z - d) - GroundSurface.Height(x, z + d)).normalized;
        return Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(a, yaw, b);
    }

    // A leaf lets go now and then in still air; in a hard gust a few at a time do.
    void Tear(Vector3 eye, float dt)
    {
        if (Time.time >= nextTrees) { nextTrees = Time.time + 1.5f; trees.Clear(); var drift = Vector3.ClampMagnitude(Wind(eye, 4f, out _) * 2.5f, 24f); FarForest.Near(eye - drift, 18f, trees); }          // upwind: they fall past the walker, not away
        if (trees.Count == 0 || leaves.Count >= Most) return;
        // A sample of the trees each frame stands for all of them.
        int look = Mathf.Min(trees.Count, 6);
        for (int k = 0; k < look; k++)
        {
            var tree = trees[dice.Next(trees.Count)];
            if (tree.leaves == null || tree.leaves.Length == 0 || tree.needles) continue;
            float strong = Wind(tree.root.GetColumn(3), 10f, out _).magnitude;
            float rate = 0.38f + 3.8f * Mathf.Pow(Mathf.InverseLerp(4.5f, 17f, strong), 2f);          // leaves a second from one tree
            owed = rate * dt * trees.Count / look;
            int n = (int)owed + (dice.NextDouble() < owed - (int)owed ? 1 : 0);
            for (int i = 0; i < Mathf.Min(n, 4) && leaves.Count < Most; i++) Release(tree);
        }
    }

    void Release(FarForest.Standing tree)
    {
        var at = tree.root.MultiplyPoint3x4(tree.leaves[dice.Next(tree.leaves.Length)]);
        var wind = Wind(at, 8f, out _);
        leaves.Add(new Leaf { at = at, speed = wind * 0.35f + Any() * 0.3f, spin = Any() * 6f, turn = Quaternion.Euler(R(0f, 360f), R(0f, 360f), R(0f, 360f)), size = R(0.055f, 0.115f), floor = GroundSurface.Sample(at.x, at.z, out _), look = R(0f, 0.1f), slot = Pick(R(0f, 1f), R(0f, 1f), 0.22f, 0.62f), state = State.Flying, cell = long.MinValue });
        places.Add(Matrix4x4.identity); Torn++;
    }

    void Kick()
    {
        foreach (var foot in LamarioFoot.All)
        {
            var v = foot.Velocity; float speed = v.magnitude;
            if (speed < 0.7f || speed > 15f) continue;
            var sole = foot.Sole;
            for (int i = 0; i < leaves.Count; i++)
            {
                var l = leaves[i];
                float dx = l.at.x - sole.x, dz = l.at.z - sole.z, d = dx * dx + dz * dz;
                if (d > 0.055f || Mathf.Abs(l.at.y - sole.y) > 0.13f || l.state == State.Flying) continue;
                if (dice.NextDouble() > 0.35) continue;
                d = Mathf.Sqrt(d) + 0.02f;
                l.speed = v * R(0.25f, 0.75f) + new Vector3(dx / d, 0f, dz / d) * R(0.1f, 0.6f) + Vector3.up * R(0.25f, 0.9f) * Mathf.Min(speed, 3f) * 0.6f;
                l.spin = Any() * 14f; l.state = State.Flying; l.look = 0f; l.at.y += 0.015f; l.age = 0f;
                leaves[i] = l; Kicked++;
            }
        }
    }

    void Move(Vector3 eye, float dt)
    {
        int lying = 0, flying = 0, floating = 0;
        for (int i = leaves.Count - 1; i >= 0; i--)
        {
            var l = leaves[i];
            float ex = l.at.x - eye.x, ez = l.at.z - eye.z, away = ex * ex + ez * ez, end = l.state == State.Lying ? Reach + 4f : 62f;
            if (away > end * end || (l.state == State.Floating && l.age > 90f))
            {
                int last = leaves.Count - 1;
                leaves[i] = leaves[last]; places[i] = places[last]; leaves.RemoveAt(last); places.RemoveAt(last);
                continue;
            }
            if (l.state == State.Lying)
            {
                lying++;
                // A hard gust picks up what lies loose.
                if ((i + Time.frameCount) % 40 != 0) continue;
                var wind = Wind(l.at, 1.2f, out _); float w = wind.magnitude;
                if (w < 2.6f || dice.NextDouble() > (w - 2.6f) * 0.06f) continue;
                l.speed = wind * R(0.3f, 0.8f) + Vector3.up * R(0.3f, 1.1f); l.spin = Any() * 12f; l.state = State.Flying; l.look = 0f; l.at.y += 0.02f;
            }
            else if (l.state == State.Flying)
            {
                flying++;
                Fly(ref l, dt);
            }
            else
            {
                floating++;
                l.age += dt;
                l.look -= dt;
                if (l.look <= 0f)
                {
                    l.look = 0.25f;
                    if (Waterways.Surface(l.at.x, l.at.z, out float level, out var flow, out _) && Waterways.Edge(l.at.x, l.at.z) < 0.02f) { l.floor = level; l.speed = Vector3.Lerp(l.speed, new Vector3(flow.x, 0f, flow.y) + Wind(l.at, 0.5f, out _) * 0.03f, 0.35f); }
                    else { l.floor = GroundSurface.Sample(l.at.x, l.at.z, out _); l.speed = Vector3.zero; l.state = State.Lying; }
                }
                l.at += l.speed * dt; l.at.y = Mathf.Lerp(l.at.y, l.floor + 0.004f, 0.2f);
                l.turn = Quaternion.AngleAxis(l.spin.y * dt * 20f, Vector3.up) * l.turn;
            }
            l.turn = Quaternion.Normalize(l.turn);        // thousands of small turns add up to more than one
            leaves[i] = l;
            places[i] = Matrix4x4.TRS(l.at, l.turn, Vector3.one * l.size);
        }
        Lying = lying; Flying = flying; Floating = floating;
    }

    // A thin plate in moving air. Broadside it is slowed hard, edge-on it slips; the air's push sits ahead of its middle and
    // keeps turning it, which is what makes a leaf rock and swoop.
    void Fly(ref Leaf l, float dt)
    {
        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.008f), 1, 6); float h = dt / steps;
        float above = Mathf.Max(0f, l.at.y - l.floor);
        var wind = Wind(l.at, above, out float gust);
        float t = Time.time * 1.7f + l.size * 900f;
        wind += new Vector3(Mathf.PerlinNoise(t, l.at.z) - 0.5f, (Mathf.PerlinNoise(l.at.x, t) - 0.5f) * 0.7f, Mathf.PerlinNoise(t + 40f, l.at.x) - 0.5f) * (0.5f + wind.magnitude * 0.7f);
        for (int s = 0; s < steps; s++)
        {
            var n = l.turn * Vector3.up; var v = wind - l.speed; float fast = v.magnitude;
            float across = Vector3.Dot(v, n); var flat = v - n * across;
            var push = n * (across * fast * 6.2f) + flat * (fast * 0.55f);
            l.speed += (Physics.gravity + Vector3.ClampMagnitude(push, 60f)) * h;
            if (fast > 0.01f)
            {
                var turn = Vector3.Cross(n, v / fast) * (across / fast) * fast * fast * 34f;
                l.spin += (turn - l.spin * (1.6f + fast * 1.9f)) * h;
                l.spin = Vector3.ClampMagnitude(l.spin, 22f);
            }
            float w = l.spin.magnitude;
            if (w > 0.01f) l.turn = Quaternion.AngleAxis(w * h * Mathf.Rad2Deg, l.spin / w) * l.turn;
            l.at += l.speed * h;
        }
        l.look -= dt;
        if (l.look <= 0f) { l.look = above > 2f ? 0.3f : 0.06f; l.floor = GroundSurface.Sample(l.at.x, l.at.z, out _); }
        // Water first: a leaf stays on it.
        if (l.at.y < l.floor + 2.5f && Waterways.Edge(l.at.x, l.at.z) < 0f && Waterways.Surface(l.at.x, l.at.z, out float level, out _, out _))
        {
            if (l.at.y <= level + 0.01f)
            {
                l.state = State.Floating; l.floor = level; l.look = 0f; l.age = 0f; l.speed.y = 0f; l.spin = new Vector3(0f, R(-1f, 1f), 0f);
                l.turn = Quaternion.Euler(R(-6f, 6f), l.turn.eulerAngles.y, R(-6f, 6f)); l.at.y = level + 0.004f;
            }
            return;
        }
        if (l.at.y > l.floor + 0.02f) return;
        l.at.y = l.floor + R(0.010f, 0.026f);
        if (new Vector2(l.speed.x, l.speed.z).sqrMagnitude > 2.2f && dice.NextDouble() < 0.5) { l.speed = new Vector3(l.speed.x * 0.5f, R(0.2f, 0.6f), l.speed.z * 0.5f); return; }       // skips along
        l.state = State.Lying; l.speed = Vector3.zero; l.turn = Lie(l.at.x, l.at.z, l.turn.eulerAngles.y, R(-24f, 24f), R(-24f, 24f));
    }

    void Draw(Vector3 eye)
    {
        int slots = shapes.Length * coats.Length;
        if (batches == null || batches.Length != slots) { batches = new Matrix4x4[slots][]; counts = new int[slots]; for (int i = 0; i < slots; i++) batches[i] = new Matrix4x4[Batch]; }
        var bounds = new Bounds(eye, Vector3.one * 130f);
        for (int i = 0; i < leaves.Count; i++)
        {
            int s = leaves[i].slot;
            batches[s][counts[s]++] = places[i];
            if (counts[s] == Batch) Send(s, bounds);
        }
        for (int s = 0; s < slots; s++) if (counts[s] > 0) Send(s, bounds);
        LamarioDraw.Flush();
    }

    /// <summary>For the checks: leaves in the air, those in the picture nearer than this, and their mean height, distance and speed.</summary>
    public string InSight(Camera cam, float within)
    {
        int air = 0, seen = 0; float high = 0f, far = 0f, fast = 0f, down = 0f;
        foreach (var l in leaves)
        {
            if (l.state != State.Flying) continue;
            air++; float d = (l.at - cam.transform.position).magnitude; high += l.at.y - l.floor; far += d; fast += l.speed.magnitude; down -= l.speed.y;
            var v = cam.WorldToViewportPoint(l.at); if (v.z > 0f && v.x > 0f && v.x < 1f && v.y > 0f && v.y < 1f && d < within) seen++;
        }
        float n = Mathf.Max(air, 1);
        return $"{air} in the air, {seen} in the picture within {within} m; mean height {high / n:F1} m, distance {far / n:F1} m, speed {fast / n:F1} m/s, falling {down / n:F1} m/s; wind here {Wind(cam.transform.position, 1.6f, out _).magnitude:F1}, trees {trees.Count}";
    }

    void Send(int s, Bounds bounds)
    {
        var p = new RenderParams(LamarioDraw.Shallow(coats[s / shapes.Length])) { camera = Camera.main, layer = gameObject.layer, worldBounds = bounds, receiveShadows = true, shadowCastingMode = ShadowCastingMode.On, lightProbeUsage = LightProbeUsage.Off };
        LamarioDraw.Instanced(p, shapes[s % shapes.Length], 0, batches[s], counts[s]);
        counts[s] = 0;
    }
}
