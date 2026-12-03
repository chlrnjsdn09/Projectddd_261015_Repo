using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace ZZZZ.Rendering
{
    // Only Level_01's game camera is affected; other maps and Scene view stay unchanged.
    public sealed class Level01Pixelation : ScriptableRendererFeature
    {
        [SerializeField] private Shader pixelationShader;
        [SerializeField, Min(32), Tooltip("Lower values produce larger pixels. Uses integer-sized square pixels.")]
        private int targetHeight = 270;

        private Material material;
        private PixelationPass pass;

        public override void Create()
        {
            CoreUtils.Destroy(material);
            material = pixelationShader != null ? CoreUtils.CreateEngineMaterial(pixelationShader) : null;
            pass = new PixelationPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (material == null || camera.cameraType != CameraType.Game ||
                !camera.CompareTag("MainCamera") ||
                camera.gameObject.scene.path != "Assets/IsometricCubeEnvironment/Demos/Level_01.unity")
                return;

            material.SetFloat("_TargetHeight", Mathf.Max(32, targetHeight));
            pass.Setup(material);
            renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(material);
            material = null;
        }

        private sealed class PixelationPass : ScriptableRenderPass
        {
            private Material blitMaterial;

            public void Setup(Material value)
            {
                blitMaterial = value;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer)
                    return;

                var source = resources.activeColorTexture;
                var descriptor = renderGraph.GetTextureDesc(source);
                descriptor.name = "Level 01 Pixelated Color";
                descriptor.clearBuffer = false;
                var destination = renderGraph.CreateTexture(descriptor);
                var parameters = new RenderGraphUtils.BlitMaterialParameters(source, destination, blitMaterial, 0);
                renderGraph.AddBlitPass(parameters, passName: "Level 01 Pixelation");
                resources.cameraColor = destination;
            }
        }
    }
}
