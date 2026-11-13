namespace ABS
{
    // Identifies which compute-shader operation a GPU gate is deciding for, so a
    // single policy can apply an op-specific worthwhile-size threshold.
    public enum GpuOp
    {
        Default,
        Opaque,
        ParticlePremultiplied,
        ParticleAdditive,
        Trim
    }

    // Central GPU-vs-CPU gate: decides purely on mode + per-op pixel-count
    // threshold. Correctness/capability conditions (alphaThreshold, kernel
    // availability, supportsComputeShaders, shader != null) stay at the call
    // sites and are intentionally not folded in here.
    //
    // Thresholds below are the "Moderate" draft heuristic from epic #341 and are
    // meant to be tuned after benchmarking. GPU pays a SetData -> Dispatch ->
    // GetData round trip, so light kernels (Opaque, Trim) need a higher bar than
    // the heavier Default extract.
    public static class GpuPolicy
    {
        public const long DEFAULT_MIN_PIXELS = 512L * 512L;                  //   262,144
        public const long PARTICLE_PREMULTIPLIED_MIN_PIXELS = 1024L * 1024L; // 1,048,576
        public const long PARTICLE_ADDITIVE_MIN_PIXELS = 1024L * 1024L;      // 1,048,576
        public const long OPAQUE_MIN_PIXELS = 2048L * 2048L;                // 4,194,304
        public const long TRIM_MIN_PIXELS = 2048L * 2048L;                  // 4,194,304 (copy area)

        // CpuOnly never uses GPU; ForceGpu always does (the call site's own
        // correctness conditions still gate it); Auto applies the per-op
        // pixel-count heuristic threshold.
        public static bool ShouldUseGpu(GpuOp op, long pixelCount)
        {
            switch (EngineConstants.gpuMode)
            {
                case GpuMode.CpuOnly: return false;
                case GpuMode.ForceGpu: return true;
                case GpuMode.Auto: return pixelCount > GetMinPixels(op);
                default: return false;
            }
        }

        private static long GetMinPixels(GpuOp op)
        {
            switch (op)
            {
                case GpuOp.Default: return DEFAULT_MIN_PIXELS;
                case GpuOp.Opaque: return OPAQUE_MIN_PIXELS;
                case GpuOp.ParticlePremultiplied: return PARTICLE_PREMULTIPLIED_MIN_PIXELS;
                case GpuOp.ParticleAdditive: return PARTICLE_ADDITIVE_MIN_PIXELS;
                case GpuOp.Trim: return TRIM_MIN_PIXELS;
                default: return long.MaxValue;
            }
        }
    }
}
