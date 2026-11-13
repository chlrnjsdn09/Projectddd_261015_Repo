using NUnit.Framework;
using UnityEngine;

namespace ABS.Tests.Editor
{
    public class EngineUnitTests
    {
        private sealed class TestModel : Model
        {
            public override Vector3 GetSize()
            {
                return Vector3.one;
            }

            public override Vector3 GetMinPos()
            {
                return Vector3.zero;
            }

            public override Vector3 GetMaxPos()
            {
                return Vector3.one;
            }

            public override bool IsReady()
            {
                return true;
            }

            public override bool IsTileAvailable()
            {
                return true;
            }
        }

        [Test]
        public void FrameEquals_ReturnsFalse_ForNullAndDifferentType()
        {
            Frame frame = new Frame(3, 0.25f);

            Assert.That(frame.Equals(null), Is.False);
            Assert.That(frame.Equals("3"), Is.False);
        }

        [Test]
        public void FrameEquals_UsesIndexOnly()
        {
            Frame frame = new Frame(5, 0.1f);
            Frame otherWithSameIndex = new Frame(5, 1.5f);
            Frame different = new Frame(6, 0.1f);

            Assert.That(frame.Equals(otherWithSameIndex), Is.True);
            Assert.That(frame.Equals(different), Is.False);
            Assert.That(frame.GetHashCode(), Is.EqualTo(otherWithSameIndex.GetHashCode()));
        }

        [Test]
        public void ResolutionFromVector2_RoundsAndClampsToMinimumOne()
        {
            Resolution rounded = new Resolution(new Vector2(10.6f, 4.4f));
            Resolution clamped = new Resolution(new Vector2(-2.0f, 0.2f));

            Assert.That(rounded.width, Is.EqualTo(11));
            Assert.That(rounded.height, Is.EqualTo(4));
            Assert.That(clamped.width, Is.EqualTo(1));
            Assert.That(clamped.height, Is.EqualTo(1));
        }

        [Test]
        public void GpuPolicy_ReturnsFalse_ForEveryOp_WhenCpuOnly()
        {
            GpuMode originalGpuMode = EngineConstants.gpuMode;
            EngineConstants.gpuMode = GpuMode.CpuOnly;
            try
            {
                foreach (GpuOp op in System.Enum.GetValues(typeof(GpuOp)))
                    Assert.That(GpuPolicy.ShouldUseGpu(op, long.MaxValue), Is.False, $"op={op}");
            }
            finally
            {
                EngineConstants.gpuMode = originalGpuMode;
            }
        }

        [Test]
        public void GpuPolicy_ReturnsTrue_ForEveryOp_BelowThreshold_WhenForceGpu()
        {
            GpuMode originalGpuMode = EngineConstants.gpuMode;
            EngineConstants.gpuMode = GpuMode.ForceGpu;
            try
            {
                // ForceGpu ignores the per-op threshold entirely, even at 0 pixels.
                foreach (GpuOp op in System.Enum.GetValues(typeof(GpuOp)))
                    Assert.That(GpuPolicy.ShouldUseGpu(op, 0L), Is.True, $"op={op}");
            }
            finally
            {
                EngineConstants.gpuMode = originalGpuMode;
            }
        }

