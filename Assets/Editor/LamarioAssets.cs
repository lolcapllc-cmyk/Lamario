using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Scene = UnityEngine.SceneManagement.Scene;

// The imported cliff and riverbed models, plus trunk grounding. Called from LamarioRiver.Apply.
//  * Riverbed: Unity cannot import .glb files, so the scanned riverbed is read here and baked, seen from straight above,
//    into a seamless colour texture and normal map.
//  * Cliff: its textures go on steep ground (TerrainGround shader) and the real rock mesh is set into steep slopes.
//  * Trunks: trees are lowered until the foot of the trunk is at ground level.
// Each step is optional: if a source file is missing, the report says so and the rest of the build carries on.
public static class LamarioAssets
{
    const string Source = @"D:\Downloads\FILES FOR VEGETATION (FOR CLAUDE)";
    const string CliffDir = "Assets/Forest/Cliff";
    const string BedDir = "Assets/Forest/Riverbed";
    const string CliffName = "Massive_Sandstone_Cliff_vmocdh0_High";

    // ------------------------------------------------------------------ textures

    static Texture2D Import(string path, bool normal)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null) throw new Exception("Texture did not import: " + path);
        importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = !normal;
        importer.maxTextureSize = 2048;
        importer.anisoLevel = 8;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static string CopyIn(string from, string to)
    {
        if (!File.Exists(to))
        {
            if (!File.Exists(from)) throw new FileNotFoundException("Missing source file: " + from);
            File.Copy(from, to);
        }
        return to;
    }

    public static bool CliffTextures(StringBuilder report, out Texture2D albedo, out Texture2D normal)
    {
        albedo = null;
        normal = null;
        try
        {
            Directory.CreateDirectory(CliffDir);
            string from = Path.Combine(Source, "Cliff", CliffName);
            albedo = Import(CopyIn(from + "_4K_BaseColor.jpg", CliffDir + "/Cliff_BaseColor.jpg"), false);
            normal = Import(CopyIn(from + "_4K_Normal.jpg", CliffDir + "/Cliff_Normal.jpg"), true);
            report.AppendLine("Cliff textures applied to steep ground.");
            return true;
        }
        catch (Exception e)
        {
            report.AppendLine("WARNING: cliff textures not applied: " + e.Message);
            albedo = null;
            normal = null;
            return false;
        }
    }

    // ------------------------------------------------------------------ riverbed from the .glb

    [Serializable] class Gltf { public Accessor[] accessors; public View[] bufferViews; public GMesh[] meshes; public GImage[] images; }
    [Serializable] class Accessor { public int bufferView, byteOffset, componentType, count; }
    [Serializable] class View { public int byteOffset, byteLength, byteStride; }
    [Serializable] class GMesh { public Primitive[] primitives; }
    [Serializable] class Primitive { public Attributes attributes; public int indices, material, mode; }
    [Serializable] class Attributes { public int POSITION, NORMAL, TEXCOORD_0; }
    [Serializable] class GImage { public int bufferView; }

    public static bool Riverbed(StringBuilder report, out Texture2D albedo, out Texture2D normal, out float metres)
    {
        albedo = null;
        normal = null;
        metres = 8f;
        try
        {
            string albedoPath = BedDir + "/Riverbed_Albedo.png";
            string normalPath = BedDir + "/Riverbed_Normal.png";
            string sizePath = BedDir + "/Riverbed_Metres_v2.txt";   // v2: height in the colour alpha, crevices darkened
            if (!File.Exists(albedoPath) || !File.Exists(normalPath) || !File.Exists(sizePath))
            {
                Directory.CreateDirectory(BedDir);
                Bake(Path.Combine(Source, "Riverbed 8K", "niedrigwasser.glb"), albedoPath, normalPath, sizePath, report);
            }
            metres = float.Parse(File.ReadAllText(sizePath), CultureInfo.InvariantCulture);
            albedo = Import(albedoPath, false);
            normal = Import(normalPath, true);
            report.AppendLine("Riverbed: scanned riverbed applied, " + metres + " m per tile.");
            return true;
        }
        catch (Exception e)
        {
            report.AppendLine("WARNING: scanned riverbed not applied, using the generated gravel: " + e);
            albedo = null;
            normal = null;
            metres = 8f;
            return false;
        }
    }

    static void Bake(string glbPath, string albedoPath, string normalPath, string sizePath, StringBuilder report)
    {
        if (!File.Exists(glbPath)) throw new FileNotFoundException("Missing source file: " + glbPath);
        var data = File.ReadAllBytes(glbPath);
        if (BitConverter.ToUInt32(data, 0) != 0x46546C67u) throw new Exception("Not a .glb file.");
        int jsonLength = (int)BitConverter.ToUInt32(data, 12);
        var gltf = JsonUtility.FromJson<Gltf>(Encoding.UTF8.GetString(data, 20, jsonLength));
        int bin = 20 + jsonLength + 8;

        // All textured triangles.
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        foreach (var mesh in gltf.meshes)
            foreach (var p in mesh.primitives)
            {
                if ((p.mode != 4 && p.mode != 0) || p.material != 0) continue;   // 0 = not written in the file = triangles
                var pa = gltf.accessors[p.attributes.POSITION];
                var ua = gltf.accessors[p.attributes.TEXCOORD_0];
                var ia = gltf.accessors[p.indices];
                var pv = gltf.bufferViews[pa.bufferView];
                var uv = gltf.bufferViews[ua.bufferView];
                var iv = gltf.bufferViews[ia.bufferView];
                int first = positions.Count;
                int ps = pv.byteStride > 0 ? pv.byteStride : 12;
                int us = uv.byteStride > 0 ? uv.byteStride : 8;
                for (int i = 0; i < pa.count; i++)
                {
                    int o = bin + pv.byteOffset + pa.byteOffset + i * ps;
                    positions.Add(new Vector3(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8)));
                    int t = bin + uv.byteOffset + ua.byteOffset + i * us;
                    uvs.Add(new Vector2(BitConverter.ToSingle(data, t), BitConverter.ToSingle(data, t + 4)));
                }
                int width = ia.componentType == 5125 ? 4 : ia.componentType == 5123 ? 2 : 1;
                int at = bin + iv.byteOffset + ia.byteOffset;
                for (int i = 0; i < ia.count; i++)
                {
                    int index = width == 4 ? (int)BitConverter.ToUInt32(data, at + i * 4)
                              : width == 2 ? BitConverter.ToUInt16(data, at + i * 2)
                              : data[at + i];
                    triangles.Add(first + index);
                }
            }
        if (triangles.Count == 0) throw new Exception("No textured triangles in the riverbed model.");

        // The flat riverbed's "up" is the axis it is thinnest along. Turn the scan so that up is z.
        var low3 = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var high3 = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        foreach (var p in positions) { low3 = Vector3.Min(low3, p); high3 = Vector3.Max(high3, p); }
        var extent = high3 - low3;
        int up = extent.x <= extent.y && extent.x <= extent.z ? 0 : extent.y <= extent.z ? 1 : 2;
        if (up != 2)
            for (int i = 0; i < positions.Count; i++)
            {
                var p = positions[i];
                positions[i] = up == 1 ? new Vector3(p.x, p.z, p.y) : new Vector3(p.y, p.z, p.x);
            }

        // Pick the flattest square that is completely covered by the scan.
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in positions)
        {
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
        }
        const float cell = 0.25f;
        int gw = Mathf.CeilToInt((maxX - minX) / cell) + 1, gh = Mathf.CeilToInt((maxY - minY) / cell) + 1;
        var top = new float[gw * gh];
        for (int i = 0; i < top.Length; i++) top[i] = float.MinValue;
        foreach (var p in positions)
        {
            int k = (int)((p.y - minY) / cell) * gw + (int)((p.x - minX) / cell);
            top[k] = Mathf.Max(top[k], p.z);
        }
        float metres = 0f, bestX = 0f, bestY = 0f, bestScore = float.MaxValue;
        foreach (float size in new[] { 8f, 6f, 4f, 3f })
        {
            int w = Mathf.RoundToInt(size / cell);
            for (int y = 0; y + w < gh; y += 2)
                for (int x = 0; x + w < gw; x += 2)
                {
                    int covered = 0;
                    float sum = 0f, square = 0f;
                    for (int j = 0; j < w; j++)
                        for (int i = 0; i < w; i++)
                        {
                            float h = top[(y + j) * gw + x + i];
                            if (h == float.MinValue) continue;
                            covered++;
                            sum += h;
                            square += h * h;
                        }
                    if (covered < w * w * 0.98f) continue;
                    float score = square / covered - (sum / covered) * (sum / covered);
                    if (score < bestScore) { bestScore = score; bestX = minX + x * cell; bestY = minY + y * cell; metres = size; }
                }
            if (metres > 0f) break;
        }
        if (metres <= 0f) throw new Exception("No fully covered patch found in the riverbed scan.");

        var image = gltf.bufferViews[gltf.images[0].bufferView];
        var png = new byte[image.byteLength];
        Buffer.BlockCopy(data, bin + image.byteOffset, png, 0, image.byteLength);
        data = null;
        var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!atlas.LoadImage(png)) throw new Exception("Could not decode the riverbed texture.");
        int aw = atlas.width, ah = atlas.height;
        var source = atlas.GetPixels32();
        UnityEngine.Object.DestroyImmediate(atlas);

        // Look straight down on the patch: the highest surface wins each pixel.
        const int n = 2048;
        var colour = new Color[n * n];
        var height = new float[n * n];
        for (int i = 0; i < height.Length; i++) height[i] = float.MinValue;
        float scale = n / metres;
        for (int t = 0; t < triangles.Count; t += 3)
        {
            Vector3 a = positions[triangles[t]], b = positions[triangles[t + 1]], c = positions[triangles[t + 2]];
            float ax = (a.x - bestX) * scale, ay = (a.y - bestY) * scale;
            float bx = (b.x - bestX) * scale, by = (b.y - bestY) * scale;
            float cx = (c.x - bestX) * scale, cy = (c.y - bestY) * scale;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, Mathf.Min(bx, cx))));
            int x1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(ax, Mathf.Max(bx, cx))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, Mathf.Min(by, cy))));
            int y1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(ay, Mathf.Max(by, cy))));
            if (x0 > x1 || y0 > y1) continue;
            float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (Mathf.Abs(area) < 1e-6f) continue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float wa = ((bx - px) * (cy - py) - (cx - px) * (by - py)) / area;
                    float wb = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) / area;
                    float wc = 1f - wa - wb;
                    if (wa < -0.001f || wb < -0.001f || wc < -0.001f) continue;
                    float z = a.z * wa + b.z * wb + c.z * wc;
                    int k = y * n + x;
                    if (z <= height[k]) continue;
                    height[k] = z;
                    var uv = uvs[triangles[t]] * wa + uvs[triangles[t + 1]] * wb + uvs[triangles[t + 2]] * wc;
                    // glTF counts v from the top of the image, Unity pixel rows count from the bottom.
                    int sx = Mathf.Clamp((int)(uv.x * aw), 0, aw - 1);
                    int sy = Mathf.Clamp((int)((1f - uv.y) * ah), 0, ah - 1);
                    colour[k] = source[sy * aw + sx];
                }
        }
        // Fill any pinholes from the neighbour before them.
        int seed = 0;
        while (seed < height.Length && height[seed] == float.MinValue) seed++;
        if (seed == height.Length) throw new Exception("The riverbed patch came out empty.");
        Color lastColour = colour[seed];
        float lastHeight = height[seed];
        for (int k = 0; k < height.Length; k++)
        {
            if (height[k] == float.MinValue) { height[k] = lastHeight; colour[k] = lastColour; }
            else { lastHeight = height[k]; lastColour = colour[k]; }
        }

        // Make it tile: cross-fade with a half-shifted copy near the edges, first sideways, then up and down.
        for (int pass = 0; pass < 2; pass++)
        {
            var c2 = new Color[n * n];
            var h2 = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int along = pass == 0 ? x : y;
                    float w = Mathf.SmoothStep(0f, 1f, Mathf.Min(along, n - 1 - along) / (n / 8f));
                    int k = y * n + x;
                    int o = pass == 0 ? y * n + (x + n / 2) % n : ((y + n / 2) % n) * n + x;
                    c2[k] = Color.Lerp(colour[o], colour[k], w);
                    c2[k].a = 1f;
                    h2[k] = Mathf.Lerp(height[o], height[k], w);
                }
            colour = c2;
            height = h2;
        }

        var normals = new Color[n * n];
        float step = 4f * metres / n;   // two pixels each way
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = height[y * n + (x + 2) % n] - height[y * n + (x + n - 2) % n];
                float dy = height[((y + 2) % n) * n + x] - height[((y + n - 2) % n) * n + x];
                var v = new Vector3(-dx / step, -dy / step, 1f).normalized;
                normals[y * n + x] = new Color(v.x * 0.5f + 0.5f, v.y * 0.5f + 0.5f, v.z * 0.5f + 0.5f, 1f);
            }

        // Depth: the height goes into the colour map's alpha (the shader shifts the view by it, so the stones stand up), and
        // anything lower than its surroundings is darkened, so the gaps between stones read as deep.
        const int blurRadius = 24;
        var blurred = BlurWrapped(BlurWrapped(height, n, blurRadius, true), n, blurRadius, false);
        double spread = 0.0;
        for (int k = 0; k < height.Length; k += 5)
        {
            double rel = height[k] - blurred[k];
            spread += rel * rel;
        }
        float deviation = Mathf.Max((float)Math.Sqrt(spread / (height.Length / 5)), 1e-5f);
        var sample = new List<float>();
        for (int k = 0; k < height.Length; k += 7) sample.Add(height[k]);
        sample.Sort();
        float lowH = sample[(int)(sample.Count * 0.02f)], highH = sample[(int)(sample.Count * 0.98f)];
        for (int k = 0; k < colour.Length; k++)
        {
            float cavity = Mathf.Clamp01(0.5f + (height[k] - blurred[k]) / (4f * deviation));
            float shade = Mathf.Lerp(0.5f, 1.05f, cavity);
            colour[k] = new Color(colour[k].r * shade, colour[k].g * shade, colour[k].b * shade,
                                  Mathf.Clamp01((height[k] - lowH) / Mathf.Max(highH - lowH, 1e-5f)));
        }

        WritePng(albedoPath, n, colour);
        WritePng(normalPath, n, normals);
        File.WriteAllText(sizePath, metres.ToString(CultureInfo.InvariantCulture));
        report.AppendLine("Riverbed baked from the scan: " + metres + " m patch, texture " + aw + "x" + ah + ".");
    }

    // Box blur that wraps around the edges (the texture tiles), along x or along y.
    static float[] BlurWrapped(float[] source, int n, int radius, bool alongX)
    {
        var result = new float[n * n];
        float norm = 1f / (2 * radius + 1);
        for (int line = 0; line < n; line++)
        {
            float sum = 0f;
            for (int k = -radius; k <= radius; k++)
            {
                int at = ((k % n) + n) % n;
                sum += alongX ? source[line * n + at] : source[at * n + line];
            }
            for (int k = 0; k < n; k++)
            {
                if (alongX) result[line * n + k] = sum * norm;
                else result[k * n + line] = sum * norm;
                int add = (k + radius + 1) % n, drop = ((k - radius) % n + n) % n;
                sum += alongX ? source[line * n + add] - source[line * n + drop] : source[add * n + line] - source[drop * n + line];
            }
        }
        return result;
    }

    static void WritePng(string path, int n, Color[] pixels)
    {
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
    }

    // ------------------------------------------------------------------ cliff rocks

    // Builds a prefab whose front faces +Z, whose length runs along X and whose bottom centre is the pivot.
    static GameObject CliffPrefab(Scene scene, Texture2D albedo, Texture2D normal, out Vector3 size)
    {
        string modelPath = CopyIn(Path.Combine(Source, "Cliff", CliffName + ".fbx"), CliffDir + "/Cliff.fbx");
        AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceSynchronousImport);
        var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
        if (importer == null) throw new Exception("Cliff model did not import.");
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.indexFormat = ModelImporterIndexFormat.UInt32;
        importer.isReadable = true;
        importer.SaveAndReimport();

        string materialPath = CliffDir + "/Cliff.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        var cliffShader = Shader.Find("Lamario/CliffFace");
        if (cliffShader == null) throw new Exception("Lamario/CliffFace shader did not compile.");
        if (material == null)
        {
            material = new Material(cliffShader);
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.shader = cliffShader;
        material.SetTexture("_CliffMap", albedo);
        material.SetTexture("_CliffNormal", normal);
        material.SetFloat("_CliffScale", 0.12f);
        material.SetFloat("_Smoothness", 0.12f);
        material.SetFloat("_Cull", (float)CullMode.Off);
        material.doubleSidedGI = true;
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);

        var holder = new GameObject("Cliff");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(holder, scene);
        var model = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(model, scene);
        model.transform.position = Vector3.zero;
        model.transform.SetParent(holder.transform, true);

        // Which way does the rock face? Area-weighted average of the surface normals.
        var facing = Vector3.zero;
        foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;
            var v = mesh.vertices;
            var nr = mesh.normals;
            var tri = mesh.triangles;
            if (nr.Length != v.Length) continue;
            for (int t = 0; t < tri.Length; t += 3)
            {
                Vector3 a = filter.transform.TransformPoint(v[tri[t]]);
                Vector3 b = filter.transform.TransformPoint(v[tri[t + 1]]);
                Vector3 c = filter.transform.TransformPoint(v[tri[t + 2]]);
                float area = Vector3.Cross(b - a, c - a).magnitude;
                facing += filter.transform.TransformDirection(nr[tri[t]]) * area;
            }
        }
        var turn = Quaternion.identity;
        if (Mathf.Abs(facing.y) > 1.5f * new Vector2(facing.x, facing.z).magnitude)
            turn = Quaternion.Euler(facing.y > 0f ? 90f : -90f, 0f, 0f);   // it was lying on its back
        var front = turn * facing;
        turn = Quaternion.Euler(0f, -Mathf.Atan2(front.x, front.z) * Mathf.Rad2Deg, 0f) * turn;
        model.transform.rotation = turn * model.transform.rotation;

        foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            renderer.sharedMaterials = Enumerable.Repeat(material, filter.sharedMesh.subMeshCount).ToArray();
        }
        var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers.Length == 0) throw new Exception("No meshes in the cliff model.");
        var bounds = renderers[0].bounds;
        foreach (var r in renderers) bounds.Encapsulate(r.bounds);
        model.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        size = bounds.size;

        // Solid: the real rock shape collides, so nobody walks through the cliff.
        foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null && filter.GetComponent<Collider>() == null)
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;

        var prefab = PrefabUtility.SaveAsPrefabAsset(holder, CliffDir + "/Cliff.prefab");
        UnityEngine.Object.DestroyImmediate(holder);
        return prefab;
    }

    static Vector2 Gradient(float x, float z)
    {
        const float e = 3f;
        return new Vector2(HillTerrain.SurfaceAt(x + e, z) - HillTerrain.SurfaceAt(x - e, z),
                           HillTerrain.SurfaceAt(x, z + e) - HillTerrain.SurfaceAt(x, z - e)) / (2f * e);
    }

    // Sets the real rock into the steep slopes beside the water, on the steepest hills near the middle, and at the head of
    // every creek so the water comes out from under rock. keepClear receives (x, z, radius) circles for trees and plants.
    public static void PlaceCliffs(Scene scene, List<Vector3> keepClear, StringBuilder report)
    {
        try
        {
            foreach (var old in scene.GetRootGameObjects())
                if (old.name == "Cliffs") UnityEngine.Object.DestroyImmediate(old);
            if (!CliffTextures(report, out Texture2D albedo, out Texture2D normal)) return;
            var prefab = CliffPrefab(scene, albedo, normal, out Vector3 size);
            var parent = new GameObject("Cliffs");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(parent, scene);
            var random = new System.Random(53);
            float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);
            var placed = new List<Vector3>();   // x, z, width
            // One 27 m source mesh repeated along every steep sample made a segmented retaining wall.
            // Keep only sparse, separated anchor outcrops; the terrain shader supplies continuous rock.
            const int budget = 32;
            // Faces must overlap slightly at their shoulders so there is no dark crack between adjacent meshes.
            // The strict global count and site quotas prevent this from becoming a continuous tiled wall.
            const float separation = 0.40f;
            int lakeFacesPlaced = 0, creekHeadsPlaced = 0, riverBanksPlaced = 0, uplandFacesPlaced = 0;

            bool Place(Vector2 at, Vector2 front, float width)
            {
                if (placed.Count >= budget) return false;
                if (Mathf.Abs(at.x) > 600f || Mathf.Abs(at.y) > 600f) return false;
                if (Mathf.Abs(at.x) < 46f && Mathf.Abs(at.y) < 46f) return false;
                foreach (var p in placed)
                    if (Vector2.Distance(at, new Vector2(p.x, p.y)) < separation * (width + p.z)) return false;
                // Each rock gets its own proportions so they never look like copies of one slab.
                float scale = width / Mathf.Max(size.x, 0.01f);
                float squash = Range(0.74f, 0.94f), thick = Range(0.90f, 1.22f);
                float height = size.y * scale * squash, depth = size.z * scale * thick;
                var along = new Vector2(front.y, -front.x);
                at -= front * (depth * 0.2f);   // tuck the back of the rock into the hill
                float here = HillTerrain.SurfaceAt(at.x, at.y);
                float low = here;
                for (int k = -2; k <= 2; k++)
                {
                    var foot = at + along * (width * 0.25f * k) + front * (depth * 0.5f);
                    if (Waterways.Edge(foot.x, foot.y) < 1.2f) return false;   // never standing in the water
                    low = Mathf.Min(low, HillTerrain.SurfaceAt(foot.x, foot.y));
                }
                float y = low - 0.3f * height;   // a good third of the rock is buried, so it grows out of the ground
                if (here - y > 0.9f * height) return false;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                go.transform.SetParent(parent.transform);
                go.transform.position = new Vector3(at.x, y, at.y);
                go.transform.rotation = Quaternion.Euler(Range(-7f, 7f), Mathf.Atan2(front.x, front.y) * Mathf.Rad2Deg + Range(-26f, 26f), Range(-8f, 8f));
                go.transform.localScale = new Vector3(scale, scale * squash, scale * thick);
                placed.Add(new Vector3(at.x, at.y, width));
                for (int k = -1; k <= 1; k++)
                {
                    var disc = at + along * (width * 0.33f * k);
                    keepClear.Add(new Vector3(disc.x, disc.y, Mathf.Max(depth * 0.5f, width * 0.2f) + 1.5f));
                }
                return true;
            }

            // Use only a few separated anchors around major lakes, never a ring of adjacent panels.
            foreach (var lake in Waterways.Lakes)
            {
                if (lake.sea || lake.radius < 20f || placed.Count >= budget || lakeFacesPlaced >= 8) continue;
                const int angularBins = 24;
                var ring = new Vector2[angularBins];
                var ringDistance = new float[angularBins];
                for (int k = 0; k < angularBins; k++) ringDistance[k] = -1f;
                foreach (var p in lake.Shore())
                {
                    Vector2 delta = p - lake.centre;
                    int bin = Mathf.FloorToInt(Mathf.Repeat(Mathf.Atan2(delta.y, delta.x), Mathf.PI * 2f) /
                                               (Mathf.PI * 2f) * angularBins) % angularBins;
                    float distance = delta.magnitude;
                    if (distance <= ringDistance[bin]) continue;
                    ringDistance[bin] = distance;
                    ring[bin] = p;
                }

                int lakeFaces = 0;
                int startBin = random.Next(angularBins);
                for (int k = 0; k < angularBins && lakeFaces < 2 && lakeFacesPlaced < 8 && placed.Count < budget; k++)
                {
                    int bin = (startBin + k) % angularBins;
                    if (ringDistance[bin] < 0f) continue;
                    Vector2 shore = ring[bin];
                    Vector2 gradient = Gradient(shore.x, shore.y);
                    if (gradient.magnitude < 0.74f) continue; // only anchor slabs on genuinely steep shore faces
                    Vector2 front = -gradient.normalized;
                    Vector2 outward = new Vector2(lake.Edge(shore.x + 1f, shore.y) - lake.Edge(shore.x - 1f, shore.y),
                                                  lake.Edge(shore.x, shore.y + 1f) - lake.Edge(shore.x, shore.y - 1f));
                    if (outward.sqrMagnitude < 1e-4f) continue;
                    outward.Normalize();
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        Vector2 at = shore + outward * (7f + attempt * 4.5f);
                        if (!Place(at, front, Range(7f, 12f))) continue;
                        lakeFaces++;
                        lakeFacesPlaced++;
                        break;
                    }
                }
            }

            // The head of every creek: the water comes out from under a rock face (backing off until it fits).
            foreach (var river in Waterways.Rivers)
            {
                if (!river.name.EndsWith(" Creek") || river.path.Length < 2 || creekHeadsPlaced >= 8) continue;
                var head = new Vector2(river.path[0].x, river.path[0].z);
                var next = new Vector2(river.path[1].x, river.path[1].z);
                var down = (next - head).normalized;
                foreach (float back in new[] { 4f, 8f, 13f, 19f })
                    if (Place(head - down * back, down, Range(6f, 9f))) { creekHeadsPlaced++; break; }
            }

            // Sparse bank outcrops: sample less often and require a real escarpment, leaving long stretches of natural terrain between formations.
            foreach (var river in Waterways.Rivers)
                for (int i = 0; i + 1 < river.path.Length && riverBanksPlaced < 10 && placed.Count < budget; i += 9)
                {
                    Vector3 a = river.path[i], b = river.path[i + 1];
                    var dir = new Vector2(b.x - a.x, b.z - a.z).normalized;
                    var side = new Vector2(-dir.y, dir.x);
                    foreach (float s in new[] { -1f, 1f })
                    {
                        if (Range(0f, 1f) > 0.48f) continue;
                        for (float o = river.half[i] + 6f; o < river.half[i] + 27f; o += 7f)
                        {
                            var at = new Vector2(a.x, a.z) + side * (o * s);
                            var g = Gradient(at.x, at.y);
                            if (g.magnitude < 0.82f) continue;
                            if (Place(at, -g.normalized, Range(5f, 9f))) { riverBanksPlaced++; break; }
                        }
                    }
                }

            // A small number of ridge outcrops; continuous steep slopes remain textured terrain rather than tiled meshes.
            for (int candidate = 0; candidate < 4200 && placed.Count < budget && uplandFacesPlaced < 8; candidate++)
            {
                var at = new Vector2(Range(-315f, 315f), Range(-315f, 315f));
                float ridgeBand = Mathf.PerlinNoise(at.x * 0.0045f + 31.7f, at.y * 0.0045f - 8.3f);
                float outcropPatch = Mathf.PerlinNoise(at.x * 0.017f - 17.1f, at.y * 0.017f + 46.9f);
                if (ridgeBand < 0.35f || outcropPatch < 0.31f) continue;
                var g = Gradient(at.x, at.y);
                if (g.magnitude < 0.72f) continue;
                float probability = Mathf.Lerp(0.16f, 0.38f, Mathf.InverseLerp(0.72f, 1.35f, g.magnitude));
                if (Range(0f, 1f) > probability) continue;
                float width = Mathf.Lerp(5f, 9f, Mathf.Clamp01((ridgeBand - 0.35f) * 1.25f));
                if (Place(at, -g.normalized, width * Range(0.82f, 1.18f))) uplandFacesPlaced++;
            }
            report.AppendLine("Cliff outcrops: " + placed.Count + " interlocking anchor faces (lake=" + lakeFacesPlaced + ", creek heads=" + creekHeadsPlaced +
                              ", river banks=" + riverBanksPlaced + ", upland=" + uplandFacesPlaced + "; join spacing " + separation.ToString("F2") +
                              " x combined width; source model " + size.ToString("F1") + ").");
        }
        catch (Exception e)
        {
            report.AppendLine("WARNING: cliff rocks not placed: " + e);
        }
    }

    // ------------------------------------------------------------------ physics

    // Gives a placed object something to collide with. Trees get a trunk-sized capsule (the crown is soft), everything else
    // its real mesh. Does nothing if it already has a collider.
    public static void AddColliders(GameObject go, bool tree)
    {
        if (go == null || go.GetComponentInChildren<Collider>(true) != null) return;
        if (tree)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            float height = Mathf.Min(bounds.size.y, 9f);
            var scale = go.transform.lossyScale;
            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = 0.3f / Mathf.Max(Mathf.Max(scale.x, scale.z), 0.01f);
            capsule.height = height / Mathf.Max(scale.y, 0.01f);
            capsule.center = go.transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y + height * 0.5f, bounds.center.z));
            return;
        }
        foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null)
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
    }

    // ------------------------------------------------------------------ trees standing on their trunks

    static readonly Dictionary<Mesh, Vector3> trunkFeet = new Dictionary<Mesh, Vector3>();

    static bool IsTrunk(Material material)
    {
        return material != null && material.name.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // How far above its pivot a hand-placed tree's trunk ends (0 when the trunk reaches the pivot or below).
    public static float TrunkGap(Transform tree)
    {
        float lowest = float.MaxValue;
        foreach (var filter in tree.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            var mesh = filter.sharedMesh;
            if (renderer == null || mesh == null) continue;
            if (!trunkFeet.TryGetValue(mesh, out Vector3 foot))
            {
                var materials = renderer.sharedMaterials;
                var v = mesh.vertices;
                float low = float.MaxValue;
                foot = new Vector3(float.NaN, 0f, 0f);
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (materials.Length == 0 || !IsTrunk(materials[Mathf.Min(s, materials.Length - 1)])) continue;
                    foreach (int i in mesh.GetTriangles(s))
                    {
                        float y = filter.transform.TransformPoint(v[i]).y;
                        if (y < low) { low = y; foot = v[i]; }
                    }
                }
                trunkFeet[mesh] = foot;
            }
            if (!float.IsNaN(foot.x)) lowest = Mathf.Min(lowest, filter.transform.TransformPoint(foot).y);
        }
        return lowest == float.MaxValue ? 0f : Mathf.Max(0f, lowest - tree.position.y);
    }

    // Moves each hill tree species down until the foot of its trunk is at ground level. Safe to run again.
    public static void GroundHillTrees(FarForest forest, StringBuilder report)
    {
        if (forest.species == null) return;
        foreach (var species in forest.species)
        {
            if (species == null || species.lods == null || species.lods.Length == 0) continue;
            float low = float.MaxValue;
            foreach (var part in species.lods[0].parts)
            {
                if (part.mesh == null || !IsTrunk(part.material)) continue;
                var v = part.mesh.vertices;
                foreach (int i in part.mesh.GetTriangles(part.submesh))
                    low = Mathf.Min(low, part.local.MultiplyPoint3x4(v[i]).y);
            }
            if (low == float.MaxValue || low <= 0.05f) continue;
            var drop = Matrix4x4.Translate(new Vector3(0f, -low, 0f));
            foreach (var lod in species.lods)
                foreach (var part in lod.parts) part.local = drop * part.local;
            report.AppendLine("Tree " + species.name + " was " + low.ToString("F2") + " m above its pivot; lowered.");
        }
        EditorUtility.SetDirty(forest);
    }
}
