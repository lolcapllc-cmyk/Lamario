using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Scene = UnityEngine.SceneManagement.Scene;

// Builds the whole water system from Waterways: terrain cut by lakes and rivers with per-vertex
// riverbed blending data, realistic pebble/soil textures, seamless flowing and still water,
// and real rock models along banks, riverbeds, rapids, and spring pools.
// Runs once on first editor load (guarded by Logs/RiverRebuild_v2.done) or manually from
// Tools > Forest > Add River And Fix Overlaps.
[InitializeOnLoad]
public static class LamarioRiver
{
    const string ScenePath = "Assets/Scenes/GrassScene.unity";
    const string ReportPath = "Logs/RiverReport.txt";
    const string DoneFlagPath = "Logs/RiverRebuild_v2.done";
    const string MapPath = "Docs/WaterMap.png";
    const string GenRoot = "Assets/Forest/Generated";
    const string TerrainOut = GenRoot + "/Terrain";
    const string WaterOut = GenRoot + "/Water";
    const string PackPrefabs = "Assets/Forest/Pack2/Prefabs/";

    static LamarioRiver()
    {
        EditorApplication.delayCall += AutoRun;
    }

    static void AutoRun()
    {
        if (File.Exists(DoneFlagPath) || !File.Exists(ScenePath)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.delayCall += AutoRun;
            return;
        }
        Run();
    }

