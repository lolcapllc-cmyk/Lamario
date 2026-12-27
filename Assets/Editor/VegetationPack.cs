using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Imports everything from "FILES FOR VEGETATION (FOR CLAUDE)" that the project did not have yet:
//   mossy forest rock, Stone_10, two tree stumps (low-poly versions), the meadow buttercup,
//   and the Terra Scans models (mushroom, stick, autumn leaf, ammonite, fern, rock,
//   mossy brick, sand dollar, snowy stump, log).
// Builds URP materials and prefabs in Assets/Forest/Pack2, adds them to the hand-placed meadow and
// adds scatter layers to the HillScatter woodland floor.
// Run from Tools > Forest > Add Vegetation Pack.
// MeadowBuild.PlantLarge and ForestHills.SetupScatter also call into this, so Tools > Grass > Build Meadow
// keeps the vegetation.
public static class VegetationPack
{
    const string Source = @"D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)";
    const string Root = "Assets/Forest/Pack2";
    const string Models = Root + "/Models";
    const string Tex = Root + "/Textures";
    const string Mats = Root + "/Materials";
    const string Prefabs = Root + "/Prefabs";
    const string ScenePath = "Assets/Scenes/GrassScene.unity";
    const string ReportPath = "Logs/VegetationPackReport.txt";
    const string LayerPrefix = "pack2 ";
    const float Lower = 0.04f; // HillScatter sinks every instance by this much; prefabs allow for it

    class Item
    {
        public string name;
        public string fbx;
        public string albedo, opacity, normal, rough, ao; // paths relative to Source, null if the model has none
        public bool cutout;       // plant or leaf: alpha clip and two-sided
        public bool fitHeight;    // scale by height; otherwise by the longest side
        public float size;        // metres
        public float buried;      // metres below ground (negative = floating above it)
    }

    static string TerraPath(string category, string model, string file)
    {
        return Path.Combine("TerraScansFree_FBX", category, model, file);
    }

    static Item Terra(string category, string model, float size, bool fitHeight, float buried,
                      string colorExt = "jpg", bool cutout = false)
    {
        return new Item
        {
            name = model,
            fbx = TerraPath(category, model, model + ".fbx"),
            albedo = TerraPath(category, model, Path.Combine("textures", model + "_BaseColor." + colorExt)),
            normal = TerraPath(category, model, Path.Combine("textures", model + "_Normal.png")),
            rough = TerraPath(category, model, Path.Combine("textures", model + "_Roughness.png")),
            cutout = cutout,
            fitHeight = fitHeight,
            size = size,
            buried = buried
        };
    }

