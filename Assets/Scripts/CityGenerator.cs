using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Placeholder background city for HDRP.
///
/// Fills a square around this object with blocky towers on a street grid, leaving the play
/// area in the middle empty. Buildings get lit windows (each building shows a different
/// pattern), stepped tiers, rooftop boxes, antennas with red beacons and the odd neon strip.
/// Taller buildings towards the edges make a skyline. Everything is merged into a handful
/// of meshes, so hundreds of buildings stay cheap.
///
/// Setup: put this on an empty GameObject at street level in the centre of your level,
/// click "Create City Materials" once, then "Generate".
/// </summary>
public class CityGenerator : MonoBehaviour
{
    [Header("Area (centred on this object)")]
    [Tooltip("Total size of the city, in metres.")]
    [SerializeField] private float citySize = 300f;
    [Tooltip("Empty space kept in the middle for your level.")]
    [SerializeField] private Vector2 playAreaSize = new Vector2(50f, 50f);

    [Header("Randomness")]
    [SerializeField] private int seed = 2077;

    [Header("Street grid")]
    [Tooltip("Size of one building plot, including the street around it.")]
    [SerializeField] private float plotSize = 24f;
    [Tooltip("Gap kept between neighbouring buildings (street width).")]
    [SerializeField] private float streetWidth = 6f;
    [Range(0f, 0.5f)]
    [SerializeField] private float emptyPlotChance = 0.08f;

    [Header("Buildings")]
    [Tooltip("Floors (min, max). Buildings near the edge lean towards the max.")]
    [SerializeField] private Vector2Int floors = new Vector2Int(6, 60);
    [Tooltip("How much taller buildings get towards the edge of the city (0 = no change).")]
    [Range(0f, 1f)]
    [SerializeField] private float skylineRise = 0.5f;
    [Tooltip("Chance a building steps in to a narrower tier on top.")]
    [Range(0f, 1f)]
    [SerializeField] private float tierChance = 0.6f;
    [Range(0f, 1f)]
    [SerializeField] private float antennaChance = 0.35f;
    [Range(0f, 1f)]
    [SerializeField] private float neonStripChance = 0.3f;
    [Tooltip("Add box colliders (only needed if the player can reach the buildings).")]
    [SerializeField] private bool addColliders = false;

    [Header("Window grid (matches the window texture)")]
    [SerializeField] private float bayWidth = 3f;
    [SerializeField] private float floorHeight = 3.5f;

    [Header("Materials (click 'Create City Materials')")]
    [SerializeField] private Material facadeMaterial;
    [SerializeField] private Material roofMaterial;
    [SerializeField] private Material[] neonMaterials;
    [SerializeField] private Material beaconMaterial;

    private const string ContainerName = "Generated City";
    private const int WindowCells = 8; // the window texture holds 8 x 8 windows

    private enum Part { Facade, Roof, Beacon, Neon0, Neon1, Neon2, Neon3 }

    private class MeshData
    {
        public readonly List<Vector3> verts = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> tris = new List<int>();
    }

    private Dictionary<Part, MeshData> parts;
    private System.Random rng;
    private Transform container;

    // ------------------------------------------------------------------ generation

