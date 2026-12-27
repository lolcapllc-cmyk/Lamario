using System.Linq;
using System.Collections.Generic;
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

/// <summary>
/// Plays GrassScene and measures whether things behave: solid ground everywhere, walking pace, falling, floating, sinking.
/// Command line (no -quit, it exits by itself, code 1 when a check fails):
///   Unity -batchmode -projectPath . -executeMethod LamarioPhysicsCheck.Run
/// Writes Logs/PhysicsReport.txt. Nothing in the scene is saved.
/// </summary>
[InitializeOnLoad]
public static class LamarioPhysicsCheck
{
    const string Active = "LamarioPhysicsCheck.Active";
    static readonly StringBuilder log = new StringBuilder();
    static IEnumerator steps;
    static int failures, lastFrame = -1;
    static Keyboard keys;

    static LamarioPhysicsCheck() { if (SessionState.GetBool(Active, false)) EditorApplication.update += Tick; }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity");
        SessionState.SetBool(Active, true);
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying || Time.frameCount < 5 || Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        try
        {
            if (steps == null) steps = Steps();
            if (steps.MoveNext()) return;
        }
        catch (Exception e) { failures++; log.AppendLine("EXCEPTION " + e); Debug.LogException(e); }
        SessionState.SetBool(Active, false);
        EditorApplication.update -= Tick;
        log.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : "FAILED CHECKS: " + failures);
        File.WriteAllText("Logs/PhysicsReport.txt", log.ToString());
        EditorApplication.Exit(failures == 0 ? 0 : 1);
    }

    /// <summary>How far from round a trunk is across its long axis: how much its middle rises and falls while it is rolled over flat ground.</summary>
    static float Uneven(Mesh mesh)
    {
        var size = mesh.bounds.size; int along = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
        var middle = Vector2.zero; var across = new List<Vector2>();
        foreach (var v in mesh.vertices) { var q = new Vector2(v[(along + 1) % 3], v[(along + 2) % 3]); across.Add(q); middle += q; }
        middle /= across.Count;
        float least = float.MaxValue, most = 0f;
        for (int k = 0; k < 24; k++)
        {
            var way = new Vector2(Mathf.Cos(k * Mathf.PI / 12f), Mathf.Sin(k * Mathf.PI / 12f)); float reach = 0f;
            foreach (var q in across) reach = Mathf.Max(reach, Vector2.Dot(q - middle, way));
            least = Mathf.Min(least, reach); most = Mathf.Max(most, reach);
        }
        return most / Mathf.Max(least, 1e-4f);
    }

    static void Check(string what, bool good, string measured)
    {
        if (!good) failures++;
        log.AppendLine((good ? "ok    " : "FAIL  ") + what + ": " + measured);
    }

    static string F(float v) { return v.ToString("F2", CultureInfo.InvariantCulture); }

    static void Hold(params Key[] held) { InputSystem.QueueStateEvent(keys, new KeyboardState(held)); }

    static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

    static Vector2 DeepWater(float wanted, float maxFlow)
    {
        for (int i = 0; i < 40000; i++)
        {
            // Outward spiral, so the nearest suitable water is used.
            float r = Mathf.Sqrt(i) * 4f, a = i * 2.39996f, x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
            if (Mathf.Abs(x) > 900f || Mathf.Abs(z) > 900f || Waterways.Edge(x, z) > -4f) continue;
            if (!Waterways.Surface(x, z, out float level, out Vector2 flow, out _) || flow.magnitude > maxFlow) continue;
            if (level - HillTerrain.SurfaceAt(x, z) > wanted) return new Vector2(x, z);
        }
        throw new Exception("no water deeper than " + wanted);
    }

    static IEnumerator Steps()
    {
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 60;     // what a player really has
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        keys = InputSystem.AddDevice<Keyboard>("Check Keyboard");
        keys.MakeCurrent();
        var player = UnityEngine.Object.FindAnyObjectByType<SimplePlayer>();
        var body = player.GetComponent<CharacterController>();
        var teleport = typeof(SimplePlayer).GetMethod("Teleport", BindingFlags.Instance | BindingFlags.NonPublic);
        void Put(Vector3 p) { teleport.Invoke(player, new object[] { p }); }

        string State()
        {
            var v = typeof(SimplePlayer).GetField("verticalVelocity", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);
            var w = (Vector3)typeof(SimplePlayer).GetField("walking", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);
            return " [frame " + Time.frameCount + " dt " + (Time.deltaTime * 1000f).ToString("F2") + " ms, position " + player.transform.position.ToString("F2") + ", falling " + v + ", walking " + w.magnitude.ToString("F2") +
                   ", grounded " + body.isGrounded + ", W " + (Keyboard.current != null && Keyboard.current.wKey.isPressed) + " on " + (Keyboard.current == keys ? "own" : "other") + " keyboard, focus " + Application.isFocused + "]";
        }
        bool quick = Array.IndexOf(Environment.GetCommandLineArgs(), "-playerOnly") >= 0;

        // ---- the ground is there, everywhere, and where the scenery thinks it is
        int asked = 0, holes = 0, off = 0; string firstHole = "";
        for (float x = -985f; x <= (quick ? -900f : 985f); x += 29f)
            for (float z = -985f; z <= 985f; z += 29f)
            {
                asked++;
                float ground = HillTerrain.SurfaceAt(x, z);
                bool found = false; float nearest = 999f;
                foreach (var h in Physics.RaycastAll(new Vector3(x, 700f, z), Vector3.down, 1400f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!(h.collider is MeshCollider)) continue;
                    found = true; nearest = Mathf.Min(nearest, Mathf.Abs(h.point.y - ground));
                }
                if (!found) { holes++; if (firstHole.Length == 0) firstHole = " first at " + x + "," + z; }
                else if (nearest > 1f) off++;
            }
        Check("solid ground", holes == 0, asked + " places, " + holes + " holes" + firstHole + ", " + off + " more than 1 m off");

        // ---- start
        yield return Pause(3f);
        while (pausing()) yield return null;
        Check("start: standing", body.isGrounded && Mathf.Abs(player.transform.position.y - HillTerrain.SurfaceAt(player.transform.position.x, player.transform.position.z)) < 0.5f, "at " + player.transform.position);
        int blocked = 0;
        for (int i = 0; i < 16; i++)
            if (Physics.Raycast(player.transform.position + Vector3.up * 1.2f, Quaternion.Euler(0, i * 22.5f, 0) * Vector3.forward, 1.5f, ~0, QueryTriggerInteraction.Ignore)) blocked++;
        Check("start: room to move", blocked <= 2, blocked + " of 16 directions blocked within 1.5 m");

        // ---- walking
        var open = new Vector3(-30f, 0f, -45f); open.y = HillTerrain.SurfaceAt(open.x, open.z) + 0.2f;
        Put(open);
        yield return Pause(1f); while (pausing()) yield return null;
        // The light stands still while the player does, and catches up in small steps once they walk.
        var weather = UnityEngine.Object.FindAnyObjectByType<LamarioWeatherDirector>();
        for (int i = 0; i < 12; i++) { weather.timeOfDay += 0.05f / 15f; yield return null; }
        yield return Pause(0.5f); while (pausing()) yield return null;
        float waiting = LamarioSky.Behind(weather.timeOfDay);
        Check("light: still while standing", waiting > 0.5f && waiting < 0.8f, F(waiting) + " degrees held back");
        Hold(Key.W);
        yield return Pause(1f); while (pausing()) yield return null;
        var a = player.transform.position; float t = Time.time;
        yield return Pause(2f); while (pausing()) yield return null;
        float pace = Flat(player.transform.position, a) / (Time.time - t);
        yield return Pause(1.5f); while (pausing()) yield return null;
        Check("light: catches up while walking", LamarioSky.Behind(weather.timeOfDay) < 0.2f, F(LamarioSky.Behind(weather.timeOfDay)) + " degrees behind");
        Check("walking pace", pace > 1.3f && pace < 2.3f, F(pace) + " m/s" + State());
        Hold();
        yield return Pause(1f); while (pausing()) yield return null;

        // ---- jumping
        float floor = player.transform.position.y, top = floor;
        Hold(Key.Space); yield return null; yield return null; yield return null; Hold();
        for (float end = Time.time + 1.5f; Time.time < end;) { top = Mathf.Max(top, player.transform.position.y); yield return null; }
        Check("jump height", top - floor > 0.35f && top - floor < 0.8f, F(top - floor) + " m" + State());

        // ---- standing at the far corners of the map
        foreach (var c in new[] { new Vector2(800, 650), new Vector2(-880, 720), new Vector2(-850, -860), new Vector2(870, -820) })
        {
            float y = HillTerrain.SurfaceAt(c.x, c.y);
            Put(new Vector3(c.x, y + 0.5f, c.y));
            yield return Pause(1.5f); while (pausing()) yield return null;
            Check("standing at " + c, player.transform.position.y > y - 3f, F(player.transform.position.y - y) + " m from the ground" + State());
        }
        if (quick) yield break;

        // ---- falling stone
        var spot = new Vector3(-30f, 0f, -45f);
        Put(spot + new Vector3(0, HillTerrain.SurfaceAt(-30, -45) + 0.2f, -6f));
        float g = HillTerrain.SurfaceAt(spot.x, spot.z);
        var stone = WorldPhysicsProp.CreateRockProxy(null, Matrix4x4.Translate(new Vector3(spot.x, g + 6f, spot.z)), new Bounds(Vector3.zero, Vector3.one * 0.4f));
        stone.gameObject.SendMessage("ActivateSimulation");
        t = Time.time; float landed = -1f;
        while (Time.time < t + 6f)
        {
            if (landed < 0f && stone.transform.position.y < g + 1.1f) landed = Time.time - t;
            yield return null;
        }
        // 4.9 m of free fall takes 1.0 s
        Check("stone: fall", landed > 0.85f && landed < 1.2f, "4.9 m in " + F(landed) + " s (free fall 1.00 s)");
        Check("stone: weight", stone.Body.mass > 60f && stone.Body.mass < 110f, F(stone.Body.mass) + " kg for 40 cm");
        Check("stone: comes to rest", stone.Body.linearVelocity.magnitude < 0.2f && Mathf.Abs(stone.transform.position.y - HillTerrain.SurfaceAt(stone.transform.position.x, stone.transform.position.z)) < 0.6f, F(stone.Body.linearVelocity.magnitude) + " m/s");

        // ---- the shape things collide as is the shape that is drawn
        Physics.SyncTransforms();
        int shapes = 0, badShapes = 0; string worst = ""; float worstGap = 0f;
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>())
        {
            if (LamarioShapes.Of(f.sharedMesh) == null || !f.gameObject.activeInHierarchy) continue;
            var own = f.GetComponentsInParent<Transform>();
            Transform root = null;
            foreach (var o in own) if (LamarioShapes.Fitted(o.gameObject)) root = o;
            shapes++;
            if (root == null) { badShapes++; worst = f.name + " has no shape"; continue; }
            var hulls = root.GetComponentsInChildren<MeshCollider>();
            var drawn = f.sharedMesh.vertices; float gap = 0f; int n = 0;
            for (int i = 0; i < drawn.Length; i += Mathf.Max(1, drawn.Length / 60))
            {
                var v = f.transform.TransformPoint(drawn[i]); float near = float.MaxValue;
                foreach (var h in hulls) near = Mathf.Min(near, Vector3.Distance(h.ClosestPoint(v), v));
                gap += near; n++;
            }
            gap = gap / n / f.GetComponent<Renderer>().bounds.size.magnitude;
            if (gap > worstGap) { worstGap = gap; if (badShapes == 0) worst = f.name; }
            if (gap > 0.02f) badShapes++;
            if (root.GetComponents<Collider>().Length > 0) { badShapes++; worst = f.name + " still has its box"; }
        }
        Check("solid shapes match the models", shapes > 20 && badShapes == 0, shapes + " models, largest gap " + F(worstGap * 100f) + "% of their size (" + worst + ")");

        // ---- a log laid across a slope rolls down it, a stone tumbles, neither slides
        GrassField.Plant trunk = null;
        float roundest = float.MaxValue;
        foreach (var l in UnityEngine.Object.FindAnyObjectByType<HillScatter>().layers)
            foreach (var kind in l.plants)
            {
                if (!l.name.Contains("log") || LamarioShapes.Of(kind.parts[0].mesh) == null) continue;
                // An oval trunk, or one with stubs, rightly stays on its flat side; the roundest one is used here.
                float uneven = Uneven(kind.parts[0].mesh);
                log.AppendLine("      log " + kind.parts[0].mesh.name + ": widest is " + uneven.ToString("F2") + " times the narrowest across");
                if (uneven < roundest) { roundest = uneven; trunk = kind; }
            }
        var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ramp.transform.localScale = new Vector3(20f, 1f, 30f); ramp.transform.rotation = Quaternion.Euler(24f, 0f, 0f);
        ramp.transform.position = new Vector3(-30f, HillTerrain.SurfaceAt(-30f, -45f) + 30f, -45f);
        Vector3 topOfRamp = ramp.transform.TransformPoint(new Vector3(0f, 0.5f, -0.38f));
        var roller = WorldPhysicsProp.CreateFitted("Test Log", null, Matrix4x4.TRS(topOfRamp + new Vector3(-3f, 1f, 0f), Quaternion.identity, Vector3.one), trunk, EnvironmentalPropKind.WoodLog);
        Physics.SyncTransforms();
        var span = new Bounds(roller.GetComponentInChildren<Collider>().bounds.center, Vector3.zero);
        foreach (var c in roller.GetComponentsInChildren<Collider>()) span.Encapsulate(c.bounds);
        roller.transform.rotation = Quaternion.Euler(24f, 0f, 0f) * (span.size.x > span.size.z ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f));     // across the slope
        Physics.SyncTransforms();
        log.AppendLine("      test log is " + trunk.parts[0].mesh.name + " " + span.size.ToString("F2"));
        var field = UnityEngine.Object.FindAnyObjectByType<RiverStones>();
        var pebble = WorldPhysicsProp.CreateStone(null, Matrix4x4.TRS(topOfRamp + new Vector3(4f, 0.4f, 0f), Quaternion.identity, Vector3.one * 0.3f), field.meshes[3], 0.3f * 0.3f * 0.3f * 0.2f);
        roller.gameObject.SendMessage("ActivateSimulation"); pebble.gameObject.SendMessage("ActivateSimulation");
        roller.Body.AddTorque(new Vector3(2f, 0f, 0f), ForceMode.VelocityChange);
        pebble.Body.AddForce(new Vector3(0f, 0f, 2.5f), ForceMode.VelocityChange);
        yield return Pause(1f); while (pausing()) yield return null;
        Vector3 from = roller.transform.position; float turned = 0f, stoneTurned = 0f; t = Time.time;
        while (Time.time < t + 2.5f) { turned += roller.Body.angularVelocity.magnitude * Time.deltaTime; stoneTurned += pebble.Body.angularVelocity.magnitude * Time.deltaTime; yield return null; }
        float gone = Vector3.Distance(roller.transform.position, from);
        Check("log rolls downhill", gone > 0.8f && turned > gone * 0.8f, F(gone) + " m while turning " + F(turned * Mathf.Rad2Deg) + " degrees, " + F(roller.Body.mass) + " kg");
        Check("stone tumbles", stoneTurned > 0.6f, F(stoneTurned * Mathf.Rad2Deg) + " degrees, " + F(pebble.Body.mass) + " kg");
        UnityEngine.Object.Destroy(ramp); UnityEngine.Object.Destroy(roller.gameObject); UnityEngine.Object.Destroy(pebble.gameObject);

        // ---- walking into a stone moves it, walking into a boulder does not
        var from2 = spot + new Vector3(6f, 0f, 0f);
        Put(new Vector3(from2.x, HillTerrain.SurfaceAt(from2.x, from2.z) + 0.1f, from2.z));
        yield return Pause(0.6f); while (pausing()) yield return null;
        var ahead = player.transform.forward; ahead.y = 0f; ahead.Normalize();
        WorldPhysicsProp Lay(float distance, float s)
        {
            var q = player.transform.position + ahead * distance;
            return WorldPhysicsProp.CreateStone(null, Matrix4x4.TRS(new Vector3(q.x, HillTerrain.SurfaceAt(q.x, q.z) + s * 0.17f, q.z), Quaternion.identity, Vector3.one * s), field.meshes[7], s * s * s * 0.2f);
        }
        // Six times: a stone caught under a foot once in a while flew twenty metres.
        Vector3 start0, before; float least = 1e9f, most = 0f, fastest = 0f, weight = 0f; var each = "";
        for (int round = 0; round < 6; round++)
        {
            Put(new Vector3(from2.x, HillTerrain.SurfaceAt(from2.x, from2.z) + 0.1f, from2.z)); yield return Pause(0.4f); while (pausing()) yield return null;
            start0 = player.transform.position; var place = start0 + ahead * (1.05f + 0.07f * round);
            var cobble = WorldPhysicsProp.CreateStone(null, Matrix4x4.TRS(new Vector3(place.x, HillTerrain.SurfaceAt(place.x, place.z) + 0.24f, place.z), Quaternion.Euler(0f, round * 35f, 0f), new Vector3(0.28f, 1.1f, 0.28f)), field.meshes[7], 0.28f * 0.28f * 1.1f * 0.2f);
            before = cobble.transform.position; weight = cobble.Body.mass;
            Hold(Key.W); yield return Pause(2f); while (pausing()) { fastest = Mathf.Max(fastest, cobble.Body.linearVelocity.magnitude); yield return null; } Hold();
            yield return Pause(1.2f); while (pausing()) yield return null;
            float shoved = Flat(cobble.transform.position, before); least = Mathf.Min(least, shoved); most = Mathf.Max(most, shoved); each += F(shoved) + " ";
            UnityEngine.Object.Destroy(cobble.gameObject);
        }
        Check("walking into a stone moves it", least > 0.1f && most < 5f && fastest < 4f, each + "m, fastest " + F(fastest) + " m/s, " + F(weight) + " kg");
        start0 = player.transform.position;
        var boulder = Lay(1.6f, 1.6f); before = boulder.transform.position;
        Hold(Key.W); yield return Pause(2f); while (pausing()) yield return null; Hold();
        Check("a boulder stays put", Flat(boulder.transform.position, before) < 0.02f, F(Flat(boulder.transform.position, before)) + " m, player walked " + F(Flat(player.transform.position, start0)) + " m, " + F(boulder.Body.mass) + " kg");
        UnityEngine.Object.Destroy(boulder.gameObject);

        // ---- the stones of the river have weight when someone is near, and lie still
        Put(new Vector3(24f, HillTerrain.SurfaceAt(24f, 10.5f) + 0.1f, 10.5f));
        yield return Pause(2.5f); while (pausing()) yield return null;
        int awake = 0; string who = ""; foreach (var p in UnityEngine.Object.FindObjectsByType<WorldPhysicsProp>()) if (p.name == "Loose Stone" && !p.Body.isKinematic && p.Body.linearVelocity.magnitude > 0.05f && !(p.transform.lossyScale.x < 0.09f && Flat(p.transform.position, player.transform.position) < 0.6f)) { awake++;      // a pebble under the walker's own sole is meant to roll
                who += " | " + p.transform.position.ToString("F2") + " size " + p.transform.lossyScale.x.ToString("F2") + " speed " + p.Body.linearVelocity.ToString("F2") + " land " + HillTerrain.SurfaceAt(p.transform.position.x, p.transform.position.z).ToString("F2") + " edge " + Waterways.Edge(p.transform.position.x, p.transform.position.z).ToString("F2") + " touches " + string.Join(",", Physics.OverlapSphere(p.transform.position, p.transform.lossyScale.x * 0.6f).Select(c => c.name + "/" + (c.transform.parent != null ? c.transform.parent.name : ""))); }
        Check("river stones are solid and still", field.LooseCount > 3 && awake == 0, field.LooseCount + " with weight of " + field.StoneCount + " around, " + awake + " moving" + who);

        // ---- walking over gravel shifts the pebbles underfoot, a little
        field.Fastest = 0f; int shifted = field.Shifted, marks = LamarioTouch.Drawn; a = player.transform.position;
        Hold(Key.W); yield return Pause(3.5f); while (pausing()) yield return null; Hold();
        Check("pebbles give way underfoot", field.Shifted - shifted > 3 && field.Fastest < 6f, (field.Shifted - shifted) + " stones shifted over " + F(Flat(player.transform.position, a)) + " m, fastest " + F(field.Fastest) + " m/s, " + LamarioFoot.All.Count + " feet");
        Check("feet leave marks", LamarioTouch.Drawn - marks > 50, (LamarioTouch.Drawn - marks) + " marks");

        // ---- leaves: a calm day keeps nearly all, a storm tears some off; they land, and feet kick them up
        var standing = new System.Collections.Generic.List<FarForest.Standing>(); Vector3 wood0 = Vector3.zero;
        for (int i = 0; i < 4000 && wood0 == Vector3.zero; i++)
        {
            float r = Mathf.Sqrt(i) * 5f, q = i * 2.39996f, x = Mathf.Cos(q) * r, z = Mathf.Sin(q) * r;
            if (LamarioWorldData.Cover(x, z) < 0.8f || Waterways.Edge(x, z) < 12f || HillTerrain.RockAt(x, z) < 12f || HillTerrain.NormalAt(x, z).y < 0.96f) continue;
            standing.Clear(); FarForest.Near(new Vector3(x, 0f, z), 25f, standing); if (standing.Count < 6) continue;
            wood0 = new Vector3(x, HillTerrain.SurfaceAt(x, z) + 0.2f, z);
        }
        weather.SetWeather(LamarioWeatherDirector.WeatherPreset.Clear, 0f); Put(wood0);
        yield return Pause(4f); while (pausing()) yield return null;
        var litter = LamarioLeaves.Instance; int torn = litter.Torn, kicked = litter.Kicked;
        yield return Pause(5f); while (pausing()) yield return null;
        int calm = litter.Torn - torn;
        Hold(Key.W); yield return Pause(3f); while (pausing()) yield return null; Hold();
        Check("leaves lie on the forest floor", litter.Lying > 200, litter.Lying + " lying around the walker");
        Check("feet kick leaves up", litter.Kicked - kicked > 10, (litter.Kicked - kicked) + " kicked in 3 s of walking");
        weather.SetWeather(LamarioWeatherDirector.WeatherPreset.Thunderstorm, 0f); torn = litter.Torn;
        yield return Pause(12f); while (pausing()) yield return null;
        int stormy = litter.Torn - torn;
        Check("wind tears leaves off", stormy > calm * 2 && stormy > 15, calm + " in 5 calm seconds, " + stormy + " in 12 stormy ones, " + litter.Flying + " in the air, " + standing.Count + " trees");
        var drips = weather.GetComponent<LamarioDrips>();
        Check("wet trees drip", drips != null && drips.Landed > 50, (drips != null ? drips.Landed : 0) + " drops landed");
        weather.SetWeather(LamarioWeatherDirector.WeatherPreset.Clear, 0f);
        yield return Pause(9f); while (pausing()) yield return null;
        Check("leaves come down", litter.Flying < stormy + 10, litter.Flying + " still flying, " + litter.Lying + " lying");

        // ---- log and stone in a lake
        var lake = DeepWater(1.5f, 0.05f);
        Waterways.Surface(lake.x, lake.y, out float level, out _, out _);
        Put(new Vector3(lake.x + 3f, level + 0.5f, lake.y));
        var wood = WorldPhysicsProp.CreateLogProxy(null, Matrix4x4.Translate(new Vector3(lake.x, level + 1f, lake.y)), new Bounds(Vector3.zero, new Vector3(2.4f, 0.4f, 0.4f)));
        wood.gameObject.SendMessage("ActivateSimulation");
        var sunk = WorldPhysicsProp.CreateRockProxy(null, Matrix4x4.Translate(new Vector3(lake.x - 2.5f, level + 1f, lake.y)), new Bounds(Vector3.zero, Vector3.one * 0.4f));
        sunk.gameObject.SendMessage("ActivateSimulation");
        yield return Pause(9f); while (pausing()) yield return null;
        float under = (level - (wood.transform.position.y - 0.2f)) / 0.4f;
        Check("log floats", under > 0.45f && under < 0.9f, F(under * 100f) + "% under water (wood: about 68%), " + F(wood.Body.mass) + " kg, moving " + F(wood.Body.linearVelocity.magnitude) + " m/s");
        Check("stone sinks", sunk.transform.position.y < level - 1f, F(level - sunk.transform.position.y) + " m under");
        float eyes = player.transform.position.y + 1.68f - level;
        Check("swimming", eyes > -0.15f && eyes < 0.8f, "eyes " + F(eyes) + " m above the water" + State());
        Hold(Key.W); a = player.transform.position; t = Time.time;
        yield return Pause(2f); while (pausing()) yield return null;
        Hold();
        pace = Flat(player.transform.position, a) / (Time.time - t);
        Check("swimming pace", pace > 0.2f && pace < 1.6f, F(pace) + " m/s" + State());

        // ---- placed boulders and logs exist as solid things and rest quietly
        int moving = 0, resting = 0;
        foreach (var p in UnityEngine.Object.FindObjectsByType<WorldPhysicsProp>())
        {
            if (p.name == "Loose Stone" || p == stone || p == wood || p == sunk || p.Body == null) continue;
            if (!p.Body.isKinematic && p.Body.linearVelocity.magnitude > 0.5f) moving++; else resting++;
        }
        Check("scenery rests", moving == 0, resting + " resting, " + moving + " moving by themselves");
    }

    // Small timer, because a plain iterator cannot wait inside another one.
    static float until;
    static object Pause(float seconds) { until = Time.time + seconds; return null; }
    static bool pausing() { return Time.time < until; }
}
