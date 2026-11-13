using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;

namespace ABS
{
    public abstract class Baker
    {
        protected enum BakingState
        {
            Initialize,
            BeginAnimation,
            BeginView,
            BeginFrame,
            CaptureFrame,
            EndView,
            EndFrame,
            EndAnimation,
            Finalize
        }
        protected StateMachine<BakingState> stateMachine = null;

        protected readonly Model model;
        protected readonly Studio studio;

        protected readonly string sIndex = "";
        protected readonly bool isMultiModel = false;

        protected string parentFolderPath = "";

        public readonly string modelName;

        protected string fileBaseName = "";
        protected string folderPath = "";

        protected int viewIndex = -1;
        protected string viewName;

        protected Frame[] framesForView = null;
        protected int frameIndex = -1;

        protected PixelVector currFramePivot;
        protected PixelBound uniformBound;

        protected PixelVector[] framePivots = null;
        protected Texture2D[] frameMainTextures = null;

        protected List<AnimatorState> animatorStates = null;

        protected Sprite firstSprite;
        protected Material firstMaterial;

        private Texture2D mainAtlasTexture;
        protected Texture2D normalAtlasTexture;
        private Material atlasMaterial;

        protected float frameInterval;
        protected double prevTime = 0.0;

        public bool IsCancelled { get; set; }

        public Baker(Model model, Studio studio, string sIndex, string parentFolderPath)
        {
            this.model = model;
            this.studio = studio;
            this.sIndex = sIndex;
            isMultiModel = sIndex.Length > 0;
            this.parentFolderPath = parentFolderPath;

            modelName = model.nameSuffix.Length > 0 ? model.name + model.nameSuffix : model.name;
            modelName = PathHelper.SanitizeFileName(modelName);

            if (Camera.main.orthographic)
            {
                if (model.hasSpecificCameraValue)
                    Camera.main.orthographicSize = model.cameraOrthoSize;
                else
                    Camera.main.orthographicSize = studio.cam.orthographicSize;
            }
        }

        public bool IsInProgress()
        {
            return stateMachine != null;
        }

        public void UpdateState()
        {
            stateMachine?.Update();
        }

        public virtual void Finish()
        {
            stateMachine = null;
        }

        protected void BuildFolderPathAndCreate(string fileName)
        {
            string folderName = "";

            if (parentFolderPath.Length > 0)
            {
                if (sIndex.Length > 0)
                    folderName += sIndex + "_";
                folderName += fileName;
            }
            else
            {
                int assetRootIndex = studio.dir.exportPath.IndexOf("/Assets/");
                parentFolderPath = studio.dir.exportPath.Substring(assetRootIndex + 1);

                folderName += fileName;
                // Deterministic mode writes to a fixed ".../[Model]/" folder and
                // overwrites in place; the timestamp suffix would defeat that.
                if (!studio.dir.deterministicOutput)
                    folderName += "_" + PathHelper.MakeDateTimeString();
            }

            folderPath = Path.Combine(parentFolderPath, folderName);
            Directory.CreateDirectory(folderPath);
        }

        protected string BuildFileBaseName()
        {
            string fileName = "";
            if (studio.naming.fileNamePrefix.Length > 0)
                fileName += studio.naming.fileNamePrefix;
            fileName += modelName;
            return fileName;
        }

        // Built lazily on the first ownership check and kept for this baker's
        // lifetime — a Baker drives exactly one bake of one model, and the sampling
        // cannot be replaced mid-bake, so the set never goes stale.
        private HashSet<Texture2D> samplingOwnedTextures = null;

        private bool IsSamplingOwned(Texture2D tex)
        {
            if (tex == null || studio.sampling == null)
                return false;

            if (samplingOwnedTextures == null)
            {
                samplingOwnedTextures = new HashSet<Texture2D>();
                AddSamplingTextures(studio.sampling.rawMainTextures);
                AddSamplingTextures(studio.sampling.rawNormalTextures);
                AddSamplingTextures(studio.sampling.trimMainTextures);
            }

            return samplingOwnedTextures.Contains(tex);
        }

        private void AddSamplingTextures(Texture2D[] textures)
        {
            if (textures == null)
                return;
            foreach (Texture2D tex in textures)
            {
                if (tex != null)
                    samplingOwnedTextures.Add(tex);
            }
        }

        // Frees a per-frame/atlas texture the baker produced when it is replaced or
        // no longer needed. Skips saved assets (guarded by TextureHelper) and any
        // texture owned by studio.sampling: RuntimeBaker feeds sampling textures
        // straight into the frame arrays, so destroying them here would corrupt the
        // cached preview / re-bake.
        protected void DestroyFrameTexture(Texture2D tex)
        {
            if (IsSamplingOwned(tex))
                return;
            TextureHelper.DestroyTempTexture(tex);
        }

        // Replaces a temp texture with its post-processed successor, freeing the
        // previous one. Returns the successor so callers can write it back.
        protected Texture2D ReplaceFrameTexture(Texture2D oldTex, Texture2D newTex)
        {
            if (!ReferenceEquals(newTex, oldTex))
                DestroyFrameTexture(oldTex);
            return newTex;
        }

