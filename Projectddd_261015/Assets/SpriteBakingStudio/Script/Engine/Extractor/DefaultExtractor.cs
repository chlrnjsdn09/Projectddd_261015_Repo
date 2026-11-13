using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    public class DefaultExtractor : Extractor
    {
        [SerializeField]
        private ComputeShader computeShader;

        [SerializeField, Range(0, 1)]
        private float alphaThreshold = 0.0f;

        #region Play Mode Baking
        private List<Color[]> pixelsOnBlackList;
        private List<Color[]> pixelsOnWhiteList;

        public override void Setup(int numOfFrames)
        {
            pixelsOnBlackList = new();
            pixelsOnWhiteList = new();
        }

        public override void Clear()
        {
            pixelsOnBlackList = null;
            pixelsOnWhiteList = null;
        }

        public override void ReadAndKeepRawPixels_AllFrames(Model model)
        {
            pixelsOnBlackList.Add(ExtractionHelper.ReadCameraPixels(Color.black));
            pixelsOnWhiteList.Add(ExtractionHelper.ReadCameraPixels(Color.white));
        }

        public override ExtractedTexture ExtractValidPixels_OneFrame(int frameIndex, Texture2D resultTexture)
        {
            return ExtractValidPixels(pixelsOnBlackList[frameIndex], pixelsOnWhiteList[frameIndex], resultTexture);
        }
        #endregion

        #region Editor Mode Baking
        public override ExtractedTexture CapturePixels(Model model, Texture2D resultTexture)
        {
            return ExtractValidPixels(ExtractionHelper.ReadCameraPixels(Color.black), ExtractionHelper.ReadCameraPixels(Color.white), resultTexture);
        }
        #endregion

        private ExtractedTexture ExtractValidPixels(Color[] pixelsOnBlack, Color[] pixelsOnWhite, Texture2D resultTexture)
        {
            int textureSize = resultTexture.width * resultTexture.height;
            Color[] resultPixels = Enumerable.Repeat(Color.clear, textureSize).ToArray();
            ExtractedPixelBound validBound = new();
            bool hasValidPixels = false;

            if (GpuPolicy.ShouldUseGpu(GpuOp.Default, (long)resultTexture.width * resultTexture.height) &&
                SystemInfo.supportsComputeShaders && computeShader != null && alphaThreshold == 0)
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.DefaultExtractorGpu, textureSize))
                {
                    int kernelIndex = computeShader.FindKernel("DefaultExtractFunction");
                    int dispatchGroupX = (int)(((long)textureSize + EngineConstants.GPU_THREAD_GROUP_SIZE - 1) / EngineConstants.GPU_THREAD_GROUP_SIZE);

                    using var blackBuffer = new ComputeBuffer(textureSize, 16);
                    blackBuffer.SetData(pixelsOnBlack);
                    computeShader.SetBuffer(kernelIndex, "blackBuffer", blackBuffer);

                    using var whiteBuffer = new ComputeBuffer(textureSize, 16);
                    whiteBuffer.SetData(pixelsOnWhite);
                    computeShader.SetBuffer(kernelIndex, "whiteBuffer", whiteBuffer);

                    computeShader.SetInt("width", resultTexture.width);
                    computeShader.SetInt("textureSize", textureSize);

                    using var resultBuffer = new ComputeBuffer(textureSize, 16);
                    computeShader.SetBuffer(kernelIndex, "resultBuffer", resultBuffer);

                    computeShader.Dispatch(kernelIndex, dispatchGroupX, 1, 1);
                    resultBuffer.GetData(resultPixels);
                    hasValidPixels = TrySetValidBound(resultPixels, resultTexture.width, validBound);
                }
            }
            else
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.DefaultExtractorCpu, textureSize))
                {
                    int minX = resultTexture.width;
                    int minY = resultTexture.height;
                    int maxX = -1;
                    int maxY = -1;

                    for (int i = 0; i < textureSize; ++i)
                    {
                        Color pixelOnBlack = pixelsOnBlack[i];
                        Color pixelOnWhite = pixelsOnWhite[i];

                        float redDiff = pixelOnWhite.r - pixelOnBlack.r;
                        float greenDiff = pixelOnWhite.g - pixelOnBlack.g;
                        float blueDiff = pixelOnWhite.b - pixelOnBlack.b;

                        float alpha = 1f - Mathf.Min(Mathf.Min(redDiff, greenDiff), blueDiff);
                        if (alpha <= alphaThreshold)
                            continue;

                        Color pixel = pixelOnBlack / alpha;
                        pixel.a = alpha;

                        resultPixels[i] = pixel;

                        UpdateBound(i, resultTexture.width, ref minX, ref minY, ref maxX, ref maxY);
                    }

                    hasValidPixels = TrySetValidBound(validBound, minX, minY, maxX, maxY);
                }
            }

            using (ExtractionProfiler.Measure(ExtractionProfileStep.TextureApply, textureSize))
            {
                resultTexture.SetPixels(resultPixels);
                resultTexture.Apply();
            }

            return BuildExtractedTexture(resultTexture, validBound, hasValidPixels);
        }
    }
}
