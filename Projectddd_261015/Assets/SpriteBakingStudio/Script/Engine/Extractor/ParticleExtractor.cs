using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    public class ParticleExtractor : Extractor
    {
        public enum ParticleExtractionMode
        {
            BackgroundReconstruction,
            PremultipliedAlpha,
            Additive
        }

        public enum BackgroundReconstructionMode
        {
            BlackAndWhite,
            SingleBackground
        }

        private enum CaptureMode
        {
            BlackAndWhite,
            SingleCapture
        }

        [SerializeField]
        private ParticleExtractionMode extractionMode = ParticleExtractionMode.BackgroundReconstruction;

        [SerializeField]
        private BackgroundReconstructionMode backgroundReconstructionMode = BackgroundReconstructionMode.BlackAndWhite;

        [SerializeField]
        private Color backgroundColor = Color.black;

        [SerializeField]
        private AlphaExtractionChannel alphaExtractionChannel = AlphaExtractionChannel.MinDiff;

        [SerializeField, Range(0, 1)]
        private float alphaThreshold = 0.0f;

        [SerializeField]
        private AnimationCurve alphaAddingCurve = AnimationCurve.Linear(0, 0, 0, 0);

        public ParticleExtractionMode ExtractionMode => extractionMode;

        private static ComputeShader particleExtractionShader;
        private static ComputeShader ParticleExtractionShader => 
            particleExtractionShader ??= AssetHelper.FindAsset<ComputeShader>("Shader/Compute", "ParticleExtract");

        #region Play Mode Baking
        private List<Color[]> capturedPixelsList;
        private List<Color[]> pixelsOnBlackList;
        private List<Color[]> pixelsOnWhiteList;

        public override void Setup(int numOfFrames)
        {
            switch (GetCaptureMode())
            {
                case CaptureMode.BlackAndWhite:
                    pixelsOnBlackList = new();
                    pixelsOnWhiteList = new();
                    capturedPixelsList = null;
                    break;

                default:
                    capturedPixelsList = new();
                    pixelsOnBlackList = null;
                    pixelsOnWhiteList = null;
                    break;
            }
        }

        public override void Clear()
        {
            capturedPixelsList = null;
            pixelsOnBlackList = null;
            pixelsOnWhiteList = null;
        }

        public override void ReadAndKeepRawPixels_AllFrames(Model model)
        {
            switch (GetCaptureMode())
            {
                case CaptureMode.BlackAndWhite:
                    ExtractionHelper.ReadCameraPixelsOnBlackAndWhite(out Color[] pixelsOnBlack, out Color[] pixelsOnWhite);
                    pixelsOnBlackList.Add(pixelsOnBlack);
                    pixelsOnWhiteList.Add(pixelsOnWhite);
                    break;

                default:
                    capturedPixelsList.Add(ReadCapturedPixels());
                    break;
            }
        }

        public override ExtractedTexture ExtractValidPixels_OneFrame(int frameIndex, Texture2D resultTexture)
        {
            return GetCaptureMode() switch
            {
                CaptureMode.BlackAndWhite => ExtractBlackAndWhiteReconstructionPixels(
                                        pixelsOnBlackList[frameIndex],
                                        pixelsOnWhiteList[frameIndex],
                                        resultTexture),
                _ => ExtractValidPixels(capturedPixelsList[frameIndex], resultTexture),
            };
        }
        #endregion

        public string GetCompatibilityIssue(Model model)
        {
            ParticleModel particleModel = Model.AsParticleModel(model);
            return particleModel?.GetUnsupportedExtractionModeReason(extractionMode);
        }

        #region Editor Mode Baking
        public override ExtractedTexture CapturePixels(Model model, Texture2D resultTexture)
        {
            return GetCaptureMode() switch
            {
                CaptureMode.BlackAndWhite => CaptureBlackAndWhiteReconstructionPixels(resultTexture),
                _ => ExtractValidPixels(ReadCapturedPixels(), resultTexture),
            };
        }

        private ExtractedTexture CaptureBlackAndWhiteReconstructionPixels(Texture2D resultTexture)
        {
            ExtractionHelper.ReadCameraPixelsOnBlackAndWhite(out Color[] pixelsOnBlack, out Color[] pixelsOnWhite);
            return ExtractBlackAndWhiteReconstructionPixels(pixelsOnBlack, pixelsOnWhite, resultTexture);
        }
        #endregion

        private Color[] ReadCapturedPixels() => extractionMode switch
        {
            ParticleExtractionMode.PremultipliedAlpha or ParticleExtractionMode.Additive => 
                ExtractionHelper.ReadCameraPixelsWithAlpha(Color.clear),
            _ => ExtractionHelper.ReadCameraPixels(backgroundColor),
        };

        private CaptureMode GetCaptureMode() =>
            (extractionMode == ParticleExtractionMode.BackgroundReconstruction &&
             backgroundReconstructionMode == BackgroundReconstructionMode.BlackAndWhite)
                ? CaptureMode.BlackAndWhite
                : CaptureMode.SingleCapture;

        private ExtractedTexture ExtractValidPixels(Color[] capturedPixels, Texture2D resultTexture)
        {
            int textureSize = resultTexture.width * resultTexture.height;
            Color[] resultPixels = new Color[textureSize];
            ExtractedPixelBound validBound = new();
            bool hasValidPixels = false;

            if (TryExtractValidPixelsWithGpu(capturedPixels, resultPixels, resultTexture.width, textureSize))
            {
                hasValidPixels = TrySetValidBound(resultPixels, resultTexture.width, validBound);
                using (ExtractionProfiler.Measure(ExtractionProfileStep.TextureApply, textureSize))
                {
                    resultTexture.SetPixels(resultPixels);
                    resultTexture.Apply();
                }
                return BuildExtractedTexture(resultTexture, validBound, hasValidPixels);
            }

            using (ExtractionProfiler.Measure(ExtractionProfileStep.ParticleExtractorCpu, textureSize))
            {
                int minX = resultTexture.width;
                int minY = resultTexture.height;
                int maxX = -1;
                int maxY = -1;

                switch (extractionMode)
                {
                    case ParticleExtractionMode.Additive:
                        ExtractAdditivePixels(capturedPixels, resultPixels, textureSize, ref minX, ref minY, ref maxX, ref maxY, resultTexture.width);
                        break;

                    case ParticleExtractionMode.PremultipliedAlpha:
                        ExtractPremultipliedAlphaPixels(capturedPixels, resultPixels, textureSize, ref minX, ref minY, ref maxX, ref maxY, resultTexture.width);
                        break;

                    case ParticleExtractionMode.BackgroundReconstruction:
                    default:
                        ExtractSingleBackgroundPixels(capturedPixels, resultPixels, textureSize, ref minX, ref minY, ref maxX, ref maxY, resultTexture.width);
                        break;
                }

                hasValidPixels = TrySetValidBound(validBound, minX, minY, maxX, maxY);
            }

            using (ExtractionProfiler.Measure(ExtractionProfileStep.TextureApply, textureSize))
            {
                resultTexture.SetPixels(resultPixels);
                resultTexture.Apply();
            }

            return BuildExtractedTexture(resultTexture, validBound, hasValidPixels);
        }

        private bool TryExtractValidPixelsWithGpu(Color[] capturedPixels, Color[] resultPixels, int width, int textureSize)
        {
            ComputeShader computeShader = ParticleExtractionShader;

            // Map the extraction mode to a GpuOp; a null map (e.g. background
            // reconstruction) means there is no GPU kernel, so keep it out of the
            // GPU path — this preserves the former kernelName != null gate.
            GpuOp? gpuOp = extractionMode switch
            {
                ParticleExtractionMode.PremultipliedAlpha => GpuOp.ParticlePremultiplied,
                ParticleExtractionMode.Additive => GpuOp.ParticleAdditive,
                _ => (GpuOp?)null
            };

            if (gpuOp == null || !GpuPolicy.ShouldUseGpu(gpuOp.Value, (long)textureSize) ||
                !SystemInfo.supportsComputeShaders || computeShader == null)
                return false;

            string kernelName = gpuOp.Value == GpuOp.ParticlePremultiplied
                ? "PremultipliedAlphaExtractFunction"
                : "AdditiveExtractFunction";

            int kernelIndex = computeShader.FindKernel(kernelName);
            int dispatchGroupX = (int)(((long)textureSize + EngineConstants.GPU_THREAD_GROUP_SIZE - 1) / EngineConstants.GPU_THREAD_GROUP_SIZE);

            using (ExtractionProfiler.Measure(ExtractionProfileStep.ParticleExtractorGpu, textureSize))
            {
                using var capturedBuffer = new ComputeBuffer(textureSize, 16);
                using var resultBuffer = new ComputeBuffer(textureSize, 16);

                capturedBuffer.SetData(capturedPixels);
                computeShader.SetBuffer(kernelIndex, "capturedBuffer", capturedBuffer);

                computeShader.SetInt("width", width);
                computeShader.SetInt("textureSize", textureSize);
                computeShader.SetFloat("alphaThreshold", alphaThreshold);

                computeShader.SetBuffer(kernelIndex, "resultBuffer", resultBuffer);

                computeShader.Dispatch(kernelIndex, dispatchGroupX, 1, 1);
                resultBuffer.GetData(resultPixels);
                return true;
            }
        }

        private void ExtractSingleBackgroundPixels(Color[] pixelsOnBackground, Color[] resultPixels, int textureSize,
            ref int minX, ref int minY, ref int maxX, ref int maxY, int width)
        {
            for (int i = 0; i < textureSize; ++i)
            {
                Color pixelOnBackground = pixelsOnBackground[i];

                float alpha = ExtractSingleBackgroundAlpha(pixelOnBackground);
                if (alpha <= alphaThreshold)
                    continue;

                Color pixel = pixelOnBackground / Mathf.Max(alpha, 0.0001f);
                alpha += alphaAddingCurve.Evaluate(alpha);

                pixel.a = Mathf.Clamp01(alpha);
                resultPixels[i] = pixel;
                UpdateBound(i, width, ref minX, ref minY, ref maxX, ref maxY);
            }
        }

        private float ExtractSingleBackgroundAlpha(Color pixelOnBackground) => alphaExtractionChannel switch
        {
            AlphaExtractionChannel.Red => Mathf.Clamp01(pixelOnBackground.r),
            AlphaExtractionChannel.Green => Mathf.Clamp01(pixelOnBackground.g),
            AlphaExtractionChannel.Blue => Mathf.Clamp01(pixelOnBackground.b),
            _ => Mathf.Clamp01(Mathf.Max(pixelOnBackground.r, Mathf.Max(pixelOnBackground.g, pixelOnBackground.b))),
        };

        private ExtractedTexture ExtractBlackAndWhiteReconstructionPixels(
            Color[] pixelsOnBlack,
            Color[] pixelsOnWhite,
            Texture2D resultTexture)
        {
            int textureSize = resultTexture.width * resultTexture.height;
            Color[] resultPixels = new Color[textureSize];
            ExtractedPixelBound validBound = new();
            bool hasValidPixels = false;

            using (ExtractionProfiler.Measure(ExtractionProfileStep.ParticleExtractorCpu, textureSize))
            {
                int minX = resultTexture.width;
                int minY = resultTexture.height;
                int maxX = -1;
                int maxY = -1;

                for (int i = 0; i < textureSize; ++i)
                {
                    Color pixelOnBlack = pixelsOnBlack[i];
                    Color pixelOnWhite = pixelsOnWhite[i];

                    float alpha = ExtractBlackAndWhiteReconstructionAlpha(pixelOnBlack, pixelOnWhite);

                    if (alpha <= alphaThreshold)
                        continue;

                    float safeAlpha = Mathf.Max(alpha, 0.0001f);
                    Color pixel = ReconstructBlackAndWhiteParticleColor(pixelOnBlack, pixelOnWhite, alpha, safeAlpha);
                    alpha += alphaAddingCurve.Evaluate(alpha);

                    pixel.r = Mathf.Clamp01(pixel.r);
                    pixel.g = Mathf.Clamp01(pixel.g);
                    pixel.b = Mathf.Clamp01(pixel.b);
                    pixel.a = Mathf.Clamp01(alpha);

                    resultPixels[i] = pixel;
                    UpdateBound(i, resultTexture.width, ref minX, ref minY, ref maxX, ref maxY);
                }

                hasValidPixels = TrySetValidBound(validBound, minX, minY, maxX, maxY);
            }

            using (ExtractionProfiler.Measure(ExtractionProfileStep.TextureApply, textureSize))
            {
                resultTexture.SetPixels(resultPixels);
                resultTexture.Apply();
            }

            return BuildExtractedTexture(resultTexture, validBound, hasValidPixels);
        }

        private float ExtractBlackAndWhiteReconstructionAlpha(Color pixelOnBlack, Color pixelOnWhite)
        {
            float redAlpha = 1f - (pixelOnWhite.r - pixelOnBlack.r);
            float greenAlpha = 1f - (pixelOnWhite.g - pixelOnBlack.g);
            float blueAlpha = 1f - (pixelOnWhite.b - pixelOnBlack.b);

            return alphaExtractionChannel switch
            {
                AlphaExtractionChannel.Red => Mathf.Clamp01(redAlpha),
                AlphaExtractionChannel.Green => Mathf.Clamp01(greenAlpha),
                AlphaExtractionChannel.Blue => Mathf.Clamp01(blueAlpha),
                _ => Mathf.Clamp01(Mathf.Max(redAlpha, Mathf.Max(greenAlpha, blueAlpha))),
            };
        }

        private Color ReconstructBlackAndWhiteParticleColor(Color pixelOnBlack, Color pixelOnWhite, float alpha, float safeAlpha)
        {
            Color colorFromBlack = pixelOnBlack / safeAlpha;
            float inverseAlpha = 1f - alpha;
            Color colorFromWhite = new Color(
                (pixelOnWhite.r - inverseAlpha) / safeAlpha,
                (pixelOnWhite.g - inverseAlpha) / safeAlpha,
                (pixelOnWhite.b - inverseAlpha) / safeAlpha,
                0f);

            return new Color(
                (colorFromBlack.r + colorFromWhite.r) * 0.5f,
                (colorFromBlack.g + colorFromWhite.g) * 0.5f,
                (colorFromBlack.b + colorFromWhite.b) * 0.5f,
                0f);
        }

        private void ExtractPremultipliedAlphaPixels(Color[] capturedPixels, Color[] resultPixels, int textureSize,
            ref int minX, ref int minY, ref int maxX, ref int maxY, int width)
        {
            for (int i = 0; i < textureSize; ++i)
            {
                Color pixel = capturedPixels[i];
                if (pixel.a <= alphaThreshold)
                    continue;

                resultPixels[i] = pixel;
                UpdateBound(i, width, ref minX, ref minY, ref maxX, ref maxY);
            }
        }

        private void ExtractAdditivePixels(Color[] capturedPixels, Color[] resultPixels, int textureSize,
            ref int minX, ref int minY, ref int maxX, ref int maxY, int width)
        {
            for (int i = 0; i < textureSize; ++i)
            {
                Color pixel = capturedPixels[i];
                float intensity = Mathf.Max(pixel.r, Mathf.Max(pixel.g, pixel.b));
                float visibility = Mathf.Max(pixel.a, intensity);
                if (visibility <= alphaThreshold)
                    continue;

                pixel.a = Mathf.Clamp01(visibility);
                resultPixels[i] = pixel;
                UpdateBound(i, width, ref minX, ref minY, ref maxX, ref maxY);
            }
        }

    }
}
