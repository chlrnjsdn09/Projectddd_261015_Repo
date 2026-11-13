using UnityEngine;

namespace ABS
{
    public class EditorConstants
    {
        public const string GROUP_BOX_STYLE = "HelpBox";

        public const int WIDE_BUTTON_HEIGHT = 22;
        public const int WIDE_BUTTON_FONT_SIZE = 12;

        public const int MIDDLE_BUTTON_WIDTH = 200;
        public const int MIDDLE_BUTTON_HEIGHT = 18;
        public const int MIDDLE_BUTTON_FONT_SIZE = 11;

        public const int NARROW_BUTTON_HEIGHT = 16; // == EditorGUIUtility.singleLineHeight
        public const int NARROW_BUTTON_FONT_SIZE = 10;

        // Fixed zero-pad width for slice/frame indices in deterministic output
        // mode. Independent of frame count so names stay stable across rebakes
        // even when the frame count crosses a digit boundary (e.g. 10 -> 11).
        // Covers up to 9999 frames; beyond that PadLeft simply stops padding
        // (names remain unique and deterministic, only sort order loosens).
        public const int DETERMINISTIC_SPRITE_INDEX_PAD_WIDTH = 4;

        // Shader property name Unity's sprite renderers bind a secondary texture to.
        // Fixed by the URP 2D lighting convention, so shared lit shaders find the
        // baked normal sheet without a per-sprite material.
        public const string SECONDARY_NORMAL_MAP_NAME = "_NormalMap";

        public const string GUI_FOLDER_NAME = "GUI";

        public const string TILE_FOLDER_NAME = "Tile";
        public const string HELPER_TILES_NAME = "HelperTiles";

        public const string SHADOW_FOLDER_NAME = "Shadow";
        public const string SIMPLE_SHADOW_NAME = "SimpleShadow";
        public const string TOPDOWN_SHADOW_NAME = "TopDownShadow";
        public const string MATTE_SHADOW_NAME = "MatteShadow";
    }
}