    static List<Item> Items()
    {
        var list = new List<Item>();

        string rocks = "Rocks";
        list.Add(new Item
        {
            name = "Rock_MossyForest",
            fbx = Path.Combine(rocks, "rock_forest_mossy_single_a.fbx"),
            albedo = Path.Combine(rocks, "rock_forest_mossy_single_a_albedo.png"),
            ao = Path.Combine(rocks, "rock_forest_mossy_single_a_ao.png"),
            normal = Path.Combine(rocks, "rock_forest_mossy_single_a_normal.png"),
            rough = Path.Combine(rocks, "rock_forest_mossy_single_a_roughness.png"),
            size = 1.5f,
            buried = 0.12f
        });
        list.Add(new Item
        {
            name = "Rock_Stone10",
            fbx = Path.Combine(rocks, "Stone_10.FBX"),
            albedo = Path.Combine(rocks, "Stone_10_A.tga"),
            normal = Path.Combine(rocks, "Stone_10_N.tga"),
            size = 1.2f,
            buried = 0.1f
        });

        // Only the low-poly stumps: the high-poly ones are about a million triangles each.
        string s6 = Path.Combine("Tree stumps and root clusters", "06_TreeStump");
        list.Add(new Item
        {
            name = "Stump_06",
            fbx = Path.Combine(s6, "06_TreeStumpLow.fbx"),
            albedo = Path.Combine(s6, "MaterialLow", "06_TreeStumpLow_Base_4k.jpg"),
            ao = Path.Combine(s6, "MaterialLow", "06_TreeStumpLow_AO_4k.jpg"),
            normal = Path.Combine(s6, "MaterialLow", "06_TreeStumpLow_Normal_4k.jpg"),
            size = 1.4f,
            buried = 0.05f
        });
        string s10 = Path.Combine("Tree stumps and root clusters", "10_TreeStump");
        list.Add(new Item
        {
            name = "Stump_10",
            fbx = Path.Combine(s10, "10_TreeStumpLow.fbx"),
            albedo = Path.Combine(s10, "MaterialLow", "10_TreeStump_Base_4k.jpg"),
            ao = Path.Combine(s10, "MaterialLow", "10_TreeStump_AO_4k.jpg"),
            normal = Path.Combine(s10, "MaterialLow", "10_TreeStump_Normal_4k.jpg"),
            size = 1.4f,
            buried = 0.05f
        });

        // The "alfa" map in this pack is the colour atlas; the opacity map is separate.
        string wf = Path.Combine("Wildflower", "textures");
        list.Add(new Item
        {
            name = "Buttercup",
            fbx = Path.Combine("Wildflower", "meadow_buttercup_A.fbx"),
            albedo = Path.Combine(wf, "meadow_buttercup_alfa_512x512.jpg"),
            opacity = Path.Combine(wf, "meadow_butercup_Opacity512x512.jpg"),
            normal = Path.Combine(wf, "meadow_butercup_Normal_OpenGL_512x512.jpg"),
            rough = Path.Combine(wf, "meadow_butercup_Roughness_512x512.jpg"),
            ao = Path.Combine(wf, "meadow_butercup_AmbientOcclusion_512x512.jpg"),
            cutout = true,
            fitHeight = true,
            size = 0.5f,
            buried = 0f
        });

        list.Add(Terra("Debris", "Mushroom_6", 0.12f, true, 0.01f));
        list.Add(Terra("Debris", "Stick_4", 0.9f, false, 0.01f));
        list.Add(Terra("Leafs", "Autumn_Leaf_5_B", 0.14f, false, -0.01f, "png", true));
        list.Add(Terra("Miscellaneous", "Ammonite", 0.12f, false, 0f));
        list.Add(Terra("Plants", "Fern_1", 0.7f, true, 0f, "png", true));
        list.Add(Terra("Rocks", "Rock_1", 1.2f, false, 0.1f));
        list.Add(Terra("Rubble", "Mossy_Brick", 0.5f, false, 0.05f));
        list.Add(Terra("Sea_Shells", "Sanddollar", 0.08f, false, 0f));
        list.Add(Terra("Tree_Stumps", "Broken_Snowy_Stump", 0.9f, true, 0.05f));
        list.Add(Terra("Tree_Trunks_Logs", "Log_6", 2.2f, false, 0.05f));
        return list;
    }

    static string ModelPath(Item it) { return Models + "/" + it.name + ".fbx"; }
    static string PrefabPath(string name) { return Prefabs + "/" + name + ".prefab"; }

    static string Dest(Item it, string role, string source)
    {
        return Tex + "/" + it.name + "_" + role + Path.GetExtension(source).ToLowerInvariant();
    }

    // ------------------------------------------------------------------ manual menu entry

    [MenuItem("Tools/Forest/Add Vegetation Pack")]
    static void Run()
    {
        var report = new StringBuilder();
        try
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                throw new Exception("Cancelled at the save scene prompt.");

            Directory.CreateDirectory("Backups");
            const string backup = "Backups/GrassScene_before_vegetationpack.unity";
            if (!File.Exists(backup))
            {
                File.Copy(ScenePath, backup);
                report.AppendLine("Backup of the scene: " + backup);
            }

            if (!Prepare(report, false)) throw new Exception("None of the new models could be imported.");

            var scene = EditorSceneManager.OpenScene(ScenePath);

            var plantsRoot = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Plants");
            if (plantsRoot == null)
            {
                plantsRoot = new GameObject("Plants");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(plantsRoot, scene);
            }
            var trees = plantsRoot.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("Carpinus_Tree"))
                .Select(t => new Vector2(t.position.x, t.position.z)).ToList();
            PlaceMeadowProps(plantsRoot.transform, new System.Random(21), report, trees);

