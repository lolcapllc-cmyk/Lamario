using UnityEditor;
using UnityEngine;

/// <summary>Visible, player-free controls for inspecting the weather system in the editor and in Play mode.</summary>
public sealed class LamarioWeatherPreviewWindow : EditorWindow
{
    const string SkyPath = "Assets/Weather/Materials/LamarioWeatherSky.mat";
    const string CameraPoseKey = "Lamario.WeatherPreview.CameraPose";
    const string CameraPoseValidKey = "Lamario.WeatherPreview.CameraPoseValid";

    [System.Serializable]
    struct CameraPose { public Vector3 position; public Quaternion rotation; public float fieldOfView; }

    Material editPreview;
    PreviewRenderUtility skyPreview;
    bool previewingSky;
    Vector2 scroll;

    [MenuItem("Tools/Weather/Weather Preview Controller")]
    static void Open()
    {
        var window = GetWindow<LamarioWeatherPreviewWindow>();
        window.titleContent = new GUIContent("Weather Preview");
        window.minSize = new Vector2(330f, 360f);
        window.Show();
    }

    void OnEnable()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.update += RepaintWhilePlaying;
    }

    void OnDisable()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.update -= RepaintWhilePlaying;
        RestoreEditSky(false);
        DestroyPreviewMaterial();
    }

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("Lamario Weather", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Inspect sky presets in the isolated preview panel, or enter Play mode to see full weather over the meadow. No player is created or controlled.", MessageType.Info);

        if (EditorApplication.isPlaying) DrawPlayControls();
        else DrawEditControls();

        EditorGUILayout.EndScrollView();
    }

    void DrawEditControls()
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Isolated sky preview", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Sky presets render in this panel through a preview-only camera. They do not change the scene sky, ambient colors, reflections, or terrain. Full rain, fog, and wet-ground behavior runs in Play mode.", MessageType.None);

        if (!previewingSky)
        {
            if (GUILayout.Button("Open Isolated Sky Preview", GUILayout.Height(30))) BeginEditSkyPreview();
        }
        else
        {
            if (GUILayout.Button("Close Isolated Sky Preview", GUILayout.Height(26))) RestoreEditSky(true);
            DrawSkyPreviewTexture();
        }

        DrawPresetGrid(PreviewPreset);
        if (GUILayout.Button("Frame Meadow in Scene View")) FrameMeadow();

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("Player-free runtime preview", EditorStyles.boldLabel);
        if (GUILayout.Button("Start Player-Free Play Preview", GUILayout.Height(34))) StartPlayerFreePreview();
        EditorGUILayout.HelpBox("Play mode places the existing Main Camera above the meadow so rain, lightning, and the landscape are visible. Stop Play mode to return to the scene.", MessageType.None);
    }

    void DrawPlayControls()
    {
        var director = Object.FindAnyObjectByType<LamarioWeatherDirector>();
        if (director == null)
        {
            EditorGUILayout.HelpBox("No LamarioWeatherDirector is loaded in the playing scene. Run Tools > Weather > Install Dynamic Weather, then start this preview again.", MessageType.Warning);
            if (GUILayout.Button("Stop Play Preview")) EditorApplication.isPlaying = false;
            return;
        }

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Runtime weather", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Current preset", director.CurrentPreset.ToString());
        EditorGUILayout.LabelField("Ground wetness", director.Wetness.ToString("P0"));

        DrawPresetGrid(preset =>
        {
            director.automaticWeather = false;
            director.SetWeather(preset, 2f);
        });

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Strike Lightning")) director.StrikeLightning();
        if (GUILayout.Button(director.automaticWeather ? "Disable Auto Weather" : "Enable Auto Weather"))
            director.automaticWeather = !director.automaticWeather;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(4);
        int hourLabel = Mathf.FloorToInt(director.timeOfDay) % 24;
        int minuteLabel = Mathf.RoundToInt(Mathf.Repeat(director.timeOfDay, 1f) * 60f) % 60;
        EditorGUILayout.LabelField("Time of day", hourLabel.ToString("00") + ":" + minuteLabel.ToString("00"));
        float hour = GUILayout.HorizontalSlider(director.timeOfDay, 0f, 24f);
        if (!Mathf.Approximately(hour, director.timeOfDay)) director.SetTimeOfDay(hour);
        if (GUILayout.Button("Frame Meadow Camera")) PositionPreviewCamera();

        EditorGUILayout.Space(10);
        if (GUILayout.Button("Stop Play Preview", GUILayout.Height(30))) EditorApplication.isPlaying = false;
    }

    void DrawPresetGrid(System.Action<LamarioWeatherDirector.WeatherPreset> choose)
    {
        var presets = (LamarioWeatherDirector.WeatherPreset[])System.Enum.GetValues(typeof(LamarioWeatherDirector.WeatherPreset));
        for (int i = 0; i < presets.Length; i += 2)
        {
            EditorGUILayout.BeginHorizontal();
            DrawPresetButton(presets[i], choose);
            if (i + 1 < presets.Length) DrawPresetButton(presets[i + 1], choose);
            EditorGUILayout.EndHorizontal();
        }
    }

    void DrawPresetButton(LamarioWeatherDirector.WeatherPreset preset, System.Action<LamarioWeatherDirector.WeatherPreset> choose)
    {
        if (GUILayout.Button(preset.ToString(), GUILayout.Height(25))) choose(preset);
    }

    void BeginEditSkyPreview()
    {
        var source = AssetDatabase.LoadAssetAtPath<Material>(SkyPath);
        if (source == null)
        {
            EditorUtility.DisplayDialog("Weather sky missing", "Run Tools > Weather > Install Dynamic Weather to create the procedural sky material.", "OK");
            return;
        }
        editPreview = new Material(source) { name = "Lamario Weather Sky (Editor Preview)", hideFlags = HideFlags.HideAndDontSave };
        previewingSky = true;
        EnsureSkyPreviewCamera();
        ApplySkyPreview(LamarioWeatherDirector.WeatherPreset.Clear);
        Repaint();
    }

    void PreviewPreset(LamarioWeatherDirector.WeatherPreset preset)
    {
        if (!previewingSky) BeginEditSkyPreview();
        if (editPreview == null) return;
        ApplySkyPreview(preset);
        Repaint();
    }

    void EnsureSkyPreviewCamera()
    {
        if (skyPreview == null) skyPreview = new PreviewRenderUtility();
        var camera = skyPreview.camera;
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 10000f;
        camera.fieldOfView = 70f;
        camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var skybox = camera.GetComponent<Skybox>();
        if (skybox == null) skybox = camera.gameObject.AddComponent<Skybox>();
        skybox.material = editPreview;
    }

    void DrawSkyPreviewTexture()
    {
        if (skyPreview == null || editPreview == null) return;
        Rect rect = GUILayoutUtility.GetRect(100f, 150f, GUILayout.ExpandWidth(true));
        Texture image = null;
        skyPreview.BeginPreview(rect, GUIStyle.none);
        try { skyPreview.Render(allowScriptableRenderPipeline: true, updatefov: false); }
        finally { image = skyPreview.EndPreview(); }
        if (image != null) GUI.DrawTexture(rect, image, ScaleMode.StretchToFill, false);
    }

    void ApplySkyPreview(LamarioWeatherDirector.WeatherPreset preset)
    {
        if (editPreview == null) return;
        float clouds = 0.20f, storm = 0f, light = 0.86f, elevation = 0.42f;
        Color zenith = new Color(0.10f, 0.32f, 0.62f, 1f);
        Color horizon = new Color(0.67f, 0.78f, 0.88f, 1f);
        Color cloud = new Color(0.92f, 0.95f, 1f, 1f);
        switch (preset)
        {
            case LamarioWeatherDirector.WeatherPreset.Overcast:
                clouds = 0.84f; storm = 0.22f; light = 0.72f;
                zenith = new Color(0.28f, 0.34f, 0.40f); horizon = new Color(0.52f, 0.59f, 0.65f); cloud = new Color(0.66f, 0.71f, 0.77f); break;
            case LamarioWeatherDirector.WeatherPreset.LightRain:
                clouds = 0.81f; storm = 0.18f; light = 0.73f;
                zenith = new Color(0.19f, 0.25f, 0.33f); horizon = new Color(0.47f, 0.55f, 0.63f); cloud = new Color(0.64f, 0.70f, 0.77f); break;
            case LamarioWeatherDirector.WeatherPreset.HeavyRain:
                clouds = 0.95f; storm = 0.62f; light = 0.58f;
                zenith = new Color(0.10f, 0.13f, 0.19f); horizon = new Color(0.30f, 0.36f, 0.45f); cloud = new Color(0.49f, 0.55f, 0.64f); break;
            case LamarioWeatherDirector.WeatherPreset.Thunderstorm:
                clouds = 1f; storm = 0.95f; light = 0.43f; elevation = 0.10f;
                zenith = new Color(0.055f, 0.07f, 0.11f); horizon = new Color(0.20f, 0.24f, 0.32f); cloud = new Color(0.36f, 0.41f, 0.51f); break;
            case LamarioWeatherDirector.WeatherPreset.Fog:
                clouds = 0.74f; storm = 0.10f; light = 0.80f;
                zenith = new Color(0.52f, 0.57f, 0.62f); horizon = new Color(0.67f, 0.72f, 0.76f); cloud = new Color(0.76f, 0.80f, 0.84f); break;
        }
        editPreview.SetColor("_DayZenith", zenith);
        editPreview.SetColor("_DayHorizon", horizon);
        editPreview.SetColor("_CloudColor", cloud);
        editPreview.SetFloat("_CloudCoverage", clouds);
        editPreview.SetFloat("_Storm", storm);
        editPreview.SetFloat("_Daylight", light);
        editPreview.SetFloat("_SunElevation", elevation);
        editPreview.SetFloat("_LightningFlash", 0f);
        editPreview.SetVector("_WindDirection", new Vector4(0.8f, 0.6f, 0f, 0f));
        editPreview.SetFloat("_WindSpeed", preset == LamarioWeatherDirector.WeatherPreset.Thunderstorm ? 13f : 3f);
    }

    void RestoreEditSky(bool repaint)
    {
        if (!previewingSky && skyPreview == null && editPreview == null) return;
        previewingSky = false;
        if (skyPreview != null)
        {
            skyPreview.Cleanup();
            skyPreview = null;
        }
        DestroyPreviewMaterial();
        if (repaint) Repaint();
    }

    void DestroyPreviewMaterial()
    {
        if (editPreview != null) DestroyImmediate(editPreview);
        editPreview = null;
    }

    void FrameMeadow()
    {
        var ground = GameObject.Find("Ground");
        if (ground != null) Selection.activeGameObject = ground;
        var view = SceneView.lastActiveSceneView;
        if (view == null) view = GetWindow<SceneView>();
        var renderer = ground != null ? ground.GetComponent<Renderer>() : null;
        view.pivot = renderer != null ? renderer.bounds.center : new Vector3(0f, 1f, 0f);
        view.rotation = Quaternion.Euler(32f, -38f, 0f);
        view.size = 58f;
        view.Repaint();
    }

    void StartPlayerFreePreview()
    {
        if (Object.FindAnyObjectByType<LamarioWeatherDirector>() == null)
        {
            EditorUtility.DisplayDialog("Weather rig missing", "Run Tools > Weather > Install Dynamic Weather first, then start the player-free preview.", "OK");
            return;
        }
        SaveCameraPose();
        EditorPrefs.SetBool(CameraPoseValidKey, true);
        EditorApplication.isPlaying = true;
    }

    void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode)
            EditorApplication.delayCall += PositionPreviewCamera;
        else if (state == PlayModeStateChange.EnteredEditMode)
        {
            RestoreEditSky(true);
            DestroyPreviewMaterial();
            if (EditorPrefs.GetBool(CameraPoseValidKey, false))
            {
                RestoreCameraPose();
                EditorPrefs.DeleteKey(CameraPoseValidKey);
            }
        }
        Repaint();
    }

    static void RepaintWhilePlaying()
    {
        var window = GetWindow<LamarioWeatherPreviewWindow>(false);
        if (window != null && (EditorApplication.isPlaying || window.previewingSky)) window.Repaint();
    }

    static Camera FindPreviewCamera()
    {
        if (Camera.main != null) return Camera.main;
        var cameras = Object.FindObjectsByType<Camera>();
        if (cameras.Length > 0) return cameras[0];
        var go = new GameObject("Weather Preview Camera (Temporary)");
        go.tag = "MainCamera";
        var camera = go.AddComponent<Camera>();
        go.AddComponent<AudioListener>();
        return camera;
    }

    static void PositionPreviewCamera()
    {
        var camera = FindPreviewCamera();
        if (camera == null) return;
        camera.transform.position = new Vector3(0f, 13f, -23f);
        camera.transform.rotation = Quaternion.Euler(24f, 0f, 0f);
        camera.fieldOfView = 58f;
    }

    static void SaveCameraPose()
    {
        Camera camera = Camera.main;
        if (camera == null) return;
        var pose = new CameraPose { position = camera.transform.position, rotation = camera.transform.rotation, fieldOfView = camera.fieldOfView };
        EditorPrefs.SetString(CameraPoseKey, JsonUtility.ToJson(pose));
    }

    static void RestoreCameraPose()
    {
        Camera camera = Camera.main;
        if (camera == null) return;
        string json = EditorPrefs.GetString(CameraPoseKey, string.Empty);
        if (string.IsNullOrEmpty(json)) return;
        var pose = JsonUtility.FromJson<CameraPose>(json);
        camera.transform.SetPositionAndRotation(pose.position, pose.rotation);
        if (pose.fieldOfView > 0f) camera.fieldOfView = pose.fieldOfView;
    }
}
