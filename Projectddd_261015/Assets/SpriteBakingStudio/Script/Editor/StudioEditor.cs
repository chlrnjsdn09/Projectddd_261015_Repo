using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditorInternal;

namespace ABS
{
    [CustomEditor(typeof(Studio))]
    public class StudioEditor : Editor
    {
        private enum BakeScope
        {
            SelectedFrames,
            SelectedAnimation,
            SelectedModelAllAnimations,
            SelectedModel,
            AllModels,
            RuntimeSampleSave
        }

        private Studio studio = null;

        private ReorderableList modelReorderableList = null;
        private Editor extractorEditor = null;

        private const string MODEL_INDEX_KEY = "ModelIndex";
        private int modelIndex = -1;
        private bool modelChanged = false;

        private Model SelectedModel
        {
            get
            {
                if (studio.model.list.Count > modelIndex && modelIndex >= 0)
                    return studio.model.list[modelIndex];
                return null;
            }
        }

        private int reservedModelIndex = -1;

        private MeshAnimation selectedAnimation = null;

        private float CurrentTurnAngle
        {
            get
            {
                return studio.view.baseTurnAngle + studio.appliedSubViewTurnAngle;
            }
        }

        private bool shadowWithoutModel = false;

        private Sampler sampler = null;

        private Batcher batcher = null;
        private readonly List<Model> bakingModels = new();
        private Model cachedParticleCompatibilityModel = null;
        private ParticleExtractor.ParticleExtractionMode cachedParticleCompatibilityMode;
        private string cachedParticleCompatibilityIssue = null;
        private bool hasCachedParticleCompatibilityIssue = false;
        private Sampling cachedPackingSampling = null;
        private Vector2Int[] cachedPackingTextureSizes = null;
        private bool cachedPackingTrimmingOn = false;
        private bool cachedPackingUnifySize = false;
        private int cachedPackingMargin = 0;
        private int cachedPackingFrameHash = 0;

        private CameraClearFlags cameraClearFlagsBackup = CameraClearFlags.SolidColor;
        private Color cameraBackgroundColorBackup = lightGreenColor;
        private Camera capturingCamera = null;
        private RenderTexture cameraTargetTextureBackup = null;
        private RenderTexture capturingRenderTexture = null;

        private object hdrpCameraClearColorModeBackup;
        private object hdrpCameraBackgroundColorHdrBackup;

        private readonly Dictionary<Model, bool> modelActivationBackup = new();

        private Texture2D previewTexture = null;
        private Texture2D scaledPreviewTexture = null;
        private int scaledPreviewWidth = 0;
        private int scaledPreviewHeight = 0;
        private bool previewUpdatedInCurrentInspector = false;

        private Texture logoTexture;
        private Texture LogoTexture => logoTexture ??= AssetHelper.FindAsset<Texture>(EditorConstants.GUI_FOLDER_NAME, "Logo");

        private Texture arrowDownTexture;
        private Texture ArrowDownTexture => arrowDownTexture ??= AssetHelper.FindAsset<Texture>(EditorConstants.GUI_FOLDER_NAME,
                        "ArrowDown" + (EditorGUIUtility.isProSkin ? "_pro" : ""));

        private Texture arrowRightTexture;
        private Texture ArrowRightTexture => arrowRightTexture ??= AssetHelper.FindAsset<Texture>(EditorConstants.GUI_FOLDER_NAME,
                        "ArrowRight" + (EditorGUIUtility.isProSkin ? "_pro" : ""));

        private static readonly Color lightGreenColor = new Color32(0, 200, 0, 255);
        private static readonly Color darkGreenColor = new Color32(0, 50, 0, 255);

        private void SetModelByIndex(int index)
        {
            if (index >= 0 && index < studio.model.list.Count)
            {
                if (modelIndex != index && studio.model.list[index] != null)
                {
                    EditorPrefs.SetInt(MODEL_INDEX_KEY, index);
                    modelIndex = index;
                    modelChanged = true;
                    DiscardSampling();
                    studio.filming.simulatedIndex = 0;
                    selectedAnimation = null;
                }

                modelReorderableList.index = index;

                CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
            }
        }

        void OnEnable()
        {
            studio = target as Studio;

            modelReorderableList = new ReorderableList(serializedObject, serializedObject.FindProperty("model.list"))
            {
                drawHeaderCallback = (Rect rect) =>
                {
                    EditorGUI.LabelField(rect, "Models");
                },

                drawElementCallback = (Rect rect, int index, bool isActive, bool isFocused) =>
                {
                    SerializedProperty element = modelReorderableList.serializedProperty.GetArrayElementAtIndex(index);
                    rect.y += 2;

                    using (var check = new EditorGUI.ChangeCheckScope())
                    {
                        EditorGUI.PropertyField(
                        new Rect(rect.x + 100, rect.y, rect.width - 100, EditorGUIUtility.singleLineHeight),
                        element, GUIContent.none);

                        modelChanged = check.changed;
                    }

                    if (modelChanged)
                    {
                        //Model model = element.objectReferenceValue as Model;
                        DiscardSampling();
                        studio.filming.simulatedIndex = 0;
                    }

                    if (modelChanged && index == modelIndex)
                        CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                },

                onAddCallback = (ReorderableList l) => {
                    var index = l.serializedProperty.arraySize;
                    l.serializedProperty.arraySize++;
                    SerializedProperty element = l.serializedProperty.GetArrayElementAtIndex(index);
                    element.objectReferenceValue = null;
                },

                onSelectCallback = (ReorderableList l) =>
                {
                    SetModelByIndex(l.index);
                },

                onRemoveCallback = (ReorderableList l) =>
                {
                    int index = l.index;
                    l.serializedProperty.DeleteArrayElementAtIndex(index);

                    if (l.serializedProperty.arraySize > index)
                        reservedModelIndex = index;
                    else if (l.serializedProperty.arraySize > 0)
                        reservedModelIndex = l.serializedProperty.arraySize - 1;

                    DiscardSampling();
                }
            };

            modelIndex = EditorPrefs.GetInt(MODEL_INDEX_KEY, -1);
            if (studio.model.list.Count > 0 && modelIndex < 0)
                modelIndex = 0;

            SetModelByIndex(modelIndex);

            ConfigurationWindow.UpdateGlobalVariables();
        }

        void OnDisable()
        {
            if (sampler != null)
                EditorApplication.update -= sampler.UpdateState;

            if (batcher != null)
                EditorApplication.update -= batcher.UpdateState;

            if (extractorEditor != null)
                DestroyImmediate(extractorEditor);

            ClearPreviewTextures();
            if (capturingRenderTexture != null)
                SetUpCameraAfterCapturing();
        }

        public override void OnInspectorGUI()
        {
            if (studio == null)
                return;

            GUILayout.Label(LogoTexture, EditorStyles.centeredGreyMiniLabel);

            if (sampler != null || batcher != null)
            {
                Rect controlRect = EditorGUILayout.GetControlRect();
                ProgressDrawer.DrawCapturingProgress(Mathf.RoundToInt(controlRect.width), Screen.height, bakingModels, sampler, batcher);
                return;
            }

            GUI.changed = false;

            Undo.RecordObject(studio, "Studio");
            if (SelectedModel != null)
                Undo.RecordObject(SelectedModel, "Selected Model");

            studio.isSamplingReady = true;
            studio.isBakingReady = true;

            //if (EditorApplication.isPlaying)
            //{
            //    if (DrawingHelper.DrawWideButton("Exit Play Mode"))
            //        EditorApplication.ExitPlaymode();
            //}
            //else
            //{
            //    if (DrawingHelper.DrawWideButton("Enter Play Mode"))
            //        EditorApplication.EnterPlaymode();
            //}

            //EditorGUILayout.Space();

            previewUpdatedInCurrentInspector = false;

            EditorGUI.BeginChangeCheck(); // check any changes
            {
                DrawModelFields();

                bool hasPreparedModel = false;
                for (int i = 0; i < studio.model.list.Count; ++i)
                {
                    Model model = studio.model.list[i];
                    if (model != null)
                    {
                        if (studio.view.rotationType == RotationType.Camera)
                        {
                            if (Model.IsMeshModel(model))
                                Model.AsMeshModel(model).currentAngle = 0;
                            model.RotateTo(0);
                        }

                        if (model.IsReady())
                        {
                            hasPreparedModel = true;
                        }
                        else
                        {
                            EditorGUILayout.HelpBox(string.Format("{0} at index {1} will not be baked because it is not ready.",
                                model.name, i), MessageType.Warning);
                            studio.model.opened = true;
                        }
                    }
                }
                if (!hasPreparedModel)
                {
                    EditorGUILayout.HelpBox("No prepared model to capture!", MessageType.Error);
                    studio.isSamplingReady = false;
                    studio.isBakingReady = false;
                    studio.model.opened = true;
                }

                if (studio.model.list.Count > 0 && SelectedModel == null)
                    SetModelByIndex(0);

                EditorGUILayout.Space();

                DrawCameraFields();

                if (Camera.main == null)
                {
                    studio.isSamplingReady = false;
                    studio.isBakingReady = false;
                    studio.cam.opened = true;
                }

                EditorGUILayout.Space();

                DrawLightFields();

                EditorGUILayout.Space();

                DrawViewFields();

                if (studio.view.checkedSubViews.Count == 0)
                {
                    EditorGUILayout.HelpBox("No selected view!", MessageType.Error);
                    studio.isBakingReady = false;
                    studio.view.opened = true;
                }

                if (Model.IsMeshModel(SelectedModel))
                {
                    EditorGUILayout.Space();
                    DrawShadowFields();
                    EnforceNormalMapRestrictions();
                }

                EditorGUILayout.Space();

                DrawExtractionFields();

                if (studio.extraction.com == null)
                {
                    studio.isSamplingReady = false;
                    studio.isBakingReady = false;
                    studio.extraction.opened = true;
                }

                EditorGUILayout.Space();

                DrawPreviewFields();

                EditorGUILayout.Space();

                DrawFilmingFields();

                EditorGUILayout.Space();

                if (studio.isSamplingReady)
                    DrawSamplingFields();

                EditorGUILayout.Space();

                DrawTrimmingFields();

                EditorGUILayout.Space();

                DrawPackingFields();

                EditorGUILayout.Space();

                DrawPostProcessingFields();

                EditorGUILayout.Space();

                DrawOutputFields();

                EditorGUILayout.Space();
            }

            bool editorChanged = EditorGUI.EndChangeCheck();

            if (studio.preview.on)
            {
                if (!previewUpdatedInCurrentInspector && (editorChanged || modelChanged || previewTexture == null))
                    UpdatePreviewTexture();
            }

            DrawDirectoryFields();

            if (studio.dir.exportPath == null || studio.dir.exportPath.Length == 0 || !Directory.Exists(studio.dir.exportPath))
            {
                EditorGUILayout.HelpBox("Invalid directory!", MessageType.Error);
                studio.isBakingReady = false;
                studio.dir.opened = true;
            }
            else
            {
                if (studio.dir.exportPath.IndexOf(Application.dataPath) < 0)
                {
                    EditorGUILayout.HelpBox(string.Format("{0} is out of Assets folder.", studio.dir.exportPath), MessageType.Error);
                    studio.isBakingReady = false;
                    studio.dir.opened = true;
                }
            }

            EditorGUILayout.Space();

            DrawNamingFields();

            EditorGUILayout.Space();

            if (studio.isBakingReady)
                DrawBakingFields();

            modelChanged = false;
        }