        protected void DestroyFrameTextures(Texture2D[] textures)
        {
            if (textures == null)
                return;
            for (int i = 0; i < textures.Length; ++i)
            {
                DestroyFrameTexture(textures[i]);
                textures[i] = null;
            }
        }

        // ---- View post-processing (pixelation + PostProcessor chain) ----
        // Shared by every baker and every output path. Pixelation is a coordinate
        // pass (downscales textures, divides pivots and, via OnFrameScaledDown, any
        // auxiliary per-frame coordinates); the PostProcessor chain is same-size
        // color work (outline, palette, ...). Runs after trimming/CalcCompactVector
        // and before packing/saving so pixel coordinates match the final textures.

        private List<PostProcessor> postProcessors = null;

        private List<PostProcessor> PostProcessors
        {
            get
            {
                if (postProcessors == null)
                    postProcessors = BuildPostProcessors();
                return postProcessors;
            }
        }

        // Built-in color passes to run, in order. Built once per bake and shared
        // by every baker. Outline runs before palette quantization (#335) so a
        // fixed outline color is itself subject to quantization when enabled.
        protected virtual List<PostProcessor> BuildPostProcessors()
        {
            var passes = new List<PostProcessor>();
            if (studio.postProcessing.outline.on)
                passes.Add(new OutlinePostProcessor(studio.postProcessing.outline.color));
            if (studio.postProcessing.palette.on)
            {
                // Resolve the fixed palette on the editor side (PaletteHelper); the
                // Engine pass only ever sees an opaque Color32[]. An empty/unreadable
                // palette adds no pass (StudioEditor warns through the same helper),
                // so the frames pass through unchanged.
                Color32[] palette = PaletteHelper.Resolve(studio.postProcessing.palette);
                if (palette.Length > 0)
                    passes.Add(new PalettePostProcessor(palette, studio.postProcessing.palette.dither, studio.postProcessing.palette.ditherStrength));
            }
            return passes;
        }

        // Applies pixelation + the color chain to every frame of one view. Used by
        // the uniform-size and packing paths, which remap auxiliary per-frame
        // coordinates (compact bounds, locations) via OnFrameScaledDown.
        protected void ApplyPostProcessingForView(PixelVector[] pivots, Texture2D[] mainTextures, Texture2D[] normalTextures)
        {
            for (int fi = 0; fi < mainTextures.Length; ++fi)
            {
                Texture2D normalTex = normalTextures != null ? normalTextures[fi] : null;
                ApplyPostProcessing(fi, pivots[fi], ref mainTextures[fi], ref normalTex, remapAux: true);
                if (normalTextures != null)
                    normalTextures[fi] = normalTex;
            }
        }

        // Individual (non-packing, non-uniform) output path, with a normal map.
        // No auxiliary-coordinate remap: that path computes its compact vector
        // before pixelation, so there is nothing to divide here.
        protected void ApplyPostProcessingForFrame(PixelVector pivot, ref Texture2D mainTex, ref Texture2D normalTex)
        {
            ApplyPostProcessing(frameIndex: 0, pivot, ref mainTex, ref normalTex, remapAux: false);
        }

        // Individual output path for bakers without normal maps (e.g. ParticleBaker).
        protected void ApplyPostProcessingForFrame(PixelVector pivot, ref Texture2D mainTex)
        {
            Texture2D noNormalTex = null;
            ApplyPostProcessingForFrame(pivot, ref mainTex, ref noNormalTex);
        }

        private void ApplyPostProcessing(int frameIndex, PixelVector pivot, ref Texture2D mainTex, ref Texture2D normalTex, bool remapAux)
        {
            int scale = studio.postProcessing.pixelation.GetActiveScale();
            if (scale > 1)
            {
                mainTex = ReplaceFrameTexture(mainTex, TextureHelper.ScaleTexturePoint(mainTex, scale));
                if (studio.CanMakeNormalMap() && normalTex != null)
                    normalTex = ReplaceFrameTexture(normalTex, TextureHelper.ScaleTexturePoint(normalTex, scale));

                pivot.Divide(scale);

                if (remapAux)
                    OnFrameScaledDown(frameIndex, scale);
            }

            // Chain applies to the color (main) texture only. A pass may return the
            // same instance (in-place mutation) or a new one; ReplaceFrameTexture
            // skips the destroy when the reference is unchanged, so both are safe.
            foreach (PostProcessor pass in PostProcessors)
                mainTex = ReplaceFrameTexture(mainTex, pass.Process(mainTex));
        }

        // Hook for bakers to remap auxiliary per-frame coordinates when pixelation
        // downscales a frame by `scale`. Default: nothing. MeshBaker overrides it to
        // divide its compact-collider bounds and location positions.
        protected virtual void OnFrameScaledDown(int frameIndex, int scale) { }