    [ContextMenu("Generate")]
    public void Generate()
    {
        Clear();
        if (facadeMaterial == null || roofMaterial == null)
        {
            Debug.LogWarning("CityGenerator: click 'Create City Materials' first.", this);
            return;
        }

        rng = new System.Random(seed);
        parts = new Dictionary<Part, MeshData>();
        container = new GameObject(ContainerName).transform;
        container.SetParent(transform, false);

        int plots = Mathf.Max(1, Mathf.FloorToInt(citySize / plotSize));
        float half = plots * plotSize * 0.5f;
        float noiseSeed = (float)rng.NextDouble() * 100f;

        for (int px = 0; px < plots; px++)
        for (int pz = 0; pz < plots; pz++)
        {
            Vector2 plotMin = new Vector2(-half + px * plotSize, -half + pz * plotSize);
            Vector2 plotCentre = plotMin + Vector2.one * (plotSize * 0.5f);

            // Keep the level clear (with half a plot of breathing room)
            if (Mathf.Abs(plotCentre.x) < playAreaSize.x * 0.5f + plotSize * 0.5f &&
                Mathf.Abs(plotCentre.y) < playAreaSize.y * 0.5f + plotSize * 0.5f)
                continue;
            if (rng.NextDouble() < emptyPlotChance) continue;

            // Taller towards the edges, with clusters of high-rises from noise
            float edge = Mathf.Clamp01(Mathf.Max(Mathf.Abs(plotCentre.x), Mathf.Abs(plotCentre.y)) / half);
            float cluster = Mathf.PerlinNoise(px * 0.18f + noiseSeed, pz * 0.18f + noiseSeed);
            float heightT = Mathf.Clamp01(cluster * (1f - skylineRise) + edge * skylineRise + Range(-0.15f, 0.15f));
            int floorCount = Mathf.RoundToInt(Mathf.Lerp(floors.x, floors.y, heightT * heightT));

            BuildBuilding(plotMin, floorCount);
        }

        foreach (var pair in parts) CreatePartObject(pair.Key, pair.Value);
    }

    private void BuildBuilding(Vector2 plotMin, int floorCount)
    {
        float usable = plotSize - streetWidth;
        int maxBays = Mathf.Max(2, Mathf.FloorToInt(usable / bayWidth));
        int baysX = rng.Next(Mathf.Max(2, maxBays / 2), maxBays + 1);
        int baysZ = rng.Next(Mathf.Max(2, maxBays / 2), maxBays + 1);

        // Random spot inside the plot, snapped to the window grid
        float sizeX = baysX * bayWidth, sizeZ = baysZ * bayWidth;
        float x0 = plotMin.x + streetWidth * 0.5f + Range(0f, usable - sizeX);
        float z0 = plotMin.y + streetWidth * 0.5f + Range(0f, usable - sizeZ);

        // Each building shows a different part of the window texture (whole windows only)
        Vector2 uvOffset = new Vector2(rng.Next(WindowCells), rng.Next(WindowCells)) / WindowCells;

        float y = 0f;
        int floorsLeft = floorCount;
        int tier = 0;
        float topX0 = x0, topZ0 = z0, topX1 = x0 + sizeX, topZ1 = z0 + sizeZ;

        while (floorsLeft > 0)
        {
            bool stepIn = tier < 2 && floorsLeft > 8 && baysX > 3 && baysZ > 3 && rng.NextDouble() < tierChance;
            int tierFloors = stepIn ? Mathf.Max(4, Mathf.RoundToInt(floorsLeft * Range(0.45f, 0.75f))) : floorsLeft;
            float h = tierFloors * floorHeight;

            var min = new Vector3(x0, y, z0);
            var max = new Vector3(x0 + baysX * bayWidth, y + h, z0 + baysZ * bayWidth);
            AddFacadeBox(min, max, uvOffset);
            if (addColliders) AddCollider(min, max);
            topX0 = min.x; topZ0 = min.z; topX1 = max.x; topZ1 = max.z;

            if (tier == 0 && rng.NextDouble() < neonStripChance) AddNeonStrip(min, max);

            y += h;
            floorsLeft -= tierFloors;
            if (!stepIn) break;

            // Narrower tier on top: one bay in from each side
            x0 += bayWidth; z0 += bayWidth;
            baysX -= 2; baysZ -= 2;
            tier++;
        }

        AddRooftop(new Vector3(topX0, y, topZ0), new Vector3(topX1, y, topZ1));
    }

