using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace ABS
{
    // Public, scriptable entry points for baking without the inspector — usable from
    // editor scripts or Unity batch mode:
    //
    //   Unity -batchmode -projectPath <repo> \
    //     -executeMethod ABS.HeadlessBaker.BakeAllInScene \
    //     --absScene Assets/SpriteBakingStudio/Demo/Studio.unity -quit
    //
    // Combine with the deterministic output option (#324) for idempotent CI re-bakes.
    public static class HeadlessBaker
    {
        private const string SceneArg = "--absScene";

        // -executeMethod target: opens the scene given by "--absScene <path>" (falls
        // back to the currently open scene if omitted), then bakes all ready models.
        public static void BakeAllInScene()
        {
            string scenePath = GetCommandLineArg(SceneArg);
            if (!string.IsNullOrEmpty(scenePath))
            {
                // Validate up front so an invalid --absScene fails with a clear, greppable
                // message and exit code rather than a generic OpenScene exception.
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                {
                    Debug.LogErrorFormat("[ABS] Scene not found at '{0}' (expected a scene asset path under Assets/).", scenePath);
                    MaybeExitBatchMode(1);
                    return;
                }

                Debug.LogFormat("[ABS] Opening scene '{0}' for headless bake.", scenePath);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    Debug.LogErrorFormat("[ABS] Failed to open scene '{0}'.", scenePath);
                    MaybeExitBatchMode(1);
                    return;
                }
            }

            BakeAll();
        }

        // Bakes all ready models of the Studio in the currently open scene.
        // Returns a process exit code (0 = success; 1 = a bake failed OR nothing was
        // baked) and, in batch mode, terminates the editor with that code so CI can gate.
        public static int BakeAll()
        {
            int exitCode = 0;
            try
            {
                Studio studio = UnityEngine.Object.FindObjectOfType<Studio>();
                if (studio == null)
                {
                    Debug.LogError("[ABS] Headless bake failed: no Studio found in the open scene.");
                    exitCode = 1;
                }
                else
                {
                    exitCode = RunBake(studio);
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[ABS] Headless bake threw an exception:");
                Debug.LogException(e);
                exitCode = 1;
            }

            MaybeExitBatchMode(exitCode);
            return exitCode;
        }

        // Developer aid: runs the exact headless path (CreateEditor + synchronous drive)
        // from the editor so it can be exercised/regression-tested without a batch run.
        // Filed under the project's "Developer" submenu because it is not an end-user
        // feature — the inspector "Bake all models" button is the normal in-editor path,
        // and this synchronous drive blocks the editor until the bake finishes.
        [MenuItem("Assets/" + EngineConstants.PROJECT_NAME + "/Developer/Bake All (Headless)")]
        private static void BakeAllMenu()
        {
            BakeAll();
        }

        private static int RunBake(Studio studio)
        {
            StudioEditor editor = Editor.CreateEditor(studio) as StudioEditor;
            if (editor == null)
            {
                Debug.LogError("[ABS] Headless bake failed: could not create StudioEditor.");
                return 1;
            }

            try
            {
                (int succeeded, int skipped, bool failed) = editor.BakeAllHeadlessSync();

                // Treat "nothing was baked" as a failure for CI: an empty model list or
                // every model failing IsReady()/being skipped is almost always a setup
                // mistake (wrong scene, models not ready) that should not pass silently.
                bool nothingBaked = succeeded == 0;
                string status = failed ? "FAILED (see errors above)"
                    : nothingBaked ? (skipped > 0
                        ? "nothing baked (all models skipped) → treated as failure"
                        : "nothing baked (no ready models) → treated as failure")
                    : "no failures";

                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null,
                    "[ABS] Bake all finished: {0} succeeded, {1} skipped, {2}.",
                    succeeded, skipped, status);

                return (failed || nothingBaked) ? 1 : 0;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
            }
        }

        private static void MaybeExitBatchMode(int exitCode)
        {
            if (Application.isBatchMode)
                EditorApplication.Exit(exitCode);
        }

        private static string GetCommandLineArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; ++i)
            {
                if (args[i] == name)
                    return args[i + 1];
            }
            return null;
        }
    }
}
