using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Plays GrassScene and photographs it from fixed viewpoints, so a change to the look can be compared before and after.
/// Command line (no -quit, it exits by itself):
///   Unity -batchmode -projectPath . -executeMethod LamarioCapture.Run -captureOut DIR
///         [-captureShots a,b] [-captureHour 16] [-captureWeather Clear] [-captureSettle 90] [-captureSize 1920x1080] [-captureSteady 1]
/// Nothing in the scene is saved.
/// </summary>
[InitializeOnLoad]
public static class LamarioCapture
{
    const string Active = "LamarioCapture.Active";
    const string ScenePath = "Assets/Scenes/GrassScene.unity";

    struct Shot
    {
        public string name;
        public Vector2 eye, target;      // world x, z
        public float height, targetHeight; // metres above the ground (or above water, whichever is higher)
        public float fov;
        public Shot(string name, float ex, float ez, float height, float tx, float tz, float targetHeight, float fov = 60f)
        {
            this.name = name; eye = new Vector2(ex, ez); target = new Vector2(tx, tz);
            this.height = height; this.targetHeight = targetHeight; this.fov = fov;
        }
    }

    static readonly Shot[] Shots =
    {
        new Shot("01_spawn", 0, -30, 1.62f, 0, 10, 1.2f),
        new Shot("02_meadow_river", -18, -11, 1.62f, 8, 0, 0.0f),
        new Shot("03_river_close", 2, -9.5f, 1.2f, 4, -4, -0.2f),
        new Shot("04_pond", 24, 10, 1.62f, 24, 27, 0.0f),
        new Shot("05_meadow_lake", -10, 62, 1.8f, 8, 115, 0.5f),
        new Shot("06_east_lake", 225, 100, 2.5f, 285, 60, 0.5f),
        new Shot("07_north_lake", 300, 285, 3f, 345, 400, 0.5f),
        new Shot("08_great_river", 262, 150, 2f, 276, 215, 0.0f),
        new Shot("09_south_fork", -96, -70, 2f, -125, -92, 0.0f),
        new Shot("10_coast", 0, 770, 2.5f, 60, 900, 0.0f),
        new Shot("11_forest", -120, -20, 1.62f, -160, -35, 2.0f),
        new Shot("12_hill_vista", -260, 40, 12f, 0, 60, 0f),
        new Shot("13_aerial_meadow", -70, -90, 45f, 5, 20, 0f),
        new Shot("14_aerial_world", -350, -450, 160f, 100, 100, 0f),
    };

    enum Phase { Boot, Move, Settle, Costs, Steady, Done }
    static int steady; static float steadyHour;
    static readonly string[] Systems = { "", "mirror", "GrassField", "HillScatter", "FarForest", "Plants", "River Stones", "ForestTerrain", "shadows", "water", "msaa", "half the pixels", "one buffer", "occlusion", "soft shadows", "moving leaves", "all plants" };
    static int system;
    static GameObject hidden;
    static Phase phase = Phase.Boot;
    static int index, wait;
    static List<Shot> queue;
    static Camera cam;
    static RenderTexture rt;
    static readonly StringBuilder log = new StringBuilder();
    static double started;
    static float frameSum; static int frameCount;

    static LamarioCapture()
    {
        if (SessionState.GetBool(Active, false)) EditorApplication.update += Tick;
    }

