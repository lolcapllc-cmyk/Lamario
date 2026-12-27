using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Hands plants, trees and stones to the graphics card: every place of the frame goes once into one buffer there, and each kind is one
/// indirect call that says where in it to read. Graphics.RenderMeshInstanced copies and inverts every matrix again for the picture, for
/// the depth and for each shadow map, which was most of the frame. The shaders read the buffer in LamPlace (LamarioCommon.hlsl).
/// </summary>
public static class LamarioDraw
{
    const int MostPlaces = 400000, MostCalls = 6000;
    static GraphicsBuffer places, calls;
    static int frame = -1, placed, called;
    static NativeArray<Matrix4x4> waiting;
    static NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs> orders;
    static int sentPlaces, sentCalls;
    static readonly Dictionary<(Mesh, int, int), GraphicsBuffer.IndirectDrawIndexedArgs> ranges = new Dictionary<(Mesh, int, int), GraphicsBuffer.IndirectDrawIndexedArgs>();
    static readonly MaterialPropertyBlock plain = new MaterialPropertyBlock();
    static readonly Dictionary<Material, bool> able = new Dictionary<Material, bool>();
    static readonly int PlacesId = Shader.PropertyToID("_LamPlaces"), FirstId = Shader.PropertyToID("_LamFirst"), FadeId = Shader.PropertyToID("_LamFade");

    /// <summary>What was drawn in the last frame (for the checks).</summary>
    public static int Places { get; private set; }
    public static int Calls { get; private set; }
    public static bool Off;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() { Release(); able.Clear(); ranges.Clear(); shallow.Clear(); Off = false; }
    static void Release() { places?.Release(); calls?.Release(); places = calls = null; if (waiting.IsCreated) waiting.Dispose(); if (orders.IsCreated) orders.Dispose(); frame = -1; }

    static bool Ready()
    {
        if (places == null)
        {
            places = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MostPlaces, 64);
            calls = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, MostCalls, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            waiting = new NativeArray<Matrix4x4>(MostPlaces, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            orders = new NativeArray<GraphicsBuffer.IndirectDrawIndexedArgs>(MostCalls, Allocator.Persistent);
            Application.quitting -= Release; Application.quitting += Release;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= Release; UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Release;
#endif
        }
        if (frame != Time.frameCount) { Places = placed; Calls = called; frame = Time.frameCount; placed = called = sentPlaces = sentCalls = 0; }
        return true;
    }

    static readonly Dictionary<Material, Material> shallow = new Dictionary<Material, Material>();

    /// <summary>Small plants are left out of the depth picture taken before the real one: nothing needs them there, and it doubled their cost.</summary>
    public static Material Shallow(Material m)
    {
        if (!Application.isPlaying) return m;
        if (!shallow.TryGetValue(m, out var own) || own == null) { shallow[m] = own = new Material(m) { hideFlags = HideFlags.DontSave }; own.SetShaderPassEnabled("DepthOnly", false); own.SetShaderPassEnabled("DepthNormals", false); own.SetShaderPassEnabled("DepthNormalsOnly", false); }
        return own;
    }

    static bool Knows(Material m)
    {
        if (!able.TryGetValue(m, out bool yes)) able[m] = yes = m.shader.name.StartsWith("Lamario/", System.StringComparison.Ordinal);
        return yes;
    }

    public static void Instanced(in RenderParams with, Mesh mesh, int submesh, Matrix4x4[] at, int count, int start = 0, float fade = 0f)
    {
        if (count <= 0) return;
        // Outside of play the scene view may ask many times in one frame; the plain way is quick enough there.
        if (Off || !Application.isPlaying || !Knows(with.material) || !Ready() || placed + count > MostPlaces || called >= MostCalls)
        {
            for (int s = 0; s < count; s += 1023) Graphics.RenderMeshInstanced(with, mesh, submesh, at, Mathf.Min(1023, count - s), start + s);
            return;
        }
        NativeArray<Matrix4x4>.Copy(at, start, waiting, placed, count);
        var key = (mesh, submesh, with.forceMeshLod);
        if (!ranges.TryGetValue(key, out var a))
        {
            a.baseVertexIndex = mesh.GetBaseVertex(submesh); a.startInstance = 0; a.indexCountPerInstance = mesh.GetIndexCount(submesh); a.startIndex = mesh.GetIndexStart(submesh);
            if (mesh.lodCount > 1)
            {
                var range = mesh.GetLod(submesh, Mathf.Clamp(with.forceMeshLod, 0, mesh.lodCount - 1));
                a.indexCountPerInstance = range.indexCount; a.startIndex += range.indexStart;
            }
            ranges[key] = a;
        }
        a.instanceCount = (uint)count; orders[called] = a;
        var p = with; p.matProps ??= plain; p.forceMeshLod = -1;
        p.matProps.SetBuffer(PlacesId, places); p.matProps.SetInteger(FirstId, placed); p.matProps.SetFloat(FadeId, fade);
        Graphics.RenderMeshIndirect(p, mesh, calls, 1, called);
        placed += count; called++;
    }

    /// <summary>Sends everything gathered since the last time to the card in one go. Whoever draws calls this when done, before the camera renders.</summary>
    public static void Flush()
    {
        if (places == null || frame != Time.frameCount) return;
        if (placed > sentPlaces) places.SetData(waiting, sentPlaces, sentPlaces, placed - sentPlaces);
        if (called > sentCalls) calls.SetData(orders, sentCalls, sentCalls, called - sentCalls);
        sentPlaces = placed; sentCalls = called;
    }
}