        private void DrawModelFields()
        {
            if (!DrawGroupOrPass("Model", ref studio.model.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                if (reservedModelIndex >= 0)
                {
                    SetModelByIndex(reservedModelIndex);
                    reservedModelIndex = -1;
                }

                Rect modelBoxRect = EditorGUILayout.BeginVertical();
                serializedObject.Update();
                modelReorderableList.DoLayoutList();
                serializedObject.ApplyModifiedProperties();
                EditorGUILayout.EndVertical();

                switch (Event.current.type)
                {
                    case EventType.DragUpdated:
                    case EventType.DragPerform:
                        {
                            if (!modelBoxRect.Contains(Event.current.mousePosition))
                                break;
                            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                            if (Event.current.type == EventType.DragPerform)
                            {
                                DragAndDrop.AcceptDrag();
                                foreach (object draggedObj in DragAndDrop.objectReferences)
                                {
                                    GameObject go = draggedObj as GameObject;
                                    if (go == null)
                                        continue;

                                    if (go.TryGetComponent<Model>(out var model))
                                        studio.AddModel(model);
                                }
                            }
                        }
                        Event.current.Use();
                        break;
                }

                if (studio.model.list.Count > 0 && DrawingHelper.DrawMiddleButton("Clear all"))
                    studio.model.list.Clear();

                if (SelectedModel != null && Model.IsMeshModel(SelectedModel))
                {
                    MeshModel meshModel = Model.AsMeshModel(SelectedModel);

                    List<MeshAnimation> validAnimations = meshModel.GetValidAnimations();
                    if (validAnimations.Count > 0)
                    {
                        string[] popupStrings = new string[validAnimations.Count];
                        for (int i = 0; i < validAnimations.Count; ++i)
                        {
                            MeshAnimation anim = validAnimations[i];
                            string stateName = (meshModel.referenceController != null) ? anim.stateName : anim.clip.name;
                            popupStrings[i] = PathHelper.SanitizeFileName(stateName);
                        }

                        if (meshModel.animIndex < 0 || meshModel.animIndex >= popupStrings.Length)
                            meshModel.animIndex = 0;

                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            meshModel.animIndex = EditorGUILayout.Popup("Animation", meshModel.animIndex, popupStrings);

                            if (check.changed)
                            {
                                DiscardSampling();
                                studio.filming.simulatedIndex = 0;
                            }
                        }

                        selectedAnimation = validAnimations[meshModel.animIndex];
                    }
                }
            }
        }

