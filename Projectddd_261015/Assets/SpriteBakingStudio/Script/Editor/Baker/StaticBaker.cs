using System;
using UnityEngine;
using UnityEditor;

namespace ABS
{
	public class StaticBaker : Baker
    {
        private readonly MeshModel meshModel = null;

        private class BakingData
        {
            public string name;
            public PixelVector pivot;
            public Texture2D mainTex;
            public Texture2D normalTex;

            public BakingData(string name, PixelVector pivot, Texture2D mainTex, Texture2D normalTex = null)
            {
                this.name = name;
                this.pivot = pivot;
                this.mainTex = mainTex;
                this.normalTex = normalTex;
            }
        }

        private BakingData[] bakingDataList = null;

        public StaticBaker(Model model, Studio studio, string sIndex, string parentFolderPath)
            : base(model, studio, sIndex, parentFolderPath)
        {
            meshModel = model as MeshModel;

            stateMachine = new StateMachine<BakingState>();
            stateMachine.AddState(BakingState.Initialize, OnInitialize);
            stateMachine.AddState(BakingState.BeginView, OnBeginView);
            stateMachine.AddState(BakingState.CaptureFrame, OnCaptureFrame);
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

                ShadowHelper.LocateShadowToModel(model, studio);

                if (studio.shadow.type == ShadowType.Simple)
                {
                    ShadowHelper.ScaleSimpleShadow(model, studio);
                }
                else if (studio.shadow.type == ShadowType.TopDown)
                {
                    Camera camera;
                    GameObject fieldObj;
                    ShadowHelper.GetCameraAndFieldObject(studio.shadow.obj, out camera, out fieldObj);

                    CameraHelper.RotateCameraToModel(camera.transform, model);
                    ShadowHelper.ScaleShadowField(camera, fieldObj);
                }
                else if (studio.shadow.type == ShadowType.Matte)
                {
                    ShadowHelper.ScaleMatteField(meshModel, studio.shadow.obj, studio.lit);
                }

                if (studio.packing.on || studio.triming.ShouldUnifySize())
                    bakingDataList = new BakingData[studio.view.checkedSubViews.Count];

                if (studio.triming.ShouldUnifySize())
                    uniformBound = new PixelBound();

                fileBaseName = BuildFileBaseName();
                BuildFolderPathAndCreate(modelName);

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
                int viewIndexForProgress = viewIndex + 1;
                float progress = (float)viewIndexForProgress / (float)studio.view.checkedSubViews.Count;

                if (studio.view.checkedSubViews.Count == 0)
                    IsCancelled = EditorUtility.DisplayCancelableProgressBar("Progress...", " (" + ((int)(progress * 100f)) + "%)", progress);
                else
                    IsCancelled = EditorUtility.DisplayCancelableProgressBar("Progress...", "View: " + viewIndexForProgress + " (" + ((int)(progress * 100f)) + "%)", progress);

                if (IsCancelled)
                    throw new Exception("Cancelled");

                studio.view.checkedSubViews[viewIndex].func(model);
                viewName = studio.view.checkedSubViews[viewIndex].name;

                Vector3 screenPivotPos = Camera.main.WorldToScreenPoint(model.GetPivotPosition());
                currFramePivot = new PixelVector(screenPivotPos);

                stateMachine.ChangeState(BakingState.CaptureFrame);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Finish();
            }
        }