            var scatter = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<HillScatter>(true)).FirstOrDefault();
            if (scatter == null)
            {
                report.AppendLine("No HillScatter in the scene yet. The woodland floor layers are added the next time " +
                                  "Tools > Grass > Build Meadow runs.");
            }
            else
            {
                var layers = (scatter.layers ?? new HillScatter.Layer[0])
                    .Where(l => l != null && !(l.name ?? "").StartsWith(LayerPrefix)).ToList();
                AddScatterLayers(layers, report);
                scatter.gameObject.SetActive(false);
                scatter.layers = layers.ToArray();
                scatter.gameObject.SetActive(true);
                EditorUtility.SetDirty(scatter);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Could not save the scene.");
            LamarioLook.Reapply();      // these builders know only the old materials
            AssetDatabase.SaveAssets();
            report.AppendLine("SUCCESS");
            Debug.Log("Vegetation pack added.");
        }
        catch (Exception e)
        {
            report.AppendLine("FAILED: " + e);
            Debug.LogException(e);
            try
            {
                // Throw away half-finished in-memory changes; the saved scene was not touched.
                if (File.Exists(ScenePath)) EditorSceneManager.OpenScene(ScenePath);
            }
            catch (Exception) { }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
        }
    }

    // ------------------------------------------------------------------ import

    static bool EnsurePrefabs(StringBuilder report)
    {
        return Prepare(report, false);
    }

    // Copies the files, builds materials and prefabs. Skipped when every prefab already exists, unless forced.
    static bool Prepare(StringBuilder report, bool force)
    {
        foreach (var folder in new[] { Models, Tex, Mats, Prefabs }) Directory.CreateDirectory(folder);
        var items = Items();
        if (!force && items.All(i => File.Exists(PrefabPath(i.name)))) return true;

        var staged = new List<Item>();
        for (int i = 0; i < items.Count; i++)
        {
            EditorUtility.DisplayProgressBar("Vegetation pack", "Copying " + items[i].name, 0.05f + 0.15f * i / items.Count);
            try
            {
                Stage(items[i]);
                staged.Add(items[i]);
            }
            catch (Exception e)
            {
                report.AppendLine("SKIPPED " + items[i].name + ": " + e.Message);
                Debug.LogWarning("Vegetation pack skipped " + items[i].name + ": " + e.Message);
            }
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        for (int i = 0; i < staged.Count; i++)
        {
            EditorUtility.DisplayProgressBar("Vegetation pack", "Building " + staged[i].name, 0.2f + 0.7f * i / staged.Count);
            try
            {
                BuildItem(staged[i], report);
            }
            catch (Exception e)
            {
                report.AppendLine("FAILED " + staged[i].name + ": " + e);
                Debug.LogException(e);
            }
        }
        AssetDatabase.SaveAssets();
        EditorUtility.ClearProgressBar();
        return items.Any(i => File.Exists(PrefabPath(i.name)));
    }

    static void Copy(string from, string to)
    {
        if (!File.Exists(from)) throw new FileNotFoundException("Missing source file: " + from);
        if (!File.Exists(to)) File.Copy(from, to);
    }

    static void Stage(Item it)
    {
        Copy(Path.Combine(Source, it.fbx), ModelPath(it));
        if (it.albedo != null) Copy(Path.Combine(Source, it.albedo), Dest(it, "Albedo", it.albedo));
        if (it.opacity != null) Copy(Path.Combine(Source, it.opacity), Dest(it, "Opacity", it.opacity));
        if (it.normal != null) Copy(Path.Combine(Source, it.normal), Dest(it, "Normal", it.normal));
        if (it.rough != null) Copy(Path.Combine(Source, it.rough), Dest(it, "Roughness", it.rough));
        if (it.ao != null) Copy(Path.Combine(Source, it.ao), Dest(it, "AO", it.ao));
    }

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

    // URP Lit wants smoothness in the alpha of the metallic map, so turn roughness into that.
    static string PackSmoothness(string roughPath, string output)
    {
        if (!File.Exists(output))
        {
            var rough = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            rough.LoadImage(File.ReadAllBytes(roughPath));
            int w = rough.width, h = rough.height;
            int f = Mathf.Max(1, Mathf.Max(w, h) / 2048);
            int ow = w / f, oh = h / f;
            var src = rough.GetPixels32();
            var dst = new Color32[ow * oh];
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                    dst[y * ow + x] = new Color32(0, 0, 0, (byte)(255 - src[y * f * w + x * f].r));
            var packed = new Texture2D(ow, oh, TextureFormat.RGBA32, false, true);
            packed.SetPixels32(dst);
            File.WriteAllBytes(output, packed.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(rough);
            UnityEngine.Object.DestroyImmediate(packed);
        }
        AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);
        return output;
    }

    static Material MakeMaterial(Item it)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new Exception("URP Lit shader not found.");
        string path = Mats + "/" + it.name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }

        string albedo = Dest(it, "Albedo", it.albedo);
        bool cutout = it.cutout || it.opacity != null;
        Texture2D main = it.opacity != null
            ? MeadowBuild.Import(MeadowBuild.Merge(albedo, Dest(it, "Opacity", it.opacity), Tex + "/" + it.name + "_Cutout.png"), false, true)
            : MeadowBuild.Import(albedo, false, it.cutout);
        material.SetTexture("_BaseMap", main);
        material.SetColor("_BaseColor", Color.white);

        if (it.normal != null)
        {
            material.SetTexture("_BumpMap", MeadowBuild.Import(Dest(it, "Normal", it.normal), true, false));
            material.EnableKeyword("_NORMALMAP");
        }
        if (it.ao != null)
        {
            material.SetTexture("_OcclusionMap", Linear(Dest(it, "AO", it.ao)));
            material.EnableKeyword("_OCCLUSIONMAP");
        }
        if (it.rough != null)
        {
            string packed = PackSmoothness(Dest(it, "Roughness", it.rough), Tex + "/" + it.name + "_Smoothness.png");
            material.SetTexture("_MetallicGlossMap", Linear(packed));
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0.7f);
        }
        else
        {
            material.SetFloat("_Smoothness", 0.12f);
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
        material.SetFloat("_Cull", cutout ? (float)CullMode.Off : (float)CullMode.Back);
        material.doubleSidedGI = cutout;
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static GameObject LoadModel(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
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

    static long MakePrefab(string name, List<MeshRenderer> list, Material material, Vector3 origin, float scale, string path)
    {
        var holder = new GameObject(name);
        long tris = 0;
        foreach (var renderer in list)
        {
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            var materials = new Material[mesh.subMeshCount];
            for (int s = 0; s < materials.Length; s++)
            {
                materials[s] = material;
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
        return tris;
    }

    static void BuildItem(Item it, StringBuilder report)
    {
        var material = MakeMaterial(it);
        var temp = UnityEngine.Object.Instantiate(LoadModel(ModelPath(it)));
        temp.transform.position = Vector3.zero;
        try
        {
            var list = Renderers(temp);
            if (list.Count == 0) throw new Exception("No meshes in the model.");
            var bounds = BoundsOf(list);
            float basis = it.fitHeight
                ? bounds.size.y
                : Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            float scale = it.size / Mathf.Max(basis, 0.0001f);
            // The bottom of the model ends up buried by "buried" metres once the instance is lowered by Lower.
            float embed = it.buried - Lower;
            var origin = new Vector3(bounds.center.x, bounds.min.y + embed / scale, bounds.center.z);
            long tris = MakePrefab(it.name, list, material, origin, scale, PrefabPath(it.name));
            bool flatItem = !it.fitHeight && bounds.size.y > Mathf.Max(bounds.size.x, bounds.size.z) * 1.3f;
            report.AppendLine(it.name + ": meshes=" + list.Count + " rawSize=" + bounds.size.ToString("F2") +
                              " scale=" + scale.ToString("F4") + " tris=" + tris +
                              (flatItem ? " (WARNING: looks upright, check how it lies)" : ""));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(temp);
        }
    }

    // ------------------------------------------------------------------ hills and woodland floor

    static GrassField.Plant PlantFromPrefab(string path, out long tris)
    {
        tris = 0;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) return null;
        var temp = UnityEngine.Object.Instantiate(prefab);
        temp.transform.position = Vector3.zero;
        temp.transform.rotation = Quaternion.identity;
        var parts = new List<GrassField.Part>();
        Bounds bounds = default;
        bool first = true;
        foreach (var renderer in temp.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            var mesh = filter.sharedMesh;
            var materials = renderer.sharedMaterials;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var material = materials[Mathf.Min(s, materials.Length - 1)];
                if (material == null) continue;
                parts.Add(new GrassField.Part { mesh = mesh, submesh = s, material = material, local = renderer.transform.localToWorldMatrix });
                tris += (long)mesh.GetIndexCount(s) / 3;
            }
            if (first) { bounds = renderer.bounds; first = false; }
            else bounds.Encapsulate(renderer.bounds);
        }
        UnityEngine.Object.DestroyImmediate(temp);
        if (parts.Count == 0) return null;
        return new GrassField.Plant { parts = parts.ToArray(), width = Mathf.Max(bounds.size.x, bounds.size.z) };
    }

    // Adds this pack's layers to the woodland floor. The snowy stump, ammonite and sand dollar do not fit a
    // green and autumn woodland, so they are imported as prefabs but not scattered.
    public static void AddScatterLayers(List<HillScatter.Layer> layers, StringBuilder report)
    {
        if (!EnsurePrefabs(report)) return;
        report.AppendLine("Vegetation pack woodland layers:");

        void Add(string name, string[] prefabs, float spacing, float chance, float min, float max,
                 float distance, float maxGround, bool patchy, bool upright)
        {
            var plants = new List<GrassField.Plant>();
            foreach (var prefab in prefabs)
            {
                string path = PrefabPath(prefab);
                if (!File.Exists(path)) continue;
                var plant = PlantFromPrefab(path, out long tris);
                if (plant == null) continue;
                plants.Add(plant);
                report.AppendLine("  " + prefab + ": tris=" + tris);
            }
            if (plants.Count == 0)
            {
                report.AppendLine("  layer " + name + " skipped, no models found");
                return;
            }
            layers.Add(new HillScatter.Layer
            {
                name = LayerPrefix + name, plants = plants.ToArray(), spacing = spacing, chance = chance,
                minScale = min, maxScale = max, drawDistance = distance, maxGround = maxGround,
                patchy = patchy, upright = upright,
                maxSlope = name == "fallen logs" ? 0.97f : name == "stumps" ? 0.95f :
                           name == "rubble" || name == "rocks" ? 0.95f : 0.82f,
                dynamicPhysics = name == "fallen logs" || name == "rocks",
                collisionProxies = name == "stumps" || name == "rubble"
            });
        }

        Add("buttercups", new[] { "Buttercup" }, 3f, 0.55f, 0.9f, 1.6f, 70f, 45f, true, true);
        Add("ferns", new[] { "Fern_1" }, 4.5f, 0.6f, 0.8f, 1.7f, 85f, 45f, true, true);
        Add("mushrooms", new[] { "Mushroom_6" }, 5f, 0.4f, 0.9f, 1.8f, 45f, 45f, true, true);
        Add("sticks", new[] { "Stick_4" }, 3.2f, 0.5f, 0.8f, 1.6f, 55f, 50f, false, false);
        Add("leaf litter", new[] { "Autumn_Leaf_5_B" }, 1.4f, 0.55f, 1f, 2.4f, 40f, 50f, true, false);
        Add("stumps", new[] { "Stump_06", "Stump_10" }, 20f, 0.35f, 0.8f, 1.5f, 130f, 40f, false, true);
        Add("rocks", new[] { "Rock_MossyForest", "Rock_1" }, 13f, 0.45f, 0.6f, 1.9f, 150f, 55f, true, false);
        Add("rubble", new[] { "Mossy_Brick" }, 22f, 0.3f, 0.8f, 1.6f, 90f, 40f, true, false);
        Add("fallen logs", new[] { "Log_6" }, 24f, 0.3f, 0.8f, 1.5f, 140f, 45f, false, false);
    }

    // ------------------------------------------------------------------ hand-placed meadow

    // Props near the camera, inside the meadow square. Put under parent/VegetationPack, which is replaced
    // each time this runs.
    public static void PlaceMeadowProps(Transform parent, System.Random random, StringBuilder report, List<Vector2> trees)
    {
        var old = parent.Find("VegetationPack");
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
        if (!EnsurePrefabs(report)) return;

        var holder = new GameObject("VegetationPack").transform;
        holder.SetParent(parent, false);
        var big = new List<Vector2>();
        int placed = 0;

        float Range(float a, float b) { return a + (float)random.NextDouble() * (b - a); }

        bool Free(Vector2 p, float radius)
        {
            if (Mathf.Abs(p.x) > 36f || Mathf.Abs(p.y) > 36f) return false;
            if (Vector2.Distance(p, new Vector2(0f, -30f)) < 3f) return false; // keep the camera clear
            foreach (var t in trees)
                if (Vector2.Distance(t, p) < radius + 0.6f) return false;
            return true;
        }

        void Put(string prefabName, Vector2 p, float min, float max, bool upright)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(prefabName));
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(holder);
            PhysicsPrefabSetup.Configure(go, prefabName);
            float ground = HillTerrain.HeightAt(p.x, p.y);
            go.transform.position = new Vector3(p.x, ground - Lower, p.y);
            var yaw = Quaternion.Euler(0f, Range(0f, 360f), 0f);
            go.transform.rotation = upright
                ? yaw
                : Quaternion.FromToRotation(Vector3.up, HillTerrain.NormalAt(p.x, p.y)) * yaw;
            go.transform.localScale *= Range(min, max);
            placed++;
        }

        void Singles(string[] names, int count, float radius, float min, float max, bool upright, bool isBig)
        {
            int made = 0;
            for (int i = 0; i < count * 12 && made < count; i++)
            {
                var p = new Vector2(Range(-34f, 34f), Range(-34f, 34f));
                if (!Free(p, radius)) continue;
                if (isBig && big.Any(b => Vector2.Distance(b, p) < radius * 2f)) continue;
                Put(names[random.Next(names.Length)], p, min, max, upright);
                if (isBig) big.Add(p);
                made++;
            }
        }

        void Clumps(string name, int clumps, int perClump, float spread, float radius, float min, float max, bool upright)
        {
            int made = 0;
            for (int c = 0; c < clumps * 12 && made < clumps; c++)
            {
                var centre = new Vector2(Range(-33f, 33f), Range(-33f, 33f));
                if (!Free(centre, radius)) continue;
                made++;
                int n = Mathf.Max(1, perClump + random.Next(-2, 3));
                for (int k = 0; k < n; k++)
                {
                    var p = centre + new Vector2(Range(-spread, spread), Range(-spread, spread));
                    if (!Free(p, radius)) continue;
                    Put(name, p, min, max, upright);
                }
            }
        }

        Clumps("Buttercup", 14, 9, 1.6f, 0.3f, 0.9f, 1.5f, true);
        Clumps("Fern_1", 9, 5, 1.4f, 0.5f, 0.8f, 1.6f, true);
        Clumps("Mushroom_6", 7, 4, 0.5f, 0.2f, 0.9f, 1.8f, true);
        Singles(new[] { "Stick_4" }, 26, 0.4f, 0.8f, 1.6f, false, false);
        Singles(new[] { "Autumn_Leaf_5_B" }, 120, 0.2f, 1f, 2.4f, false, false);
        Singles(new[] { "Rock_MossyForest", "Rock_1" }, 14, 1.4f, 0.7f, 1.8f, false, true);
        Singles(new[] { "Stump_06", "Stump_10" }, 7, 1.6f, 0.8f, 1.5f, true, true);
        Singles(new[] { "Mossy_Brick" }, 5, 0.8f, 0.8f, 1.6f, false, true);
        Singles(new[] { "Log_6" }, 5, 1.6f, 0.8f, 1.5f, false, true);
        report.AppendLine("Vegetation pack: " + placed + " props placed in the meadow.");
    }
}