        protected void TrimToUniformSize(PixelVector[] pivots, Texture2D[] mainTextures, Texture2D[] normalTextures = null)
        {
            try
            {
                Debug.Assert(studio.triming.ShouldUnifySize());

                using (ExtractionProfiler.Measure(ExtractionProfileStep.PostprocessTotal))
                {
                    for (int i = 0; i < mainTextures.Length; ++i)
                    {
                        pivots[i].SubtractWithMargin(uniformBound.min, studio.triming.margin);

                        mainTextures[i] = ReplaceFrameTexture(mainTextures[i],
                            TextureHelper.TrimTexture(mainTextures[i], uniformBound, studio.triming.margin, EngineConstants.CLEAR_COLOR32));
                        if (studio.CanMakeNormalMap() && normalTextures != null)
                        {
                            normalTextures[i] = ReplaceFrameTexture(normalTextures[i],
                                TextureHelper.TrimTexture(normalTextures[i], uniformBound, studio.triming.margin,
                                    EngineConstants.NORMALMAP_COLOR32, true));
                        }
                    }
                }
            }
            catch (Exception)
            {
                throw;
            }
        }

        protected void BakeIndividually_Group(PixelVector[] pivots, string subName, Texture2D[] mainTextures, Texture2D[] normalTextures = null)
        {
            try
            {
                for (int i = 0; i < mainTextures.Length; i++)
                {
                    Texture2D normalTex = normalTextures != null ? normalTextures[i] : null;

                    string mtrlFullName = BakeIndividuallyWithNormal(ref mainTextures[i], ref normalTex, pivots[i], subName, i);

                    if (normalTextures != null)
                        normalTextures[i] = normalTex;

                    CreateMaterial(mtrlFullName, mainTextures[i], normalTex);
                }
            }
            catch (Exception)
            {
                throw;
            }
        }

        // Zero-pads a frame/slice index for use in a file or sprite name. In
        // deterministic mode the width is a fixed constant so names stay stable
        // across rebakes even when the frame count changes; otherwise the legacy
        // count-derived width is used (unchanged behavior for timestamp mode).
        private string PadIndexName(string value, int count)
        {
            int width = studio.dir.deterministicOutput
                ? EditorConstants.DETERMINISTIC_SPRITE_INDEX_PAD_WIDTH
                : (count - 1).ToString().Length;
            return value.PadLeft(width, '0');
        }

        protected string BakeIndividually(ref Texture2D tex, PixelVector pivot, string subName, int frame, bool isNormalMap = false)
        {
            try
            {
                string detailName = PadIndexName(frame.ToString(), framesForView.Length);
                return BakeIndividuallyReal(ref tex, pivot, subName, detailName, isNormalMap, out _);
            }
            catch (Exception)
            {
                throw;
            }
        }

        // Saves one frame's main texture plus its normal map, and wires the normal map
        // as the sprite's secondary texture when that output is enabled. Every
        // individual-output call site goes through here so the save order and the
        // wiring stay in one place; callers keep their own material/cleanup steps.
        protected string BakeIndividuallyWithNormal(ref Texture2D mainTex, ref Texture2D normalTex, PixelVector pivot,
            string subName, int frame)
        {
            string detailName = PadIndexName(frame.ToString(), framesForView.Length);
            return BakeIndividuallyWithNormalReal(ref mainTex, ref normalTex, pivot, subName, detailName);
        }

        protected string BakeIndividuallyWithNormalReal(ref Texture2D mainTex, ref Texture2D normalTex, PixelVector pivot,
            string subName, string detailName)
        {
            try
            {
                string mtrlFullName = BakeIndividuallyReal(ref mainTex, pivot, subName, detailName, false, out string mainFilePath);

                if (studio.CanMakeNormalMap() && normalTex != null)
                {
                    BakeIndividuallyReal(ref normalTex, pivot, subName, detailName, true, out _);

                    if (studio.ShouldBindNormalMapAsSecondaryTexture())
                        SpriteMetadataWriter.BindSecondaryNormalMap(mainFilePath, normalTex);
                }

                return mtrlFullName;
            }
            catch (Exception)
            {
                throw;
            }
        }

        protected string BakeIndividuallyReal(ref Texture2D tex, PixelVector pivot, string subName, string detailName,
            bool isNormalMap, out string filePath)
        {
            try
            {
                string fileFullName = fileBaseName;
                if (subName.Length > 0)
                    fileFullName += "_" + subName;
                if (detailName.Length > 0)
                    fileFullName += "_" + detailName;
                if (isNormalMap)
                    fileFullName += "_normal";

                filePath = TextureHelper.SaveTexture(folderPath, fileFullName, tex);

                AssetDatabase.ImportAsset(filePath);

                TextureImporter textureImporter = (TextureImporter)AssetImporter.GetAtPath(filePath);
                if (textureImporter != null)
                {
                    string sprtName = "";
                    if (studio.naming.useModelPrefixForSprite)
                        sprtName += modelName + "_";
                    sprtName += "0";

                    // WriteSingle persists + reimports synchronously, so the sprite exists
                    // for the LoadAssetAtPath below and downstream material/prefab use.
                    SpriteMetadataWriter.WriteSingle(textureImporter, sprtName, tex, pivot, isNormalMap);

                    // The secondary-texture wiring stores an asset reference, so it needs
                    // the imported normal map rather than the in-memory temp.
                    if (studio.output.makeMaterial || studio.output.makePrefab
                        || studio.ShouldBindNormalMapAsSecondaryTexture())
                    {
                        // The in-memory texture is now saved as an asset; swap the ref to
                        // the imported asset and free the temp so it does not linger.
                        tex = ReplaceFrameTexture(tex, LoadTextureAssetAtPath(filePath));
                    }
                }

                if (firstSprite == null)
                    firstSprite = AssetDatabase.LoadAssetAtPath<Sprite>(filePath);

                return fileFullName;
            }
            catch (Exception)
            {
                throw;
            }
        }

