using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Rolling mountains around the meadow, covered with the SAME real assets as the meadow:
//  * a 2 km ground mesh: flat under the meadow, big hills further out (HillTerrain)
//  * the real grass (GrassField) follows the hills, using the lightest real grass models far away
//  * a mixed forest of the real trees (FarForest): Carpinus, Alnus, green and autumn Acer.
//    Full models close up, reduced copies of the same models further out
//  * a woodland floor (HillScatter): shrubs, flowers, tall grasses and fallen logs from the packs
// Run from Tools > Forest > Remove Mountains And Build Hills.
// MeadowBuild also calls Build, so Tools > Grass > Build Meadow gives the same result.
public static class ForestHills
{
    const string ScenePath = "Assets/Scenes/GrassScene.unity";
    const string ReportPath = "Logs/ForestHillsReport.txt";
    const string Root = "Assets/Forest";
    const string Generated = Root + "/Generated";
    const string FarFolder = Root + "/Far";
    const string TerrainFolder = Generated + "/Terrain";
    const string MeadowPrefabs = "Assets/Meadow/Prefabs/MT_PM_V60_";
    const string PackModels = "Assets/Grass/Models/MT_PM_V60_";

    const float Cell = 4f;       // metres per terrain quad
    const int ChunkCells = 50;   // quads per chunk side, so a chunk is 200 m wide

