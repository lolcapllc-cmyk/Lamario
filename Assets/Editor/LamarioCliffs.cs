using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// The cliffs: solid rock with beds, joints, ledges and overhangs, made by Tools/landscape/rock.py (rock.bin) and turned here
/// into meshes with colliders. One tile is 48 m wide.
/// </summary>
public static class LamarioCliffs
{
    public const string Folder = "Assets/Ground/Cliffs";
    const string Source = "Tools/landscape/data/rock.bin";

    public static Material Rock()
    {
        string path = Folder + "/Cliff.mat";
        Directory.CreateDirectory(Folder);
        var shader = Shader.Find("Lamario/Cliff");
        if (shader == null) throw new Exception("shader Lamario/Cliff did not compile");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        m.shader = shader;
        foreach (var name in new[] { "Cliff", "Lichen", "Moss", "Turf", "Wall" })
            foreach (var part in new[] { "_CH", "_NOS" })
                m.SetTexture("_" + name + part, AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Ground/Textures/" + name + part + ".png"));
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>Only the cliffs again, after rock.py has made new ones.</summary>
    public static void Run()
    {
        var report = new StringBuilder();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity");
        Build(scene, report);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        Debug.Log("LAMARIO: " + report);
        LamarioLook.Reapply();
    }

    public static void Build(Scene scene, StringBuilder report)
    {
        foreach (var old in scene.GetRootGameObjects().Where(g => g.name == "Cliffs").ToArray()) UnityEngine.Object.DestroyImmediate(old);
        var root = new GameObject("Cliffs");
        SceneManager.MoveGameObjectToScene(root, scene);
        var material = Rock();
        int triangles = 0, tiles;
        AssetDatabase.StartAssetEditing();
        try
        {
            using var r = new BinaryReader(new BufferedStream(File.OpenRead(Source), 1 << 20));
            T[] Read<T>(int count) where T : struct
            {
                var bytes = r.ReadBytes(count * System.Runtime.InteropServices.Marshal.SizeOf<T>());
                return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, T>(bytes).ToArray();
            }
            tiles = r.ReadInt32();
            for (int k = 0; k < tiles; k++)
            {
                int tx = r.ReadInt32(), tz = r.ReadInt32(), nv = r.ReadInt32(), nt = r.ReadInt32();
                var v = Read<Vector3>(nv); var n = Read<Vector3>(nv); var ao = Read<float>(nv); var q = Read<float>(nv); var on = Read<Vector4>(nv); var t = Read<int>(nt * 3);
                var uv = new Vector2[nv];
                var at = new Vector3(tx, 0f, tz);
                for (int i = 0; i < nv; i++) { v[i] -= at; uv[i] = new Vector2(ao[i], q[i]); }
                string name = "Cliff_" + (tx + 1000) / 48 + "_" + (tz + 1000) / 48, path = Folder + "/" + name + ".asset";
                var mesh = new Mesh { name = name, indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv); mesh.SetUVs(1, on);
                mesh.SetTriangles(t, 0);
                mesh.RecalculateBounds();
                // Rougher shapes for the distance; Unity picks one by its size on the screen.
                MeshLodUtility.GenerateMeshLods(mesh, 5);
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                var go = new GameObject(name) { isStatic = false };
                go.transform.SetParent(root.transform, false);
                go.transform.position = at;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.meshLodSelectionBias = -1.3f;       // skylines keep their true outline
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
                triangles += nt;
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        report.AppendLine("Cliffs: " + tiles + " tiles of solid rock, " + triangles + " triangles.");
    }
}
