using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Creates the serialized weather rig and procedural sky material in GrassScene.</summary>
public static class LamarioWeatherSetup
{
    const string ScenePath = "Assets/Scenes/GrassScene.unity";
    const string Folder = "Assets/Weather";
    const string MaterialPath = Folder + "/Materials/LamarioWeatherSky.mat";
    const string PreviewSkyPath = "Assets/Meadow/Materials/Sky.mat";

    [MenuItem("Tools/Weather/Install Dynamic Weather")]
    static void Install()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(ScenePath);
        var report = new StringBuilder();
        Apply(scene, report);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new System.Exception("Could not save the weather scene.");
        AssetDatabase.SaveAssets();
        Debug.Log(report.ToString());
    }

    public static void Apply(Scene scene, StringBuilder report)
    {
        EnsureFolder(Folder);
        EnsureFolder(Folder + "/Materials");
        var shader = Shader.Find("Lamario/WeatherSky");
        if (shader == null) throw new System.Exception("Lamario/WeatherSky did not compile.");

        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            material = new Material(shader) { name = "LamarioWeatherSky" };
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        material.shader = shader;
        material.SetColor("_DayZenith", new Color(0.10f, 0.32f, 0.62f, 1f));
        material.SetColor("_DayHorizon", new Color(0.67f, 0.78f, 0.88f, 1f));
        material.SetColor("_NightZenith", new Color(0.006f, 0.012f, 0.045f, 1f));
        material.SetColor("_NightHorizon", new Color(0.055f, 0.075f, 0.12f, 1f));
        material.SetColor("_CloudColor", new Color(0.92f, 0.95f, 1f, 1f));
        material.SetFloat("_Daylight", 0.82f);
        material.SetFloat("_SunElevation", 0.48f);
        material.SetFloat("_CloudCoverage", 0.28f);
        material.SetFloat("_Storm", 0f);
        material.SetFloat("_LightningFlash", 0f);
        material.SetFloat("_WindSpeed", 2f);
        EditorUtility.SetDirty(material);
        // Keep the established, colored sky in the editor. The dynamic weather sky is applied
        // by LamarioWeatherDirector only while playing, then restored when Play mode ends.
        var previewSky = AssetDatabase.LoadAssetAtPath<Material>(PreviewSkyPath);
        if (previewSky != null) RenderSettings.skybox = previewSky;
        else RenderSettings.skybox = material;

        LamarioWeatherDirector director = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            var found = root.GetComponentsInChildren<LamarioWeatherDirector>(true);
            if (found.Length == 0) continue;
            for (int i = 0; i < found.Length; i++)
            {
                if (director == null) director = found[i];
                else if (director != found[i]) Object.DestroyImmediate(found[i].gameObject);
            }
        }
        if (director == null)
        {
            var rig = new GameObject("Lamario Dynamic Weather");
            SceneManager.MoveGameObjectToScene(rig, scene);
            director = rig.AddComponent<LamarioWeatherDirector>();
        }
        director.skyboxMaterial = material;
        director.initialWeather = LamarioWeatherDirector.WeatherPreset.LightRain;
        director.automaticWeather = true;
        director.weatherTransitionSeconds = 35f;
        director.runDayNightCycle = true;
        director.fullDaySeconds = 1800f;
        director.runTides = true;
        director.tideRangeMetres = 0.65f;
        director.tideCycleSeconds = 930f;
        EditorUtility.SetDirty(director);

        FrameMeadowView(scene);
        report.AppendLine("Weather rig: procedural day/night sky, smooth weather transitions, rain and collision splashes, wet ground and vegetation, wind, lightning, thunder, and a semidiurnal ocean tide.");
    }

    static void FrameMeadowView(Scene scene)
    {
        if (Application.isBatchMode) return;
        var ground = scene.GetRootGameObjects().FirstOrDefault(root => root.name == "Ground");
        if (ground == null) return;
        var view = SceneView.lastActiveSceneView;
        if (view == null) view = EditorWindow.GetWindow<SceneView>();
        if (view == null) return;
        Selection.activeGameObject = ground;
        var renderer = ground.GetComponent<Renderer>();
        view.pivot = renderer != null ? renderer.bounds.center : new Vector3(0f, 1f, 0f);
        view.rotation = Quaternion.Euler(32f, -38f, 0f);
        view.size = 58f;
        view.Repaint();
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