        protected Sprite[] BakeWithPacking(PixelVector[] pivots, string subName, Texture2D[] mainTextures, Texture2D[] normalTextures = null)
        {
            try
            {
                string[] spriteNames = new string[mainTextures.Length];
                for (int i = 0; i < mainTextures.Length; ++i)
                    spriteNames[i] = i.ToString();
                return BakeWithPacking(pivots, subName, spriteNames, mainTextures, normalTextures);
            }
            catch (Exception)
            {
                throw;
            }
        }

        protected Sprite[] BakeWithPacking(PixelVector[] pivots, string subName, string[] spriteNames, Texture2D[] mainTextures,
            Texture2D[] normalTextures = null)
        {
            Debug.Assert(mainTextures.Length == pivots.Length);
            Debug.Assert(mainTextures.Length == spriteNames.Length);

            try
            {
                int atlasLength = 64;
                int optimizedAtlasSizeIndex = 0;
                if (studio.packing.method == PackingMethod.Optimized)
                {
                    optimizedAtlasSizeIndex = PackingSizeHelper.GetClampedPackingSizeIndex(studio, mainTextures);
                    if (!int.TryParse(studio.atlasSizes[optimizedAtlasSizeIndex], out atlasLength))
                        atlasLength = 4096;
                }
                else if (studio.packing.method == PackingMethod.InOrder)
                {
                    if (!int.TryParse(studio.atlasSizes[studio.packing.minAtlasSizeIndex], out atlasLength))
                        atlasLength = 256;
                }

                Rect[] textureRects = null;

                if (studio.packing.method == PackingMethod.Optimized)
                {
                    textureRects = PackOptimizedTextures(mainTextures, optimizedAtlasSizeIndex, ref atlasLength);

                    if (studio.CanMakeNormalMap() && normalTextures != null)
                    {
                        normalAtlasTexture = new Texture2D(atlasLength, atlasLength, TextureFormat.ARGB32, false);
                        normalAtlasTexture.PackTextures(normalTextures, studio.packing.padding, atlasLength);

                        Color32[] normapMapPixels = normalAtlasTexture.GetPixels32();
                        Color32[] basePixels = Enumerable.Repeat(EngineConstants.NORMALMAP_COLOR32, normapMapPixels.Length).ToArray();
                        for (int i = 0; i < basePixels.Length; i++)
                        {
                            Color32 pixel = normapMapPixels[i];
                            if (pixel.a > 0)
                                basePixels[i] = pixel;
                        }

                        int normalAtlasWidth = normalAtlasTexture.width;
                        int normalAtlasHeight = normalAtlasTexture.height;
                        DestroyFrameTexture(normalAtlasTexture); // free the first packed atlas before replacing it
                        normalAtlasTexture = new Texture2D(normalAtlasWidth, normalAtlasHeight, TextureFormat.ARGB32, false);
                        normalAtlasTexture.SetPixels32(basePixels);
                        normalAtlasTexture.Apply();
                    }
                }
                else if (studio.packing.method == PackingMethod.InOrder)
                {
                    MakeAtlasInOrder(mainTextures, ref mainAtlasTexture, ref atlasLength, ref textureRects, EngineConstants.CLEAR_COLOR32);
                    if (studio.CanMakeNormalMap() && normalTextures != null)
                        MakeAtlasInOrder(normalTextures, ref normalAtlasTexture, ref atlasLength, ref textureRects, EngineConstants.NORMALMAP_COLOR32);
                }
                else if (studio.packing.method == PackingMethod.ByColumn)
                {
                    MakeAtlasByColumnOrder(mainTextures, ref mainAtlasTexture, ref atlasLength, ref textureRects, EngineConstants.CLEAR_COLOR32, studio.packing.columnCount);
                    if (studio.CanMakeNormalMap() && normalTextures != null)
                        MakeAtlasByColumnOrder(normalTextures, ref normalAtlasTexture, ref atlasLength, ref textureRects, EngineConstants.NORMALMAP_COLOR32, studio.packing.columnCount);
                }
                else if (studio.packing.method == PackingMethod.ByRow)
                {
                    MakeAtlasByRowOrder(mainTextures, ref mainAtlasTexture, ref atlasLength, ref textureRects, EngineConstants.CLEAR_COLOR32, studio.packing.rowCount);
                    if (studio.CanMakeNormalMap() && normalTextures != null)
                        MakeAtlasByRowOrder(normalTextures, ref normalAtlasTexture, ref atlasLength, ref textureRects, EngineConstants.NORMALMAP_COLOR32, studio.packing.rowCount);
                }

                string fileFullName = fileBaseName;
                if (subName.Length > 0)
                    fileFullName += "_" + subName;

                string modelAtlasFilePath = SaveAtlasAndSetMetaData(fileFullName, ref mainAtlasTexture, atlasLength, textureRects,
                    mainTextures, pivots, spriteNames);

                if (studio.CanMakeNormalMap() && normalAtlasTexture != null)
                {
                    SaveAtlasAndSetMetaData(fileFullName, ref normalAtlasTexture, atlasLength, textureRects, normalTextures, pivots,
                        spriteNames, true);

                    if (studio.ShouldBindNormalMapAsSecondaryTexture())
                        SpriteMetadataWriter.BindSecondaryNormalMap(modelAtlasFilePath, normalAtlasTexture);
                }

                Sprite[] modelSprites = AssetDatabase.LoadAllAssetsAtPath(modelAtlasFilePath).OfType<Sprite>().ToArray();
                if (firstSprite == null)
                    firstSprite = modelSprites[0];

                atlasMaterial = CreateMaterial(fileFullName, mainAtlasTexture, normalAtlasTexture);

                return modelSprites;
            }
            catch (Exception)
            {
                throw;
            }
        }

