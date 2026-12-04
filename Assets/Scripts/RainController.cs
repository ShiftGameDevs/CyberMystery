using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Rain for HDRP: falling streaks around the camera. Rain only exists near the camera and
/// follows it, so it's cheap however big the level is. Optional looping rain sound.
///
/// Drops stop when they hit anything solid (roofs, awnings, balconies, the ground), so there's
/// no rain indoors or under shelter. Anything that should block rain needs a collider.
///
/// Setup: add this to an empty GameObject, click "Create Rain Material" once, press Play.
/// </summary>
public class RainController : MonoBehaviour
{
    [Header("Amount")]
    [Tooltip("0 = dry, 1 = normal rain, 2+ = downpour.")]
    [Range(0f, 3f)]
    [SerializeField] private float intensity = 1f;
    [Tooltip("Drops per second at intensity 1.")]
    [SerializeField] private float dropsPerSecond = 3000f;

    [Header("Look")]
    [Tooltip("Width and depth of the rain box around the camera, in metres.")]
    [SerializeField] private float areaSize = 40f;
    [Tooltip("How far above the camera drops start.")]
    [SerializeField] private float spawnHeight = 15f;
    [SerializeField] private float fallSpeed = 20f;
    [Tooltip("Sideways push from wind (x, z) in metres per second.")]
    [SerializeField] private Vector2 wind = new Vector2(2f, 0.5f);
    [SerializeField] private Vector2 dropThickness = new Vector2(0.012f, 0.022f);
    [Tooltip("How long the streaks look (motion blur).")]
    [SerializeField] private float streakLength = 0.035f;

    [Header("Shelter")]
    [Tooltip("Drops stop when they hit a collider, so roofs and awnings keep the rain off.")]
    [SerializeField] private bool stopAtRoofs = true;
    [Tooltip("What blocks rain. Untick layers that shouldn't (Water, UI and Ignore Raycast are off by default).")]
    [SerializeField] private LayerMask blockingLayers = ~((1 << 2) | (1 << 4) | (1 << 5));
    [Tooltip("Higher = more accurate on thin roofs and small awnings, but costs more.")]
    [SerializeField] private ParticleSystemCollisionQuality collisionQuality = ParticleSystemCollisionQuality.Medium;

    [Header("Sound (optional)")]
    [Tooltip("A looping rain sound. Volume follows intensity.")]
    [SerializeField] private AudioClip rainLoop;
    [Range(0f, 1f)]
    [SerializeField] private float volume = 0.6f;

    [Header("Material (click 'Create Rain Material')")]
    [SerializeField] private Material dropMaterial;

    private const float RoofSearchHeight = 200f;

    private ParticleSystem drops;
    private AudioSource audioSource;
    private Camera cam;

    public float Intensity { get => intensity; set => intensity = Mathf.Max(0f, value); }

    public void SetMaterial(Material drop) => dropMaterial = drop;

    private void Start()
    {
        if (dropMaterial == null)
        {
            Debug.LogWarning("RainController: click 'Create Rain Material' in the Inspector first.", this);
            enabled = false;
            return;
        }

        drops = CreateDrops();

        if (rainLoop != null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.clip = rainLoop;
            audioSource.loop = true;
            audioSource.spatialBlend = 0f; // all around you
            audioSource.Play();
        }
    }

