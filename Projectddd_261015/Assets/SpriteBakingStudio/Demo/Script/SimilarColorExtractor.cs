using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace ABS.Demo
{
    public class SimilarColorExtractor : Extractor
    {
        [SerializeField]
        private Color backgroundColor = Color.black;

        [SerializeField, Range(0, 1)]
        private float colorThreshold = 0;

        #region Play Mode Baking
        private List<Color[]> pixelsOnBgList;

        public override void Setup(int numOfFrames)
        {
            pixelsOnBgList = new List<Color[]>();
        }

        public override void Clear()
        {
            pixelsOnBgList = null;
        }

        public override void ReadAndKeepRawPixels_AllFrames(Model model)
        {
            Color[] pixelsOnBg = ExtractionHelper.ReadCameraPixels(backgroundColor);
            pixelsOnBgList.Add(pixelsOnBg);
        }

        public override ExtractedTexture ExtractValidPixels_OneFrame(int frameIndex, Texture2D resultTexture)
        {
            Color[] pixelsOnBg = pixelsOnBgList[frameIndex];
            return ExtractValidPixels(pixelsOnBg, resultTexture);
        }
        #endregion

        #region Editor Mode Baking
        public override ExtractedTexture CapturePixels(Model model, Texture2D resultTexture)
        {
            Color[] pixelsOnBg = ExtractionHelper.ReadCameraPixels(backgroundColor);
            return ExtractValidPixels(pixelsOnBg, resultTexture);
        }
        #endregion

        private ExtractedTexture ExtractValidPixels(Color[] pixelsOnBg, Texture2D resultTexture)
        {
            Color[] resultPixels = Enumerable.Repeat(Color.clear, pixelsOnBg.Length).ToArray();
            ExtractedPixelBound validBound = new ExtractedPixelBound();
            bool hasValidPixels = false;
            int minX = resultTexture.width;
            int minY = resultTexture.height;
            int maxX = -1;
            int maxY = -1;

            for (int i = 0; i < resultTexture.width * resultTexture.height; i++)
            {
                Color pixel = pixelsOnBg[i];

                if (colorThreshold == 0)
                {
                    if (pixel == backgroundColor)
                        continue;
                }
                else
                {
                    Vector3 colorVector1 = new Vector3(pixel.r, pixel.g, pixel.b);
                    Vector3 colorVector2 = new Vector3(backgroundColor.r, backgroundColor.g, backgroundColor.b);
                    if ((colorVector1 - colorVector2).magnitude < colorThreshold)
                        continue;
                }

                resultPixels[i] = pixel;

                UpdateBound(i, resultTexture.width, ref minX, ref minY, ref maxX, ref maxY);
            }

            hasValidPixels = TrySetValidBound(validBound, minX, minY, maxX, maxY);

            resultTexture.SetPixels(resultPixels);
            resultTexture.Apply();
            return BuildExtractedTexture(resultTexture, validBound, hasValidPixels);
        }
    }
}
