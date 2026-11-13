using System;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    public class Sampling
    {
        [NonSerialized]
        public readonly Texture2D[] rawMainTextures = null;
        [NonSerialized]
        public readonly Texture2D[] trimMainTextures = null;
        [NonSerialized]
        public readonly ExtractedPixelBound[] rawMainBounds = null;
        [NonSerialized]
        public readonly bool[] rawMainHasValidPixels = null;
        [NonSerialized]
        public readonly ScreenPixelPoint[] rawMainPivots = null;
        [NonSerialized]
        public Texture2D[] rawNormalTextures = null;
        [NonSerialized]
        public readonly float[] frameTimes = null;
        [NonSerialized]
        public readonly List<Frame> selectedFrames = null;

        public Sampling(int numOfFrames)
        {
            rawMainTextures = new Texture2D[numOfFrames];
            trimMainTextures = new Texture2D[numOfFrames];
            rawMainBounds = new ExtractedPixelBound[numOfFrames];
            rawMainHasValidPixels = new bool[numOfFrames];
            rawMainPivots = new ScreenPixelPoint[numOfFrames];
            rawNormalTextures = null;
            frameTimes = new float[numOfFrames];
            selectedFrames = new List<Frame>();
        }

        // Frees the captured/trimmed textures this sampling owns. Call before a
        // Sampling is replaced or discarded; the Texture2D arrays hold native
        // memory that C# GC does not reclaim on its own.
        public void Destroy()
        {
            DestroyTextures(rawMainTextures);
            DestroyTextures(trimMainTextures);
            DestroyTextures(rawNormalTextures);
        }

        private static void DestroyTextures(Texture2D[] textures)
        {
            if (textures == null)
                return;

            for (int i = 0; i < textures.Length; ++i)
            {
                Texture2D tex = textures[i];
                if (tex == null || tex == Texture2D.whiteTexture)
                    continue;

                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(tex);
                else
                    UnityEngine.Object.DestroyImmediate(tex);

                textures[i] = null;
            }
        }
    }
}
