using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Collections.Generic;
using System.Linq;

namespace ABS
{
    public class AnimationFinder : EditorWindow
    {
        private MeshModel meshModel;
        private GameObject modelObject;

        private Dictionary<string, bool> clipSelections = new Dictionary<string, bool>();
        private Vector2 scrollPosition;
        private List<AnimationClip> availableClips = new List<AnimationClip>();
        private readonly string[] rootBoneNames = new string[] { "hip", "hips", "pelvis", "thorax", "Bip001" };
        private HashSet<AnimationClip> registeredClips;

        public static void ShowWindow(MeshModel meshModel)
        {
            AnimationFinder finder = GetWindow<AnimationFinder>("Animation Finder");
            finder.meshModel = meshModel;
            finder.modelObject = meshModel.gameObject;

            finder.Initialize();
        }

        private void Initialize()
        {
            UpdateAvailableClips();
            SetRootBone();
        }

        private void OnEnable()
        {
            Selection.selectionChanged += OnSelectionChanged;
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnSelectionChanged;
        }

        private void OnSelectionChanged()
        {
            MeshModel newMeshModel = Selection.activeGameObject.GetComponent<MeshModel>();
            if (newMeshModel != null)
            {
                meshModel = newMeshModel;
                modelObject = Selection.activeGameObject;
                Initialize();
                Repaint();
            }
        }

        private void OnGUI()
        {
            GUI.enabled = false;
            EditorGUILayout.ObjectField("Model Object", modelObject, typeof(GameObject), true);
            GUI.enabled = true;

            EditorGUILayout.Space();

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Animations found in the Controller:");

                if (GUILayout.Button("Refresh"))
                    UpdateAvailableClips();
            }

            if (availableClips.Count > 0)
            {
                scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
                {
                    foreach (var clip in availableClips)
                    {
                        bool isRegistered = registeredClips != null && registeredClips.Contains(clip);
                        bool prevEnabled = GUI.enabled;
                        if (isRegistered)
                            GUI.enabled = false;

                        bool currentValue = clipSelections.ContainsKey(clip.name) && clipSelections[clip.name];
                        clipSelections[clip.name] = EditorGUILayout.ToggleLeft(
                            $"{clip.name} ({clip.length:F2}s)",
                            currentValue
                        );

                        if (isRegistered)
                            clipSelections[clip.name] = false;

                        GUI.enabled = prevEnabled;
                    }

                    EditorGUILayout.Space();

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("All", GUILayout.Width(100)))
                        {
                            foreach (var clip in availableClips)
                            {
                                if (registeredClips == null || !registeredClips.Contains(clip))
                                    clipSelections[clip.name] = true;
                            }
                        }
                        if (GUILayout.Button("None", GUILayout.Width(100)))
                        {
                            foreach (var clip in availableClips)
                            {
                                clipSelections[clip.name] = false;
                            }
                        }
                    }
                }
                EditorGUILayout.EndScrollView();

                EditorGUILayout.Space();

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUI.enabled = clipSelections.Any(kvp => kvp.Value);
                    if (GUILayout.Button("Add the selected"))
                    {
                        AddSelectedAnimations();
                        UpdateAvailableClips();
                    }
                    if (GUILayout.Button("Add & Close"))
                    {
                        AddSelectedAnimations();
                        Close();
                    }
                    GUI.enabled = true;
                }
            }
        }

        private void SetRootBone()
        {
            Transform rootBone = null;

            Animator animator = modelObject.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
                rootBone = animator.GetBoneTransform(HumanBodyBones.Hips);

            if (rootBone == null)
            {
                foreach (string boneName in rootBoneNames)
                {
                    rootBone = FindBoneRecursive(modelObject.transform, boneName.ToLower());
                    if (rootBone != null)
                        break;
                }
            }

            if (rootBone != null)
            {
                Undo.RecordObject(meshModel, "Set Root Bone");
                meshModel.rootBone = rootBone;
                EditorUtility.SetDirty(meshModel);
            }
        }

        private Transform FindBoneRecursive(Transform current, string searchName)
        {
            if (current.name.ToLower().Contains(searchName))
                return current;

            foreach (Transform child in current)
            {
                var result = FindBoneRecursive(child, searchName);
                if (result != null)
                    return result;
            }

            return null;
        }

        private void UpdateAvailableClips()
        {
            clipSelections.Clear();
            availableClips.Clear();

            if (modelObject == null)
                return;

            Animator animator = modelObject.GetComponent<Animator>();
            if (animator == null || animator.runtimeAnimatorController == null)
                return;

            var controller = animator.runtimeAnimatorController as AnimatorController;
            if (controller == null)
                return;

            var uniqueClips = new HashSet<AnimationClip>();
            foreach (var layer in controller.layers)
                CollectClipsFromStateMachine(layer.stateMachine, uniqueClips);

            registeredClips = new HashSet<AnimationClip>(
                meshModel.GetValidAnimations().Where(a => a.clip != null).Select(a => a.clip)
            );

            foreach (var clip in uniqueClips)
            {
                availableClips.Add(clip);
                clipSelections[clip.name] = false;
            }

            availableClips.Sort((a, b) => string.Compare(a.name, b.name));
        }

        private void CollectClipsFromStateMachine(AnimatorStateMachine stateMachine, HashSet<AnimationClip> clips)
        {
            if (stateMachine == null) return;

            foreach (var state in stateMachine.states)
            {
                if (state.state != null && state.state.motion is AnimationClip clip)
                    clips.Add(clip);
            }

            foreach (var childMachine in stateMachine.stateMachines)
                CollectClipsFromStateMachine(childMachine.stateMachine, clips);
        }

        private void AddSelectedAnimations()
        {
            if (meshModel == null)
                return;

            Undo.RecordObject(meshModel, "Add Animations");

            int addedCount = 0;
            foreach (var clip in availableClips)
            {
                if (clipSelections[clip.name])
                {
                    MeshAnimation newAnim = new MeshAnimation();
                    newAnim.clip = clip;
                    meshModel.AddAnimation(newAnim);
                    addedCount++;
                }
            }

            EditorUtility.SetDirty(meshModel);
        }
    }
}
