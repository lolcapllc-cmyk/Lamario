using System; using System.IO; using System.Collections.Generic; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine;
/// <summary>Films a body walking through plants and a branch, then a gust and rain, seen by a camera beside it: the things a still photograph of the world cannot show.</summary>
[InitializeOnLoad]
public static class LamarioWalkFilm
{
    static LamarioWalkFilm() { if (SessionState.GetBool("LamarioFilm", false)) EditorApplication.update += Tick; }
    static string Arg(string n, string d) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : d; }
    public static void Run() { EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); SessionState.SetBool("LamarioFilm", true); EditorApplication.update += Tick; EditorApplication.EnterPlaymode(); }
    static int step, last = -1, scene; static Camera cam; static RenderTexture rt; static GameObject body; static Vector3 at, along; static List<Vector3[]> scenes = new List<Vector3[]>(); static float began; static readonly StringBuilder log = new StringBuilder(); static int torn, landed;
    static LamarioWeatherDirector sky;
    static void Tick()
    {
        if (!EditorApplication.isPlaying || Time.frameCount < 5 || Time.frameCount == last) return; last = Time.frameCount;
        try { Step(); } catch (Exception e) { Debug.LogException(e); End(1); }
    }
    static void End(int code) { SessionState.SetBool("LamarioFilm", false); EditorApplication.update -= Tick; File.WriteAllText("Logs/Film/report.txt", log.ToString()); EditorApplication.Exit(code); }
    static Vector3 G(float x, float z) { return new Vector3(x, GroundSurface.Sample(x, z, out _), z); }
    static void Step()
    {
        if (cam == null)
        {
            Directory.CreateDirectory("Logs/Film"); Application.runInBackground = true; Time.captureFramerate = 30; cam = Camera.main;
            var player = UnityEngine.Object.FindAnyObjectByType<SimplePlayer>(); body = player.gameObject; player.enabled = false; cam.transform.SetParent(null, true);
            foreach (var cc in body.GetComponents<CharacterController>()) cc.enabled = true;
            rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); cam.targetTexture = rt; cam.fieldOfView = 55f;
            sky = UnityEngine.Object.FindAnyObjectByType<LamarioWeatherDirector>(); sky.automaticWeather = false; sky.runDayNightCycle = false; sky.SetTimeOfDay(11f); sky.SetWeather(LamarioWeatherDirector.WeatherPreset.Clear, 0.01f);
            // tall grass and ferns; then past the low branches of a free-standing tree
            scenes.Add(new[] { G(-434f, 336f), Vector3.right });
            var near = new List<FarForest.Standing>(); FarForest.Near(new Vector3(0f, 0f, -20f), 60f, near); var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>();
            foreach (var t in near) { var k = forest.species[t.kind]; if (!k.name.StartsWith("Hornbeam_B") || k.tall) continue; var f = (Vector3)t.root.GetColumn(3); scenes.Add(new[] { G(f.x + 2.3f, f.z - 1.5f), Vector3.forward }); break; }
            var shape = GameObject.CreatePrimitive(PrimitiveType.Capsule); UnityEngine.Object.DestroyImmediate(shape.GetComponent<Collider>()); shape.transform.SetParent(body.transform, false); shape.transform.localScale = new Vector3(0.38f, 0.88f, 0.3f); shape.transform.localPosition = Vector3.up * 0.95f;
            Place();
        }
        step++;
        bool walk = scene < scenes.Count;
        if (walk)
        {
            float s = (step - 60) / 30f;                                                  // two seconds to settle, then two of walking at 1.3 m/s
            if (s > 0f && s < 2.2f) { var p = at + along * (1.3f * s); p.y = G(p.x, p.z).y; body.transform.position = p + Vector3.up * Lift(); }
            if (step >= 60 && (step - 60) % 22 == 0) Save("walk" + scene + "_" + ((step - 60) / 22).ToString("00"));
            if (step > 60 + 22 * 5) { scene++; Place(); }
            return;
        }
        int kind = scene - scenes.Count;                                                  // 0 calm, 1 storm, 2 rain just after
        if (step == 1) { sky.SetWeather(kind == 0 ? LamarioWeatherDirector.WeatherPreset.Clear : kind == 1 ? LamarioWeatherDirector.WeatherPreset.Thunderstorm : LamarioWeatherDirector.WeatherPreset.HeavyRain, 0.01f); torn = LamarioLeaves.Instance.Torn; }
        if (step == 150) { torn = LamarioLeaves.Instance.Torn; var d = UnityEngine.Object.FindAnyObjectByType<LamarioDrips>(); landed = d != null ? d.Landed : 0; }
        if (step == 300) { var d = UnityEngine.Object.FindAnyObjectByType<LamarioDrips>(); log.AppendLine("weather " + kind + ": in 5 s " + (LamarioLeaves.Instance.Torn - torn) + " leaves let go, " + LamarioLeaves.Instance.Flying + " in the air, " + LamarioLeaves.Instance.Lying + " lying, " + ((d != null ? d.Landed : 0) - landed) + " drips landed"); }
        if (step % 100 == 0) log.AppendLine("   " + kind + "/" + step + ": " + LamarioLeaves.Instance.InSight(cam, 15f));
        if (step == 270 || step == 285 || step == 300) Save("air" + kind + "_" + step);
        if (step > 300) { scene++; if (scene - scenes.Count > 2) { End(0); return; } Place(); }
    }
    static float Lift() { var c = body.GetComponent<CharacterController>(); return c != null ? c.height * 0.5f - c.center.y : 1f; }
    static void Place()
    {
        step = 0; Vector3 eye, look;
        if (scene < scenes.Count) { at = scenes[scene][0]; along = scenes[scene][1]; var side = Vector3.Cross(Vector3.up, along); var mid = at + along * 1.4f; float away = scene == 0 ? -2.6f : 4.5f; eye = G(mid.x + side.x * away, mid.z + side.z * away) + Vector3.up * 1.6f; look = mid + Vector3.up * (scene == 0 ? 0.3f : 1.3f); }
        else { at = G(171f, -49f); eye = at + Vector3.up * 1.62f; look = G(177f, -54f) + Vector3.up * 2.2f; }
        body.transform.position = at + Vector3.up * Lift(); cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
    }
    static void Save(string n)
    {
        RenderTexture.active = rt; var i = new Texture2D(1280, 720, TextureFormat.RGB24, false); i.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); RenderTexture.active = null; File.WriteAllBytes("Logs/Film/" + n + ".jpg", i.EncodeToJPG(92)); UnityEngine.Object.DestroyImmediate(i);
    }
}
