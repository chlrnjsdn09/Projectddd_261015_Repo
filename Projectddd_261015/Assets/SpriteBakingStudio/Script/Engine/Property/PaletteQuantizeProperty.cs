using System;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    // Where the fixed palette comes from. v1 supports only fixed palettes to avoid
    // the frame-to-frame palette flicker that automatic extraction would introduce
    // (see #326/#335); automatic extraction (median-cut, ...) is a follow-up.
    public enum PaletteSource
    {
        ColorList, // an explicit list of colors edited in the inspector
        Texture,   // the distinct pixels of an assigned palette image (e.g. a PNG)
    }

    [Serializable]
    public class PaletteQuantizeProperty : PropertyBase
    {
        public const float MAX_DITHER_STRENGTH = 1f;

        public bool on = false;

        public PaletteSource source = PaletteSource.ColorList;

        // Used when source == ColorList.
        public List<Color> colors = new();

        // Used when source == Texture. The editor side resolves this to a Color32[]
        // at bake time (Baker.ResolvePalette); the Engine pass never touches the asset.
        public Texture2D texture = null;

        public bool dither = false;
        [Range(0f, MAX_DITHER_STRENGTH)] public float ditherStrength = 1f;
    }
}
