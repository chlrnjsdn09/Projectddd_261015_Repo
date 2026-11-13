using System;
using UnityEngine;
using UnityEditor;

namespace ABS
{
    public abstract class Sampler
    {
        private readonly Model model = null;
        protected readonly Studio studio = null;

        public CompletionCallback completion;

        public enum SamplingState
        {
            Initialize = 0,
            BeginFrame,
            CaptureFrame,
            EndFrame,
            Finalize
        }
        private StateMachine<SamplingState> stateMachine;

        protected float frameInterval;
        protected int frameIndex = 0;

        private ScreenPixelPoint[] capturedFramePivots = null;

        private double prevTime = 0.0;

        private int playStartFrameCount;
        private int lastSimulationStep;

        private float captureDeltaTimeBackup;
        private bool captureDeltaTimeModified;

        public bool IsCancelled { get; set; }

        public Sampler(Model model, Studio studio)
        {
            this.model = model;
            this.studio = studio;
        }

        public void SampleFrames(CompletionCallback completion)
        {
            this.completion = completion;

            EditorApplication.update -= UpdateState;
            EditorApplication.update += UpdateState;

            stateMachine = new StateMachine<SamplingState>();
            stateMachine.AddState(SamplingState.Initialize, OnInitialize);
            stateMachine.AddState(SamplingState.BeginFrame, OnBeginFrame);
            stateMachine.AddState(SamplingState.CaptureFrame, OnCaptureFrame);
            stateMachine.AddState(SamplingState.EndFrame, OnEndFrame);
            stateMachine.AddState(SamplingState.Finalize, OnFinalize);

            stateMachine.ChangeState(SamplingState.Initialize);
        }

        public void UpdateState()
        {
            stateMachine?.Update();
        }

