using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    // Maps each visible pixel's RGB to the nearest color in a fixed palette, with
    // an optional ordered (Bayer) dither. Same-dimension pass (the PostProcessor
    // contract): it rewrites colors in place and never changes width/height, and it
    // touches the color (main) texture only.
    //
    // Alpha is preserved: fully transparent pixels (a == 0) are left untouched, and
    // partially transparent (anti-aliased) edge pixels keep their original alpha
    // while only their RGB is quantized. Runs after the outline pass, so a fixed
    // outline color is itself quantized when it is not part of the palette (#334).
    //
    // Color distance is plain squared Euclidean over sRGB bytes -- cheap and good
    // enough for v1's small fixed palettes. The palette is resolved (from a color
    // list or a texture's distinct pixels) on the editor side and handed in here as
    // an already-opaque Color32[].
    public class PalettePostProcessor : PostProcessor
    {
        // Bayer 4x4 ordered-dither threshold matrix (values 0..15).
        private static readonly int[,] BAYER4 =
        {
            {  0,  8,  2, 10 },
            { 12,  4, 14,  6 },
            {  3, 11,  1,  9 },
            { 15,  7, 13,  5 },
        };

        private readonly Color32[] palette;
        private readonly bool dither;
        private readonly float ditherStrength;
        private readonly float ditherAmplitude;

        // Nearest-palette lookups cached by packed RGB. Only valid when not
        // dithering (dither perturbs the lookup per pixel position).
        private readonly Dictionary<int, Color32> cache = new();

        public PalettePostProcessor(Color32[] palette, bool dither, float ditherStrength)
        {
            this.palette = palette;
            // Dithering across a single color has nothing to interpolate toward.
            this.dither = dither && palette != null && palette.Length > 1;
            this.ditherStrength = Mathf.Max(0f, ditherStrength);
            this.ditherAmplitude = EstimateStep(palette);
        }

        // Mean distance from each palette color to its nearest neighbor: a
        // principled estimate of the quantization step, used to scale the dither
        // offset so it stays proportional to how far apart the palette colors are.
        // O(n^2) once, over a small fixed palette.
        private static float EstimateStep(Color32[] p)
        {
            if (p == null || p.Length < 2)
                return 0f;

            float sum = 0f;
            for (int i = 0; i < p.Length; ++i)
            {
                int best = int.MaxValue;
                for (int j = 0; j < p.Length; ++j)
                {
                    if (i == j)
                        continue;
                    int d = SqrDist(p[i], p[j]);
                    if (d < best)
                        best = d;
                }
                sum += Mathf.Sqrt(best);
            }
            return sum / p.Length;
        }

        public override Texture2D Process(Texture2D frame)
        {
            if (palette == null || palette.Length == 0)
                return frame; // nothing to map to; leave the frame untouched

            int w = frame.width;
            int h = frame.height;
            Color32[] px = frame.GetPixels32();

            for (int y = 0; y < h; ++y)
            {
                for (int x = 0; x < w; ++x)
                {
                    int i = y * w + x;
                    Color32 c = px[i];
                    if (c.a == 0)
                        continue; // preserve the fully transparent background

                    Color32 mapped = dither ? MapDithered(c, x, y) : MapCached(c);
                    mapped.a = c.a; // keep original alpha (anti-aliased edges)
                    px[i] = mapped;
                }
            }

            frame.SetPixels32(px);
            frame.Apply();
            return frame;
        }

        private Color32 MapCached(Color32 c)
        {
            int key = (c.r << 16) | (c.g << 8) | c.b;
            if (cache.TryGetValue(key, out Color32 hit))
                return hit;
            Color32 nearest = Nearest(c.r, c.g, c.b);
            cache[key] = nearest;
            return nearest;
        }

        private Color32 MapDithered(Color32 c, int x, int y)
        {
            // Bayer threshold in [-0.5, 0.5), scaled by strength and the palette
            // step, applied as a scalar nudge before the nearest-color lookup. The
            // pattern is anchored to texture coordinates; when trimming shifts the
            // silhouette between frames the dither can shimmer slightly relative to
            // the model (a documented v1 limitation).
            float t = ((BAYER4[y & 3, x & 3] + 0.5f) / 16f - 0.5f) * ditherStrength * ditherAmplitude;
            int r = Mathf.Clamp(Mathf.RoundToInt(c.r + t), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(c.g + t), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(c.b + t), 0, 255);
            return Nearest(r, g, b);
        }

        private Color32 Nearest(int r, int g, int b)
        {
            int best = int.MaxValue;
            Color32 result = palette[0];
            for (int k = 0; k < palette.Length; ++k)
            {
                Color32 p = palette[k];
                int dr = r - p.r, dg = g - p.g, db = b - p.b;
                int d = dr * dr + dg * dg + db * db;
                if (d < best)
                {
                    best = d;
                    result = p;
                }
            }
            return result;
        }

        private static int SqrDist(Color32 a, Color32 b)
        {
            int dr = a.r - b.r, dg = a.g - b.g, db = a.b - b.b;
            return dr * dr + dg * dg + db * db;
        }
    }
}
