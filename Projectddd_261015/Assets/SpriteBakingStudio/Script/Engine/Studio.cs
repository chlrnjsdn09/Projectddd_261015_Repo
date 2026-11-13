using System;
using System.Collections.Generic;
using UnityEngine;

namespace ABS
{
    [DisallowMultipleComponent]
    public class Studio : MonoBehaviour
    {
        public ModelProperty model = new();
        public CameraProperty cam = new();
        public LightProperty lit = new();
        public ViewProperty view = new();
        public ShadowProperty shadow = new();
        public ExtractionProperty extraction = new();
        public PreviewProperty preview = new();
        public FilmingProperty filming = new();
        public TrimingProperty triming = new();
        public PostProcessingProperty postProcessing = new();
        public PackingProperty packing = new();
        public OutputProperty output = new();
        public DirectoryProperty dir = new();
        public NamingProperty naming = new();

        public float appliedSubViewTurnAngle = 0;
        public string appliedSubViewName = "";

        [NonSerialized]
        public string[] atlasSizes = { "128", "256", "512", "1024", "2048", "4096", "8192" };

        [NonSerialized]
        public bool isSamplingReady = false;

        [NonSerialized]
        public Sampling sampling = null;

        [NonSerialized]
        public bool isBakingReady = false;
        [NonSerialized]
        public bool isDirectSaving = false;

        public bool IsSideView() => view.slopeAngle == 0f;

        public bool CanMakeNormalMap() => output != null
                && output.makeNormalMap
                && shadow != null
                && !shadow.isShadowOnly;

        // Registering the normal sheet as the sprite's _NormalMap secondary texture
        // only makes sense when a normal sheet is actually produced, so this rides on
        // top of CanMakeNormalMap rather than standing alone.
        public bool ShouldBindNormalMapAsSecondaryTexture() => CanMakeNormalMap()
                && output.bindNormalMapAsSecondaryTexture;

        public void AddModel(Model model)
        {
            bool assigned = false;
            for (int i = 0; i < this.model.list.Count; ++i)
            {
                if (this.model.list[i] == null)
                {
                    this.model.list[i] = model;
                    assigned = true;
                    break;
                }
            }

            if (!assigned)
                this.model.list.Add(model);
        }
    }
}
