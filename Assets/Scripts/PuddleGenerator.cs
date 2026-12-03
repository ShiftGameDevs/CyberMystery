using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Scatters puddles across flat ground (HDRP).
///
/// Each puddle is an HDRP Decal Projector that makes the ground dark, flat and glossy in an
/// irregular blob shape. The PlanarReflection component on this object adds a real-time
/// mirror reflection that those glossy patches pick up.
///
/// Setup: place this object at GROUND LEVEL (its height is the reflection plane), assign the
/// PuddleDecal material, then click Generate. The ground's material must be HDRP/Lit with
/// "Receive Decals" ticked (it is by default).
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(PlanarReflection))]
public class PuddleGenerator : MonoBehaviour
{
    [Header("Area (centred on this object)")]
    [SerializeField] private Vector2 areaSize = new Vector2(30f, 30f);
    [Tooltip("Layers puddles can lie on. Exclude the Player layer.")]
    [SerializeField] private LayerMask groundLayers = ~0;
    [Tooltip("Ground is found by raycasting down from this far above this object. Keep it below any ceiling or roof.")]
    [SerializeField] private float rayStartHeight = 1f;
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
    [Tooltip("How far above and below the ground each puddle reaches. Keep small so it doesn't wet people's legs.")]
    [SerializeField] private float projectionDepth = 0.3f;

    [Header("Look")]
    [Tooltip("A material using the HDRP/Decal shader (Assets/Materials/PuddleDecal.mat).")]
    [SerializeField] private Material puddleMaterial;
    [Tooltip("How much the puddles reflect. 0 = dark water (physically realistic, subtle), " +
             "1 = full mirror. Needs Decals > 'Metal and Ambient Occlusion Properties' on in the HDRP asset.")]
    [Range(0f, 1f)] [SerializeField] private float reflectivity = 0.8f;
    [Tooltip("Colour tint on the reflection. Slightly cool white looks like wet asphalt.")]
    [SerializeField] private Color reflectionTint = new Color(0.9f, 0.95f, 1f, 1f);
    [Tooltip("Colour of the water where it isn't reflecting much.")]
    [SerializeField] private Color waterColour = new Color(0.015f, 0.02f, 0.025f, 1f);
    [Tooltip("1 = perfect mirror. Lower = blurrier reflection.")]
    [Range(0f, 1f)] [SerializeField] private float smoothness = 0.95f;
    [Range(0.01f, 0.5f)] [SerializeField] private float edgeSoftness = 0.1f;
    [SerializeField] private float shapeNoiseScale = 3f;
    [Range(0f, 1f)] [SerializeField] private float shapeIrregularity = 0.5f;

    private const string ContainerName = "Generated Puddles";
    private const int Tiles = 4;          // shape atlas is Tiles x Tiles different puddle shapes
    private const int TileResolution = 128;

    // Built from the settings each time this object is enabled, so they never need saving
    private Material runtimeMaterial;
    private Texture2D shapeAtlas;

    private void OnEnable()
    {
        BuildResources();
        AssignMaterialToPuddles();
    }

    private void OnDisable() => ReleaseResources();

    private void Start()
    {
        if (!Application.isPlaying || !generateOnStart) return;
        if (randomSeedOnStart) seed = Random.Range(int.MinValue, int.MaxValue);
        Generate();
    }