    // Who keeps the picture waiting: the game's own code, the thread that talks to the graphics card, or the card.
    static readonly string[] Meters = { "CPU Main Thread Frame Time", "CPU Render Thread Frame Time", "GPU Frame Time", "Triangles Count", "Draw Calls Count", "Lamario Scatter", "Lamario Grass", "Lamario Trees", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread", "Inl_RenderCameraStack", "PlayerLoop", "EditorLoop", "FixedUpdate.PhysicsFixedUpdate", "BehaviourUpdate" };
    static Unity.Profiling.ProfilerRecorder[] meters; static readonly double[] metered = new double[15];
    static void Meter()
    {
        if (meters == null) meters = Array.ConvertAll(Meters, m => Array.IndexOf(Meters, m) < 5 ? Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, m) : new Unity.Profiling.ProfilerRecorder(m, 1, Unity.Profiling.ProfilerRecorderOptions.Default | Unity.Profiling.ProfilerRecorderOptions.SumAllSamplesInFrame | Unity.Profiling.ProfilerRecorderOptions.StartImmediately));
        if (frameCount == 1) Array.Clear(metered, 0, 15);
        for (int i = 0; i < 15; i++) metered[i] += meters[i].LastValue;
    }
    static string Metered()
    {
        double n = Math.Max(frameCount, 1);
        string more = ""; if (system == 0) for (int i = 5; i < 15; i++) more += string.Format(CultureInfo.InvariantCulture, "\n        {0} {1:F1} ms", Meters[i], metered[i] / n * 1e-6);
        if (system == 0)
        {
            var bodies = UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None); int awake = 0; foreach (var b in bodies) if (!b.isKinematic && !b.IsSleeping()) awake++;
            more += string.Format(CultureInfo.InvariantCulture, "\n        bodies {0} awake {1} colliders {2} objects {3}, drawn {4} in {5} calls, card memory {6} MB, memory {7} MB", bodies.Length, awake, UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Length,
                UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Length, LamarioDraw.Places, LamarioDraw.Calls, UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver() >> 20, UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() >> 20);
        }
        return string.Format(CultureInfo.InvariantCulture, "  main {0:F1} render {1:F1} card {2:F1} ms, {3:F1} M triangles, {4:F0} draws", metered[0] / n * 1e-6, metered[1] / n * 1e-6, metered[2] / n * 1e-6, metered[3] / n * 1e-6, metered[4] / n) + more;
    }

    const string MenuArgs = "LamarioCapture.MenuArgs";

    /// <summary>
    /// Photographs six places picked at random over the whole map (no water, nothing in the way), at eye height with a level
    /// horizon, from inside the editor. The pictures go to Captures/Random_date_time, which opens when it is done.
    /// </summary>
    [MenuItem("Tools/Lamario/Capture 6 Random Spots")]
    static void RandomSpots()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("LAMARIO: stop Play mode first, then capture random spots"); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        int seed = (int)(DateTime.Now.Ticks % 1000003L);
        string dir = Path.GetFullPath("Captures/Random_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        SessionState.SetString(MenuArgs, "-captureOut=" + dir + "|-captureShots=none|-captureTour=walk:6:" + seed + "|-captureSize=1920x1080|-captureSettle=150");
        Run();
    }

    static string Arg(string name, string fallback)
    {
        foreach (var pair in SessionState.GetString(MenuArgs, "").Split('|'))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0 && pair.Substring(0, eq) == name) return pair.Substring(eq + 1);
        }
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return fallback;
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene(ScenePath);
        // -captureNear 6: every leaf by itself six times as far out, to see what the simpler models should look like.
        float near = float.Parse(Arg("-captureNear", "1"), CultureInfo.InvariantCulture);
        if (near != 1f) foreach (var kind in UnityEngine.Object.FindAnyObjectByType<FarForest>().species) if (kind.lods != null && kind.lods.Length > 1) kind.lods[0].maxDistance *= near;
        SessionState.SetBool(Active, true);
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    static void Finish(int code)
    {
        SessionState.SetBool(Active, false);
        EditorApplication.update -= Tick;
        string dir = Arg("-captureOut", "Logs/Capture");
        File.WriteAllText(Path.Combine(dir, "report.txt"), log.ToString());
        if (SessionState.GetString(MenuArgs, "") != "")
        {
            // Started from the menu: back to the editor, not out of it.
            SessionState.EraseString(MenuArgs);
            if (cam != null) cam.targetTexture = null;
            phase = Phase.Boot; index = 0; queue = null;
            EditorApplication.ExitPlaymode();
            Debug.Log("LAMARIO: random spots saved to " + dir);
            EditorUtility.RevealInFinder(Path.Combine(dir, "report.txt"));
            return;
        }
        EditorApplication.Exit(code);
    }

    static LamarioLeaves still;
    static readonly List<GameObject> off = new List<GameObject>();
    static UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset Pipe { get { return (UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset)UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline; } }
    static List<UnityEngine.Rendering.Universal.ScriptableRendererFeature> Features() { return Pipe.rendererDataList[0].rendererFeatures.FindAll(f => f != null && f.name.Contains("Occlusion")); }

    static float Standing(float x, float z)
    {
        float y = HillTerrain.SurfaceAt(x, z);
        if (Waterways.Edge(x, z) < 0f && Waterways.Surface(x, z, out float level, out _, out _)) y = Mathf.Max(y, level);
        return y;
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying || Time.frameCount < 3) return;
        try { Step(); }
        catch (Exception e) { log.AppendLine("EXCEPTION " + e); Debug.LogException(e); Finish(1); }
    }

    static int lastFrame = -1;

    static void Save(string file, bool png)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = previous;
        File.WriteAllBytes(Path.Combine(Arg("-captureOut", "Logs/Capture"), file), png ? image.EncodeToPNG() : image.EncodeToJPG(90));
        UnityEngine.Object.DestroyImmediate(image);
    }

    // -captureTour cliffs:12,steep:12,walk:20:SEED   Finds its own places, so faults away from the fixed viewpoints are seen too.
    static void Tour(string what)
    {
        foreach (var part in what.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split(':');
            int count = int.Parse(bits[1]);
            var random = new System.Random(bits.Length > 2 ? int.Parse(bits[2]) : 1);
            float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);
            if (bits[0] == "cliffs")
            {
                var used = new List<Vector2>();
                for (int tries = 0; tries < 90000 && used.Count < count; tries++)
                {
                    var at = new Vector2(Range(-950f, 950f), Range(-950f, 950f));
                    if (HillTerrain.RockAt(at.x, at.y) > 0f || used.Exists(u => (u - at).sqrMagnitude < 110f * 110f)) continue;
                    var front = -Slope(at.x, at.y).normalized;
                    var eye = Before(at, front, Range(5f, 22f));
                    if (HillTerrain.SurfaceAt(eye.x, eye.y) < HillTerrain.SeaLevel - 2.5f) continue;
                    used.Add(at);
                    queue.Add(new Shot("2cliff_" + used.Count.ToString("00"), eye.x, eye.y, 1.7f, at.x, at.y, 1.5f));
                }
            }
            else if (bits[0] == "steep")
            {
                var found = new List<Vector3>();
                for (int i = 0; i < 60000; i++)
                {
                    float x = Range(-900f, 900f), z = Range(-900f, 900f);
                    found.Add(new Vector3(x, z, Slope(x, z).magnitude));
                }
                found.Sort((a, b) => b.z.CompareTo(a.z));
                var used = new List<Vector2>();
                foreach (var f in found)
                {
                    if (used.Count >= count) break;
                    var at = new Vector2(f.x, f.y);
                    if (used.Exists(u => (u - at).sqrMagnitude < 70f * 70f)) continue;
                    used.Add(at);
                    var front = -Slope(f.x, f.y).normalized;
                    log.AppendLine(string.Format(CultureInfo.InvariantCulture, "steep {0} at {1:F0},{2:F0}: {3:F0} degrees", used.Count, f.x, f.y, Mathf.Atan(f.z) * Mathf.Rad2Deg));
                    var eye = Before(at, front, 4f);
                    queue.Add(new Shot("3steep_" + used.Count.ToString("00"), eye.x, eye.y, 1.7f, f.x, f.y, 1f));
                }
            }
            else if (bits[0] == "bark")
            {
                // An arm's length from a trunk, one kind after the other.
                var near = new List<FarForest.Standing>();
                for (int tries = 0; count > 0 && tries < 4000; tries++)
                {
                    near.Clear(); FarForest.Near(new Vector3(Range(-700f, 700f), 0f, Range(-700f, 700f)), 25f, near);
                    if (near.Count == 0) continue;
                    var t = near[random.Next(near.Count)]; if (t.kind != count % 6) continue;
                    var foot = (Vector3)t.root.GetColumn(3); float turn = Range(0f, 6.283f), far = count % 2 == 0 ? 1.3f : 2.6f;
                    queue.Add(new Shot("5bark_" + count.ToString("00") + "_kind" + t.kind, foot.x + Mathf.Cos(turn) * far, foot.z + Mathf.Sin(turn) * far, 1.6f, foot.x, foot.z, 1.35f));
                    count--;
                }
            }
            else if (bits[0] == "walk")
                for (int tries = 0; count > 0 && tries < 4000; tries++)
                {
                    float x = Range(-700f, 700f), z = Range(-700f, 700f), turn = Range(0f, 6.283f);
                    if (Waterways.Edge(x, z) < 1f || HillTerrain.SurfaceAt(x, z) < HillTerrain.SeaLevel + 1f) continue;
                    if (Physics.CheckSphere(new Vector3(x, HillTerrain.SurfaceAt(x, z) + 1.7f, z), 0.8f)) continue;
                    queue.Add(new Shot("4walk_" + bits[bits.Length - 1] + "_" + count.ToString("00"), x, z, 1.62f, x + Mathf.Cos(turn) * 12f, z + Mathf.Sin(turn) * 12f, 1.25f) { fov = 48f });      // a phone camera's view, horizon nearly level
                    count--;
                }
        }
    }

    // Steps back from a cliff until the feet are on open ground, then a little further.
    static Vector2 Before(Vector2 at, Vector2 front, float further)
    {
        float d = 0f;
        while (d < 40f && HillTerrain.RockAt(at.x + front.x * d, at.y + front.y * d) < 2.5f) d += 0.5f;
        return at + front * (d + further);
    }

    static Vector2 Slope(float x, float z)
    {
        return new Vector2(HillTerrain.SurfaceAt(x + 2f, z) - HillTerrain.SurfaceAt(x - 2f, z), HillTerrain.SurfaceAt(x, z + 2f) - HillTerrain.SurfaceAt(x, z - 2f)) / 4f;
    }

    static void Step()
    {
        if (Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;

        if (phase == Phase.Boot)
        {
            Directory.CreateDirectory(Arg("-captureOut", "Logs/Capture"));
            Application.runInBackground = true;
            cam = Camera.main;
            if (cam == null) { log.AppendLine("no main camera"); Finish(1); return; }
            var player = UnityEngine.Object.FindAnyObjectByType<SimplePlayer>();
            if (player != null) { player.enabled = false; cam.transform.SetParent(null, true); }
            var size = Arg("-captureSize", "1920x1080").Split('x');
            rt = new RenderTexture(int.Parse(size[0]), int.Parse(size[1]), 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = Mathf.Max(1, Pipe.msaaSampleCount) };      // the picture itself decides: without this it is taken with none of the smoothing the game has
            cam.targetTexture = rt;

            var weather = UnityEngine.Object.FindAnyObjectByType<LamarioWeatherDirector>();
            if (weather != null)
            {
                string hour = Arg("-captureHour", null), preset = Arg("-captureWeather", null);
                weather.automaticWeather = false;
                weather.runDayNightCycle = false;
                if (hour != null) weather.SetTimeOfDay(float.Parse(hour, CultureInfo.InvariantCulture));
                if (preset != null) weather.SetWeather((LamarioWeatherDirector.WeatherPreset)Enum.Parse(typeof(LamarioWeatherDirector.WeatherPreset), preset), 0.01f);
            }
            var scatter = UnityEngine.Object.FindAnyObjectByType<HillScatter>();
            if (scatter != null) { scatter.chunksPerFrame = 4000; scatter.buildMillisecondsPerFrame = 400f; }
            var grass = UnityEngine.Object.FindAnyObjectByType<GrassField>();
            if (grass != null) { grass.chunksPerFrame = 4000; grass.buildMillisecondsPerFrame = 400f; }

            var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>();
            if (forest != null && forest.placed != null && Arg("-captureTrees", "0") == "1")
                foreach (var t in forest.placed) if (t != null) log.AppendFormat(CultureInfo.InvariantCulture, "tree {0:F1},{1:F1},{2:F1} foot {3:F2} above ground\n", t.position.x, t.position.y, t.position.z, t.position.y - GroundSurface.Height(t.position.x, t.position.z));

            string only = Arg("-captureShots", null);
            queue = new List<Shot>();
            foreach (var s in Shots)
                if (only == null || Array.Exists(only.Split(','), o => s.name.StartsWith(o, StringComparison.Ordinal))) queue.Add(s);
            // -captureAt x,z,height,targetX,targetZ,targetHeight[;more]
            foreach (var at in Arg("-captureAt", "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var v = Array.ConvertAll(at.Split(','), n => float.Parse(n, CultureInfo.InvariantCulture));
                queue.Add(new Shot("1at_" + queue.Count, v[0], v[1], v[2], v[3], v[4], v[5]) { fov = 45f });
            }
            Tour(Arg("-captureTour", ""));
            phase = Phase.Move;
        }
        else if (phase == Phase.Move)
        {
            if (index >= queue.Count) { phase = Phase.Done; Finish(0); return; }
            var s = queue[index];
            var eye = new Vector3(s.eye.x, Standing(s.eye.x, s.eye.y) + s.height, s.eye.y);
            var target = new Vector3(s.target.x, Standing(s.target.x, s.target.y) + s.targetHeight, s.target.y);
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
            cam.fieldOfView = s.fov;
            wait = int.Parse(Arg("-captureSettle", "90"));
            frameSum = 0f; frameCount = 0;
            started = EditorApplication.timeSinceStartup;
            phase = Phase.Settle;
        }
        else if (phase == Phase.Costs)
        {
            // Frame time with one system after another switched off.
            if (wait > 0) { if (wait <= 16) { frameSum += Time.unscaledDeltaTime; frameCount++; Meter(); } wait--; return; }
            if (system >= 0)
            {
                log.AppendLine(string.Format(CultureInfo.InvariantCulture, "    without {0,-12} {1:F1} ms", system == 0 ? "nothing" : Systems[system], 1000f * frameSum / Mathf.Max(frameCount, 1)) + Metered());
                if (hidden != null) hidden.SetActive(true);
                if (Systems[system] == "shadows" || Systems[system] == "soft shadows") RenderSettings.sun.shadows = LightShadows.Soft;
                if (Systems[system] == "msaa") Pipe.msaaSampleCount = 4;
                if (Systems[system] == "half the pixels") Pipe.renderScale = 1f;
                if (Systems[system] == "one buffer") LamarioDraw.Off = false;
                if (Systems[system] == "mirror") LamarioMirror.Off = false;
                if (Systems[system] == "occlusion") foreach (var f in Features()) f.SetActive(true);
                if (Systems[system] == "moving leaves") still.enabled = true;
                if (Systems[system] == "all plants") { foreach (var g in off) g.SetActive(true); off.Clear(); }
            }
            hidden = null;
            if (++system >= Mathf.Min(Systems.Length, int.Parse(Arg("-captureSystems", "99")))) { phase = Phase.Move; return; }
            if (Systems[system] == "shadows") RenderSettings.sun.shadows = LightShadows.None;
            else if (Systems[system] == "msaa") Pipe.msaaSampleCount = 1;
            else if (Systems[system] == "half the pixels") Pipe.renderScale = 0.7071f;
            else if (Systems[system] == "one buffer") LamarioDraw.Off = true;
            else if (Systems[system] == "mirror") LamarioMirror.Off = true;
            else if (Systems[system] == "occlusion") foreach (var f in Features()) f.SetActive(false);
            else if (Systems[system] == "soft shadows") RenderSettings.sun.shadows = LightShadows.Hard;
            else if (Systems[system] == "moving leaves") { still = LamarioLeaves.Instance; still.enabled = false; }
            else if (Systems[system] == "all plants") foreach (var n in new[] { "GrassField", "HillScatter", "FarForest", "Plants" }) { var g = GameObject.Find(n); if (g != null) { g.SetActive(false); off.Add(g); } }
            else if (Systems[system] == "water") hidden = GameObject.Find("Water") ?? GameObject.Find("Waterways");
            else if (system > 0) hidden = GameObject.Find(Systems[system]);
            if (hidden != null) hidden.SetActive(false);
            wait = 32; frameSum = 0f; frameCount = 0;
        }
        else if (phase == Phase.Steady)
        {
            // Time stands still (no wind, no water): whatever still changes from picture to picture is flicker.
            // Pictures 0-7: nothing moves at all. Pictures 8-15: only the sun moves, by one of its steps per picture.
            var weather = UnityEngine.Object.FindAnyObjectByType<LamarioWeatherDirector>();
            if (steady == 0) { Time.timeScale = 0f; steadyHour = weather.timeOfDay; }
            else if (steady > 4 && steady <= 20)
                Save(queue[index].name + "_steady" + (steady - 5).ToString("00") + ".png", true);
            if (Arg("-capturePan", "0") == "1") { cam.transform.position += cam.transform.right * 0.045f; cam.transform.Rotate(0f, 0.35f, 0f, Space.World); }      // walking past, frame by frame
            LamarioSky.Hold = steady < 12;      // in the game the steps wait for the camera to move; here every one must show
            if (steady >= 12) { steadyHour += Mathf.Max(24f / weather.fullDaySeconds / 60f, LamarioSky.SunStep / 15f); weather.SetTimeOfDay(steadyHour); }
            if (++steady > 20) { LamarioSky.Hold = true; Time.timeScale = 1f; index++; phase = Phase.Move; }
        }
        else if (phase == Phase.Settle)
        {
            if (wait <= 30) { frameSum += Time.unscaledDeltaTime; frameCount++; }
            if (--wait > 0) return;
            var s = queue[index];
            Save(s.name + ".jpg", false);
            log.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} eye {1} avg frame {2:F1} ms ({3:F1}s to settle)",
                s.name, cam.transform.position, 1000f * frameSum / Mathf.Max(frameCount, 1), EditorApplication.timeSinceStartup - started));
            if (Arg("-captureSteady", "0") == "1") { steady = 0; phase = Phase.Steady; return; }
            index++;
            phase = Arg("-captureCosts", "0") == "1" ? Phase.Costs : Phase.Move;
            system = -1; wait = 0;
        }
    }
}
