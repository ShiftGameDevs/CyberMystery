using UnityEngine;

public class CyberpunkCityGenerator : MonoBehaviour
{
    public Material buildingMaterial;
    public int gridSize = 6;
    public float spacing = 28f;
    public Vector2 heightRange = new Vector2(25f, 90f);

    [ContextMenu("Generate City")]
    public void Generate()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
            DestroyImmediate(transform.GetChild(i).gameObject);

        for (int x = 0; x < gridSize; x++)
        {
            for (int z = 0; z < gridSize; z++)
            {
                // Leave a gap down the center for your main street
                if (x == gridSize / 2) continue;

                float height = Random.Range(heightRange.x, heightRange.y);
                float width = Random.Range(14f, 22f);
                float depth = Random.Range(14f, 22f);

                GameObject tower = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tower.transform.SetParent(transform);
                tower.transform.localPosition = new Vector3(
                    (x - gridSize / 2f) * spacing,
                    height / 2f,
                    z * spacing
                );
                tower.transform.localScale = new Vector3(width, height, depth);
                tower.isStatic = true;

                if (buildingMaterial != null)
                    tower.GetComponent<MeshRenderer>().sharedMaterial = buildingMaterial;
            }
        }
    }
}