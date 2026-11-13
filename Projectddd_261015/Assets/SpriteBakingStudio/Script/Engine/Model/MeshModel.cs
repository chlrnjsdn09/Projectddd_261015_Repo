using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor.Animations;
#endif

namespace ABS
{
    [Serializable]
    public class MeshAnimation
    {
        public AnimationClip clip;
        public int stateIndex;
        public string stateName;
        public bool isLooping = true;
        public AnimationCustomizer customizer;
    }

    public enum PivotType
    {
        Bottom = 0,
        Center
    }

    public class MeshModel : Model
    {
        public Renderer mainRenderer;

        public PivotType pivotType = PivotType.Bottom;

        public Transform rootBone = null;
        public bool fixToOrigin = false;
        public bool fixToGround = false;

        public List<MeshAnimation> animations = new List<MeshAnimation>();

        public int animIndex = 0;

#if UNITY_EDITOR
        public AnimatorController referenceController;
        public AnimatorController outputController;
#endif

        public float currentAngle = 0.0f;

        public override Vector3 ComputedCenter
        {
            get
            {
                Vector3 position = GetPosition();

                float x = position.x;
                float z = position.z;

                float y = 0;
                if (pivotType == PivotType.Center)
                    y = position.y;
                else if (pivotType == PivotType.Bottom)
                    y = GetBounds().center.y;

                return new Vector3(x, y, z);
            }
        }

        public override Vector3 ComputedBottom
        {
            get
            {
                Vector3 position = GetPosition();

                float x = position.x;
                float z = position.z;

                float y = 0;
                if (!isGroundPivot)
                {
                    if (pivotType == PivotType.Center)
                        y = position.y - GetSize().y / 2.0f;
                    else if (pivotType == PivotType.Bottom)
                        y = position.y;
                }

                return new Vector3(x, y, z);
            }
        }

        public Bounds GetBounds()
        {
            return mainRenderer != null ? mainRenderer.bounds : new Bounds();
        }

        public override Vector3 GetSize()
        {
            return mainRenderer != null ? mainRenderer.bounds.size : Vector3.one;
        }

        public override Vector3 GetDynamicSize()
        {
            if (mainRenderer != null)
            {
                SkinnedMeshRenderer skinnedMeshRndr = mainRenderer as SkinnedMeshRenderer;
                if (skinnedMeshRndr != null)
                    return skinnedMeshRndr.localBounds.size;
            }
            return Vector3.one;
        }

        public override Vector3 GetMinPos()
        {
            return mainRenderer != null ? mainRenderer.bounds.min : Vector3.zero;
        }

        public override Vector3 GetExactMinPos()
        {
            if (mainRenderer != null)
            {
                SkinnedMeshRenderer skinnedMeshRndr = mainRenderer as SkinnedMeshRenderer;
                if (skinnedMeshRndr != null)
                    return skinnedMeshRndr.localBounds.min;
            }
            return Vector3.zero;
        }

        public override Vector3 GetMaxPos()
        {
            return mainRenderer != null ? mainRenderer.bounds.max : Vector3.zero;
        }

        public override Vector3 GetExactMaxPos()
        {
            if (mainRenderer != null)
            {
                SkinnedMeshRenderer skinnedMeshRndr = mainRenderer as SkinnedMeshRenderer;
                if (skinnedMeshRndr != null)
                    return skinnedMeshRndr.localBounds.max;
            }
            return Vector3.zero;
        }

        public void SetMainRenderer()
        {
            Renderer biggestRenderer = null;

            Renderer[] renderers = GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                Dictionary<float, Renderer> dic = new Dictionary<float, Renderer>();
                foreach (Renderer rndr in renderers)
                {
                    if (!dic.ContainsKey(rndr.bounds.size.sqrMagnitude))
                        dic.Add(rndr.bounds.size.sqrMagnitude, rndr);
                }
                var sortedDic = dic.OrderByDescending(obj => obj.Key);
                KeyValuePair<float, Renderer> biggest = sortedDic.ElementAt(0);
                biggestRenderer = biggest.Value;
            }

            if (biggestRenderer != null)
                mainRenderer = biggestRenderer;
        }

        public void AddAnimation(MeshAnimation anim)
        {
            bool assigned = false;
            for (int i = 0; i < animations.Count; ++i)
            {
                if (animations[i] == null || animations[i].clip == null)
                {
                    animations[i] = anim;
                    assigned = true;
                    break;
                }
            }

            if (!assigned)
                animations.Add(anim);
        }

