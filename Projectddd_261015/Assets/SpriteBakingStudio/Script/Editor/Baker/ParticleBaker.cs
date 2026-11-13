using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;

namespace ABS
{
	public class ParticleBaker : Baker
    {
        private readonly ParticleModel particleModel = null;

        private AnimatorController outputController;

        private Projectile projectile;

        private int simulatedFrameIndex;

        private int playStartFrameCount;
        private int lastSimulationStep;

        private float captureDeltaTimeBackup;
        private bool captureDeltaTimeModified;

        public ParticleBaker(Model model, Studio studio, string sIndex, string parentFolderPath)
            : base(model, studio, sIndex, parentFolderPath)
        {
            particleModel = model as ParticleModel;

            stateMachine = new StateMachine<BakingState>();
            stateMachine.AddState(BakingState.Initialize, OnInitialize);
            stateMachine.AddState(BakingState.BeginView, OnBeginView);
            stateMachine.AddState(BakingState.BeginFrame, OnBeginFrame);
            stateMachine.AddState(BakingState.CaptureFrame, OnCaptureFrame);
            stateMachine.AddState(BakingState.EndFrame, OnEndFrame);
            stateMachine.AddState(BakingState.EndView, OnEndView);
            stateMachine.AddState(BakingState.Finalize, OnFinalize);

            stateMachine.ChangeState(BakingState.Initialize);
        }

