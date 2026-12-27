using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Builds a meadow in GrassScene from all 15 species in the pack.
// Run from Tools > Grass > Build Meadow.
public static class MeadowBuild
{
    const string Source = @"D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)";
    const string Models = "Assets/Grass/Models";
    const string Textures = "Assets/Grass/Textures";
    const string Out = "Assets/Meadow";
    const string ScenePath = "Assets/Scenes/GrassScene.unity";
    const string ReportPath = "Logs/MeadowReport.txt";
    const float Size = 80f;

    // name, height in metres of the tallest model of that species
    static readonly (string name, float height)[] All =
    {
        ("Cynodon_dactylon", 0.22f), ("Digitaria_sanguinalis", 0.26f), ("Zoysia_japonica_steud", 0.17f),
        ("Lolium_perenne", 0.24f), ("Setaria_viridis_beauv", 0.45f), ("Cyperus_eragrostis", 0.48f),
        ("Ammophila_arenaria", 0.55f), ("Ophiopogon_bodinieri", 0.3f), ("Allium_canadense", 0.45f),
        ("Abelia_grandiflora", 1.0f), ("Cistus_albidus", 1.2f),
    };

    class Piece
    {
        public Mesh mesh;
        public Material[] materials;
        public Matrix4x4 local;
    }

    class Variant
    {
        public string species;
        public List<Piece> pieces = new List<Piece>();
        public long tris;
        public float height;
        public float width;
        public string prefab;
    }

    static readonly StringBuilder Report = new StringBuilder();
    static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();

    [MenuItem("Tools/Grass/Build Meadow")]
    static void Build()
    {
        Report.Clear();
        Cache.Clear();
        try
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                throw new Exception("Cancelled at the save scene prompt.");
            var scene = EditorSceneManager.OpenScene(ScenePath);
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == "Grass" || root.name == "GrassField" || root.name == "Plants" ||
                    root.name == "Mountains" || root.name == "FarGround" ||
                    root.name == "ForestTerrain" || root.name == "FarForest")
                    UnityEngine.Object.DestroyImmediate(root);

            foreach (var folder in new[] { Models, Textures, Out + "/Textures", Out + "/Materials", Out + "/Prefabs" })
                Directory.CreateDirectory(folder);
            CopyFiles();

            var variants = new List<Variant>();
            for (int i = 0; i < All.Length; i++)
            {
                EditorUtility.DisplayProgressBar("Meadow", "Building " + All[i].name, (float)i / All.Length);
                BuildSpecies(All[i].name, All[i].height, variants);
                File.WriteAllText(ReportPath + ".progress", Report.ToString());
            }