        private Rect[] PackOptimizedTextures(Texture2D[] textures, int atlasSizeIndex, ref int atlasLength)
        {
            Rect[] textureRects = null;

            while (true)
            {
                Texture2D candidateAtlasTexture = new Texture2D(atlasLength, atlasLength, TextureFormat.ARGB32, false);
                textureRects = candidateAtlasTexture.PackTextures(textures, studio.packing.padding, atlasLength);

                if (CanUsePackedRects(textureRects, textures, candidateAtlasTexture))
                {
                    mainAtlasTexture = candidateAtlasTexture;
                    break;
                }

                if (!TrySelectLargerMaxAtlasSize(ref atlasSizeIndex, ref atlasLength))
                {
                    UnityEngine.Object.DestroyImmediate(candidateAtlasTexture);
                    throw new InvalidOperationException("Packed sprite rects are smaller than source textures. Use a larger Max Size to avoid overlapping sprites.");
                }

                UnityEngine.Object.DestroyImmediate(candidateAtlasTexture);
            }

            if (atlasSizeIndex > studio.packing.maxAtlasSizeIndex)
            {
                Debug.LogWarning(string.Format(
                    "Textures do not fit in the Max Size setting, so a {0}x{0} atlas was used for this bake only.", atlasLength));
            }

            for (int i = 0; i < textureRects.Length; i++)
            {
                Texture2D tex = textures[i];
                float newX = textureRects[i].x * mainAtlasTexture.width;
                float newY = textureRects[i].y * mainAtlasTexture.height;
                textureRects[i] = new Rect(newX, newY, (float)tex.width, (float)tex.height);
            }

            return textureRects;
        }

        private bool CanUsePackedRects(Rect[] textureRects, Texture2D[] textures, Texture2D atlasTexture)
        {
            if (textureRects == null || textureRects.Length != textures.Length || atlasTexture == null)
                return false;

            for (int i = 0; i < textureRects.Length; i++)
            {
                Texture2D texture = textures[i];
                if (texture == null)
                    continue;

                float packedWidth = textureRects[i].width * atlasTexture.width;
                float packedHeight = textureRects[i].height * atlasTexture.height;
                if (packedWidth + 0.5f < texture.width || packedHeight + 0.5f < texture.height)
                    return false;
            }

            return true;
        }

        private bool TrySelectLargerMaxAtlasSize(ref int atlasSizeIndex, ref int atlasLength)
        {
            if (studio.atlasSizes == null || atlasSizeIndex >= studio.atlasSizes.Length - 1)
                return false;

            atlasSizeIndex++;
            int parsedLength;
            if (int.TryParse(studio.atlasSizes[atlasSizeIndex], out parsedLength))
                atlasLength = parsedLength;
            else
                atlasLength *= 2;

            return true;
        }

        protected Material CreateMaterial(string fileName, Texture2D mainTex, Texture2D normalTex)
        {
            Material outputMaterial = null;

            if (studio.output.makeMaterial)
            {
                if (studio.output.material != null)
                {
                    outputMaterial = new Material(studio.output.material);

                    if (studio.output.materialBuilder != null)
                        studio.output.materialBuilder.BindTextures(outputMaterial, mainTex, normalTex);
                    else
                        BindDefaultTextures(outputMaterial, mainTex, normalTex);
                }
                else
                {
                    Shader shader;
                    if (normalTex != null)
                        shader = Shader.Find("Legacy Shaders/Transparent/Bumped Diffuse");
                    else
                        shader = Shader.Find("Standard");

                    if (shader != null)
                    {
                        outputMaterial = new Material(shader);
                        BindDefaultTextures(outputMaterial, mainTex, normalTex);
                    }
                }

                if (outputMaterial != null)
                {
                    AssetDatabase.CreateAsset(outputMaterial, folderPath + "/" + fileName + ".mat");

                    if (firstMaterial == null)
                        firstMaterial = outputMaterial;
                }
            }

            return outputMaterial;
        }

        private static void BindDefaultTextures(Material material, Texture2D mainTex, Texture2D normalTex)
        {
            if (material == null)
                return;

            // Built-in uses _MainTex while URP/Lit exposes Base Map as _BaseMap.
            if (mainTex != null)
            {
                if (material.HasProperty("_BaseMap"))
                    material.SetTexture("_BaseMap", mainTex);

                if (material.HasProperty("_MainTex"))
                    material.SetTexture("_MainTex", mainTex);
            }

            if (material.HasProperty("_BumpMap"))
            {
                material.SetTexture("_BumpMap", normalTex);

                if (normalTex != null)
                {
                    material.EnableKeyword("_NORMALMAP");
                }
                else
                {
                    material.DisableKeyword("_NORMALMAP");
                }
            }
        }

