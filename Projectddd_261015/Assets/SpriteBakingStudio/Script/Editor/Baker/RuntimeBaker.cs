using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace ABS
{
    public class RuntimeBaker : Baker
    {
        private readonly List<Frame> selectedFrames;

        private int idxOfSelFrames = -1;

        private Texture2D[] frameNormalTextures = null;

        public RuntimeBaker(Model model, Studio studio, string parentFolderPath)
            : base(model, studio, "", parentFolderPath)
        {
            selectedFrames = studio.sampling.selectedFrames;

            stateMachine = new StateMachine<BakingState>();
            stateMachine.AddState(BakingState.Initialize, OnInitialize);
            stateMachine.AddState(BakingState.BeginFrame, OnBeginFrame);
            stateMachine.AddState(BakingState.EndFrame, OnEndFrame);
            stateMachine.AddState(BakingState.Finalize, OnFinalize);

            stateMachine.ChangeState(BakingState.Initialize);
        }

        public void OnInitialize()
        {
            try
            {
                if (studio.triming.ShouldUnifySize())
                    uniformBound = new PixelBound();

                frameMainTextures = new Texture2D[selectedFrames.Count];
                if (studio.CanMakeNormalMap())
                {
                    frameNormalTextures = new Texture2D[selectedFrames.Count];
                    CapturingHelper.SetupNormalPixelsLists();
                }

                if (studio.packing.on || studio.triming.ShouldUnifySize())
                    framePivots = new PixelVector[selectedFrames.Count];

                framesForView = selectedFrames.ToArray();

                idxOfSelFrames = 0;

                fileBaseName = BuildFileBaseName();
                BuildFolderPathAndCreate(modelName);

                stateMachine.ChangeState(BakingState.BeginFrame);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        public void OnBeginFrame()
        {
            try
            {
                int numOfSelFrames = idxOfSelFrames + 1;
                float progress = (float)numOfSelFrames / (float)selectedFrames.Count;
                int frameIndex = selectedFrames[idxOfSelFrames].index;
                int frameNumber = frameIndex + 1;
                IsCancelled = EditorUtility.DisplayCancelableProgressBar("Baking...", "Frame: " + frameNumber + " (" + ((int)(progress * 100f)) + "%)", progress);

                if (IsCancelled)
                    throw new Exception("Cancelled");

                ScreenPixelPoint storedPivot = studio.sampling.rawMainPivots[frameIndex];
                currFramePivot = new PixelVector(storedPivot.x, storedPivot.y);

                Texture2D mainTex = studio.sampling.rawMainTextures[frameIndex];
                Texture2D normalTex = null;
                // Particle sampling never fills rawNormalTextures; skip rather than NRE
                // when Make Normal Map is still enabled from a prior mesh selection.
                if (studio.CanMakeNormalMap() && studio.sampling.rawNormalTextures != null)
                    normalTex = studio.sampling.rawNormalTextures[frameIndex];

                PixelVector pivot = new PixelVector(currFramePivot);

                using (ExtractionProfiler.Measure(ExtractionProfileStep.PostprocessTotal))
                {
                    PixelBound bound = new PixelBound();
                    PixelBound compactBound = new PixelBound();
                    ExtractedTexture extractedTexture = new ExtractedTexture(
                        mainTex,
                        studio.sampling.rawMainBounds[frameIndex],
                        studio.sampling.rawMainHasValidPixels[frameIndex]);
                    if (!TextureHelper.GetPixelBound(extractedTexture, currFramePivot, bound, compactBound))
                    {
                        bound.min.x = currFramePivot.x - 1;
                        bound.max.x = currFramePivot.x + 1;
                        bound.min.y = currFramePivot.y - 1;
                        bound.max.y = currFramePivot.y + 1;
                    }

                    if (studio.triming.on)
                    {
                        if (studio.triming.unifySize)
                        {
                            TextureHelper.ExpandBound(bound, uniformBound);
                        }
                        else
                        {
                            pivot.SubtractWithMargin(bound.min, studio.triming.margin);
                            // the trim inputs are sampling-owned here; ReplaceFrameTexture skips them
                            mainTex = ReplaceFrameTexture(mainTex,
                                TextureHelper.TrimTexture(mainTex, bound, studio.triming.margin, EngineConstants.CLEAR_COLOR32));
                            if (studio.CanMakeNormalMap() && normalTex != null)
                                normalTex = ReplaceFrameTexture(normalTex,
                                    TextureHelper.TrimTexture(normalTex, bound, studio.triming.margin, EngineConstants.NORMALMAP_COLOR32));
                        }
                    }

                }

                if (studio.packing.on || studio.triming.ShouldUnifySize())
                {
                    frameMainTextures[idxOfSelFrames] = mainTex;
                    if (studio.CanMakeNormalMap())
                        frameNormalTextures[idxOfSelFrames] = normalTex;
                    framePivots[idxOfSelFrames] = pivot;
                }
                else // !studio.packing.on && !studio.trim.IsOnUniformSize()
                {
                    ApplyPostProcessingForFrame(pivot, ref mainTex, ref normalTex);

                    string mtrlFullName = BakeIndividuallyWithNormal(ref mainTex, ref normalTex, pivot,
                        studio.appliedSubViewName, idxOfSelFrames);

                    CreateMaterial(mtrlFullName, mainTex, normalTex);

                    // no-ops for reloaded assets and sampling-owned textures (trimming off)
                    DestroyFrameTexture(mainTex);
                    DestroyFrameTexture(normalTex);
                }

                stateMachine.ChangeState(BakingState.EndFrame);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        public void OnEndFrame()
        {
            try
            {
                idxOfSelFrames++;

                if (idxOfSelFrames < selectedFrames.Count)
                    stateMachine.ChangeState(BakingState.BeginFrame);
                else
                    stateMachine.ChangeState(BakingState.Finalize);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        public void OnFinalize()
        {
            try
            {
                stateMachine = null;

                if (!studio.packing.on && studio.triming.ShouldUnifySize())
                {
                    TrimToUniformSize(framePivots, frameMainTextures, frameNormalTextures);
                    ApplyPostProcessingForView(framePivots, frameMainTextures, frameNormalTextures);

                    for (int i = 0; i < selectedFrames.Count; i++)
                    {
                        int frameIndex = selectedFrames[i].index;

                        Texture2D frameNormalTex = frameNormalTextures != null ? frameNormalTextures[i] : null;

                        BakeIndividuallyWithNormal(ref frameMainTextures[i], ref frameNormalTex, framePivots[i],
                            studio.appliedSubViewName, frameIndex);

                        if (frameNormalTextures != null)
                            frameNormalTextures[i] = frameNormalTex;
                    }
                }
                else if (studio.packing.on)
                {
                    if (studio.triming.ShouldUnifySize())
                        TrimToUniformSize(framePivots, frameMainTextures, frameNormalTextures);

                    ApplyPostProcessingForView(framePivots, frameMainTextures, frameNormalTextures);

                    Sprite[] sprites = BakeWithPacking(framePivots, studio.appliedSubViewName, frameMainTextures, frameNormalTextures);

                    if (studio.output.makeAnimationClip)
                        MakeAnimationClipsForView(true, sprites, studio.appliedSubViewName);
                }

                // Free any per-frame temps the baker produced. Sampling-owned raw
                // textures (used when trimming is off) are skipped by DestroyFrameTexture.
                DestroyFrameTextures(frameMainTextures);
                DestroyFrameTextures(frameNormalTextures);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                Finish();
            }
        }
    }
}
