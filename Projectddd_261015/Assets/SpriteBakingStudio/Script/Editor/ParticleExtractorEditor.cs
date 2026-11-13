using UnityEditor;
using UnityEngine;

namespace ABS
{
    [CustomEditor(typeof(ParticleExtractor))]
    public class ParticleExtractorEditor : Editor
    {
        private const string EXTRACTION_MODE_PROPERTY = "extractionMode";
        private const string BACKGROUND_RECONSTRUCTION_MODE_PROPERTY = "backgroundReconstructionMode";
        private const string BACKGROUND_COLOR_PROPERTY = "backgroundColor";
        private const string ALPHA_EXTRACTION_CHANNEL_PROPERTY = "alphaExtractionChannel";
        private const string ALPHA_THRESHOLD_PROPERTY = "alphaThreshold";
        private const string ALPHA_ADDING_CURVE_PROPERTY = "alphaAddingCurve";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            SerializedProperty extractionMode = serializedObject.FindProperty(EXTRACTION_MODE_PROPERTY);
            SerializedProperty backgroundReconstructionMode = serializedObject.FindProperty(BACKGROUND_RECONSTRUCTION_MODE_PROPERTY);
            SerializedProperty backgroundColor = serializedObject.FindProperty(BACKGROUND_COLOR_PROPERTY);
            SerializedProperty alphaExtractionChannel = serializedObject.FindProperty(ALPHA_EXTRACTION_CHANNEL_PROPERTY);
            SerializedProperty alphaThreshold = serializedObject.FindProperty(ALPHA_THRESHOLD_PROPERTY);
            SerializedProperty alphaAddingCurve = serializedObject.FindProperty(ALPHA_ADDING_CURVE_PROPERTY);

            if (extractionMode == null || alphaThreshold == null)
            {
                serializedObject.ApplyModifiedProperties();
                return;
            }

            EditorGUILayout.PropertyField(extractionMode);
            EditorGUILayout.PropertyField(alphaThreshold);

            ParticleExtractor.ParticleExtractionMode mode =
                (ParticleExtractor.ParticleExtractionMode)extractionMode.enumValueIndex;

            switch (mode)
            {
                case ParticleExtractor.ParticleExtractionMode.BackgroundReconstruction:
                    if (backgroundReconstructionMode != null)
                        EditorGUILayout.PropertyField(backgroundReconstructionMode);

                    ParticleExtractor.BackgroundReconstructionMode reconstructionMode =
                        backgroundReconstructionMode != null
                            ? (ParticleExtractor.BackgroundReconstructionMode)backgroundReconstructionMode.enumValueIndex
                            : ParticleExtractor.BackgroundReconstructionMode.BlackAndWhite;

                    if (reconstructionMode == ParticleExtractor.BackgroundReconstructionMode.BlackAndWhite)
                    {
                        EditorGUILayout.HelpBox(
                            "Captures the particle on black and white backgrounds, then reconstructs alpha-blended edges for more stable results.",
                            MessageType.Info);
                    }
                    else
                    {
                        EditorGUILayout.HelpBox(
                            "Legacy single-background reconstruction. Keeps the previous workflow for existing assets that depended on one background color.",
                            MessageType.Warning);

                        if (backgroundColor != null)
                            EditorGUILayout.PropertyField(backgroundColor);
                    }

                    if (alphaExtractionChannel != null)
                    {
                        string alphaChannelLabel =
                            reconstructionMode == ParticleExtractor.BackgroundReconstructionMode.BlackAndWhite
                                ? "Alpha Extraction Channel (MinDiff = max reconstructed alpha)"
                                : "Alpha Extraction Channel (MinDiff = brightest channel)";
                        string alphaChannelTooltip =
                            reconstructionMode == ParticleExtractor.BackgroundReconstructionMode.BlackAndWhite
                                ? "For BlackAndWhite mode, MinDiff keeps the legacy enum name but uses the largest reconstructed alpha across RGB to reduce halos."
                                : "For SingleBackground mode, MinDiff uses the brightest RGB channel from the captured pixel, which matches the legacy single-background heuristic.";
                        EditorGUILayout.PropertyField(
                            alphaExtractionChannel,
                            new GUIContent(alphaChannelLabel, alphaChannelTooltip));
                    }
                    if (alphaAddingCurve != null)
                        EditorGUILayout.PropertyField(alphaAddingCurve);
                    break;

                case ParticleExtractor.ParticleExtractionMode.PremultipliedAlpha:
                    EditorGUILayout.HelpBox(
                        "Use for Alpha or Premultiplied Alpha particle materials. For unsupported blend modes, Sample/Bake is disabled and Background Reconstruction is recommended.",
                        MessageType.Info);
                    break;

                case ParticleExtractor.ParticleExtractionMode.Additive:
                    EditorGUILayout.HelpBox(
                        "Use only for Additive particle materials. For unsupported blend modes, Sample/Bake is disabled and Background Reconstruction is recommended.",
                        MessageType.Info);
                    break;
            }

            serializedObject.ApplyModifiedProperties();
        }
    }
}
