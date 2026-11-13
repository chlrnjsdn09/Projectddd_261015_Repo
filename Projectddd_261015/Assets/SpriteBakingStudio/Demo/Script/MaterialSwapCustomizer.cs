using UnityEngine;

namespace ABS.Demo
{
    // Swaps the model over to a capture-only material (an unlit/albedo one, say) just before
    // each frame is shot, so scene lighting does not end up baked into the sprite.
    //
    // Attach it to the model and assign it to the animation's Customizer field.
    //
    // Nothing undoes the swap: Play Mode discards it on exit, but in Editor Mode the renderers
    // keep the capture material after the bake until they are reverted by hand.
    public class MaterialSwapCustomizer : AnimationCustomizer
    {
        [SerializeField]
        private Material captureMaterial = null;

        private Model model = null;

        public override void UpdateFrame(Frame frame)
        {
            if (captureMaterial == null)
                return;

            if (model == null)
                model = GetComponentInParent<Model>();

            if (model != null)
                model.ChangeAllMaterials(captureMaterial);
        }
    }
}
