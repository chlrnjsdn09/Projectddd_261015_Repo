using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace ABS
{
    // Editor-side resolution of a PaletteQuantizeProperty into the opaque,
    // de-duplicated Color32[] the PalettePostProcessor maps to. Deliberately kept
    // out of the Engine pass so palette assets are never touched at runtime. Both
    // the baker (once per bake) and the inspector (to warn when the result is empty)
    // resolve through here, so the "does this palette produce anything?" verdict is
    // identical in the UI and the bake.
    public static class PaletteHelper
    {
        // Beyond this, the per-pixel nearest search (O(n)) and the O(n^2) dither-step
        // estimate get expensive -- a photo used as a palette source would blow past
        // it. Excess colors are dropped and the inspector warns.
        public const int MAX_COLORS = 256;

        public static Color32[] Resolve(PaletteQuantizeProperty prop)
        {
            var seen = new HashSet<int>();
            var result = new List<Color32>();

            void Add(Color32 c)
            {
                if (c.a == 0)
                    return; // transparent entries carry no usable color
                if (result.Count >= MAX_COLORS)
                    return; // cap the palette size (see MAX_COLORS)
                int key = (c.r << 16) | (c.g << 8) | c.b;
                if (seen.Add(key))
                    result.Add(new Color32(c.r, c.g, c.b, 255));
            }

            if (prop.source == PaletteSource.ColorList)
            {
                if (prop.colors != null)
                {
                    foreach (Color c in prop.colors)
                        Add(c);
                }
            }
            else if (prop.texture != null)
            {
                foreach (Color32 c in ReadTexturePixels(prop.texture))
                    Add(c);
            }

            return result.ToArray();
        }

        // Reads a palette image's pixels without depending on its "Read/Write" import
        // setting: decode the raw asset bytes into a throwaway readable texture. Falls
        // back to a direct GetPixels32 (works when the asset is already readable), and
        // returns empty if neither path succeeds. LoadImage handles PNG/JPEG; other
        // formats (e.g. TGA) rely on the fallback.
        private static Color32[] ReadTexturePixels(Texture2D texture)
        {
            string path = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var decoded = new Texture2D(2, 2);
                try
                {
                    if (decoded.LoadImage(File.ReadAllBytes(path)))
                        return decoded.GetPixels32();
                }
                catch (Exception)
                {
                    // fall through to the direct read below
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(decoded);
                }
            }

            try
            {
                return texture.GetPixels32();
            }
            catch (Exception)
            {
                return Array.Empty<Color32>();
            }
        }
    }
}