        public void OnInitialize()
        {
            try
            {
                studio.extraction.com.Setup(studio.filming.numOfFrames);

                Initialize_More();

                frameIndex = 0;
                capturedFramePivots = new ScreenPixelPoint[studio.filming.numOfFrames];

                if (EditorApplication.isPlaying)
                {
                    frameInterval = GetFrameInterval();

                    // fix the game-time step so the live simulation stays deterministic
                    // no matter how long ReadPixels stalls the editor (#362)
                    captureDeltaTimeBackup = Time.captureDeltaTime;
                    Time.captureDeltaTime = frameInterval;
                    captureDeltaTimeModified = true;

                    StopAndPlayModel();
                    playStartFrameCount = Time.frameCount;
                    lastSimulationStep = 0;

                    // capture renders the camera on the spot, and the t=0 state (step 0)
                    // exists only during this tick — the first player update moves the
                    // simulation to one interval before CaptureFrame ever runs
                    CapturePlayModeFrame();
                    frameIndex = 1;

                    // every player frame advances the simulation by exactly one capture
                    // interval, so the remaining captures must not spend ticks on the
                    // BeginFrame/EndFrame states — loop inside CaptureFrame instead
                    if (frameIndex >= studio.filming.numOfFrames)
                        stateMachine.ChangeState(SamplingState.Finalize);
                    else
                        stateMachine.ChangeState(SamplingState.CaptureFrame);
                }
                else
                {
                    stateMachine.ChangeState(SamplingState.BeginFrame);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        protected virtual void Initialize_More() { }

        protected abstract void StopAndPlayModel();

        protected abstract float GetFrameInterval();

        // Edit Mode only — the Play Mode path loops inside CaptureFrame
        public void OnBeginFrame()
		{
            try
            {
                UpdateProgressAndCheckCancel();

                SimulateModel();

                stateMachine.ChangeState(SamplingState.CaptureFrame);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        private void UpdateProgressAndCheckCancel()
        {
            int shownCurrFrameNumber = frameIndex + 1;
            float progress = (float)shownCurrFrameNumber / studio.filming.numOfFrames;

            IsCancelled = EditorUtility.DisplayCancelableProgressBar("Sampling...", "Frame: " + shownCurrFrameNumber + " (" + ((int)(progress * 100f)) + "%)", progress);
            if (IsCancelled)
                throw new Exception("Cancelled");
        }

        protected abstract void SimulateModel();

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
                    // since StopAndPlayModel, so at step k the scene holds the state at
                    // time k * captureDeltaTime — frame i is due at step i, on the same
                    // i * dt timeline as the bakers (#372) and Sampling.frameTimes
                    if (simulationStep < frameIndex)
                        return;

                    if (simulationStep > frameIndex)
                        Debug.LogWarning("ABS: a player frame passed without a sampler tick; frame " + frameIndex + " is captured " + (simulationStep - frameIndex) + " step(s) late.");

                    CapturePlayModeFrame();

                    frameIndex++;

                    if (frameIndex >= studio.filming.numOfFrames)
                        stateMachine.ChangeState(SamplingState.Finalize);
                    return;
                }

                // Editor Mode
                double deltaTime = EditorApplication.timeSinceStartup - prevTime;
                if (deltaTime < studio.filming.delay)
                    return;
                prevTime = EditorApplication.timeSinceStartup;

                RecordPivotAndCapture();

                stateMachine.ChangeState(SamplingState.EndFrame);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        private void CapturePlayModeFrame()
        {
            // In Editor Mode the customizer runs inside SimulateModel(). In Play Mode the
            // Animator drives the pose, so it has to run here instead: right before the
            // capture, because the Animator overwrites the pose on every player frame.
            CustomizeFrameBeforeCapture();

            RecordPivotAndCapture();
        }

        private void RecordPivotAndCapture()
        {
            Camera mainCamera = Camera.main;
            if (mainCamera == null)
                throw new InvalidOperationException("Main Camera is not available. Sampling requires a camera tagged as MainCamera.");

            capturedFramePivots[frameIndex] = new ScreenPixelPoint(
                mainCamera.WorldToScreenPoint(model.GetPivotPosition()));

            OnCaptureFrame_();
        }

        protected abstract void OnCaptureFrame_();

        protected virtual void CustomizeFrameBeforeCapture() { }

        public void OnEndFrame()
        {
            try
            {
                frameIndex++;

                if (frameIndex < studio.filming.numOfFrames)
                    stateMachine.ChangeState(SamplingState.BeginFrame);
                else
                    stateMachine.ChangeState(SamplingState.Finalize);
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

                int numOfFrames = studio.filming.numOfFrames;
                studio.sampling?.Destroy(); // free the previous sampling's textures before replacing it
                studio.sampling = new Sampling(numOfFrames);

                CreateSampling_More(numOfFrames);

                PixelBound uniformBound = new PixelBound();

                for (int fi = 0; fi < numOfFrames; ++fi)
                {
                    ExtractedTexture extractedTexture = CapturingHelper.ExtractValidPixelsForMain_OneFrame(fi, studio);
                    Texture2D tex = extractedTexture.texture;
                    studio.sampling.rawMainTextures[fi] = tex;
                    studio.sampling.rawMainBounds[fi] = extractedTexture.validBound.Copy();
                    studio.sampling.rawMainHasValidPixels[fi] = extractedTexture.hasValidPixels;
                    studio.sampling.rawMainPivots[fi] = capturedFramePivots[fi];
                    ExtractValidPixels_More(fi);

                    PixelVector pivot = new PixelVector(capturedFramePivots[fi].x, capturedFramePivots[fi].y);
                    PixelBound bound = new PixelBound();
                    if (!TextureHelper.GetPixelBound(extractedTexture, pivot, bound))
                    {
                        bound.min.x = pivot.x - 1;
                        bound.max.x = pivot.x + 1;
                        bound.min.y = pivot.y - 1;
                        bound.max.y = pivot.y + 1;
                    }

                    TextureHelper.ExpandBound(bound, uniformBound);
                }

                const int MIN_LENGTH = 200;

                for (int fi = 0; fi < numOfFrames; ++fi)
                {
                    Texture2D rawTex = studio.sampling.rawMainTextures[fi];
                    Texture2D trimTex = TextureHelper.TrimTexture(rawTex, uniformBound, 5, EngineConstants.CLEAR_COLOR32);

                    if (trimTex.width >= trimTex.height && trimTex.width > MIN_LENGTH)
                    {
                        float ratio = (float)trimTex.height / (float)trimTex.width;
                        int newTrimWidth = MIN_LENGTH;
                        int newTrimHeight = Mathf.RoundToInt(newTrimWidth * ratio);
                        Texture2D scaledTex = TextureHelper.ScaleTexture(trimTex, newTrimWidth, newTrimHeight);
                        TextureHelper.DestroyTempTexture(trimTex); // drop the intermediate trim
                        trimTex = scaledTex;
                    }
                    else if (trimTex.width < trimTex.height && trimTex.height > MIN_LENGTH)
                    {
                        float ratio = (float)trimTex.width / (float)trimTex.height;
                        int newTrimHeight = MIN_LENGTH;
                        int newTrimWidth = Mathf.RoundToInt(newTrimHeight * ratio);
                        Texture2D scaledTex = TextureHelper.ScaleTexture(trimTex, newTrimWidth, newTrimHeight);
                        TextureHelper.DestroyTempTexture(trimTex); // drop the intermediate trim
                        trimTex = scaledTex;
                    }

                    studio.sampling.trimMainTextures[fi] = trimTex;

                    float frameTime = 0;
                    if (EditorApplication.isPlaying)
                        frameTime = frameInterval * fi;
                    else // Editor Mode
                        frameTime = GetFrameTime(fi);
                    studio.sampling.frameTimes[fi] = frameTime;
                    studio.sampling.selectedFrames.Add(new Frame(fi, frameTime));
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

        protected virtual void CreateSampling_More(int numOfFrames) { }

        protected virtual void ExtractValidPixels_More(int frameIndex) { }

        protected virtual float GetFrameTime(int fi) { return 0; }

        public void Finish()
        {
            // every cancel/exception path converges here, so the fixed time step
            // cannot leak into Play Mode after a failed or aborted sampling
            if (captureDeltaTimeModified)
            {
                Time.captureDeltaTime = captureDeltaTimeBackup;
                captureDeltaTimeModified = false;
            }

            stateMachine = null;

            EditorApplication.update -= UpdateState;

            EditorUtility.ClearProgressBar();

            studio.extraction.com.Clear();

            Finish_More();

            completion();
        }

        protected virtual void Finish_More() { }
    }
}
