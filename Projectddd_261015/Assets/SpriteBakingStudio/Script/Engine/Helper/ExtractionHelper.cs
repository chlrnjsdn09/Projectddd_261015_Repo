using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    public static class ExtractionHelper
    {
        #region Opaque

        private static ComputeShader opaqueExtractionShader = null;
        private static ComputeShader OpaqueExtractionShader
        {
            get
            {
                if (opaqueExtractionShader == null)
                    opaqueExtractionShader = AssetHelper.FindAsset<ComputeShader>("Shader/Compute", "OpaqueExtract");
                return opaqueExtractionShader;
            }
        }

        public static void ReadAndKeepRawOpaquePixels(List<Color32[]> pixelsOnBlackList, List<Color32[]> pixelsOnWhiteList)
        {
            Color32[] pixelsOnBlack = ReadCameraPixels32(Color.black);
            pixelsOnBlackList.Add(pixelsOnBlack);

            Color32[] pixelsOnWhite = ReadCameraPixels32(Color.white);
            pixelsOnWhiteList.Add(pixelsOnWhite);
        }

        // Opacity contract, shared by both paths below and by OpaqueExtract.compute:
        // a pixel counts as opaque only when the black- and white-background renders
        // agree on every channel. Agreement means the background never bled in, so
        // pixelsOnBlack[i] and pixelsOnWhite[i] are identical there and it does not
        // matter which one is written. Comparing a single channel would admit pixels
        // that provably did take background, and any value written for those is
        // already contaminated. Alpha never actually differs (ReadCameraPixels32 reads
        // RGB24, so both arrays come back with a = 255); it is compared anyway to keep
        // the CPU result bit-identical to the compute shader's packed-uint compare for
        // arbitrary inputs.
        public static ExtractedTexture ExtractOpaqueValidPixels(Color32[] pixelsOnBlack, Color32[] pixelsOnWhite, Texture2D resultTexture, Color32 defaultColor)
        {
            int textureSize = resultTexture.width * resultTexture.height;
            Color32[] resultPixels = Enumerable.Repeat(defaultColor, textureSize).ToArray();
            ExtractedPixelBound validBound = new ExtractedPixelBound();
            bool hasValidPixels = false;

            ComputeShader computeShader = OpaqueExtractionShader;
            if (GpuPolicy.ShouldUseGpu(GpuOp.Opaque, (long)resultTexture.width * resultTexture.height) &&
                SystemInfo.supportsComputeShaders && computeShader != null)
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.OpaqueExtractorGpu, textureSize))
                {
                    int kernelIndex = computeShader.FindKernel("OpaqueExtractFunction");
                    int dispatchGroupX =
                        (int)(((long)textureSize + EngineConstants.GPU_THREAD_GROUP_SIZE - 1) / EngineConstants.GPU_THREAD_GROUP_SIZE);

                    ComputeBuffer blackBuffer = new ComputeBuffer(textureSize, 4);
                    blackBuffer.SetData(pixelsOnBlack);
                    computeShader.SetBuffer(kernelIndex, "blackBuffer", blackBuffer);

                    ComputeBuffer whiteBuffer = new ComputeBuffer(textureSize, 4);
                    whiteBuffer.SetData(pixelsOnWhite);
                    computeShader.SetBuffer(kernelIndex, "whiteBuffer", whiteBuffer);

                    computeShader.SetInt("width", resultTexture.width);
                    computeShader.SetInt("textureSize", textureSize);

                    ComputeBuffer resultBuffer = new ComputeBuffer(textureSize, 4);
                    resultBuffer.SetData(resultPixels);
                    computeShader.SetBuffer(kernelIndex, "resultBuffer", resultBuffer);

                    // The bound is reduced on the GPU from the same contract the CPU
                    // path applies. Deriving it from the result pixels instead would
                    // couple it to defaultColor's alpha: NORMALMAP_COLOR32 is opaque,
                    // so an alpha scan would report every background pixel as valid
                    // and hand back a bound covering the whole texture.
                    uint[] boundData = { uint.MaxValue, uint.MaxValue, 0u, 0u, 0u };
                    ComputeBuffer boundBuffer = new ComputeBuffer(boundData.Length, 4);
                    boundBuffer.SetData(boundData);
                    computeShader.SetBuffer(kernelIndex, "boundBuffer", boundBuffer);

                    computeShader.Dispatch(kernelIndex, dispatchGroupX, 1, 1);
                    resultBuffer.GetData(resultPixels);
                    boundBuffer.GetData(boundData);

                    // Only boundData[4] distinguishes "no valid pixel" from a real
                    // bound; the min/max slots still hold their seeds in that case.
                    if (boundData[4] != 0u)
                    {
                        hasValidPixels = Extractor.TrySetValidBound(validBound,
                            (int)boundData[0], (int)boundData[1], (int)boundData[2], (int)boundData[3]);
                    }

                    blackBuffer.Release();
                    whiteBuffer.Release();
                    resultBuffer.Release();
                    boundBuffer.Release();
                }
            }
            else
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.OpaqueExtractorCpu, textureSize))
                {
                    int minX = resultTexture.width;
                    int minY = resultTexture.height;
                    int maxX = -1;
                    int maxY = -1;

                    for (int i = 0; i < textureSize; ++i)
                    {
                        Color32 pixelOnBlack = pixelsOnBlack[i];
                        Color32 pixelOnWhite = pixelsOnWhite[i];

                        if (pixelOnBlack.r == pixelOnWhite.r && pixelOnBlack.g == pixelOnWhite.g &&
                            pixelOnBlack.b == pixelOnWhite.b && pixelOnBlack.a == pixelOnWhite.a)
                        {
                            resultPixels[i] = pixelOnBlack;
                            Extractor.UpdateBound(i, resultTexture.width, ref minX, ref minY, ref maxX, ref maxY);
                        }
                    }

                    hasValidPixels = Extractor.TrySetValidBound(validBound, minX, minY, maxX, maxY);
                }
            }

            resultTexture.SetPixels32(resultPixels);
            resultTexture.Apply();
            return new ExtractedTexture(resultTexture, validBound, hasValidPixels);
        }
        #endregion

        public static Color[] ReadCameraPixels(Color color)
        {
            return ReadCameraPixelsInternal(color, TextureFormat.RGB24);
        }

        public static Color[] ReadCameraPixelsWithAlpha(Color color)
        {
            return ReadCameraPixelsInternal(color, TextureFormat.RGBA32);
        }

        public static void ReadCameraPixelsOnBlackAndWhite(out Color[] pixelsOnBlack, out Color[] pixelsOnWhite)
        {
            pixelsOnBlack = ReadCameraPixels(Color.black);
            pixelsOnWhite = ReadCameraPixels(Color.white);
        }

        private static Color[] ReadCameraPixelsInternal(Color color, TextureFormat format)
        {
            Camera camera = Camera.main;
            camera.backgroundColor = color;
            SetHdrpCameraBackgroundColor(color);

            using (ExtractionProfiler.Measure(ExtractionProfileStep.CameraRender))
                camera.Render();

            int pixelCount = camera.targetTexture.width * camera.targetTexture.height;
            Texture2D tex;
            using (ExtractionProfiler.Measure(ExtractionProfileStep.ReadbackTextureCreate, pixelCount))
                tex = new Texture2D(camera.targetTexture.width, camera.targetTexture.height, format, false);

            using (ExtractionProfiler.Measure(ExtractionProfileStep.ReadPixels, pixelCount))
                tex.ReadPixels(new Rect(0, 0, camera.targetTexture.width, camera.targetTexture.height), 0, 0);

            Color[] pixels;
            using (ExtractionProfiler.Measure(ExtractionProfileStep.ReadbackGetPixels, pixelCount))
                pixels = tex.GetPixels();

            DestroyReadbackTexture(tex);
            return pixels;
        }

        public static Color32[] ReadCameraPixels32(Color color)
        {
            Camera camera = Camera.main;
            camera.backgroundColor = color;
            SetHdrpCameraBackgroundColor(color);

            using (ExtractionProfiler.Measure(ExtractionProfileStep.CameraRender))
                camera.Render();

            int pixelCount = camera.targetTexture.width * camera.targetTexture.height;
            Texture2D tex;
            using (ExtractionProfiler.Measure(ExtractionProfileStep.ReadbackTextureCreate, pixelCount))
                tex = new Texture2D(camera.targetTexture.width, camera.targetTexture.height, TextureFormat.RGB24, false);

            using (ExtractionProfiler.Measure(ExtractionProfileStep.ReadPixels, pixelCount))
                tex.ReadPixels(new Rect(0, 0, camera.targetTexture.width, camera.targetTexture.height), 0, 0);

            Color32[] pixels;
            using (ExtractionProfiler.Measure(ExtractionProfileStep.ReadbackGetPixels32, pixelCount))
                pixels = tex.GetPixels32();

            DestroyReadbackTexture(tex);
            return pixels;
        }

        private static void DestroyReadbackTexture(Texture2D texture)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(texture);
            else
                UnityEngine.Object.DestroyImmediate(texture);
        }

        public static void SetHdrpCameraBackgroundColor(Color color)
        {
            Type hdrpCameraType = GetHdrpCameraType();
            if (hdrpCameraType == null)
                return;

            Component hdrpCameraComponent = Camera.main.GetComponent(hdrpCameraType);
            if (hdrpCameraComponent != null)
            {
                FieldInfo hdrpCameraBackgroundColorHdrField = hdrpCameraType.GetField("backgroundColorHDR");
                hdrpCameraBackgroundColorHdrField?.SetValue(hdrpCameraComponent, color);
            }
        }

        public static Type GetHdrpCameraType()
        {
            if (Camera.main == null)
                return null;

            Type hdrpCameraTypeA = Type.GetType(
                "UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData, " +
                "Unity.RenderPipelines.HighDefinition.Runtime",
                false, true
            );
            Type hdrpCameraTypeB = Type.GetType(
                "UnityEngine.Experimental.Rendering.HDPipeline.HDAdditionalCameraData, " +
                "Unity.RenderPipelines.HighDefinition.Runtime",
                false, true
            );

            return hdrpCameraTypeA ?? hdrpCameraTypeB;
        }
    }
}