    [ContextMenu("Generate")]
    public void Generate()
    {
        Clear();
        if (!BuildResources()) return;

        GetComponent<PlanarReflection>().SetArea(areaSize);

        Physics.SyncTransforms();
        var rng = new System.Random(seed);
        float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        var placed = new List<(Vector3 centre, float radius)>();
        float planeY = transform.position.y;
        Transform container = null;

        int attempts = puddleCount * 10;
        for (int a = 0; a < attempts && placed.Count < puddleCount; a++)
        {
            float size = Range(puddleSize.x, puddleSize.y);
            float length = size * Range(stretch.x, Mathf.Max(stretch.x, stretch.y));
            float angle = Range(0f, 360f);
            int tile = rng.Next(Tiles * Tiles);
            var local = new Vector3(Range(-0.5f, 0.5f) * areaSize.x, 0f, Range(-0.5f, 0.5f) * areaSize.y);
            Vector3 centre = transform.TransformPoint(local);
            float radius = Mathf.Max(size, length) * 0.5f;

            if (avoidOverlap && placed.Exists(p => Vector3.Distance(p.centre, centre) < (p.radius + radius) * 0.8f))
                continue;

            Quaternion yaw = Quaternion.Euler(0f, angle, 0f);
            Vector3 right = yaw * Vector3.right * (size * 0.5f);
            Vector3 fwd = yaw * Vector3.forward * (length * 0.5f);
            Vector3[] corners = { centre - right - fwd, centre - right + fwd, centre + right + fwd, centre + right - fwd };

            // The whole puddle must sit on flat ground at the reflection height
            if (!FlatGroundAt(centre, planeY, out float centreY)) continue;
            bool ok = true;
            for (int k = 0; k < 4 && ok; k++) ok = FlatGroundAt(corners[k], planeY, out _);
            if (!ok) continue;

            if (container == null)
            {
                container = new GameObject(ContainerName).transform;
                container.SetParent(transform, false);
            }

            var go = new GameObject("Puddle " + placed.Count);
            go.transform.SetParent(container, false);
            go.transform.SetPositionAndRotation(new Vector3(centre.x, centreY, centre.z), Quaternion.Euler(90f, angle, 0f));

            var decal = go.AddComponent<DecalProjector>();
            decal.material = runtimeMaterial;
            decal.pivot = Vector3.zero; // box centred on the ground surface
            decal.size = new Vector3(size, length, Mathf.Max(0.01f, projectionDepth));
            float t = 1f / Tiles;
            decal.uvScale = new Vector2(t, t);
            decal.uvBias = new Vector2((tile % Tiles) * t, (tile / Tiles) * t);

            placed.Add((new Vector3(centre.x, centreY, centre.z), radius));
        }

        if (placed.Count == 0)
            Debug.LogWarning("PuddleGenerator: no flat ground found at this object's height. " +
                             "Move this object down to the ground surface, or raise Height Tolerance.", this);
    }