    private void AddRooftop(Vector3 roofMin, Vector3 roofMax)
    {
        float sx = roofMax.x - roofMin.x, sz = roofMax.z - roofMin.z;

        // Parapet-ish clutter: AC units, stair huts, tanks
        int boxes = rng.Next(1, 4);
        for (int i = 0; i < boxes; i++)
        {
            float w = Range(1.5f, Mathf.Max(1.6f, sx * 0.35f));
            float d = Range(1.5f, Mathf.Max(1.6f, sz * 0.35f));
            float h = Range(1f, 4f);
            float x = roofMin.x + Range(0.5f, Mathf.Max(0.6f, sx - w - 0.5f));
            float z = roofMin.z + Range(0.5f, Mathf.Max(0.6f, sz - d - 0.5f));
            AddPlainBox(Part.Roof, new Vector3(x, roofMin.y, z), new Vector3(x + w, roofMin.y + h, z + d));
        }

        if (rng.NextDouble() < antennaChance)
        {
            float h = Range(6f, 20f);
            float x = roofMin.x + Range(sx * 0.25f, sx * 0.75f);
            float z = roofMin.z + Range(sz * 0.25f, sz * 0.75f);
            const float t = 0.25f;
            AddPlainBox(Part.Roof, new Vector3(x - t, roofMin.y, z - t), new Vector3(x + t, roofMin.y + h, z + t));
            AddPlainBox(Part.Beacon, new Vector3(x - 0.4f, roofMin.y + h, z - 0.4f), new Vector3(x + 0.4f, roofMin.y + h + 0.8f, z + 0.4f));
        }
    }

    /// <summary>A thin glowing strip running up one corner or face of the building.</summary>
    private void AddNeonStrip(Vector3 min, Vector3 max)
    {
        int count = neonMaterials != null ? Mathf.Min(neonMaterials.Length, 4) : 0;
        if (count == 0) return;
        Part part = Part.Neon0 + rng.Next(count);

        float height = (max.y - min.y) * Range(0.3f, 0.8f);
        float bottom = min.y + Range(3f, Mathf.Max(3.1f, (max.y - min.y) - height));
        const float t = 0.25f, out_ = 0.15f;

        // Pick a side and a position along it
        int side = rng.Next(4);
        float along = Range(0.1f, 0.9f);
        Vector3 c;
        switch (side)
        {
            case 0: c = new Vector3(Mathf.Lerp(min.x, max.x, along), 0, min.z - out_); break;
            case 1: c = new Vector3(max.x + out_, 0, Mathf.Lerp(min.z, max.z, along)); break;
            case 2: c = new Vector3(Mathf.Lerp(min.x, max.x, along), 0, max.z + out_); break;
            default: c = new Vector3(min.x - out_, 0, Mathf.Lerp(min.z, max.z, along)); break;
        }
        AddPlainBox(part, new Vector3(c.x - t, bottom, c.z - t), new Vector3(c.x + t, bottom + height, c.z + t));
    }

    // ------------------------------------------------------------------ mesh building

    /// <summary>Box with window-textured walls (windows line up with floors) and a plain roof.</summary>
    private void AddFacadeBox(Vector3 min, Vector3 max, Vector2 uvOffset)
    {
        MeshData m = Get(Part.Facade);
        float texW = bayWidth * WindowCells, texH = floorHeight * WindowCells;
        float v0 = min.y / texH + uvOffset.y, v1 = max.y / texH + uvOffset.y;
        float u = uvOffset.x;

        float x0 = min.x, x1 = max.x, z0 = min.z, z1 = max.z, y0 = min.y, y1 = max.y;
        float sx = x1 - x0, sz = z1 - z0;

        // Walls in order around the building, so windows continue round the corners
        u = WallQuad(m, new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back, u, sx / texW, v0, v1);
        u = WallQuad(m, new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right, u, sz / texW, v0, v1);
        u = WallQuad(m, new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward, u, sx / texW, v0, v1);
        WallQuad(m, new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left, u, sz / texW, v0, v1);

        TopQuad(Get(Part.Roof), x0, x1, z0, z1, y1);
    }

