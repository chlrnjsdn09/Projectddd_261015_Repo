using UnityEngine;

namespace ABS
{
    // Adds a 1px outline just outside the alpha silhouette. Same-dimension pass
    // (the PostProcessor contract): it only paints pixels that are currently
    // transparent, so the texture never grows. A transparent pixel becomes an
    // outline pixel when any of its 4-neighbors (up/down/left/right) is part of
    // the silhouette (alpha > 0). Diagonal neighbors are intentionally excluded,
    // matching the usual pixel-art convention.
    //
    // Because the pass never expands the texture, the outline needs the trimmed
    // frame to keep at least 1px of transparent border at the FINAL (post-
    // pixelation) resolution; otherwise a silhouette touching the edge has its
    // outline clipped. StudioEditor warns when Trimming margin is too small
    // relative to the pixelation downscale.
    public class OutlinePostProcessor : PostProcessor
    {
        private readonly Color32 color;

        public OutlinePostProcessor(Color color)
        {
            // Force the outline opaque: a 1px silhouette outline with alpha < 255
            // would blend into (or vanish against) the transparent background,
            // which is never the intent. The UI hides the alpha channel too.
            Color32 opaque = color;
            opaque.a = 255;
            this.color = opaque;
        }

        public override Texture2D Process(Texture2D frame)
        {
            int w = frame.width;
            int h = frame.height;

            // Decisions are based on the original alpha (src); results are written
            // to a separate buffer so freshly painted outline pixels never seed
            // further outline on the same pass.
            Color32[] src = frame.GetPixels32();
            Color32[] dst = new Color32[src.Length];
            System.Array.Copy(src, dst, src.Length);

            for (int y = 0; y < h; ++y)
            {
                for (int x = 0; x < w; ++x)
                {
                    int i = y * w + x;
                    if (src[i].a != 0)
                        continue; // keep existing silhouette pixels untouched

                    bool adjacentToSilhouette =
                        (x > 0 && src[i - 1].a != 0) ||
                        (x < w - 1 && src[i + 1].a != 0) ||
                        (y > 0 && src[i - w].a != 0) ||
                        (y < h - 1 && src[i + w].a != 0);

                    if (adjacentToSilhouette)
                        dst[i] = color;
                }
            }

            frame.SetPixels32(dst);
            frame.Apply();
            return frame;
        }
    }
}