    [ContextMenu("Clear")]
    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name != ContainerName) continue;
            // Older URP versions generated a mesh here
            var mf = child.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) DestroySafe(mf.sharedMesh);
            DestroySafe(child.gameObject);
        }
    }

    public void NewSeed() => seed = Random.Range(int.MinValue, int.MaxValue);

    // ---- material + shape atlas ----

    private bool BuildResources()
    {
        ReleaseResources();

        Shader decalShader = puddleMaterial != null && puddleMaterial.shader.name == "HDRP/Decal"
            ? puddleMaterial.shader
            : Shader.Find("HDRP/Decal");
        if (decalShader == null)
        {
            Debug.LogWarning("PuddleGenerator: assign the PuddleDecal material (HDRP/Decal shader).", this);
            return false;
        }
        if (puddleMaterial == null || puddleMaterial.shader != decalShader)
            Debug.LogWarning("PuddleGenerator: Puddle Material should use the HDRP/Decal shader " +
                             "(Assets/Materials/PuddleDecal.mat), or puddles may be missing in builds.", this);

        shapeAtlas = BuildShapeAtlas();

        runtimeMaterial = puddleMaterial != null && puddleMaterial.shader == decalShader
            ? new Material(puddleMaterial)
            : new Material(decalShader);
        runtimeMaterial.name = "Puddles (generated)";
        runtimeMaterial.hideFlags = HideFlags.DontSave;
        runtimeMaterial.SetTexture("_BaseColorMap", shapeAtlas);
        // Real water only reflects ~4% looking straight down. For bright neon reflections the puddle is
        // made metallic (a tinted mirror): metallic surfaces reflect their base colour's worth of light
        // and have no matte look, so they stay dark wherever there's nothing bright to reflect.
        bool canAffectMetal = DecalsCanAffectMetal();
        if (!canAffectMetal && reflectivity > 0f)
            Debug.LogWarning("PuddleGenerator: for strong reflections, tick 'Metal and Ambient Occlusion Properties' " +
                             "under Decals in the HDRP asset (Assets/HDRP Renderer). Using dark water for now.", this);
        float r = canAffectMetal ? reflectivity : 0f;
        Color baseColour = r > 0f ? Color.Lerp(waterColour, reflectionTint, r) : waterColour;
        runtimeMaterial.SetColor("_BaseColor", new Color(baseColour.r, baseColour.g, baseColour.b, 1f));
        runtimeMaterial.SetFloat("_Smoothness", smoothness);
        runtimeMaterial.SetFloat("_Metallic", r > 0f ? 1f : 0f);
        runtimeMaterial.SetFloat("_AffectAlbedo", 1f);     // water darkens the ground
        runtimeMaterial.SetFloat("_AffectNormal", 1f);     // and flattens its bumps, so the reflection is clean
        runtimeMaterial.SetFloat("_AffectSmoothness", 1f); // and makes it glossy
        runtimeMaterial.SetFloat("_AffectMetal", r > 0f ? 1f : 0f);
        runtimeMaterial.SetFloat("_AffectAO", 0f);
        runtimeMaterial.SetFloat("_AffectEmission", 0f);
        runtimeMaterial.SetFloat("_NormalBlendSrc", 0f);   // 0 = shape (texture alpha) controls everything
        runtimeMaterial.SetFloat("_MaskBlendSrc", 0f);
        HDMaterial.ValidateMaterial(runtimeMaterial);
        return true;
    }

    private static bool DecalsCanAffectMetal()
    {
        var hdrp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
        return hdrp != null && hdrp.currentPlatformRenderPipelineSettings.decalSettings.perChannelMask;
    }

    private void AssignMaterialToPuddles()
    {
        if (runtimeMaterial == null) return;
        Transform container = transform.Find(ContainerName);
        if (container == null) return;
        foreach (var decal in container.GetComponentsInChildren<DecalProjector>(true))
            decal.material = runtimeMaterial;
    }

    private void ReleaseResources()
    {
        DestroySafe(runtimeMaterial);
        DestroySafe(shapeAtlas);
        runtimeMaterial = null;
        shapeAtlas = null;
    }

    // A grid of different soft, irregular puddle shapes (white, shape in alpha)
    private Texture2D BuildShapeAtlas()
    {
        int res = Tiles * TileResolution;
        var tex = new Texture2D(res, res, TextureFormat.RGBA32, true, true)
        {
            name = "Puddle Shapes (generated)",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.DontSave
        };
        var pixels = new Color32[res * res];
        var rng = new System.Random(seed ^ 0x5bd1e995);

        for (int ty = 0; ty < Tiles; ty++)
        for (int tx = 0; tx < Tiles; tx++)
        {
            var noiseOffset = new Vector2((float)rng.NextDouble() * 100f, (float)rng.NextDouble() * 100f);
            for (int py = 0; py < TileResolution; py++)
            for (int px = 0; px < TileResolution; px++)
            {
                float u = (px + 0.5f) / TileResolution;
                float v = (py + 0.5f) / TileResolution;
                float cx = u * 2f - 1f, cy = v * 2f - 1f;
                float radial = 1f - Mathf.Sqrt(cx * cx + cy * cy);
                float n = Fbm(new Vector2(u, v) * shapeNoiseScale + noiseOffset);
                float shape = radial - 0.15f + (n - 0.5f) * shapeIrregularity;
                float mask = SmoothStep(0f, edgeSoftness, shape);
                // Always fade to nothing at the tile border so shapes never bleed into each other
                mask *= Mathf.Clamp01((1f - Mathf.Max(Mathf.Abs(cx), Mathf.Abs(cy))) * 10f);

                int x = tx * TileResolution + px, y = ty * TileResolution + py;
                pixels[y * res + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(mask * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(true, false);
        return tex;
    }

    private static float SmoothStep(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    private static float Hash(Vector2 p)
    {
        p = new Vector2(Frac(p.x * 123.34f), Frac(p.y * 456.21f));
        float d = Vector2.Dot(p, p + new Vector2(45.32f, 45.32f));
        p += new Vector2(d, d);
        return Frac(p.x * p.y);
    }

    private static float Frac(float x) => x - Mathf.Floor(x);

    private static float Noise(Vector2 p)
    {
        var i = new Vector2(Mathf.Floor(p.x), Mathf.Floor(p.y));
        var f = p - i;
        float a = Hash(i), b = Hash(i + Vector2.right), c = Hash(i + Vector2.up), d = Hash(i + Vector2.one);
        var u = new Vector2(f.x * f.x * (3f - 2f * f.x), f.y * f.y * (3f - 2f * f.y));
        return Mathf.Lerp(Mathf.Lerp(a, b, u.x), Mathf.Lerp(c, d, u.x), u.y);
    }

    private static float Fbm(Vector2 p)
    {
        float v = 0f, amp = 0.5f;
        for (int k = 0; k < 3; k++)
        {
            v += amp * Noise(p);
            p *= 2.03f;
            amp *= 0.5f;
        }
        return v / 0.875f;
    }

    private bool FlatGroundAt(Vector3 world, float planeY, out float groundY)
    {
        groundY = 0f;
        float start = Mathf.Max(rayStartHeight, heightTolerance + 0.01f);
        if (!Physics.Raycast(new Vector3(world.x, planeY + start, world.z), Vector3.down, out RaycastHit hit,
                             start + heightTolerance + 1f, groundLayers, QueryTriggerInteraction.Ignore))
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