    private void AddPlainBox(Part part, Vector3 min, Vector3 max)
    {
        MeshData m = Get(part);
        float x0 = min.x, x1 = max.x, z0 = min.z, z1 = max.z, y0 = min.y, y1 = max.y;
        const float s = 0.25f; // texture scale for plain surfaces
        float u = 0f;
        u = WallQuad(m, new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back, u, (x1 - x0) * s, y0 * s, y1 * s);
        u = WallQuad(m, new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right, u, (z1 - z0) * s, y0 * s, y1 * s);
        u = WallQuad(m, new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward, u, (x1 - x0) * s, y0 * s, y1 * s);
        WallQuad(m, new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left, u, (z1 - z0) * s, y0 * s, y1 * s);
        TopQuad(m, x0, x1, z0, z1, y1);
    }

    /// <summary>Corners in order: bottom-left, top-left, top-right, bottom-right (seen from outside).</summary>
    private static float WallQuad(MeshData m, Vector3 bl, Vector3 tl, Vector3 tr, Vector3 br, Vector3 normal,
                                  float u0, float uSpan, float v0, float v1)
    {
        float u1 = u0 + uSpan;
        AddQuad(m, bl, tl, tr, br, normal,
                new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0));
        return u1;
    }

    private static void TopQuad(MeshData m, float x0, float x1, float z0, float z1, float y)
    {
        const float s = 0.1f;
        AddQuad(m, new Vector3(x0, y, z0), new Vector3(x0, y, z1), new Vector3(x1, y, z1), new Vector3(x1, y, z0), Vector3.up,
                new Vector2(x0 * s, z0 * s), new Vector2(x0 * s, z1 * s), new Vector2(x1 * s, z1 * s), new Vector2(x1 * s, z0 * s));
    }

    private static void AddQuad(MeshData m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal,
                                Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
    {
        int i = m.verts.Count;
        m.verts.Add(a); m.verts.Add(b); m.verts.Add(c); m.verts.Add(d);
        for (int k = 0; k < 4; k++) m.normals.Add(normal);
        m.uvs.Add(ua); m.uvs.Add(ub); m.uvs.Add(uc); m.uvs.Add(ud);
        m.tris.Add(i); m.tris.Add(i + 1); m.tris.Add(i + 2);
        m.tris.Add(i); m.tris.Add(i + 2); m.tris.Add(i + 3);
    }

    private MeshData Get(Part part)
    {
        if (!parts.TryGetValue(part, out MeshData m)) parts[part] = m = new MeshData();
        return m;
    }

    private void AddCollider(Vector3 min, Vector3 max)
    {
        var box = container.gameObject.AddComponent<BoxCollider>();
        box.center = (min + max) * 0.5f;
        box.size = max - min;
    }

    private void CreatePartObject(Part part, MeshData data)
    {
        if (data.verts.Count == 0) return;

        Material mat;
        switch (part)
        {
            case Part.Facade: mat = facadeMaterial; break;
            case Part.Roof: mat = roofMaterial; break;
            case Part.Beacon: mat = beaconMaterial != null ? beaconMaterial : roofMaterial; break;
            default: mat = neonMaterials[(int)part - (int)Part.Neon0]; break;
        }

        var mesh = new Mesh { name = "City - " + part, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(data.verts);
        mesh.SetNormals(data.normals);
        mesh.SetUVs(0, data.uvs);
        mesh.SetTriangles(data.tris, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        var go = new GameObject(mesh.name);
        go.transform.SetParent(container, false);
        go.isStatic = true;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        // Glowing bits don't need to cast shadows
        mr.shadowCastingMode = part == Part.Facade || part == Part.Roof ? ShadowCastingMode.On : ShadowCastingMode.Off;
    }

    [ContextMenu("Clear")]
    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name != ContainerName) continue;
            foreach (MeshFilter mf in child.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("City - ")) DestroySafe(mf.sharedMesh);
            DestroySafe(child.gameObject);
        }
    }

    public void NewSeed() => seed = Random.Range(int.MinValue, int.MaxValue);

    public void SetMaterials(Material facade, Material roof, Material[] neons, Material beacon)
    {
        facadeMaterial = facade; roofMaterial = roof; neonMaterials = neons; beaconMaterial = beacon;
    }

    private float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj); else DestroyImmediate(obj);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(1f, 0.3f, 0.8f, 0.6f);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(citySize, 0.1f, citySize));
        Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.8f);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(playAreaSize.x, 0.1f, playAreaSize.y));
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(CityGenerator))]
public class CityGeneratorEditor : UnityEditor.Editor
{
    private const string Folder = "Assets/City";
    private float litWindows = 0.35f;
    private bool autoRegenerate;

