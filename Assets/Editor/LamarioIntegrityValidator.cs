using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Non-destructive validator for Project Lamario integrity.
/// Checks GrassScene.unity and prefabs in Assets/Forest, Assets/Meadow, Assets/Grass, and Assets/Weather
/// for missing scripts, missing materials/shaders, null serialized fields on core components,
/// and PhysicsPrefabSetup expectations.
/// </summary>
public static class LamarioIntegrityValidator
{
    private const string ReportPath = "Logs/IntegrityReport.txt";
    private const string TargetScenePath = "Assets/Scenes/GrassScene.unity";

    private static readonly string[] CoreComponentTypes =
    {
        "GrassField", "FarForest", "HillScatter", "Waterways", "LamarioWeatherDirector"
    };

    private static readonly string[] PrefabSearchFolders =
    {
        "Assets/Forest", "Assets/Meadow", "Assets/Grass", "Assets/Weather"
    };

    [MenuItem("Tools/Lamario/Validate Project Integrity")]
    public static void Validate()
    {
        var report = new StringBuilder();
        var counts = new IssueCounts();

        report.AppendLine("=== LAMARIO INTEGRITY REPORT ===");
        report.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        report.AppendLine($"Unity Version: {Application.unityVersion}");
        report.AppendLine("================================");
        report.AppendLine();

        ValidateScene(report, counts);
        ValidatePrefabs(report, counts);

        report.AppendLine("=== SUMMARY ===");
        report.AppendLine($"Missing Scripts:    {counts.MissingScripts}");
        report.AppendLine($"Missing Materials:  {counts.MissingMaterials}");
        report.AppendLine($"Missing Shaders:    {counts.MissingShaders}");
        report.AppendLine($"Null Core Fields:   {counts.NullCoreFields}");
        report.AppendLine($"Missing Physics:    {counts.MissingPhysics}");
        report.AppendLine($"Total Issues:       {counts.Total}");

        WriteReport(report.ToString(), counts);
    }

    /// <summary>
    /// Batchmode entry point: -executeMethod LamarioIntegrityValidator.RunBatch
    /// </summary>
    public static void RunBatch()
    {
        Validate();
    }

    private static void ValidateScene(StringBuilder report, IssueCounts counts)
    {
        report.AppendLine("[SCENE VALIDATION]");

        string scenePath = TargetScenePath;
        if (!File.Exists(scenePath))
        {
            string[] sceneGuids = AssetDatabase.FindAssets("GrassScene t:Scene");
            if (sceneGuids.Length == 0)
            {
                report.AppendLine("[-] Error: GrassScene.unity not found in project.");
                report.AppendLine();
                return;
            }
            scenePath = AssetDatabase.GUIDToAssetPath(sceneGuids[0]);
        }

        report.AppendLine($"[+] Checking Scene: {scenePath}");

        Scene existingScene = SceneManager.GetSceneByPath(scenePath);
        bool wasAlreadyLoaded = existingScene.IsValid() && existingScene.isLoaded;
        bool openedSingle = false;

        Scene scene = wasAlreadyLoaded
            ? existingScene
            : (SceneManager.sceneCount == 0
                ? OpenSceneSafe(scenePath, OpenSceneMode.Single, out openedSingle)
                : EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive));

