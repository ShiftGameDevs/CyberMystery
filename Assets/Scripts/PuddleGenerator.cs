using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Scatters puddles across flat ground. Each puddle is a flat patch drawn with the
/// Custom/Puddle shader, which gives it an irregular shape and a live reflection.
///
/// Place this object at GROUND LEVEL (its height is also the reflection plane), add a
/// PlanarReflection component to it, assign a Puddle material, then click Generate.
/// Puddles only go on flat ground close to this object's height, so the reflection lines up.
/// </summary>
[RequireComponent(typeof(PlanarReflection))]
public class PuddleGenerator : MonoBehaviour
{
    [Header("Area (centred on this object)")]
    [SerializeField] private Vector2 areaSize = new Vector2(30f, 30f);
    [Tooltip("Layers puddles can lie on. Exclude the Player layer.")]
    [SerializeField] private LayerMask groundLayers = ~0;
    [SerializeField] private float rayHeight = 50f;
    [Tooltip("Only place puddles where the ground is within this distance of this object's height.")]
    [SerializeField] private float heightTolerance = 0.1f;

    [Header("Randomness")]
    [SerializeField] private int seed = 777;
    [SerializeField] private bool generateOnStart = false;
    [SerializeField] private bool randomSeedOnStart = false;

    [Header("Puddles")]
    [SerializeField] private int puddleCount = 25;
    [Tooltip("Puddle width in metres (min, max).")]
    [SerializeField] private Vector2 puddleSize = new Vector2(0.8f, 4f);
    [Tooltip("1 = round, higher = longer, stretched puddles.")]
    [SerializeField] private Vector2 stretch = new Vector2(1f, 2.5f);
    [Tooltip("Keep puddles from piling on top of each other.")]
    [SerializeField] private bool avoidOverlap = true;
    [SerializeField] private float liftAboveGround = 0.005f;

    [Header("Look")]
    [Tooltip("A material using the Custom/Puddle shader.")]
    [SerializeField] private Material puddleMaterial;

    private const string ContainerName = "Generated Puddles";
    private const int WaterLayer = 4; // Unity's built-in "Water" layer (kept out of reflections)

    private void Start()
    {
        if (!generateOnStart) return;
        if (randomSeedOnStart) seed = Random.Range(int.MinValue, int.MaxValue);
        Generate();
    }

    [ContextMenu("Generate")]
    public void Generate()
    {
        Clear();
        if (puddleMaterial == null)
        {
            Debug.LogWarning("PuddleGenerator: assign a Puddle Material (one using the Custom/Puddle shader).", this);
            return;
        }

        Physics.SyncTransforms();
        var rng = new System.Random(seed);
        float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        var placed = new List<(Vector3 centre, float radius)>();
        float planeY = transform.position.y;

        int attempts = puddleCount * 10;
        for (int a = 0; a < attempts && placed.Count < puddleCount; a++)
        {
            float size = Range(puddleSize.x, puddleSize.y);
            float length = size * Range(stretch.x, Mathf.Max(stretch.x, stretch.y));
            float angle = Range(0f, 360f);
            var local = new Vector3(Range(-0.5f, 0.5f) * areaSize.x, 0f, Range(-0.5f, 0.5f) * areaSize.y);
            Vector3 centre = transform.TransformPoint(local);
            float radius = Mathf.Max(size, length) * 0.5f;

            if (avoidOverlap && placed.Exists(p => Vector3.Distance(p.centre, centre) < (p.radius + radius) * 0.8f))
                continue;

            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector3 right = rot * Vector3.right * (size * 0.5f);
            Vector3 fwd = rot * Vector3.forward * (length * 0.5f);
            Vector3[] corners = { centre - right - fwd, centre - right + fwd, centre + right + fwd, centre + right - fwd };

            // The whole puddle must sit on flat ground at the reflection height
            if (!FlatGroundAt(centre, planeY, out float centreY)) continue;
            var cornerY = new float[4];
            bool ok = true;
            for (int k = 0; k < 4 && ok; k++) ok = FlatGroundAt(corners[k], planeY, out cornerY[k]);
            if (!ok) continue;

            int start = verts.Count;
            for (int k = 0; k < 4; k++)
            {
                Vector3 w = new Vector3(corners[k].x, cornerY[k] + liftAboveGround, corners[k].z);
                verts.Add(transform.InverseTransformPoint(w));
            }
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);

            placed.Add((new Vector3(centre.x, centreY, centre.z), radius));
        }

        if (verts.Count == 0)
        {
            Debug.LogWarning("PuddleGenerator: no flat ground found at this object's height. " +
                             "Move this object down to the ground surface, or raise Height Tolerance.", this);
            return;
        }

        var mesh = new Mesh { name = "Puddles", indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var go = new GameObject(ContainerName) { layer = WaterLayer };
        go.transform.SetParent(transform, false);
        go.isStatic = true;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = puddleMaterial;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    [ContextMenu("Clear")]
    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name != ContainerName) continue;
            var mf = child.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) DestroySafe(mf.sharedMesh);
            DestroySafe(child.gameObject);
        }
    }

    public void NewSeed() => seed = Random.Range(int.MinValue, int.MaxValue);

    private bool FlatGroundAt(Vector3 world, float planeY, out float groundY)
    {
        groundY = 0f;
        if (!Physics.Raycast(new Vector3(world.x, planeY + rayHeight, world.z), Vector3.down, out RaycastHit hit,
                             rayHeight * 2f, groundLayers, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.normal.y < 0.97f || Mathf.Abs(hit.point.y - planeY) > heightTolerance) return false;
        groundY = hit.point.y;
        return true;
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.6f, 1f, 0.6f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(areaSize.x, 0.05f, areaSize.y));
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(PuddleGenerator))]
public class PuddleGeneratorEditor : UnityEditor.Editor
{
    private bool autoRegenerate;

    public override void OnInspectorGUI()
    {
        var gen = (PuddleGenerator)target;

        UnityEditor.EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        bool changed = UnityEditor.EditorGUI.EndChangeCheck();

        GUILayout.Space(8);
        autoRegenerate = UnityEditor.EditorGUILayout.ToggleLeft("Regenerate when settings change", autoRegenerate);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Generate", GUILayout.Height(28))) Run(gen, gen.Generate);
        if (GUILayout.Button("New Seed + Generate", GUILayout.Height(28)))
        {
            UnityEditor.Undo.RecordObject(gen, "New puddle seed");
            gen.NewSeed();
            Run(gen, gen.Generate);
        }
        if (GUILayout.Button("Clear", GUILayout.Height(28))) Run(gen, gen.Clear);
        GUILayout.EndHorizontal();

        if (changed && autoRegenerate && !Application.isPlaying) Run(gen, gen.Generate);
    }

    private static void Run(PuddleGenerator gen, System.Action action)
    {
        action();
        UnityEditor.EditorUtility.SetDirty(gen);
        if (!Application.isPlaying)
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
    }
}
#endif
