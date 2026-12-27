using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Imports the Carpinus (hornbeam) tree and the 4K log, then scatters them through the forest.
// Called from MeadowBuild.PlantLarge, so it runs as part of Tools > Grass > Build Meadow.
public static class ForestExtras
{
    const string Source = @"D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)";
    const string Root = "Assets/Forest";
    const string Models = Root + "/Models";
    const string Tex = Root + "/Textures";
    const string Mats = Root + "/Materials";
    const string Prefabs = Root + "/Prefabs";
    const float TreeHeight = 15f;

    public class Result
    {
        public List<Vector2> trees = new List<Vector2>();
        public long treeTris;
        public long logTris;
        public int logs;
    }

    class Built
    {
        public string prefab;
        public long tris;
        public float height;
    }

    static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();

    public static Result Build(Transform parent, System.Random random, StringBuilder report, long treeBudget)
    {
        var result = new Result();
        Cache.Clear();
        float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);
        try
        {
            foreach (var folder in new[] { Models, Tex, Mats, Prefabs }) Directory.CreateDirectory(folder);
            CopyFiles();

            EditorUtility.DisplayProgressBar("Forest", "Building tree", 0.3f);
            var tree = BuildTree(report);
            EditorUtility.DisplayProgressBar("Forest", "Building logs", 0.6f);
            var logs = BuildLogs(report);
            EditorUtility.DisplayProgressBar("Forest", "Planting forest", 0.9f);

            // Jittered grid across the whole area, shuffled so a tight triangle budget
            // thins the trees evenly instead of leaving one end bare.
            // Dense forest first, then a sparser band of trees out to the mountains.
            var inner = new List<Vector2>();
            for (float gx = -38f; gx <= 38f; gx += 5f)
                for (float gz = -38f; gz <= 38f; gz += 5f)
                    inner.Add(new Vector2(gx + Range(-1.8f, 1.8f), gz + Range(-1.8f, 1.8f)));
            var outer = new List<Vector2>();
            for (float gx = -100f; gx <= 100f; gx += 9f)
                for (float gz = -100f; gz <= 100f; gz += 9f)
                    if (Mathf.Abs(gx) > 40f || Mathf.Abs(gz) > 40f)
                        outer.Add(new Vector2(gx + Range(-3f, 3f), gz + Range(-3f, 3f)));
            var cells = inner.OrderBy(c => random.Next()).Concat(outer.OrderBy(c => random.Next())).ToList();

            var treePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(tree.prefab);
            foreach (var c in cells)
            {
                if (Vector2.Distance(c, new Vector2(0f, -30f)) < 5f) continue; // keep the camera clear
                if (result.treeTris + tree.tris > treeBudget) break;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(treePrefab);
                go.transform.SetParent(parent);
                go.transform.position = new Vector3(c.x, -0.02f, c.y);
                go.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
                float s = Range(0.8f, 1.25f);
                go.transform.localScale = Vector3.Scale(go.transform.localScale,
                    new Vector3(s * Range(0.92f, 1.08f), s * Range(0.9f, 1.12f), s * Range(0.92f, 1.08f)));
                result.trees.Add(c);
                result.treeTris += tree.tris;
            }

            // A few logs only: two near the camera, the rest scattered.
            for (int i = 0; i < 200 && result.logs < 8; i++)
            {
                var p = result.logs < 2
                    ? new Vector2(Range(-9f, 9f), Range(-27f, -6f))
                    : new Vector2(Range(-34f, 34f), Range(-34f, 34f));
                if (Vector2.Distance(p, new Vector2(0f, -30f)) < 2.5f) continue;
                if (result.trees.Any(t => Vector2.Distance(t, p) < 1.6f)) continue;
                var built = logs[random.Next(logs.Count)];
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(built.prefab));
                go.transform.SetParent(parent);
                go.transform.position = new Vector3(p.x, -0.04f, p.y);
                go.transform.rotation = Quaternion.Euler(Range(-3f, 3f), Range(0f, 360f), Range(-3f, 3f));
                go.transform.localScale *= Range(0.7f, 1.3f);
                result.logs++;
                result.logTris += built.tris;
            }
        }
        catch (Exception e)
        {
            report.AppendLine("FOREST FAILED: " + e);
            Debug.LogException(e);
        }
        return result;
    }

    static void Copy(string from, string to)
    {
        if (!File.Exists(from)) throw new FileNotFoundException("Missing source file: " + from);
        if (!File.Exists(to)) File.Copy(from, to);
    }

    static void CopyFiles()
    {
        EditorUtility.DisplayProgressBar("Forest", "Copying files", 0.05f);
        string treeDir = Path.Combine(Source, "Realistic Trees");
        string mapDir = Path.Combine(Source, "Map");
        string logDir = Path.Combine(Source, "4k wood log");

        Copy(Path.Combine(treeDir, "New_Tree_Carpinus_Betulus_Broadleaf vray.FBX"), Models + "/Carpinus_Tree.fbx");
        foreach (var file in Directory.GetFiles(mapDir, "*.jpeg"))
            if (!file.EndsWith("_Gloss.jpeg", StringComparison.OrdinalIgnoreCase))
                Copy(file, Tex + "/" + Path.GetFileName(file));

        Copy(Path.Combine(logDir, "log.fbx"), Models + "/Log.fbx");
        foreach (var name in new[] { "log_4K_basecolor.png", "log_4k_normal.png", "log_4k_ao.png" })
            Copy(Path.Combine(logDir, name), Tex + "/" + name);

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }

    static GameObject LoadModel(string path)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(path);
        if (importer == null) throw new Exception("Model did not import: " + path);
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.indexFormat = ModelImporterIndexFormat.UInt32;
        importer.SaveAndReimport();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (model == null) throw new Exception("Could not load model: " + path);
        return model;
    }

    static List<MeshRenderer> Renderers(GameObject root)
    {
        return root.GetComponentsInChildren<MeshRenderer>(true)
            .Where(r => r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null).ToList();
    }

    static Bounds BoundsOf(List<MeshRenderer> list)
    {
        var bounds = list[0].bounds;
        foreach (var r in list) bounds.Encapsulate(r.bounds);
        return bounds;
    }

    static Built MakePrefab(string name, List<MeshRenderer> list, Func<string, Material> material,
                            Vector3 origin, float scale, Bounds bounds, string path)
    {
        var holder = new GameObject(name);
        long tris = 0;
        foreach (var renderer in list)
        {
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            var slots = renderer.sharedMaterials;
            var materials = new Material[mesh.subMeshCount];
            for (int s = 0; s < materials.Length; s++)
            {
                var slot = slots.Length == 0 ? null : slots[Mathf.Min(s, slots.Length - 1)];
                materials[s] = material(slot != null ? slot.name : "");
                tris += (long)mesh.GetIndexCount(s) / 3;
            }
            var t = renderer.transform;
            var child = new GameObject(t.name);
            child.transform.SetParent(holder.transform, false);
            child.transform.localPosition = t.position - origin;
            child.transform.localRotation = t.rotation;
            child.transform.localScale = t.lossyScale;
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterials = materials;
        }
        holder.transform.localScale = Vector3.one * scale;
        PhysicsPrefabSetup.Configure(holder, name);
        PrefabUtility.SaveAsPrefabAsset(holder, path);
        UnityEngine.Object.DestroyImmediate(holder);
        return new Built { prefab = path, tris = tris, height = (bounds.max.y - origin.y) * scale };
    }

    // ---------------------------------------------------------------- tree

    static string TreeKey(string slotName)
    {
        string n = slotName.ToLowerInvariant();
        if (n.Contains("broadleaf_trunk")) return "Carpinus_Betulus_Broadleaf_Trunk";
        if (n.Contains("broadleaf_cap")) return "Carpinus_Betulus_Broadleaf_Cap";
        if (n.Contains("broadleaf_leaf")) return "Carpinus_Betulus_Broadleaf_Leaf";
        if (n.Contains("leaf")) return "Carpinus_Betulus_LeafA";
        if (n.Contains("cap")) return "Carpinus_Betulus_Cap";
        return "Carpinus_Betulus_Trunk";
    }

    static Material TreeMaterial(string key)
    {
        if (Cache.TryGetValue(key, out var cached)) return cached;
        string stem = Tex + "/" + key;
        string albedo = stem + ".jpeg";
        if (!File.Exists(albedo)) throw new Exception("No colour texture: " + albedo);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new Exception("URP Lit shader not found.");

        string path = Mats + "/" + key + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }

        bool leaf = key.Contains("Leaf");
        bool cutout = File.Exists(stem + "_Opacity.jpeg");
        Texture2D main = cutout
            ? MeadowBuild.Import(MeadowBuild.Merge(albedo, stem + "_Opacity.jpeg", Tex + "/" + key + "_Cutout.png"), false, true)
            : MeadowBuild.Import(albedo, false, false);
        material.SetTexture("_BaseMap", main);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", leaf ? 0.18f : 0.1f);

        if (File.Exists(stem + "_Normal.jpeg"))
        {
            material.SetTexture("_BumpMap", MeadowBuild.Import(stem + "_Normal.jpeg", true, false));
            material.EnableKeyword("_NORMALMAP");
        }
        if (cutout)
        {
            material.SetFloat("_AlphaClip", 1f);
            material.SetFloat("_Cutoff", 0.35f);
            material.SetFloat("_AlphaToMask", 1f);
            material.EnableKeyword("_ALPHATEST_ON");
            material.SetOverrideTag("RenderType", "TransparentCutout");
            material.renderQueue = (int)RenderQueue.AlphaTest;
        }
        material.SetFloat("_Cull", leaf ? (float)CullMode.Off : (float)CullMode.Back);
        material.doubleSidedGI = leaf;

        // Sunlight glowing through the leaves.
        if (leaf && File.Exists(stem + "_SubsurfaceColor.jpeg"))
        {
            material.SetTexture("_EmissionMap", MeadowBuild.Import(stem + "_SubsurfaceColor.jpeg", false, false));
            material.SetColor("_EmissionColor", new Color(0.16f, 0.15f, 0.05f));
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
        }
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        Cache[key] = material;
        return material;
    }

    static Built BuildTree(StringBuilder report)
    {
        var temp = UnityEngine.Object.Instantiate(LoadModel(Models + "/Carpinus_Tree.fbx"));
        temp.transform.position = Vector3.zero;
        try
        {
            var list = Renderers(temp);
            if (list.Count == 0) throw new Exception("No meshes in the tree model.");
            var bounds = BoundsOf(list);
            var pivot = list[0].transform.position;
            bool usable = pivot.x >= bounds.min.x && pivot.x <= bounds.max.x && pivot.z >= bounds.min.z &&
                          pivot.z <= bounds.max.z && pivot.y >= bounds.min.y - 0.01f &&
                          pivot.y <= bounds.min.y + bounds.size.y * 0.3f;
            var origin = usable ? pivot : new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            float height = bounds.max.y - origin.y;
            float scale = TreeHeight / Mathf.Max(height, 0.0001f);
            var built = MakePrefab("Carpinus_Tree", list, slot => TreeMaterial(TreeKey(slot)), origin, scale, bounds,
                                   Prefabs + "/Carpinus_Tree.prefab");
            report.AppendLine("Carpinus tree: meshes=" + list.Count + " rawHeight=" + height.ToString("F2") +
                              " scale=" + scale.ToString("F4") + " tris=" + built.tris + " height=" + built.height.ToString("F1"));
            foreach (var r in list)
                foreach (var m in r.sharedMaterials)
                {
                    string slot = m != null ? m.name : "";
                    report.AppendLine("  '" + slot + "' -> " + TreeKey(slot));
                }
            return built;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(temp);
        }
    }

    // ---------------------------------------------------------------- logs

    static Texture2D Linear(string path)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null) throw new Exception("Texture did not import: " + path);
        importer.sRGBTexture = false;
        importer.maxTextureSize = 2048;
        importer.anisoLevel = 4;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material LogMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new Exception("URP Lit shader not found.");
        string path = Mats + "/Log.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetTexture("_BaseMap", MeadowBuild.Import(Tex + "/log_4K_basecolor.png", false, false));
        material.SetColor("_BaseColor", Color.white);
        material.SetTexture("_BumpMap", MeadowBuild.Import(Tex + "/log_4k_normal.png", true, false));
        material.EnableKeyword("_NORMALMAP");
        material.SetTexture("_OcclusionMap", Linear(Tex + "/log_4k_ao.png"));
        material.EnableKeyword("_OCCLUSIONMAP");
        material.SetFloat("_Smoothness", 0.12f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static List<Built> BuildLogs(StringBuilder report)
    {
        var temp = UnityEngine.Object.Instantiate(LoadModel(Models + "/Log.fbx"));
        temp.transform.position = Vector3.zero;
        var result = new List<Built>();
        try
        {
            var list = Renderers(temp);
            if (list.Count == 0) throw new Exception("No meshes in the log model.");
            var material = LogMaterial();

            // A file with a few separate meshes gives one prefab each; otherwise it is one piece.
            var groups = list.Count > 1 && list.Count <= 6
                ? list.Select(r => new List<MeshRenderer> { r }).ToList()
                : new List<List<MeshRenderer>> { list };
            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                var bounds = BoundsOf(group);
                var origin = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                float longest = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                float target = groups.Count > 1 ? 1.5f : 2.6f;
                float scale = target / Mathf.Max(longest, 0.0001f);
                var built = MakePrefab("Log_" + i, group, slot => material, origin, scale, bounds,
                                       Prefabs + "/Log_" + i + ".prefab");
                result.Add(built);
                report.AppendLine("Log " + i + ": meshes=" + group.Count + " size=" + bounds.size.ToString("F2") +
                                  " scale=" + scale.ToString("F4") + " tris=" + built.tris +
                                  (bounds.size.y > Mathf.Max(bounds.size.x, bounds.size.z) * 1.3f ? " (WARNING: looks upright)" : ""));
            }
            return result;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(temp);
        }
    }
}
