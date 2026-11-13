using UnityEngine;
using UnityEditor;

namespace ABS
{
    [CustomEditor(typeof(ParticleModel)), CanEditMultipleObjects]
    public class ParticleModelEditor : ModelEditor
    {
        private ParticleModel model = null;

        void OnEnable()
        {
            model = target as ParticleModel;
        }

        public override void OnInspectorGUI()
        {
            GUI.changed = false;

            if (targets != null && targets.Length > 1)
                OnInspectorGUI_Multi();
            else if (model != null)
                OnInspectorGUI_Single();
        }

        private void OnInspectorGUI_Single()
        {
            Undo.RecordObject(model, "Particle Model");

            if (model.mainParticleSystem == null)
                model.SetMainParticleSystem();

            using (var check = new EditorGUI.ChangeCheckScope())
            {
                ParticleSystem mainParticleBackup = model.mainParticleSystem;
                if (model.mainParticleSystem == null)
                {
                    model.mainParticleSystem = DrawingHelper.DrawValidatedObjectField(
                        "Main Particle System",
                        model.mainParticleSystem,
                        typeof(ParticleSystem),
                        true,
                        MessageType.Error,
                        "Main Particle System is required. Assign a Particle System under this model.") as ParticleSystem;
                }
                else
                {
                    model.mainParticleSystem = EditorGUILayout.ObjectField("Main Particle System",
                        model.mainParticleSystem, typeof(ParticleSystem), true) as ParticleSystem;
                }

                if (model.mainParticleSystem != null && check.changed)
                {
                    if (model.HasChild(model.mainParticleSystem.transform))
                    {
                        model.isSizeChecked = false;
                    }
                    else
                    {
                        Debug.LogError(string.Format("{0} doesn't have {1}.", model.name, model.mainParticleSystem.name));
                        model.mainParticleSystem = mainParticleBackup;
                    }
                }   
            }

            if (model.mainParticleSystem != null)
                model.CheckSizeAndBounds();

            model.duration = DrawDurationField(model, out _);
            DrawSamplingDensityWarning(model);

            EditorGUILayout.Space();

            model.isGroundPivot = DrawGroundPivotField(model, out _);

            EditorGUILayout.Space();

            model.isProjectile = DrawProjectileField(model, out _);
            if (model.isProjectile)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    model.projectileVector = DrawProjectileVectorField(model, out _);
                }
            }

            EditorGUILayout.Space();

            model.isLooping = DrawLoopingField(model, out _);

            EditorGUILayout.Space();

            model.nameSuffix = DrawModelNameSuffix(model, out bool isNameSuffixChanged);
            if (isNameSuffixChanged)
                model.nameSuffix = PathHelper.SanitizeFileName(model.nameSuffix);

            EditorGUILayout.Space();