        [Test]
        public void GpuPolicy_GatesOnPerOpThreshold_WhenAuto()
        {
            GpuMode originalGpuMode = EngineConstants.gpuMode;
            EngineConstants.gpuMode = GpuMode.Auto;
            try
            {
                // At the threshold is not enough (gate is strictly greater than).
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Default, GpuPolicy.DEFAULT_MIN_PIXELS), Is.False);
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Default, GpuPolicy.DEFAULT_MIN_PIXELS + 1), Is.True);

                // Opaque has a higher bar than Default: a size that passes Default fails Opaque.
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Opaque, GpuPolicy.DEFAULT_MIN_PIXELS + 1), Is.False);
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Opaque, GpuPolicy.OPAQUE_MIN_PIXELS + 1), Is.True);

                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.ParticlePremultiplied, GpuPolicy.PARTICLE_PREMULTIPLIED_MIN_PIXELS), Is.False);
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.ParticlePremultiplied, GpuPolicy.PARTICLE_PREMULTIPLIED_MIN_PIXELS + 1), Is.True);

                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.ParticleAdditive, GpuPolicy.PARTICLE_ADDITIVE_MIN_PIXELS), Is.False);
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.ParticleAdditive, GpuPolicy.PARTICLE_ADDITIVE_MIN_PIXELS + 1), Is.True);

                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Trim, GpuPolicy.TRIM_MIN_PIXELS), Is.False);
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Trim, GpuPolicy.TRIM_MIN_PIXELS + 1), Is.True);
            }
            finally
            {
                EngineConstants.gpuMode = originalGpuMode;
            }
        }

        private static ExtractedTexture RunOpaqueExtraction(GpuMode gpuMode, Color32[] pixelsOnBlack,
            Color32[] pixelsOnWhite, Texture2D resultTexture, Color32 defaultColor)
        {
            GpuMode originalGpuMode = EngineConstants.gpuMode;
            EngineConstants.gpuMode = gpuMode;
            try
            {
                return ExtractionHelper.ExtractOpaqueValidPixels(pixelsOnBlack, pixelsOnWhite, resultTexture, defaultColor);
            }
            finally
            {
                EngineConstants.gpuMode = originalGpuMode;
            }
        }

        // 4x4 fixture: two pixels the two renders agree on, one that agrees on red
        // only, and background everywhere else.
        private static void BuildOpaqueFixture(out Color32[] pixelsOnBlack, out Color32[] pixelsOnWhite)
        {
            pixelsOnBlack = new Color32[16];
            pixelsOnWhite = new Color32[16];

            for (int i = 0; i < pixelsOnBlack.Length; ++i)
            {
                pixelsOnBlack[i] = new Color32(0, 0, 0, 255);
                pixelsOnWhite[i] = new Color32(255, 255, 255, 255);
            }

            // Opaque: the background never bled in, so both renders agree exactly.
            pixelsOnBlack[5] = pixelsOnWhite[5] = new Color32(10, 20, 30, 255);
            pixelsOnBlack[10] = pixelsOnWhite[10] = new Color32(40, 50, 60, 255);

            // Red matches but green does not, so the background demonstrably bled in.
            // This is the case that used to split the two paths: the CPU compared red
            // alone and kept it, the compute shader compared all four bytes and dropped it.
            pixelsOnBlack[6] = new Color32(30, 30, 30, 255);
            pixelsOnWhite[6] = new Color32(30, 88, 30, 255);
        }

        [Test]
        public void ExtractOpaqueValidPixels_KeepsOnlyPixelsBothRendersAgreeOn_InCpuPath()
        {
            Texture2D resultTexture = new Texture2D(4, 4, TextureFormat.ARGB32, false);
            try
            {
                Color32 defaultColor = new Color32(1, 2, 3, 4);
                BuildOpaqueFixture(out Color32[] pixelsOnBlack, out Color32[] pixelsOnWhite);

                ExtractedTexture extractedTexture = RunOpaqueExtraction(
                    GpuMode.CpuOnly, pixelsOnBlack, pixelsOnWhite, resultTexture, defaultColor);

                Color32[] resultPixels = resultTexture.GetPixels32();
                Assert.That(resultPixels[5], Is.EqualTo(pixelsOnBlack[5]));
                Assert.That(resultPixels[10], Is.EqualTo(pixelsOnBlack[10]));
                Assert.That(resultPixels[6], Is.EqualTo(defaultColor), "red-only agreement must not survive");
                Assert.That(resultPixels[0], Is.EqualTo(defaultColor));

                // Bound spans the two kept pixels: index 5 -> (1,1), index 10 -> (2,2).
                Assert.That(extractedTexture.hasValidPixels, Is.True);
                Assert.That(extractedTexture.validBound.minX, Is.EqualTo(1));
                Assert.That(extractedTexture.validBound.minY, Is.EqualTo(1));
                Assert.That(extractedTexture.validBound.maxX, Is.EqualTo(2));
                Assert.That(extractedTexture.validBound.maxY, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(resultTexture);
            }
        }

        [Test]
        public void ExtractOpaqueValidPixels_ReportsNoValidPixels_WhenNothingAgrees()
        {
            Texture2D resultTexture = new Texture2D(2, 2, TextureFormat.ARGB32, false);
            try
            {
                Color32 defaultColor = new Color32(1, 2, 3, 4);
                Color32[] pixelsOnBlack = new Color32[4];
                Color32[] pixelsOnWhite = new Color32[4];
                for (int i = 0; i < pixelsOnBlack.Length; ++i)
                {
                    pixelsOnBlack[i] = new Color32(0, 0, 0, 255);
                    pixelsOnWhite[i] = new Color32(255, 255, 255, 255);
                }

                ExtractedTexture extractedTexture = RunOpaqueExtraction(
                    GpuMode.CpuOnly, pixelsOnBlack, pixelsOnWhite, resultTexture, defaultColor);

                Assert.That(extractedTexture.hasValidPixels, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(resultTexture);
            }
        }

        // The regression guard for #343: the two paths must agree bit for bit, bound
        // included. defaultColor is deliberately opaque (as NORMALMAP_COLOR32 is) --
        // the GPU path used to derive its bound by scanning result pixels for a
        // non-zero alpha, which reported the whole texture as valid in that case.
        [Test]
        public void ExtractOpaqueValidPixels_GpuPathMatchesCpuPath()
        {
            if (!SystemInfo.supportsComputeShaders)
                Assert.Ignore("Compute shaders are unsupported here (e.g. -nographics), so the GPU path cannot run.");

            // Without the shader the GPU path silently falls back to CPU and this test
            // would pass without ever comparing the two paths.
            Assert.That(AssetHelper.FindAsset<ComputeShader>("Shader/Compute", "OpaqueExtract"), Is.Not.Null,
                "OpaqueExtract.compute is missing; the GPU path would silently fall back to CPU.");

            Texture2D cpuTexture = new Texture2D(4, 4, TextureFormat.ARGB32, false);
            Texture2D gpuTexture = new Texture2D(4, 4, TextureFormat.ARGB32, false);
            try
            {
                Color32 defaultColor = EngineConstants.NORMALMAP_COLOR32;
                BuildOpaqueFixture(out Color32[] pixelsOnBlack, out Color32[] pixelsOnWhite);

                ExtractedTexture cpuResult = RunOpaqueExtraction(
                    GpuMode.CpuOnly, pixelsOnBlack, pixelsOnWhite, cpuTexture, defaultColor);
                ExtractedTexture gpuResult = RunOpaqueExtraction(
                    GpuMode.ForceGpu, pixelsOnBlack, pixelsOnWhite, gpuTexture, defaultColor);

                Assert.That(gpuTexture.GetPixels32(), Is.EqualTo(cpuTexture.GetPixels32()));
                Assert.That(gpuResult.hasValidPixels, Is.EqualTo(cpuResult.hasValidPixels));
                Assert.That(gpuResult.validBound.minX, Is.EqualTo(cpuResult.validBound.minX));
                Assert.That(gpuResult.validBound.minY, Is.EqualTo(cpuResult.validBound.minY));
                Assert.That(gpuResult.validBound.maxX, Is.EqualTo(cpuResult.validBound.maxX));
                Assert.That(gpuResult.validBound.maxY, Is.EqualTo(cpuResult.validBound.maxY));

                // Pin the shared expectation too, so a bug that moves both paths the
                // same way cannot pass by agreeing with itself.
                Assert.That(cpuResult.hasValidPixels, Is.True);
                Assert.That(cpuResult.validBound.minX, Is.EqualTo(1));
                Assert.That(cpuResult.validBound.minY, Is.EqualTo(1));
                Assert.That(cpuResult.validBound.maxX, Is.EqualTo(2));
                Assert.That(cpuResult.validBound.maxY, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(cpuTexture);
                Object.DestroyImmediate(gpuTexture);
            }
        }

        [Test]
        public void ExtractOpaqueValidPixels_GpuPathReportsNoValidPixels_WhenNothingAgrees()
        {
            if (!SystemInfo.supportsComputeShaders)
                Assert.Ignore("Compute shaders are unsupported here (e.g. -nographics), so the GPU path cannot run.");

            Assert.That(AssetHelper.FindAsset<ComputeShader>("Shader/Compute", "OpaqueExtract"), Is.Not.Null,
                "OpaqueExtract.compute is missing; the GPU path would silently fall back to CPU.");

            Texture2D resultTexture = new Texture2D(4, 4, TextureFormat.ARGB32, false);
            try
            {
                // Opaque default again: the seeded bound slots must not be mistaken for
                // a real bound when no pixel meets the contract.
                Color32 defaultColor = EngineConstants.NORMALMAP_COLOR32;
                Color32[] pixelsOnBlack = new Color32[16];
                Color32[] pixelsOnWhite = new Color32[16];
                for (int i = 0; i < pixelsOnBlack.Length; ++i)
                {
                    pixelsOnBlack[i] = new Color32(0, 0, 0, 255);
                    pixelsOnWhite[i] = new Color32(255, 255, 255, 255);
                }

                ExtractedTexture extractedTexture = RunOpaqueExtraction(
                    GpuMode.ForceGpu, pixelsOnBlack, pixelsOnWhite, resultTexture, defaultColor);

                Assert.That(extractedTexture.hasValidPixels, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(resultTexture);
            }
        }

        [Test]
        public void StudioAddModel_ReusesFirstNullSlot()
        {
            GameObject studioObject = new GameObject("StudioTest");
            GameObject oldModelObject = new GameObject("OldModel");
            GameObject newModelObject = new GameObject("NewModel");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();
                TestModel firstModel = oldModelObject.AddComponent<TestModel>();
                TestModel secondModel = newModelObject.AddComponent<TestModel>();

                studio.model.list.Add(firstModel);
                studio.model.list.Add(null);

                studio.AddModel(secondModel);

                Assert.That(studio.model.list.Count, Is.EqualTo(2));
                Assert.That(studio.model.list[0], Is.EqualTo(firstModel));
                Assert.That(studio.model.list[1], Is.EqualTo(secondModel));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
                Object.DestroyImmediate(oldModelObject);
                Object.DestroyImmediate(newModelObject);
            }
        }

        [Test]
        public void MeshModelAddAnimation_ReusesNullSlot()
        {
            GameObject modelObject = new GameObject("MeshModelTest");

            try
            {
                MeshModel meshModel = modelObject.AddComponent<MeshModel>();
                MeshAnimation insertedAnimation = new MeshAnimation();

                meshModel.animations.Add(null);
                meshModel.AddAnimation(insertedAnimation);

                Assert.That(meshModel.animations.Count, Is.EqualTo(1));
                Assert.That(meshModel.animations[0], Is.EqualTo(insertedAnimation));
            }
            finally
            {
                Object.DestroyImmediate(modelObject);
            }
        }

        [Test]
        public void MeshModelAddAnimation_ReusesMissingClipSlot()
        {
            GameObject modelObject = new GameObject("MeshModelMissingClipTest");
            AnimationClip clip = new AnimationClip();

            try
            {
                MeshModel meshModel = modelObject.AddComponent<MeshModel>();
                MeshAnimation emptyAnimation = new MeshAnimation();
                MeshAnimation insertedAnimation = new MeshAnimation { clip = clip };

                meshModel.animations.Add(emptyAnimation);
                meshModel.AddAnimation(insertedAnimation);

                Assert.That(meshModel.animations.Count, Is.EqualTo(1));
                Assert.That(meshModel.animations[0], Is.EqualTo(insertedAnimation));
            }
            finally
            {
                Object.DestroyImmediate(clip);
                Object.DestroyImmediate(modelObject);
            }
        }

        [Test]
        public void GetValidPixelBound_ReturnsExpectedBounds_ForOpaqueArea()
        {
            Texture2D texture = new Texture2D(4, 4, TextureFormat.ARGB32, false);

            try
            {
                Color32[] pixels =
                {
                    Color.clear, Color.clear, Color.clear, Color.clear,
                    Color.clear, Color.clear, new Color32(10, 20, 30, 255), Color.clear,
                    Color.clear, new Color32(20, 30, 40, 255), new Color32(30, 40, 50, 255), Color.clear,
                    Color.clear, Color.clear, Color.clear, Color.clear
                };
                texture.SetPixels32(pixels);
                texture.Apply();

                PixelBound bound = new PixelBound();
                bool hasValidPixels = TextureHelper.GetValidPixelBound(texture, bound);

                Assert.That(hasValidPixels, Is.True);
                Assert.That(bound.min.x, Is.EqualTo(1));
                Assert.That(bound.min.y, Is.EqualTo(1));
                Assert.That(bound.max.x, Is.EqualTo(2));
                Assert.That(bound.max.y, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void GetValidPixelBound_ReturnsFalse_ForFullyTransparentTexture()
        {
            Texture2D texture = new Texture2D(3, 2, TextureFormat.ARGB32, false);

            try
            {
                texture.SetPixels32(new Color32[6]);
                texture.Apply();

                PixelBound bound = new PixelBound();
                bool hasValidPixels = TextureHelper.GetValidPixelBound(texture, bound);

                Assert.That(hasValidPixels, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void GetPixelBound_ExtendsValidBoundsToIncludePivot()
        {
            Texture2D texture = new Texture2D(4, 4, TextureFormat.ARGB32, false);

            try
            {
                Color32[] pixels =
                {
                    Color.clear, Color.clear, Color.clear, Color.clear,
                    Color.clear, Color.clear, Color.clear, Color.clear,
                    Color.clear, Color.clear, new Color32(10, 20, 30, 255), Color.clear,
                    Color.clear, Color.clear, Color.clear, Color.clear
                };
                texture.SetPixels32(pixels);
                texture.Apply();

                PixelBound bound = new PixelBound();
                PixelVector pivot = new PixelVector(0, 3);
                bool hasValidPixels = TextureHelper.GetPixelBound(texture, pivot, bound);

                Assert.That(hasValidPixels, Is.True);
                Assert.That(bound.min.x, Is.EqualTo(0));
                Assert.That(bound.min.y, Is.EqualTo(2));
                Assert.That(bound.max.x, Is.EqualTo(2));
                Assert.That(bound.max.y, Is.EqualTo(3));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void GetPixelBound_UsesExtractedTextureBoundWithoutTextureScan()
        {
            ExtractedTexture extractedTexture = new ExtractedTexture(
                Texture2D.whiteTexture,
                new ExtractedPixelBound
                {
                    minX = 2,
                    minY = 1,
                    maxX = 3,
                    maxY = 2
                },
                true);

            PixelBound bound = new PixelBound();
            PixelBound compactBound = new PixelBound();
            PixelVector pivot = new PixelVector(0, 4);

            bool hasValidPixels = TextureHelper.GetPixelBound(extractedTexture, pivot, bound, compactBound);

            Assert.That(hasValidPixels, Is.True);
            Assert.That(compactBound.min.x, Is.EqualTo(2));
            Assert.That(compactBound.min.y, Is.EqualTo(1));
            Assert.That(compactBound.max.x, Is.EqualTo(3));
            Assert.That(compactBound.max.y, Is.EqualTo(2));
            Assert.That(bound.min.x, Is.EqualTo(0));
            Assert.That(bound.min.y, Is.EqualTo(1));
            Assert.That(bound.max.x, Is.EqualTo(3));
            Assert.That(bound.max.y, Is.EqualTo(4));
        }

        [Test]
        public void PackingSizeHelper_RaisesOptimizedMaxSize_WhenSelectedSizeIsTooSmall()
        {
            GameObject studioObject = new GameObject("PackingSizeStudioTest");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();
                studio.packing.method = PackingMethod.Optimized;
                studio.packing.maxAtlasSizeIndex = 0;
                studio.packing.padding = 0;

                Vector2Int[] textureSizes =
                {
                    new Vector2Int(128, 128),
                    new Vector2Int(128, 128)
                };

                bool changed = PackingSizeHelper.ClampPackingSizeIndex(studio, textureSizes);

                Assert.That(changed, Is.True);
                Assert.That(studio.packing.maxAtlasSizeIndex, Is.EqualTo(1));
                Assert.That(studio.atlasSizes[studio.packing.maxAtlasSizeIndex], Is.EqualTo("256"));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
            }
        }

        [Test]
        public void PackingSizeHelper_KeepsOptimizedMaxSize_WhenSelectedSizeIsAlreadyLargeEnough()
        {
            GameObject studioObject = new GameObject("PackingSizeStudioTest");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();
                studio.packing.method = PackingMethod.Optimized;
                studio.packing.maxAtlasSizeIndex = 3;
                studio.packing.padding = 0;

                Vector2Int[] textureSizes =
                {
                    new Vector2Int(128, 128),
                    new Vector2Int(128, 128)
                };

                bool changed = PackingSizeHelper.ClampPackingSizeIndex(studio, textureSizes);

                Assert.That(changed, Is.False);
                Assert.That(studio.packing.maxAtlasSizeIndex, Is.EqualTo(3));
                Assert.That(studio.atlasSizes[studio.packing.maxAtlasSizeIndex], Is.EqualTo("1024"));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
            }
        }

        [Test]
        public void PackingSizeHelper_GetClampedIndex_DoesNotMutateStudioSetting()
        {
            GameObject studioObject = new GameObject("PackingSizeStudioTest");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();
                studio.packing.method = PackingMethod.Optimized;
                studio.packing.maxAtlasSizeIndex = 0;
                studio.packing.padding = 0;

                Vector2Int[] textureSizes =
                {
                    new Vector2Int(128, 128),
                    new Vector2Int(128, 128)
                };

                int clampedIndex = PackingSizeHelper.GetClampedPackingSizeIndex(studio, textureSizes);

                Assert.That(clampedIndex, Is.EqualTo(1));
                Assert.That(studio.packing.maxAtlasSizeIndex, Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
            }
        }

        [Test]
        public void PackingSizeHelper_GetClampedIndex_ReturnsCurrentIndexForNonOptimizedMethod()
        {
            GameObject studioObject = new GameObject("PackingSizeStudioTest");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();
                studio.packing.method = PackingMethod.InOrder;
                studio.packing.maxAtlasSizeIndex = 2;
                studio.packing.padding = 0;

                Vector2Int[] textureSizes =
                {
                    new Vector2Int(128, 128),
                    new Vector2Int(128, 128)
                };

                int clampedIndex = PackingSizeHelper.GetClampedPackingSizeIndex(studio, textureSizes);

                Assert.That(clampedIndex, Is.EqualTo(2));
                Assert.That(studio.packing.maxAtlasSizeIndex, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
            }
        }

        [Test]
        public void PackingSizeHelper_DoesNotLowerInOrderMinSize()
        {
            GameObject studioObject = new GameObject("PackingSizeStudioTest");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();
                studio.packing.method = PackingMethod.InOrder;
                studio.packing.minAtlasSizeIndex = 5;
                studio.packing.padding = 0;

                Vector2Int[] textureSizes =
                {
                    new Vector2Int(128, 128),
                    new Vector2Int(128, 128)
                };

                bool changed = PackingSizeHelper.ClampPackingSizeIndex(studio, textureSizes);

                Assert.That(changed, Is.False);
                Assert.That(studio.packing.minAtlasSizeIndex, Is.EqualTo(5));
                Assert.That(studio.atlasSizes[studio.packing.minAtlasSizeIndex], Is.EqualTo("4096"));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
            }
        }

        [Test]
        public void StudioAtlasSizes_Keeps8192AsValidOption()
        {
            GameObject studioObject = new GameObject("PackingSizeStudioTest");

            try
            {
                Studio studio = studioObject.AddComponent<Studio>();

                Assert.That(studio.atlasSizes, Does.Contain("8192"));
                Assert.That(studio.atlasSizes[6], Is.EqualTo("8192"));
            }
            finally
            {
                Object.DestroyImmediate(studioObject);
            }
        }

        [Test]
        public void ExtractionProfileFormatter_SeparatesReadbackAndPostprocessSteps()
        {
            ExtractionProfileContext context = new ExtractionProfileContext
            {
                scopeLabel = "Selected Animation",
                modelType = "Mesh",
                extractorName = "DefaultExtractor",
                resolutionWidth = 500,
                resolutionHeight = 400,
                requestedModelCount = 1,
                bakedModelCount = 1,
                targetAnimationCount = 1,
                usesSelectedFrames = false,
                frameCount = 10,
                viewCount = 1,
                shadowType = ShadowType.None,
                bakeMode = "EditorBake"
            };
            ExtractionProfileSession session = new ExtractionProfileSession(context);

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 100.0d);
            session.AddMeasurement(ExtractionProfileStep.CameraRender, 10.0d);
            session.AddMeasurement(ExtractionProfileStep.ReadbackTextureCreate, 5.0d);
            session.AddMeasurement(ExtractionProfileStep.ReadPixels, 20.0d);
            session.AddMeasurement(ExtractionProfileStep.ReadbackGetPixels, 15.0d);
            session.AddMeasurement(ExtractionProfileStep.ReadbackGetPixels32, 12.0d);
            session.AddMeasurement(ExtractionProfileStep.PostprocessGetPixels32, 8.0d);
            session.AddMeasurement(ExtractionProfileStep.GetValidPixelBound, 6.0d);
            session.AddMeasurement(ExtractionProfileStep.TextureApply, 4.0d);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("<color=#888888>Context</color>: Selected Animation / Mesh / DefaultExtractor / 500x400"));
            Assert.That(summary, Does.Contain("<color=#888888>Target Models</color>: 1 requested / 1 baked"));
            Assert.That(summary, Does.Contain("<color=#888888>Target Animations</color>: 1"));
            Assert.That(summary, Does.Contain("<color=#888888>Frames per Target</color>: 10 (Full Frame Range)"));
            Assert.That(summary, Does.Contain("<color=#888888>Views per Target</color>: 1"));
            Assert.That(summary, Does.Contain("Texture2D Create"));
            Assert.That(summary, Does.Contain("Texture2D.GetPixels"));
            Assert.That(summary, Does.Contain("Texture2D.GetPixels32"));
            Assert.That(summary, Does.Contain("Postprocess GetPixels32"));
            Assert.That(summary, Does.Contain("<b>Phase Totals</b>:"));
            Assert.That(summary, Does.Contain("<b>Primary Hotspot</b>: Capture / Readback"));

            int extractorIndex = summary.IndexOf("Default Extractor CPU");
            int postprocessReadIndex = summary.IndexOf("Postprocess GetPixels32");
            Assert.That(postprocessReadIndex, Is.GreaterThan(extractorIndex));
        }

        [Test]
        public void ExtractionProfileFormatter_UsesReadableTimeUnits()
        {
            ExtractionProfileContext context = new ExtractionProfileContext
            {
                scopeLabel = "Selected Animation",
                modelType = "Mesh",
                extractorName = "DefaultExtractor",
                resolutionWidth = 500,
                resolutionHeight = 400,
                requestedModelCount = 1,
                bakedModelCount = 1,
                targetAnimationCount = 1,
                usesSelectedFrames = false,
                frameCount = 10,
                viewCount = 1,
                shadowType = ShadowType.None,
                bakeMode = "EditorBake"
            };
            ExtractionProfileSession session = new ExtractionProfileSession(context);

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 59999.96d);
            session.AddMeasurement(ExtractionProfileStep.CameraRender, 999.9d);
            session.AddMeasurement(ExtractionProfileStep.ReadPixels, 999.96d);
            session.AddMeasurement(ExtractionProfileStep.ReadbackGetPixels, 1000.0d);
            session.AddMeasurement(ExtractionProfileStep.TrimTextureCpu, 59999.96d);
            session.AddMeasurement(ExtractionProfileStep.TextureApply, 60000.0d);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("<b>Baking completed: 1.0 m</b>"));
            Assert.That(summary, Does.Match(@"Camera\.Render\.+ 999\.9 ms"));
            Assert.That(summary, Does.Match(@"Texture2D\.ReadPixels\.+ 1\.0 s"));
            Assert.That(summary, Does.Match(@"Texture2D\.GetPixels\.+ 1\.0 s"));
            Assert.That(summary, Does.Match(@"TrimTexture CPU\.+ 1\.0 m"));
            Assert.That(summary, Does.Match(@"Texture Apply\.+ 1\.0 m"));
        }

        [Test]
        public void ExtractionProfileFormatter_FormatsNonMeshAnimationTargetAsNa()
        {
            ExtractionProfileContext context = new ExtractionProfileContext
            {
                scopeLabel = "Selected Model",
                modelType = "Particle",
                extractorName = "ParticleExtractor",
                resolutionWidth = 256,
                resolutionHeight = 256,
                requestedModelCount = 2,
                bakedModelCount = 1,
                targetAnimationCount = -1,
                usesSelectedFrames = true,
                frameCount = 6,
                viewCount = 3,
                shadowType = ShadowType.None,
                bakeMode = "EditorBake"
            };
            ExtractionProfileSession session = new ExtractionProfileSession(context);
            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 10.0d);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("<color=#888888>Target Animations</color>: N/A"));
            Assert.That(summary, Does.Contain("<color=#888888>Target Models</color>: 2 requested / 1 baked"));
            Assert.That(summary, Does.Contain("<color=#888888>Frames per Target</color>: 6 (Selected Frames)"));
        }

        private static ExtractionProfileContext BuildGpuPathContext(GpuMode gpuMode)
        {
            return new ExtractionProfileContext
            {
                scopeLabel = "Selected Animation",
                modelType = "Mesh",
                extractorName = "DefaultExtractor",
                resolutionWidth = 256,
                resolutionHeight = 256,
                requestedModelCount = 1,
                bakedModelCount = 1,
                targetAnimationCount = 1,
                usesSelectedFrames = false,
                frameCount = 10,
                viewCount = 1,
                shadowType = ShadowType.None,
                bakeMode = "EditorBake",
                gpuMode = gpuMode
            };
        }

        [Test]
        public void ExtractionProfileFormatter_ShowsPixelCountAgainstAutoThreshold()
        {
            ExtractionProfileSession session = new ExtractionProfileSession(BuildGpuPathContext(GpuMode.Auto));

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 100.0d);
            session.AddMeasurement(ExtractionProfileStep.DefaultExtractorCpu, 40.0d, 65536);
            session.AddMeasurement(ExtractionProfileStep.DefaultExtractorCpu, 40.0d, 65536);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("GPU=Auto"));
            Assert.That(summary, Does.Contain("[avg 65,536 px/call, Auto GPU > 262,144]"));
        }

        // The gate is exclusive (pixelCount > threshold), so a bake sitting exactly
        // on the threshold runs on CPU; the label has to read that way too.
        [Test]
        public void ExtractionProfileFormatter_LabelsAutoThresholdAsExclusive()
        {
            ExtractionProfileSession session = new ExtractionProfileSession(BuildGpuPathContext(GpuMode.Auto));

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 100.0d);
            session.AddMeasurement(ExtractionProfileStep.DefaultExtractorCpu, 40.0d, (int)GpuPolicy.DEFAULT_MIN_PIXELS);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            GpuMode originalGpuMode = EngineConstants.gpuMode;
            EngineConstants.gpuMode = GpuMode.Auto;
            try
            {
                Assert.That(GpuPolicy.ShouldUseGpu(GpuOp.Default, GpuPolicy.DEFAULT_MIN_PIXELS), Is.False);
            }
            finally
            {
                EngineConstants.gpuMode = originalGpuMode;
            }

            Assert.That(summary, Does.Contain("Default Extractor CPU"));
            Assert.That(summary, Does.Contain("[avg 262,144 px/call, Auto GPU > 262,144]"));
        }

        [Test]
        public void ExtractionProfileFormatter_OmitsAutoThreshold_WhenModeIsNotAuto()
        {
            ExtractionProfileSession session = new ExtractionProfileSession(BuildGpuPathContext(GpuMode.ForceGpu));

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 100.0d);
            session.AddMeasurement(ExtractionProfileStep.OpaqueExtractorGpu, 40.0d, 4194304);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("GPU=Force GPU"));
            Assert.That(summary, Does.Contain("Opaque Extractor GPU"));
            Assert.That(summary, Does.Contain("[avg 4,194,304 px/call]"));
            Assert.That(summary, Does.Not.Contain("Auto GPU >"));
        }

        [Test]
        public void ExtractionProfileFormatter_ShowsBothTrimPaths_WhenCopyAreaVaries()
        {
            ExtractionProfileSession session = new ExtractionProfileSession(BuildGpuPathContext(GpuMode.Auto));

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 100.0d);
            session.AddMeasurement(ExtractionProfileStep.TrimTextureGpu, 10.0d, 8388608);
            session.AddMeasurement(ExtractionProfileStep.TrimTextureCpu, 5.0d, 1024);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("[avg 8,388,608 px/call, Auto GPU > 4,194,304]"));
            Assert.That(summary, Does.Contain("[avg 1,024 px/call, Auto GPU > 4,194,304]"));
        }

        [Test]
        public void ExtractionProfileFormatter_OmitsGateInfo_ForStepsWithoutGpuGate()
        {
            ExtractionProfileSession session = new ExtractionProfileSession(BuildGpuPathContext(GpuMode.Auto));

            session.AddMeasurement(ExtractionProfileStep.BakeTotal, 100.0d);
            session.AddMeasurement(ExtractionProfileStep.ReadPixels, 40.0d, 65536);

            string summary = ExtractionProfileFormatter.FormatSummary(session);

            Assert.That(summary, Does.Contain("Texture2D.ReadPixels"));
            Assert.That(summary, Does.Not.Contain("px/call"));
        }
    }
}
