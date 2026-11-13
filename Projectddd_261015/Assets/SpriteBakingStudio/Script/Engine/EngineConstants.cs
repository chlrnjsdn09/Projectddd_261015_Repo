using UnityEngine;

namespace ABS
{
    public delegate void CompletionCallback();

    // How the GPU-vs-CPU gate (GpuPolicy.ShouldUseGpu) resolves per op.
    public enum GpuMode
    {
        Auto,                                   // per-op pixel-count heuristic threshold
        [InspectorName("Force GPU")] ForceGpu,  // always GPU when the call site's correctness conditions hold
        [InspectorName("CPU only")] CpuOnly     // always CPU (equivalent to the legacy GpuUse == false)
    }

    public class EngineConstants
    {
        public const string PROJECT_NAME = "Sprite Baking Studio";
        public const string PROJECT_PATH_NAME = "SpriteBakingStudio";

        public static readonly Color32 CLEAR_COLOR32 = new Color32(0, 0, 0, 0);
        public static readonly Color32 NORMALMAP_COLOR32 = new Color32(127, 127, 255, 255);

        // Compute thread-group size for Dispatch. Must stay in sync with the
        // [numthreads(1024, 1, 1)] declared in the .compute kernels.
        public const int GPU_THREAD_GROUP_SIZE = 1024;

        // GPU-vs-CPU gate thresholds now live in GpuPolicy (per op).
        public static GpuMode gpuMode = GpuMode.Auto;
    }
}