        public void OnCaptureFrame()
        {
            try
            {
                if (!EditorApplication.isPlaying)
                {
                    double deltaTime = EditorApplication.timeSinceStartup - prevTime;
                    if (deltaTime < studio.filming.delay)
                        return;
                    prevTime = EditorApplication.timeSinceStartup;
                }

                ExtractedTexture extractedTexture;
                Texture2D normalTex = null;
                using (ExtractionProfiler.Measure(ExtractionProfileStep.CaptureTotal))
                {
                    extractedTexture = CapturingHelper.CapturePixelsManagingShadow(model, studio);

                    if (studio.CanMakeNormalMap())
                    {
                        float rotX = studio.view.slopeAngle;
                        float rotY = studio.view.rotationType == RotationType.Camera ? studio.view.checkedSubViews[viewIndex].angle : 0;
                        normalTex = CapturingHelper.CapturePixelsForNormal(model, rotX, rotY, studio.shadow.obj);
                    }
                }

                Texture2D mainTex = extractedTexture.texture;

                PixelVector pivot = new PixelVector(currFramePivot);
                string viewName = studio.view.checkedSubViews[viewIndex].name;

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

                            mainTex = ReplaceFrameTexture(mainTex,
                                TextureHelper.TrimTexture(mainTex, bound, studio.triming.margin, EngineConstants.CLEAR_COLOR32));
                            if (studio.CanMakeNormalMap())
                                normalTex = ReplaceFrameTexture(normalTex,
                                    TextureHelper.TrimTexture(normalTex, bound, studio.triming.margin, EngineConstants.NORMALMAP_COLOR32, true));
                        }
                    }

                }

                if (studio.packing.on || studio.triming.ShouldUnifySize())
                {
                    bakingDataList[viewIndex] = new BakingData(viewName, pivot, mainTex, normalTex);
                }
                else // !studio.packing.on && !studio.trim.IsOnUniformSize()
                {
                    ApplyPostProcessingForFrame(pivot, ref mainTex, ref normalTex);

                    string mtrlFullName = BakeIndividuallyWithNormalReal(ref mainTex, ref normalTex, pivot, viewName, "");
                    CreateMaterial(mtrlFullName, mainTex, normalTex);

                    // no-ops if they were reloaded as assets
                    DestroyFrameTexture(mainTex);
                    DestroyFrameTexture(normalTex);
                }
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

        public void OnFinalize()
        {
            try
            {
                stateMachine = null;

                if (studio.triming.ShouldUnifySize())
                    TrimToUniformSizeAll();

                if (!studio.packing.on && studio.triming.ShouldUnifySize())
                {
                    foreach (BakingData data in bakingDataList)
                    {
                        ApplyPostProcessingForFrame(data.pivot, ref data.mainTex, ref data.normalTex);

                        string mtrlFullName = BakeIndividuallyWithNormalReal(ref data.mainTex, ref data.normalTex,
                            data.pivot, data.name, "");
                        CreateMaterial(mtrlFullName, data.mainTex, data.normalTex);

                        // no-ops if they were reloaded as assets
                        DestroyFrameTexture(data.mainTex);
                        DestroyFrameTexture(data.normalTex);
                    }
                }
                else if (studio.packing.on)
                {
                    PixelVector[] pivots = new PixelVector[bakingDataList.Length];
                    string[] spriteNames = new string[bakingDataList.Length];
                    Texture2D[] mainTextures = new Texture2D[bakingDataList.Length];

                    Texture2D[] normalTextures = null;
                    if (studio.CanMakeNormalMap())
                        normalTextures = new Texture2D[bakingDataList.Length];

                    for (int i = 0; i < bakingDataList.Length; ++i)
                    {
                        BakingData bakingData = bakingDataList[i];
                        pivots[i] = bakingData.pivot;
                        spriteNames[i] = bakingData.name;
                        mainTextures[i] = bakingData.mainTex;
                        if (studio.CanMakeNormalMap())
                            normalTextures[i] = bakingData.normalTex;
                    }

                    ApplyPostProcessingForView(pivots, mainTextures, normalTextures);

                    BakeWithPacking(pivots, "", spriteNames, mainTextures, normalTextures);

                    // Sources are packed into the atlas; free the in-memory view textures.
                    DestroyFrameTextures(mainTextures);
                    DestroyFrameTextures(normalTextures);
                }

                if (studio.output.ShouldMakePrefab())
                {
                    GameObject obj = PrefabUtility.InstantiatePrefab(studio.output.prefab) as GameObject;
                    if (obj != null)
                    {
                        PrefabBuilder builder = studio.output.prefabBuilder;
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

        private void TrimToUniformSizeAll()
        {
            try
            {
                using (ExtractionProfiler.Measure(ExtractionProfileStep.PostprocessTotal))
                {
                    for (int i = 0; i < bakingDataList.Length; ++i)
                    {
                        BakingData bakingData = bakingDataList[i];

                        bakingData.pivot.SubtractWithMargin(uniformBound.min, studio.triming.margin);

                        bakingData.mainTex = ReplaceFrameTexture(bakingData.mainTex,
                            TextureHelper.TrimTexture(bakingData.mainTex,
                                uniformBound, studio.triming.margin, EngineConstants.CLEAR_COLOR32));
                        if (studio.CanMakeNormalMap())
                        {
                            bakingData.normalTex = ReplaceFrameTexture(bakingData.normalTex,
                                TextureHelper.TrimTexture(bakingData.normalTex,
                                    uniformBound, studio.triming.margin, EngineConstants.NORMALMAP_COLOR32, true));
                        }
                    }
                }
            }
            catch (Exception)
            {
                throw;
            }
        }
    }
}