    public override void OnInspectorGUI()
    {
        var city = (CityGenerator)target;

        UnityEditor.EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        bool changed = UnityEditor.EditorGUI.EndChangeCheck();

        GUILayout.Space(8);
        litWindows = UnityEditor.EditorGUILayout.Slider("Lit windows (for materials)", litWindows, 0.05f, 0.9f);
        if (GUILayout.Button("Create City Materials", GUILayout.Height(24)))
        {
            CreateMaterials(city, litWindows);
            Run(city, city.Generate);
        }

        autoRegenerate = UnityEditor.EditorGUILayout.ToggleLeft("Regenerate when settings change", autoRegenerate);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Generate", GUILayout.Height(28))) Run(city, city.Generate);
        if (GUILayout.Button("New Seed + Generate", GUILayout.Height(28)))
        {
            UnityEditor.Undo.RecordObject(city, "New city seed");
            city.NewSeed();
            Run(city, city.Generate);
        }
        if (GUILayout.Button("Clear", GUILayout.Height(28))) Run(city, city.Clear);
        GUILayout.EndHorizontal();

        if (changed && autoRegenerate && !Application.isPlaying) Run(city, city.Generate);
    }

    private static void Run(CityGenerator city, System.Action action)
    {
        action();
        UnityEditor.EditorUtility.SetDirty(city);
        if (!Application.isPlaying)
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(city.gameObject.scene);
    }

    // ------------------------------------------------------------------ materials

    private static void CreateMaterials(CityGenerator city, float litChance)
    {
        if (!UnityEditor.AssetDatabase.IsValidFolder(Folder)) UnityEditor.AssetDatabase.CreateFolder("Assets", "City");

        BakeWindowTextures(litChance, out Texture2D baseTex, out Texture2D glowTex);

        Material facade = Lit("City Facade", Color.white, 0.55f);
        facade.SetTexture("_BaseColorMap", baseTex);
        facade.SetTexture("_EmissiveColorMap", glowTex);
        Glow(facade, Color.white, 8f); // lit windows

        Material roof = Lit("City Roof", new Color(0.09f, 0.09f, 0.1f), 0.3f);
        Glow(roof, Color.black, 0f);

        Material[] neons =
        {
            GlowLit("City Neon Cyan", new Color(0f, 0.9f, 1f), 40f),
            GlowLit("City Neon Magenta", new Color(1f, 0.1f, 0.75f), 40f),
            GlowLit("City Neon Purple", new Color(0.55f, 0.2f, 1f), 40f),
            GlowLit("City Neon Amber", new Color(1f, 0.55f, 0.05f), 40f),
        };
        Material beacon = GlowLit("City Beacon Red", new Color(1f, 0.05f, 0.03f), 60f);

        UnityEditor.AssetDatabase.SaveAssets();

        UnityEditor.Undo.RecordObject(city, "Assign city materials");
        city.SetMaterials(facade, roof, neons, beacon);
        UnityEditor.EditorUtility.SetDirty(city);
    }

