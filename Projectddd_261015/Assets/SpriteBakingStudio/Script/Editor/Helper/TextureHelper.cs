using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ABS
{
    public static class TextureHelper
    {
        // Destroys a temporary Texture2D produced during the bake/preview pipeline.
        // Safe to call on the result of TrimTexture/ScaleTexture(Point): skips the
        // shared builtin whiteTexture (returned as a fallback) and any texture that
        // is a saved asset, so it never frees something the caller does not own.
        public static void DestroyTempTexture(Texture2D texture)
        {
            if (texture == null || texture == Texture2D.whiteTexture || AssetDatabase.Contains(texture))
                return;

            if (Application.isPlaying)
                UnityEngine.Object.Destroy(texture);
            else
                UnityEngine.Object.DestroyImmediate(texture);
        }

        public static bool GetPixelBound(Texture2D tex, PixelVector pivot, PixelBound pixelBound)
        {
            return GetPixelBound(tex, pivot, pixelBound, new PixelBound());
        }

        public static bool GetPixelBound(ExtractedTexture extractedTexture, PixelVector pivot, PixelBound pixelBound)
        {
            return GetPixelBound(extractedTexture, pivot, pixelBound, new PixelBound());
        }

        public static bool GetPixelBound(Texture2D tex, PixelVector pivot, PixelBound pixelBound, PixelBound minPixelBound)
        {
            if (!GetValidPixelBound(tex, minPixelBound))
                return false;

            ApplyPivotToBound(minPixelBound, pivot, pixelBound);
            return true;
        }

        public static bool GetPixelBound(ExtractedTexture extractedTexture, PixelVector pivot, PixelBound pixelBound, PixelBound minPixelBound)
        {
            if (extractedTexture == null || !extractedTexture.hasValidPixels || extractedTexture.validBound == null)
                return false;

            minPixelBound.min.x = extractedTexture.validBound.minX;
            minPixelBound.min.y = extractedTexture.validBound.minY;
            minPixelBound.max.x = extractedTexture.validBound.maxX;
            minPixelBound.max.y = extractedTexture.validBound.maxY;

            ApplyPivotToBound(minPixelBound, pivot, pixelBound);
            return true;
        }

        private static void ApplyPivotToBound(PixelBound minPixelBound, PixelVector pivot, PixelBound pixelBound)
        {
            pixelBound.min.x = Mathf.Min(minPixelBound.min.x, pivot.x);
            pixelBound.min.y = Mathf.Min(minPixelBound.min.y, pivot.y);
            pixelBound.max.x = Mathf.Max(minPixelBound.max.x, pivot.x);
            pixelBound.max.y = Mathf.Max(minPixelBound.max.y, pivot.y);
        }

        public static bool GetValidPixelBound(Texture2D tex, PixelBound pixelBound)
        {
            int pixelCount = tex.width * tex.height;
            Color32[] colors;
            using (ExtractionProfiler.Measure(ExtractionProfileStep.PostprocessGetPixels32, pixelCount))
                colors = tex.GetPixels32();

            using (ExtractionProfiler.Measure(ExtractionProfileStep.GetValidPixelBound, pixelCount))
            {
                int minX = tex.width;
                int minY = tex.height;
                int maxX = -1;
                int maxY = -1;

                for (int y = 0; y < tex.height; ++y)
                {
                    int rowStart = y * tex.width;
                    for (int x = 0; x < tex.width; ++x)
                    {
                        if (colors[rowStart + x].a == 0)
                            continue;

                        if (x < minX)
                            minX = x;
                        if (y < minY)
                            minY = y;
                        if (x > maxX)
                            maxX = x;
                        if (y > maxY)
                            maxY = y;
                    }
                }

                if (maxX < 0)
                    return false;

                pixelBound.min.x = minX;
                pixelBound.min.y = minY;
                pixelBound.max.x = maxX;
                pixelBound.max.y = maxY;

                return true;
            }
        }

        public static void ExpandBound(PixelBound bound, PixelBound uniformBound)
        {
            uniformBound.min.x = Mathf.Min(uniformBound.min.x, bound.min.x);
            uniformBound.max.x = Mathf.Max(uniformBound.max.x, bound.max.x);
            uniformBound.min.y = Mathf.Min(uniformBound.min.y, bound.min.y);
            uniformBound.max.y = Mathf.Max(uniformBound.max.y, bound.max.y);
        }

        private static ComputeShader trimShader = null;
        private static ComputeShader TrimShader
        {
            get
            {
                if (trimShader == null)
                    trimShader = AssetHelper.FindAsset<ComputeShader>("Shader/Compute", "Trim");
                return trimShader;
            }
        }

        public static Texture2D TrimTexture(Texture2D tex, PixelBound bound, int margin, Color32 defaultColor, bool isNormalMap = false)
        {
            if (tex == null)
                return Texture2D.whiteTexture;

            PixelBound marginedBound = bound.CopyExtendedBy(margin);

            int marginedWidth = marginedBound.max.x - marginedBound.min.x + 1;
            int marginedHeight = marginedBound.max.y - marginedBound.min.y + 1;

            if (marginedWidth < 0 || marginedHeight < 0)
            {
                Debug.LogError("Minus margin is too much.");
                return Texture2D.whiteTexture;
            }

            Texture2D resultTexture = new Texture2D(marginedWidth, marginedHeight, TextureFormat.ARGB32, false);

            PixelBound minCopyBound = (margin < 0) ? marginedBound : bound.Copy();
            int minCopyWidth = minCopyBound.max.x - minCopyBound.min.x + 1;
            int minCopyHeight = minCopyBound.max.y - minCopyBound.min.y + 1;

            int srcFirstX = minCopyBound.min.x;
            int srcFirstY = minCopyBound.min.y;
            int destFirstX = (margin < 0) ? 0 : margin;
            int destFirstY = (margin < 0) ? 0 : margin;

            int pixelCount = tex.width * tex.height;
            Color32[] srcPixels;
            using (ExtractionProfiler.Measure(ExtractionProfileStep.PostprocessGetPixels32, pixelCount))
                srcPixels = tex.GetPixels32();

            Color32[] destPixels = Enumerable.Repeat(defaultColor, marginedWidth * marginedHeight).ToArray();

            long copyArea = (long)minCopyWidth * minCopyHeight;
            if (GpuPolicy.ShouldUseGpu(GpuOp.Trim, copyArea) &&
                SystemInfo.supportsComputeShaders && TrimShader != null)
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.TrimTextureGpu, minCopyWidth * minCopyHeight))
                {
                    int kernelIndex = TrimShader.FindKernel("TrimFunction");
                    int dispatchGroupX = Mathf.CeilToInt((float)(minCopyWidth * minCopyHeight) / EngineConstants.GPU_THREAD_GROUP_SIZE);

                    ComputeBuffer srcBuffer = null;
                    ComputeBuffer destBuffer = null;

                    try
                    {
                        srcBuffer = new ComputeBuffer(tex.width * tex.height, 4);
                        srcBuffer.SetData(srcPixels);
                        TrimShader.SetBuffer(kernelIndex, "srcBuffer", srcBuffer);

                        TrimShader.SetInt("srcFirstX", srcFirstX);
                        TrimShader.SetInt("srcFirstY", srcFirstY);
                        TrimShader.SetInt("srcWidth", tex.width);

                        TrimShader.SetInt("copyWidth", minCopyWidth);
                        TrimShader.SetInt("copyHeight", minCopyHeight);
                        TrimShader.SetInt("destFirstX", destFirstX);
                        TrimShader.SetInt("destFirstY", destFirstY);
                        TrimShader.SetInt("destWidth", marginedWidth);

                        destBuffer = new ComputeBuffer(marginedWidth * marginedHeight, 4);
                        destBuffer.SetData(destPixels);
                        TrimShader.SetBuffer(kernelIndex, "destBuffer", destBuffer);

                        TrimShader.Dispatch(kernelIndex, dispatchGroupX, 1, 1);
                        destBuffer.GetData(destPixels);
                    }
                    finally
                    {
                        if (srcBuffer != null)
                            srcBuffer.Release();
                        if (destBuffer != null)
                            destBuffer.Release();
                    }
                }
            }
            else
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.TrimTextureCpu, minCopyWidth * minCopyHeight))
                {
                    for (int i = 0; i < minCopyWidth * minCopyHeight; ++i)
                    {
                        int x = i % minCopyWidth;
                        int y = i / minCopyWidth;
                        int srcIndex = (srcFirstY + y) * tex.width + (srcFirstX + x);
                        int destIndex = (destFirstY + y) * marginedWidth + (destFirstX + x);
                        destPixels[destIndex] = srcPixels[srcIndex];
                    }
                }
            }

            using (ExtractionProfiler.Measure(ExtractionProfileStep.TextureApply, marginedWidth * marginedHeight))
            {
                resultTexture.SetPixels32(destPixels);
                resultTexture.Apply();
            }

            return resultTexture;
        }

        public static Texture2D ScaleTexture(Texture2D source, int destWidth, int destHeight)
        {
            Color[] pixels = Enumerable.Repeat(Color.clear, destWidth * destHeight).ToArray();
            float incX = 1.0f / (float)destWidth;
            float incY = 1.0f / (float)destHeight;
            for (int i = 0; i < pixels.Length; i++)
            {
                float u = incX * ((float)i % destWidth);
                float v = incY * ((float)Mathf.Floor(i / destWidth));
                pixels[i] = source.GetPixelBilinear(u, v);
            }

            Texture2D dest = new Texture2D(destWidth, destHeight, source.format, false);
            dest.SetPixels(pixels, 0);
            dest.Apply();

            return dest;
        }

        public static Texture2D ScaleTexturePoint(Texture2D source, int scale)
        {
            Debug.Assert(scale >= 1);

            int destWidth = Mathf.Max(1, Mathf.CeilToInt((float)source.width / scale));
            int destHeight = Mathf.Max(1, Mathf.CeilToInt((float)source.height / scale));

            Color32[] srcPixels = source.GetPixels32();
            Color32[] destPixels = new Color32[destWidth * destHeight];

            int halfScale = scale / 2;
            for (int y = 0; y < destHeight; ++y)
            {
                int srcY = Mathf.Min(y * scale + halfScale, source.height - 1);
                for (int x = 0; x < destWidth; ++x)
                {
                    int srcX = Mathf.Min(x * scale + halfScale, source.width - 1);
                    destPixels[y * destWidth + x] = srcPixels[srcY * source.width + srcX];
                }
            }

            Texture2D dest = new Texture2D(destWidth, destHeight, source.format, false);
            dest.SetPixels32(destPixels);
            dest.Apply();

            return dest;
        }

        public static string SaveTexture(string dirPath, string fileName, Texture2D tex)
        {
            string filePath;

            try
            {
                filePath = Path.Combine(dirPath, fileName + ".png");
                byte[] bytes = tex.EncodeToPNG();
                File.WriteAllBytes(filePath, bytes);
            }
            catch (Exception e)
            {
                throw e;
            }

            return filePath;
        }
    }

    public static class PackingSizeHelper
    {
        public static int GetClampedPackingSizeIndex(Studio studio, Texture2D[] textures)
        {
            if (studio == null)
                return 0;

            List<Vector2Int> textureSizes = new List<Vector2Int>();
            if (textures != null)
            {
                for (int i = 0; i < textures.Length; i++)
                {
                    Texture2D texture = textures[i];
                    if (texture != null)
                        textureSizes.Add(new Vector2Int(texture.width, texture.height));
                }
            }

            return GetClampedPackingSizeIndex(studio, textureSizes.ToArray());
        }

        public static int GetClampedPackingSizeIndex(Studio studio, Vector2Int[] textureSizes)
        {
            if (studio == null)
                return 0;
            if (textureSizes == null || textureSizes.Length == 0 || studio.packing.method != PackingMethod.Optimized)
                return ClampIndex(studio.packing.maxAtlasSizeIndex, studio.atlasSizes);

            int minIndex = GetOptimizedMinAtlasSizeIndex(studio.atlasSizes, textureSizes, studio.packing.padding);
            return ClampIndex(Mathf.Max(studio.packing.maxAtlasSizeIndex, minIndex), studio.atlasSizes);
        }

        public static bool ClampPackingSizeIndex(Studio studio, Vector2Int[] textureSizes)
        {
            if (studio == null || textureSizes == null || textureSizes.Length == 0)
                return false;
            if (studio.packing.method != PackingMethod.Optimized)
                return false;

            int oldIndex = studio.packing.maxAtlasSizeIndex;
            studio.packing.maxAtlasSizeIndex = GetClampedPackingSizeIndex(studio, textureSizes);
            return oldIndex != studio.packing.maxAtlasSizeIndex;
        }

        private static int GetOptimizedMinAtlasSizeIndex(string[] atlasSizes, Vector2Int[] textureSizes, int padding)
        {
            int[] sizes = ParseAtlasSizes(atlasSizes);
            if (sizes.Length == 0)
                return 0;

            List<Vector2Int> sortedTextureSizes = GetSortedTextureSizes(textureSizes);
            for (int i = 0; i < sizes.Length; i++)
            {
                if (CanPackWithShelf(sortedTextureSizes, sizes[i], padding))
                    return i;
            }

            return sizes.Length - 1;
        }

        private static List<Vector2Int> GetSortedTextureSizes(Vector2Int[] textureSizes)
        {
            List<Vector2Int> sortedTextureSizes = new List<Vector2Int>();
            for (int i = 0; i < textureSizes.Length; i++)
            {
                if (textureSizes[i].x > 0 && textureSizes[i].y > 0)
                    sortedTextureSizes.Add(textureSizes[i]);
            }

            sortedTextureSizes.Sort((a, b) =>
            {
                int heightCompare = b.y.CompareTo(a.y);
                return heightCompare != 0 ? heightCompare : b.x.CompareTo(a.x);
            });

            return sortedTextureSizes;
        }

        private static bool CanPackWithShelf(List<Vector2Int> sortedTextureSizes, int atlasLength, int padding)
        {
            int x = 0;
            int y = 0;
            int rowHeight = 0;

            foreach (Vector2Int textureSize in sortedTextureSizes)
            {
                if (textureSize.x > atlasLength || textureSize.y > atlasLength)
                    return false;

                if (x > 0 && x + textureSize.x > atlasLength)
                {
                    x = 0;
                    y += rowHeight + padding;
                    rowHeight = 0;
                }

                if (y + textureSize.y > atlasLength)
                    return false;

                x += textureSize.x + padding;
                rowHeight = Mathf.Max(rowHeight, textureSize.y);
            }

            return true;
        }

        private static int[] ParseAtlasSizes(string[] atlasSizes)
        {
            if (atlasSizes == null)
                return new int[0];

            List<int> sizes = new List<int>();
            for (int i = 0; i < atlasSizes.Length; i++)
            {
                int size;
                if (int.TryParse(atlasSizes[i], out size))
                    sizes.Add(size);
            }

            return sizes.ToArray();
        }

        private static int ClampIndex(int index, string[] atlasSizes)
        {
            if (atlasSizes == null || atlasSizes.Length == 0)
                return 0;

            return Mathf.Clamp(index, 0, atlasSizes.Length - 1);
        }
    }
}