        public void OnInitialize()
        {
            try
            {
                if (studio.view.rotationType == RotationType.Model)
                    CameraHelper.LocateMainCameraToModel(model, studio);

                frameInterval = particleModel.duration / studio.filming.numOfFrames;

                if (EditorApplication.isPlaying)
                {
                    // fix the game-time step so the live simulation stays deterministic
                    // no matter how long ReadPixels stalls the editor (#362)
                    captureDeltaTimeBackup = Time.captureDeltaTime;
                    Time.captureDeltaTime = frameInterval;
                    captureDeltaTimeModified = true;
                }

                if (!isMultiModel && studio.sampling != null)
                {
                    List<Frame> selectedFrames = studio.sampling.selectedFrames;
                    Debug.Assert(selectedFrames.Count > 0);
                    framesForView = new Frame[selectedFrames.Count];
                    selectedFrames.CopyTo(framesForView);
                }
                else
                {
                    framesForView = new Frame[studio.filming.numOfFrames];
                    for (int i = 0; i < framesForView.Length; ++i)
                        framesForView[i] = new Frame(i, frameInterval * i);
                }

                fileBaseName = BuildFileBaseName();
                BuildFolderPathAndCreate(modelName);

                if (studio.packing.on && studio.output.makeAnimatorController)
                    BuildAnimatorController();

                viewIndex = 0;

                stateMachine.ChangeState(BakingState.BeginView);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        public void OnBeginView()
        {
            try
            {
                studio.extraction.com.Setup(framesForView.Length);

                if (EditorApplication.isPlaying)
                {
                    particleModel.StopAndPlay();
                    playStartFrameCount = Time.frameCount;
                    lastSimulationStep = 0;
                }

                if (EditorApplication.isPlaying && particleModel.isProjectile)
                {
                    projectile = particleModel.gameObject.AddComponent<Projectile>();
                    projectile.MovingVector = particleModel.projectileVector;
                }

                if (studio.triming.ShouldUnifySize())
                    uniformBound = new PixelBound();

                frameMainTextures = new Texture2D[framesForView.Length];

                if (studio.packing.on || studio.triming.ShouldUnifySize())
                    framePivots = new PixelVector[framesForView.Length];

                studio.view.checkedSubViews[viewIndex].func(model);
                viewName = studio.view.checkedSubViews[viewIndex].name;

                Vector3 screenPivotPos = Camera.main.WorldToScreenPoint(model.GetPivotPosition());
                currFramePivot = new PixelVector(screenPivotPos);

                frameIndex = 0;
                simulatedFrameIndex = -1;

                if (EditorApplication.isPlaying)
                {
                    // capture renders the camera on the spot, and the t=0 state (step 0,
                    // matching Edit Mode's Simulate(0)) exists only during this tick —
                    // the first player update moves the simulation to one interval
                    // before CaptureFrame ever runs
                    if (framesForView[0].index == 0)
                    {
                        using (ExtractionProfiler.Measure(ExtractionProfileStep.CaptureTotal))
                            CapturingHelper.ReadAndKeepRawPixelsManagingShadow(model, studio);
                        frameIndex = 1;
                    }

                    // every player frame advances the simulation by exactly one capture
                    // interval, so the remaining captures must not spend ticks on the
                    // BeginFrame/EndFrame states — loop inside CaptureFrame instead
                    if (frameIndex >= framesForView.Length)
                        stateMachine.ChangeState(BakingState.EndView);
                    else
                        stateMachine.ChangeState(BakingState.CaptureFrame);
                }
                else
                {
                    stateMachine.ChangeState(BakingState.BeginFrame);
                }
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
                UpdateProgressAndCheckCancel();

                SimulateSelectedFrame();

                stateMachine.ChangeState(BakingState.CaptureFrame);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        private void UpdateProgressAndCheckCancel()
        {
            int shownCurrFrameIndex = frameIndex + 1;
            float progress = (float)(viewIndex * framesForView.Length + shownCurrFrameIndex) / (studio.view.checkedSubViews.Count * framesForView.Length);

            if (studio.view.checkedSubViews.Count == 0)
                IsCancelled = EditorUtility.DisplayCancelableProgressBar("Progress...", "Frame: " + shownCurrFrameIndex + " (" + ((int)(progress * 100f)) + "%)", progress);
            else
                IsCancelled = EditorUtility.DisplayCancelableProgressBar("Progress...", "View: " + viewName + " | Frame: " + shownCurrFrameIndex + " (" + ((int)(progress * 100f)) + "%)", progress);

            if (IsCancelled)
                throw new Exception("Cancelled");
        }

        private void SimulateSelectedFrame()
        {
            int targetFrameIndex = framesForView[frameIndex].index;
            if (simulatedFrameIndex < 0 || targetFrameIndex < simulatedFrameIndex)
            {
                particleModel.Simulate(true, studio.filming.numOfFrames);
                simulatedFrameIndex = 0;
            }

            while (simulatedFrameIndex < targetFrameIndex)
            {
                particleModel.Simulate(false, studio.filming.numOfFrames);
                simulatedFrameIndex++;
            }
        }

        public void OnCaptureFrame()
        {
            try
            {
                if (EditorApplication.isPlaying)
                {
                    UpdateProgressAndCheckCancel();

                    int simulationStep = Time.frameCount - playStartFrameCount;
                    if (simulationStep == lastSimulationStep)
                        return; // the editor ticked again before the player rendered a new frame
                    lastSimulationStep = simulationStep;

                    // the simulation undergoes one fixed-step update per player frame
                    // since StopAndPlay, so at step k the scene holds the state at
                    // time k * captureDeltaTime — frame index i is due at step i,
                    // on the same i * dt timeline as Edit Mode and Frame.time
                    int targetStep = framesForView[frameIndex].index;
                    if (simulationStep < targetStep)
                        return;

                    if (simulationStep > targetStep)
                        Debug.LogWarning("ABS: a player frame passed without a baker tick; frame " + framesForView[frameIndex].index + " is captured " + (simulationStep - targetStep) + " step(s) late.");

                    using (ExtractionProfiler.Measure(ExtractionProfileStep.CaptureTotal))
                        CapturingHelper.ReadAndKeepRawPixelsManagingShadow(model, studio);

                    frameIndex++;

                    if (frameIndex >= framesForView.Length)
                        stateMachine.ChangeState(BakingState.EndView);
                    return;
                }

                using (ExtractionProfiler.Measure(ExtractionProfileStep.CaptureTotal))
                    CapturingHelper.ReadAndKeepRawPixelsManagingShadow(model, studio);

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
                frameIndex++;

                if (frameIndex < framesForView.Length)
                    stateMachine.ChangeState(BakingState.BeginFrame);
                else
                    stateMachine.ChangeState(BakingState.EndView);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        public void OnEndView()
        {
            try
            {
                for (int fi = 0; fi < framesForView.Length; ++fi)
                {
                    ExtractedTexture extractedTexture;
                    using (ExtractionProfiler.Measure(ExtractionProfileStep.ExtractTotal))
                        extractedTexture = CapturingHelper.ExtractValidPixelsForMain_OneFrame(fi, studio);

                    Texture2D tex = extractedTexture.texture;

                    PixelVector pivot = new PixelVector(currFramePivot);

                    using (ExtractionProfiler.Measure(ExtractionProfileStep.PostprocessTotal))
                    {
                        PixelBound bound = new PixelBound();
                        if (!TextureHelper.GetPixelBound(extractedTexture, currFramePivot, bound))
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
                                tex = ReplaceFrameTexture(tex,
                                    TextureHelper.TrimTexture(tex, bound, studio.triming.margin, EngineConstants.CLEAR_COLOR32));

                                frameMainTextures[fi] = tex;
                            }
                        }

                    }

                    if (studio.packing.on || studio.triming.ShouldUnifySize())
                    {
                        framePivots[fi] = pivot;
                        frameMainTextures[fi] = tex;
                    }
                    else // !studio.packing.on && !studio.trim.isUniformSize
                    {
                        ApplyPostProcessingForFrame(pivot, ref tex);
                        BakeIndividually(ref tex, pivot, viewName, fi);
                        DestroyFrameTexture(tex); // no-op if it was reloaded as an asset
                    }
                }

                if (!studio.packing.on && studio.triming.ShouldUnifySize())
                {
                    TrimToUniformSize(framePivots, frameMainTextures);
                    ApplyPostProcessingForView(framePivots, frameMainTextures, null);
                    BakeIndividually_Group(framePivots, viewName, frameMainTextures);
                }
                else if (studio.packing.on)
                {
                    Sprite[] sprites = null;
                    if (studio.triming.ShouldUnifySize())
                        TrimToUniformSize(framePivots, frameMainTextures);

                    ApplyPostProcessingForView(framePivots, frameMainTextures, null);

                    sprites = BakeWithPacking(framePivots, viewName, frameMainTextures);

                    if (studio.output.makeAnimationClip)
                        MakeAnimationClipsForView(particleModel.isLooping, sprites, viewName);
                }

                DestroyFrameTextures(frameMainTextures);

                studio.extraction.com.Clear();

                if (EditorApplication.isPlaying && particleModel.isProjectile)
                    GameObject.Destroy(projectile);

                viewIndex++;

                if (viewIndex < studio.view.checkedSubViews.Count)
                    stateMachine.ChangeState(BakingState.BeginView);
                else
                    stateMachine.ChangeState(BakingState.Finalize);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        // every cancel/exception path converges here, so the fixed time step
        // cannot leak into Play Mode after a failed or aborted bake
        public override void Finish()
        {
            if (captureDeltaTimeModified)
            {
                Time.captureDeltaTime = captureDeltaTimeBackup;
                captureDeltaTimeModified = false;
            }

            base.Finish();
        }

        public void OnFinalize()
        {
            try
            {
                stateMachine = null;

                if (studio.output.ShouldMakePrefab())
                {
                    GameObject obj = PrefabUtility.InstantiatePrefab(studio.output.prefab) as GameObject;
                    if (obj != null)
                    {
                        PrefabBuilder builder = studio.output.prefabBuilder;
                        SaveAnimatorController(outputController);
                        if (outputController != null)
                            builder.BindController(obj, outputController);
                        if (firstSprite != null)
                            builder.BindFirstSprite(obj, firstSprite);
                        if (firstMaterial != null)
                            builder.BindFirstMaterial(obj, firstMaterial);

                        SaveAsPrefab(obj, fileBaseName);
                    }
                }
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

        private void BuildAnimatorController()
        {
            animatorStates = null;

            string filePath = Path.Combine(folderPath, particleModel.name + ".controller");
            outputController = AnimatorController.CreateAnimatorControllerAtPath(filePath);

            AnimatorStateMachine stateMachine = outputController.layers[0].stateMachine;

            AddParameterIfNotExist(outputController, ANGLE_PARAM_NAME, AnimatorControllerParameterType.Int);

            animatorStates = new List<AnimatorState>();
            foreach (SubView subView in studio.view.checkedSubViews)
            {
                AnimatorState state = GetOrCreateState(stateMachine, subView.name);
                animatorStates.Add(state);
            }

            if (animatorStates.Count > 0)
                EnsureDefaultState(stateMachine, animatorStates[0]);

            for (int ai = 0; ai < animatorStates.Count; ++ai)
            {
                for (int bi = 0; bi < animatorStates.Count; ++bi)
                {
                    if (ai == bi)
                        continue;

                    AddDirectionTransitionA2BIfNotExist(animatorStates[ai], animatorStates[bi], studio.view.checkedSubViews[bi].angle);
                }
            }
        }
    }
}