        private void MakeAtlasInOrder(Texture2D[] textures, ref Texture2D atlasTexture, ref int atlasLength, ref Rect[] textureRects, Color32 defaultColor)
        {
            int maxSpriteWidth = int.MinValue;
            int maxSpriteHeight = int.MinValue;
            foreach (Texture2D tex in textures)
            {
                maxSpriteWidth = Mathf.Max(tex.width, maxSpriteWidth);
                maxSpriteHeight = Mathf.Max(tex.height, maxSpriteHeight);
            }

            while (atlasLength < maxSpriteWidth || atlasLength < maxSpriteHeight)
                atlasLength *= 2;

            int atlasWidth = atlasLength;
            int atlasHeight = atlasLength;

            while (true)
            {
                atlasTexture = new Texture2D(atlasWidth, atlasHeight, TextureFormat.ARGB32, false);
                Color32[] atlasPixels = Enumerable.Repeat(defaultColor, atlasWidth * atlasHeight).ToArray();

                textureRects = new Rect[textures.Length];
                int originY = atlasHeight - maxSpriteHeight;

                bool toMultiply = false;

                int atlasRectIndex = 0;
                int currX = 0, currY = originY;
                foreach (Texture2D tex in textures)
                {
                    if (currX + tex.width > atlasWidth)
                    {
                        if (currY - maxSpriteHeight < 0)
                        {
                            toMultiply = true;
                            break;
                        }
                        currX = 0;
                        currY -= (maxSpriteHeight + studio.packing.padding);
                    }
                    WriteSpriteToAtlas(tex, atlasPixels, currX, currY, atlasTexture.width);
                    textureRects[atlasRectIndex++] = new Rect(currX, currY, tex.width, tex.height);
                    currX += tex.width + studio.packing.padding;
                }

                if (toMultiply)
                {
                    if (atlasWidth == atlasHeight)
                        atlasWidth *= 2;
                    else // atlasWidth > atlasHeight
                        atlasHeight *= 2;

                    int maxAtlasLength = GetMaxAtlasLength();
                    if (Mathf.Max(atlasWidth, atlasHeight) > maxAtlasLength)
                    {
                        Debug.Log("Output sprite sheet size is bigger than " + maxAtlasLength + " X " + maxAtlasLength);
                        return;
                    }
                }
                else
                {
                    atlasLength = atlasWidth;
                    atlasTexture.SetPixels32(atlasPixels);
                    atlasTexture.Apply();
                    break;
                }
            }
        }

        private int GetMaxAtlasLength()
        {
            int maxAtlasLength = 4096;
            if (studio.atlasSizes == null)
                return maxAtlasLength;

            for (int i = 0; i < studio.atlasSizes.Length; i++)
            {
                int atlasLength;
                if (int.TryParse(studio.atlasSizes[i], out atlasLength))
                    maxAtlasLength = Mathf.Max(maxAtlasLength, atlasLength);
            }

            return maxAtlasLength;
        }

        private void MakeAtlasByColumnOrder(Texture2D[] textures, ref Texture2D atlasTexture, ref int atlasLength, ref Rect[] textureRects, Color32 defaultColor, int columnCount)
        {
            int maxSpriteWidth = textures.Max(tex => tex.width);
            int maxSpriteHeight = textures.Max(tex => tex.height);
            int totalSprites = textures.Length;
            if (columnCount < 1)
                columnCount = 1;
            int rowCount = Mathf.CeilToInt((float)totalSprites / columnCount);

            int atlasWidth = columnCount * maxSpriteWidth + (columnCount - 1) * studio.packing.padding;
            int atlasHeight = rowCount * maxSpriteHeight + (rowCount - 1) * studio.packing.padding;
            atlasLength = Mathf.Max(atlasWidth, atlasHeight);

            atlasTexture = new Texture2D(atlasWidth, atlasHeight, TextureFormat.ARGB32, false);
            Color32[] atlasPixels = Enumerable.Repeat(defaultColor, atlasWidth * atlasHeight).ToArray();

            textureRects = new Rect[totalSprites];
            for (int i = 0; i < totalSprites; i++)
            {
                int col = i % columnCount;
                int row = i / columnCount;
                int x = col * (maxSpriteWidth + studio.packing.padding);
                int y = atlasHeight - (row + 1) * maxSpriteHeight - row * studio.packing.padding;

                WriteSpriteToAtlas(textures[i], atlasPixels, x, y, atlasWidth);
                textureRects[i] = new Rect(x, y, textures[i].width, textures[i].height);
            }

            atlasTexture.SetPixels32(atlasPixels);
            atlasTexture.Apply();
        }

