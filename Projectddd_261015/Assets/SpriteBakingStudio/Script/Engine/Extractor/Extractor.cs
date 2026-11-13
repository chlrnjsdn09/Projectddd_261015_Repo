using UnityEngine;

namespace ABS
{
    public sealed class ExtractedPixelBound
    {
        public int minX;
        public int minY;
        public int maxX;
        public int maxY;

        public ExtractedPixelBound()
        {
            minX = int.MaxValue;
            minY = int.MaxValue;
            maxX = int.MinValue;
            maxY = int.MinValue;
        }

        public ExtractedPixelBound Copy()
        {
            return new ExtractedPixelBound
            {
                minX = this.minX,
                minY = this.minY,
                maxX = this.maxX,
                maxY = this.maxY
            };
        }
    }

    public sealed class ExtractedTexture
    {
        public Texture2D texture;
        public ExtractedPixelBound validBound;
        public bool hasValidPixels;

        public ExtractedTexture(Texture2D texture, ExtractedPixelBound validBound, bool hasValidPixels)
        {
            this.texture = texture;
            this.validBound = validBound != null ? validBound.Copy() : new ExtractedPixelBound();
            this.hasValidPixels = hasValidPixels;
        }
    }

    public abstract class Extractor : MonoBehaviour
    {
        public enum AlphaExtractionChannel
        {
            Red,
            Green,
            Blue,
            MinDiff
        }

        #region Play Mode Baking
        public abstract void Setup(int numOfFrames);
        public abstract void Clear();

        public abstract void ReadAndKeepRawPixels_AllFrames(Model model);

        public abstract ExtractedTexture ExtractValidPixels_OneFrame(int frameIndex, Texture2D resultTexture);
        #endregion

        #region Editor Mode Baking
        public abstract ExtractedTexture CapturePixels(Model model, Texture2D resultTexture);
        #endregion

        protected static ExtractedTexture BuildExtractedTexture(Texture2D texture, ExtractedPixelBound validBound, bool hasValidPixels)
        {
            return new ExtractedTexture(texture, validBound, hasValidPixels);
        }

        public static void UpdateBound(int pixelIndex, int width, ref int minX, ref int minY, ref int maxX, ref int maxY)
        {
            int x = pixelIndex % width;
            int y = pixelIndex / width;

            if (x < minX)
                minX = x;
            if (y < minY)
                minY = y;
            if (x > maxX)
                maxX = x;
            if (y > maxY)
                maxY = y;
        }

        public static bool TrySetValidBound(ExtractedPixelBound validBound, int minX, int minY, int maxX, int maxY)
        {
            if (validBound == null || maxX < 0)
                return false;

            validBound.minX = minX;
            validBound.minY = minY;
            validBound.maxX = maxX;
            validBound.maxY = maxY;
            return true;
        }

        public static bool TrySetValidBound(Color[] pixels, int width, ExtractedPixelBound validBound)
        {
            if (pixels == null || validBound == null || width <= 0)
                return false;

            int minX = width;
            int minY = pixels.Length / width;
            int maxX = -1;
            int maxY = -1;

            for (int i = 0; i < pixels.Length; ++i)
            {
                if (pixels[i].a <= 0.0f)
                    continue;

                UpdateBound(i, width, ref minX, ref minY, ref maxX, ref maxY);
            }

            return TrySetValidBound(validBound, minX, minY, maxX, maxY);
        }

        public static bool TrySetValidBound(Color32[] pixels, int width, ExtractedPixelBound validBound)
        {
            if (pixels == null || validBound == null || width <= 0)
                return false;

            int minX = width;
            int minY = pixels.Length / width;
            int maxX = -1;
            int maxY = -1;

            for (int i = 0; i < pixels.Length; ++i)
            {
                if (pixels[i].a == 0)
                    continue;

                UpdateBound(i, width, ref minX, ref minY, ref maxX, ref maxY);
            }

            return TrySetValidBound(validBound, minX, minY, maxX, maxY);
        }
    }
}