        public void UpdateAnimationStateNames()
        {
#if UNITY_EDITOR
            if (referenceController != null)
            {
                ChildAnimatorState[] childAnimateStates = referenceController.layers[0].stateMachine.states;
                for (int i = 0; i < animations.Count; ++i)
                {
                    if (i < childAnimateStates.Length)
                        animations[i].stateName = childAnimateStates[i].state.name;
                }
            }
#endif
        }

        public List<MeshAnimation> GetValidAnimations()
        {
            List<MeshAnimation> validAnimations = new List<MeshAnimation>();
            foreach (MeshAnimation anim in animations)
            {
                if (anim.clip != null)
                    validAnimations.Add(anim);
            }

            return validAnimations;
        }

        public bool HasValidAnimation()
        {
            foreach (MeshAnimation anim in animations)
            {
                if (anim != null && anim.clip != null)
                    return true;
            }

            return false;
        }

        public override bool IsReady()
        {
            return mainRenderer != null;
        }

        public override bool IsTileAvailable()
        {
            return true;
        }

        public bool ShouldFixToOrigin()
        {
            return rootBone != null && fixToOrigin;
        }

        public bool IsSkinnedModel()
        {
            if (mainRenderer == null)
                return false;
            return mainRenderer is SkinnedMeshRenderer;
        }

        public float GetTimeForRatio(AnimationClip clip, float ratio)
        {
            return clip != null ? clip.length * ratio : 0;
        }

        // Frame fi lies at fi * length / (N-1), so N frames span [0, length] including the
        // clip end — the same timeline GetTimeForRatio produces in Edit Mode (#375). Play Mode
        // capture steps must use this interval or the two modes bake different pose sets.
        public float GetFrameInterval(AnimationClip clip, int numOfFrames)
        {
            if (clip == null)
                return 0;
            return numOfFrames > 1 ? clip.length / (numOfFrames - 1) : clip.length;
        }

        public void Simulate(MeshAnimation animation, Frame frame)
        {
            if (animation == null || animation.clip == null)
                return;

            Animator animator = GetComponentInChildren<Animator>();
            bool useAnimator = animator != null;

            Vector3 originalPosition = transform.position;
            Vector3 movedVector = Vector3.zero - originalPosition;
            if (useAnimator)
            {
                transform.position = Vector3.zero;
                Camera.main.transform.Translate(movedVector);
            }

            animation.clip.SampleAnimation(gameObject, frame.time);

            if (animation.customizer != null)
                animation.customizer.UpdateFrame(frame);

            if (useAnimator && currentAngle > float.Epsilon)
                RotateTo(currentAngle);

            if (ShouldFixToOrigin())
            {
                float bottomY = 0.0f;
                if (fixToGround)
                {
                    bottomY = float.MaxValue;
                    Transform[] transforms = rootBone.GetComponentsInChildren<Transform>();
                    foreach (Transform trsf in transforms)
                        bottomY = Mathf.Min(trsf.position.y, bottomY);
                }

                Vector3 translation = new Vector3(ComputedBottom.x - rootBone.position.x,
                                                  ComputedBottom.y - bottomY,
                                                  ComputedBottom.z - rootBone.position.z);
                rootBone.Translate(translation, Space.World);
            }

            if (useAnimator)
            {
                transform.position = originalPosition;
                Camera.main.transform.Translate(-movedVector);
            }
        }

        public void StopAndPlay(MeshAnimation meshAnim)
        {
            Animator animator = GetComponentInChildren<Animator>();
            Animation animation = GetComponentInChildren<Animation>();

            if (animator != null)
            {
                animator.Play("");
                animator.Play(meshAnim.stateName);
                // Play() only takes effect at the next Animator update, but the sampler
                // captures frame 0 in the same tick it calls StopAndPlay (#380) — force the
                // evaluation so the scene already holds the state's t=0 pose on return.
                animator.Update(0f);
            }
            else if (animation != null)
            {
                animation.Play(meshAnim.clip.name, PlayMode.StopAll);
                animation.Sample();
            }

            if (TryGetComponent<RuntimeInitializer>(out var runtimeInitializer))
                runtimeInitializer.Initialize();
        }

        public override void DrawGizmoMore()
        {
            float magnitude = GetSize().magnitude;

            Gizmos.color = Color.yellow;
            float sphereRadius = magnitude / 20.0f;
            Gizmos.DrawSphere(GetPosition(), sphereRadius);

            Gizmos.color = Color.magenta;
            Gizmos.DrawSphere(ComputedCenter, sphereRadius);

            Gizmos.color = Color.cyan;
            sphereRadius = magnitude / 40.0f;
            Gizmos.DrawSphere(GetPivotPosition(), sphereRadius);
        }
    }
}