            EditorUtility.DisplayProgressBar("Meadow", "Planting", 0.95f);
            PlantGrass(variants);
            PlantLarge(variants);
            ForestHills.Build(scene, Report);
            Ground(scene);
            Lighting(scene);
            LamarioRiver.Apply(scene, Report); // stream and overlap cleanup, so a rebuild keeps them

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Could not save the scene.");
            LamarioLook.Reapply();      // these builders know only the old materials
            AssetDatabase.SaveAssets();
            Report.AppendLine("SUCCESS");
            Debug.Log("Meadow built.");
        }
        catch (Exception e)
        {
            Report.AppendLine("FAILED: " + e);
            Debug.LogException(e);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, Report.ToString());
        }
    }

    static string Prefix(string species)
    {
        return "MT_PM_V60_" + species + "_01";
    }

    static void CopyFiles()
    {
        EditorUtility.DisplayProgressBar("Meadow", "Copying files", 0.02f);
        string models = Path.Combine(Source, "MT_PM_V060_FBX", "MT_PM_V060_FBX");
        string maps = Path.Combine(Source, "MT_PM_V060_Maps", "MT_PM_V060_Maps");
        foreach (var species in All)
        {
            string prefix = Prefix(species.name);
            Copy(Path.Combine(models, prefix + ".fbx"), Models + "/" + prefix + ".fbx");
            foreach (var file in Directory.GetFiles(maps, prefix + "_*.jpg"))
                if (!file.EndsWith("_glossiness.jpg"))
                    Copy(file, Textures + "/" + Path.GetFileName(file));
        }
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }

    static void Copy(string from, string to)
    {
        if (!File.Exists(to)) File.Copy(from, to);
    }

    internal static Texture2D Import(string path, bool normal, bool cutout)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null) throw new Exception("Texture did not import: " + path);
        importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.maxTextureSize = 2048;
        importer.anisoLevel = 4;
        if (cutout)
        {
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipMapsPreserveCoverage = true;
            importer.alphaTestReferenceValue = 0.35f;
        }
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // URP Lit reads cutout alpha from the colour texture, so merge opacity into it.
    internal static string Merge(string colorPath, string opacityPath, string output)
    {
        if (!File.Exists(output))
        {
            var color = new Texture2D(2, 2);
            var opacity = new Texture2D(2, 2);
            color.LoadImage(File.ReadAllBytes(colorPath));
            opacity.LoadImage(File.ReadAllBytes(opacityPath));
            var c = color.GetPixels32();
            var o = opacity.GetPixels32();
            for (int y = 0; y < color.height; y++)
            {
                int oy = y * opacity.height / color.height;
                for (int x = 0; x < color.width; x++)
                    c[y * color.width + x].a = o[oy * opacity.width + x * opacity.width / color.width].r;
            }
            var merged = new Texture2D(color.width, color.height, TextureFormat.RGBA32, false);
            merged.SetPixels32(c);
            File.WriteAllBytes(output, merged.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(color);
            UnityEngine.Object.DestroyImmediate(opacity);
            UnityEngine.Object.DestroyImmediate(merged);
        }
        AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);
        return output;
    }

    static Material MaterialFor(string species, List<string> parts, string slot, string colorSet)
    {
        string prefix = Prefix(species);
        var match = Regex.Match(slot.Replace(prefix, ""), @"(Leaf|Petiole|Trunk|Branch|Flower|Stem)(_?\d+)?(_C\d)?",
                                RegexOptions.IgnoreCase);
        string wanted = "Leaf_01";
        string color = colorSet;
        if (match.Success)
        {
            string digits = match.Groups[2].Value.TrimStart('_');
            wanted = match.Groups[1].Value + "_" + (digits.Length == 0 ? "01" : digits.PadLeft(2, '0'));
            if (color == null && match.Groups[3].Success) color = match.Groups[3].Value.TrimStart('_').ToUpper();
        }
        string kind = wanted.Split('_')[0];
        string key = parts.FirstOrDefault(p => p.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                     ?? parts.FirstOrDefault(p => p.StartsWith(kind, StringComparison.OrdinalIgnoreCase))
                     ?? parts.FirstOrDefault(p => p.StartsWith("Leaf"))
                     ?? parts[0];

        string stem = Textures + "/" + prefix + "_" + key;
        var choices = new List<string>();
        if (color != null) choices.Add(stem + "_" + color + "_albedo.jpg");
        choices.Add(stem + "_albedo.jpg");
        choices.Add(stem + "_C1_albedo.jpg");
        choices.Add(stem + "_C2_albedo.jpg");
        string albedo = choices.FirstOrDefault(File.Exists);
        if (albedo == null) throw new Exception("No colour texture for " + stem);

        string name = Path.GetFileNameWithoutExtension(albedo).Replace("_albedo", "");
        if (Cache.TryGetValue(name, out var cached)) return cached;

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new Exception("URP Lit shader not found.");
        string path = Out + "/Materials/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }

        bool cutout = File.Exists(stem + "_opacity.jpg");
        bool woody = key.StartsWith("Trunk") || key.StartsWith("Branch");
        Texture2D main = cutout
            ? Import(Merge(albedo, stem + "_opacity.jpg", Out + "/Textures/" + name + ".png"), false, true)
            : Import(albedo, false, false);
        material.SetTexture("_BaseMap", main);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", woody ? 0.08f : 0.18f);

        if (File.Exists(stem + "_normal.jpg"))
        {
            material.SetTexture("_BumpMap", Import(stem + "_normal.jpg", true, false));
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
        material.SetFloat("_Cull", woody ? (float)CullMode.Back : (float)CullMode.Off);
        material.doubleSidedGI = !woody;

        // The translucency maps stand in for sunlight glowing through leaves.
        if (File.Exists(stem + "_translucency.jpg"))
        {
            material.SetTexture("_EmissionMap", Import(stem + "_translucency.jpg", false, false));
            material.SetColor("_EmissionColor", new Color(0.24f, 0.22f, 0.07f));
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
        }
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        Cache[name] = material;
        return material;
    }

    static void BuildSpecies(string species, float targetHeight, List<Variant> variants)
    {
        string prefix = Prefix(species);
        string fbx = Models + "/" + prefix + ".fbx";
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        if (importer == null) throw new Exception("Model did not import: " + fbx);
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.SaveAndReimport();

        var parts = Directory.GetFiles(Textures, prefix + "_*_albedo.jpg")
            .Select(f => Path.GetFileName(f).Substring(prefix.Length + 1))
            .Select(f => Regex.Replace(f, @"(_C\d)?_albedo\.jpg$", ""))
            .Distinct().OrderBy(p => p).ToList();
        if (parts.Count == 0) throw new Exception("No textures for " + species);

        var temp = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(fbx));
        temp.transform.position = Vector3.zero;
        var renderers = temp.GetComponentsInChildren<MeshRenderer>(true)
            .Where(r => r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null).ToList();
        if (renderers.Count == 0) throw new Exception("No meshes in " + fbx);

        // Objects sharing one pivot (for example trunk and leaves) are one plant.
        var groups = renderers.GroupBy(r => new Vector2Int(Mathf.RoundToInt(r.transform.position.x * 50f),
                                                           Mathf.RoundToInt(r.transform.position.z * 50f)))
                              .Select(g => g.ToList()).ToList();
        if (groups.Count == 1 && renderers.Count >= 4) groups = renderers.Select(r => new List<MeshRenderer> { r }).ToList();

        var built = new List<(Bounds bounds, Vector3 origin, List<MeshRenderer> list)>();
        foreach (var group in groups)
        {
            var bounds = group[0].bounds;
            foreach (var renderer in group) bounds.Encapsulate(renderer.bounds);
            var pivot = group[0].transform.position;
            bool usable = pivot.x >= bounds.min.x && pivot.x <= bounds.max.x && pivot.z >= bounds.min.z &&
                          pivot.z <= bounds.max.z && pivot.y >= bounds.min.y - 0.01f && pivot.y <= bounds.min.y + bounds.size.y * 0.6f;
            var origin = usable ? pivot : new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            built.Add((bounds, origin, group));
        }

        float tallest = built.Max(b => b.bounds.max.y - b.origin.y);
        float scale = targetHeight / Mathf.Max(tallest, 0.0001f);
        Report.AppendLine(species + ": meshes=" + renderers.Count + " plants=" + built.Count + " rawHeight=" + tallest.ToString("F3"));

        // Acer comes with two leaf colours, so build every shape in both.
        var colorSets = species.StartsWith("Acer") ? new[] { "C1", "C2" } : new string[] { null };
        int index = 0;
        foreach (var colorSet in colorSets)
        foreach (var plant in built)
        {
            var variant = new Variant { species = species };
            var holder = new GameObject(prefix + "_v" + index++);
            foreach (var renderer in plant.list)
            {
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var slots = renderer.sharedMaterials;
                var materials = new Material[mesh.subMeshCount];
                for (int s = 0; s < materials.Length; s++)
                {
                    var slot = slots[Mathf.Min(s, slots.Length - 1)];
                    string slotName = slot != null ? slot.name : "";
                    materials[s] = MaterialFor(species, parts, slotName, colorSet);
                    variant.tris += (long)mesh.GetIndexCount(s) / 3;
                    if (index == 1) Report.AppendLine("  '" + slotName + "' -> " + materials[s].name);
                }
                var t = renderer.transform;
                var child = new GameObject(t.name);
                child.transform.SetParent(holder.transform, false);
                child.transform.localPosition = t.position - plant.origin;
                child.transform.localRotation = t.rotation;
                child.transform.localScale = t.lossyScale;
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                child.AddComponent<MeshRenderer>().sharedMaterials = materials;
                variant.pieces.Add(new Piece
                {
                    mesh = mesh,
                    materials = materials,
                    local = Matrix4x4.Scale(Vector3.one * scale) *
                            Matrix4x4.TRS(t.position - plant.origin, t.rotation, t.lossyScale)
                });
            }
            holder.transform.localScale = Vector3.one * scale;
            variant.height = (plant.bounds.max.y - plant.origin.y) * scale;
            variant.width = Mathf.Max(plant.bounds.size.x, plant.bounds.size.z) * scale;
            variant.prefab = Out + "/Prefabs/" + holder.name + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(holder, variant.prefab);
            UnityEngine.Object.DestroyImmediate(holder);
            variants.Add(variant);
            Report.AppendLine("  v" + (index - 1) + " tris=" + variant.tris + " h=" + variant.height.ToString("F2") + " w=" + variant.width.ToString("F2"));
        }
        UnityEngine.Object.DestroyImmediate(temp);
    }

    static GrassField.Plant ToPlant(Variant variant)
    {
        var list = new List<GrassField.Part>();
        foreach (var piece in variant.pieces)
            for (int s = 0; s < piece.materials.Length; s++)
                list.Add(new GrassField.Part { mesh = piece.mesh, submesh = s, material = piece.materials[s], local = piece.local });
        return new GrassField.Plant { parts = list.ToArray() };
    }

    static void PlantGrass(List<Variant> variants)
    {
        var short_ = new[] { "Cynodon_dactylon", "Digitaria_sanguinalis", "Zoysia_japonica_steud", "Lolium_perenne" };
        var near = new List<Variant>();
        var mid = new List<Variant>();
        foreach (var species in short_)
        {
            var sorted = variants.Where(v => v.species == species).OrderBy(v => v.tris).ToList();
            var light = sorted.Where(v => v.tris <= 16000 && v.width > 0.1f).ToList();
            near.AddRange(light.Count > 0 ? light : sorted.Take(1));
            mid.AddRange(sorted.OrderBy(v => v.tris / Mathf.Max(v.width * v.width, 0.001f)).Take(2));
        }
        var far = variants.Where(v => short_.Contains(v.species))
            .OrderBy(v => v.tris / Mathf.Max(v.width * v.width, 0.001f)).Take(3).ToList();
        var tall = new List<Variant>();
        foreach (var species in new[] { "Setaria_viridis_beauv", "Cyperus_eragrostis", "Ammophila_arenaria" })
            tall.AddRange(variants.Where(v => v.species == species).OrderBy(v => v.tris).Take(2));

        var holder = new GameObject("GrassField");
        holder.SetActive(false);
        var field = holder.AddComponent<GrassField>();
        field.size = Size;
        field.near = near.Select(ToPlant).ToArray();
        field.mid = mid.Select(ToPlant).ToArray();
        field.far = far.Select(ToPlant).ToArray();
        field.tall = tall.Select(ToPlant).ToArray();
        field.seeds = variants.Where(v => v.species == "Setaria_viridis_beauv").OrderBy(v => v.tris).Take(3)
            .Select(ToPlant).ToArray();
        holder.SetActive(true);
        EditorUtility.SetDirty(field);
        Report.AppendLine("grass near avg tris=" + (long)near.Average(v => (double)v.tris) +
                          " mid=" + (long)mid.Average(v => (double)v.tris) + " far=" + (long)far.Average(v => (double)v.tris));
    }

    static void PlantLarge(List<Variant> variants)
    {
        var parent = new GameObject("Plants").transform;
        var random = new System.Random(9);
        long used = 0;
        float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);

        void Place(string species, float x, float z, float size, long limit)
        {
            var choices = variants.Where(v => v.species == species).OrderBy(v => v.tris).Take(4).ToList();
            var v = choices[random.Next(choices.Count)];
            if (used + v.tris > limit) v = choices[0];
            if (used + v.tris > limit) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(v.prefab);
            var plant = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            plant.transform.SetParent(parent);
            plant.transform.position = new Vector3(x, -0.02f, z);
            plant.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
            plant.transform.localScale *= size;
            used += v.tris;
        }

        // The Carpinus trees and the logs come from ForestExtras.
        var forest = ForestExtras.Build(parent, random, Report, 130000000);
        Report.AppendLine("trees=" + forest.trees.Count + " tree triangles=" + forest.treeTris +
                          " logs=" + forest.logs + " log triangles=" + forest.logTris);

        // Rocks, stumps, buttercups, ferns, mushrooms and more from the second vegetation pack.
        VegetationPack.PlaceMeadowProps(parent, random, Report, forest.trees);

        // Keeps undergrowth off tree trunks and out of the camera's way.
        bool Free(float x, float z, float radius)
        {
            var p = new Vector2(x, z);
            if (Vector2.Distance(p, new Vector2(0f, -30f)) < 3f) return false;
            return !forest.trees.Any(t => Vector2.Distance(t, p) < radius);
        }

        // Late summer into early autumn: golden grasses and seed heads, dried flower stalks,
        // green sedge and mondo grass, late-flowering abelia. Desert agave and the
        // trellis-supported trumpet vine do not fit a woodland, so they are left out.
        used = 0;
        const long shrubs = 30000000;
        string[] bushes = { "Abelia_grandiflora", "Abelia_grandiflora", "Cistus_albidus" };
        for (int i = 0; i < 100; i++)
        {
            float px = Range(-34f, 34f), pz = Range(-34f, 34f);
            if (!Free(px, pz, 1.8f)) continue;
            Place(bushes[random.Next(bushes.Length)], px, pz, Range(0.7f, 1.3f), shrubs);
        }
        for (int i = 0; i < 90; i++)
        {
            float px = Range(-34f, 34f), pz = Range(-34f, 34f);
            if (Free(px, pz, 1f)) Place("Allium_canadense", px, pz, Range(0.8f, 1.3f), shrubs + 6000000);
        }
        for (int i = 0; i < 110; i++)
        {
            float px = Range(-34f, 34f), pz = Range(-34f, 34f);
            if (Free(px, pz, 1f)) Place("Ophiopogon_bodinieri", px, pz, Range(0.8f, 1.3f), shrubs + 14000000);
        }
        for (int i = 0; i < 60; i++)
        {
            float px = Range(-34f, 34f), pz = Range(-34f, 34f);
            if (Free(px, pz, 1f)) Place("Ammophila_arenaria", px, pz, Range(0.9f, 1.5f), shrubs + 20000000);
        }
        for (int i = 0; i < 160; i++)
        {
            float px = Range(-34f, 34f), pz = Range(-34f, 34f);
            if (Free(px, pz, 1f)) Place("Cyperus_eragrostis", px, pz, Range(0.9f, 1.5f), shrubs + 22000000);
        }
        for (int i = 0; i < 160; i++)
        {
            float px = Range(-34f, 34f), pz = Range(-34f, 34f);
            if (Free(px, pz, 1f)) Place("Setaria_viridis_beauv", px, pz, Range(0.9f, 1.5f), shrubs + 24000000);
        }
        Report.AppendLine("shrub and flower triangles=" + used);
    }

    static void Ground(UnityEngine.SceneManagement.Scene scene)
    {
        const int n = 1024;
        var random = new System.Random(5);
        var pixels = Enumerable.Repeat(new Color(0.17f, 0.19f, 0.07f), n * n).ToArray();
        Color[] colors =
        {
            new Color(0.25f, 0.33f, 0.09f), new Color(0.35f, 0.40f, 0.12f), new Color(0.45f, 0.42f, 0.17f),
            new Color(0.20f, 0.26f, 0.08f), new Color(0.22f, 0.16f, 0.09f)
        };
        // Soft, low-frequency colour variation only; the grass models provide all the detail.
        for (int py0 = 0; py0 < n; py0++)
            for (int px0 = 0; px0 < n; px0++)
            {
                float a = Mathf.PerlinNoise(px0 * 0.004f, py0 * 0.004f);
                float b = Mathf.PerlinNoise(px0 * 0.02f + 30f, py0 * 0.02f + 30f);
                pixels[py0 * n + px0] = Color.Lerp(new Color(0.10f, 0.14f, 0.05f), new Color(0.20f, 0.24f, 0.08f), a * 0.7f + b * 0.3f);
            }
        for (int i = 0; i < 0; i++)
        {
            float x = random.Next(n), y = random.Next(n);
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;
            var color = colors[random.Next(colors.Length)];
            int length = random.Next(8, 24);
            for (int s = 0; s < length; s++)
            {
                int px = Mathf.FloorToInt(x + Mathf.Cos(angle) * s);
                int py = Mathf.FloorToInt(y + Mathf.Sin(angle) * s);
                for (int w = 0; w < 3; w++)
                    pixels[((py + n) % n) * n + (px + w + n) % n] = color;
            }
        }
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        string path = Out + "/Textures/Ground.png";
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetTexture("_BaseMap", Import(path, false, false));
        material.SetTextureScale("_BaseMap", Vector2.one);
        material.SetFloat("_Smoothness", 0.05f);
        AssetDatabase.CreateAsset(material, Out + "/Materials/Ground.mat");

        var ground = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Ground");
        if (ground == null)
        {
            ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
        }
        ground.transform.position = Vector3.zero;
        ground.transform.localScale = new Vector3(Size / 10f, 1f, Size / 10f);
        ground.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    // Low warm sun, soft sky fill and a gentle grade, like the pack's promo render.
    static void Lighting(UnityEngine.SceneManagement.Scene scene)
    {
        var roots = scene.GetRootGameObjects();
        var sun = roots.SelectMany(g => g.GetComponentsInChildren<Light>()).FirstOrDefault(l => l.type == LightType.Directional);
        if (sun != null)
        {
            sun.transform.rotation = Quaternion.Euler(22f, 250f, 0f);
            sun.color = new Color(1f, 0.84f, 0.58f);
            sun.intensity = 2.1f;
            sun.shadows = LightShadows.Soft;
            RenderSettings.sun = sun;
        }

        var sky = new Material(Shader.Find("Skybox/Procedural"));
        sky.SetFloat("_AtmosphereThickness", 0.7f);
        sky.SetColor("_SkyTint", new Color(0.55f, 0.6f, 0.68f));
        sky.SetFloat("_Exposure", 1.15f);
        AssetDatabase.CreateAsset(sky, Out + "/Materials/Sky.mat");
        RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.55f, 0.65f, 0.82f);
        RenderSettings.ambientEquatorColor = new Color(0.46f, 0.48f, 0.36f);
        RenderSettings.ambientGroundColor = new Color(0.22f, 0.2f, 0.1f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.66f, 0.72f, 0.76f);
        RenderSettings.fogDensity = 0.0045f; // light enough that the hills stay visible

        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            urp.shadowDistance = 55f;
            urp.shadowCascadeCount = 2;
            urp.msaaSampleCount = 2;
            EditorUtility.SetDirty(urp);
        }

        const string volumePath = "Assets/Settings/MeadowVolumeProfile.asset";
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(volumePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, volumePath);
        }
        else
        {
            profile.components.Clear();
        }
        // Keep the main object's name equal to the file name, otherwise Unity warns on every save.
        profile.name = "MeadowVolumeProfile";
        var tone = profile.Add<Tonemapping>();
        tone.mode.Override(TonemappingMode.Neutral);
        var bloom = profile.Add<Bloom>();
        bloom.threshold.Override(1f);
        bloom.intensity.Override(0.35f);
        var grade = profile.Add<ColorAdjustments>();
        grade.postExposure.Override(0.2f);
        grade.contrast.Override(14f);
        grade.saturation.Override(12f);
        var balance = profile.Add<WhiteBalance>();
        balance.temperature.Override(10f);
        foreach (var component in profile.components) AssetDatabase.AddObjectToAsset(component, profile);
        EditorUtility.SetDirty(profile);

        var volume = roots.SelectMany(g => g.GetComponentsInChildren<Volume>()).FirstOrDefault();
        if (volume == null) volume = new GameObject("Global Volume").AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = profile;

        var camera = roots.SelectMany(g => g.GetComponentsInChildren<Camera>()).FirstOrDefault();
        if (camera != null)
        {
            camera.transform.position = new Vector3(0f, 1.5f, -30f);
            camera.transform.LookAt(new Vector3(0f, 1.15f, -18f));
            camera.fieldOfView = 45f;
            camera.farClipPlane = 1500f;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        }
    }
}
