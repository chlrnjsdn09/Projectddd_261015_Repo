using System;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;

namespace ABS
{
    public enum ExtractionProfileStep
    {
        BakeTotal,
        CaptureTotal,
        ExtractTotal,
        PostprocessTotal,
        CameraRender,
        ReadbackTextureCreate,
        ReadPixels,
        ReadbackGetPixels,
        ReadbackGetPixels32,
        PostprocessGetPixels32,
        DefaultExtractorCpu,
        DefaultExtractorGpu,
        OpaqueExtractorCpu,
        OpaqueExtractorGpu,
        ParticleExtractorCpu,
        ParticleExtractorGpu,
        GetValidPixelBound,
        TrimTextureCpu,
        TrimTextureGpu,
        TextureApply
    }

    public sealed class ExtractionProfileSample
    {
        public ExtractionProfileStep step;
        public int callCount;
        public long totalPixelCount;
        public double totalMilliseconds;

        public void AddMeasurement(double milliseconds, int pixelCount)
        {
            callCount++;
            totalMilliseconds += milliseconds;

            if (pixelCount > 0)
                totalPixelCount += pixelCount;
        }
    }

    public sealed class ExtractionProfileContext
    {
        public string sessionName;
        public string scopeLabel;
        public string bakeMode;
        public string extractorName;
        public string modelType;
        public int requestedModelCount;
        public int bakedModelCount;
        public int targetAnimationCount;
        public bool usesSelectedFrames;
        public int frameCount;
        public int viewCount;
        public int resolutionWidth;
        public int resolutionHeight;
        public bool trimmingOn;
        public bool unifySize;
        public bool packingOn;
        public bool makeNormalMap;
        public bool isDirectSaving;
        public ShadowType shadowType;
        public GpuMode gpuMode;
        public DateTime startedAt;
    }

    public sealed class ExtractionProfileSession
    {
        private readonly Dictionary<ExtractionProfileStep, ExtractionProfileSample> samples =
            new Dictionary<ExtractionProfileStep, ExtractionProfileSample>();

        private readonly Stopwatch totalStopwatch = Stopwatch.StartNew();

        public ExtractionProfileContext context;

        public DateTime endedAt { get; private set; }

        public IReadOnlyDictionary<ExtractionProfileStep, ExtractionProfileSample> Samples
        {
            get
            {
                return samples;
            }
        }

        public ExtractionProfileSession(ExtractionProfileContext context)
        {
            this.context = context;
        }

        public ExtractionProfileScope Measure(ExtractionProfileStep step, int pixelCount = 0)
        {
            return new ExtractionProfileScope(this, step, pixelCount);
        }

        public void AddMeasurement(ExtractionProfileStep step, double milliseconds, int pixelCount = 0)
        {
            if (!samples.TryGetValue(step, out ExtractionProfileSample sample))
            {
                sample = new ExtractionProfileSample
                {
                    step = step
                };
                samples.Add(step, sample);
            }

            sample.AddMeasurement(milliseconds, pixelCount);
        }

        public void Complete()
        {
            totalStopwatch.Stop();
            endedAt = DateTime.Now;
            AddMeasurement(ExtractionProfileStep.BakeTotal, totalStopwatch.Elapsed.TotalMilliseconds);
        }
    }

    public struct ExtractionProfileScope : IDisposable
    {
        private readonly ExtractionProfileSession session;
        private readonly ExtractionProfileStep step;
        private readonly Stopwatch stopwatch;
        private readonly int pixelCount;

        public ExtractionProfileScope(ExtractionProfileSession session, ExtractionProfileStep step, int pixelCount)
        {
            this.session = session;
            this.step = step;
            this.pixelCount = pixelCount;
            stopwatch = Stopwatch.StartNew();
        }

        public void Dispose()
        {
            if (session == null || stopwatch == null)
                return;

            stopwatch.Stop();
            session.AddMeasurement(step, stopwatch.Elapsed.TotalMilliseconds, pixelCount);
        }
    }

    public static class ExtractionProfiler
    {
        public static ExtractionProfileSession CurrentSession { get; private set; }

        public static ExtractionProfileScope Measure(ExtractionProfileStep step, int pixelCount = 0)
        {
            if (CurrentSession == null)
                return default;

            return CurrentSession.Measure(step, pixelCount);
        }

        public static ExtractionProfileSession BeginSession(ExtractionProfileContext context)
        {
            if (CurrentSession != null)
                EndSession();

            CurrentSession = new ExtractionProfileSession(context);
            return CurrentSession;
        }

        public static ExtractionProfileSession EndSession()
        {
            ExtractionProfileSession finishedSession = CurrentSession;
            if (finishedSession != null)
                finishedSession.Complete();

            CurrentSession = null;
            return finishedSession;
        }
    }
}
