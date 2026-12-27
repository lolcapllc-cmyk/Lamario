using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws the plants set by hand in the meadow. Each was an object of its own, asking the graphics card for itself, once for the picture
/// and again for every shadow map; here all plants of a kind go in one call, with as much detail as their size on the screen deserves.
/// Things with weight or a script that moves them are left alone.
/// </summary>
public sealed class LamarioPlants : MonoBehaviour
{
    class Kind { public Mesh mesh; public int submesh; public Material material; public float size; public readonly List<Matrix4x4> all = new List<Matrix4x4>(); public readonly List<Vector4> balls = new List<Vector4>(); }
    class Pile { public readonly Matrix4x4[] m = new Matrix4x4[1023]; public int count; }

    readonly List<Kind> kinds = new List<Kind>();
    readonly List<MeshRenderer> taken = new List<MeshRenderer>();
    readonly Pile[] piles = new Pile[32];
    readonly Plane[] planes = new Plane[6];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin() { var plants = GameObject.Find("Plants"); if (plants != null && plants.GetComponent<LamarioPlants>() == null) plants.AddComponent<LamarioPlants>(); }

    void OnEnable()
    {
        var map = new Dictionary<(Mesh, int, Material), Kind>();
        foreach (var r in GetComponentsInChildren<MeshRenderer>())
        {
            var f = r.GetComponent<MeshFilter>();
            if (!r.enabled || f == null || f.sharedMesh == null || r.GetComponentInParent<Rigidbody>() != null || r.GetComponentInParent<WorldPhysicsProp>() != null || r.GetComponentInParent<LODGroup>() != null) continue;
            var materials = r.sharedMaterials; bool fit = materials.Length > 0;
            foreach (var m in materials) if (m == null || !m.enableInstancing || m.shader.name != "Lamario/Plant") fit = false;
            if (!fit) continue;
            for (int s = 0; s < materials.Length; s++)
            {
                var key = (f.sharedMesh, Mathf.Min(s, f.sharedMesh.subMeshCount - 1), materials[s]);
                if (!map.TryGetValue(key, out var kind)) { map[key] = kind = new Kind { mesh = key.Item1, submesh = key.Item2, material = key.Item3 }; kinds.Add(kind); }
                kind.all.Add(r.transform.localToWorldMatrix); var b = r.bounds; kind.balls.Add(new Vector4(b.center.x, b.center.y, b.center.z, b.extents.magnitude));
                kind.size = Mathf.Max(kind.size, b.size.y);
            }
            r.enabled = false; taken.Add(r);
        }
        RenderPipelineManager.beginCameraRendering += Draw;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Draw;
        foreach (var r in taken) if (r != null) r.enabled = true;
        taken.Clear(); kinds.Clear();
    }

    void Draw(ScriptableRenderContext context, Camera cam)
    {
        if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var eye = cam.transform.position; float zoom = cam.pixelHeight * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        foreach (var kind in kinds)
        {
            for (int i = 0; i < kind.all.Count; i++)
            {
                var b = kind.balls[i]; var at = (Vector3)b; float d = Mathf.Max(0.5f, (at - eye).magnitude - b.w);
                if (b.w * 2f * zoom / d < 5f) continue;                                   // less than five pixels
                bool shadow = d < Mathf.Clamp(kind.size * 28f, 9f, 55f); float reach = b.w + (shadow ? 3f : 0.2f); bool seen = true;
                for (int p = 0; p < 6; p++) if (planes[p].GetDistanceToPoint(at) < -reach) { seen = false; break; }
                if (!seen) continue;
                int slot = Mathf.Clamp(HillScatter.DetailFor(kind.mesh, d / Mathf.Max(kind.all[i].lossyScale.y, 0.05f)) + 1, 0, 15) * 2 + (shadow ? 1 : 0);
                var pile = piles[slot] ??= new Pile(); pile.m[pile.count++] = kind.all[i];
                if (pile.count == 1023) Send(cam, kind, slot, pile);
            }
            for (int s = 0; s < 32; s++) if (piles[s] != null && piles[s].count > 0) Send(cam, kind, s, piles[s]);
        }
        LamarioDraw.Flush();
    }

    void Send(Camera cam, Kind kind, int slot, Pile pile)
    {
        var p = new RenderParams(LamarioDraw.Shallow(kind.material)) { camera = cam, layer = gameObject.layer, worldBounds = new Bounds(cam.transform.position, Vector3.one * 600f), receiveShadows = true, lightProbeUsage = LightProbeUsage.Off,
            forceMeshLod = slot / 2 - 1, shadowCastingMode = (slot & 1) == 1 ? ShadowCastingMode.On : ShadowCastingMode.Off };
        LamarioDraw.Instanced(p, kind.mesh, kind.submesh, pile.m, pile.count);
        pile.count = 0;
    }
}