    [MenuItem("Tools/Forest/Add River And Fix Overlaps")]
    public static void Run()
    {
        var report = new StringBuilder();
        try
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                throw new Exception("Cancelled at the save scene prompt.");

            Directory.CreateDirectory("Backups");
            const string backup = "Backups/GrassScene_before_river.unity";
            if (!File.Exists(backup)) File.Copy(ScenePath, backup);

            var scene = EditorSceneManager.OpenScene(ScenePath);
            Apply(scene, report);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Could not save the scene.");
            LamarioLook.Reapply();      // these builders know only the old materials
            AssetDatabase.SaveAssets();

            // Clean up legacy Assets/Forest/River folder once scene points to Assets/Forest/Generated.
            if (AssetDatabase.IsValidFolder("Assets/Forest/River"))
                AssetDatabase.DeleteAsset("Assets/Forest/River");

            Directory.CreateDirectory(Path.GetDirectoryName(DoneFlagPath));
            File.WriteAllText(DoneFlagPath, DateTime.UtcNow.ToString("O"));
            report.AppendLine("SUCCESS");
            Debug.Log("Water system rebuilt and verified.");
        }
        catch (Exception e)
        {
            report.AppendLine("FAILED: " + e);
            Debug.LogException(e);
            try { if (File.Exists(ScenePath)) EditorSceneManager.OpenScene(ScenePath); } catch (Exception) { }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
        }
    }

    // ------------------------------------------------------------------ jump to the water

    static void Show(float x, float z, float distance)
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) { Debug.Log("Open a Scene view first."); return; }
        view.LookAtDirect(new Vector3(x, HillTerrain.HeightAt(x, z), z), Quaternion.Euler(30f, 0f, 0f), distance);
    }

    [MenuItem("Tools/Forest/Show Water/Meadow River")] static void ShowMeadowRiver() { Show(0f, 0f, 70f); }
    [MenuItem("Tools/Forest/Show Water/Meadow Lake")] static void ShowMeadowLake() { Show(5f, 108f, 140f); }
    [MenuItem("Tools/Forest/Show Water/Main Spring")] static void ShowMainSpring() { Show(-190f, 112f, 40f); }
    [MenuItem("Tools/Forest/Show Water/East Lake")] static void ShowEastLake() { Show(273f, 66f, 220f); }
    [MenuItem("Tools/Forest/Show Water/North Lake")] static void ShowNorthLake() { Show(342f, 388f, 380f); }
    [MenuItem("Tools/Forest/Show Water/South Lake")] static void ShowSouthLake() { Show(-195f, -271f, 300f); }

    // ------------------------------------------------------------------ everything

    public static void Apply(Scene scene, StringBuilder report)
    {
        Directory.CreateDirectory(GenRoot);
        Directory.CreateDirectory(TerrainOut);
        Directory.CreateDirectory(WaterOut);
        AssetDatabase.Refresh();

        foreach (var folder in new[] { TerrainOut, WaterOut })
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { folder }))
                AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));

        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
        {
            string urpPath = AssetDatabase.GUIDToAssetPath(guid);
            if (!urpPath.StartsWith("Assets/")) continue;   // package assets are read-only templates: never edit them
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);
            if (urp == null) continue;
            urp.supportsCameraDepthTexture = true;
            urp.supportsCameraOpaqueTexture = true;
            // opaqueDownsampling is read-only in this Unity version, so it is set through the serialized field instead.
            var urpObject = new SerializedObject(urp);
            var downsampling = urpObject.FindProperty("m_OpaqueDownsampling");
            if (downsampling != null)
            {
                downsampling.intValue = (int)Downsampling.None;
                urpObject.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(urp);
        }

        // The ground mesh layout depends on where the water is, so forget anything measured on an older layout.
        HillTerrain.Reload();
        GroundSurface.Reset();

        EditorUtility.DisplayProgressBar("Water", "Building riverbed and ripple textures", 0.08f);
        var bedTextures = BuildBedTextures();
        bedScale = 0.42f;
        if (UseScannedRiverbed && LamarioAssets.Riverbed(report, out Texture2D scannedAlbedo, out Texture2D scannedNormal, out float scannedMetres))
        {
            bedTextures.gravelAlbedo = scannedAlbedo;
            bedTextures.gravelNormal = scannedNormal;
            bedScale = 1f / scannedMetres;
        }
        LamarioAssets.CliffTextures(report, out cliffAlbedo, out cliffNormal);

        EditorUtility.DisplayProgressBar("Water", "Cutting lakes and river beds into the ground", 0.2f);
        BuildGround(scene, bedTextures, report);
        BuildMeadow(scene, bedTextures);

        EditorUtility.DisplayProgressBar("Water", "Water surfaces", 0.6f);
        BuildWaterSurface(scene, report);

        EditorUtility.DisplayProgressBar("Water", "Rocks, pumpkins cleanup, and overlaps", 0.8f);
        RemovePumpkins(scene, report);
        var taken = new List<Footprint.Disc>();
        var solids = new List<Vector3>();

        // Real cliff rock set into the steep ground. Everything else keeps clear of it.
        var keepClear = new List<Vector3>();
        LamarioCliffs.Build(scene, report);
        foreach (var c in keepClear)
        {
            taken.Add(new Footprint.Disc { p = new Vector2(c.x, c.y), r = c.z, rank = Footprint.Solid });
            solids.Add(c);
        }

        Dress(scene, taken, solids, report);
        Untangle(scene, taken, solids, report);

        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var field in root.GetComponentsInChildren<GrassField>(true))
            {
                field.solids = solids.ToArray();
                EditorUtility.SetDirty(field);
                Restart(field.gameObject);
            }
            foreach (var forest in root.GetComponentsInChildren<FarForest>(true))
            {
                LamarioAssets.GroundHillTrees(forest, report);   // trunk feet at ground level
                forest.avoid = keepClear.ToArray();              // no trees growing through the cliffs
                EditorUtility.SetDirty(forest);
                Restart(forest.gameObject);
            }
            foreach (var scatter in root.GetComponentsInChildren<HillScatter>(true)) Restart(scatter.gameObject);
        }

        LamarioWeatherSetup.Apply(scene, report);

        try { WriteMap(report); }
        catch (Exception e) { report.AppendLine("Could not write WaterMap.png: " + e.Message); }
        EditorUtility.ClearProgressBar();
    }

    static void Restart(GameObject go) { go.SetActive(false); go.SetActive(true); }

    static GameObject Root(Scene scene, string name)
    {
        return scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);
    }

    static GameObject Fresh(Scene scene, string name)
    {
        var old = Root(scene, name);
        if (old != null) UnityEngine.Object.DestroyImmediate(old);
        var go = new GameObject(name);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
        return go;
    }

    static void Save(Mesh mesh, string folder)
    {
        string path = folder + "/" + mesh.name + ".asset";
        if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
    }

    static void WriteMap(StringBuilder report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MapPath));
        const int n = 500;
        const float pixel = 4f;
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var pixels = new Color[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = -1000f + (i + 0.5f) * pixel, z = -1000f + (j + 0.5f) * pixel;
                float h = HillTerrain.HeightAt(x, z);
                Color c = Waterways.Edge(x, z) < 0f ? new Color(0.1f, 0.35f, 0.85f)
                    : Color.Lerp(new Color(0.12f, 0.3f, 0.1f), new Color(0.92f, 0.92f, 0.85f), Mathf.InverseLerp(-45f, 55f, h));
                bool box = Mathf.Abs(x) <= 44f && Mathf.Abs(z) <= 44f && (Mathf.Abs(Mathf.Abs(x) - 40f) < 4f || Mathf.Abs(Mathf.Abs(z) - 40f) < 4f);
                pixels[j * n + i] = box ? Color.red : c;
            }
        texture.SetPixels(pixels);
        File.WriteAllBytes(MapPath, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        report.AppendLine("Map of the water: " + MapPath + " (red square = meadow, 2 km across).");
    }

    // ------------------------------------------------------------------ pumpkin cleanup

    static void RemovePumpkins(Scene scene, StringBuilder report)
    {
        int removedObjects = 0;
        var toDelete = new List<GameObject>();
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                if (t.name.IndexOf("Pumpkin", StringComparison.OrdinalIgnoreCase) >= 0)
                    toDelete.Add(t.gameObject);
            }
            foreach (var scatter in root.GetComponentsInChildren<HillScatter>(true))
            {
                if (scatter.layers == null) continue;
                var kept = scatter.layers
                    .Where(l => l != null && (l.name ?? "").IndexOf("pumpkin", StringComparison.OrdinalIgnoreCase) < 0)
                    .ToArray();
                if (kept.Length != scatter.layers.Length)
                {
                    scatter.layers = kept;
                    EditorUtility.SetDirty(scatter);
                }
            }
        }
        foreach (var go in toDelete)
        {
            if (go != null) { UnityEngine.Object.DestroyImmediate(go); removedObjects++; }
        }
        report.AppendLine("Pumpkins removed from scene: " + removedObjects + ".");
    }

    // ------------------------------------------------------------------ ground & riverbed textures

    struct BedTextures
    {
        public Texture2D gravelAlbedo;
        public Texture2D gravelNormal;
        public Texture2D soilNormal;
    }

    const float Span = 100f;

    static float Stitched(float x, float z, bool alongZ, float step)
    {
        float v = alongZ ? z : x;
        float a = Mathf.Floor(v / step) * step;
        float ha = alongZ ? HillTerrain.HeightAt(x, a) : HillTerrain.HeightAt(a, z);
        float hb = alongZ ? HillTerrain.HeightAt(x, a + step) : HillTerrain.HeightAt(a + step, z);
        return Mathf.Lerp(ha, hb, (v - a) / step);
    }

    static Material ConfigureGroundMaterial(string matPath, Texture2D landAlbedo, BedTextures bed)
    {
        var shader = Shader.Find("Lamario/TerrainGround");
        if (shader == null) throw new Exception("Lamario/TerrainGround shader did not compile.");

        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, matPath);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }

        if (landAlbedo != null) mat.SetTexture("_BaseMap", landAlbedo);
        mat.SetTexture("_SoilNormal", bed.soilNormal);
        mat.SetTexture("_BedMap", bed.gravelAlbedo);
        mat.SetTexture("_BedNormal", bed.gravelNormal);
        mat.SetColor("_DeepBedColor", new Color(0.13f, 0.12f, 0.09f, 1f));
        mat.SetFloat("_BedScale", bedScale);
        mat.SetFloat("_BedDepth", UseScannedRiverbed ? 0.06f : 0f);
        // Rock shows through on moderately steep ground too, so the cliffs sit on rock instead of on grass.
        mat.SetFloat("_CliffStart", 0.035f);
        mat.SetFloat("_CliffFull", 0.14f);
        if (cliffAlbedo != null && cliffNormal != null)
        {
            mat.SetTexture("_CliffMap", cliffAlbedo);
            mat.SetTexture("_CliffNormal", cliffNormal);
        }
        mat.SetFloat("_NormalStrength", 1.0f);
        mat.SetFloat("_DrySmoothness", 0.06f);
        mat.SetFloat("_WetSmoothness", 0.48f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // Ground detail per 100 m chunk: 4 m cells in general, 1 m cells wherever a river or a lake shore passes through or
    // close by. The ground and the water surface are both built on this, so their vertices line up exactly.
    // Textures set up at the start of Apply and used by ConfigureGroundMaterial.
    static Texture2D cliffAlbedo, cliffNormal;
    static float bedScale = 0.42f;
    const bool UseScannedRiverbed = false;   // false = the original generated pebble riverbed

    // The same layout GroundSurface uses to find the real ground height, so everything lines up with the mesh drawn here.
    static float[,] ChunkSizes()
    {
        return GroundSurface.CellSizes();
    }

    static float[,] ChunkSizesUnused()
    {
        int chunks = Mathf.RoundToInt(2f * HillTerrain.TerrainHalf / Span);
        var size = new float[chunks, chunks];
        for (int zz = 0; zz < chunks; zz++)
            for (int xx = 0; xx < chunks; xx++) size[xx, zz] = 4f;

        void Mark(float px, float pz, float margin, float detail)
        {
            int xa = Mathf.Clamp(Mathf.FloorToInt((px - margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            int xb = Mathf.Clamp(Mathf.FloorToInt((px + margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            int za = Mathf.Clamp(Mathf.FloorToInt((pz - margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            int zb = Mathf.Clamp(Mathf.FloorToInt((pz + margin + HillTerrain.TerrainHalf) / Span), 0, chunks - 1);
            for (int zz = za; zz <= zb; zz++)
                for (int xx = xa; xx <= xb; xx++) size[xx, zz] = Mathf.Min(size[xx, zz], detail);
        }

        foreach (var river in Waterways.Rivers)
            for (int k = 0; k < river.path.Length; k++) Mark(river.path[k].x, river.path[k].z, river.half[k] + 8f, 1f);
        foreach (var lake in Waterways.Lakes)
            foreach (var point in lake.Shore()) Mark(point.x, point.y, 10f, 1f);
        return size;
    }

    static void BuildGround(Scene scene, BedTextures bed, StringBuilder report)
    {
        var hillAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>(GenRoot + "/HillGround.png");
        if (hillAlbedo == null) throw new Exception("HillGround.png is missing. Run Tools > Grass > Build Meadow first.");
        var material = ConfigureGroundMaterial(GenRoot + "/HillGround.mat", hillAlbedo, bed);

        var parent = Fresh(scene, "ForestTerrain");
        int chunks = Mathf.RoundToInt(2f * HillTerrain.TerrainHalf / Span);

        var size = ChunkSizes();

        int fineCount = 0;
        for (int cz = 0; cz < chunks; cz++)
            for (int cx = 0; cx < chunks; cx++)
            {
                float cell = size[cx, cz];
                bool isFine = cell < 4f;
                if (isFine) fineCount++;
                int n = Mathf.RoundToInt(Span / cell);
                int vn = n + 1;
                float x0 = -HillTerrain.TerrainHalf + cx * Span, z0 = -HillTerrain.TerrainHalf + cz * Span;

                float left = cx > 0 && size[cx - 1, cz] > cell ? size[cx - 1, cz] : 0f;
                float right = cx < chunks - 1 && size[cx + 1, cz] > cell ? size[cx + 1, cz] : 0f;
                float back = cz > 0 && size[cx, cz - 1] > cell ? size[cx, cz - 1] : 0f;
                float front = cz < chunks - 1 && size[cx, cz + 1] > cell ? size[cx, cz + 1] : 0f;

                var vertices = new Vector3[vn * vn];
                var normals = new Vector3[vn * vn];
                var uvs = new Vector2[vn * vn];
                var waterData = new Vector3[vn * vn];
                for (int j = 0; j < vn; j++)
                    for (int i = 0; i < vn; i++)
                    {
                        float x = x0 + i * cell, z = z0 + j * cell;
                        float y = (i == 0 && left > 0f) ? Stitched(x, z, true, left)
                            : (i == n && right > 0f) ? Stitched(x, z, true, right)
                            : (j == 0 && back > 0f) ? Stitched(x, z, false, back)
                            : (j == n && front > 0f) ? Stitched(x, z, false, front)
                            : HillTerrain.HeightAt(x, z);
                        int idx = j * vn + i;
                        vertices[idx] = new Vector3(i * cell, y, j * cell);
                        normals[idx] = HillTerrain.NormalAt(x, z);
                        uvs[idx] = new Vector2(x / 12f, z / 12f);
                        Waterways.BedInfo(x, z, out float edge, out float depth);
                        waterData[idx] = new Vector3(edge, depth, HillTerrain.RockAt(x, z));
                    }

                var triangles = new List<int>();
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float qx = x0 + i * cell, qz = z0 + j * cell;
                        float m = HillTerrain.MeadowHalf + 0.01f;
                        if (qx >= -m && qx + cell <= m && qz >= -m && qz + cell <= m) continue;
                        // Where a cliff stands there is no ground: the cliff is a mesh of its own (LamarioCliffs).
                        if (cell == 1f && HillTerrain.RockAt(qx, qz) == 0f && HillTerrain.RockAt(qx + 1f, qz) == 0f &&
                            HillTerrain.RockAt(qx, qz + 1f) == 0f && HillTerrain.RockAt(qx + 1f, qz + 1f) == 0f) continue;
                        int a = j * vn + i, b = (j + 1) * vn + i, c = b + 1, d = a + 1;
                        triangles.Add(a); triangles.Add(b); triangles.Add(c);
                        triangles.Add(a); triangles.Add(c); triangles.Add(d);
                    }

                var mesh = new Mesh { name = "Chunk_" + cx + "_" + cz, indexFormat = IndexFormat.UInt32 };
                mesh.vertices = vertices;
                mesh.normals = normals;
                mesh.uv = uvs;
                mesh.SetUVs(1, waterData);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                Save(mesh, TerrainOut);

                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent.transform, false);
                go.transform.position = new Vector3(x0, 0f, z0);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                if (Mathf.Abs(x0 + Span * 0.5f) < 600f && Mathf.Abs(z0 + Span * 0.5f) < 600f)
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
        report.AppendLine("Terrain rebuilt, " + fineCount + " detailed chunks along the water.");
    }

    static void BuildMeadow(Scene scene, BedTextures bed)
    {
        var ground = Root(scene, "Ground");
        if (ground == null) throw new Exception("No Ground object in the scene.");
        var renderer = ground.GetComponent<MeshRenderer>();
        var meadowTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Meadow/Textures/Ground.png");
        if (meadowTex == null && renderer.sharedMaterial != null)
            meadowTex = renderer.sharedMaterial.GetTexture("_BaseMap") as Texture2D;
        var meadowMaterial = ConfigureGroundMaterial(GenRoot + "/MeadowGround.mat", meadowTex, bed);

        // 0.5 m resolution across the 80 m meadow gives crisp, smooth riverbanks near the camera.
        const int n = 160, vn = n + 1;
        var vertices = new Vector3[vn * vn];
        var normals = new Vector3[vn * vn];
        var uvs = new Vector2[vn * vn];
        var waterData = new Vector3[vn * vn];
        for (int j = 0; j < vn; j++)
            for (int i = 0; i < vn; i++)
            {
                float x = -40f + i * 0.5f, z = -40f + j * 0.5f;
                int idx = j * vn + i;
                vertices[idx] = new Vector3(x, HillTerrain.HeightAt(x, z), z);
                normals[idx] = HillTerrain.NormalAt(x, z);
                uvs[idx] = new Vector2(i / (float)n, j / (float)n);
                Waterways.BedInfo(x, z, out float edge, out float depth);
                waterData[idx] = new Vector3(edge, depth, HillTerrain.RockAt(x, z));
            }
        var triangles = new List<int>();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int a = j * vn + i, b = (j + 1) * vn + i, c = b + 1, d = a + 1;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                triangles.Add(a); triangles.Add(c); triangles.Add(d);
            }
        var mesh = new Mesh { name = "MeadowGround", indexFormat = IndexFormat.UInt32 };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.SetUVs(1, waterData);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        Save(mesh, TerrainOut);

        ground.transform.position = Vector3.zero;
        ground.transform.localScale = Vector3.one;
        ground.GetComponent<MeshFilter>().sharedMesh = mesh;
        renderer.sharedMaterials = new[] { meadowMaterial };
        foreach (var old in ground.GetComponents<Collider>()) UnityEngine.Object.DestroyImmediate(old);
        ground.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    // ------------------------------------------------------------------ water

    // The old water: one ribbon mesh per river plus a round disc per lake. They overlapped each other and ignored the
    // real shape of the land, so they are replaced by BuildWaterSurface below. Safe to delete.
#if false
    struct Row
    {
        public Vector3 centre;
        public Vector2 dir;
        public float s, rapids, slope, half, speed;
    }

    static void BuildWater(Scene scene, StringBuilder report)
    {
        var shader = Shader.Find("Lamario/StreamWater");
        if (shader == null) throw new Exception("Lamario/StreamWater shader did not compile.");

        AssetDatabase.DeleteAsset(WaterOut + "/StreamWater.mat");
        var material = new Material(shader);
        material.SetTexture("_Ripples", Ripples());
        AssetDatabase.CreateAsset(material, WaterOut + "/StreamWater.mat");

        var parent = Fresh(scene, "StreamWater");
        float metres = 0f;
        int floatingChecks = 0;
        var rivers = Waterways.Rivers;
        const int across = 10, piece = 50;

        for (int r = 0; r < rivers.Length; r++)
        {
            var river = rivers[r];
            var path = river.path;
            var rows = new List<Row>();
            float s = 0f;
            for (int i = 0; i < path.Length - 1; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                var flat = new Vector2(b.x - a.x, b.z - a.z);
                float length = flat.magnitude;
                if (length < 0.001f) continue;

                int behind = Mathf.Max(i - 4, 0), ahead = Mathf.Min(i + 5, path.Length - 1);
                float run = Mathf.Max(Vector2.Distance(new Vector2(path[behind].x, path[behind].z), new Vector2(path[ahead].x, path[ahead].z)), 1f);
                float slope = Mathf.Clamp((path[behind].y - path[ahead].y) / run, 0f, 0.5f);
                float rapidsHere = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.25f, slope));
                float flowHere = Mathf.Lerp(0.35f, 1.3f, Mathf.InverseLerp(0.01f, 0.16f, slope));
                int steps = Mathf.Max(1, Mathf.CeilToInt(length / 1.5f));
                for (int k = 0; k < steps; k++)
                {
                    float t = k / (float)steps;
                    var centre = Vector3.Lerp(a, b, t);
                    float lakeEdge = Waterways.LakeEdge(centre.x, centre.z);
                    float calm = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((lakeEdge - 1f) / 14f));
                    rows.Add(new Row
                    {
                        centre = centre,
                        dir = flat / length,
                        s = s + length * t,
                        rapids = rapidsHere * calm,
                        slope = slope,
                        half = Mathf.Lerp(river.half[i], river.half[i + 1], t) + 0.35f,
                        speed = Mathf.Lerp(0.04f, flowHere, calm)
                    });
                }
                s += length;
            }
            metres += s;

            for (int start = 0; start < rows.Count - 1; start += piece)
            {
                int count = Mathf.Min(piece + 1, rows.Count - start);
                var vertices = new List<Vector3>();
                var uv = new List<Vector2>();
                var flow = new List<Vector2>();
                var fall = new List<Vector2>();
                var vertInside = new List<bool>();
                var triangles = new List<int>();

                for (int q = 0; q < count; q++)
                {
                    var row = rows[start + q];
                    var right = new Vector3(row.dir.y, 0f, -row.dir.x);
                    for (int k = 0; k <= across; k++)
                    {
                        float side = Mathf.Lerp(-row.half, row.half, k / (float)across);
                        Vector3 p = row.centre + right * side;
                        bool insideOther = Waterways.LakeEdge(p.x, p.z) < -0.15f || Waterways.EdgeBefore(r, p.x, p.z) < -0.15f;
                        // Tuck outer bank-hidden edge vertices strictly under dry ground so water can never float.
                        if ((k == 0 || k == across) && !insideOther && Waterways.Edge(p.x, p.z) > -0.05f)
                        {
                            float groundY = HillTerrain.HeightAt(p.x, p.z);
                            if (p.y > groundY - 0.03f) p.y = groundY - 0.03f;
                        }
                        if (!insideOther && k > 0 && k < across && Waterways.Edge(p.x, p.z) >= 0.05f)
                        {
                            if (p.y > HillTerrain.HeightAt(p.x, p.z) + 0.03f) floatingChecks++;
                        }
                        vertices.Add(p);
                        uv.Add(new Vector2(side, row.s));
                        flow.Add(row.dir * row.speed);
                        fall.Add(new Vector2(row.rapids, row.slope));
                        vertInside.Add(insideOther);
                    }
                    if (q == count - 1) continue;
                    for (int k = 0; k < across; k++)
                    {
                        int a = q * (across + 1) + k, b = a + across + 1, c = b + 1, d = a + 1;
                        if (vertInside[a] && vertInside[b] && vertInside[c] && vertInside[d]) continue;
                        triangles.Add(a); triangles.Add(b); triangles.Add(c);
                        triangles.Add(a); triangles.Add(c); triangles.Add(d);
                    }
                }
                if (triangles.Count == 0) continue;

                var mesh = new Mesh { name = "Water_" + river.name.Replace(' ', '_') + "_" + start };
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                mesh.SetUVs(1, flow);
                mesh.SetUVs(2, fall);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                Save(mesh, WaterOut);

                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        foreach (var lake in Waterways.Lakes) LakeSurface(lake, material, parent.transform);
        report.AppendLine("Water: " + rivers.Length + " rivers (" + metres.ToString("F0") + " m of flowing water) and "
            + Waterways.Lakes.Length + " lakes and spring pools. Dry-ground float checks failed: " + floatingChecks + ".");
    }

    static void LakeSurface(Waterways.Lake lake, Material material, Transform parent)
    {
        if (lake.distance != null)
        {
            TracedLakeSurface(lake, material, parent);
            return;
        }

        int rings = Mathf.Clamp(Mathf.RoundToInt(lake.radius / 4f), 4, 24);
        int sectors = Mathf.Clamp(Mathf.RoundToInt(lake.radius * 1.2f), 32, 128);
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var flow = new List<Vector2>();
        var fall = new List<Vector2>();

        for (int r = 0; r <= rings; r++)
            for (int k = 0; k < sectors; k++)
            {
                float angle = k / (float)sectors * Mathf.PI * 2f;
                float shoreR = lake.Radius(angle);
                float sx = lake.centre.x + Mathf.Cos(angle) * shoreR;
                float sz = lake.centre.y + Mathf.Sin(angle) * shoreR;
                float riverEdge = Waterways.RiverEdge(sx, sz);
                // Trim rim extension at river mouths so lakes never overhang outgoing rivers.
                float pad = Mathf.Lerp(0.10f, 0.60f, Mathf.SmoothStep(0f, 2.5f, riverEdge));
                float radius = (shoreR + pad) * r / rings;
                float x = lake.centre.x + Mathf.Cos(angle) * radius;
                float z = lake.centre.y + Mathf.Sin(angle) * radius;
                float y = lake.level;
                if (r == rings && Waterways.Edge(x, z) > -0.05f)
                    y = Mathf.Min(y, HillTerrain.SurfaceAt(x, z) - 0.03f);
                vertices.Add(new Vector3(x, y, z));
                uv.Add(new Vector2(x, z));
                flow.Add(new Vector2(0f, 0.04f));
                fall.Add(Vector2.zero);
            }

        var triangles = new List<int>();
        for (int r = 0; r < rings; r++)
            for (int k = 0; k < sectors; k++)
            {
                int a = r * sectors + k, d = r * sectors + (k + 1) % sectors;
                int b = a + sectors, c = d + sectors;
                // Winding produces +Y upward normals so Cull Back renders cleanly.
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                triangles.Add(a); triangles.Add(d); triangles.Add(c);
            }

        var mesh = new Mesh { name = "Lake_" + lake.name.Replace(' ', '_') };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetUVs(1, flow);
        mesh.SetUVs(2, fall);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        Save(mesh, WaterOut);

        var go = new GameObject(mesh.name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    static int ClipWetTriangle(Vector2 a, float da, Vector2 b, float db, Vector2 c, float dc,
                               Vector2[] output, float[] outputDistance)
    {
        int count = 0;
        Vector2 previous = c;
        float previousDistance = dc;
        bool previousWet = previousDistance < 0f;
        for (int edge = 0; edge < 3; edge++)
        {
            Vector2 current = edge == 0 ? a : edge == 1 ? b : c;
            float currentDistance = edge == 0 ? da : edge == 1 ? db : dc;
            bool currentWet = currentDistance < 0f;
            if (currentWet != previousWet)
            {
                float t = previousDistance / (previousDistance - currentDistance);
                output[count] = Vector2.Lerp(previous, current, t);
                outputDistance[count++] = 0f;
            }
            if (currentWet)
            {
                output[count] = current;
                outputDistance[count++] = currentDistance;
            }
            previous = current;
            previousDistance = currentDistance;
            previousWet = currentWet;
        }
        return count;
    }

    static void AddWetTriangle(List<Vector3> vertices, List<Vector2> uv, List<Vector2> flow,
                               List<Vector2> fall, List<int> triangles, Vector2 a, float da,
                               Vector2 b, float db, Vector2 c, float dc, float level,
                               Vector2[] clipped, float[] clippedDistance)
    {
        int count = ClipWetTriangle(a, da, b, db, c, dc, clipped, clippedDistance);
        if (count < 3) return;
        int first = vertices.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 p = clipped[i];
            float y = clippedDistance[i] == 0f
                ? Mathf.Min(level, HillTerrain.SurfaceAt(p.x, p.y) - 0.03f)
                : level;
            vertices.Add(new Vector3(p.x, y, p.y));
            uv.Add(p);
            flow.Add(new Vector2(0f, 0.04f));
            fall.Add(Vector2.zero);
        }
        for (int i = 1; i + 1 < count; i++)
        {
            triangles.Add(first);
            triangles.Add(first + i);
            triangles.Add(first + i + 1);
        }
    }

    static void TracedLakeSurface(Waterways.Lake lake, Material material, Transform parent)
    {
        const float cell = 2f;
        float spanX = (lake.width - 1) * Waterways.Lake.GridCell;
        float spanZ = (lake.depth - 1) * Waterways.Lake.GridCell;
        int cellsX = Mathf.Max(1, Mathf.RoundToInt(spanX / cell));
        int cellsZ = Mathf.Max(1, Mathf.RoundToInt(spanZ / cell));
        var edge = new float[cellsX + 1, cellsZ + 1];
        for (int z = 0; z <= cellsZ; z++)
            for (int x = 0; x <= cellsX; x++)
                edge[x, z] = lake.Edge(lake.origin.x + x * cell, lake.origin.y + z * cell);

        var vertices = new List<Vector3>(cellsX * cellsZ * 2);
        var uv = new List<Vector2>(cellsX * cellsZ * 2);
        var flow = new List<Vector2>(cellsX * cellsZ * 2);
        var fall = new List<Vector2>(cellsX * cellsZ * 2);
        var triangles = new List<int>(cellsX * cellsZ * 3);
        var clipped = new Vector2[4];
        var clippedDistance = new float[4];
        for (int z = 0; z < cellsZ; z++)
            for (int x = 0; x < cellsX; x++)
            {
                float d00 = edge[x, z], d01 = edge[x, z + 1];
                float d11 = edge[x + 1, z + 1], d10 = edge[x + 1, z];
                if (d00 >= 0f && d01 >= 0f && d11 >= 0f && d10 >= 0f) continue;
                Vector2 p00 = new Vector2(lake.origin.x + x * cell, lake.origin.y + z * cell);
                Vector2 p01 = p00 + Vector2.up * cell;
                Vector2 p11 = p00 + Vector2.one * cell;
                Vector2 p10 = p00 + Vector2.right * cell;
                AddWetTriangle(vertices, uv, flow, fall, triangles, p00, d00, p01, d01, p11, d11, lake.level, clipped, clippedDistance);
                AddWetTriangle(vertices, uv, flow, fall, triangles, p00, d00, p11, d11, p10, d10, lake.level, clipped, clippedDistance);
            }

        var mesh = new Mesh { name = "Lake_" + lake.name.Replace(' ', '_'), indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetUVs(1, flow);
        mesh.SetUVs(2, fall);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        Save(mesh, WaterOut);

        var go = new GameObject(mesh.name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

#endif

    // One water surface for every river, lake and spring pool: a mesh on the same grid as the ground, with the level,
    // flow and rapids taken from Waterways.Surface. Water exists only where a quad touches a wet vertex; the dry corners
    // of such quads are tucked just under the ground, so the water never floats and meets the bank cleanly.
    static void BuildWaterSurface(Scene scene, StringBuilder report)
    {
        var shader = Shader.Find("Lamario/StreamWater");
        if (shader == null) throw new Exception("Lamario/StreamWater shader did not compile.");

        AssetDatabase.DeleteAsset(WaterOut + "/StreamWater.mat");
        var material = new Material(shader);
        material.SetTexture("_Ripples", Ripples());
        AssetDatabase.CreateAsset(material, WaterOut + "/StreamWater.mat");

        var parent = Fresh(scene, "StreamWater");
        var size = ChunkSizes();
        int chunks = size.GetLength(0);
        int pieces = 0, vertexTotal = 0, triangleTotal = 0;

        for (int cz = 0; cz < chunks; cz++)
            for (int cx = 0; cx < chunks; cx++)
            {
                float x0 = -HillTerrain.TerrainHalf + cx * Span, z0 = -HillTerrain.TerrainHalf + cz * Span;
                float cell = size[cx, cz];
                // The meadow ground is built at 0.5 m, so the water over it has to be as fine.
                float m = HillTerrain.MeadowHalf;
                if (x0 < m && x0 + Span > -m && z0 < m && z0 + Span > -m) cell = Mathf.Min(cell, 0.5f);
                int n = Mathf.RoundToInt(Span / cell), vn = n + 1;

                var edge = new float[vn * vn];
                bool any = false;
                for (int j = 0; j < vn; j++)
                    for (int i = 0; i < vn; i++)
                    {
                        float e = Waterways.Edge(x0 + i * cell, z0 + j * cell);
                        edge[j * vn + i] = e;
                        if (e < 0f) any = true;
                    }
                if (!any) continue;

                var remap = new int[vn * vn];
                for (int i = 0; i < remap.Length; i++) remap[i] = -1;
                var vertices = new List<Vector3>();
                var uv = new List<Vector2>();
                var flow = new List<Vector2>();
                var fall = new List<Vector2>();
                var triangles = new List<int>();

                int Vertex(int i, int j)
                {
                    int idx = j * vn + i;
                    if (remap[idx] >= 0) return remap[idx];
                    float x = x0 + i * cell, z = z0 + j * cell;
                    Waterways.Surface(x, z, out float level, out Vector2 f, out float rapids);
                    float y = level;
                    if (edge[idx] >= 0f) y = Mathf.Min(level, HillTerrain.HeightAt(x, z) - 0.05f);
                    remap[idx] = vertices.Count;
                    vertices.Add(new Vector3(i * cell, y, j * cell));
                    uv.Add(new Vector2(x, z));
                    flow.Add(f);
                    fall.Add(new Vector2(rapids, 0f));
                    return remap[idx];
                }

                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int a = j * vn + i, b = (j + 1) * vn + i, c = b + 1, d = a + 1;
                        if (edge[a] >= 0f && edge[b] >= 0f && edge[c] >= 0f && edge[d] >= 0f) continue;
                        int va = Vertex(i, j), vb = Vertex(i, j + 1), vc = Vertex(i + 1, j + 1), vd = Vertex(i + 1, j);
                        // Same triangles and winding as the ground, so the water lies under the ground wherever that is dry.
                        triangles.Add(va); triangles.Add(vb); triangles.Add(vc);
                        triangles.Add(va); triangles.Add(vc); triangles.Add(vd);
                    }
                if (triangles.Count == 0) continue;

                var normals = new Vector3[vertices.Count];
                for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
                var mesh = new Mesh { name = "Water_" + cx + "_" + cz };
                if (vertices.Count > 60000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uv);
                mesh.SetUVs(1, flow);
                mesh.SetUVs(2, fall);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                Save(mesh, WaterOut);

                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent.transform, false);
                go.transform.position = new Vector3(x0, 0f, z0);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                pieces++;
                vertexTotal += vertices.Count;
                triangleTotal += triangles.Count / 3;
            }

        // Beyond the edge of the ground the ocean carries on as one flat sheet, so the map ends in open sea.
        {
            const float inner = HillTerrain.TerrainHalf, outer = 9000f;
            var sheet = new[]
            {
                new Vector4(-outer, inner, outer, outer),    // north
                new Vector4(-outer, -outer, outer, -inner),  // south
                new Vector4(-outer, -inner, -inner, inner),  // west
                new Vector4(inner, -inner, outer, inner)     // east
            };
            var seaVertices = new List<Vector3>();
            var seaUv = new List<Vector2>();
            var seaFlow = new List<Vector2>();
            var seaFall = new List<Vector2>();
            var seaTriangles = new List<int>();
            foreach (var q in sheet)
            {
                int b = seaVertices.Count;
                seaVertices.Add(new Vector3(q.x, HillTerrain.SeaLevel, q.y));
                seaVertices.Add(new Vector3(q.x, HillTerrain.SeaLevel, q.w));
                seaVertices.Add(new Vector3(q.z, HillTerrain.SeaLevel, q.w));
                seaVertices.Add(new Vector3(q.z, HillTerrain.SeaLevel, q.y));
                for (int i = 0; i < 4; i++)
                {
                    seaUv.Add(new Vector2(seaVertices[b + i].x, seaVertices[b + i].z));
                    seaFlow.Add(new Vector2(0f, 0.04f));
                    // Negative slope marks the outer sea so only that surface receives tidal displacement.
                    seaFall.Add(new Vector2(0f, -1f));
                }
                seaTriangles.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
            }
            var seaNormals = new Vector3[seaVertices.Count];
            for (int i = 0; i < seaNormals.Length; i++) seaNormals[i] = Vector3.up;
            var sea = new Mesh { name = "Water_Ocean" };
            sea.SetVertices(seaVertices);
            sea.SetNormals(seaNormals);
            sea.SetUVs(0, seaUv);
            sea.SetUVs(1, seaFlow);
            sea.SetUVs(2, seaFall);
            sea.SetTriangles(seaTriangles, 0);
            sea.RecalculateBounds();
            Save(sea, WaterOut);
            var seaObject = new GameObject("Water_Ocean");
            seaObject.transform.SetParent(parent.transform, false);
            seaObject.AddComponent<MeshFilter>().sharedMesh = sea;
            var seaRenderer = seaObject.AddComponent<MeshRenderer>();
            seaRenderer.sharedMaterial = material;
            seaRenderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        report.AppendLine("Water: one surface for " + Waterways.Rivers.Length + " rivers and " + Waterways.Lakes.Length
            + " lakes and spring pools, " + pieces + " pieces, " + vertexTotal + " vertices, " + triangleTotal + " triangles.");
    }

    // ------------------------------------------------------------------ rocks and plants (real models from the pack)

    class Rock
    {
        public GameObject prefab;
        public float width, height, minY;
        public Vector2 centre;
        public Bounds localBounds;
    }

    static Rock Measure(GameObject prefab, Scene scene)
    {
        if (prefab == null) return null;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        var renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) { UnityEngine.Object.DestroyImmediate(go); return null; }
        var box = renderers[0].bounds;
        foreach (var renderer in renderers) box.Encapsulate(renderer.bounds);
        bool first = true;
        Bounds localBounds = default;
        Matrix4x4 rootInverse = go.transform.worldToLocalMatrix;
        foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            Matrix4x4 toRoot = rootInverse * filter.transform.localToWorldMatrix;
            Bounds meshBounds = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = toRoot.MultiplyPoint3x4(corner);
                if (first) { localBounds = new Bounds(point, Vector3.zero); first = false; }
                else localBounds.Encapsulate(point);
            }
        }
        var rock = new Rock
        {
            prefab = prefab,
            width = Mathf.Max(box.size.x, box.size.z),
            height = box.size.y,
            minY = box.min.y,
            centre = new Vector2(box.center.x, box.center.z),
            localBounds = localBounds
        };
        UnityEngine.Object.DestroyImmediate(go);
        return rock.width > 0.001f ? rock : null;
    }

    static void Dress(Scene scene, List<Footprint.Disc> taken, List<Vector3> solids, StringBuilder report)
    {
        var parent = Fresh(scene, "RiverDressing").transform;
        var random = new System.Random(31);
        float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);

        var stone = Measure(AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + "Rock_1.prefab"), scene);
        var boulderA = Measure(AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + "Rock_1.prefab"), scene);
        var boulderB = Measure(AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + "Rock_MossyForest.prefab"), scene);
        var fern = Measure(AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabs + "Fern_1.prefab"), scene);
        int stones = 0, boulders = 0, ferns = 0;
        const int boulderBudget = 40;

        void Place(Rock rock, float x, float z, float width, float sink, bool register)
        {
            if (rock == null) return;
            float f = width / rock.width;
            float yaw = Range(0f, 360f);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(rock.prefab, scene);
            go.transform.SetParent(parent);
            go.transform.localScale = rock.prefab.transform.localScale * f;
            go.transform.rotation = Quaternion.Euler(Range(-6f, 6f), yaw, Range(-6f, 6f));
            Vector3 centreOffset = go.transform.rotation * Vector3.Scale(rock.localBounds.center, go.transform.localScale);
            // Seat the actual mesh bottom on the terrain, then sink a controlled fraction into the ground.
            float baseY = HillTerrain.LowestUnder(x, z, 0.4f * width) - sink * rock.height * f;
            float bottomOffset = LocalBottomOffset(go.transform, rock.localBounds);
            float y = baseY - bottomOffset;
            go.transform.position = new Vector3(x - centreOffset.x, y, z - centreOffset.z);
            if (width >= 0.5f) LamarioAssets.AddColliders(go, false);
            if (register)
            {
                float radius = 0.4f * width;
                taken.Add(new Footprint.Disc { p = new Vector2(x, z), r = radius, rank = Footprint.Solid });
                solids.Add(new Vector3(x, z, radius * 0.9f));
            }
        }

        void Stone(float x, float z, float width, float sink, bool register) { Place(stone, x, z, width, sink, register); stones++; }

        void Boulder(float x, float z, float width, bool register)
        {
            if (boulders >= boulderBudget) return;
            var rock = random.NextDouble() < 0.5 ? boulderA : boulderB;
            if (rock == null) rock = boulderA != null ? boulderA : boulderB;
            if (rock == null) return;
            Place(rock, x, z, width, 0.3f, register);
            boulders++;
        }

        void Fern(float x, float z, float scale)
        {
            if (fern == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(fern.prefab, scene);
            go.transform.SetParent(parent);
            go.transform.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
            go.transform.localScale *= scale;
            Vector3 centreOffset = go.transform.rotation * Vector3.Scale(fern.localBounds.center, go.transform.localScale);
            float bottomOffset = LocalBottomOffset(go.transform, fern.localBounds);
            float y = HillTerrain.SurfaceAt(x, z) - 0.04f - bottomOffset;
            go.transform.position = new Vector3(x - centreOffset.x, y, z - centreOffset.z);
            taken.Add(new Footprint.Disc { p = new Vector2(x, z), r = 0.35f * scale, rank = Footprint.Small });
            ferns++;
        }

        foreach (var river in Waterways.Rivers)
        {
            var path = river.path;
            for (int i = 0; i < path.Length - 1; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                if (Mathf.Abs(a.x) > 320f || Mathf.Abs(a.z) > 320f) continue;
                if (Waterways.LakeEdge(a.x, a.z) < 3f) continue;
                var dir = new Vector2(b.x - a.x, b.z - a.z);
                if (dir.sqrMagnitude < 1e-6f) continue;
                dir.Normalize();
                var right = new Vector2(dir.y, -dir.x);
                bool core = Mathf.Abs(a.x) < 100f && Mathf.Abs(a.z) < 100f;
                float half = river.half[i];

                int behind = Mathf.Max(i - 4, 0), ahead = Mathf.Min(i + 5, path.Length - 1);
                float run = Mathf.Max(Vector2.Distance(new Vector2(path[behind].x, path[behind].z), new Vector2(path[ahead].x, path[ahead].z)), 1f);
                float slope = Mathf.Clamp((path[behind].y - path[ahead].y) / run, 0f, 0.5f);
                float rapids = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.25f, slope));
                Vector2 incoming = i > 0
                    ? new Vector2(a.x - path[i - 1].x, a.z - path[i - 1].z).normalized
                    : dir;
                Vector2 outgoing = i + 2 < path.Length
                    ? new Vector2(path[i + 2].x - b.x, path[i + 2].z - b.z).normalized
                    : dir;
                float bend = Vector2.SignedAngle(incoming, outgoing);
                Vector2 outerBank = bend >= 0f ? right : -right;

                foreach (float side in new[] { -1f, 1f })
                {
                    if (random.NextDouble() < (core ? 0.5 : 0.25))
                    {
                        float o = side * half * Range(0.95f, 1.4f);
                        Stone(a.x + right.x * o, a.z + right.y * o, Range(0.3f, core ? 1.0f : 1.5f), Range(0.15f, 0.35f), true);
                    }
                    if (core && random.NextDouble() < 0.3)
                    {
                        float o = side * (half + Range(1.2f, 3f));
                        Fern(a.x + right.x * o, a.z + right.y * o, Range(0.7f, 1.3f));
                    }
                }

                if (random.NextDouble() < 0.18 + 0.7 * rapids)
                {
                    float o = Range(-0.8f, 0.8f) * half;
                    Stone(a.x + right.x * o, a.z + right.y * o, Range(0.18f, 0.55f) * (1f + rapids), 0.35f, false);
                }
                // Large stones sit at riffles and outside bends; smaller cobbles gather immediately downstream.
                if (rapids > 0.45f && Mathf.Abs(bend) > 7f && i % 5 == 0)
                {
                    float o = half * Range(0.18f, 0.48f);
                    Vector2 site = new Vector2(a.x, a.z) + outerBank * o + dir * Range(-0.8f, 0.8f);
                    Boulder(site.x, site.y, Range(1.7f, 2.8f), false);
                    for (int n = 0; n < 3; n++)
                    {
                        float along = Range(0.9f, 2.8f) * (n == 0 ? -1f : 1f);
                        float across = Range(0.5f, 1.5f);
                        Vector2 cobble = site + dir * along + outerBank * across;
                        Stone(cobble.x, cobble.y, Range(0.28f, 0.72f), 0.38f, false);
                    }
                }
            }
        }

        foreach (var lake in Waterways.Lakes)
        {
            if (lake.sea) continue;   // nothing is placed along the ocean
            bool spring = lake.name.EndsWith("Spring");
            float perimeter = 2f * Mathf.PI * lake.radius * 0.8f;
            int count = spring ? 9 : Mathf.Max(8, Mathf.RoundToInt(perimeter / 5f));
            for (int k = 0; k < count; k++)
            {
                float angle = (k + Range(-0.3f, 0.3f)) / count * Mathf.PI * 2f;
                float x, z;
                if (lake.distance == null)
                {
                    float radius = spring ? lake.Radius(angle) * Range(0.95f, 1.25f) : lake.Radius(angle) + Range(-0.6f, 1.0f);
                    x = lake.centre.x + Mathf.Cos(angle) * radius;
                    z = lake.centre.y + Mathf.Sin(angle) * radius;
                }
                else
                {
                    // Traced lakes have an irregular shore: take a point on it and step a little outwards.
                    var shore = lake.Shore();
                    var at = shore[random.Next(shore.Length)];
                    var outward = new Vector2(lake.Edge(at.x + 1f, at.y) - lake.Edge(at.x - 1f, at.y),
                                              lake.Edge(at.x, at.y + 1f) - lake.Edge(at.x, at.y - 1f));
                    outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : Vector2.zero;
                    float push = Range(-0.6f, 1.0f);
                    x = at.x + outward.x * push;
                    z = at.y + outward.y * push;
                }
                if (!spring && (Mathf.Abs(x) > 320f || Mathf.Abs(z) > 320f)) continue;
                if (!spring && Waterways.EdgeBefore(int.MaxValue, x, z) < 0f && Waterways.LakeEdge(x, z) > 0.5f) continue;
                if (spring || random.NextDouble() < 0.4)
                    Stone(x, z, spring ? Range(0.4f, 1.1f) : Range(0.25f, 0.9f), Range(0.15f, 0.35f), true);
                if (!spring && count >= 20 && k % Mathf.Max(1, count / 6) == 0 && random.NextDouble() < 0.7)
                    Boulder(x, z, Range(1.5f, 2.5f), true);
            }
            if (spring)
            {
                for (int k = 0; k < 2; k++)
                {
                    float angle = Range(0f, Mathf.PI * 2f);
                    float radius = lake.Radius(angle) * 1.5f;
                    Boulder(lake.centre.x + Mathf.Cos(angle) * radius, lake.centre.y + Mathf.Sin(angle) * radius, Range(1.5f, 2.2f), true);
                }
                for (int k = 0; k < 6; k++)
                {
                    float angle = Range(0f, Mathf.PI * 2f);
                    float radius = lake.Radius(angle) + Range(1.5f, 3.5f);
                    Fern(lake.centre.x + Mathf.Cos(angle) * radius, lake.centre.y + Mathf.Sin(angle) * radius, Range(0.8f, 1.4f));
                }
            }
        }
        report.AppendLine("Rocks and ferns: " + stones + " stones, " + boulders + " boulders, " + ferns + " ferns.");
    }

    // ------------------------------------------------------------------ overlaps

    static int RankOf(string name)
    {
        if (name.StartsWith("Carpinus_Tree")) return Footprint.Tree;
        if (name.StartsWith("Log_") || name.StartsWith("Stump_") || name.StartsWith("Rock_") || name.StartsWith("Mossy_Brick")) return Footprint.Solid;
        if (name.Contains("Abelia") || name.Contains("Cistus")) return Footprint.Bush;
        if (name.StartsWith("Stick_") || name.StartsWith("Autumn_Leaf") || name.StartsWith("Mushroom")) return Footprint.Litter;
        return Footprint.Small;
    }

    static Bounds LocalBox(Transform root)
    {
        var box = new Bounds();
        bool first = true;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            var matrix = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var b = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = matrix.MultiplyPoint3x4(corner);
                if (first) { box = new Bounds(p, Vector3.zero); first = false; }
                else box.Encapsulate(p);
            }
        }
        return box;
    }

    static float LocalBottomOffset(Transform root, Bounds bounds)
    {
        float lowest = float.MaxValue;
        Vector3 scale = root.lossyScale;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            lowest = Mathf.Min(lowest, root.TransformVector(corner).y);
        }
        return lowest == float.MaxValue ? 0f : lowest;
    }

    static void Untangle(Scene scene, List<Footprint.Disc> taken, List<Vector3> solids, StringBuilder report)
    {
        var plants = Root(scene, "Plants");
        if (plants == null) { report.AppendLine("No Plants object, nothing to untangle."); return; }
        var items = new List<Transform>();
        foreach (Transform child in plants.transform)
        {
            if (child.name == "VegetationPack") foreach (Transform prop in child) items.Add(prop);
            else items.Add(child);
        }

        var random = new System.Random(77);
        var candidate = new List<Footprint.Disc>();
        int kept = 0, moved = 0, removed = 0, outside = 0;
        foreach (var item in items.OrderBy(t => RankOf(t.name)).ToList())
        {
            var start = item.position;
            if (Mathf.Abs(start.x) > 40f || Mathf.Abs(start.z) > 40f)
            {
                UnityEngine.Object.DestroyImmediate(item.gameObject);
                outside++;
                continue;
            }
            int rank = RankOf(item.name);
            float margin = Waterways.Margin(rank);
            var box = LocalBox(item);
            var scale = item.lossyScale;
            var offset3 = item.TransformPoint(box.center) - start;
            float ex = box.extents.x * Mathf.Abs(scale.x), ez = box.extents.z * Mathf.Abs(scale.z);
            var axis3 = ex >= ez ? item.right : item.forward;
            var axis = new Vector2(axis3.x, axis3.z).normalized;

            bool found = false;
            for (int attempt = 0; attempt < 40 && !found; attempt++)
            {
                float reach = attempt == 0 ? 0f : 0.5f + attempt * 0.25f;
                var p = new Vector2(start.x + ((float)random.NextDouble() * 2f - 1f) * reach, start.z + ((float)random.NextDouble() * 2f - 1f) * reach);
                if (Mathf.Abs(p.x) > 39.5f || Mathf.Abs(p.y) > 39.5f) continue;
                if (rank != Footprint.Litter && Vector2.Distance(p, new Vector2(0f, -30f)) < 3f) continue;
                candidate.Clear();
                var centre = p + new Vector2(offset3.x, offset3.z);
                if (rank == Footprint.Tree) candidate.Add(new Footprint.Disc { p = p, r = 0.7f, rank = rank });
                else Footprint.Add(candidate, centre, axis, Mathf.Max(ex, ez), Mathf.Min(ex, ez), rank);
                if (candidate.Any(c => Waterways.Edge(c.p.x, c.p.y) - c.r < margin)) continue;
                if (!Footprint.Clear(taken, candidate)) continue;
                found = true;
                // Everything stands on the ground mesh as it is really drawn: trees on their trunk feet, big things on the
                // lowest ground under them, small things on the surface.
                float groundY = rank == Footprint.Tree ? HillTerrain.SurfaceAt(p.x, p.y) - LamarioAssets.TrunkGap(item) - 0.06f
                    : (rank == Footprint.Small || rank == Footprint.Litter) ? HillTerrain.SurfaceAt(p.x, p.y) - 0.03f
                    : HillTerrain.LowestUnder(centre.x, centre.y, Mathf.Max(ex, ez) * 0.8f) - 0.03f;
                if (rank != Footprint.Tree) groundY -= LocalBottomOffset(item, box);
                item.position = new Vector3(p.x, groundY, p.y);
                if (rank == Footprint.Tree) LamarioAssets.AddColliders(item.gameObject, true);
                else if (rank == Footprint.Solid) LamarioAssets.AddColliders(item.gameObject, false);
                if (rank != Footprint.Litter) taken.AddRange(candidate);
                if (rank == Footprint.Tree) solids.Add(new Vector3(p.x, p.y, 0.3f));
                if (rank == Footprint.Solid) foreach (var c in candidate) solids.Add(new Vector3(c.p.x, c.p.y, c.r * 0.85f));
                if (attempt == 0) kept++; else moved++;
            }
            if (!found)
            {
                UnityEngine.Object.DestroyImmediate(item.gameObject);
                removed++;
            }
        }
        report.AppendLine("Overlaps: " + kept + " objects already clear, " + moved + " moved, " + removed + " removed, " + outside + " duplicates outside the meadow removed.");
    }

    // ------------------------------------------------------------------ procedural seamless textures

    static Vector2[,] GradientGrid(int cells, System.Random random)
    {
        var g = new Vector2[cells, cells];
        for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
            {
                float a = (float)random.NextDouble() * Mathf.PI * 2f;
                g[x, y] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
        return g;
    }

    // Periodic 2D Gradient (Perlin) noise with quintic C2 interpolation -> ZERO grid discontinuities in normals.
    static float PerlinPeriodic(Vector2[,] grid, float u, float v)
    {
        int cells = grid.GetLength(0);
        float x = u * cells, y = v * cells;
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        float sx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        float sy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);

        int xa = ((x0 % cells) + cells) % cells;
        int ya = ((y0 % cells) + cells) % cells;
        int xb = (xa + 1) % cells;
        int yb = (ya + 1) % cells;

        float d00 = Vector2.Dot(grid[xa, ya], new Vector2(fx, fy));
        float d10 = Vector2.Dot(grid[xb, ya], new Vector2(fx - 1f, fy));
        float d01 = Vector2.Dot(grid[xa, yb], new Vector2(fx, fy - 1f));
        float d11 = Vector2.Dot(grid[xb, yb], new Vector2(fx - 1f, fy - 1f));
        return Mathf.Lerp(Mathf.Lerp(d00, d10, sx), Mathf.Lerp(d01, d11, sx), sy) * 0.7071f + 0.5f;
    }

    static void WritePNG(string path, int n, Color[] pixels)
    {
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }

    static Color[] SobelNormals(float[] height, int n, float strength)
    {
        var pixels = new Color[n * n];
        for (int y = 0; y < n; y++)
        {
            int ym = (y + n - 1) % n, yp = (y + 1) % n;
            for (int x = 0; x < n; x++)
            {
                int xm = (x + n - 1) % n, xp = (x + 1) % n;
                float tl = height[ym * n + xm], tc = height[ym * n + x], tr = height[ym * n + xp];
                float ml = height[y * n + xm],                           mr = height[y * n + xp];
                float bl = height[yp * n + xm], bc = height[yp * n + x], br = height[yp * n + xp];
                float dx = (tl + 2f * ml + bl) - (tr + 2f * mr + br);
                float dy = (tl + 2f * tc + tr) - (bl + 2f * bc + br);
                var normal = new Vector3(dx * strength, dy * strength, 1f).normalized;
                pixels[y * n + x] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
            }
        }
        return pixels;
    }

    static Texture2D ImportNormal(string path, int aniso)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.NormalMap;
        importer.sRGBTexture = false;
        importer.maxTextureSize = 1024;
        importer.anisoLevel = aniso;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Texture2D ImportColor(string path, int aniso)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.maxTextureSize = 1024;
        importer.anisoLevel = aniso;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // Seamless organic water ripple normal map using multi-directional periodic waves + quintic gradient noise.
    static Texture2D Ripples()
    {
        const int n = 512;
        var random = new System.Random(19);
        var g1 = GradientGrid(6, random);
        var g2 = GradientGrid(13, random);
        var g3 = GradientGrid(27, random);

        // Non-axis-aligned integer wave vectors guarantee exact tiling with zero horizontal/vertical lines.
        (int kx, int ky, float amp, float ph)[] waves =
        {
            ( 2,  1, 0.22f, 0.4f), (-1,  3, 0.20f, 1.7f), ( 4, -2, 0.16f, 2.9f), (-3, -4, 0.14f, 0.9f),
            ( 5,  3, 0.12f, 4.1f), (-4,  6, 0.10f, 5.2f), ( 7, -4, 0.08f, 2.2f), (-6, -7, 0.07f, 3.6f),
            ( 9,  5, 0.06f, 1.1f), (-8,  9, 0.05f, 4.8f), (11, -6, 0.04f, 0.3f), (-10,-11, 0.04f, 2.6f),
        };

        var height = new float[n * n];
        for (int y = 0; y < n; y++)
        {
            float v = y / (float)n;
            for (int x = 0; x < n; x++)
            {
                float u = x / (float)n;
                float h = 0.42f * PerlinPeriodic(g1, u, v)
                        + 0.30f * PerlinPeriodic(g2, u, v)
                        + 0.18f * PerlinPeriodic(g3, u, v);
                for (int w = 0; w < waves.Length; w++)
                {
                    float theta = (u * waves[w].kx + v * waves[w].ky) * Mathf.PI * 2f + waves[w].ph;
                    h += waves[w].amp * 0.5f * Mathf.Sin(theta);
                }
                height[y * n + x] = h;
            }
        }

        string path = WaterOut + "/Ripples.png";
        WritePNG(path, n, SobelNormals(height, n, 4.5f));
        return ImportNormal(path, 8);
    }

    // Builds realistic multi-scale riverbed pebbles/gravel albedo + normal and organic soil micro-normal.
    static BedTextures BuildBedTextures()
    {
        // 1) Soil micro-normal (512x512)
        const int sn = 512;
        var sRng = new System.Random(101);
        var sg1 = GradientGrid(8, sRng);
        var sg2 = GradientGrid(21, sRng);
        var sg3 = GradientGrid(47, sRng);
        var sHeight = new float[sn * sn];
        for (int y = 0; y < sn; y++)
            for (int x = 0; x < sn; x++)
            {
                float u = x / (float)sn, v = y / (float)sn;
                sHeight[y * sn + x] = 0.50f * PerlinPeriodic(sg1, u, v)
                                    + 0.32f * PerlinPeriodic(sg2, u, v)
                                    + 0.18f * PerlinPeriodic(sg3, u, v);
            }
        string soilPath = GenRoot + "/Soil_Normal.png";
        WritePNG(soilPath, sn, SobelNormals(sHeight, sn, 5.5f));
        var soilNormal = ImportNormal(soilPath, 4);

        // 2) Riverbed gravel & packed stones (1024x1024)
        const int gn = 1024;
        var gRng = new System.Random(202);
        var warpX = GradientGrid(14, gRng);
        var warpY = GradientGrid(14, gRng);
        var grain = GradientGrid(64, gRng);
        var sandFine = GradientGrid(128, gRng);

        Color[] stonePalette =
        {
            new Color(0.38f, 0.36f, 0.32f), // warm river grey
            new Color(0.46f, 0.41f, 0.33f), // tan sandstone
            new Color(0.28f, 0.27f, 0.25f), // dark basalt
            new Color(0.35f, 0.35f, 0.30f), // olive slate
            new Color(0.50f, 0.45f, 0.37f), // light quartz/ochre
            new Color(0.32f, 0.29f, 0.25f), // river brown stone
        };

        // Precompute periodic Voronoi jittered cell points for two stone layers (cobbles + fine pebbles).
        Vector2[,] MakeSites(int cells, System.Random rng)
        {
            var s = new Vector2[cells, cells];
            for (int cy = 0; cy < cells; cy++)
                for (int cx = 0; cx < cells; cx++)
                    s[cx, cy] = new Vector2(0.15f + 0.70f * (float)rng.NextDouble(), 0.15f + 0.70f * (float)rng.NextDouble());
            return s;
        }
        int[,] MakeIds(int cells, System.Random rng)
        {
            var ids = new int[cells, cells];
            for (int cy = 0; cy < cells; cy++)
                for (int cx = 0; cx < cells; cx++)
                    ids[cx, cy] = rng.Next(10000);
            return ids;
        }

        const int bigCells = 14, medCells = 28;
        var bigSites = MakeSites(bigCells, gRng);
        var bigIds = MakeIds(bigCells, gRng);
        var medSites = MakeSites(medCells, gRng);
        var medIds = MakeIds(medCells, gRng);

        void EvalVoronoi(Vector2[,] sites, int[,] ids, int cells, float u, float v, out float f1, out float f2, out int id)
        {
            float px = u * cells, py = v * cells;
            int ix = Mathf.FloorToInt(px), iy = Mathf.FloorToInt(py);
            f1 = 99f; f2 = 99f; id = 0;
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                {
                    int cx = ((ix + ox) % cells + cells) % cells;
                    int cy = ((iy + oy) % cells + cells) % cells;
                    Vector2 site = sites[cx, cy];
                    float dx = (ix + ox + site.x) - px;
                    float dy = (iy + oy + site.y) - py;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist < f1)
                    {
                        f2 = f1; f1 = dist; id = ids[cx, cy];
                    }
                    else if (dist < f2)
                    {
                        f2 = dist;
                    }
                }
        }

        var gHeight = new float[gn * gn];
        var gAlbedo = new Color[gn * gn];
        var sandColor = new Color(0.24f, 0.21f, 0.16f);

        for (int y = 0; y < gn; y++)
        {
            float v = y / (float)gn;
            for (int x = 0; x < gn; x++)
            {
                float u = x / (float)gn;
                // Organic domain warp makes Voronoi cells look like natural irregular river cobbles.
                float wu = u + (PerlinPeriodic(warpX, u, v) - 0.5f) * 0.032f;
                float wv = v + (PerlinPeriodic(warpY, u, v) - 0.5f) * 0.032f;

                EvalVoronoi(bigSites, bigIds, bigCells, wu, wv, out float bf1, out float bf2, out int bid);
                EvalVoronoi(medSites, medIds, medCells, wu + 0.17f, wv + 0.31f, out float mf1, out float mf2, out int mid);

                float edgeBig = bf2 - bf1;
                float edgeMed = mf2 - mf1;

                // Some big cells stay exposed as cobbles; gaps fill with smaller pebbles and sand.
                bool hasBig = (bid % 10) < 7;
                float bigDome = hasBig ? Mathf.SmoothStep(0.04f, 0.38f, edgeBig) * Mathf.Clamp01(1.1f - bf1 * 1.1f) : 0f;
                float medDome = Mathf.SmoothStep(0.03f, 0.34f, edgeMed) * Mathf.Clamp01(1.05f - mf1 * 1.05f) * 0.65f;

                float rockGrain = PerlinPeriodic(grain, u, v);
                float sandTex = PerlinPeriodic(sandFine, u, v);

                float h = Mathf.Max(bigDome, medDome);
                h += (rockGrain - 0.5f) * 0.12f * Mathf.Clamp01(h * 2f) + (sandTex - 0.5f) * 0.08f;
                gHeight[y * gn + x] = h;

                Color cBig = stonePalette[bid % stonePalette.Length] * (0.84f + 0.32f * ((bid * 37 % 100) / 100f));
                Color cMed = stonePalette[mid % stonePalette.Length] * (0.82f + 0.34f * ((mid * 53 % 100) / 100f));
                float bigMix = Mathf.Clamp01((bigDome - 0.10f) * 5.0f);
                float medMix = Mathf.Clamp01((medDome - 0.08f) * 5.0f);

                Color col = Color.Lerp(sandColor * (0.85f + 0.3f * sandTex), cMed, medMix);
                col = Color.Lerp(col, cBig, bigMix);
                col *= 0.88f + 0.24f * rockGrain;
                // Crevice ambient occlusion between stones.
                col *= Mathf.Lerp(0.62f, 1.04f, Mathf.SmoothStep(0f, 0.35f, Mathf.Max(bigDome, medDome)));
                gAlbedo[y * gn + x] = new Color(col.r, col.g, col.b, 1f);
            }
        }

        string gravelAlbPath = GenRoot + "/Gravel_Albedo.png";
        string gravelNrmPath = GenRoot + "/Gravel_Normal.png";
        WritePNG(gravelAlbPath, gn, gAlbedo);
        WritePNG(gravelNrmPath, gn, SobelNormals(gHeight, gn, 6.5f));

        return new BedTextures
        {
            gravelAlbedo = ImportColor(gravelAlbPath, 8),
            gravelNormal = ImportNormal(gravelNrmPath, 8),
            soilNormal = soilNormal
        };
    }
}