        try
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                report.AppendLine($"[-] Error: Failed to load scene {scenePath}.");
                return;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                CheckGameObjectRecursive(root, report, counts, contextPath: string.Empty, checkPhysics: false);
            }
        }
        finally
        {
            if (!wasAlreadyLoaded && !openedSingle && scene.IsValid() && scene.isLoaded && SceneManager.sceneCount > 1)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        report.AppendLine();
    }

    private static Scene OpenSceneSafe(string scenePath, OpenSceneMode mode, out bool openedSingle)
    {
        openedSingle = mode == OpenSceneMode.Single;
        return EditorSceneManager.OpenScene(scenePath, mode);
    }

    private static void ValidatePrefabs(StringBuilder report, IssueCounts counts)
    {
        report.AppendLine("[PREFAB VALIDATION]");

        foreach (string folder in PrefabSearchFolders)
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                report.AppendLine($"[-] Warning: Folder not found: {folder}");
                continue;
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            report.AppendLine($"[+] Scanning {guids.Length} prefabs in {folder}...");

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                bool isForestPhysicsFolder =
                    path.StartsWith("Assets/Forest/Prefabs/", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("Assets/Forest/Pack2/Prefabs/", StringComparison.OrdinalIgnoreCase);

                GameObject prefabRoot = PrefabUtility.LoadPrefabContents(path);
                if (prefabRoot == null)
                {
                    report.AppendLine($"[-] Warning: Could not load prefab: {path}");
                    continue;
                }

                try
                {
                    CheckGameObjectRecursive(prefabRoot, report, counts, path, checkPhysics: isForestPhysicsFolder);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(prefabRoot);
                }
            }
        }

        report.AppendLine();
    }

    private static void CheckGameObjectRecursive(
        GameObject go,
        StringBuilder report,
        IssueCounts counts,
        string contextPath,
        bool checkPhysics)
    {
        if (go == null) return;

        string context = string.IsNullOrEmpty(contextPath)
            ? $"Scene Object: {go.name}"
            : $"Prefab: {contextPath} ({go.name})";

        Component[] components = go.GetComponents<Component>();
        foreach (Component comp in components)
        {
            if (comp == null)
            {
                counts.MissingScripts++;
                report.AppendLine($"[!] MISSING SCRIPT: {context}");
                continue;
            }

            string typeName = comp.GetType().Name;
            if (Array.IndexOf(CoreComponentTypes, typeName) >= 0)
            {
                CheckCoreComponentFields(comp, context, report, counts);
            }

            if (comp is Renderer renderer)
            {
                CheckMaterials(renderer, context, report, counts);
            }
        }

        // PhysicsPrefabSetup only configures the root of prefabs in Assets/Forest/Prefabs and Assets/Forest/Pack2/Prefabs.
        if (checkPhysics && go.transform.parent == null)
        {
            CheckPhysicsExpectations(go, context, report, counts);
        }

        foreach (Transform child in go.transform)
        {
            CheckGameObjectRecursive(child.gameObject, report, counts, contextPath, checkPhysics: false);
        }
    }

    private static void CheckCoreComponentFields(Component comp, string context, StringBuilder report, IssueCounts counts)
    {
        using (var so = new SerializedObject(comp))
        {
            SerializedProperty prop = so.GetIterator();
            while (prop.NextVisible(true))
            {
                if (prop.propertyType == SerializedPropertyType.ObjectReference &&
                    prop.objectReferenceValue == null &&
                    !prop.name.StartsWith("m_", StringComparison.Ordinal))
                {
                    counts.NullCoreFields++;
                    report.AppendLine($"[!] NULL FIELD: [{comp.GetType().Name}] -> '{prop.propertyPath}' in {context}");
                }
            }
        }
    }

    private static void CheckMaterials(Renderer renderer, string context, StringBuilder report, IssueCounts counts)
    {
        Material[] mats = renderer.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
        {
            Material mat = mats[i];
            if (mat == null)
            {
                counts.MissingMaterials++;
                report.AppendLine($"[!] MISSING MATERIAL: Slot {i} on {context}");
            }
            else if (mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader")
            {
                counts.MissingShaders++;
                report.AppendLine($"[!] MISSING SHADER: Material '{mat.name}' on {context}");
            }
        }
    }

    private static void CheckPhysicsExpectations(GameObject go, string context, StringBuilder report, IssueCounts counts)
    {
        string lower = go.name.ToLowerInvariant();

        bool log = lower.StartsWith("log", StringComparison.Ordinal);
        bool debris = lower.StartsWith("stick", StringComparison.Ordinal);
        bool rock = lower.StartsWith("rock", StringComparison.Ordinal) || lower.Contains("stone");
        bool stump = lower.Contains("stump") || lower.Contains("brick") || lower.Contains("rubble");
        bool tree = lower.Contains("tree");
        bool foliage = lower.Contains("fern") || lower.Contains("buttercup") || lower.Contains("mushroom") ||
                       lower.Contains("cistus") || lower.Contains("shrub") || lower.Contains("bush");

        if (log || rock || debris)
        {
            if (go.GetComponent<Collider>() == null)
            {
                counts.MissingPhysics++;
                report.AppendLine($"[!] MISSING PHYSICS: Collider expected on {context}");
            }
            if (go.GetComponent<Rigidbody>() == null)
            {
                counts.MissingPhysics++;
                report.AppendLine($"[!] MISSING PHYSICS: Rigidbody expected on {context}");
            }
            if (!HasComponentByName(go, "WorldPhysicsProp"))
            {
                counts.MissingPhysics++;
                report.AppendLine($"[!] MISSING PHYSICS: WorldPhysicsProp expected on {context}");
            }
        }
        else if (stump || tree)
        {
            if (go.GetComponent<Collider>() == null)
            {
                counts.MissingPhysics++;
                report.AppendLine($"[!] MISSING PHYSICS: Collider expected on {context}");
            }
        }

        if (foliage && !HasComponentByName(go, "ReactiveVegetation"))
        {
            counts.MissingPhysics++;
            report.AppendLine($"[!] MISSING PHYSICS: ReactiveVegetation expected on {context}");
        }
    }

    private static bool HasComponentByName(GameObject go, string typeName)
    {
        foreach (MonoBehaviour mb in go.GetComponents<MonoBehaviour>())
        {
            if (mb != null && mb.GetType().Name == typeName)
            {
                return true;
            }
        }
        return false;
    }

    private static void WriteReport(string content, IssueCounts counts)
    {
        string dir = Path.GetDirectoryName(ReportPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(ReportPath, content, Encoding.UTF8);
        Debug.Log($"Lamario Integrity Report generated at {ReportPath} (Total Issues: {counts.Total}).");
    }

    private sealed class IssueCounts
    {
        public int MissingScripts;
        public int MissingMaterials;
        public int MissingShaders;
        public int NullCoreFields;
        public int MissingPhysics;
        public int Total => MissingScripts + MissingMaterials + MissingShaders + NullCoreFields + MissingPhysics;
    }
}