    private static Material Lit(string name, Color color, float smoothness)
    {
        string path = $"{Folder}/{name}.mat";
        var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("HDRP/Lit"));
            UnityEditor.AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetFloat("_Metallic", 0f);
        UnityEditor.EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material GlowLit(string name, Color color, float nits)
    {
        Material mat = Lit(name, color, 0.5f);
        Glow(mat, color, nits);
        return mat;
    }

    /// <summary>HDRP measures glow in nits; these values suit a dark night exposure.</summary>
    private static void Glow(Material mat, Color color, float nits)
    {
        bool on = nits > 0f;
        HDMaterial.SetUseEmissiveIntensity(mat, on);
        HDMaterial.SetEmissiveColor(mat, on ? color : Color.black);
        if (on) HDMaterial.SetEmissiveIntensity(mat, nits, EmissiveIntensityUnit.Nits);
        HDMaterial.ValidateMaterial(mat);
    }

    /// <summary>
    /// 8 x 8 windows: a colour texture (dark walls, glass) and a glow texture (only lit windows,
    /// in warm, cool white and the occasional neon tint). Some windows are half-lit, like blinds.
    /// </summary>
    private static void BakeWindowTextures(float litChance, out Texture2D baseTex, out Texture2D glowTex)
    {
        const int cell = 128, cells = 8, size = cell * cells;
        var basePx = new Color32[size * size];
        var glowPx = new Color32[size * size];
        var rnd = new System.Random(4242);

        Color wall = new Color(0.07f, 0.075f, 0.09f);
        Color band = new Color(0.11f, 0.115f, 0.13f);
        Color glass = new Color(0.015f, 0.02f, 0.03f);
        Color[] lights =
        {
            new Color(1f, 0.72f, 0.42f), new Color(1f, 0.72f, 0.42f), new Color(1f, 0.8f, 0.55f), // warm, most common
            new Color(0.8f, 0.9f, 1f), new Color(0.75f, 0.85f, 1f),                               // cool office
            new Color(0.2f, 0.9f, 1f), new Color(1f, 0.25f, 0.8f),                                // neon-tinted rooms
        };

        for (int cy = 0; cy < cells; cy++)
        for (int cx = 0; cx < cells; cx++)
        {
            bool lit = rnd.NextDouble() < litChance;
            Color light = lights[rnd.Next(lights.Length)] * (float)(0.45 + rnd.NextDouble() * 0.55);
            float blindsTop = rnd.NextDouble() < 0.25 ? (float)(0.3 + rnd.NextDouble() * 0.5) : 1f; // half-closed blinds

            for (int y = 0; y < cell; y++)
            for (int x = 0; x < cell; x++)
            {
                bool inWindow = x >= 16 && x < cell - 16 && y >= 20 && y < cell - 14;
                bool inBand = y < 8;
                float wy = (y - 20f) / (cell - 34f); // 0..1 up the window

                Color b = inBand ? band : wall;
                Color g = Color.black;
                if (inWindow)
                {
                    bool glowing = lit && wy <= blindsTop;
                    b = glowing ? light * 0.3f : glass;
                    if (glowing) g = light;
                }

                int i = (cy * cell + y) * size + cx * cell + x;
                basePx[i] = b;
                glowPx[i] = g;
            }
        }

        baseTex = SaveTexture(basePx, size, $"{Folder}/CityWindows_Color.png");
        glowTex = SaveTexture(glowPx, size, $"{Folder}/CityWindows_Glow.png");
    }

    private static Texture2D SaveTexture(Color32[] px, int size, string path)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.SetPixels32(px);
        tex.Apply();
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        UnityEditor.AssetDatabase.ImportAsset(path);
        var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.mipmapEnabled = true;
        importer.sRGBTexture = true;
        importer.SaveAndReimport();
        return UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
#endif
