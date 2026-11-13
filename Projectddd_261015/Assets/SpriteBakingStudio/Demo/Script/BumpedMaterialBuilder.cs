using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ABS.Demo
{
    public class BumpedMaterialBuilder : MaterialBuilder
    {
        public override void BindTextures(Material mat, Texture2D mainTex, Texture2D normalTex = null)
        {
            if (mainTex != null)
            {
                if (mat.HasProperty("_BaseMap"))
                    mat.SetTexture("_BaseMap", mainTex);

                if (mat.HasProperty("_MainTex"))
                    mat.SetTexture("_MainTex", mainTex);
            }

            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);

                if (normalTex != null)
                {
                    mat.EnableKeyword("_NORMALMAP");
                }
                else
                {
                    mat.DisableKeyword("_NORMALMAP");
                }
            }
        }
    }
}
