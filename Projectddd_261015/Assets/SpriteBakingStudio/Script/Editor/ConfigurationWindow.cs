using UnityEditor;

namespace ABS
{
    public class ConfigurationWindow : EditorWindow
    {
        public const string GPU_USE_KEY = "GpuUse";   // legacy bool toggle (pre 3-mode)
        public const string GPU_MODE_KEY = "GpuMode";

        [MenuItem("Assets/" + EngineConstants.PROJECT_NAME + "/Configuration")]
        public static void Init()
        {
            ConfigurationWindow window = GetWindow<ConfigurationWindow>("Configuration");
            window.Show();
        }

        void OnEnable()
        {
            UpdateGlobalVariables();
        }

        public static void UpdateGlobalVariables()
        {
            MigrateLegacyGpuUseKey();
            EngineConstants.gpuMode = (GpuMode)EditorPrefs.GetInt(GPU_MODE_KEY, (int)GpuMode.Auto);
        }

        // One-time migration of the legacy bool "GpuUse" to the 3-mode "GpuMode".
        // true -> ForceGpu, false -> CpuOnly preserves each existing user's
        // behavior; fresh installs (neither key set) fall through to the Auto
        // default in UpdateGlobalVariables. EditorPrefs is per-user/per-machine,
        // so this runs once per machine and the legacy key is dropped afterward.
        private static void MigrateLegacyGpuUseKey()
        {
            if (EditorPrefs.HasKey(GPU_MODE_KEY) || !EditorPrefs.HasKey(GPU_USE_KEY))
                return;

            GpuMode migrated = EditorPrefs.GetBool(GPU_USE_KEY) ? GpuMode.ForceGpu : GpuMode.CpuOnly;
            EditorPrefs.SetInt(GPU_MODE_KEY, (int)migrated);
            EditorPrefs.DeleteKey(GPU_USE_KEY);
        }

        void OnGUI()
        {
            Studio studio = FindAnyObjectByType<Studio>();
            if (studio == null)
            {
                EditorGUILayout.HelpBox("No Studio object", MessageType.Error);
                return;
            }

            using (var check = new EditorGUI.ChangeCheckScope())
            {
                EngineConstants.gpuMode = (GpuMode)EditorGUILayout.EnumPopup("GPU Mode", EngineConstants.gpuMode);

                if (check.changed)
                    EditorPrefs.SetInt(GPU_MODE_KEY, (int)EngineConstants.gpuMode);
            }
        }
    }
}
