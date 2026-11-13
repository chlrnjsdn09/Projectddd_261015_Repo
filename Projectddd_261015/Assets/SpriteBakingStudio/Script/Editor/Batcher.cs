using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace ABS
{
	public class Batcher
	{
		private readonly List<Model> modelList;
		private readonly Studio studio;
		private readonly bool isDirectSaving;

		private CompletionCallback completion;

		public int ModelIndex { get; set; }

		public Baker CurrentBaker { get; set; }

		private string rootFolderPath = "";

		private bool toPassFinalUpdate = true;

		// Result tallies, read by the headless entry point for its summary log and
		// CI exit code. Success is counted per model that finishes its baker; a
		// baker exception aborts the batch (existing behavior) and sets HadFailure.
		public bool IsFinished { get; private set; }
		public int SucceededCount { get; private set; }
		public int SkippedCount { get; private set; }
		public bool HadFailure { get; private set; }

		public Batcher(List<Model> modelList, Studio studio, bool isDirectSaving)
		{
			this.modelList = modelList;
			this.studio = studio;
			this.isDirectSaving = isDirectSaving;
		}

		// Async path used by the inspector: ticks from EditorApplication.update so
		// the editor stays responsive.
		public void Batch(CompletionCallback completion)
        {
			BeginBatch(completion);

			EditorApplication.update -= UpdateState;
			EditorApplication.update += UpdateState;

			EditorUtility.DisplayProgressBar("Progress...", "Ready...", 0.0f);
		}

		// Synchronous path used by the headless/batch API: pumps to completion in a
		// blocking loop (no EditorApplication.update subscription) so it finishes
		// before an -executeMethod call returns. Deterministic per-frame capture
		// makes the busy pump safe; progress bars are no-ops in batchmode.
		public void RunSynchronously(CompletionCallback completion)
		{
			BeginBatch(completion);

			while (!IsFinished)
				UpdateState();
		}

		private void BeginBatch(CompletionCallback completion)
		{
			this.completion = completion;

			Debug.Assert(modelList.Count > 0);

			IsFinished = false;
			SucceededCount = 0;
			SkippedCount = 0;
			HadFailure = false;

			// In deterministic mode we skip the shared timestamp root folder so
			// rootFolderPath stays "" and every Baker writes to its own fixed
			// ".../[Model]/" folder (see Baker.BuildFolderPathAndCreate).
			if (!studio.dir.deterministicOutput && modelList.Count > 1)
            {
                int assetRootIndex = studio.dir.exportPath.IndexOf("/Assets/");
				string dirPath = studio.dir.exportPath.Substring(assetRootIndex + 1);
                rootFolderPath = Path.Combine(dirPath, PathHelper.MakeDateTimeString());
                Directory.CreateDirectory(rootFolderPath);
            }
			else if (studio.dir.deterministicOutput && modelList.Count > 1)
			{
				// Fixed mode drops the sIndex_ prefix that disambiguated models in
				// timestamp mode, so two models whose sanitized folder base name
				// collides (duplicate name, or invalid chars mapped to the same
				// string) would overwrite each other's output. Warn rather than
				// silently clobber.
				WarnOnFolderNameCollisions();
			}

			ModelIndex = 0;
		}

		// Mirrors the folder name Baker derives — SanitizeFileName(name[+suffix]),
		// see BuildFolderPathAndCreate(modelName). (fileNamePrefix only prefixes the
		// file base name, not the folder, so it must not be included here.) Warns
		// when two models would land in the same fixed folder and overwrite each other.
		private void WarnOnFolderNameCollisions()
		{
			var seen = new Dictionary<string, string>();
			foreach (Model model in modelList)
			{
				if (model == null)
					continue;

				string rawName = model.nameSuffix.Length > 0 ? model.name + model.nameSuffix : model.name;
				string folderName = PathHelper.SanitizeFileName(rawName);

				if (seen.TryGetValue(folderName, out string firstModel))
				{
					Debug.LogWarning(string.Format(
						"Deterministic output: models '{0}' and '{1}' both map to folder '{2}'. " +
						"They will overwrite each other; rename one (or its suffix) to keep outputs separate.",
						firstModel, model.name, folderName));
				}
				else
				{
					seen[folderName] = model.name;
				}
			}
		}

		private Model NextModel()
        {
			for (int i = ModelIndex; i < modelList.Count; ++i)
            {
				if (modelList[i] != null)
				{
					ModelIndex = i;
					return modelList[i];
                }
            }
			return null;
        }

		public void UpdateState()
		{
			try
			{
				if (CurrentBaker != null)
                {
                    if (CurrentBaker.IsInProgress())
					{
						CurrentBaker.UpdateState();

						if (CurrentBaker.IsCancelled)
							throw new Exception("Cancelled");
						return;
					}
					else
					{
						EditorUtility.ClearProgressBar();

						SucceededCount++;
						ModelIndex++;
					}
				}

				Model model = NextModel();
				if (model != null)
                {
                    if (!TryPrepareModel(model))
                        return;

					string sIndex = "";
					if (modelList.Count > 1)
						sIndex = ModelIndex.ToString().PadLeft((modelList.Count + 1).ToString().Length, '0');

					for (int i = 0; i < modelList.Count; ++i)
						modelList[i].gameObject.SetActive(false);
					model.gameObject.SetActive(true);

					if (isDirectSaving)
                    {
						CurrentBaker = new RuntimeBaker(model, studio, rootFolderPath);
                    }
					else
					{
						if (Model.IsMeshModel(model))
						{
							MeshModel meshModel = Model.AsMeshModel(model);
							meshModel.UpdateAnimationStateNames();
							List<MeshAnimation> animations = meshModel.GetValidAnimations();

							if (animations.Count > 0)
								CurrentBaker = new MeshBaker(model, animations, studio, sIndex, rootFolderPath);
							else
								CurrentBaker = new StaticBaker(model, studio, sIndex, rootFolderPath);
						}
						else if (Model.IsParticleModel(model))
						{
							CurrentBaker = new ParticleBaker(model, studio, sIndex, rootFolderPath);
						}
					}
				}
				else
				{
					EditorUtility.FocusProjectWindow();

					if (toPassFinalUpdate)
					{
						toPassFinalUpdate = false;
						return;
					}

					Finish();
				}
			}
			catch (Exception e)
            {
				HadFailure = true;
				Debug.LogException(e);
				Finish();
			}
		}

		public void Finish()
        {
			EditorApplication.update -= UpdateState;

			EditorUtility.ClearProgressBar();

			AssetDatabase.Refresh();

			CurrentBaker = null;

			IsFinished = true;

			completion();
		}

        private bool TryPrepareModel(Model model)
        {
            ParticleExtractor particleExtractor = studio.extraction.com as ParticleExtractor;
            if (particleExtractor == null || !Model.IsParticleModel(model))
                return true;

            string compatibilityIssue = particleExtractor.GetCompatibilityIssue(model);
            if (string.IsNullOrEmpty(compatibilityIssue))
                return true;

            Debug.LogWarning(string.Format(
                "Skipping particle model '{0}' during batch bake: {1}",
                model.name,
                compatibilityIssue));

            SkippedCount++;
            ModelIndex++;
            CurrentBaker = null;
            return false;
        }
	}
}
