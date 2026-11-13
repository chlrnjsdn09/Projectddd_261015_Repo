using UnityEngine;

public class EnemySpawner : MonoBehaviour
{
    [SerializeField] private EnemyShooter enemyPrefab;
    [SerializeField] private float spawnRadius = 5f;
    
    // Three formation patterns
    public enum FormationType
    {
        Circle,      // Enemies in a circle around the player
        Triangle,    // Enemies forming a triangle
        Line,        // Enemies in a horizontal line
        Custom       // Positions set manually below
    }
    
    [SerializeField] private FormationType formation = FormationType.Circle;
    
    // Custom positions (only used when formation = FormationType.Custom)
    [SerializeField] private Vector3[] customPositions = new Vector3[3];
    
    void Start()
    {
        if (enemyPrefab == null)
        {
            Debug.LogError("Enemy prefab not assigned!");
            return;
        }
        
        for (int i = 0; i < 3; i++)
        {
            Vector3 spawnPos;
            
            switch (formation)
            {
                case FormationType.Circle:
                    // Spread enemies in a circle around the player
                    float angle = i * (360f / 3);
                    float rad = angle * Mathf.Deg2Rad;
                    Vector3 direction = new Vector3(Mathf.Cos(rad), 0, Mathf.Sin(rad));
                    GameObject playerObj = GameObject.FindWithTag("Player");
                    spawnPos = (playerObj != null) 
                        ? playerObj.transform.position + direction * spawnRadius
                        : Vector3.zero + direction * spawnRadius;
                    break;
                    
                case FormationType.Triangle:
                    // Form an equilateral triangle around the player
                    float triangleAngle = i * 120f;
                    float triRad = triangleAngle * Mathf.Deg2Rad;
                    Vector3 triDir = new Vector3(Mathf.Cos(triRad), 0, Mathf.Sin(triRad));
                    GameObject player2 = GameObject.FindWithTag("Player");
                    spawnPos = (player2 != null) 
                        ? player2.transform.position + triDir * spawnRadius
                        : Vector3.zero + triDir * spawnRadius;
                    break;
                    
                case FormationType.Line:
                    // Place enemies in a horizontal line
                    spawnPos = new Vector3(-2f + i * 2f, 0f, 0f);
                    break;
                    
                case FormationType.Custom:
                    // Use manually set positions
                    spawnPos = customPositions[i];
                    break;
                    
                default:
                    spawnPos = Vector3.zero;
                    break;
            }
            
            // Instantiate the enemy
            EnemyShooter enemy = Instantiate(enemyPrefab, spawnPos, Quaternion.identity);
            
            // Set player reference if found
            GameObject player = GameObject.FindWithTag("Player");
            if (player != null)
                enemy.SetPlayer(player.transform);
            
            Debug.Log("Enemy " + (i + 1) + " spawned at " + spawnPos + " (formation: " + formation + ")");
        }
    }
}