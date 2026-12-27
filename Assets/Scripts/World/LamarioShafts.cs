using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>Beams of sun in the air (Shaders/LamarioShafts.shader): marched at half size, smoothed twice, added to the picture before the film curve.</summary>
public sealed class LamarioShafts : ScriptableRendererFeature
{
    public Shader shader;
    Material material; Pass pass;

    public override void Create() { pass = new Pass { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing }; }
    protected override void Dispose(bool all) { CoreUtils.Destroy(material); material = null; }
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        var kind = data.cameraData.cameraType; if (shader == null || kind != CameraType.Game && kind != CameraType.SceneView) return;
        var sun = RenderSettings.sun; if (sun == null || !sun.isActiveAndEnabled || sun.intensity < 0.02f) return;
        if (material == null) material = CoreUtils.CreateEngineMaterial(shader);
        pass.material = material; pass.ConfigureInput(ScriptableRenderPassInput.Depth); renderer.EnqueuePass(pass);
    }

    sealed class Pass : ScriptableRenderPass
    {
        public Material material;
        static readonly int Texel = Shader.PropertyToID("_LamShaftTexel");
        class Data { public TextureHandle from; public Material material; public int index; public Vector4 texel; }

        void Step(RenderGraph graph, string name, TextureHandle from, TextureHandle to, int index, Vector4 texel)
        {
            using var b = graph.AddRasterRenderPass<Data>(name, out var d);
            d.from = from; d.material = material; d.index = index; d.texel = texel;
            if (from.IsValid()) b.UseTexture(from);
            b.UseAllGlobalTextures(true); b.SetRenderAttachment(to, 0); b.AllowGlobalStateModification(true);
            b.SetRenderFunc(static (Data x, RasterGraphContext c) => { c.cmd.SetGlobalVector(Texel, x.texel); Blitter.BlitTexture(c.cmd, x.index == 0 ? (Texture)Texture2D.blackTexture : (RTHandle)x.from, new Vector4(1, 1, 0, 0), x.material, x.index); });
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var res = frame.Get<UniversalResourceData>(); var cam = frame.Get<UniversalCameraData>();
            var d = cam.cameraTargetDescriptor; d.width = Mathf.Max(1, d.width / 2); d.height = Mathf.Max(1, d.height / 2); d.msaaSamples = 1; d.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.None; d.graphicsFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32;
            var a = UniversalRenderer.CreateRenderGraphTexture(graph, d, "_LamShaftsA", false, FilterMode.Bilinear); var b = UniversalRenderer.CreateRenderGraphTexture(graph, d, "_LamShaftsB", false, FilterMode.Bilinear);
            float w = 1f / d.width, h = 1f / d.height;
            Step(graph, "Lamario Shafts March", TextureHandle.nullHandle, a, 0, Vector4.zero);
            Step(graph, "Lamario Shafts Smooth", a, b, 1, new Vector4(w, 0, w, h)); Step(graph, "Lamario Shafts Smooth 2", b, a, 1, new Vector4(0, h, w, h));
            Step(graph, "Lamario Shafts Add", a, res.activeColorTexture, 2, new Vector4(0, 0, w, h));
            // Last the glass itself, only for the eye of the player.
            if (cam.cameraType != CameraType.Game) return;
            var full = cam.cameraTargetDescriptor; full.msaaSamples = 1; full.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.None;
            var seen = UniversalRenderer.CreateRenderGraphTexture(graph, full, "_LamLens", false, FilterMode.Bilinear);
            Step(graph, "Lamario Lens", res.activeColorTexture, seen, 3, new Vector4(0, 0, 1f / full.width, 1f / full.height)); res.cameraColor = seen;
        }
    }
}
