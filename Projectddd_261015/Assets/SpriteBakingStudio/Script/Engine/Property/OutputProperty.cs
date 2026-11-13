using System;
using UnityEngine;

namespace ABS
{
	[Serializable]
	public class OutputProperty : PropertyBase
	{
		public bool makeAnimationClip = true;
		public int frameRate = 20;
		public int frameInterval = 1;
		// Particle only: use capture timing (duration / numOfFrames) instead of frameRate / frameInterval.
		public bool matchOriginalSpeed = true;
		public bool makeAnimatorController = false;
		public bool makePrefab = false;
        public GameObject prefab;
        public PrefabBuilder prefabBuilder;
        public bool isCompactCollider = false;
		public bool makeLocationPrefab = false;
		public GameObject locationPrefab;
		public bool makeNormalMap = false;
		public bool bindNormalMapAsSecondaryTexture = false;
		public bool makeMaterial = false;
		public Material material = null;
		public MaterialBuilder materialBuilder = null;

		public bool ShouldMakePrefab()
		{
            return makePrefab && prefab != null && prefabBuilder != null;
        }

		public bool ShouldMakeLocationPrefab()
        {
			return makeLocationPrefab && locationPrefab != null;
		}

		public bool ShouldMatchOriginalSpeed(Model model)
		{
			return matchOriginalSpeed && Model.IsParticleModel(model);
		}

		public float GetAnimationKeyframeInterval(Model model, int numOfFrames)
		{
			if (ShouldMatchOriginalSpeed(model))
			{
				ParticleModel particleModel = Model.AsParticleModel(model);
				if (particleModel != null && particleModel.duration > 0f && numOfFrames > 0)
					return particleModel.duration / numOfFrames;
			}

			return frameInterval / (float)Mathf.Max(1, frameRate);
		}

		public float GetAnimationClipFrameRate(Model model, int numOfFrames)
		{
			if (ShouldMatchOriginalSpeed(model))
			{
				float keyframeInterval = GetAnimationKeyframeInterval(model, numOfFrames);
				if (keyframeInterval > 0f)
					return Mathf.Max(1f, 1f / keyframeInterval);
			}

			return Mathf.Max(1, frameRate);
		}
	}
}