        private void DrawCameraFields()
        {
            if (!DrawGroupOrPass("Camera", ref studio.cam.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                if (Camera.main != null)
                {
                    EditorGUILayout.LabelField("Main Camera Exists.", EditorStyles.boldLabel);
                }
                else
                {
                    GUIStyle labelStyle = new GUIStyle();
                    labelStyle.normal.textColor = Color.red;
                    labelStyle.fontStyle = FontStyle.Bold;
                    EditorGUILayout.LabelField("No Main Camera!", labelStyle);

                    if (DrawingHelper.DrawMiddleButton("Create a Main Camera"))
                    {
                        ObjectHelper.GetOrCreateObject("Main Camera", "Prefab", new Vector3(0, 100, 0));
                        CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                    }
                }

                bool isParticleModel = Model.IsParticleModel(SelectedModel);

                if (Camera.main != null)
                {
                    if (isParticleModel) GUI.enabled = false;
                    CameraMode mode = isParticleModel ? CameraMode.Orthographic : studio.cam.mode;
                    string[] texts = new string[2] { "Orthographic", "Perspective" };
                    mode = (CameraMode)GUILayout.Toolbar((int)mode, texts);
                    if (isParticleModel) GUI.enabled = true;

                    if (!isParticleModel)
                        studio.cam.mode = mode;

                    Camera.main.orthographic = mode == CameraMode.Orthographic;

                    if (Camera.main.orthographic)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (SelectedModel != null && SelectedModel.hasSpecificCameraValue)
                            {
                                SelectedModel.cameraOrthoSize = EditorGUILayout.FloatField("Orthographic Size", SelectedModel.cameraOrthoSize);
                                Camera.main.orthographicSize = Mathf.Max(SelectedModel.cameraOrthoSize, 0);
                            }
                            else
                            {
                                studio.cam.orthographicSize = EditorGUILayout.FloatField("Orthographic Size", studio.cam.orthographicSize);
                                Camera.main.orthographicSize = Mathf.Max(studio.cam.orthographicSize, 0);
                            }

                            if (SelectedModel != null)
                            {
                                EditorGUILayout.Space();

                                if (isParticleModel) GUI.enabled = false;
                                if (DrawingHelper.DrawNarrowButton("Fit", 30))
                                {
                                    float orthoSize = CameraHelper.CalcFitOrthographicCameraSize(SelectedModel);

                                    if (SelectedModel.hasSpecificCameraValue)
                                        Camera.main.orthographicSize = SelectedModel.cameraOrthoSize = orthoSize;
                                    else
                                        Camera.main.orthographicSize = studio.cam.orthographicSize = orthoSize;
                                }
                                if (isParticleModel) GUI.enabled = true;
                            }
                        }
                    }
                    else
                    {
                        studio.cam.fieldOfView = EditorGUILayout.FloatField("Field of View", studio.cam.fieldOfView);
                        Camera.main.fieldOfView = studio.cam.fieldOfView;

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            using (var check = new EditorGUI.ChangeCheckScope())
                            {
                                if (SelectedModel != null && SelectedModel.hasSpecificCameraValue)
                                {
                                    SelectedModel.cameraDistance = EditorGUILayout.FloatField("Distance", SelectedModel.cameraDistance);
                                    SelectedModel.cameraDistance = Mathf.Max(SelectedModel.cameraDistance, 0);
                                }
                                else
                                {
                                    studio.cam.distance = EditorGUILayout.FloatField("Distance", studio.cam.distance);
                                    studio.cam.distance = Mathf.Max(studio.cam.distance, 0);
                                }

                                if (check.changed && SelectedModel != null)
                                    CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                            }
                        }
                    }

                    if (SelectedModel != null)
                    {
                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            using (new EditorGUI.IndentLevelScope())
                            {
                                SelectedModel.hasSpecificCameraValue = EditorGUILayout.Toggle("Model-Specific", SelectedModel.hasSpecificCameraValue);
                            }

                            if (check.changed)
                            {
                                if (Camera.main.orthographic)
                                {
                                    if (SelectedModel.hasSpecificCameraValue)
                                        Camera.main.orthographicSize = SelectedModel.cameraOrthoSize;
                                    else
                                        Camera.main.orthographicSize = studio.cam.orthographicSize;
                                }
                                else
                                {
                                    CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                                }
                            }
                        }

                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            SelectedModel.cameraOffset = EditorGUILayout.Vector3Field("Model Offset", SelectedModel.cameraOffset);

                            if (check.changed)
                                CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                        }
                    }
                }
            }
        }

        private void DrawLightFields()
        {
            if (!DrawGroupOrPass("Light", ref studio.lit.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                studio.lit.com = EditorGUILayout.ObjectField("Directional Light", studio.lit.com, typeof(Light), true) as Light;
                if (studio.lit.com == null)
                {
                    GameObject lightObj = GameObject.Find("Directional Light");
                    if (lightObj != null)
                        studio.lit.com = lightObj.GetComponent<Light>();
                }

                if (studio.lit.com != null)
                {
                    Transform lightT = studio.lit.com.transform;

                    if (!studio.lit.followCameraRotation || studio.shadow.type == ShadowType.Matte)
                    {
                        EditorGUI.indentLevel++;
                        if (studio.lit.followCameraRotation) GUI.enabled = false;
                        {
                            studio.lit.slopeAngle = EditorGUILayout.Slider("Slope Angle", studio.lit.slopeAngle, 10, 90);
                            studio.lit.turnAngle = EditorGUILayout.FloatField("Turn Angle", studio.lit.turnAngle);
                            float turnAngle = studio.lit.turnAngle + 180f;
                            if (turnAngle > 360f)
                                turnAngle %= 360f;
                            lightT.rotation = Quaternion.Euler(studio.lit.slopeAngle, turnAngle, 0);

                            if (DrawingHelper.DrawMiddleButton("Look at Model"))
                            {
                                CameraHelper.RotateCameraToModel(lightT, SelectedModel);
                                Vector3 camEulerAngles = lightT.rotation.eulerAngles;
                                studio.lit.slopeAngle = camEulerAngles.x;
                                studio.lit.turnAngle = camEulerAngles.y;
                            }
                        }
                        if (studio.lit.followCameraRotation) GUI.enabled = true;
                        EditorGUI.indentLevel--;
                    }

                    studio.lit.followCameraRotation = EditorGUILayout.Toggle("Follow Camera Rotation", studio.lit.followCameraRotation);
                    if (studio.lit.followCameraRotation)
                    {
                        if (Camera.main != null)
                            lightT.rotation = Camera.main.transform.rotation;
                    }

                    studio.lit.followCameraPosition = EditorGUILayout.Toggle("Follow Camera Position", studio.lit.followCameraPosition);
                    if (studio.lit.followCameraPosition)
                    {
                        if (Camera.main != null && studio.lit.com != null)
                            lightT.position = Camera.main.transform.position;
                    }
                }
            }
        }

        private void DrawViewFields()
        {
            bool groupOpened = DrawGroupOrPass("View", ref studio.view.opened);

            bool rotationTypeChanged = false;
            bool baseTurnAngleChanged = false;

            if (groupOpened)
            {
                GUILayout.BeginVertical(EditorConstants.GROUP_BOX_STYLE);

                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    string[] texts = new string[2] { "Camera Rotation", "Model Rotation" };
                    studio.view.rotationType = (RotationType)GUILayout.Toolbar((int)studio.view.rotationType, texts);

                    rotationTypeChanged = check.changed;
                }

                if (rotationTypeChanged)
                {
                    // initialization
                    if (studio.view.rotationType == RotationType.Camera)
                        RotateAllModelsTo(0);
                    else if (studio.view.rotationType == RotationType.Model)
                        CameraHelper.LocateMainCameraToModel(SelectedModel, studio);
                }

                bool slopeAngleChanged = false;
                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    studio.view.slopeAngle = EditorGUILayout.Slider("Slope Angle", studio.view.slopeAngle, 0, 90);
                    slopeAngleChanged = check.changed;
                }

                DrawTileFields(ref slopeAngleChanged);

                if (slopeAngleChanged)
                    CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);

                bool viewSizeChanged = false;
                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    studio.view.size = EditorGUILayout.IntField("View Size", studio.view.size);
                    if (studio.view.size < 1)
                        studio.view.size = 1;
                    viewSizeChanged = check.changed;
                }

                if (viewSizeChanged || studio.view.size != studio.view.subViewToggles.Length)
                {
                    SubViewToggle[] oldSubViewToggles = (SubViewToggle[])studio.view.subViewToggles.Clone();
                    studio.view.subViewToggles = new SubViewToggle[studio.view.size];
                    for (int i = 0; i < studio.view.subViewToggles.Length; ++i)
                        studio.view.subViewToggles[i] = new SubViewToggle(false);
                    MigrateViews(oldSubViewToggles);
                }

                EditorGUI.indentLevel++;

                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    studio.view.unitTurnAngle = 360f / studio.view.size;
                    studio.view.baseTurnAngle = EditorGUILayout.Slider("Base Angle", studio.view.baseTurnAngle, 0, (int)studio.view.unitTurnAngle);
                    baseTurnAngleChanged = check.changed;
                }
            }

            List<SubView> checkedSubViews = new List<SubView>();

            for (int i = 0; i < studio.view.size; i++)
            {
                SubView subView = MakeSubView(i);

                if (groupOpened)
                {
                    bool applied = DrawEachView(string.Format("{0}", subView.angle) + "º", studio.view.subViewToggles[i]);
                    if (applied)
                    {
                        studio.appliedSubViewTurnAngle = studio.view.unitTurnAngle * i;
                        studio.appliedSubViewName = subView.name;
                        subView.func(SelectedModel);
                    }
                }

                if (studio.view.subViewToggles[i].check)
                    checkedSubViews.Add(subView);
            }

            studio.view.checkedSubViews = checkedSubViews;

            if (groupOpened)
            {
                EditorGUI.indentLevel--;

                if (studio.view.size > 1)
                    DrawViewSelectionButtons(studio.view.subViewToggles);

                if (rotationTypeChanged || baseTurnAngleChanged)
                {
                    if (studio.view.rotationType == RotationType.Camera)
                        CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                    else if (studio.view.rotationType == RotationType.Model)
                        SelectedModel.RotateTo(CurrentTurnAngle);
                }

                GUILayout.EndVertical(); // Group Box
            }
        }

        private void DrawTileFields(ref bool slopeAngleChanged)
        {
            bool showReferenceTileChanged = false;
            using (var check = new EditorGUI.ChangeCheckScope())
            {
                studio.view.showReferenceTile = EditorGUILayout.Toggle("Show Reference Tile", studio.view.showReferenceTile);
                showReferenceTileChanged = check.changed;
            }

            if (studio.view.showReferenceTile)
            {
                bool aspectRatioChanged = false;

                using (new EditorGUI.IndentLevelScope())
                {
                    studio.view.tileType = (TileType)EditorGUILayout.EnumPopup("Tile Type", studio.view.tileType);

                    if (Camera.main.orthographic)
                    {
                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            studio.view.tileAspectRatio = EditorGUILayout.Vector2Field("Aspect Ratio", studio.view.tileAspectRatio);
                            aspectRatioChanged = check.changed;
                        }

                        if (studio.view.tileAspectRatio.x < 1f)
                            studio.view.tileAspectRatio.x = 1f;
                        if (studio.view.tileAspectRatio.y < 1f)
                            studio.view.tileAspectRatio.y = 1f;
                        if (studio.view.tileAspectRatio.x < studio.view.tileAspectRatio.y)
                            studio.view.tileAspectRatio.x = studio.view.tileAspectRatio.y;
                    }
                }

                if (showReferenceTileChanged || slopeAngleChanged)
                {
                    studio.view.tileAspectRatio.x = studio.view.tileAspectRatio.y / Mathf.Sin(studio.view.slopeAngle * Mathf.Deg2Rad);
                }
                else if (aspectRatioChanged)
                {
                    studio.view.slopeAngle = Mathf.Asin(studio.view.tileAspectRatio.y / studio.view.tileAspectRatio.x) * Mathf.Rad2Deg;
                    slopeAngleChanged = true;
                }
            }

            if (SelectedModel != null)
            {
                if (studio.view.showReferenceTile)
                {
                    if (studio.view.tileObj == null)
                        studio.view.tileObj = ObjectHelper.GetOrCreateObject(EditorConstants.HELPER_TILES_NAME, EditorConstants.TILE_FOLDER_NAME, Vector3.zero);

                    if (studio.view.tileObj != null)
                    {
                        Vector3 modelBottom = SelectedModel.ComputedBottom;
                        modelBottom.y -= 0.1f;
                        studio.view.tileObj.transform.position = modelBottom;
                    }

                    TileHelper.UpdateTileToModel(SelectedModel, studio);
                }
                else
                {
                    if (showReferenceTileChanged)
                        ObjectHelper.DeleteObject(EditorConstants.HELPER_TILES_NAME);
                }
            }
        }

        private void MigrateViews(SubViewToggle[] oldSubViewToggles)
        {
            if (oldSubViewToggles.Length < studio.view.subViewToggles.Length)
            {
                for (int oldIndex = 0; oldIndex < oldSubViewToggles.Length; ++oldIndex)
                {
                    float ratio = (float)oldIndex / oldSubViewToggles.Length;
                    int newIndex = Mathf.FloorToInt(studio.view.subViewToggles.Length * ratio);
                    studio.view.subViewToggles[newIndex].name = oldSubViewToggles[oldIndex].name;

                    if (oldSubViewToggles[oldIndex].check)
                        studio.view.subViewToggles[newIndex].check = true;
                }
            }
            else if (oldSubViewToggles.Length > studio.view.subViewToggles.Length)
            {
                for (int newIndex = 0; newIndex < studio.view.subViewToggles.Length; ++newIndex)
                {
                    float ratio = (float)newIndex / studio.view.subViewToggles.Length;
                    int oldIndex = Mathf.FloorToInt(oldSubViewToggles.Length * ratio);
                    studio.view.subViewToggles[newIndex].name = oldSubViewToggles[oldIndex].name;

                    if (oldSubViewToggles[oldIndex].check)
                        studio.view.subViewToggles[newIndex].check = true;
                }
            }
        }

        private void DrawViewSelectionButtons(SubViewToggle[] subViewToggles)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (DrawingHelper.DrawNarrowButton("Select all"))
                {
                    for (int i = 0; i < subViewToggles.Length; i++)
                        subViewToggles[i].check = true;
                }
                if (DrawingHelper.DrawNarrowButton("Clear all"))
                {
                    for (int i = 0; i < subViewToggles.Length; i++)
                        subViewToggles[i].check = false;
                }
            }
        }

        private bool DrawEachView(string label, SubViewToggle subViewToggle)
        {
            bool applied = false;

            using (var scope = new EditorGUILayout.HorizontalScope())
            {
                Rect rect = scope.rect;

                subViewToggle.check = EditorGUILayout.Toggle(label, subViewToggle.check);

                const float START_WIDTH = 40;
                const float END_WIDTH = 30;
                float nameFieldWidth = EditorGUIUtility.labelWidth - START_WIDTH - END_WIDTH;
                Rect nameFieldRect = new Rect(rect.x + START_WIDTH, rect.y, nameFieldWidth, EditorConstants.NARROW_BUTTON_HEIGHT);

                if (!subViewToggle.check) GUI.enabled = false;
                {
                    using (var check = new EditorGUI.ChangeCheckScope())
                    {
                        subViewToggle.name = EditorGUI.TextField(nameFieldRect, subViewToggle.name);

                        if (check.changed)
                            subViewToggle.name = PathHelper.SanitizeFileName(subViewToggle.name);
                    }
                }
                if (!subViewToggle.check) GUI.enabled = true;

                if (DrawingHelper.DrawNarrowButton("Apply", 60))
                    applied = true;
            }

            return applied;
        }

        private void DrawShadowFields()
        {
            if (SelectedModel == null || Camera.main == null)
                return;

            if (!DrawGroupOrPass("Shadow", ref studio.shadow.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                bool shadowTypeChanged = false;
                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    studio.shadow.type = (ShadowType)EditorGUILayout.EnumPopup("Shadow Type", studio.shadow.type);
                    shadowTypeChanged = check.changed;
                }

                if (shadowTypeChanged)
                {
                    if (studio.shadow.type != ShadowType.None)
                    {
                        studio.shadow.isShadowOnly = shadowWithoutModel;
                    }
                    else
                    {
                        shadowWithoutModel = studio.shadow.isShadowOnly;
                        studio.shadow.isShadowOnly = false;
                    }

                }

                if (studio.shadow.type == ShadowType.Simple)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        if (shadowTypeChanged)
                        {
                            ObjectHelper.DeleteObject(EditorConstants.TOPDOWN_SHADOW_NAME);
                            ObjectHelper.DeleteObject(EditorConstants.MATTE_SHADOW_NAME);
                        }

                        if (studio.shadow.obj == null)
                            studio.shadow.obj = ObjectHelper.GetOrCreateObject(EditorConstants.SIMPLE_SHADOW_NAME, EditorConstants.SHADOW_FOLDER_NAME, Vector3.zero);

                        ShadowHelper.LocateShadowToModel(SelectedModel, studio);

                        if (SelectedModel.hasSpecificShadowScale)
                            DrawSimpleShadowScaleField(ref SelectedModel.simpleShadowScale);
                        else
                            DrawSimpleShadowScaleField(ref studio.shadow.simple.scale);

                        using (new EditorGUI.IndentLevelScope())
                        {
                            SelectedModel.hasSpecificShadowScale = EditorGUILayout.Toggle("Model-Specific", SelectedModel.hasSpecificShadowScale);
                        }

                        studio.shadow.simple.isDynamicScale = EditorGUILayout.Toggle("Dynamic Scale", studio.shadow.simple.isDynamicScale);

                        studio.shadow.simple.keepSquare = EditorGUILayout.Toggle("Keep Square", studio.shadow.simple.keepSquare);
                        if (studio.shadow.simple.keepSquare)
                        {
                            Vector3 modelSize = SelectedModel.GetDynamicSize();
                            float ratio = modelSize.x / modelSize.z;
                            if (SelectedModel.hasSpecificShadowScale)
                                SelectedModel.simpleShadowScale.y = SelectedModel.simpleShadowScale.x * ratio;
                            else
                                studio.shadow.simple.scale.y = studio.shadow.simple.scale.x * ratio;
                        }

                        DrawShadowOpacityField(studio.shadow.obj);

                        DrawShadowOnlyField();

                        ShadowHelper.ScaleSimpleShadow(SelectedModel, studio);
                    }
                }
                else if (studio.shadow.type == ShadowType.TopDown)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        if (shadowTypeChanged)
                        {
                            ObjectHelper.DeleteObjectUnder(EditorConstants.SIMPLE_SHADOW_NAME, SelectedModel.transform);
                            ObjectHelper.DeleteObject(EditorConstants.MATTE_SHADOW_NAME);
                        }

                        if (studio.shadow.obj == null)
                            studio.shadow.obj = ObjectHelper.GetOrCreateObject(EditorConstants.TOPDOWN_SHADOW_NAME, EditorConstants.SHADOW_FOLDER_NAME, Vector3.zero);

                        ShadowHelper.LocateShadowToModel(SelectedModel, studio);

                        Camera camera;
                        GameObject fieldObj;
                        ShadowHelper.GetCameraAndFieldObject(studio.shadow.obj, out camera, out fieldObj);

                        CameraHelper.RotateCameraToModel(camera.transform, SelectedModel);
                        ShadowHelper.ScaleShadowField(camera, fieldObj);

                        DrawShadowOpacityField(fieldObj);

                        DrawShadowOnlyField();
                    }
                }
                else if (studio.shadow.type == ShadowType.Matte)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        if (shadowTypeChanged)
                        {
                            ObjectHelper.DeleteObjectUnder(EditorConstants.SIMPLE_SHADOW_NAME, SelectedModel.transform);
                            ObjectHelper.DeleteObject(EditorConstants.TOPDOWN_SHADOW_NAME);
                        }

                        if (studio.shadow.obj == null)
                            studio.shadow.obj = ObjectHelper.GetOrCreateObject(EditorConstants.MATTE_SHADOW_NAME, EditorConstants.SHADOW_FOLDER_NAME, Vector3.zero);

                        ShadowHelper.LocateShadowToModel(SelectedModel, studio);

                        if (Model.IsMeshModel(SelectedModel))
                            ShadowHelper.ScaleMatteField(Model.AsMeshModel(SelectedModel), studio.shadow.obj, studio.lit);

                        string message = "Rotate the directional light by adjusting 'Slope Angle' and 'Turn Angle'.";
                        if (studio.lit.followCameraRotation)
                            message = "Rotate the directional light by adjusting 'Slope Angle' and 'Turn Angle' by turning off 'Follow Camera Rotation'.";
                        EditorGUILayout.HelpBox(message, MessageType.Info);

                        DrawShadowOpacityField(studio.shadow.obj);

                        EditorGUILayout.HelpBox("Other shadow details is in Light component.", MessageType.Info);
                    }
                }
                else
                {
                    if (shadowTypeChanged)
                    {
                        ObjectHelper.DeleteObjectUnder(EditorConstants.SIMPLE_SHADOW_NAME, SelectedModel.transform);
                        ObjectHelper.DeleteObject(EditorConstants.TOPDOWN_SHADOW_NAME);
                        ObjectHelper.DeleteObject(EditorConstants.MATTE_SHADOW_NAME);
                    }

                    studio.shadow.isShadowOnly = false;
                }
            }
        }

        private void DrawSimpleShadowScaleField(ref Vector2 scale)
        {
            scale = EditorGUILayout.Vector2Field("Scale", scale);
            if (scale.x < 0.01f)
                scale.x = 0.01f;
            if (scale.y < 0.01f)
                scale.y = 0.01f;
        }

        private void DrawShadowOpacityField(GameObject shadowObj)
        {
            if (shadowObj != null && shadowObj.TryGetComponent<Renderer>(out var renderer))
            {
                Color color = renderer.sharedMaterial.color;
                float opacity = EditorGUILayout.Slider("Opacity", color.a, 0, 1);
                color.a = Mathf.Clamp01(opacity);
                renderer.sharedMaterial.color = color;
            }
        }

        private void DrawShadowOnlyField()
        {
            studio.shadow.isShadowOnly = EditorGUILayout.Toggle("Shadow Only", studio.shadow.isShadowOnly);
            EnforceNormalMapRestrictions();
        }

        private void EnforceNormalMapRestrictions()
        {
            if (!studio.shadow.isShadowOnly)
                return;

            studio.output.makeNormalMap = false;
            studio.preview.isNormalMap = false;
        }

        private void DrawExtractionFields()
        {
            if (!DrawGroupOrPass("Extraction", ref studio.extraction.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                if (studio.extraction.com == null)
                {
                    GameObject prefab = AssetHelper.FindAsset<GameObject>("Extractor", "DefaultExtractor");
                    if (prefab != null)
                        studio.extraction.com = prefab.GetComponent<DefaultExtractor>();
                }

                if (studio.extraction.com == null)
                {
                    studio.extraction.com = DrawingHelper.DrawValidatedObjectField(
                        "Extractor",
                        studio.extraction.com,
                        typeof(Extractor),
                        false,
                        MessageType.Error,
                        "Extractor is required. Assign an Extractor component.") as Extractor;
                }
                else
                {
                    studio.extraction.com = EditorGUILayout.ObjectField("Extractor",
                        studio.extraction.com, typeof(Extractor), false) as Extractor;
                }

                if (studio.extraction.com != null)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        if (studio.extraction.com is ParticleExtractor)
                        {
                            CreateCachedEditor(studio.extraction.com, null, ref extractorEditor);
                            extractorEditor?.OnInspectorGUI();
                        }
                        else
                        {
                            var so = new SerializedObject(studio.extraction.com);
                            so.Update();
                            DrawExtractorProperties(so);
                            so.ApplyModifiedProperties();
                        }
                    }
                }
            }
        }

        private void DrawExtractorProperties(SerializedObject so)
        {
            var itr = so.GetIterator();
            bool isFirst = true;
            while (itr.NextVisible(true))
            {
                if (isFirst)
                {
                    isFirst = false;
                    continue;
                }

                EditorGUILayout.PropertyField(itr);
            }
        }

        private void DrawPreviewFields()
        {
            if (EditorApplication.isPlaying)
                return;

            if (Model.IsParticleModel(SelectedModel))
                return;

            if (!DrawGroupOrPass("Preview", ref studio.preview.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                bool anyChanged = false;
                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    studio.preview.on = EditorGUILayout.Toggle("Show Preview", studio.preview.on);
                    anyChanged = check.changed || previewTexture == null;
                }

                if (studio.preview.on)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        if (studio.CanMakeNormalMap())
                        {
                            using (var check = new EditorGUI.ChangeCheckScope())
                            {
                                studio.preview.isNormalMap = EditorGUILayout.Toggle("Normal Map", studio.preview.isNormalMap);
                                anyChanged |= check.changed;
                            }
                        }

                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            studio.preview.backgroundType = (PreviewBackgroundType)EditorGUILayout.EnumPopup("Background Type", studio.preview.backgroundType);
                            if (studio.preview.backgroundType == PreviewBackgroundType.SingleColor)
                            {
                                using (new EditorGUI.IndentLevelScope())
                                {
                                    studio.preview.backgroundColor = EditorGUILayout.ColorField("Color", studio.preview.backgroundColor);
                                }
                            }

                            anyChanged |= check.changed;
                        }
                    }

                    if (anyChanged || DrawingHelper.DrawMiddleButton("Update Preview"))
                        UpdatePreviewTexture();

                    EditorGUILayout.HelpBox("Studio gets slower because frequent preview updates occur.", MessageType.Warning);
                }
            }
        }

        private void DrawFilmingFields()
        {
            if (!DrawGroupOrPass("Filming", ref studio.filming.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                Vector2 resolVec = new Vector2(studio.filming.resolution.width, studio.filming.resolution.height);
                resolVec = EditorGUILayout.Vector2Field("Resolution", resolVec);
                studio.filming.resolution = new Resolution(resolVec);

                using (var check = new EditorGUI.ChangeCheckScope())
                {
                    studio.filming.numOfFrames = EditorGUILayout.IntField("Number of Frames", studio.filming.numOfFrames);
                    if (studio.filming.numOfFrames < 1)
                        studio.filming.numOfFrames = 1;

                    if (check.changed)
                    {
                        DiscardSampling();
                        studio.filming.simulatedIndex = 0;
                    }
                }

                if (!EditorApplication.isPlaying)
                {
                    if (Model.IsMeshModel(SelectedModel) && selectedAnimation != null) // SelectedModel is not null
                    {
                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            studio.filming.simulatedIndex = EditorGUILayout.IntSlider("Simulate",
                                studio.filming.simulatedIndex, 0, studio.filming.numOfFrames - 1);

                            if (check.changed)
                            {
                                float frameRatio = 0.0f;
                                if (studio.filming.simulatedIndex > 0 && studio.filming.simulatedIndex < studio.filming.numOfFrames)
                                    frameRatio = (float)studio.filming.simulatedIndex / (float)(studio.filming.numOfFrames - 1);

                                MeshModel meshModel = Model.AsMeshModel(SelectedModel);
                                float frameTime = meshModel.GetTimeForRatio(selectedAnimation.clip, frameRatio);
                                meshModel.Simulate(selectedAnimation, new Frame(studio.filming.simulatedIndex, frameTime));
                            }
                        }
                    }
                }

                if (!EditorApplication.isPlaying)
                {
                    studio.filming.delay = EditorGUILayout.DoubleField("Delay", studio.filming.delay);
                    if (studio.filming.delay < 0.0)
                        studio.filming.delay = 0.0;
                }
            }
        }

        private string GetParticleExtractorCompatibilityIssue(Model model)
        {
            ParticleExtractor particleExtractor = studio.extraction.com as ParticleExtractor;
            if (particleExtractor == null || !Model.IsParticleModel(model))
            {
                ClearParticleCompatibilityCache();
                return null;
            }

            if (hasCachedParticleCompatibilityIssue &&
                cachedParticleCompatibilityModel == model &&
                cachedParticleCompatibilityMode == particleExtractor.ExtractionMode)
                return cachedParticleCompatibilityIssue;

            cachedParticleCompatibilityModel = model;
            cachedParticleCompatibilityMode = particleExtractor.ExtractionMode;
            cachedParticleCompatibilityIssue = particleExtractor.GetCompatibilityIssue(model);
            hasCachedParticleCompatibilityIssue = true;

            return cachedParticleCompatibilityIssue;
        }

        private void ClearParticleCompatibilityCache()
        {
            cachedParticleCompatibilityModel = null;
            cachedParticleCompatibilityIssue = null;
            hasCachedParticleCompatibilityIssue = false;
        }

        private int CountIncompatibleParticleModels()
        {
            ParticleExtractor particleExtractor = studio.extraction.com as ParticleExtractor;
            if (particleExtractor == null)
                return 0;

            int incompatibleCount = 0;
            foreach (Model model in studio.model.list)
            {
                if (model == null || !model.IsReady() || !Model.IsParticleModel(model))
                    continue;

                if (!string.IsNullOrEmpty(particleExtractor.GetCompatibilityIssue(model)))
                    incompatibleCount++;
            }

            return incompatibleCount;
        }

        private ExtractionProfileContext BuildProfileContext(IList<Model> requestedModels, bool isDirectSaving, BakeScope bakeScope)
        {
            List<Model> bakedModels = GetBakeableModels(requestedModels);

            return new ExtractionProfileContext
            {
                sessionName = "Pixel Extraction Bake",
                scopeLabel = GetBakeScopeLabel(bakeScope),
                bakeMode = isDirectSaving ? "RuntimeBake" : "EditorBake",
                extractorName = studio.extraction.com != null ? studio.extraction.com.GetType().Name : "None",
                modelType = BuildModelType(bakedModels),
                requestedModelCount = requestedModels != null ? requestedModels.Count : 0,
                bakedModelCount = bakedModels.Count,
                targetAnimationCount = GetTargetAnimationCount(bakeScope, bakedModels),
                usesSelectedFrames = UsesSelectedFrames(bakeScope),
                frameCount = GetTargetFrameCount(bakeScope),
                viewCount = studio.view.checkedSubViews.Count,
                resolutionWidth = studio.filming.resolution.width,
                resolutionHeight = studio.filming.resolution.height,
                trimmingOn = studio.triming.on,
                unifySize = studio.triming.ShouldUnifySize(),
                packingOn = studio.packing.on,
                makeNormalMap = studio.CanMakeNormalMap(),
                isDirectSaving = isDirectSaving,
                shadowType = studio.shadow.type,
                gpuMode = EngineConstants.gpuMode,
                startedAt = DateTime.Now
            };
        }

        private List<Model> GetBakeableModels(IList<Model> requestedModels)
        {
            List<Model> bakedModels = new List<Model>();
            if (requestedModels == null)
                return bakedModels;

            foreach (Model model in requestedModels)
            {
                if (model == null)
                    continue;

                if (CanBakeModel(model))
                    bakedModels.Add(model);
            }

            return bakedModels;
        }

        private bool CanBakeModel(Model model)
        {
            if (model == null || !model.IsReady())
                return false;

            return string.IsNullOrEmpty(GetParticleExtractorCompatibilityIssue(model));
        }

        private int GetTargetAnimationCount(BakeScope bakeScope, IList<Model> bakedModels)
        {
            switch (bakeScope)
            {
                case BakeScope.SelectedAnimation:
                case BakeScope.SelectedFrames:
                case BakeScope.RuntimeSampleSave:
                    return Model.IsMeshModel(SelectedModel) ? 1 : -1;
                case BakeScope.SelectedModel:
                    return -1;
                case BakeScope.SelectedModelAllAnimations:
                    return CountMeshAnimations(bakedModels);
                case BakeScope.AllModels:
                    return HasMeshAnimationTargets(bakedModels) ? CountMeshAnimations(bakedModels) : -1;
                default:
                    return -1;
            }
        }

        private bool HasMeshAnimationTargets(IList<Model> models)
        {
            if (models == null)
                return false;

            foreach (Model model in models)
            {
                if (Model.IsMeshModel(model))
                    return true;
            }

            return false;
        }

        private bool HasParticleModelInList(IList<Model> models)
        {
            if (models == null)
                return false;

            foreach (Model model in models)
            {
                if (Model.IsParticleModel(model))
                    return true;
            }

            return false;
        }

        private int CountMeshAnimations(IList<Model> models)
        {
            if (models == null)
                return 0;

            int animationCount = 0;
            foreach (Model model in models)
            {
                if (!Model.IsMeshModel(model))
                    continue;

                MeshModel meshModel = Model.AsMeshModel(model);
                if (meshModel == null || meshModel.animations == null)
                    continue;

                foreach (MeshAnimation animation in meshModel.animations)
                {
                    if (animation != null && animation.clip != null)
                        animationCount++;
                }
            }

            return animationCount;
        }

        private int GetTargetFrameCount(BakeScope bakeScope)
        {
            return UsesSelectedFrames(bakeScope) && studio.sampling != null
                ? studio.sampling.selectedFrames.Count
                : studio.filming.numOfFrames;
        }

        private bool UsesSelectedFrames(BakeScope bakeScope)
        {
            switch (bakeScope)
            {
                case BakeScope.SelectedFrames:
                case BakeScope.RuntimeSampleSave:
                    return true;
                default:
                    return false;
            }
        }

        private string GetBakeScopeLabel(BakeScope bakeScope)
        {
            switch (bakeScope)
            {
                case BakeScope.SelectedFrames:
                    return "Selected Frames";
                case BakeScope.SelectedAnimation:
                    return "Selected Animation";
                case BakeScope.SelectedModelAllAnimations:
                    return "Selected Model / All Animations";
                case BakeScope.SelectedModel:
                    return "Selected Model";
                case BakeScope.AllModels:
                    return "All Ready Models";
                case BakeScope.RuntimeSampleSave:
                    return "Sampled Texture Save";
                default:
                    return "Unknown";
            }
        }

        private string BuildModelType(IList<Model> modelList)
        {
            if (modelList == null || modelList.Count == 0)
                return "None";

            bool hasMeshModel = false;
            bool hasParticleModel = false;

            foreach (Model model in modelList)
            {
                if (Model.IsMeshModel(model))
                    hasMeshModel = true;
                else if (Model.IsParticleModel(model))
                    hasParticleModel = true;
            }

            if (hasMeshModel && hasParticleModel)
                return "Mixed";
            if (hasMeshModel)
                return "Mesh";
            if (hasParticleModel)
                return "Particle";

            return modelList[0] != null ? modelList[0].GetType().Name : "Unknown";
        }

        private void DrawSamplingFields()
        {
            if (SelectedModel == null)
                return;

            if (Model.IsMeshModel(SelectedModel) && selectedAnimation == null)
            {
                EditorGUILayout.HelpBox("No mesh animation selected.", MessageType.Info);
                return;
            }

            string particleCompatibilityIssue = GetParticleExtractorCompatibilityIssue(SelectedModel);
            if (!string.IsNullOrEmpty(particleCompatibilityIssue))
            {
                EditorGUILayout.HelpBox(particleCompatibilityIssue, MessageType.Warning);
                return;
            }

            if (DrawingHelper.DrawWideButton("Sample"))
            {
                ResumeIfPlayModePaused();

                studio.filming.simulatedIndex = 0;

                HideSelectorAndViewer();

                HideAllModels();
                SelectedModel.gameObject.SetActive(true);
                SetUpCameraBeforeCapturing();
                TileHelper.HideAllTiles();

                if (Model.IsMeshModel(SelectedModel))
                    sampler = new MeshSampler(SelectedModel, selectedAnimation, studio);
                else if (Model.IsParticleModel(SelectedModel))
                    sampler = new ParticleSampler(SelectedModel, studio);

                sampler.SampleFrames(() =>
                {
                    RestoreAllModels();
                    SetUpCameraAfterCapturing();
                    TileHelper.UpdateTileToModel(SelectedModel, studio);

                    if (sampler.IsCancelled)
                        DiscardSampling();
                    else
                        ShowSelectorAndPreviewer();

                    sampler = null;
                });
            }

            if (studio.sampling == null)
                return;

            if (DrawingHelper.DrawWideButton(studio.sampling.selectedFrames.Count + " frame(s) selected."))
                ShowSelectorAndPreviewer();
        }

        public void ShowSelectorAndPreviewer()
        {
            if (FrameSelector.instance != null || AnimationPreviewer.instance != null)
                return;

            FrameSelector selector = ScriptableWizard.DisplayWizard<FrameSelector>("Frame Selector");
            if (selector != null)
                selector.SetInfo(studio);

            AnimationPreviewer previewer = ScriptableWizard.DisplayWizard<AnimationPreviewer>("Animation Previewer");
            if (previewer != null)
                previewer.SetInfo(studio, SelectedModel);
        }

        public void HideSelectorAndViewer()
        {
            if (FrameSelector.instance != null)
                FrameSelector.instance.Close();

            if (AnimationPreviewer.instance != null)
                AnimationPreviewer.instance.Close();
        }

        private void DrawTrimmingFields()
        {
            if (!DrawGroupOrPass("Trimming", ref studio.triming.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                studio.triming.on = EditorGUILayout.Toggle("Trim", studio.triming.on);
                if (studio.triming.on)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        studio.triming.margin = EditorGUILayout.IntField("Margin", studio.triming.margin);
                        if (studio.triming.margin < 0)
                        {
                            int absMargin = Mathf.Abs(studio.triming.margin);
                            if (absMargin > studio.filming.resolution.width / 2)
                                studio.triming.margin = -(studio.filming.resolution.width / 2);
                            if (absMargin > studio.filming.resolution.height / 2)
                                studio.triming.margin = -(studio.filming.resolution.height / 2);
                        }

                        studio.triming.unifySize = EditorGUILayout.Toggle("Unify Size", studio.triming.unifySize);
                    }
                }
            }
        }

        private void DrawPackingFields()
        {
            if (!DrawGroupOrPass("Packing", ref studio.packing.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                studio.packing.on = EditorGUILayout.Toggle("Pack", studio.packing.on);

                if (studio.packing.on)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        studio.packing.method = (PackingMethod)EditorGUILayout.EnumPopup("Method", studio.packing.method);

                        using (new EditorGUI.IndentLevelScope())
                        {
                            if (studio.packing.method == PackingMethod.Optimized)
                                studio.packing.maxAtlasSizeIndex = EditorGUILayout.Popup("Max Size", studio.packing.maxAtlasSizeIndex, studio.atlasSizes);
                            else if (studio.packing.method == PackingMethod.InOrder)
                                studio.packing.minAtlasSizeIndex = EditorGUILayout.Popup("Min Size", studio.packing.minAtlasSizeIndex, studio.atlasSizes);
                            else if (studio.packing.method == PackingMethod.ByColumn)
                            {
                                studio.packing.columnCount = EditorGUILayout.IntField("Column Count", studio.packing.columnCount);
                                if (studio.packing.columnCount < 1) studio.packing.columnCount = 1;
                            }
                            else if (studio.packing.method == PackingMethod.ByRow)
                            {
                                studio.packing.rowCount = EditorGUILayout.IntField("Row Count", studio.packing.rowCount);
                                if (studio.packing.rowCount < 1) studio.packing.rowCount = 1;
                            }
                        }

                        studio.packing.padding = EditorGUILayout.IntField("Padding", studio.packing.padding);
                        if (studio.packing.padding < 0)
                            studio.packing.padding = 0;

                        Vector2Int[] sampledPackingTextureSizes;
                        if (TryGetSampledPackingTextureSizes(out sampledPackingTextureSizes))
                            PackingSizeHelper.ClampPackingSizeIndex(studio, sampledPackingTextureSizes);
                    }
                }
            }
        }

        private bool TryGetSampledPackingTextureSizes(out Vector2Int[] textureSizes)
        {
            textureSizes = null;

            if (studio.sampling == null || studio.sampling.selectedFrames == null || studio.sampling.selectedFrames.Count == 0)
            {
                ClearCachedPackingTextureSizes();
                return false;
            }

            if (studio.sampling.rawMainTextures == null)
            {
                ClearCachedPackingTextureSizes();
                return false;
            }

            int frameHash = GetSelectedFrameHash();
            if (cachedPackingTextureSizes != null
                && cachedPackingSampling == studio.sampling
                && cachedPackingTrimmingOn == studio.triming.on
                && cachedPackingUnifySize == studio.triming.ShouldUnifySize()
                && cachedPackingMargin == studio.triming.margin
                && cachedPackingFrameHash == frameHash)
            {
                textureSizes = cachedPackingTextureSizes;
                return true;
            }

            List<Vector2Int> sampledTextureSizes = new List<Vector2Int>();
            for (int i = 0; i < studio.sampling.selectedFrames.Count; i++)
            {
                int frameIndex = studio.sampling.selectedFrames[i].index;
                if (frameIndex < 0 || frameIndex >= studio.sampling.rawMainTextures.Length)
                    continue;

                Texture2D texture = studio.sampling.rawMainTextures[frameIndex];
                if (texture == null)
                    continue;

                sampledTextureSizes.Add(new Vector2Int(texture.width, texture.height));
            }

            if (sampledTextureSizes.Count == 0)
            {
                ClearCachedPackingTextureSizes();
                return false;
            }

            textureSizes = sampledTextureSizes.ToArray();
            cachedPackingSampling = studio.sampling;
            cachedPackingTextureSizes = textureSizes;
            cachedPackingTrimmingOn = studio.triming.on;
            cachedPackingUnifySize = studio.triming.ShouldUnifySize();
            cachedPackingMargin = studio.triming.margin;
            cachedPackingFrameHash = frameHash;
            return true;
        }

        private void ClearCachedPackingTextureSizes()
        {
            cachedPackingSampling = null;
            cachedPackingTextureSizes = null;
            cachedPackingTrimmingOn = false;
            cachedPackingUnifySize = false;
            cachedPackingMargin = 0;
            cachedPackingFrameHash = 0;
        }

        private int GetSelectedFrameHash()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + studio.sampling.selectedFrames.Count;
                for (int i = 0; i < studio.sampling.selectedFrames.Count; i++)
                    hash = hash * 31 + studio.sampling.selectedFrames[i].index;
                return hash;
            }
        }

        // The three pixel-art post-processing passes share one collapsible group and
        // one box, matching the engine's PostProcessor pipeline order
        // (pixelation -> outline -> palette).
        private void DrawPostProcessingFields()
        {
            if (!DrawGroupOrPass("Post-Processing", ref studio.postProcessing.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                DrawPixelationSubsection();
                EditorGUILayout.Space();
                DrawOutlineSubsection();
                EditorGUILayout.Space();
                DrawPaletteSubsection();
            }
        }

        private void DrawPixelationSubsection()
        {
            studio.postProcessing.pixelation.on = EditorGUILayout.Toggle("Pixelate", studio.postProcessing.pixelation.on);
            if (studio.postProcessing.pixelation.on)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    studio.postProcessing.pixelation.scale = EditorGUILayout.IntSlider("Downscale",
                        studio.postProcessing.pixelation.scale, PixelationProperty.MIN_SCALE, PixelationProperty.MAX_SCALE);
                }

                int pixelationScale = studio.postProcessing.pixelation.GetActiveScale();
                int captureWidth = studio.filming.resolution.width * pixelationScale;
                int captureHeight = studio.filming.resolution.height * pixelationScale;
                int maxCaptureSize = SystemInfo.maxTextureSize;
                if (captureWidth > maxCaptureSize || captureHeight > maxCaptureSize)
                {
                    EditorGUILayout.HelpBox(string.Format(
                        "Capture resolution becomes {0}x{1} (Resolution x Downscale), which exceeds the maximum render texture size ({2}). Lower Resolution or Downscale.",
                        captureWidth, captureHeight, maxCaptureSize), MessageType.Warning);
                }
            }
        }

        private void DrawOutlineSubsection()
        {
            studio.postProcessing.outline.on = EditorGUILayout.Toggle("Outline", studio.postProcessing.outline.on);
            if (studio.postProcessing.outline.on)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    // Alpha is hidden: the outline is always painted opaque
                    // (see OutlinePostProcessor), so an alpha slider here would
                    // only mislead.
                    studio.postProcessing.outline.color = EditorGUILayout.ColorField(
                        new GUIContent("Color"), studio.postProcessing.outline.color,
                        showEyedropper: true, showAlpha: false, hdr: false);
                }

                // The outline is same-size: it paints into the transparent
                // border around the silhouette, so that border must stay >= 1px
                // at the final (post-pixelation) resolution or the outline is
                // clipped at the frame edge.
                int pixelationScale = studio.postProcessing.pixelation.GetActiveScale();
                if (studio.triming.on)
                {
                    // Trimming margin is in capture-space pixels, divided by the
                    // downscale, so warn when margin < downscale (final border
                    // would be < 1px).
                    if (studio.triming.margin < pixelationScale)
                    {
                        EditorGUILayout.HelpBox(string.Format(
                            "Trimming margin ({0}) is smaller than the pixelation downscale ({1}), so the trimmed frame keeps less than 1px of border at the final resolution and the outline may be clipped at the frame edge. Increase Trimming margin to at least {1}.",
                            studio.triming.margin, pixelationScale), MessageType.Warning);
                    }
                }
                else
                {
                    // Without trimming the whole capture frame is kept, so we
                    // can't know at edit time whether the silhouette touches an
                    // edge; just flag the risk.
                    EditorGUILayout.HelpBox(
                        "Trimming is off, so there is no added border. If the silhouette reaches the frame edge, its outline will be clipped there. Enable Trimming (with margin >= downscale) or keep the model clear of the frame edge.",
                        MessageType.Info);
                }
            }
        }

        // Cache of the palette-texture resolution so we don't decode the image on
        // every inspector repaint: re-resolve only when the assigned texture changes.
        private Texture2D paletteTextureCacheKey = null;
        private int paletteTextureResolvedCount = 0;

        private void DrawPaletteSubsection()
        {
            studio.postProcessing.palette.on = EditorGUILayout.Toggle("Quantize", studio.postProcessing.palette.on);
            if (!studio.postProcessing.palette.on)
                return;

            using (new EditorGUI.IndentLevelScope())
            {
                studio.postProcessing.palette.source = (PaletteSource)EditorGUILayout.EnumPopup("Source", studio.postProcessing.palette.source);

                if (studio.postProcessing.palette.source == PaletteSource.ColorList)
                    DrawPaletteColorListSource();
                else
                    DrawPaletteTextureSource();

                EditorGUILayout.Space();

                studio.postProcessing.palette.dither = EditorGUILayout.Toggle("Dither", studio.postProcessing.palette.dither);
                if (studio.postProcessing.palette.dither)
                {
                    studio.postProcessing.palette.ditherStrength = EditorGUILayout.Slider("Strength",
                        studio.postProcessing.palette.ditherStrength, 0f, PaletteQuantizeProperty.MAX_DITHER_STRENGTH);

                    // The Bayer pattern is anchored to texture coordinates, so a
                    // trimmed silhouette that shifts between frames can make the
                    // dither shimmer slightly relative to the model. A documented
                    // v1 limitation (see PalettePostProcessor); flag it here so it
                    // isn't mistaken for a bug.
                    EditorGUILayout.HelpBox(
                        "Dither is anchored to texture coordinates, so it may shimmer slightly across animation frames when trimming shifts the silhouette. (v1 limitation)",
                        MessageType.Info);
                }
            }
        }

        private void DrawPaletteColorListSource()
        {
            DrawPaletteColorList();

            // Judge on the resolved palette (same helper the bake and the texture
            // source use), not the raw list count, so duplicate/transparent entries
            // don't trigger a false cap warning or hide an empty result. The color
            // list is small, so resolving each repaint is cheap enough to skip caching.
            int resolved = PaletteHelper.Resolve(studio.postProcessing.palette).Length;
            if (resolved == 0)
            {
                EditorGUILayout.HelpBox(
                    "The palette is empty, so quantization does nothing. Add at least one color.",
                    MessageType.Warning);
            }
            else if (resolved >= PaletteHelper.MAX_COLORS)
            {
                EditorGUILayout.HelpBox(string.Format(
                    "The palette reached the {0}-color cap; additional distinct colors are dropped.",
                    PaletteHelper.MAX_COLORS), MessageType.Warning);
            }
        }

        private void DrawPaletteTextureSource()
        {
            Texture2D texture = EditorGUILayout.ObjectField(
                "Palette Texture", studio.postProcessing.palette.texture, typeof(Texture2D), false) as Texture2D;
            studio.postProcessing.palette.texture = texture;

            if (texture == null)
            {
                paletteTextureCacheKey = null;
                paletteTextureResolvedCount = 0;
                EditorGUILayout.HelpBox(
                    "No palette texture assigned, so quantization does nothing. Its distinct pixels become the palette.",
                    MessageType.Warning);
                return;
            }

            // Resolve through the same helper the bake uses, but only when the
            // texture reference changes, so repaint stays cheap.
            if (texture != paletteTextureCacheKey)
            {
                paletteTextureCacheKey = texture;
                paletteTextureResolvedCount = PaletteHelper.Resolve(studio.postProcessing.palette).Length;
            }

            if (paletteTextureResolvedCount == 0)
            {
                EditorGUILayout.HelpBox(
                    "This texture yields no usable palette colors (all transparent, or it couldn't be decoded / read), so quantization does nothing. Use a readable PNG/JPEG of opaque swatches.",
                    MessageType.Warning);
            }
            else
            {
                string note = string.Format("Palette: {0} distinct color(s).", paletteTextureResolvedCount);
                if (paletteTextureResolvedCount >= PaletteHelper.MAX_COLORS)
                {
                    note += string.Format(" Capped at {0}; a texture with many unique colors (e.g. a photo) is a poor fixed palette.", PaletteHelper.MAX_COLORS);
                    EditorGUILayout.HelpBox(note, MessageType.Warning);
                }
                else
                {
                    EditorGUILayout.HelpBox(note, MessageType.Info);
                }
            }
        }

        private void DrawPaletteColorList()
        {
            List<Color> colors = studio.postProcessing.palette.colors;

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Colors", GUILayout.Width(EditorGUIUtility.labelWidth));
                if (GUILayout.Button("+", GUILayout.Width(24)))
                {
                    Color last = colors.Count > 0 ? colors[colors.Count - 1] : Color.white;
                    last.a = 1f;
                    colors.Add(last);
                }
                using (new EditorGUI.DisabledScope(colors.Count == 0))
                {
                    if (GUILayout.Button("-", GUILayout.Width(24)))
                        colors.RemoveAt(colors.Count - 1);
                }
            }

            using (new EditorGUI.IndentLevelScope())
            {
                for (int i = 0; i < colors.Count; ++i)
                {
                    // Alpha is irrelevant: the palette maps RGB only and is forced
                    // opaque when resolved, so hide the alpha channel here.
                    colors[i] = EditorGUILayout.ColorField(
                        new GUIContent($"Color {i}"), colors[i],
                        showEyedropper: true, showAlpha: false, hdr: false);
                }
            }
        }

        private void DrawOutputFields()
        {
            if (!DrawGroupOrPass("Output", ref studio.output.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                if (studio.packing.on)
                {
                    MeshModel selectedMeshModel = Model.IsMeshModel(SelectedModel) ? Model.AsMeshModel(SelectedModel) : null;
                    bool isStaticMeshModel = selectedMeshModel != null && !selectedMeshModel.HasValidAnimation();

                    studio.output.makeAnimationClip = EditorGUILayout.Toggle("Make Animation Clip", studio.output.makeAnimationClip);
                    if (studio.output.makeAnimationClip)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            bool hasParticleModel = HasParticleModelInList(studio.model.list);
                            bool isParticleModel = Model.IsParticleModel(SelectedModel);
                            if (hasParticleModel)
                            {
                                studio.output.matchOriginalSpeed = EditorGUILayout.Toggle(
                                    "Match Original Speed", studio.output.matchOriginalSpeed);

                                if (!isParticleModel)
                                {
                                    EditorGUILayout.HelpBox(
                                        "Applies to particle models when baking, including Bake All.",
                                        MessageType.Info);
                                }
                            }

                            bool lockManualTiming = studio.output.ShouldMatchOriginalSpeed(SelectedModel);
                            using (new EditorGUI.DisabledScope(lockManualTiming))
                            {
                                AnimationPreviewer.DrawFrameRateField(ref studio.output.frameRate);
                                AnimationPreviewer.DrawIntervalField(ref studio.output.frameInterval);
                            }

                            if (lockManualTiming)
                            {
                                float keyframeInterval = studio.output.GetAnimationKeyframeInterval(
                                    SelectedModel, studio.filming.numOfFrames);
                                float effectiveFps = keyframeInterval > 0f ? 1f / keyframeInterval : 0f;
                                EditorGUILayout.HelpBox(string.Format(
                                    "Keyframe timing follows Duration / Number of Frames ({0:0.###}s per frame, ~{1:0.#} fps).",
                                    keyframeInterval, effectiveFps), MessageType.Info);
                            }
                        }
                    }

                    studio.output.makeAnimatorController = EditorGUILayout.Toggle("Make Animator Controller", studio.output.makeAnimatorController);

                    if (studio.output.makeAnimatorController)
                    {
                        if (!studio.output.makeAnimationClip)
                        {
                            EditorGUILayout.HelpBox("Make Animation Clip is off, so animator states will be created without motion. " +
                                "Enable Make Animation Clip to bind baked clips to the controller.", MessageType.Warning);
                        }

                        if (selectedMeshModel != null && !isStaticMeshModel && selectedMeshModel.referenceController == null)
                        {
                            EditorGUILayout.HelpBox("The selected model has no Reference Controller, so no Animator Controller will be created for it. " +
                                "Assign a Reference Controller to the model.", MessageType.Warning);
                        }
                    }

                    if (isStaticMeshModel && (studio.output.makeAnimationClip || studio.output.makeAnimatorController))
                    {
                        EditorGUILayout.HelpBox("The selected model has no valid animation. " +
                            "Animation Clip and Animator Controller are not created for static models.", MessageType.Info);
                    }
                }

                studio.output.makePrefab = EditorGUILayout.Toggle("Make Prefab", studio.output.makePrefab);
                if (studio.output.makePrefab)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        studio.output.prefab = EditorGUILayout.ObjectField("Prefab", studio.output.prefab, typeof(GameObject), false) as GameObject;

                        if (studio.output.prefab)
                        {
                            using (new EditorGUI.IndentLevelScope())
                            {
                                if (studio.output.prefabBuilder == null)
                                {
                                    studio.output.prefabBuilder = DrawingHelper.DrawValidatedObjectField(
                                        "Prefab Builder",
                                        studio.output.prefabBuilder,
                                        typeof(PrefabBuilder),
                                        false,
                                        MessageType.Warning,
                                        "Prefab is assigned, but Prefab Builder is empty. Assign a builder if the prefab needs custom binding.") as PrefabBuilder;
                                }
                                else
                                {
                                    studio.output.prefabBuilder = EditorGUILayout.ObjectField("Prefab Builder",
                                        studio.output.prefabBuilder, typeof(PrefabBuilder), false) as PrefabBuilder;
                                }
                            }
                        }

                        if (Model.IsMeshModel(SelectedModel))
                        {
                            studio.output.isCompactCollider = EditorGUILayout.Toggle("Compact Collider", studio.output.isCompactCollider);

                            studio.output.makeLocationPrefab = EditorGUILayout.Toggle("Make Location Prefab", studio.output.makeLocationPrefab);
                            if (studio.output.makeLocationPrefab)
                            {
                                using (new EditorGUI.IndentLevelScope())
                                {
                                    studio.output.locationPrefab = EditorGUILayout.ObjectField("Location Prefab",
                                        studio.output.locationPrefab, typeof(GameObject), false) as GameObject;
                                }
                            }
                        }
                    }
                }

                if (Model.IsMeshModel(SelectedModel))
                {
                    using (new EditorGUI.DisabledScope(studio.shadow.isShadowOnly))
                    {
                        studio.output.makeNormalMap = EditorGUILayout.Toggle("Make Normal Map", studio.output.makeNormalMap);

                        if (studio.output.makeNormalMap)
                        {
                            using (new EditorGUI.IndentLevelScope())
                            {
                                studio.output.bindNormalMapAsSecondaryTexture = EditorGUILayout.Toggle(
                                    "Bind As Secondary Texture", studio.output.bindNormalMapAsSecondaryTexture);
                            }
                        }
                    }

                    if (studio.shadow.isShadowOnly)
                        EditorGUILayout.HelpBox("Normal Map is unavailable while Shadow Only is enabled.", MessageType.Info);

                    studio.output.makeMaterial = EditorGUILayout.Toggle("Make Material", studio.output.makeMaterial);
                    if (studio.output.makeMaterial)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            if (studio.output.material == null)
                            {
                                studio.output.material = DrawingHelper.DrawValidatedObjectField(
                                    "Material",
                                    studio.output.material,
                                    typeof(Material),
                                    false,
                                    MessageType.Warning,
                                    "Material is empty. A default material will be created if possible.") as Material;
                            }
                            else
                            {
                                studio.output.material = EditorGUILayout.ObjectField("Material", studio.output.material, typeof(Material), false) as Material;
                            }

                            if (studio.output.material != null)
                            {
                                using (new EditorGUI.IndentLevelScope())
                                {
                                    if (studio.output.materialBuilder == null)
                                    {
                                        studio.output.materialBuilder = DrawingHelper.DrawValidatedObjectField(
                                            "Material Builder",
                                            studio.output.materialBuilder,
                                            typeof(MaterialBuilder),
                                            false,
                                            MessageType.Warning,
                                            "Material is assigned, but Material Builder is empty. Assign a builder if the material needs custom texture binding.") as MaterialBuilder;
                                    }
                                    else
                                    {
                                        studio.output.materialBuilder = EditorGUILayout.ObjectField("Material Builder",
                                            studio.output.materialBuilder, typeof(MaterialBuilder), false) as MaterialBuilder;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        private void DrawDirectoryFields()
        {
            if (!DrawGroupOrPass("Directory", ref studio.dir.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                // Drawn before the path preview so the preview reflects the new
                // value in the same OnInspectorGUI pass (no one-frame stale label).
                studio.dir.deterministicOutput = EditorGUILayout.Toggle("Fixed Path", studio.dir.deterministicOutput);

                EditorGUILayout.LabelField("Export Path:");

                {
                    int assetRootIndex = studio.dir.exportPath.IndexOf("/Assets/");
                    if (assetRootIndex > 0)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            string rootPath = studio.dir.exportPath.Substring(assetRootIndex);

                            string oneModelPath = "One Model → ";
                            oneModelPath += rootPath;
                            oneModelPath += studio.dir.deterministicOutput ? "/[Model]/" : "/[Model]_[YYMMDD_hhmmss]/";
                            EditorGUILayout.LabelField(oneModelPath, EditorStyles.miniLabel);

                            string allModelsPath = "All Models → ";
                            allModelsPath += rootPath;
                            allModelsPath += studio.dir.deterministicOutput ? "/[Model]/" : "/[YYMMDD_hhmmss]/#_[Model]/";
                            EditorGUILayout.LabelField(allModelsPath, EditorStyles.miniLabel);
                        }
                    }
                }

                string title = "Choose a directory under Assets";
                if (DrawingHelper.DrawMiddleButton(title, 250))
                {
                    string selectedPath = EditorUtility.SaveFolderPanel(title, Application.dataPath, "Output");
                    if (selectedPath != null && selectedPath.Length > 0)
                        studio.dir.exportPath = selectedPath;
                    GUIUtility.ExitGUI();
                }
            }
        }

        private void DrawNamingFields()
        {
            if (!DrawGroupOrPass("Naming", ref studio.naming.opened))
                return;

            using (new EditorGUILayout.VerticalScope(EditorConstants.GROUP_BOX_STYLE))
            {
                EditorGUILayout.LabelField("File Name:");
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        string fileName = "";
                        fileName += studio.naming.fileNamePrefix;
                        fileName += "[Model]";

                        string prefabName = "Prefab → " + fileName + ".prefab";
                        EditorGUILayout.LabelField(prefabName, EditorStyles.miniLabel);

                        string othersName = "Others → " + fileName + "_[Animation]_[View]";
                        if (!studio.packing.on)
                            othersName += "_#";
                        if (studio.CanMakeNormalMap())
                            othersName += "(_normal)";
                        othersName += ".*";
                        EditorGUILayout.LabelField(othersName, EditorStyles.miniLabel);

                        using (var check = new EditorGUI.ChangeCheckScope())
                        {
                            studio.naming.fileNamePrefix = EditorGUILayout.TextField("Prefix", studio.naming.fileNamePrefix);

                            if (check.changed)
                                studio.naming.fileNamePrefix = PathHelper.SanitizeFileName(studio.naming.fileNamePrefix);
                        }
                    }
                }

                EditorGUILayout.LabelField("Sprite Name:");
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        string spriteName = "";
                        if (studio.naming.useModelPrefixForSprite)
                            spriteName += "[Model]_";
                        spriteName += "#";
                        EditorGUILayout.LabelField(spriteName, EditorStyles.miniLabel);
                        studio.naming.useModelPrefixForSprite = EditorGUILayout.Toggle("Model Name Prefix", studio.naming.useModelPrefixForSprite);
                    }
                }
            }
        }

        private void DrawBakingFields()
        {
            if (SelectedModel != null && SelectedModel.IsReady())
            {
                string particleCompatibilityIssue = GetParticleExtractorCompatibilityIssue(SelectedModel);
                if (!string.IsNullOrEmpty(particleCompatibilityIssue))
                {
                    EditorGUILayout.HelpBox(particleCompatibilityIssue, MessageType.Warning);
                }
                else if (Model.IsMeshModel(SelectedModel))
                {
                    string title;
                    MeshModel meshModel = Model.AsMeshModel(SelectedModel);

                    if (selectedAnimation != null && selectedAnimation.clip != null)
                    {
                        Sampling sampling = studio.sampling;
                        if (sampling != null && sampling.selectedFrames.Count == 0)
                        {
                            EditorGUILayout.HelpBox("No selected frames after sampling.", MessageType.Info);
                        }
                        else // sampling == null || sampling.selectedFrames.Count > 0
                        {
                            if (EditorApplication.isPlaying && sampling != null)
                            {
                                if (DrawingHelper.DrawWideButton("Save the sampled textures"))
                                {
                                    bakingModels.Clear();
                                    bakingModels.Add(SelectedModel);
                                    ExecuteToBake(true, BakeScope.RuntimeSampleSave);
                                }
                            }

                            title = sampling != null ? "Bake the selected frames" : "Bake the selected animation";
                            if (DrawingHelper.DrawWideButton(title))
                            {
                                bakingModels.Clear();
                                bakingModels.Add(SelectedModel);

                                meshModel.UpdateAnimationStateNames();
                                List<MeshAnimation> animBackups = meshModel.animations;
                                List<MeshAnimation> tempAnims = new List<MeshAnimation>();
                                tempAnims.Add(selectedAnimation);
                                meshModel.animations = tempAnims;

                                BakeScope bakeScope = sampling != null ? BakeScope.SelectedFrames : BakeScope.SelectedAnimation;
                                ExecuteToBake(false, bakeScope, () =>
                                {
                                    meshModel.animations = animBackups;
                                });
                            }
                        }
                    }

                    title = "Bake the selected model";
                    if (meshModel.animations.Count > 0)
                        title += " with its all animations.";
                    if (DrawingHelper.DrawWideButton(title))
                    {
                        bakingModels.Clear();
                        bakingModels.Add(SelectedModel);
                        ExecuteToBake(false, BakeScope.SelectedModelAllAnimations);
                    }
                }
                else
                {
                    Sampling sampling = studio.sampling;
                    if (sampling != null && sampling.selectedFrames.Count == 0)
                    {
                        EditorGUILayout.HelpBox("No selected frames after sampling.", MessageType.Info);
                    }
                    else // sampling == null || sampling.selectedFrames.Count > 0
                    {
                        if (EditorApplication.isPlaying && sampling != null)
                        {
                            if (DrawingHelper.DrawWideButton("Save the sampled textures"))
                            {
                                bakingModels.Clear();
                                bakingModels.Add(SelectedModel);
                                ExecuteToBake(true, BakeScope.RuntimeSampleSave);
                            }
                        }

                        string title = sampling != null ? "Bake the selected frames" : "Bake the selected model";
                        if (DrawingHelper.DrawWideButton(title))
                        {
                            bakingModels.Clear();
                            bakingModels.Add(SelectedModel);
                            BakeScope bakeScope = sampling != null ? BakeScope.SelectedFrames : BakeScope.SelectedModel;
                            ExecuteToBake(false, bakeScope);
                        }
                    }
                }
            }

            int meshModelCount = 0;
            int particleModelCount = 0;
            foreach (Model model in studio.model.list)
            {
                if (model == null)
                    continue;
                if (Model.IsMeshModel(model))
                    meshModelCount++;
                else if (Model.IsParticleModel(model))
                    particleModelCount++;
            }

            if (meshModelCount > 0 && particleModelCount > 0)
            {
                EditorGUILayout.HelpBox("Can't bake multiple types of model at the same time.", MessageType.Info);
            }
            else
            {
                int incompatibleParticleModelCount = CountIncompatibleParticleModels();
                if (incompatibleParticleModelCount > 0)
                {
                    EditorGUILayout.HelpBox(
                        string.Format(
                            "{0} model(s) will be skipped during Bake all models because the selected extractor mode is incompatible.",
                            incompatibleParticleModelCount),
                        MessageType.Warning);
                }

                if (DrawingHelper.DrawWideButton("Bake all models"))
                {
                    bakingModels.Clear();
                    foreach (Model model in studio.model.list)
                    {
                        if (model != null && model.IsReady())
                            bakingModels.Add(model);
                    }
                    Debug.Assert(bakingModels.Count > 0);

                    ExecuteToBake(false, BakeScope.AllModels);
                }
            }
        }

        // a Console "Error Pause" from a failed run leaves Play Mode paused; player frames
        // then never advance, so the next capture run would wait on a frozen simulation
        private static void ResumeIfPlayModePaused()
        {
            if (EditorApplication.isPlaying && EditorApplication.isPaused)
                EditorApplication.isPaused = false;
        }

        private void ExecuteToBake(bool isDirectSaving, BakeScope bakeScope, CompletionCallback completion = null)
        {
            ResumeIfPlayModePaused();

            studio.filming.simulatedIndex = 0;
            HideSelectorAndViewer();

            HideAllModels();
            SetUpCameraBeforeCapturing();
            TileHelper.HideAllTiles();

            ExtractionProfiler.BeginSession(BuildProfileContext(bakingModels, isDirectSaving, bakeScope));

            batcher = new Batcher(bakingModels, studio, isDirectSaving);
            batcher.Batch(() =>
            {
                ExtractionProfileSession finishedProfileSession = ExtractionProfiler.EndSession();
                if (finishedProfileSession != null)
                    Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", ExtractionProfileFormatter.FormatSummary(finishedProfileSession));

                batcher = null;

                EditorUtility.SetDirty(studio.gameObject);

                RestoreAllModels();
                SetUpCameraAfterCapturing();

                if (studio.view.rotationType == RotationType.Camera)
                    CameraHelper.LocateMainCameraToModel(SelectedModel, studio, CurrentTurnAngle);
                else if (studio.view.rotationType == RotationType.Model)
                    RotateAllModelsTo(CurrentTurnAngle);

                ShadowHelper.LocateShadowToModel(SelectedModel, studio);
                if (Model.IsMeshModel(SelectedModel))
                    ShadowHelper.ScaleMatteField(Model.AsMeshModel(SelectedModel), studio.shadow.obj, studio.lit);

                TileHelper.UpdateTileToModel(SelectedModel, studio);

                completion?.Invoke();
            });
        }

        // Builds the SubView (view name + rotation callback) for sub-view index i from
        // the serialized view settings. Shared by the inspector View section loop and
        // the headless rebuild so the naming/rotation rule lives in one place. Assumes
        // studio.view.unitTurnAngle is set and i is within subViewToggles bounds.
        private SubView MakeSubView(int i)
        {
            float subViewTurnAngle = studio.view.unitTurnAngle * i;
            float turnAngle = studio.view.baseTurnAngle + subViewTurnAngle;
            int intTurnAngle = Mathf.RoundToInt(turnAngle);
            string viewName = (studio.view.subViewToggles[i].name.Length > 0) ? studio.view.subViewToggles[i].name : (intTurnAngle + "deg");

            void ApplyView(Model model)
            {
                if (model == null)
                    return;

                if (studio.view.rotationType == RotationType.Camera)
                {
                    CameraHelper.LocateMainCameraToModel(model, studio, turnAngle);
                }
                else if (studio.view.rotationType == RotationType.Model)
                {
                    if (Model.IsMeshModel(model))
                        Model.AsMeshModel(model).currentAngle = turnAngle;
                    model.RotateTo(turnAngle);
                }
            }

            return new SubView(intTurnAngle, viewName, ApplyView);
        }

        // checkedSubViews is normally rebuilt every OnInspectorGUI pass and carries a
        // non-serializable func delegate (ApplyView), so a headless bake (no GUI) must
        // rebuild it from the serialized view settings before baking. The Mathf.Min
        // guard tolerates a subViewToggles array shorter than size (unlike the inspector,
        // which keeps them synced).
        private void RebuildCheckedSubViewsForHeadless()
        {
            if (studio.view.subViewToggles == null)
                return;

            studio.view.unitTurnAngle = 360f / studio.view.size;

            List<SubView> checkedSubViews = new List<SubView>();
            int count = Mathf.Min(studio.view.size, studio.view.subViewToggles.Length);
            for (int i = 0; i < count; i++)
            {
                if (studio.view.subViewToggles[i].check)
                    checkedSubViews.Add(MakeSubView(i));
            }
            studio.view.checkedSubViews = checkedSubViews;
        }

        // Headless entry used by HeadlessBaker (-executeMethod / CI). Reuses the same
        // private setup/restore helpers as the inspector bake, but drives the Batcher
        // synchronously so it finishes before the calling method returns, and does a
        // minimal scene restore only (no preview-oriented shadow/tile/camera reposition,
        // which depend on SelectedModel and are irrelevant headlessly).
        internal (int succeeded, int skipped, bool failed) BakeAllHeadlessSync()
        {
            RebuildCheckedSubViewsForHeadless();

            bakingModels.Clear();
            foreach (Model model in studio.model.list)
            {
                if (model != null && model.IsReady())
                    bakingModels.Add(model);
            }

            if (bakingModels.Count == 0)
            {
                Debug.LogWarning("[ABS] Headless bake: no ready models to bake.");
                return (0, 0, false);
            }

            studio.filming.simulatedIndex = 0;
            HideAllModels();
            if (!SetUpCameraBeforeCapturing())
            {
                Debug.LogError("[ABS] Headless bake failed: no main camera (tag 'MainCamera') in the scene.");
                RestoreAllModels();
                return (0, 0, true);
            }
            TileHelper.HideAllTiles();

            ExtractionProfiler.BeginSession(BuildProfileContext(bakingModels, false, BakeScope.AllModels));

            Batcher headlessBatcher = new Batcher(bakingModels, studio, false);
            headlessBatcher.RunSynchronously(() =>
            {
                ExtractionProfileSession finishedProfileSession = ExtractionProfiler.EndSession();
                if (finishedProfileSession != null)
                    Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", ExtractionProfileFormatter.FormatSummary(finishedProfileSession));

                EditorUtility.SetDirty(studio.gameObject);
            });

            (int, int, bool) result = (headlessBatcher.SucceededCount, headlessBatcher.SkippedCount, headlessBatcher.HadFailure);

            RestoreAllModels();
            SetUpCameraAfterCapturing();

            return result;
        }

        private bool DrawGroupOrPass(string name, ref bool opened)
        {
            Rect groupRect = EditorGUILayout.BeginVertical(); EditorGUILayout.EndVertical();

            Texture arrowTex = opened ? ArrowDownTexture : ArrowRightTexture;
            if (arrowTex != null)
            {
                float plusY = opened ? 10 : 5;
                Rect arrowRect = new Rect(groupRect.x - arrowTex.width - 2, groupRect.y + plusY, arrowTex.width, arrowTex.height);
                GUI.DrawTexture(arrowRect, arrowTex);

                if (Event.current.type == EventType.MouseDown)
                {
                    const int MARGIN = 5;
                    arrowRect.x -= MARGIN;
                    arrowRect.y -= MARGIN;
                    arrowRect.width += MARGIN * 2;
                    arrowRect.height += MARGIN * 2;
                    
                    if (Event.current.mousePosition.x >= arrowRect.x && Event.current.mousePosition.x <= arrowRect.x + arrowRect.width &&
                        Event.current.mousePosition.y >= arrowRect.y && Event.current.mousePosition.y <= arrowRect.y + arrowRect.height)
                    {
                        opened = !opened;
                        Event.current.Use();
                    }
                }
            }
            else
            {
                opened = true;
            }

            if (opened)
            {
                return true;
            }
            else
            {
                using (var scope = new EditorGUILayout.VerticalScope())
                {
                    Rect rect = scope.rect;

                    DrawingHelper.FillRect(rect, EditorGUIUtility.isProSkin ? darkGreenColor : lightGreenColor);

                    GUIStyle headerStyle = new GUIStyle();
                    headerStyle.alignment = TextAnchor.MiddleCenter;
                    headerStyle.fontSize = 12;
                    headerStyle.fontStyle = FontStyle.Bold;
                    headerStyle.normal.textColor = EditorGUIUtility.isProSkin ? Color.white : Color.black;
                    EditorGUILayout.LabelField(name, headerStyle);

                    if (Event.current.type == EventType.MouseDown)
                    {
                        if (Event.current.mousePosition.x >= rect.x && Event.current.mousePosition.x <= rect.x + rect.width &&
                            Event.current.mousePosition.y >= rect.y && Event.current.mousePosition.y <= rect.y + rect.height)
                        {
                            opened = true;
                            Event.current.Use();
                        }
                    }
                }

                return false;
            }
        }

        private void RotateAllModelsTo(float turnAngle)
        {
            foreach (Model model in studio.model.list)
            {
                if (model == null)
                    continue;

                if (Model.IsMeshModel(model))
                    Model.AsMeshModel(model).currentAngle = turnAngle;

                model.RotateTo(turnAngle);
            }
        }

        private void HideAllModels()
        {
            modelActivationBackup.Clear();

            Model[] allModels = Resources.FindObjectsOfTypeAll<Model>();
            foreach (Model model in allModels)
            {
                if (!modelActivationBackup.ContainsKey(model))
                {
                    modelActivationBackup.Add(model, model.gameObject.activeSelf);
                    model.gameObject.SetActive(false);
                }
            }
        }

        private void RestoreAllModels()
        {
            foreach (KeyValuePair<Model, bool> pair in modelActivationBackup)
                pair.Key.gameObject.SetActive(pair.Value);
        }

        private bool SetUpCameraBeforeCapturing()
        {
            SetUpCameraAfterCapturing();

            Camera mainCamera = Camera.main;
            if (mainCamera == null)
                return false;

            capturingCamera = mainCamera;
            cameraClearFlagsBackup = mainCamera.clearFlags;
            cameraBackgroundColorBackup = mainCamera.backgroundColor;
            cameraTargetTextureBackup = mainCamera.targetTexture;

            mainCamera.clearFlags = CameraClearFlags.SolidColor;

            int pixelationScale = studio.postProcessing.pixelation.GetActiveScale();
            capturingRenderTexture = new RenderTexture(studio.filming.resolution.width * pixelationScale,
                studio.filming.resolution.height * pixelationScale, 24, RenderTextureFormat.ARGB32);
            mainCamera.targetTexture = capturingRenderTexture;

            Type hdrpCameraType = ExtractionHelper.GetHdrpCameraType();
            if (hdrpCameraType != null)
            {
                Component hdrpCameraComponent = mainCamera.gameObject.GetComponent(hdrpCameraType);
                if (hdrpCameraComponent != null)
                {
                    FieldInfo hdrpCameraClearColorModeField = hdrpCameraType.GetField("clearColorMode");
                    if (hdrpCameraClearColorModeField != null)
                    {
                        hdrpCameraClearColorModeBackup = hdrpCameraClearColorModeField.GetValue(hdrpCameraComponent);

                        Type hdrpClearColorModeEnumA = Type.GetType(
                            "UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData+ClearColorMode, " +
                            "Unity.RenderPipelines.HighDefinition.Runtime",
                            false, true
                        );
                        Type hdrpClearColorModeEnumB = Type.GetType(
                            "UnityEngine.Experimental.Rendering.HDPipeline.HDAdditionalCameraData+ClearColorMode, " +
                            "Unity.RenderPipelines.HighDefinition.Runtime",
                            false, true
                        );
                        Type hdrpClearColorModeEnum = hdrpClearColorModeEnumA ?? hdrpClearColorModeEnumB;

                        object hdrpClearColorMode = null;
                        if (hdrpClearColorModeEnum != null)
                        {
                            try
                            {
                                hdrpClearColorMode = Enum.Parse(hdrpClearColorModeEnum, "Color");
                            }
                            catch (Exception) { }

                            if (hdrpClearColorMode == null)
                            {
                                try
                                {
                                    hdrpClearColorMode = Enum.Parse(hdrpClearColorModeEnum, "BackgroundColor");
                                }
                                catch (Exception) { }
                            }
                        }

                        if (hdrpClearColorMode != null)
                            hdrpCameraClearColorModeField.SetValue(hdrpCameraComponent, hdrpClearColorMode);
                    }

                    FieldInfo hdrpCameraBackgroundColorHdrField = hdrpCameraType.GetField("backgroundColorHDR");
                    if (hdrpCameraBackgroundColorHdrField != null)
                        hdrpCameraBackgroundColorHdrBackup = hdrpCameraBackgroundColorHdrField.GetValue(hdrpCameraComponent);
                }
            }

            return true;
        }

        private void SetUpCameraAfterCapturing()
        {
            try
            {
                RestoreCameraAfterCapturing();
            }
            finally
            {
                ReleaseCapturingRenderTexture();
            }
        }

        private void RestoreCameraAfterCapturing()
        {
            Camera mainCamera = capturingCamera;
            if (mainCamera == null)
                return;

            mainCamera.clearFlags = cameraClearFlagsBackup;
            mainCamera.backgroundColor = cameraBackgroundColorBackup;
            mainCamera.targetTexture = cameraTargetTextureBackup;

            Type hdrpCameraType = ExtractionHelper.GetHdrpCameraType();
            if (hdrpCameraType != null)
            {
                Component hdrpCameraComponent = mainCamera.gameObject.GetComponent(hdrpCameraType);
                if (hdrpCameraComponent != null)
                {
                    FieldInfo hdrpCameraClearColorModeField = hdrpCameraType.GetField("clearColorMode");
                    hdrpCameraClearColorModeField?.SetValue(hdrpCameraComponent, hdrpCameraClearColorModeBackup);

                    FieldInfo hdrpCameraBackgroundColorHdrField = hdrpCameraType.GetField("backgroundColorHDR");
                    hdrpCameraBackgroundColorHdrField?.SetValue(hdrpCameraComponent, hdrpCameraBackgroundColorHdrBackup);
                }
            }

            capturingCamera = null;
            cameraTargetTextureBackup = null;
        }

        private void ReleaseCapturingRenderTexture()
        {
            if (capturingRenderTexture == null)
                return;

            if (RenderTexture.active == capturingRenderTexture)
                RenderTexture.active = null;

            Camera activeCamera = capturingCamera != null ? capturingCamera : Camera.main;
            if (activeCamera != null && activeCamera.targetTexture == capturingRenderTexture)
                activeCamera.targetTexture = cameraTargetTextureBackup;

            capturingRenderTexture.Release();
            DestroyImmediate(capturingRenderTexture);
            capturingRenderTexture = null;
        }

        private void SetPreviewTexture(Texture2D texture)
        {
            if (previewTexture != texture)
                DestroyGeneratedTexture(previewTexture);

            previewTexture = texture;
            ClearScaledPreviewTexture();
        }

        private void ClearPreviewTextures()
        {
            DestroyGeneratedTexture(previewTexture);
            previewTexture = null;
            ClearScaledPreviewTexture();
        }

        private void ClearScaledPreviewTexture()
        {
            DestroyGeneratedTexture(scaledPreviewTexture);
            scaledPreviewTexture = null;
            scaledPreviewWidth = 0;
            scaledPreviewHeight = 0;
        }

        private void DestroyGeneratedTexture(Texture2D texture)
        {
            TextureHelper.DestroyTempTexture(texture);
        }

        // Frees the current sampling's textures before dropping the reference, so a
        // resample / model change does not leak the previous frames' native memory.
        private void DiscardSampling()
        {
            studio.sampling?.Destroy();
            studio.sampling = null;
        }

        private void UpdatePreviewTexture()
        {
            if (SelectedModel == null)
                return;
            if (sampler != null || batcher != null)
                return;

            previewUpdatedInCurrentInspector = true;

            bool modelsHidden = false;
            bool cameraSetUp = false;
            bool tilesHidden = false;

            try
            {
                HideAllModels();
                modelsHidden = true;
                SelectedModel.gameObject.SetActive(true);
                cameraSetUp = SetUpCameraBeforeCapturing();
                if (!cameraSetUp)
                    return;
                TileHelper.HideAllTiles();
                tilesHidden = true;

                Texture2D capturedTex = CapturingHelper.CapturePixelsManagingShadow(SelectedModel, studio).texture;
                Texture2D previewTex = capturedTex;
                Texture2D normalTex = null;

                if (studio.CanMakeNormalMap() && studio.preview.isNormalMap)
                {
                    float rotX = studio.view.slopeAngle;
                    float rotY = studio.view.rotationType == RotationType.Camera ? CurrentTurnAngle : 0;
                    normalTex = CapturingHelper.CapturePixelsForNormal(SelectedModel, rotX, rotY, studio.shadow.obj);
                }

                if (studio.triming.on)
                {
                    Vector3 screenPos = capturingCamera.WorldToScreenPoint(SelectedModel.GetPivotPosition());
                    PixelVector pivot2D = new PixelVector(screenPos);

                    PixelBound texBound = new PixelBound();
                    if (!TextureHelper.GetPixelBound(previewTex, pivot2D, texBound))
                    {
                        texBound.min.x = pivot2D.x - 1;
                        texBound.max.x = pivot2D.x + 1;
                        texBound.min.y = pivot2D.y - 1;
                        texBound.max.y = pivot2D.y + 1;
                    }

                    pivot2D.SubtractWithMargin(texBound.min, studio.triming.margin);

                    Texture2D trimmedPreviewTex = TextureHelper.TrimTexture(previewTex, texBound, studio.triming.margin, EngineConstants.CLEAR_COLOR32);
                    if (trimmedPreviewTex != previewTex)
                        DestroyGeneratedTexture(previewTex);
                    previewTex = trimmedPreviewTex;

                    if (normalTex != null)
                    {
                        Texture2D trimmedNormalTex = TextureHelper.TrimTexture(normalTex, texBound, studio.triming.margin, EngineConstants.NORMALMAP_COLOR32, true);
                        if (trimmedNormalTex != normalTex)
                            DestroyGeneratedTexture(normalTex);
                        normalTex = trimmedNormalTex;
                    }
                }

                if (normalTex != null)
                {
                    if (previewTex != normalTex)
                        DestroyGeneratedTexture(previewTex);
                    previewTex = normalTex;
                }

                SetPreviewTexture(previewTex);
            }
            finally
            {
                if (modelsHidden)
                    RestoreAllModels();
                if (cameraSetUp || capturingCamera != null || capturingRenderTexture != null)
                    SetUpCameraAfterCapturing();
                if (tilesHidden && SelectedModel != null)
                    TileHelper.UpdateTileToModel(SelectedModel, studio);
            }
        }

        public override bool HasPreviewGUI()
        {
            if (EditorApplication.isPlaying)
                return false;
            if (studio == null)
                return false;
            if (sampler != null || batcher != null)
                return false;
            return studio.preview.on && Model.IsMeshModel(SelectedModel);
        }

        public override GUIContent GetPreviewTitle()
        {
            return new GUIContent("Preview");
        }

        public override void OnPreviewGUI(Rect rect, GUIStyle background)
        {
            if (rect.width <= 1 || rect.height <= 1)
                return;

            if (previewTexture == null)
                return;

            Rect scaledRect = PreviewHelper.ScalePreviewRect(previewTexture, rect);
            int scaledWidth = Mathf.Max(1, (int)scaledRect.width);
            int scaledHeight = Mathf.Max(1, (int)scaledRect.height);
            if (scaledPreviewTexture == null || scaledPreviewWidth != scaledWidth || scaledPreviewHeight != scaledHeight)
            {
                ClearScaledPreviewTexture();
                scaledPreviewTexture = TextureHelper.ScaleTexture(previewTexture, scaledWidth, scaledHeight);
                scaledPreviewWidth = scaledWidth;
                scaledPreviewHeight = scaledHeight;
            }

            if (studio.preview.backgroundType == PreviewBackgroundType.Checker)
            {
                EditorGUI.DrawTextureTransparent(scaledRect, scaledPreviewTexture);
            }
            else if (studio.preview.backgroundType == PreviewBackgroundType.SingleColor)
            {
                EditorGUI.DrawRect(scaledRect, studio.preview.backgroundColor);
                GUI.DrawTexture(scaledRect, scaledPreviewTexture);
            }

            EditorGUI.LabelField(rect, string.Format("{0} X {1}", previewTexture.width, previewTexture.height), EditorStyles.whiteLabel);
        }
    }
}
