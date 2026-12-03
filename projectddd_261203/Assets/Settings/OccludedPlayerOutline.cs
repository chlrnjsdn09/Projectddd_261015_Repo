using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using ZZZZ.Gameplay;

namespace ZZZZ.Rendering
{
    public sealed class OccludedPlayerOutline : ScriptableRendererFeature
    {
        [SerializeField] private Shader outlineShader;
        [SerializeField] private Color outlineColor = new Color(1f, 0.8f, 0.15f, 0.95f);
        [SerializeField, Range(1f, 4f), Tooltip("Width in reference-resolution pixels (270 pixels high).")]
        private float outlineWidth = 2f;
        [SerializeField, Min(0.01f)] private float depthBias = 0.08f;

        private Material material;
        private OutlinePass pass;
        private BlockPlayer player;
        private Renderer[] bodyRenderers;

        public override void Create()
        {
            CoreUtils.Destroy(material);
            material = outlineShader != null ? CoreUtils.CreateEngineMaterial(outlineShader) : null;
            pass = new OutlinePass();
            player = null;
            bodyRenderers = null;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (material == null || camera.cameraType != CameraType.Game || !camera.CompareTag("MainCamera"))
                return;
            if (player == null)
            {
                player = Object.FindAnyObjectByType<BlockPlayer>();
                bodyRenderers = player != null ? player.GetComponentsInChildren<MeshRenderer>() : null;
            }
            if (player == null || player.gameObject.scene != camera.gameObject.scene ||
                bodyRenderers == null || bodyRenderers.Length == 0)
                return;

            material.SetColor("_OutlineColor", outlineColor);
            material.SetFloat("_OutlineWidth", outlineWidth * Mathf.Max(1, Mathf.CeilToInt(camera.pixelHeight / 270f)));
            material.SetFloat("_DepthBias", depthBias);
            pass.Setup(material, bodyRenderers);
            renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(material);
            material = null;
        }

        private sealed class OutlinePass : ScriptableRenderPass
        {
            private static readonly int MaskId = Shader.PropertyToID("_ZZZZPlayerMask");
            private Material material;
            private Renderer[] renderers;

            private sealed class MaskData
            {
                public Material material;
                public Renderer[] renderers;
            }

            private sealed class CompositeData
            {
                public Material material;
                public TextureHandle source;
            }

            public OutlinePass()
            {
                // Run before pixelation, so the outline matches the game's pixel grid.
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                ConfigureInput(ScriptableRenderPassInput.Depth);
                requiresIntermediateTexture = true;
            }

            public void Setup(Material value, Renderer[] targets)
            {
                material = value;
                renderers = targets;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer || !resources.cameraDepthTexture.IsValid())
                    return;

                TextureHandle source = resources.activeColorTexture;
                var descriptor = graph.GetTextureDesc(source);
                var maskDescriptor = descriptor;
                maskDescriptor.name = "Player Silhouette and Eye Depth";
                maskDescriptor.colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
                maskDescriptor.msaaSamples = MSAASamples.None;
                maskDescriptor.bindTextureMS = false;
                maskDescriptor.filterMode = FilterMode.Point;
                maskDescriptor.clearBuffer = true;
                maskDescriptor.clearColor = Color.clear;
                var mask = graph.CreateTexture(maskDescriptor);

                var depthDescriptor = maskDescriptor;
                depthDescriptor.name = "Player Silhouette Private Depth";
                depthDescriptor.depthBufferBits = DepthBits.Depth24;
                var depth = graph.CreateTexture(depthDescriptor);

                using (var builder = graph.AddRasterRenderPass<MaskData>("Player Silhouette", out var data))
                {
                    data.material = material;
                    data.renderers = renderers;
                    builder.SetRenderAttachment(mask, 0);
                    builder.SetRenderAttachmentDepth(depth, AccessFlags.Write);
                    builder.SetGlobalTextureAfterPass(mask, MaskId);
                    builder.SetRenderFunc(static (MaskData draw, RasterGraphContext context) =>
                    {
                        // Draw only the player's meshes, even when the scene completely hides them.
                        foreach (Renderer target in draw.renderers)
                        {
                            if (target != null && target.enabled && target.gameObject.activeInHierarchy)
                                context.cmd.DrawRenderer(target, draw.material, 0, 0);
                        }
                    });
                }

                descriptor.name = "Occluded Player Outline Color";
                descriptor.clearBuffer = false;
                var output = graph.CreateTexture(descriptor);
                using (var builder = graph.AddRasterRenderPass<CompositeData>("Occluded Player Outline", out var data))
                {
                    data.material = material;
                    data.source = source;
                    builder.UseTexture(source);
                    builder.UseGlobalTexture(MaskId);
                    builder.UseTexture(resources.cameraDepthTexture);
                    builder.SetRenderAttachment(output, 0);
                    builder.SetRenderFunc(static (CompositeData draw, RasterGraphContext context) =>
                        Blitter.BlitTexture(context.cmd, draw.source, new Vector4(1, 1, 0, 0), draw.material, 1));
                }
                resources.cameraColor = output;
            }
        }
    }
}
