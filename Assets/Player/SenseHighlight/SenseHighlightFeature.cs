using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Player
{
/// <summary>
/// Sprites to outline while sensing. <see cref="SenseVisuals"/> fills these when the zoom starts;
/// <see cref="SenseHighlightFeature"/> reads them every frame the sense is showing.
/// </summary>
public static class SenseHighlightTargets
{
    /// <summary>Outlined, and red where their painted moss is slippery.</summary>
    public static readonly List<Renderer> Climbable = new();

    /// <summary>Slippery all over (the Slippery layer), so the whole piece glows red.</summary>
    public static readonly List<Renderer> Slippery = new();

    /// <summary>Every layer the targets were picked from. Cameras that cull all of them skip the pass.</summary>
    public static int Layers;

    public static bool Any => Climbable.Count > 0 || Slippery.Count > 0;

    public static void Clear()
    {
        Climbable.Clear();
        Slippery.Clear();
        Layers = 0;
    }
}

/// <summary>
/// Sense-mode highlight of climbable trees. Add it to Renderer2D <b>below SenseOverlay</b>.
///
/// <para>Two passes, right after SenseOverlay and before bloom:</para>
/// <list type="number">
/// <item>Mask: every target sprite drawn into an offscreen mask with no depth test, so leaves in
/// front hide nothing. Red is the silhouette, green is slippery moss.</item>
/// <item>Composite: the mask's edges added on top of the grayed image in HDR, so they glow.</item>
/// </list>
/// Runs only in Game cameras and only while <c>_SenseAmount</c> is above zero.
/// </summary>
public class SenseHighlightFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class Settings
    {
        [Tooltip("Edge colour on trunks and branches. Main Camera skips bloom, so above 1 only saturates.")]
        [ColorUsage(false, true)] public Color edgeColor = new(1.6f, 1.45f, 1.1f);

        [Tooltip("Glow on slippery moss: its edge plus a fill.")]
        [ColorUsage(false, true)] public Color mossColor = new(1.5f, 0.08f, 0.04f);

        [Tooltip("Edge thickness in pixels at 1080p. Scales with the screen.")]
        [Min(0f)] public float edgeWidth = 3f;

        [Tooltip("Edge opacity. 1 draws solid edges over the image, 0 hides them. Fills are unaffected.")]
        [Range(0f, 1f)] public float edgeAlpha = 1f;

        [Tooltip("How much of the edge colour fills the whole trunk, so it reads behind leaves.")]
        [Range(0f, 1f)] public float fillOpacity = 0.06f;

        [Tooltip("How much of the moss colour fills slippery patches.")]
        [Range(0f, 1f)] public float mossFillOpacity = 0.5f;
    }

    [SerializeField] private Settings settings = new();

    [Tooltip("Hidden/TheLastAcorn/SenseHighlightMask. Referenced here so builds keep it.")]
    [SerializeField] private Shader maskShader;

    [Tooltip("Hidden/TheLastAcorn/SenseHighlightComposite. Referenced here so builds keep it.")]
    [SerializeField] private Shader compositeShader;

    private static readonly int SenseAmountId = Shader.PropertyToID("_SenseAmount");
    private static readonly int SlipperyId = Shader.PropertyToID("_Slippery");

    private Material plainMask;
    private Material slipperyMask;
    private Material composite;
    private HighlightPass pass;

    public override void Create()
    {
        if (maskShader == null) maskShader = Shader.Find("Hidden/TheLastAcorn/SenseHighlightMask");
        if (compositeShader == null) compositeShader = Shader.Find("Hidden/TheLastAcorn/SenseHighlightComposite");

        DestroyMaterials();
        if (maskShader == null || compositeShader == null) return;

        plainMask = CoreUtils.CreateEngineMaterial(maskShader);
        slipperyMask = CoreUtils.CreateEngineMaterial(maskShader);
        slipperyMask.SetFloat(SlipperyId, 1f);
        composite = CoreUtils.CreateEngineMaterial(compositeShader);

        // Just after SenseOverlay (BeforeRenderingPostProcessing) so the edges skip its graying.
        pass = new HighlightPass(settings, plainMask, slipperyMask, composite)
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing + 1
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (pass == null) return;
        if (renderingData.cameraData.cameraType != CameraType.Game) return;
        if (Shader.GetGlobalFloat(SenseAmountId) <= 0.001f || !SenseHighlightTargets.Any) return;

        // The levels stack a perspective Background Camera under the ortho Main Camera. Only a
        // camera that renders the trees may outline them, or they come out shifted and shrunk.
        if ((renderingData.cameraData.camera.cullingMask & SenseHighlightTargets.Layers) == 0) return;

        renderer.EnqueuePass(pass);
    }

    protected override void Dispose(bool disposing) => DestroyMaterials();

    private void DestroyMaterials()
    {
        CoreUtils.Destroy(plainMask);
        CoreUtils.Destroy(slipperyMask);
        CoreUtils.Destroy(composite);
        plainMask = slipperyMask = composite = null;
        pass = null;
    }

    private class HighlightPass : ScriptableRenderPass
    {
        private static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        private static readonly int MossColorId = Shader.PropertyToID("_MossColor");
        private static readonly int EdgeWidthId = Shader.PropertyToID("_EdgeWidth");
        private static readonly int EdgeAlphaId = Shader.PropertyToID("_EdgeAlpha");
        private static readonly int FillOpacityId = Shader.PropertyToID("_FillOpacity");
        private static readonly int MossFillOpacityId = Shader.PropertyToID("_MossFillOpacity");
        private static readonly int MaskTexelSizeId = Shader.PropertyToID("_MaskTexelSize");

        private readonly Settings settings;
        private readonly Material plainMask;
        private readonly Material slipperyMask;
        private readonly Material composite;

        private class MaskData
        {
            public Material plain;
            public Material slippery;
            public int cullingMask;
            public Matrix4x4 view;
            public Matrix4x4 maskProjection;
            public Matrix4x4 cameraProjection;
        }

        private class CompositeData
        {
            public TextureHandle mask;
            public Material material;
            public Vector4 scaleBias;
        }

        public HighlightPass(Settings settings, Material plainMask, Material slipperyMask, Material composite)
        {
            this.settings = settings;
            this.plainMask = plainMask;
            this.slipperyMask = slipperyMask;
            this.composite = composite;
            profilingSampler = new ProfilingSampler("Sense Highlight");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            UniversalResourceData resources = frameData.Get<UniversalResourceData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();

            // Main Camera, last in the stack, draws straight to the backbuffer here (Renderer2D
            // gives it no intermediate texture, so SenseOverlay and bloom never reach it either).
            // Blending onto the backbuffer still works; only the mask's flip differs.
            bool toBackbuffer = resources.isActiveTargetBackBuffer;

            int width = cameraData.cameraTargetDescriptor.width;
            int height = cameraData.cameraTargetDescriptor.height;

            var desc = new TextureDesc(width, height)
            {
                name = "_SenseHighlightMask",
                format = GraphicsFormat.R8G8B8A8_UNorm,
                clearBuffer = true,
                clearColor = Color.clear
            };
            TextureHandle mask = renderGraph.CreateTexture(desc);

            using (var builder = renderGraph.AddRasterRenderPass<MaskData>("Sense Highlight Mask", out var data, profilingSampler))
            {
                data.plain = plainMask;
                data.slippery = slipperyMask;
                data.cullingMask = cameraData.camera.cullingMask;
                data.view = cameraData.GetViewMatrix();
                data.maskProjection = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true);
                data.cameraProjection = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), !toBackbuffer);
                builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (MaskData d, RasterGraphContext context) =>
                {
                    // Explicit, so the mask is always in render-texture orientation whatever the
                    // camera's own target is. Put back what this camera had afterwards.
                    RenderingUtils.SetViewAndProjectionMatrices(context.cmd, d.view, d.maskProjection, false);
                    Draw(context.cmd, SenseHighlightTargets.Climbable, d.plain, d.cullingMask);
                    Draw(context.cmd, SenseHighlightTargets.Slippery, d.slippery, d.cullingMask);
                    RenderingUtils.SetViewAndProjectionMatrices(context.cmd, d.view, d.cameraProjection, false);
                });
            }

            composite.SetColor(EdgeColorId, settings.edgeColor);
            composite.SetColor(MossColorId, settings.mossColor);
            composite.SetFloat(EdgeWidthId, settings.edgeWidth);
            composite.SetFloat(EdgeAlphaId, settings.edgeAlpha);
            composite.SetFloat(FillOpacityId, settings.fillOpacity);
            composite.SetFloat(MossFillOpacityId, settings.mossFillOpacity);
            composite.SetVector(MaskTexelSizeId, new Vector4(1f / width, 1f / height, width, height));

            using (var builder = renderGraph.AddRasterRenderPass<CompositeData>("Sense Highlight Composite", out var data, profilingSampler))
            {
                data.mask = mask;
                data.material = composite;
                // Same rule as URP's final blit: texture to backbuffer flips on top-left-origin APIs.
                bool flip = toBackbuffer && cameraData.targetTexture == null && SystemInfo.graphicsUVStartsAtTop;
                data.scaleBias = flip ? new Vector4(1f, -1f, 0f, 1f) : new Vector4(1f, 1f, 0f, 0f);
                builder.UseTexture(mask, AccessFlags.Read);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (CompositeData d, RasterGraphContext context) =>
                {
                    Blitter.BlitTexture(context.cmd, d.mask, d.scaleBias, d.material, 0);
                });
            }
        }

        private static void Draw(RasterCommandBuffer cmd, List<Renderer> renderers, Material material, int cullingMask)
        {
            foreach (Renderer r in renderers)
            {
                // isVisible skips anything no camera can see, so a big level costs only what's on screen.
                if (r == null || !r.enabled || !r.isVisible) continue;
                if ((cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                cmd.DrawRenderer(r, material, 0, 0);
            }
        }
    }
}
}