    private void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || drops == null) return;

        Vector3 camPos = cam.transform.position;

        // Drops: spawn above the camera, a bit upwind so the wind carries them into view
        float fallTime = spawnHeight / Mathf.Max(1f, fallSpeed);
        Vector3 spawn = camPos + new Vector3(-wind.x * fallTime * 0.5f, spawnHeight, -wind.y * fallTime * 0.5f);

        // Under a roof higher than the spawn height (a tall hall, a skyscraper)? Start the rain
        // on top of that roof instead, so it lands on the roof rather than appearing indoors.
        if (stopAtRoofs && Physics.Raycast(camPos + Vector3.up * RoofSearchHeight, Vector3.down, out RaycastHit roof,
                                           RoofSearchHeight, blockingLayers, QueryTriggerInteraction.Ignore)
            && roof.point.y > camPos.y + 0.5f)
        {
            spawn.y = Mathf.Max(spawn.y, roof.point.y + 1f);
        }
        drops.transform.position = spawn;

        SetRate(drops, dropsPerSecond * intensity);
        if (audioSource != null) audioSource.volume = volume * Mathf.Clamp01(intensity);
    }

    private static void SetRate(ParticleSystem ps, float rate)
    {
        var emission = ps.emission;
        emission.rateOverTime = rate;
    }

    // ------------------------------------------------------------------ particle systems

    private ParticleSystem CreateDrops()
    {
        var ps = NewSystem("Rain Drops");

        var main = ps.main;
        main.startLifetime = (spawnHeight + 10f) / Mathf.Max(1f, fallSpeed); // long enough to reach the ground
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(dropThickness.x, dropThickness.y);
        main.maxParticles = Mathf.CeilToInt(dropsPerSecond * 3f * (float)main.startLifetime.constant);

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(areaSize, 1f, areaSize);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(wind.x * 0.8f, wind.x * 1.2f);
        vel.y = new ParticleSystem.MinMaxCurve(-fallSpeed * 1.1f, -fallSpeed * 0.9f);
        vel.z = new ParticleSystem.MinMaxCurve(wind.y * 0.8f, wind.y * 1.2f);

        // Drops vanish when they hit something, so rain can't get through roofs
        var col = ps.collision;
        col.enabled = stopAtRoofs;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.quality = collisionQuality;
        col.collidesWith = blockingLayers;
        col.enableDynamicColliders = false; // moving things (like the player) don't need to block rain
        col.lifetimeLoss = 1f;              // die on contact
        col.bounce = 0f;
        col.dampen = 1f;
        col.radiusScale = 0.1f;
        col.maxCollisionShapes = 256;

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch; // long streaks pointing along the fall
        r.velocityScale = streakLength;
        r.lengthScale = 1f;
        r.sharedMaterial = dropMaterial;

        ps.Play();
        return ps;
    }

    private ParticleSystem NewSystem(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World; // drops keep falling when you move
        main.gravityModifier = 0f;
        main.startColor = Color.white;

        var emission = ps.emission;
        emission.rateOverTime = 0f;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.maxParticleSize = 1f;
        return ps;
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(RainController))]
public class RainControllerEditor : UnityEditor.Editor
{
    private const string Folder = "Assets/Rain";

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        GUILayout.Space(8);
        if (GUILayout.Button("Create Rain Material", GUILayout.Height(28)))
        {
            var rain = (RainController)target;
            if (!UnityEditor.AssetDatabase.IsValidFolder(Folder)) UnityEditor.AssetDatabase.CreateFolder("Assets", "Rain");

            // A soft round dot: the particle system stretches it along the fall into a streak
            // (round works whichever way the stretch is mapped onto the texture)
            Texture2D streak = Bake($"{Folder}/RainStreak.png", 32, 32, (u, v) =>
            {
                float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f;
                return Mathf.Exp(-Mathf.Pow(d * 1.8f, 2f));
            });

            Material drop = MakeMaterial($"{Folder}/RainDrop.mat", streak, new Color(0.35f, 0.4f, 0.45f));
            UnityEditor.AssetDatabase.SaveAssets();

            UnityEditor.Undo.RecordObject(rain, "Assign rain material");
            rain.SetMaterial(drop);
            UnityEditor.EditorUtility.SetDirty(rain);
        }
    }

    private static Material MakeMaterial(string path, Texture2D tex, Color color)
    {
        var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("HDRP/Unlit"));
            UnityEditor.AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetTexture("_UnlitColorMap", tex);
        mat.SetColor("_UnlitColor", color);         // brightness of the rain
        mat.SetFloat("_SurfaceType", 1f);           // transparent
        mat.SetFloat("_BlendMode", 1f);             // additive: catches light, never darkens
        mat.SetFloat("_DoubleSidedEnable", 1f);
        mat.SetFloat("_EnableFogOnTransparent", 1f);
        HDMaterial.ValidateMaterial(mat);
        UnityEditor.EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Texture2D Bake(string path, int w, int h, System.Func<float, float, float> value)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            byte b = (byte)(Mathf.Clamp01(value((x + 0.5f) / w, (y + 0.5f) / h)) * 255f);
            px[y * w + x] = new Color32(b, b, b, 255);
        }
        tex.SetPixels32(px);
        tex.Apply();
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        UnityEditor.AssetDatabase.ImportAsset(path);
        var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.mipmapEnabled = true;
        importer.SaveAndReimport();
        return UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
#endif