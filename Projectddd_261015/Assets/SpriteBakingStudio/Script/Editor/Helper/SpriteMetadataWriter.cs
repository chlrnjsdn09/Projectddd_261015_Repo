using System;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace ABS
{
    public static class SpriteMetadataWriter
    {
        // Registers the normal sheet as the main sprite texture's _NormalMap secondary
        // texture. SpriteRenderer then binds it per-renderer, so one shared lit shader
        // can sample it without a material per sprite.
        //
        // Runs after both sheets are saved: a secondary texture is stored as an asset
        // reference, so the normal sheet must already exist as an asset.
        public static void BindSecondaryNormalMap(string mainTexturePath, Texture2D normalTexture)
        {
            if (normalTexture == null)
                return;

            // A secondary texture is serialized as an asset reference, so an in-memory
            // temp would resolve to null in the built sprite. Callers must hand over the
            // imported asset (see the tex swap in Baker.BakeIndividuallyReal).
            if (!AssetDatabase.Contains(normalTexture))
            {
                throw new InvalidOperationException(
                    "Normal map texture is not a saved asset, so it cannot be registered as a secondary texture: "
                    + mainTexturePath);
            }

            TextureImporter mainImporter = AssetImporter.GetAtPath(mainTexturePath) as TextureImporter;
            if (mainImporter == null)
                return;

            Texture2D mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(mainTexturePath);
            if (mainTexture == null)
                return;

            // Secondary textures are sampled with the main sprite's UVs, so a size
            // mismatch silently samples the wrong normals. Fail instead.
            if (mainTexture.width != normalTexture.width || mainTexture.height != normalTexture.height)
            {
                throw new InvalidOperationException(string.Format(
                    "Normal map size ({0}x{1}) does not match the sprite texture size ({2}x{3}), so it cannot be registered as a secondary texture: {4}",
                    normalTexture.width, normalTexture.height, mainTexture.width, mainTexture.height, mainTexturePath));
            }

            mainImporter.secondarySpriteTextures = new SecondarySpriteTexture[]
            {
                new SecondarySpriteTexture
                {
                    name = EditorConstants.SECONDARY_NORMAL_MAP_NAME,
                    texture = normalTexture
                }
            };
            mainImporter.SaveAndReimport();
        }

        public static void WriteSingle(TextureImporter textureImporter, string spriteName, Texture2D texture,
            PixelVector pivot, bool isNormalMap)
        {
            textureImporter.textureType = isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Sprite;
            textureImporter.spriteImportMode = SpriteImportMode.Multiple;
            KeepBakedPixelSize(textureImporter);

            Rect rect = new Rect(0.0f, 0.0f, (float)texture.width, (float)texture.height);
            Vector2 normalizedPivot = GetNormalizedPivot(pivot, texture);

            SpriteRect spriteRect = new SpriteRect
            {
                name = spriteName,
                rect = rect,
                alignment = SpriteAlignment.Custom,
                pivot = normalizedPivot
            };

            ApplySpriteRects(textureImporter, new SpriteRect[] { spriteRect });
        }

        public static void WriteAtlas(TextureImporter textureImporter, string[] spriteNames, Rect[] textureRects,
            Texture2D[] textures, PixelVector[] pivots, int atlasLength, bool isNormalMap)
        {
            textureImporter.textureType = isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Sprite;
            textureImporter.spriteImportMode = SpriteImportMode.Multiple;
            textureImporter.maxTextureSize = atlasLength;
            KeepBakedPixelSize(textureImporter);

            SpriteRect[] spriteRects = new SpriteRect[textures.Length];
            for (int i = 0; i < textures.Length; i++)
            {
                spriteRects[i] = new SpriteRect
                {
                    name = spriteNames[i],
                    rect = textureRects[i],
                    alignment = SpriteAlignment.Custom,
                    pivot = GetNormalizedPivot(pivots[i], textures[i])
                };
            }

            ApplySpriteRects(textureImporter, spriteRects);
        }

        // A baked sheet must import at exactly the pixel size it was baked at: the sprite
        // rects and pivots written below are in source pixels, and a normal map only lines
        // up with its sprite texture pixel-for-pixel.
        //
        // Setting textureType to Sprite resets npotScale to None on its own, but NormalMap
        // does not — it keeps the project default, which is ToNearest outside 2D-mode
        // projects. A trimmed frame is usually non-POT, so without this the normal sheet
        // alone gets rescaled to the nearest power of two while its sprite texture keeps
        // the source size.
        private static void KeepBakedPixelSize(TextureImporter textureImporter)
        {
            textureImporter.npotScale = TextureImporterNPOTScale.None;
        }

        private static Vector2 GetNormalizedPivot(PixelVector pivot, Texture2D texture)
        {
            return new Vector2((float)pivot.x / (float)texture.width,
                               (float)pivot.y / (float)texture.height);
        }

        private static void ApplySpriteRects(TextureImporter textureImporter, SpriteRect[] spriteRects)
        {
            // Each SpriteRect below carries a freshly generated spriteID, so a fixed-path
            // rebake rewrites those GUIDs in the .meta every time. That churn is cosmetic:
            // spriteID only identifies a rect to the Sprite Editor, while prefabs and clips
            // reference a sprite by its fileID (internalID). Because the .meta survives a
            // fixed-path rebake, Unity reuses the fileID recorded in nameFileIdTable for any
            // name already there, so references hold as long as slice names do.
            // Measured on 6000.4.4f1 (#330): a no-op rebake changes the spriteID lines and
            // nothing else. So the deterministic-output contract (#324) holds.
            var providerFactories = new SpriteDataProviderFactories();
            providerFactories.Init();

            var editorProvider = providerFactories.GetSpriteEditorDataProviderFromObject(textureImporter);
            editorProvider.InitSpriteEditorDataProvider();
            editorProvider.SetSpriteRects(spriteRects);

            var nameFileIdProvider = editorProvider.GetDataProvider<ISpriteNameFileIdDataProvider>();
            var nameFileIdPairs = new SpriteNameFileIdPair[spriteRects.Length];
            for (int i = 0; i < nameFileIdPairs.Length; ++i)
                nameFileIdPairs[i] = new SpriteNameFileIdPair(spriteRects[i].name, spriteRects[i].spriteID);
            nameFileIdProvider.SetNameFileIdPairs(nameFileIdPairs);

            editorProvider.Apply();
            var assetImporter = editorProvider.targetObject as AssetImporter;
            assetImporter.SaveAndReimport();
        }
    }
}