        private void MakeAtlasByRowOrder(Texture2D[] textures, ref Texture2D atlasTexture, ref int atlasLength, ref Rect[] textureRects, Color32 defaultColor, int rowCount)
        {
            int maxSpriteWidth = textures.Max(tex => tex.width);
            int maxSpriteHeight = textures.Max(tex => tex.height);
            int totalSprites = textures.Length;
            if (rowCount < 1)
                rowCount = 1;
            int columnCount = Mathf.CeilToInt((float)totalSprites / rowCount);

            int atlasWidth = columnCount * maxSpriteWidth + (columnCount - 1) * studio.packing.padding;
            int atlasHeight = rowCount * maxSpriteHeight + (rowCount - 1) * studio.packing.padding;
            atlasLength = Mathf.Max(atlasWidth, atlasHeight);

            atlasTexture = new Texture2D(atlasWidth, atlasHeight, TextureFormat.ARGB32, false);
            Color32[] atlasPixels = Enumerable.Repeat(defaultColor, atlasWidth * atlasHeight).ToArray();

            textureRects = new Rect[totalSprites];
            for (int i = 0; i < totalSprites; i++)
            {
                int row = i % rowCount;
                int col = i / rowCount;
                int x = col * (maxSpriteWidth + studio.packing.padding);
                int y = atlasHeight - (row + 1) * maxSpriteHeight - row * studio.packing.padding;

                WriteSpriteToAtlas(textures[i], atlasPixels, x, y, atlasWidth);
                textureRects[i] = new Rect(x, y, textures[i].width, textures[i].height);
            }

            atlasTexture.SetPixels32(atlasPixels);
            atlasTexture.Apply();
        }

        private void WriteSpriteToAtlas(Texture2D spriteTex, Color32[] atlasPixels, int atlasStartX, int atlasStartY, int atlasWidth)
        {
            Color32[] spritePixels = spriteTex.GetPixels32();

            for (int i = 0; i < spriteTex.width * spriteTex.height; ++i)
            {
                int x = i % spriteTex.width;
                int y = i / spriteTex.width;
                int atlasIndex = (atlasStartY + y) * atlasWidth + (atlasStartX + x);
                if (atlasIndex < atlasPixels.Length)
                    atlasPixels[atlasIndex] = spritePixels[i];
            }
        }

        private string SaveAtlasAndSetMetaData(string fileName, ref Texture2D atlasTexture, int atlasLength, Rect[] textureRects,
            Texture2D[] textures, PixelVector[] pivots, string[] spriteNames, bool isNormalMap = false)
        {
            if (isNormalMap)
                fileName += "_normal";

            string filePath = TextureHelper.SaveTexture(folderPath, fileName, atlasTexture);
            AssetDatabase.ImportAsset(filePath);

            TextureImporter textureImporter = (TextureImporter)AssetImporter.GetAtPath(filePath);
            if (textureImporter != null)
            {
                string[] fullSpriteNames = new string[textures.Length];
                for (int i = 0; i < textures.Length; i++)
                {
                    string sprtName = "";
                    if (studio.naming.useModelPrefixForSprite)
                        sprtName += modelName + "_";

                    // Slice names must stay byte-identical across rebakes so Unity
                    // preserves each slice's fileID; fixed-width padding in
                    // deterministic mode keeps them stable as frame count changes.
                    string numberStr = PadIndexName(spriteNames[i], spriteNames.Length);
                    sprtName += numberStr;
                    fullSpriteNames[i] = sprtName;
                }

                // WriteAtlas persists + reimports synchronously, so the sliced sprite
                // sub-assets already exist for the LoadAllAssetsAtPath read in the caller.
                SpriteMetadataWriter.WriteAtlas(textureImporter, fullSpriteNames, textureRects, textures, pivots, atlasLength,
                    isNormalMap);

                // The in-memory atlas is saved; swap to the imported asset and free the temp.
                atlasTexture = ReplaceFrameTexture(atlasTexture, LoadTextureAssetAtPath(filePath));
            }

            return filePath;
        }

        private static Texture2D LoadTextureAssetAtPath(string filePath)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(filePath);
            if (texture != null)
                return texture;

            return AssetDatabase.LoadAllAssetsAtPath(filePath).OfType<Texture2D>().FirstOrDefault();
        }

        protected const string ANGLE_PARAM_NAME = "angle";

        protected void AddParameterIfNotExist(AnimatorController controller, string paramName, AnimatorControllerParameterType paramType = AnimatorControllerParameterType.Trigger)
        {
            if (!HasParameter(controller, paramName, paramType))
                controller.AddParameter(paramName, paramType);
        }

        protected bool HasParameter(AnimatorController controller, string paramName, AnimatorControllerParameterType paramType = AnimatorControllerParameterType.Trigger)
        {
            foreach (AnimatorControllerParameter param in controller.parameters)
            {
                if (param.name == paramName && param.type == paramType)
                    return true;
            }
            return false;
        }

        protected AnimatorState GetOrCreateState(AnimatorStateMachine stateMachine, string stateName)
        {
            AnimatorState state = FindState(stateMachine, stateName);
            if (state == null)
                state = stateMachine.AddState(stateName);
            return state;
        }

        protected AnimatorState FindState(AnimatorStateMachine stateMachine, string stateName)
        {
            foreach (ChildAnimatorState childState in stateMachine.states)
            {
                if (PathHelper.SanitizeFileName(childState.state.name) == PathHelper.SanitizeFileName(stateName))
                    return childState.state;
            }
            return null;
        }

        protected void AddDirectionTransitionA2BIfNotExist(AnimatorState stateA, AnimatorState stateB, int angle)
        {
            AnimatorStateTransition transition = FindTransitionA2B(stateA, stateB);
            if (transition == null)
                transition = stateA.AddTransition(stateB);
            RemoveAllAndAddCondition(transition, ANGLE_PARAM_NAME, AnimatorConditionMode.Equals, angle);
        }

