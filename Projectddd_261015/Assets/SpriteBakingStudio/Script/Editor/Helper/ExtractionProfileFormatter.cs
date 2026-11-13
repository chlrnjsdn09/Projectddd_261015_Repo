using System;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    public static class ExtractionProfileFormatter
    {
        private const int LABEL_WIDTH = 28;
        private const int TOP_TIME_USAGE_COUNT = 3;
        private const double MILLISECONDS_PER_SECOND = 1000.0d;
        private const double SECONDS_PER_MINUTE = 60.0d;

        public static string FormatSummary(ExtractionProfileSession session)
        {
            if (session == null)
                return string.Empty;

            ExtractionProfileContext context = session.context;
            double totalMilliseconds = GetMilliseconds(session, ExtractionProfileStep.BakeTotal);
            List<ExtractionProfileSample> topTimeUsage = session.Samples.Values
                .Where(IsDetailedStep)
                .OrderByDescending(sample => sample.totalMilliseconds)
                .Take(TOP_TIME_USAGE_COUNT)
                .ToList();

            StringBuilder builder = new StringBuilder(1024);
            builder.AppendLine(string.Format("<b>Baking completed: {0}</b>", FormatMilliseconds(totalMilliseconds)));
            builder.AppendLine();
            builder.AppendLine(string.Format(
                "<color=#888888>Context</color>: {0} / {1} / {2} / {3}x{4}",
                context.scopeLabel,
                context.modelType,
                context.extractorName,
                context.resolutionWidth,
                context.resolutionHeight));
            builder.AppendLine(string.Format(
                "<color=#888888>Target Models</color>: {0} requested / {1} baked",
                context.requestedModelCount,
                context.bakedModelCount));
            builder.AppendLine(string.Format(
                "<color=#888888>Target Animations</color>: {0}",
                FormatAnimationCount(context.targetAnimationCount)));
            builder.AppendLine(string.Format(
                "<color=#888888>Frames per Target</color>: {0} ({1})",
                context.frameCount,
                context.usesSelectedFrames ? "Selected Frames" : "Full Frame Range"));
            builder.AppendLine(string.Format(
                "<color=#888888>Views per Target</color>: {0}",
                context.viewCount));
            builder.AppendLine(string.Format(
                "<color=#888888>Options</color>: Trimming={0}, UnifySize={1}, Packing={2}, NormalMap={3}, Shadow={4}, BakeMode={5}, GPU={6}",
                ToOnOff(context.trimmingOn),
                ToOnOff(context.unifySize),
                ToOnOff(context.packingOn),
                ToOnOff(context.makeNormalMap),
                context.shadowType,
                context.bakeMode,
                ToDisplayName(context.gpuMode)));
            builder.AppendLine();
            builder.AppendLine("<b>Top Time Usage</b>:");

            if (topTimeUsage.Count == 0)
            {
                builder.AppendLine("- No detailed profiling samples were recorded.");
            }
            else
            {
                for (int i = 0; i < topTimeUsage.Count; ++i)
                {
                    ExtractionProfileSample sample = topTimeUsage[i];
                    builder.AppendLine(string.Format(
                        "{0}. {1}",
                        i + 1,
                        FormatDetailLine(sample, totalMilliseconds, context.gpuMode)));
                }
            }

            builder.AppendLine();
            builder.AppendLine("<b>Phase Totals</b>:");
            AppendIfRecorded(builder, session, ExtractionProfileStep.CaptureTotal, totalMilliseconds);
            AppendIfRecorded(builder, session, ExtractionProfileStep.ExtractTotal, totalMilliseconds);
            AppendIfRecorded(builder, session, ExtractionProfileStep.PostprocessTotal, totalMilliseconds);

            builder.AppendLine();
            builder.AppendLine("<b>Details</b>:");
            AppendDetails(builder, session, totalMilliseconds);

            builder.AppendLine();
            builder.AppendLine(string.Format("<b>Primary Hotspot</b>: {0}", BuildConclusion(session)));

            return builder.ToString().TrimEnd();
        }

        private static void AppendDetails(StringBuilder builder, ExtractionProfileSession session, double totalMilliseconds)
        {
            ExtractionProfileStep[] orderedSteps =
            {
                ExtractionProfileStep.CameraRender,
                ExtractionProfileStep.ReadbackTextureCreate,
                ExtractionProfileStep.ReadPixels,
                ExtractionProfileStep.ReadbackGetPixels,
                ExtractionProfileStep.ReadbackGetPixels32,
                ExtractionProfileStep.DefaultExtractorCpu,
                ExtractionProfileStep.DefaultExtractorGpu,
                ExtractionProfileStep.OpaqueExtractorCpu,
                ExtractionProfileStep.OpaqueExtractorGpu,
                ExtractionProfileStep.ParticleExtractorCpu,
                ExtractionProfileStep.ParticleExtractorGpu,
                ExtractionProfileStep.PostprocessGetPixels32,
                ExtractionProfileStep.GetValidPixelBound,
                ExtractionProfileStep.TrimTextureCpu,
                ExtractionProfileStep.TrimTextureGpu,
                ExtractionProfileStep.TextureApply
            };

            foreach (ExtractionProfileStep step in orderedSteps)
                AppendIfRecorded(builder, session, step, totalMilliseconds);
        }

        private static void AppendIfRecorded(StringBuilder builder, ExtractionProfileSession session, ExtractionProfileStep step, double totalMilliseconds)
        {
            if (!session.Samples.TryGetValue(step, out ExtractionProfileSample sample))
                return;

            builder.AppendLine("- " + FormatDetailLine(sample, totalMilliseconds, session.context.gpuMode));
        }

        private static string FormatDetailLine(ExtractionProfileSample sample, double totalMilliseconds, GpuMode gpuMode)
        {
            string label = ToDisplayName(sample.step).PadRight(LABEL_WIDTH, '.');
            double ratio = totalMilliseconds > 0.0 ? (sample.totalMilliseconds / totalMilliseconds) * 100.0 : 0.0;
            string line = string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} ({2:0.0}%, {3} calls)",
                label,
                FormatMilliseconds(sample.totalMilliseconds),
                ratio,
                sample.callCount);

            string gateInfo = FormatGateInfo(sample, gpuMode);
            return gateInfo != null ? line + " " + gateInfo : line;
        }

        // A GpuPolicy-decided step only explains itself next to the pixel count it
        // was decided on, so pair it with the Auto threshold it was compared
        // against. Averaged per call because Trim's copy area varies frame to
        // frame, which is also why one bake can record both Cpu and Gpu steps.
        //
        // Spelled "> N" rather than "min N" because the gate is exclusive
        // (ShouldUseGpu tests pixelCount > threshold), so a count equal to the
        // threshold still runs on CPU.
        private static string FormatGateInfo(ExtractionProfileSample sample, GpuMode gpuMode)
        {
            string threshold = GetAutoThresholdText(sample.step);
            if (threshold == null || sample.callCount <= 0 || sample.totalPixelCount <= 0)
                return null;

            string averagePixels = FormatPixelCount(sample.totalPixelCount / sample.callCount);
            if (gpuMode != GpuMode.Auto)
                return string.Format("[avg {0} px/call]", averagePixels);

            return string.Format("[avg {0} px/call, Auto GPU > {1}]", averagePixels, threshold);
        }

        private static string GetAutoThresholdText(ExtractionProfileStep step)
        {
            switch (step)
            {
                case ExtractionProfileStep.DefaultExtractorCpu:
                case ExtractionProfileStep.DefaultExtractorGpu:
                    return FormatPixelCount(GpuPolicy.DEFAULT_MIN_PIXELS);
                case ExtractionProfileStep.OpaqueExtractorCpu:
                case ExtractionProfileStep.OpaqueExtractorGpu:
                    return FormatPixelCount(GpuPolicy.OPAQUE_MIN_PIXELS);
                case ExtractionProfileStep.TrimTextureCpu:
                case ExtractionProfileStep.TrimTextureGpu:
                    return FormatPixelCount(GpuPolicy.TRIM_MIN_PIXELS);
                case ExtractionProfileStep.ParticleExtractorCpu:
                case ExtractionProfileStep.ParticleExtractorGpu:
                    return FormatParticleThreshold();
                default:
                    return null;
            }
        }

        // The particle steps do not record which extraction mode ran, so show the
        // spread once Premultiplied and Additive are tuned to differ.
        private static string FormatParticleThreshold()
        {
            long lower = Math.Min(GpuPolicy.PARTICLE_PREMULTIPLIED_MIN_PIXELS, GpuPolicy.PARTICLE_ADDITIVE_MIN_PIXELS);
            long upper = Math.Max(GpuPolicy.PARTICLE_PREMULTIPLIED_MIN_PIXELS, GpuPolicy.PARTICLE_ADDITIVE_MIN_PIXELS);

            if (lower == upper)
                return FormatPixelCount(lower);

            return string.Format("{0}-{1}", FormatPixelCount(lower), FormatPixelCount(upper));
        }

        private static string FormatPixelCount(long pixelCount)
        {
            return pixelCount.ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string BuildConclusion(ExtractionProfileSession session)
        {
            double renderAndReadbackCost =
                GetMilliseconds(session, ExtractionProfileStep.CameraRender) +
                GetMilliseconds(session, ExtractionProfileStep.ReadbackTextureCreate) +
                GetMilliseconds(session, ExtractionProfileStep.ReadPixels) +
                GetMilliseconds(session, ExtractionProfileStep.ReadbackGetPixels) +
                GetMilliseconds(session, ExtractionProfileStep.ReadbackGetPixels32);
            double extractCost =
                GetMilliseconds(session, ExtractionProfileStep.DefaultExtractorCpu) +
                GetMilliseconds(session, ExtractionProfileStep.DefaultExtractorGpu) +
                GetMilliseconds(session, ExtractionProfileStep.OpaqueExtractorCpu) +
                GetMilliseconds(session, ExtractionProfileStep.OpaqueExtractorGpu) +
                GetMilliseconds(session, ExtractionProfileStep.ParticleExtractorCpu) +
                GetMilliseconds(session, ExtractionProfileStep.ParticleExtractorGpu);
            double postprocessCost =
                GetMilliseconds(session, ExtractionProfileStep.PostprocessGetPixels32) +
                GetMilliseconds(session, ExtractionProfileStep.GetValidPixelBound) +
                GetMilliseconds(session, ExtractionProfileStep.TrimTextureCpu) +
                GetMilliseconds(session, ExtractionProfileStep.TrimTextureGpu) +
                GetMilliseconds(session, ExtractionProfileStep.TextureApply);

            if (renderAndReadbackCost >= extractCost && renderAndReadbackCost >= postprocessCost)
                return "Capture / Readback";
            if (extractCost >= postprocessCost)
                return "Extractor";

            return "Postprocess";
        }

        private static double GetMilliseconds(ExtractionProfileSession session, ExtractionProfileStep step)
        {
            if (!session.Samples.TryGetValue(step, out ExtractionProfileSample sample))
                return 0.0;

            return sample.totalMilliseconds;
        }

        private static bool IsDetailedStep(ExtractionProfileSample sample)
        {
            return sample.step != ExtractionProfileStep.BakeTotal &&
                sample.step != ExtractionProfileStep.CaptureTotal &&
                sample.step != ExtractionProfileStep.ExtractTotal &&
                sample.step != ExtractionProfileStep.PostprocessTotal;
        }

        private static string ToDisplayName(ExtractionProfileStep step)
        {
            switch (step)
            {
                case ExtractionProfileStep.BakeTotal:
                    return "Bake Total";
                case ExtractionProfileStep.CaptureTotal:
                    return "Capture Total";
                case ExtractionProfileStep.ExtractTotal:
                    return "Extract Total";
                case ExtractionProfileStep.PostprocessTotal:
                    return "Postprocess Total";
                case ExtractionProfileStep.CameraRender:
                    return "Camera.Render";
                case ExtractionProfileStep.ReadbackTextureCreate:
                    return "Texture2D Create";
                case ExtractionProfileStep.ReadPixels:
                    return "Texture2D.ReadPixels";
                case ExtractionProfileStep.ReadbackGetPixels:
                    return "Texture2D.GetPixels";
                case ExtractionProfileStep.ReadbackGetPixels32:
                    return "Texture2D.GetPixels32";
                case ExtractionProfileStep.PostprocessGetPixels32:
                    return "Postprocess GetPixels32";
                case ExtractionProfileStep.DefaultExtractorCpu:
                    return "Default Extractor CPU";
                case ExtractionProfileStep.DefaultExtractorGpu:
                    return "Default Extractor GPU";
                case ExtractionProfileStep.OpaqueExtractorCpu:
                    return "Opaque Extractor CPU";
                case ExtractionProfileStep.OpaqueExtractorGpu:
                    return "Opaque Extractor GPU";
                case ExtractionProfileStep.ParticleExtractorCpu:
                    return "Particle Extractor CPU";
                case ExtractionProfileStep.ParticleExtractorGpu:
                    return "Particle Extractor GPU";
                case ExtractionProfileStep.GetValidPixelBound:
                    return "GetValidPixelBound";
                case ExtractionProfileStep.TrimTextureCpu:
                    return "TrimTexture CPU";
                case ExtractionProfileStep.TrimTextureGpu:
                    return "TrimTexture GPU";
                case ExtractionProfileStep.TextureApply:
                    return "Texture Apply";
                default:
                    return step.ToString();
            }
        }

        // Mirrors the Configuration popup's labels instead of restating them, so
        // the summary cannot drift from the enum's InspectorName attributes.
        private static string ToDisplayName(GpuMode gpuMode)
        {
            MemberInfo[] members = typeof(GpuMode).GetMember(gpuMode.ToString());
            if (members.Length == 0)
                return gpuMode.ToString();

            InspectorNameAttribute inspectorName = members[0].GetCustomAttribute<InspectorNameAttribute>();
            return inspectorName != null ? inspectorName.displayName : gpuMode.ToString();
        }

        private static string ToOnOff(bool value)
        {
            return value ? "On" : "Off";
        }

        private static string FormatAnimationCount(int animationCount)
        {
            return animationCount >= 0 ? animationCount.ToString() : "N/A";
        }

        // The summary is a diagnostic developers read and compare across machines,
        // so every number is formatted invariantly rather than in the editor's
        // locale — otherwise separators shift with the OS.
        private static string FormatMilliseconds(double milliseconds)
        {
            double seconds = milliseconds / MILLISECONDS_PER_SECOND;
            if (Math.Round(seconds, 1, MidpointRounding.AwayFromZero) >= SECONDS_PER_MINUTE)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} m", seconds / SECONDS_PER_MINUTE);

            if (Math.Round(milliseconds, 1, MidpointRounding.AwayFromZero) >= MILLISECONDS_PER_SECOND)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} s", seconds);

            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms", milliseconds);
        }
    }
}
