using System;

namespace ABS
{
    // Groups the pixel-art post-processing passes under one property/group, in the
    // order the engine's PostProcessor pipeline runs them: pixelation (downscale) ->
    // outline -> palette quantization. Each pass keeps its own sub-property so its
    // constants and helpers (e.g. PixelationProperty.GetActiveScale) stay put.
    [Serializable]
    public class PostProcessingProperty : PropertyBase
    {
        public PixelationProperty pixelation = new();
        public OutlineProperty outline = new();
        public PaletteQuantizeProperty palette = new();
    }
}
