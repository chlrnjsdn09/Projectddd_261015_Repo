using UnityEngine;

namespace ABS
{
    // A same-dimension post-processing pass applied to each baked color frame
    // after trimming, uniform sizing, and pixelation, but before packing/saving.
    // Passes must preserve the texture's width and height (resizing is pixelation's
    // job, handled by the baker because it also remaps pivots/bounds).
    //
    // Unlike MaterialBuilder/Extractor (scene MonoBehaviours the user assigns on
    // the studio), a PostProcessor is a plain class the baker assembles: built-in
    // passes (outline, palette quantization) subclass this, and Baker.BuildPostProcessors
    // decides which are active and in what order by reading the studio's properties
    // (added with those passes in #334/#335). The chain is currently empty — this is
    // the open extension point only.
    public abstract class PostProcessor
    {
        // Transforms one frame's pixels. May mutate and return the same texture or
        // return a new one of identical dimensions. Applied to color (main)
        // textures only; normal maps carry geometric data and are left untouched.
        public abstract Texture2D Process(Texture2D frame);
    }
}
