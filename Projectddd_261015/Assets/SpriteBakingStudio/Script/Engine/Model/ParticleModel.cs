using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ABS
{
    public class ParticleModel : Model
    {
        private enum MaterialBlendType
        {
            Unknown,
            Alpha,
            PremultipliedAlpha,
            Additive
        }

        public ParticleSystem mainParticleSystem;
        public float duration = 2;

        public bool isProjectile = false;
        public Vector3 projectileVector = Vector3.forward;

        public bool isLooping = false;

        public bool isSizeChecked;

        public Vector3 maxSize = Vector3.one;
        public Vector3 minPos = Vector3.zero;
        public Vector3 maxPos = Vector3.zero;

        public void SetMainParticleSystem()
        {
            ParticleSystem[] particleSystems = GetComponentsInChildren<ParticleSystem>();
            if (particleSystems.Length > 0)
            {
                mainParticleSystem = particleSystems[0];
                duration = mainParticleSystem.main.duration;
            }
        }

        public void CheckSizeAndBounds()
        {
            if (isSizeChecked)
                return;
            isSizeChecked = true;

            const int NUMBER_OF_FRAMES = 10;
            for (int i = 0; i < NUMBER_OF_FRAMES; ++i)
            {
                Simulate(i == 0, NUMBER_OF_FRAMES);

                ParticleSystemRenderer[] particleSystemRenderers = mainParticleSystem.GetComponentsInChildren<ParticleSystemRenderer>();
                foreach (ParticleSystemRenderer renderer in particleSystemRenderers)
                {
                    if (maxSize.magnitude < renderer.bounds.size.magnitude)
                    {
                        Vector3 targetSize = renderer.bounds.size;
                        maxSize = new Vector3(targetSize.x, targetSize.y, targetSize.z);
                    }

                    minPos = new Vector3
                    (
                        Mathf.Min(minPos.x, renderer.bounds.min.x),
                        Mathf.Min(minPos.y, renderer.bounds.min.y),
                        Mathf.Min(minPos.z, renderer.bounds.min.z)
                    );

                    maxPos = new Vector3
                    (
                        Mathf.Max(maxPos.x, renderer.bounds.max.x),
                        Mathf.Max(maxPos.y, renderer.bounds.max.y),
                        Mathf.Max(maxPos.z, renderer.bounds.max.z)
                    );
                }
            }
        }

        public override Vector3 GetSize()
        {
            return maxSize;
        }

        public override Vector3 GetMinPos()
        {
            return minPos;
        }

        public override Vector3 GetMaxPos()
        {
            return maxPos;
        }

        public override bool IsReady()
        {
            return mainParticleSystem != null && isSizeChecked;
        }

        public override bool IsTileAvailable()
        {
            return false;
        }

        public string GetUnsupportedExtractionModeReason(ParticleExtractor.ParticleExtractionMode extractionMode)
        {
            if (extractionMode == ParticleExtractor.ParticleExtractionMode.BackgroundReconstruction)
                return null;

            // Compatibility rules for inspector guidance and batch-bake skipping:
            // - Premultiplied Alpha mode accepts both standard Alpha (SrcAlpha/OneMinusSrcAlpha)
            //   and Premultiplied Alpha (One/OneMinusSrcAlpha) materials, because the capture path
            //   reads the framebuffer over Color.clear and both end up as usable premultiplied output.
            // - Additive mode stays strict and accepts only Additive (One/One) materials.
            // - Unknown / unreadable blend states are treated conservatively and redirected to
            //   Background Reconstruction so we avoid silent empty captures.
            List<MaterialBlendType> blendTypes = GetParticleMaterialBlendTypes();
            if (blendTypes.Count == 0)
                return "No particle material was found. Use Background Reconstruction.";

            if (blendTypes.Remove(MaterialBlendType.Unknown))
                return "Some particle materials use an unreadable blend mode. Use Background Reconstruction.";

            foreach (MaterialBlendType blendType in blendTypes)
            {
                bool isSupportedBlendType =
                    extractionMode == ParticleExtractor.ParticleExtractionMode.Additive
                        ? blendType == MaterialBlendType.Additive
                        : blendType == MaterialBlendType.PremultipliedAlpha || blendType == MaterialBlendType.Alpha;

                if (!isSupportedBlendType)
                {
                    return string.Format(
                        "{0} uses {1} blending, so {2} is not supported. Use Background Reconstruction instead.",
                        name,
                        BlendTypeToDisplayName(blendType),
                        ExtractionModeToDisplayName(extractionMode));
                }
            }

            return null;
        }

        public void Simulate(bool isFirst, int numOfFrames)
        {
            if (mainParticleSystem == null)
                return;

            if (isFirst)
            {
                mainParticleSystem.Simulate(0, true, true);
            }
            else
            {
                float unitTime = duration / numOfFrames;
                mainParticleSystem.Simulate(unitTime, true, false);
            }
        }

        public void StopAndPlay()
        {
            var particleSystems = GetComponentsInChildren<ParticleSystem>();
            foreach (var ps in particleSystems)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Play(false);
            }

            if (TryGetComponent<RuntimeInitializer>(out var runtimeInitializer))
                runtimeInitializer.Initialize();
        }

        private List<MaterialBlendType> GetParticleMaterialBlendTypes()
        {
            List<MaterialBlendType> blendTypes = new List<MaterialBlendType>();
            ParticleSystemRenderer[] renderers = GetComponentsInChildren<ParticleSystemRenderer>();
            foreach (ParticleSystemRenderer renderer in renderers)
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    MaterialBlendType blendType = GetMaterialBlendType(material);
                    if (!blendTypes.Contains(blendType))
                        blendTypes.Add(blendType);
                }
            }

            return blendTypes;
        }

        private static MaterialBlendType GetMaterialBlendType(Material material)
        {
            if (material == null || !material.HasProperty("_SrcBlend") || !material.HasProperty("_DstBlend"))
                return MaterialBlendType.Unknown;

            BlendMode srcBlend = (BlendMode)material.GetInt("_SrcBlend");
            BlendMode dstBlend = (BlendMode)material.GetInt("_DstBlend");

            if (srcBlend == BlendMode.One && dstBlend == BlendMode.One)
                return MaterialBlendType.Additive;

            if (srcBlend == BlendMode.One && dstBlend == BlendMode.OneMinusSrcAlpha)
                return MaterialBlendType.PremultipliedAlpha;

            if (srcBlend == BlendMode.SrcAlpha && dstBlend == BlendMode.OneMinusSrcAlpha)
                return MaterialBlendType.Alpha;

            return MaterialBlendType.Unknown;
        }

        private static string BlendTypeToDisplayName(MaterialBlendType blendType)
        {
            switch (blendType)
            {
                case MaterialBlendType.Additive:
                    return "Additive";

                case MaterialBlendType.PremultipliedAlpha:
                    return "Premultiplied Alpha";

                case MaterialBlendType.Alpha:
                    return "Alpha";

                default:
                    return "Unknown";
            }
        }

        private static string ExtractionModeToDisplayName(ParticleExtractor.ParticleExtractionMode extractionMode)
        {
            switch (extractionMode)
            {
                case ParticleExtractor.ParticleExtractionMode.PremultipliedAlpha:
                    return "Premultiplied Alpha";

                case ParticleExtractor.ParticleExtractionMode.Additive:
                    return "Additive";

                case ParticleExtractor.ParticleExtractionMode.BackgroundReconstruction:
                    return "Background Reconstruction";

                default:
                    return extractionMode.ToString();
            }
        }
    }
}
