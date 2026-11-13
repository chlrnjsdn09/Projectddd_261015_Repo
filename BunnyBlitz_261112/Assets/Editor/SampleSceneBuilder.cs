using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BunnyBlitzTools
{
    /// <summary>
    /// 참고 이미지(야간 배경 + 잔디 발판 + 사다리 + 수집물/적/가시)에 맞춰
    /// Assets/00.Scenes/SampleScene.unity 를 BunnyBlitz 에셋으로 구성한다.
    ///
    /// 좌표 규칙: 아래 데이터는 참고 이미지 픽셀 좌표(640x320, 좌상단 원점)를 사용한다.
    /// K = 0.01 (아트 픽셀 100 = 월드 1유닛)
    /// </summary>
    public static class SampleSceneBuilder
    {
        const string ScenePath = "Assets/00.Scenes/SampleScene.unity";
        const float K = 0.01f;              // 월드 1유닛 = 아트 픽셀 100
        const float RefWidth = 640f;
        const float RefHeight = 320f;

        // ── 에셋 경로 ────────────────────────────────────────────────
        const string SkyPath = "Assets/BunnyBlitz/Art/Textures/sky.png";
        const string SunPath = "Assets/BunnyBlitz/Art/Textures/sun.png";
        const string CirclePath = "Assets/BunnyBlitz/Art/Textures/Circle.png";
        const string BushPath = "Assets/BunnyBlitz/Art/Textures/bush_background.png";
        const string HillsBigPath = "Assets/BunnyBlitz/Art/Textures/hills_big.png";
        const string GrassStripPath = "Assets/BunnyBlitz/Art/Textures/Sprite_Strip_Grass_2_Color.png";
        const string GrassPath = "Assets/BunnyBlitz/Art/Textures/T_Grass.png";
        const string ChainPath = "Assets/BunnyBlitz/Art/Textures/SP_chain.png";
        const string SpikePath = "Assets/BunnyBlitz/Art/Textures/SP_Spike_01.png";
        const string HeartPath = "Assets/BunnyBlitz/Game/UI/Textures/Heart.png";
        const string CarrotPath = "Assets/BunnyBlitz/Game/UI/Textures/pattern carrot.png";
        const string RabbitPrefabPath = "Assets/BunnyBlitz/Game/Prefabs/Prefab_Rabbit.prefab";

        // ── 색상 ─────────────────────────────────────────────────────
        static readonly Color NightSky = new Color(0.07f, 0.10f, 0.26f);
        static readonly Color MoonOuter = new Color(1.00f, 0.72f, 0.26f);
        static readonly Color MoonInner = new Color(1.00f, 0.93f, 0.58f);
        static readonly Color Silhouette = new Color(0.22f, 0.30f, 0.55f);
        static readonly Color FarHills = new Color(0.22f, 0.30f, 0.52f);
        static readonly Color CarrotBody = new Color(1.00f, 0.55f, 0.10f);
        static readonly Color CarrotLeaf = new Color(0.35f, 0.72f, 0.22f);
        static readonly Color StarColor = new Color(1f, 1f, 1f, 0.9f);
        static readonly Color GrassColor = new Color(0.86f, 0.96f, 0.70f);
        static readonly Color LadderColor = new Color(0.36f, 0.86f, 0.82f);
        static readonly Color HeartColor = new Color(1.00f, 0.26f, 0.42f);
        static readonly Color CarrotColor = new Color(1f, 1f, 1f);
        static readonly Color EnemyColor = new Color(1.00f, 0.33f, 0.45f);
        static readonly Color EnemyEye = new Color(0.10f, 0.06f, 0.12f);
        static readonly Color SpikeColor = new Color(0.95f, 0.22f, 0.34f);

        // ── 참고 이미지 레이아웃 (픽셀 좌표) ─────────────────────────
        // 발판: x1, x2, 상단 표면 y
        static readonly float[][] Platforms =
        {
            new[] { 95f, 310f, 42f },
            new[] { 375f, 560f, 42f },
            new[] { 10f, 180f, 103f },
            new[] { 205f, 320f, 103f },
            new[] { 345f, 625f, 103f },
            new[] { 60f, 262f, 178f },
            new[] { 340f, 480f, 178f },
            new[] { 0f, 640f, 300f },
        };
        const float PlatformHeight = 14f;

        // 사다리: x, 위 y, 아래 y
        static readonly float[][] Ladders =
        {
            new[] { 240f, 42f, 103f },
            new[] { 492f, 42f, 103f },
            new[] { 140f, 103f, 178f },
            new[] { 262f, 103f, 178f },
            new[] { 540f, 103f, 178f },
            new[] { 95f, 178f, 300f },
            new[] { 162f, 178f, 300f },
            new[] { 405f, 178f, 240f },
            new[] { 520f, 228f, 300f },
        };
        const float LadderWidth = 12f;

        // 수집물
        static readonly float[][] Hearts =
        {
            new[] { 168f, 27f },
            new[] { 375f, 90f },
            new[] { 192f, 163f },
            new[] { 95f, 232f },
            new[] { 520f, 228f },
        };
        static readonly float[][] Carrots =
        {
            new[] { 427f, 30f },
            new[] { 375f, 55f },
            new[] { 273f, 95f },
            new[] { 68f, 92f },
            new[] { 118f, 160f },
            new[] { 415f, 160f },
            new[] { 190f, 235f },
        };
        const float CollectibleSize = 13f;

        // 적(핑크 블롭): x, y
        static readonly float[][] Enemies =
        {
            new[] { 192f, 165f },
            new[] { 540f, 95f },
            new[] { 300f, 235f },
        };
        const float EnemySize = 17f;

        // 가시: x(중앙), y(바닥)
        static readonly float[][] Spikes =
        {
            new[] { 225f, 175f },
            new[] { 230f, 299f },
            new[] { 462f, 299f },
        };
        const float SpikeWidth = 30f;
        const float SpikeHeight = 13f;

        // 별: x, y, 크기
        static readonly float[][] Stars =
        {
            new[] { 22f, 18f, 3f }, new[] { 58f, 44f, 2.2f }, new[] { 96f, 12f, 2.6f },
            new[] { 132f, 72f, 2.2f }, new[] { 172f, 16f, 3f }, new[] { 214f, 58f, 2.4f },
            new[] { 262f, 20f, 2.2f }, new[] { 306f, 92f, 2.6f }, new[] { 348f, 44f, 2.2f },
            new[] { 392f, 18f, 3f }, new[] { 432f, 76f, 2.4f }, new[] { 556f, 22f, 2.2f },
            new[] { 600f, 46f, 2.8f }, new[] { 626f, 14f, 2.2f }, new[] { 268f, 140f, 2.4f },
            new[] { 486f, 132f, 2.2f }, new[] { 46f, 152f, 2.4f },
        };

        // ─────────────────────────────────────────────────────────────
        [MenuItem("Tools/BunnyBlitz/Build SampleScene (Reference Layout)")]
        public static void Build()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // 기존 오브젝트 정리
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == "Main Camera" || root.name == "Directional Light" || root.name == "Global Volume")
                    continue;
                UnityEngine.Object.DestroyImmediate(root);
            }

            var camera = GameObject.Find("Main Camera");
            if (camera == null)
            {
                camera = new GameObject("Main Camera");
                camera.AddComponent<Camera>();
                camera.AddComponent<AudioListener>();
            }
            SetupCamera(camera.GetComponent<Camera>());

            var light = GameObject.Find("Directional Light");
            if (light != null)
            {
                var l = light.GetComponent<Light>();
                if (l != null) l.intensity = 0f;   // 2D 씬이라 광원 영향 제거
            }

            var bg = new GameObject("=== Background ===");
            var fg = new GameObject("=== Gameplay ===");

            BuildBackground(bg.transform);
            BuildPlatforms(fg.transform);
            BuildLadders(fg.transform);
            BuildCollectibles(fg.transform);
            BuildEnemies(fg.transform);
            BuildSpikes(fg.transform);
            BuildPlayer(fg.transform);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[BunnyBlitz] SampleScene 구축 완료: " + ScenePath);
        }

        // URP 2D Lit 기본 머티리얼은 조명 영향을 받아 색상 틴트가 불안정하므로
        // 스프라이트 전용 Unlit 머티리얼을 명시적으로 사용한다.
        static Material s_unlitMaterial;

        static Material GetUnlitMaterial()
        {
            if (s_unlitMaterial != null)
                return s_unlitMaterial;

            var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            s_unlitMaterial = new Material(shader) { name = "BunnyBlitz_UnlitSprite" };
            return s_unlitMaterial;
        }

        static void SetupCamera(Camera cam)
        {
            cam.orthographic = true;
            cam.orthographicSize = RefHeight * K * 0.5f;   // 320px * 0.01 / 2 = 1.6
            cam.transform.position = new Vector3(0f, 0f, -10f);
            cam.transform.rotation = Quaternion.identity;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.06f, 0.16f);
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;
        }

        // ── 배경 ─────────────────────────────────────────────────────
        static void BuildBackground(Transform parent)
        {
            // 1) 밤하늘
            CreateSprite("Sky", SkyPath, "sky", 320f, 160f, RefWidth + 40f, RefHeight + 40f,
                NightSky, -100, parent);

            // 2) 별
            var starRoot = new GameObject("Stars");
            starRoot.transform.SetParent(parent, false);
            for (int i = 0; i < Stars.Length; i++)
            {
                CreateSprite("Star_" + i, CirclePath, "Circle",
                    Stars[i][0], Stars[i][1], Stars[i][2], Stars[i][2],
                    StarColor, -90, starRoot.transform);
            }

            // 3) 달 (바깥 테두리 + 밝은 중심)
            CreateSprite("Moon", SunPath, "sun", 490f, 48f, 92f, 92f, MoonOuter, -88, parent);
            CreateSprite("MoonCore", CirclePath, "Circle", 490f, 48f, 44f, 44f, MoonInner, -87, parent);

            // 4) 원경 실루엣 (수목 띠)
            var silRoot = new GameObject("Silhouettes");
            silRoot.transform.SetParent(parent, false);

            for (int i = 0; i < 4; i++)
            {
                float x = -40f + i * 215f;
                CreateSprite("Silhouette_" + i, BushPath, "bush_background_0",
                    x, 135f, 235f, 150f, Silhouette, -85, silRoot.transform);
            }
        }

        // ── 발판 ─────────────────────────────────────────────────────
        static void BuildPlatforms(Transform parent)
        {
            var root = new GameObject("Platforms");
            root.transform.SetParent(parent, false);

            for (int i = 0; i < Platforms.Length; i++)
            {
                float x1 = Platforms[i][0];
                float x2 = Platforms[i][1];
                float topY = Platforms[i][2];
                float w = x2 - x1;
                float cx = (x1 + x2) * 0.5f;
                float cy = topY + PlatformHeight * 0.5f;

                // T_Grass 는 위쪽에 잔디 잎이 있고 아래가 단색이다.
                // flipY 로 뒤집어 '단색 바닥 + 아래로 늘어진 잔디 fringe' 를 만든다.
                var go = CreateSprite("Platform_" + i, GrassPath, "T_Grass_0",
                    cx, cy, w, PlatformHeight, GrassColor, 0, root.transform, true);
                go.name = "Platform_" + i;

                // 발판 상단 표면 (약간 밝은 라인)
                CreateSprite("PlatformTop_" + i, GrassStripPath, "Sprite_Strip_Grass_2_Color",
                    cx, topY + 2f, w, 4f, new Color(0.92f, 1.0f, 0.62f), 1, root.transform);
            }
        }

        // ── 사다리 ───────────────────────────────────────────────────
        static void BuildLadders(Transform parent)
        {
            var root = new GameObject("Ladders");
            root.transform.SetParent(parent, false);

            for (int i = 0; i < Ladders.Length; i++)
            {
                float x = Ladders[i][0];
                float yTop = Ladders[i][1];
                float yBottom = Ladders[i][2];
                float h = yBottom - yTop;
                float cy = (yTop + yBottom) * 0.5f;

                // 좌우 레일
                CreateSprite("LadderL_" + i, ChainPath, "SP_chain_0", x - 4f, cy, 4f, h,
                    LadderColor, -20, root.transform);
                CreateSprite("LadderR_" + i, ChainPath, "SP_chain_0", x + 4f, cy, 4f, h,
                    LadderColor, -20, root.transform);

                // 가로 발판 (사다리 모양)
                int steps = Mathf.Max(3, Mathf.RoundToInt(h / 9f));
                for (int s = 0; s <= steps; s++)
                {
                    float y = yTop + 4f + (h - 8f) * (s / (float)steps);
                    CreateSprite("LadderStep_" + i + "_" + s, ChainPath, "SP_chain_0",
                        x, y, LadderWidth, 2.8f, LadderColor, -20, root.transform);
                }
            }
        }

        // ── 수집물 ───────────────────────────────────────────────────
        static void BuildCollectibles(Transform parent)
        {
            var root = new GameObject("Collectibles");
            root.transform.SetParent(parent, false);

            for (int i = 0; i < Hearts.Length; i++)
            {
                CreateSprite("Heart_" + i, HeartPath, "Heart_0",
                    Hearts[i][0], Hearts[i][1], CollectibleSize, CollectibleSize,
                    HeartColor, 10, root.transform);
            }

            for (int i = 0; i < Carrots.Length; i++)
            {
                float x = Carrots[i][0];
                float y = Carrots[i][1];

                // 당근 몸통(주황) + 잎(초록) 조합
                var body = CreateSprite("Carrot_" + i, CirclePath, "Circle",
                    x, y + 1.5f, 8.5f, 11f, CarrotBody, 10, root.transform);

                CreateSprite("CarrotLeaf_" + i, CirclePath, "Circle",
                    x, y - 5.5f, 8f, 4.5f, CarrotLeaf, 10, body != null ? body.transform : root.transform);
            }
        }

        // ── 적 ───────────────────────────────────────────────────────
        static void BuildEnemies(Transform parent)
        {
            var root = new GameObject("Enemies");
            root.transform.SetParent(parent, false);

            for (int i = 0; i < Enemies.Length; i++)
            {
                float x = Enemies[i][0];
                float y = Enemies[i][1];

                var blob = CreateSprite("Enemy_" + i, CirclePath, "Circle",
                    x, y, EnemySize, EnemySize * 0.85f, EnemyColor, 10, root.transform);

                // 눈
                CreateSprite("EnemyEyeL_" + i, CirclePath, "Circle",
                    x - 3.5f, y - 1f, 2.4f, 2.4f, EnemyEye, 11, blob.transform);
                CreateSprite("EnemyEyeR_" + i, CirclePath, "Circle",
                    x + 3.5f, y - 1f, 2.4f, 2.4f, EnemyEye, 11, blob.transform);
            }
        }

        // ── 가시 ─────────────────────────────────────────────────────
        static void BuildSpikes(Transform parent)
        {
            var root = new GameObject("Spikes");
            root.transform.SetParent(parent, false);

            for (int i = 0; i < Spikes.Length; i++)
            {
                float x = Spikes[i][0];
                float y = Spikes[i][1];
                CreateSprite("Spikes_" + i, SpikePath, "SP_Spike_01",
                    x, y - SpikeHeight * 0.5f, SpikeWidth, SpikeHeight,
                    SpikeColor, 5, root.transform);
            }
        }

        // ── 플레이어(토끼) ───────────────────────────────────────────
        static void BuildPlayer(Transform parent)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RabbitPrefabPath);
            if (prefab == null)
            {
                Debug.LogWarning("[BunnyBlitz] Rabbit 프리팹을 찾지 못했습니다.");
                return;
            }

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = "Player_Rabbit";
            go.transform.SetParent(parent, false);

            // 모델 크기를 참고 이미지의 토끼 크기(약 24px)에 맞춘다.
            var renderer = go.GetComponentInChildren<Renderer>();
            if (renderer != null)
            {
                float height = renderer.bounds.size.y;
                if (height > 0.001f)
                {
                    float target = 24f * K;
                    float s = target / height;
                    go.transform.localScale = new Vector3(s, s, s);
                }
            }

            Vector3 pos = PixelToWorld(25f, 288f);
            go.transform.position = new Vector3(pos.x, pos.y, 0f);
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────
        static Sprite LoadSprite(string assetPath, string spriteName)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            foreach (var a in assets)
            {
                var s = a as Sprite;
                if (s != null && s.name == spriteName)
                    return s;
            }
            foreach (var a in assets)
            {
                var s = a as Sprite;
                if (s != null)
                    return s;
            }
            Debug.LogWarning("[BunnyBlitz] 스프라이트를 찾지 못함: " + assetPath + " / " + spriteName);
            return null;
        }

        static GameObject CreateSprite(string name, string assetPath, string spriteName,
            float centerPxX, float centerPxY, float widthPx, float heightPx,
            Color color, int sortingOrder, Transform parent, bool flipY = false)
        {
            var sprite = LoadSprite(assetPath, spriteName);
            if (sprite == null) return null;

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = color;
            sr.sortingOrder = sortingOrder;
            sr.flipY = flipY;
            sr.sharedMaterial = GetUnlitMaterial();

            Vector3 size = sprite.bounds.size;
            float sx = size.x > 0.0001f ? (widthPx * K) / size.x : 1f;
            float sy = size.y > 0.0001f ? (heightPx * K) / size.y : 1f;
            go.transform.localScale = new Vector3(sx, sy, 1f);

            // 스프라이트 피벗 보정 (텍스처 중심이 transform 원점에 오도록)
            Rect r = sprite.rect;
            Vector2 offset = new Vector2(r.center.x - sprite.pivot.x, r.center.y - sprite.pivot.y);
            Vector3 world = PixelToWorld(centerPxX, centerPxY);
            Vector2 localOffset = new Vector2(offset.x / r.width * size.x, offset.y / r.height * size.y);
            go.transform.position = new Vector3(
                world.x - localOffset.x * sx,
                world.y - localOffset.y * sy,
                0f);

            return go;
        }

        static Vector3 PixelToWorld(float px, float py)
        {
            return new Vector3((px - RefWidth * 0.5f) * K, (RefHeight * 0.5f - py) * K, 0f);
        }
    }
}