            if (DrawingHelper.DrawWideButton("Add to the model list"))
                AddToModelList(model);
        }

        protected void OnInspectorGUI_Multi()
        {
            EditorGUILayout.HelpBox("Displayed information is of the first selected model,\nbut any change affects all selected models.", MessageType.Info);

            ParticleModel[] models = new ParticleModel[targets.Length];

            for (int i = 0; i < models.Length; ++i)
                models[i] = targets[i] as ParticleModel;

            ParticleModel firstModel = models[0];

            float duration = DrawDurationField(firstModel, out bool isDurationChanged);
            DrawSamplingDensityWarning(firstModel, duration);

            EditorGUILayout.Space();

            bool isGroundPivot = DrawGroundPivotField(firstModel, out bool isGroundPivotChanged);

            EditorGUILayout.Space();

            bool isProjectile = DrawProjectileField(firstModel, out bool isProjectileChanged);

            bool isAllProjectile = true;
            foreach (Model model in models)
                isAllProjectile &= firstModel.isProjectile;

            Vector3 projectileVector = Vector3.forward;
            bool isProjectileVectorChanged = false;
            if (isAllProjectile)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    projectileVector = DrawProjectileVectorField(firstModel, out isProjectileVectorChanged);
                }
            }

            EditorGUILayout.Space();

            bool isLooping = DrawLoopingField(firstModel, out bool isLoopingChanged);

            bool isAllLooping = true;
            foreach (ParticleModel model in models)
                isAllLooping &= model.isLooping;

            EditorGUILayout.Space();

            string nameSuffix = DrawModelNameSuffix(firstModel, out bool isNameSuffixChanged);
            if (isNameSuffixChanged)
                nameSuffix = PathHelper.SanitizeFileName(nameSuffix);

            if (isDurationChanged || isGroundPivotChanged || isProjectileChanged ||
                isProjectileVectorChanged || isLoopingChanged || isNameSuffixChanged)
            {
                foreach (ParticleModel model in models)
                {
                    Undo.RecordObject(model, "Particle Model");
                    if (isDurationChanged)
                        model.duration = duration;
                    if (isGroundPivotChanged)
                        model.isGroundPivot = isGroundPivot;
                    if (isProjectileChanged)
                        model.isProjectile = isProjectile;
                    if (isProjectileVectorChanged)
                        model.projectileVector = projectileVector;
                    if (isLoopingChanged)
                        model.isLooping = isLooping;
                    if (isNameSuffixChanged)
                        model.nameSuffix = nameSuffix;
                }
            }

            Studio studio = FindAnyObjectByType<Studio>();
            if (studio == null)
                return;

            EditorGUILayout.Space();

            if (DrawingHelper.DrawWideButton("Add all to the model list"))
            {
                foreach (ParticleModel model in models)
                {
                    AddToModelList(model);

                    if (model.mainParticleSystem == null)
                        model.SetMainParticleSystem();
                    if (model.mainParticleSystem != null)
                        model.CheckSizeAndBounds();
                }
            }
        }

        private float DrawDurationField(ParticleModel model, out bool isChanged)
        {
            EditorGUI.BeginChangeCheck();
            float duration = EditorGUILayout.FloatField("Duration", model.duration);
            isChanged = EditorGUI.EndChangeCheck();

            return duration;
        }

        private void DrawSamplingDensityWarning(ParticleModel particleModel, float? durationOverride = null)
        {
            if (particleModel == null || particleModel.mainParticleSystem == null)
                return;

            float duration = durationOverride ?? particleModel.duration;
            if (duration <= 0f)
                return;

            Studio studio = FindAnyObjectByType<Studio>();
            if (studio == null || studio.filming.numOfFrames < 1)
                return;

            float captureInterval = duration / studio.filming.numOfFrames;
            float startLifetime = particleModel.mainParticleSystem.main.startLifetime.constantMax;
            if (startLifetime <= 0f)
                return;

            // Capture steps larger than ~1/4 of particle life lose frame-to-frame correspondence.
            if (captureInterval > startLifetime * 0.25f)
            {
                EditorGUILayout.HelpBox(string.Format(
                    "Capture interval ({0:0.###}s = Duration / Number of Frames) is large compared to Start Lifetime ({1:0.###}s). " +
                    "Duration defaults to Particle System main.duration (emission cycle), which is often longer than visible particle life. " +
                    "Increase Number of Frames or reduce Duration so motion reads clearly.",
                    captureInterval, startLifetime), MessageType.Warning);
            }
        }

        private bool DrawProjectileField(ParticleModel model, out bool isChanged)
        {
            EditorGUI.BeginChangeCheck();
            bool isProjectile = EditorGUILayout.Toggle("Projectile", model.isProjectile);
            isChanged = EditorGUI.EndChangeCheck();

            return isProjectile;
        }

        private Vector3 DrawProjectileVectorField(ParticleModel model, out bool isChanged)
        {
            EditorGUI.BeginChangeCheck();
            Vector3 projectileVector = EditorGUILayout.Vector3Field("Speed Vector", model.projectileVector);
            isChanged = EditorGUI.EndChangeCheck();

            return projectileVector;
        }

        private bool DrawLoopingField(ParticleModel model, out bool isChanged)
        {
            EditorGUI.BeginChangeCheck();
            bool isLooping = EditorGUILayout.Toggle("Looping", model.isLooping);
            isChanged = EditorGUI.EndChangeCheck();

            return isLooping;
        }
    }
}