        protected AnimatorStateTransition FindTransitionA2B(AnimatorState stateA, AnimatorState stateB)
        {
            foreach (AnimatorStateTransition transition in stateA.transitions)
            {
                if (transition.destinationState == stateB)
                    return transition;
            }
            return null;
        }

        protected void RemoveAllAndAddCondition(AnimatorTransitionBase transition, string paramName, AnimatorConditionMode mode, float threshold)
        {
            foreach (AnimatorCondition condition in transition.conditions)
            {
                if (condition.parameter == paramName)
                    transition.RemoveCondition(condition);
            }
            transition.AddCondition(mode, threshold, paramName);
        }

        protected void EnsureDefaultState(AnimatorStateMachine stateMachine, AnimatorState fallbackState = null)
        {
            if (stateMachine == null)
                return;

            if (stateMachine.defaultState != null)
                return;

            if (fallbackState != null)
            {
                stateMachine.defaultState = fallbackState;
                return;
            }

            if (stateMachine.states.Length > 0)
                stateMachine.defaultState = stateMachine.states[0].state;
        }

        protected void SaveAnimatorController(AnimatorController controller)
        {
            if (controller == null)
                return;

            EditorUtility.SetDirty(controller);
            foreach (AnimatorControllerLayer layer in controller.layers)
            {
                if (layer.stateMachine != null)
                    EditorUtility.SetDirty(layer.stateMachine);
            }

            AssetDatabase.SaveAssetIfDirty(controller);

            string controllerPath = AssetDatabase.GetAssetPath(controller);
            if (!string.IsNullOrEmpty(controllerPath))
                AssetDatabase.ImportAsset(controllerPath);
        }

        protected AnimationClip MakeAnimationClipsForView(bool isLooping, Sprite[] sprites, string viewName)
        {
            // Particle Match Original Speed: keyframe times use capture interval (duration / numOfFrames)
            // directly so int frameRate rounding cannot desync playback from the captured timeline.
            float keyframeInterval = studio.output.GetAnimationKeyframeInterval(model, studio.filming.numOfFrames);
            float clipFrameRate = studio.output.GetAnimationClipFrameRate(model, studio.filming.numOfFrames);

            AnimationClip animClip = new AnimationClip
            {
                frameRate = clipFrameRate
            };

            if (isLooping)
            {
                AnimationClipSettings animClipSettings = AnimationUtility.GetAnimationClipSettings(animClip);
                animClipSettings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(animClip, animClipSettings);
            }

            //----- sprite curve binding -----
            EditorCurveBinding spriteCurveBinding = PrefabBuilder.GetSpriteCurveBinding();

            // Particle Match Original Speed: keyframes use each captured frame's absolute time so
            // sparse Frame Selector picks keep the original timeline (Unity holds the first
            // keyframe's sprite before its time). Mesh Frame.time is clip time, not playback time,
            // so the frameRate/frameInterval path keeps index-based times.
            bool useCapturedFrameTimes = studio.output.ShouldMatchOriginalSpeed(model)
                && framesForView != null && framesForView.Length == sprites.Length;

            ObjectReferenceKeyframe[] spriteKeyFrames = new ObjectReferenceKeyframe[sprites.Length];
            for (int i = 0; i < sprites.Length; i++)
            {
                spriteKeyFrames[i] = new ObjectReferenceKeyframe();
                spriteKeyFrames[i].time = useCapturedFrameTimes ? framesForView[i].time : i * keyframeInterval;
                spriteKeyFrames[i].value = sprites[i];
            }

            AnimationUtility.SetObjectReferenceCurve(animClip, spriteCurveBinding, spriteKeyFrames);
            //-----------------------------------

            //----- material curve binding ------
            if (atlasMaterial != null)
            {
                EditorCurveBinding mtrlCurveBinding = PrefabBuilder.GetMaterialCurveBinding();

                ObjectReferenceKeyframe[] mtrlKeyFrames = new ObjectReferenceKeyframe[1];
                mtrlKeyFrames[0] = new ObjectReferenceKeyframe
                {
                    time = 0,
                    value = atlasMaterial
                };

                AnimationUtility.SetObjectReferenceCurve(animClip, mtrlCurveBinding, mtrlKeyFrames);
            }

            string clipFilePath = Path.Combine(folderPath, fileBaseName);
            if (viewName.Length > 0)
                clipFilePath += "_" + viewName;
            clipFilePath += ".anim";

            AssetDatabase.CreateAsset(animClip, clipFilePath);

            if (animatorStates != null && studio.view.checkedSubViews.Count == animatorStates.Count)
            {
                for (int i = 0; i < studio.view.checkedSubViews.Count; ++i)
                {
                    if (studio.view.checkedSubViews[i].name == viewName)
                    {
                        animatorStates[i].motion = animClip;
                        break;
                    }
                }
            }

            return animClip;
        }

        protected void SaveAsPrefab(GameObject obj, string prefabName)
        {
            obj.SetActive(true);

            string prefabPath = folderPath + "/" + prefabName + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(obj, prefabPath);
            UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
