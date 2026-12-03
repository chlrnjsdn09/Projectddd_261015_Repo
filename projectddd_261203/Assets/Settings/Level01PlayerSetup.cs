using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZZZZ.Gameplay
{
    // Lives on Level_01's Level object. Only creates gameplay objects in Play mode.
    public sealed class Level01PlayerSetup : MonoBehaviour
    {
        [SerializeField] private BlockPlayer playerPrefab;
        [SerializeField] private Transform groundRoot;
        [SerializeField] private Camera sceneCamera;

        private void Start()
        {
            if (playerPrefab == null || groundRoot == null)
            {
                Debug.LogError("Level 01 player prefab or ground reference is missing.", this);
                return;
            }

            // Most supplied tiles already have colliders. Fill only missing mesh collisions.
            foreach (MeshFilter filter in groundRoot.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh != null && filter.GetComponent<Collider>() == null)
                {
                    MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = filter.sharedMesh;
                }
            }
            Physics.SyncTransforms();
            Collider[] tiles = groundRoot.GetComponentsInChildren<Collider>();
            Bounds bounds = new Bounds(groundRoot.position, Vector3.zero);
            bool hasBounds = false;
            foreach (Collider tile in tiles)
            {
                if (!tile.enabled || tile.isTrigger)
                    continue;
                if (!hasBounds)
                    bounds = tile.bounds;
                else
                    bounds.Encapsulate(tile.bounds);
                hasBounds = true;
            }
            if (!hasBounds || !TryFindSpawn(tiles, bounds.center, out Vector3 spawn))
            {
                Debug.LogError("Level 01: no clear, flat surface large enough to spawn the player.", this);
                return;
            }

            BlockPlayer player = Instantiate(playerPrefab, spawn, Quaternion.identity);
            player.name = "Block Player";
            SceneManager.MoveGameObjectToScene(player.gameObject, gameObject.scene);
            player.Initialize(sceneCamera, spawn, bounds.min.y - 10f);
            Debug.Log("Level 01: WASD / arrows = move, Shift = run, Space = jump, R = respawn. Click Game view to control.", player);
        }

        private bool TryFindSpawn(Collider[] tiles, Vector3 center, out Vector3 spawn)
        {
            spawn = Vector3.zero;
            float bestScore = float.PositiveInfinity;
            foreach (Collider tile in tiles)
            {
                if (!tile.enabled || tile.isTrigger || tile.bounds.size.x < 0.7f || tile.bounds.size.z < 0.7f)
                    continue;
                Bounds bounds = tile.bounds;
                Vector3 origin = new Vector3(bounds.center.x, bounds.max.y + 0.5f, bounds.center.z);
                if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, bounds.size.y + 1f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                if (!hit.transform.IsChildOf(groundRoot) || hit.normal.y < 0.95f)
                    continue;

                Vector3 feet = hit.point + Vector3.up * 0.06f;
                if (Physics.CheckCapsule(feet + Vector3.up * 0.3f, feet + Vector3.up * 1.56f,
                    0.29f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                Vector3 offset = feet - center;
                float score = offset.x * offset.x + offset.z * offset.z + Mathf.Abs(offset.y) * 0.2f;
                if (score >= bestScore)
                    continue;
                bestScore = score;
                spawn = feet;
            }
            return !float.IsPositiveInfinity(bestScore);
        }
    }
}
