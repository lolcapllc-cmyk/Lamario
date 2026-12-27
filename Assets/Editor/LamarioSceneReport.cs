using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Lists what GrassScene draws: models, triangle counts, materials and scatter layers.</summary>
public static class LamarioSceneReport
{
    public static void Run()
    {
        var o = new StringBuilder();
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity");
        string Tri(Mesh m, int s) => m == null ? "null" : (m.GetIndexCount(s) / 3).ToString();
        foreach (var f in Object.FindObjectsByType<FarForest>(FindObjectsInactive.Include))
        {
            o.AppendLine($"FOREST spacing {f.spacing} draw {f.drawDistance} line {f.treeLine}");
            foreach (var s in f.species)
            {
                o.AppendLine($" {s.name} w{s.weight} r{s.radius} crown{s.crownHeight}");
                foreach (var l in s.lods) o.AppendLine("  lod<" + l.maxDistance + ": " + string.Join(" | ", l.parts.Select(p =>
                    $"{p.mesh.name}[{p.submesh}/{p.mesh.subMeshCount}] {Tri(p.mesh, p.submesh)} {p.material.name} b{p.mesh.bounds.size} s{p.local.lossyScale} t{(Vector3)p.local.GetColumn(3)} read{p.mesh.isReadable} col{p.mesh.colors32.Length > 0} {AssetDatabase.GetAssetPath(p.mesh)}")));
            }
        }
        void Plants(string n, GrassField.Plant[] a)
        {
            if (a == null) return;
            foreach (var p in a) o.AppendLine($"  {n} w{p.width}: " + string.Join(" | ", p.parts.Select(q => q.mesh == null || q.material == null ? "MISSING" :
                $"{q.mesh.name} {Tri(q.mesh, q.submesh)} {q.material.name} size{Vector3.Scale(q.mesh.bounds.size, q.local.lossyScale)} col{q.mesh.colors32.Length > 0}")));
        }
        foreach (var g in Object.FindObjectsByType<GrassField>(FindObjectsInactive.Include))
        {
            o.AppendLine($"GRASS near{g.nearDistance} mid{g.midDistance} detail{g.detailEnd} end{g.grassEnd} horizon{g.horizonEnd}");
            Plants("near", g.near); Plants("mid", g.mid); Plants("far", g.far); Plants("tall", g.tall); Plants("seeds", g.seeds); Plants("distant", g.distant);
        }
        foreach (var h in Object.FindObjectsByType<HillScatter>(FindObjectsInactive.Include))
            foreach (var l in h.layers)
            {
                o.AppendLine($"LAYER {l.name} spacing{l.spacing} chance{l.chance} scale{l.minScale}-{l.maxScale} draw{l.drawDistance} dyn{l.dynamicPhysics} col{l.collisionProxies}");
                Plants(l.name, l.plants);
            }
        o.AppendLine("ROOTS");
        foreach (var r in scene.GetRootGameObjects())
        {
            var rs = r.GetComponentsInChildren<MeshRenderer>(true);
            long tris = 0;
            foreach (var mr in rs) { var mf = mr.GetComponent<MeshFilter>(); if (mf && mf.sharedMesh) for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += mf.sharedMesh.GetIndexCount(s) / 3; }
            o.AppendLine($" {r.name} active{r.activeSelf} renderers{rs.Length} tris{tris} lodgroups{r.GetComponentsInChildren<LODGroup>(true).Length} colliders{r.GetComponentsInChildren<Collider>(true).Length} comps[{string.Join(",", r.GetComponents<Component>().Select(c => c ? c.GetType().Name : "MISSING"))}]");
        }
        o.AppendLine("MODELS (scene renderers by mesh)");
        foreach (var g in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include).Where(m => m.GetComponent<MeshFilter>()?.sharedMesh != null && !m.name.StartsWith("Terrain") && !m.name.StartsWith("Water"))
            .GroupBy(m => m.GetComponent<MeshFilter>().sharedMesh).OrderByDescending(g => g.Count()))
        {
            var m = g.Key; var e = g.First();
            o.AppendLine($" {g.Count()}x {m.name} tris{Enumerable.Range(0, m.subMeshCount).Sum(s => m.GetIndexCount(s) / 3)} mats[{string.Join(",", e.sharedMaterials.Select(x => x ? x.name + ":" + x.shader.name : "NULL"))}] size{e.bounds.size} parent {e.transform.root.name}/{e.transform.parent?.name} {AssetDatabase.GetAssetPath(m)}");
        }
        foreach (var n in new[] { "ForestTerrain", "StreamWater" })
        {
            var r = scene.GetRootGameObjects().FirstOrDefault(x => x.name == n);
            if (r == null) continue;
            foreach (var mf in r.GetComponentsInChildren<MeshFilter>(true).Take(6)) o.AppendLine($" {n}/{mf.name} v{mf.sharedMesh.vertexCount} b{mf.sharedMesh.bounds} uv2:{mf.sharedMesh.uv2.Length} mats {string.Join(",", mf.GetComponent<MeshRenderer>().sharedMaterials.Select(x => x.name))}");
        }
        o.AppendLine("MATERIALS");
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            o.AppendLine($" {p} | {m.shader.name} | " + string.Join(" ", m.GetTexturePropertyNames().Where(t => m.GetTexture(t) != null).Select(t => t + "=" + AssetDatabase.GetAssetPath(m.GetTexture(t)) + "(" + m.GetTexture(t).width + ")")));
        }
        Directory.CreateDirectory("Logs/Audit");
        File.WriteAllText("Logs/Audit/scene_report.txt", o.ToString());
        Debug.Log("LAMARIO: report written");
        EditorApplication.Exit(0);
    }
}
