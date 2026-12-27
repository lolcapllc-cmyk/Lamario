```csharp
// FILE: Assets/Editor/LamarioIntegrityValidator.cs
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

/// <summary>
/// LAM-001: Non-destructive validator for Project Integrity.
/// Checks for missing scripts, missing materials/shaders, null core component fields, and physics expectations.
/// </summary>
public static class LamarioIntegrityValidator
{
    private const string REPORT_PATH = "Logs/IntegrityReport.txt";
    private static readonly string[] CORE_COMPONENT_TYPES = 
    { 
        "GrassField", "FarForest", "HillScatter", "Waterways", "LamarioWeatherDirector" 
    };

    private static readonly string[] PREFAB_SEARCH_PATHS = 
    { 
        "Assets/Forest", "Assets/Meadow", "Assets/Grass", "Assets/Weather" 
    };

    [MenuItem("Tools > Lamario > Validate Project Integrity")]
    public static void Validate()
    {
        StringBuilder report = new StringBuilder();
        report.AppendLine($"=== LAMARIO INTEGRITY REPORT ===");
        report.AppendLine($"Timestamp: {DateTime.Now}");
        report.AppendLine($"Unity Version: {Application.unityVersion}");
        report.AppendLine("================================\n");

        // 1. Validate GrassScene
        ValidateScene(report);

        // 2. Validate Prefabs in specific directories
        ValidatePrefabs(report);

        // 3. Write Report
        WriteReport(report.ToString());
    }

    /// <summary>
    /// Supports batchmode execution: -executeMethod LamarioIntegrityValidator.RunBatch
    /// </summary>
    public static void RunBatch()
    {
        Validate();
    }

    private static void ValidateScene(StringBuilder report)
    {
        report.AppendLine("[SCENE VALIDATION]");
        string[] sceneGuids = AssetDatabase.FindAssets("GrassScene t:Scene");
        
        if (sceneGuids.Length == 0)
        {
            report.AppendLine("[-] Error: GrassScene.unity not found in project.");
            return;
        }

        string scenePath = AssetDatabase.GUIDToAssetPath(sceneGuids[0]);
        report.AppendLine($"[+] Checking Scene: {scenePath}");

        // Open scene additively to avoid destroying current work, but we won't save.
        // Note: In batchmode, this is safe. In Editor, it's read-only as we don't call Save.
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        
        GameObject[] allObjects = scene.GetRootGameObjects();
        foreach (var root in allObjects)
        {
            CheckGameObjectRecursive(root, report);
        }

        // Unload the scene to keep editor clean
        EditorSceneManager.CloseScene(scene, true);
        report.AppendLine("");
    }

    private static void ValidatePrefabs(StringBuilder report)
    {
        report.AppendLine("[PREFAB VALIDATION]");
        foreach (string folder in PREFAB_SEARCH_PATHS)
        {
            if (!Directory.Exists(Path.Combine(Application.dataPath.Replace("Assets", ""), folder.Replace("Assets", ""))))
            {
                report.AppendLine($"[-] Warning: Folder not found: {folder}");
                continue;
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            report.AppendLine($"[+] Scanning {guids.Length} prefabs in {folder}...");

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject prefabRoot = PrefabUtility.LoadPrefabContents(path);
                
                if (prefabRoot != null)
                {
                    CheckGameObjectRecursive(prefabRoot, report, path);
                    PrefabUtility.UnloadPrefabContents(prefabRoot);
                }
            }
        }
        report.AppendLine("");
    }

    private static void CheckGameObjectRecursive(GameObject go, StringBuilder report, string contextPath = "")
    {
        if (go == null) return;

        string context = string.IsNullOrEmpty(contextPath) ? $"Scene Object: {go.name}" : $"Prefab: {contextPath} ({go.name})";

        // 1. Check for Missing Scripts
        Component[] components = go.GetComponents<Component>();
        foreach (var comp in components)
        {
            if (comp == null)
            {
                report.AppendLine($"[!] MISSING SCRIPT: {context}");
                continue;
            }

            // 2. Check Core Component Null Fields
            string typeName = comp.GetType().Name;
            if (Array.Exists(CORE_COMPONENT_TYPES, t => t == typeName))
            {
                CheckCoreComponentFields(comp, context, report);
            }

            // 3. Check Materials/Shaders
            CheckMaterials(comp, context, report);
        }

        // 4. Check Physics Expectations
        CheckPhysicsExpectations(go, context, report);

        // Recurse
        foreach (Transform child in go.transform)
        {
            CheckGameObjectRecursive(child.gameObject, report, contextPath);
        }
    }

    private static void CheckCoreComponentFields(Component comp, string context, StringBuilder report)
    {
        SerializedObject so = new SerializedObject(comp);
        SerializedProperty prop = so.GetIterator();

        while (prop.NextVisible(true))
        {
            // We only care about Object references that are null
            if (prop.propertyType == SerializedPropertyType.ObjectReference && prop.objectReferenceValue == null)
            {
                // Ignore internal Unity properties (usually start with m_)
                if (!prop.name.StartsWith("m_"))
                {
                    report.AppendLine($"[!] NULL FIELD: [{comp.GetType().Name}] -> '{prop.name}' in {context}");
                }
            }
        }
    }

    private static void CheckMaterials(Component comp, string context, StringBuilder report)
    {
        if (comp is Renderer renderer)
        {
            Material[] mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null)
                {
                    report.AppendLine($"[!] MISSING MATERIAL: Slot {i} on {context}");
                }
                else if (mats[i].shader == null)
                {
                    report.AppendLine($"[!] MISSING SHADER: Material '{mats[i].name}' on {context}");
                }
            }
        }
    }

    private static void CheckPhysicsExpectations(GameObject go, string context, StringBuilder report)
    {
        string name = go.name.ToLowerInvariant();

        // Logic based on PhysicsPrefabSetup.cs requirements
        bool isLogOrDebris = name.Contains("log") || name.Contains("stick") || name.Contains("debris") || name.Contains("rubble");
        bool isRock = name.Contains("rock") || name.Contains("stone");
        bool isTreeOrStump = name.Contains("tree") || name.Contains("stump");
        bool isFoliage = name.Contains("fern") || name.Contains("buttercup") || name.Contains("mushroom") || 
                         name.Contains("cistus") || name.Contains("shrub") || name.Contains("bush");

        if (isLogOrDebris || isRock)
        {
            if (go.GetComponent<Rigidbody>() == null)
                report.AppendLine($"[!] MISSING PHYSICS: Rigidbody expected on {context}");
            
            if (go.GetComponent<Collider>() == null)
                report.AppendLine($"[!] MISSING PHYSICS: Collider expected on {context}");

            // Check for WorldPhysicsProp (using name check to avoid hard dependency errors)
            bool hasPhysicsProp = false;
            foreach (var m in go.GetComponents<MonoBehaviour>())
            {
                if (m != null && m.GetType().Name == "WorldPhysicsProp")
                {
                    hasPhysicsProp = true;
                    break;
                }
            }
            if (!hasPhysicsProp)
                report.AppendLine($"[!] MISSING PHYSICS: WorldPhysicsProp expected on {context}");
        }
        else if (isTreeOrStump)
        {
            if (go.GetComponent<Collider>() == null)
                report.AppendLine($"[!] MISSING PHYSICS: Collider expected on {context}");
        }
        else if (isFoliage)
        {
            bool hasReactiveVeg = false;
            foreach (var m in go.GetComponents<MonoBehaviour>())
            {
                if (m != null && m.GetType().Name == "ReactiveVegetation")
                {
                    hasReactiveVeg = true;
                    break;
                }
            }
            if (!hasReactiveVeg)
                report.AppendLine($"[!] MISSING PHYSICS: ReactiveVegetation expected on {context}");
        }
    }

    private static void WriteReport(string content)
    {
        string dir = Path.GetDirectoryName(REPORT_PATH);
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(REPORT_PATH, content);
        Debug.Log($"<color=cyan>Lamario Integrity Report generated at: {REPORT_PATH}</color>");
    }
}
```