    [MenuItem("Tools/Forest/Remove Mountains And Build Hills")]
    static void Run()
    {
        var report = new StringBuilder();
        try
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                throw new Exception("Cancelled at the save scene prompt.");
            Backup(report);
            var scene = EditorSceneManager.OpenScene(ScenePath);
            Build(scene, report);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Could not save the scene.");
            LamarioLook.Reapply();      // these builders know only the old materials
            AssetDatabase.SaveAssets();
            RemoveMountainAssets(report);
            report.AppendLine("SUCCESS");
            Debug.Log("Hills, real grass, real forest and woodland floor built.");
        }
        catch (Exception e)
        {
            report.AppendLine("FAILED: " + e);
            Debug.LogException(e);
            try
            {
                // Throw away the half-finished in-memory changes; the saved scene was not touched.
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

    static void Backup(StringBuilder report)
    {
        Directory.CreateDirectory("Backups");
        string target = "Backups/GrassScene_before_hills.unity";
        if (!File.Exists(target))
        {
            File.Copy(ScenePath, target);
            report.AppendLine("Backup of the scene: " + target);
        }
    }

    static void RemoveMountainAssets(StringBuilder report)
    {
        if (AssetDatabase.IsValidFolder("Assets/Mountains"))
        {
            bool ok = AssetDatabase.DeleteAsset("Assets/Mountains");
            report.AppendLine("Deleted Assets/Mountains: " + ok);
        }
        RemoveStaleBuilder();
    }

    // The old mountain builder script, deleted once nothing refers to it any more.
    static void RemoveStaleBuilder()
    {
        const string stale = "Assets/Editor/MountainBuild.cs";
        const string meadow = "Assets/Editor/MeadowBuild.cs";
        if (File.Exists(stale) && File.Exists(meadow) && !File.ReadAllText(meadow).Contains("MountainBuild"))
            AssetDatabase.DeleteAsset(stale);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }

    // Everything the made-up forest left behind, and the reduced tree meshes from earlier runs.
    static void RemoveOldGenerated(StringBuilder report)
    {
        int removed = 0;
        foreach (var path in new[]
        {
            Generated + "/FarTreeLeaves.png", Generated + "/FarTreeLeaves.mat", Generated + "/FarTreeTrunk.mat",
            Generated + "/ForestFloor.png", Generated + "/ForestFloor.mat"
        })
            if (File.Exists(path) && AssetDatabase.DeleteAsset(path)) removed++;
        if (AssetDatabase.IsValidFolder(FarFolder))
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { FarFolder }))
                if (AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid))) removed++;
        report.AppendLine("Removed " + removed + " old generated assets.");
    }

    // ------------------------------------------------------------------ scene

    public static void Build(UnityEngine.SceneManagement.Scene scene, StringBuilder report)
    {
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == "Mountains" || root.name == "FarGround" || root.name == "ForestTerrain" ||
                root.name == "FarForest" || root.name == "HillScatter")
                UnityEngine.Object.DestroyImmediate(root);
        report.AppendLine("Removed Mountains, FarGround and the old hills, forest and scatter from the scene.");

        EnsureFolder(Generated);
        EnsureFolder(FarFolder);
        EnsureFolder(TerrainFolder);
        RemoveOldGenerated(report);

        EditorUtility.DisplayProgressBar("Forest", "Making ground texture", 0.05f);
        var floorMaterial = FloorMaterial();

        EditorUtility.DisplayProgressBar("Forest", "Building tree models", 0.1f);
        var species = BuildSpecies(report);

        BuildTerrain(scene, floorMaterial, report);

        var holder = new GameObject("FarForest");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(holder, scene);
        holder.SetActive(false);
        var forest = holder.AddComponent<FarForest>();
        forest.species = species.ToArray();
        holder.SetActive(true);
        EditorUtility.SetDirty(forest);
        report.AppendLine("Far forest: " + species.Count + " real tree models (" +
                          string.Join(", ", species.Select(s => s.name)) + "), spacing " + forest.spacing +
                          " m, planted out to " + HillTerrain.ForestHalf + " m, drawn to " + forest.drawDistance + " m");

        SetupDistantGrass(scene, report);
        SetupScatter(scene, report);
        EditorUtility.ClearProgressBar();
    }

    // ------------------------------------------------------------------ plants from prefabs

    static GrassField.Plant PlantFromPrefab(string path, StringBuilder report, out long tris)
    {
        tris = 0;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            report.AppendLine("  missing prefab " + path);
            return null;
        }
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

    static List<GrassField.Plant> Plants(StringBuilder report, params string[] paths)
    {
        var list = new List<GrassField.Plant>();
        foreach (var path in paths)
        {
            var plant = PlantFromPrefab(path, report, out long tris);
            if (plant == null) continue;
            list.Add(plant);
            report.AppendLine("  " + Path.GetFileNameWithoutExtension(path) + ": tris=" + tris);
        }
        return list;
    }

    static string Variants(string species, string kind, params int[] variants)
    {
        return null;
    }

    static string[] Prefabs(string species, params int[] variants)
    {
        return variants.Select(v => MeadowPrefabs + species + "_01_v" + v + ".prefab").ToArray();
    }

    // The real grass already covers whatever is near the camera. Out past the detailed part it uses the
    // lightest real grass models.
    static void SetupDistantGrass(UnityEngine.SceneManagement.Scene scene, StringBuilder report)
    {
        var field = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<GrassField>(true)).FirstOrDefault();
        if (field == null)
        {
            report.AppendLine("WARNING: no GrassField in the scene, so the hills have no grass. Run Tools > Grass > Build Meadow.");
            return;
        }
        var plants = new List<GrassField.Plant>();
        plants.AddRange(Plants(report, Prefabs("Lolium_perenne", 0, 1)));
        plants.AddRange(Plants(report, Prefabs("Cyperus_eragrostis", 0, 2)));
        plants.AddRange(Plants(report, Prefabs("Setaria_viridis_beauv", 1)));
        plants.AddRange(Plants(report, Prefabs("Zoysia_japonica_steud", 0)));
        field.distant = plants.ToArray();
        EditorUtility.SetDirty(field);
        field.gameObject.SetActive(false);
        field.gameObject.SetActive(true);
        report.AppendLine("Grass: real grass now follows the hills. Detailed to " + field.detailEnd + " m, light real models to " +
                          field.grassEnd + " m (" + plants.Count + " distant models).");
    }

    // Woodland floor on the hills. Agave (a desert plant) and the trumpet vine (needs a trellis) are left out.
    static void SetupScatter(UnityEngine.SceneManagement.Scene scene, StringBuilder report)
    {
        report.AppendLine("Woodland floor:");
        var layers = new List<HillScatter.Layer>();

        void Add(string name, List<GrassField.Plant> plants, float spacing, float chance, float min, float max,
                 float distance, float maxGround, bool patchy, bool upright = true)
        {
            if (plants.Count == 0)
            {
                report.AppendLine("  layer " + name + " skipped, no models found");
                return;
            }
            layers.Add(new HillScatter.Layer
            {
                name = name, plants = plants.ToArray(), spacing = spacing, chance = chance, minScale = min,
                maxScale = max, drawDistance = distance, maxGround = maxGround, patchy = patchy, upright = upright
            });
        }

        Add("shrubs", Plants(report, Prefabs("Abelia_grandiflora", 4, 5).Concat(Prefabs("Cistus_albidus", 2, 3)).ToArray()),
            13f, 0.4f, 0.9f, 1.6f, 120f, 40f, true);
        Add("flowers", Plants(report, Prefabs("Allium_canadense", 0, 3, 4)),
            3.5f, 0.55f, 0.9f, 1.5f, 75f, 45f, true);
        Add("mondo grass", Plants(report, Prefabs("Ophiopogon_bodinieri", 0, 1, 2)),
            2.6f, 0.6f, 0.9f, 1.6f, 85f, 50f, true);
        Add("tall grasses", Plants(report, Prefabs("Cyperus_eragrostis", 1, 2, 3).Concat(Prefabs("Setaria_viridis_beauv", 2, 4, 5))
                                                   .Concat(Prefabs("Ammophila_arenaria", 4)).ToArray()),
            2.2f, 0.55f, 1f, 1.8f, 95f, 50f, true);
        var log = PlantFromPrefab(Root + "/Prefabs/Log_0.prefab", report, out long logTris);
        if (log != null)
        {
            report.AppendLine("  Log_0: tris=" + logTris);
            Add("fallen logs", new List<GrassField.Plant> { log }, 20f, 0.3f, 0.7f, 1.4f, 140f, 45f, false, false);
        }

        VegetationPack.AddScatterLayers(layers, report);

        var holder = new GameObject("HillScatter");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(holder, scene);
        holder.SetActive(false);
        var scatter = holder.AddComponent<HillScatter>();
        scatter.layers = layers.ToArray();
        holder.SetActive(true);
        EditorUtility.SetDirty(scatter);
        report.AppendLine("Woodland floor: " + layers.Count + " layers.");
    }

    // ------------------------------------------------------------------ real trees and their levels of detail

    class TreeVariant
    {
        public string prefab;
        public float height;
        public long tris;
    }

    static TreeVariant Inspect(string prefabPath)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) return null;
        var temp = UnityEngine.Object.Instantiate(prefab);
        temp.transform.position = Vector3.zero;
        temp.transform.rotation = Quaternion.identity;
        var result = new TreeVariant { prefab = prefabPath };
        bool first = true;
        Bounds bounds = default;
        foreach (var renderer in temp.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            for (int s = 0; s < filter.sharedMesh.subMeshCount; s++) result.tris += (long)filter.sharedMesh.GetIndexCount(s) / 3;
            if (first) { bounds = renderer.bounds; first = false; }
            else bounds.Encapsulate(renderer.bounds);
        }
        UnityEngine.Object.DestroyImmediate(temp);
        result.height = bounds.max.y;
        return first ? null : result;
    }

    // The tall variants of a species, lightest first, up to count of them.
    static List<TreeVariant> PickTall(string species, int fromVariant, int toVariant, int count)
    {
        var all = new List<TreeVariant>();
        for (int v = fromVariant; v <= toVariant; v++)
        {
            var found = Inspect(MeadowPrefabs + species + "_01_v" + v + ".prefab");
            if (found != null) all.Add(found);
        }
        if (all.Count == 0) return all;
        float tallest = all.Max(a => a.height);
        return all.Where(a => a.height >= tallest * 0.6f).OrderBy(a => a.tris).Take(count).ToList();
    }

    static List<FarForest.Species> BuildSpecies(StringBuilder report)
    {
        var result = new List<FarForest.Species>();
        void Add(FarForest.Species species)
        {
            if (species != null) result.Add(species);
        }

        // The hand-placed meadow trees are Carpinus, so it stays the most common tree.
        Add(MakeSpecies("Carpinus", "Assets/Forest/Prefabs/Carpinus_Tree.prefab", "Assets/Forest/Models/Carpinus_Tree.fbx",
                        1f, 3f, 40f, report));

        // Alnus (alder) and Acer (maple) are other full trees from the vegetation pack.
        // Acer's first six variants are green, the next six autumn colours.
        var alnus = PickTall("Alnus_cremastogyne", 0, 5, 2);
        float alnusScale = alnus.Count == 0 ? 1f : 14f / alnus.Max(a => a.height);
        foreach (var variant in alnus)
            Add(MakeSpecies("Alnus_" + Path.GetFileNameWithoutExtension(variant.prefab).Split('_').Last(), variant.prefab,
                            PackModels + "Alnus_cremastogyne_01.fbx", alnusScale, 1.3f, 30f, report));
        var green = PickTall("Acer_buergerianum", 0, 5, 1);
        var autumn = PickTall("Acer_buergerianum", 6, 11, 2);
        var acerAll = green.Concat(autumn).ToList();
        float acerScale = acerAll.Count == 0 ? 1f : 9f / acerAll.Max(a => a.height);
        foreach (var variant in acerAll)
        {
            bool isAutumn = autumn.Contains(variant);
            Add(MakeSpecies("Acer_" + Path.GetFileNameWithoutExtension(variant.prefab).Split('_').Last() + (isAutumn ? "_autumn" : "_green"),
                            variant.prefab, PackModels + "Acer_buergerianum_01.fbx", acerScale, isAutumn ? 0.9f : 0.8f, 30f, report));
        }
        if (result.Count == 0) throw new Exception("No tree models could be built.");
        return result;
    }

    static FarForest.Species MakeSpecies(string name, string prefabPath, string modelPath, float scale, float weight,
                                         float fullDistance, StringBuilder report)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            report.AppendLine("WARNING: tree prefab missing, skipped: " + prefabPath);
            return null;
        }

        // The editor needs to read the mesh data to make reduced copies.
        var importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (importer != null && !importer.isReadable)
        {
            importer.isReadable = true;
            importer.SaveAndReimport();
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        }

        var temp = UnityEngine.Object.Instantiate(prefab);
        temp.transform.position = Vector3.zero;
        temp.transform.rotation = Quaternion.identity;
        var sources = new List<(Mesh mesh, Material[] materials, Matrix4x4 local)>();
        Bounds bounds = default;
        bool first = true;
        try
        {
            foreach (var renderer in temp.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                sources.Add((filter.sharedMesh, renderer.sharedMaterials,
                             Matrix4x4.Scale(Vector3.one * scale) * renderer.transform.localToWorldMatrix));
                if (first) { bounds = renderer.bounds; first = false; }
                else bounds.Encapsulate(renderer.bounds);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(temp);
        }
        if (sources.Count == 0)
        {
            report.AppendLine("WARNING: " + prefabPath + " has no meshes, skipped.");
            return null;
        }

        // keep = share of the leaves kept (the kept ones are enlarged to cover the same area),
        // cell = how coarsely the trunk and branches are simplified, as a share of the tree size.
        var levels = new[]
        {
            (name: "full",   keep: 1f,     cell: 0f,     distance: fullDistance),
            (name: "medium", keep: 0.25f,  cell: 0.006f, distance: 180f),
            // Keep a finer wood grid at distance: the former 0.45 m cells collapsed narrow trunks, leaving only crowns.
            (name: "far",    keep: 0.05f,  cell: 0.008f, distance: 100000f)
        };

        var lods = new FarForest.Lod[levels.Length];
        var line = new StringBuilder("Tree " + name + " (" + (bounds.max.y * scale).ToString("F1") + " m): triangles per level");
        for (int l = 0; l < levels.Length; l++)
        {
            var parts = new List<FarForest.Part>();
            long tris = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                var (mesh, materials, local) = sources[i];
                var use = levels[l].keep >= 1f
                    ? mesh
                    : MakeLod(mesh, materials, levels[l].keep, levels[l].cell, name + "_" + levels[l].name + "_" + i);
                if (levels[l].keep < 1f)
                {
                    string path = FarFolder + "/" + name + "_" + levels[l].name + "_" + i + ".asset";
                    if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
                    AssetDatabase.CreateAsset(use, path);
                }
                for (int s = 0; s < use.subMeshCount; s++)
                {
                    var material = materials[Mathf.Min(s, materials.Length - 1)];
                    if (material == null) continue;
                    parts.Add(new FarForest.Part { mesh = use, submesh = s, material = material, local = local });
                    tris += (long)use.GetIndexCount(s) / 3;
                }
            }
            lods[l] = new FarForest.Lod { parts = parts.ToArray(), maxDistance = levels[l].distance };
            line.Append(" " + levels[l].name + "=" + tris);
        }
        report.AppendLine(line.ToString());
        float height = bounds.max.y * scale;
        return new FarForest.Species
        {
            name = name,
            lods = lods,
            weight = weight,
            radius = Mathf.Max(bounds.extents.x, bounds.extents.z) * scale + 1f,
            crownHeight = height * 0.6f
        };
    }

    static float Hash01(int key)
    {
        unchecked
        {
            uint h = (uint)key * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }

    static bool IsLeaf(Material material)
    {
        return material != null && material.name.Contains("Leaf");
    }

    // A reduced copy of one tree mesh. Leaf submeshes keep a share of their leaves, made larger;
    // wood submeshes are simplified by merging nearby vertices. Same submeshes, so the same materials fit.
    static Mesh MakeLod(Mesh source, Material[] materials, float keep, float cellFraction, string name)
    {
        var vertices = source.vertices;
        var normals = source.normals;
        var uvs = source.uv;
        bool hasNormals = normals.Length == vertices.Length;
        bool hasUv = uvs.Length == vertices.Length;
        var extent = source.bounds.size;
        float cell = Mathf.Max(extent.x, Mathf.Max(extent.y, extent.z)) * cellFraction;

        var outVertices = new List<Vector3>();
        var outNormals = new List<Vector3>();
        var outUvs = new List<Vector2>();
        var outTriangles = new List<int>[source.subMeshCount];

        for (int s = 0; s < source.subMeshCount; s++)
        {
            var triangles = source.GetTriangles(s);
            var list = new List<int>();
            var material = materials[Mathf.Min(s, materials.Length - 1)];
            if (IsLeaf(material))
                KeepLeaves(triangles, vertices, normals, uvs, hasNormals, hasUv, keep, outVertices, outNormals, outUvs, list);
            else
                MergeVertices(triangles, vertices, normals, uvs, hasNormals, hasUv, Mathf.Max(cell, 0.0001f),
                              outVertices, outNormals, outUvs, list);
            outTriangles[s] = list;
        }

        var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(outVertices);
        mesh.SetNormals(outNormals);
        mesh.SetUVs(0, outUvs);
        mesh.subMeshCount = source.subMeshCount;
        for (int s = 0; s < source.subMeshCount; s++) mesh.SetTriangles(outTriangles[s], s, false);
        mesh.RecalculateBounds();
        if (hasUv) mesh.RecalculateTangents();
        return mesh;
    }

    static void KeepLeaves(int[] triangles, Vector3[] vertices, Vector3[] normals, Vector2[] uvs, bool hasNormals,
                           bool hasUv, float keep, List<Vector3> outVertices, List<Vector3> outNormals,
                           List<Vector2> outUvs, List<int> outTriangles)
    {
        // Leaves are separate islands of triangles; find them.
        var parent = new int[vertices.Length];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }
        for (int t = 0; t < triangles.Length; t += 3)
        {
            int a = Find(triangles[t]), b = Find(triangles[t + 1]);
            if (a != b) parent[b] = a;
            a = Find(triangles[t]);
            int c = Find(triangles[t + 2]);
            if (a != c) parent[c] = a;
        }

        var islands = new Dictionary<int, List<int>>();
        for (int t = 0; t < triangles.Length; t += 3)
        {
            int root = Find(triangles[t]);
            if (!islands.TryGetValue(root, out var list)) islands[root] = list = new List<int>();
            list.Add(t);
        }

        // Pieces that are not single leaves (big joined clumps) are handled one triangle at a time.
        var pieces = new List<List<int>>();
        foreach (var island in islands.Values)
        {
            if (island.Count <= 64) pieces.Add(island);
            else foreach (var t in island) pieces.Add(new List<int> { t });
        }

        float grow = 1f / Mathf.Sqrt(keep);
        var map = new Dictionary<int, int>();
        for (int p = 0; p < pieces.Count; p++)
        {
            if (Hash01(p * 31 + pieces[p][0]) >= keep) continue;
            var centre = Vector3.zero;
            int n = 0;
            foreach (int t in pieces[p])
                for (int k = 0; k < 3; k++)
                {
                    centre += vertices[triangles[t + k]];
                    n++;
                }
            centre /= Mathf.Max(n, 1);

            map.Clear();
            foreach (int t in pieces[p])
                for (int k = 0; k < 3; k++)
                {
                    int old = triangles[t + k];
                    if (!map.TryGetValue(old, out int index))
                    {
                        index = outVertices.Count;
                        map[old] = index;
                        outVertices.Add(centre + (vertices[old] - centre) * grow);
                        outNormals.Add(hasNormals ? normals[old] : Vector3.up);
                        outUvs.Add(hasUv ? uvs[old] : Vector2.zero);
                    }
                    outTriangles.Add(index);
                }
        }
    }

    static void MergeVertices(int[] triangles, Vector3[] vertices, Vector3[] normals, Vector2[] uvs, bool hasNormals,
                              bool hasUv, float cell, List<Vector3> outVertices, List<Vector3> outNormals,
                              List<Vector2> outUvs, List<int> outTriangles)
    {
        int baseIndex = outVertices.Count;
        var cells = new Dictionary<long, int>();
        var sum = new List<Vector3>();
        var normalSum = new List<Vector3>();
        var count = new List<int>();
        var uv = new List<Vector2>();
        var remap = new int[vertices.Length];
        for (int i = 0; i < remap.Length; i++) remap[i] = -1;

        int Map(int v)
        {
            if (remap[v] >= 0) return remap[v];
            var p = vertices[v];
            long key = (((long)(Mathf.FloorToInt(p.x / cell) & 0x1FFFFF)) << 42) |
                       (((long)(Mathf.FloorToInt(p.y / cell) & 0x1FFFFF)) << 21) |
                       (long)(Mathf.FloorToInt(p.z / cell) & 0x1FFFFF);
            if (!cells.TryGetValue(key, out int id))
            {
                id = sum.Count;
                cells[key] = id;
                sum.Add(Vector3.zero);
                normalSum.Add(Vector3.zero);
                count.Add(0);
                uv.Add(hasUv ? uvs[v] : Vector2.zero);
            }
            sum[id] += p;
            if (hasNormals) normalSum[id] += normals[v];
            count[id]++;
            remap[v] = id;
            return id;
        }

        var ids = new List<int>();
        for (int t = 0; t < triangles.Length; t += 3)
        {
            int a = Map(triangles[t]), b = Map(triangles[t + 1]), c = Map(triangles[t + 2]);
            if (a == b || b == c || a == c) continue;
            ids.Add(a); ids.Add(b); ids.Add(c);
        }
        for (int i = 0; i < sum.Count; i++)
        {
            outVertices.Add(sum[i] / Mathf.Max(count[i], 1));
            outNormals.Add(hasNormals && normalSum[i].sqrMagnitude > 0f ? normalSum[i].normalized : Vector3.up);
            outUvs.Add(uv[i]);
        }
        foreach (int id in ids) outTriangles.Add(baseIndex + id);
    }

    // ------------------------------------------------------------------ hills

    static void BuildTerrain(UnityEngine.SceneManagement.Scene scene, Material material, StringBuilder report)
    {
        var parent = new GameObject("ForestTerrain");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(parent, scene);

        float span = ChunkCells * Cell;
        int chunks = Mathf.RoundToInt(2f * HillTerrain.TerrainHalf / span);
        int vn = ChunkCells + 1;
        float minY = float.MaxValue, maxY = float.MinValue;
        long tris = 0;
        int made = 0;

        for (int cz = 0; cz < chunks; cz++)
        for (int cx = 0; cx < chunks; cx++)
        {
            EditorUtility.DisplayProgressBar("Forest", "Building hills " + (cz * chunks + cx) + "/" + (chunks * chunks),
                                             0.3f + 0.65f * (cz * chunks + cx) / (chunks * chunks));
            float x0 = -HillTerrain.TerrainHalf + cx * span;
            float z0 = -HillTerrain.TerrainHalf + cz * span;

            var vertices = new Vector3[vn * vn];
            var normals = new Vector3[vn * vn];
            var uvs = new Vector2[vn * vn];
            for (int j = 0; j < vn; j++)
                for (int i = 0; i < vn; i++)
                {
                    float x = x0 + i * Cell;
                    float z = z0 + j * Cell;
                    float y = HillTerrain.HeightAt(x, z);
                    minY = Mathf.Min(minY, y);
                    maxY = Mathf.Max(maxY, y);
                    vertices[j * vn + i] = new Vector3(i * Cell, y, j * Cell);
                    normals[j * vn + i] = HillTerrain.NormalAt(x, z);
                    uvs[j * vn + i] = new Vector2(x / 12f, z / 12f);
                }

            var triangles = new List<int>();
            for (int j = 0; j < ChunkCells; j++)
                for (int i = 0; i < ChunkCells; i++)
                {
                    float qx = x0 + i * Cell;
                    float qz = z0 + j * Cell;
                    // The Ground plane already covers the meadow, so leave a hole exactly there.
                    bool inMeadow = qx >= -HillTerrain.MeadowHalf - 0.01f && qx + Cell <= HillTerrain.MeadowHalf + 0.01f &&
                                    qz >= -HillTerrain.MeadowHalf - 0.01f && qz + Cell <= HillTerrain.MeadowHalf + 0.01f;
                    if (inMeadow) continue;
                    int a = j * vn + i;
                    int b = (j + 1) * vn + i;
                    int c = (j + 1) * vn + i + 1;
                    int d = j * vn + i + 1;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(a); triangles.Add(c); triangles.Add(d);
                }
            if (triangles.Count == 0) continue;

            var mesh = new Mesh { name = "HillChunk_" + cx + "_" + cz };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateBounds();
            string path = TerrainFolder + "/" + mesh.name + ".asset";
            if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);

            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent.transform, false);
            go.transform.position = new Vector3(x0, 0f, z0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            // Solid ground wherever anyone could walk; the far hills are scenery only.
            if (Mathf.Abs(x0 + span * 0.5f) < 600f && Mathf.Abs(z0 + span * 0.5f) < 600f)
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            tris += triangles.Count / 3;
            made++;
        }
        report.AppendLine("Hills: " + made + " chunks, " + tris + " triangles, heights " + minY.ToString("F1") + " to " +
                          maxY.ToString("F1") + " m, flat meadow hole " + (2f * HillTerrain.MeadowHalf) + " m");
    }

    // ------------------------------------------------------------------ ground material

    static Material FloorMaterial()
    {
        string png = Generated + "/HillGround.png";
        if (!File.Exists(png)) MakeGroundTexture(png);
        string path = Generated + "/HillGround.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new Exception("URP Lit shader not found.");
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetTexture("_BaseMap", MeadowBuild.Import(png, false, false));
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.05f);
        EditorUtility.SetDirty(material);
        return material;
    }

    // Soil colour seen under and between the grass: low, soft variation in grass greens and dry gold,
    // so the hills read as grass-covered where the individual tufts are too far away to see.
    static void MakeGroundTexture(string path)
    {
        const int n = 512;
        var rnd = new System.Random(15);
        var coarse = Lattice(8, rnd);
        var medium = Lattice(32, rnd);
        var fine = Lattice(128, rnd);
        var dry = Lattice(16, rnd);
        var dark = new Color(0.13f, 0.17f, 0.06f);
        var mid = new Color(0.25f, 0.31f, 0.10f);
        var gold = new Color(0.36f, 0.34f, 0.14f);
        var pixels = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = x / (float)n, v = y / (float)n;
                float t = 0.5f * Periodic(coarse, 8, u, v) + 0.3f * Periodic(medium, 32, u, v) + 0.2f * Periodic(fine, 128, u, v);
                var color = Color.Lerp(dark, mid, Mathf.InverseLerp(0.25f, 0.75f, t));
                float g = Mathf.InverseLerp(0.55f, 0.8f, Periodic(dry, 16, u, v)) * 0.5f;
                color = Color.Lerp(color, gold, g);
                float speckle = 0.94f + 0.12f * (float)rnd.NextDouble();
                pixels[y * n + x] = new Color(color.r * speckle, color.g * speckle, color.b * speckle, 1f);
            }
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }

    static float[,] Lattice(int cells, System.Random rnd)
    {
        var grid = new float[cells, cells];
        for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
                grid[x, y] = (float)rnd.NextDouble();
        return grid;
    }

    // Value noise that wraps around, so the texture tiles without seams. u and v are 0..1.
    static float Periodic(float[,] grid, int cells, float u, float v)
    {
        float x = u * cells, y = v * cells;
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        int xa = x0 % cells, ya = y0 % cells;
        int xb = (x0 + 1) % cells, yb = (y0 + 1) % cells;
        float top = Mathf.Lerp(grid[xa, ya], grid[xb, ya], fx);
        float bottom = Mathf.Lerp(grid[xa, yb], grid[xb, yb], fx);
        return Mathf.Lerp(top, bottom, fy);
    }
}
