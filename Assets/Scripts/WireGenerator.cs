using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Procedurally lays cyberpunk cables across the ground and up walls.
///
/// Floor runs wander across the area. Wall runs find a wall and either run along it, or drop
/// down it and bend onto the floor. Each run is a bundle of 1-4 wires lying side by side.
/// Every point is snapped onto the surface with raycasts, so cables follow slopes, steps,
/// terrain and walls. Wires are real tube meshes, merged into one mesh per material so hundreds
/// of them stay cheap to draw.
///
/// Use: put this on an empty GameObject placed over your level, set the Area Size, assign some
/// materials, and click "Generate" in the Inspector. Change the Seed for a different layout.
/// Walls need colliders (e.g. Cubes) to be found.
/// </summary>
public class WireGenerator : MonoBehaviour
{
    [Header("Area (centred on this object)")]
    [SerializeField] private Vector2 areaSize = new Vector2(30f, 30f);
    [Tooltip("Layers the wires lie on. Exclude the Player layer so wires don't land on your character.")]
    [SerializeField] private LayerMask groundLayers = ~0;
    [Tooltip("How far above this object the downward raycasts start.")]
    [SerializeField] private float rayHeight = 50f;

    [Header("Randomness")]
    [SerializeField] private int seed = 12345;
    [SerializeField] private bool generateOnStart = false;
    [Tooltip("With Generate On Start: use a new random layout every time you press Play.")]
    [SerializeField] private bool randomSeedOnStart = false;

    [Header("Floor cables")]
    [Tooltip("Number of cable runs on the floor.")]
    [SerializeField] private int cableRuns = 40;
    [Tooltip("How many wires lie side by side in one run (min, max).")]
    [SerializeField] private Vector2Int wiresPerBundle = new Vector2Int(1, 4);
    [Tooltip("Length of each floor run in metres (min, max).")]
    [SerializeField] private Vector2 runLength = new Vector2(3f, 15f);

    [Header("Wall cables")]
    [Tooltip("Number of cable runs on walls. 0 = none.")]
    [SerializeField] private int wallRuns = 20;
    [Tooltip("Layers counted as walls. Exclude the Player layer.")]
    [SerializeField] private LayerMask wallLayers = ~0;
    [Tooltip("Height on the wall where a run starts, in metres above the floor (min, max).")]
    [SerializeField] private Vector2 wallHeight = new Vector2(0.5f, 3f);
    [Tooltip("Chance a wall run drops down to the floor and carries on across it. The rest run along the wall.")]
    [Range(0f, 1f)]
    [SerializeField] private float dropToFloorChance = 0.6f;
    [Tooltip("Length of runs going along a wall (min, max).")]
    [SerializeField] private Vector2 alongWallLength = new Vector2(2f, 8f);
    [Tooltip("How far a dropped cable continues across the floor (min, max).")]
    [SerializeField] private Vector2 floorContinuation = new Vector2(1f, 6f);
    [Tooltip("How far sideways to look for walls from a random point.")]
    [SerializeField] private float wallSearchDistance = 20f;

    [Header("Shape")]
    [Tooltip("Wire thickness (radius) in metres (min, max).")]
    [SerializeField] private Vector2 wireRadius = new Vector2(0.015f, 0.04f);
    [Tooltip("Gap between wires in a bundle, in wire widths. ~2 = touching.")]
    [SerializeField] private float bundleSpacing = 2.2f;
    [Tooltip("How much cables wander. 0 = straight lines.")]
    [SerializeField] private float curviness = 1.5f;
    [Tooltip("Distance between path points. Smaller = smoother on bumpy ground, more triangles.")]
    [SerializeField] private float pointSpacing = 0.2f;
    [Range(3, 16)]
    [SerializeField] private int roundness = 6;
    [Tooltip("Lift wires slightly off the surface to stop flickering against it.")]
    [SerializeField] private float groundOffset = 0.002f;
    [Tooltip("How often the texture repeats per metre along a wire.")]
    [SerializeField] private float uvTiling = 2f;

    [Header("Wire ends")]
    [Tooltip("Curve the ends of each wire down into the floor / wall instead of stopping in mid-air.")]
    [SerializeField] private bool tuckEnds = true;
    [Tooltip("How gently the end bends into the surface, in wire widths. Bigger = longer, softer bend.")]
    [SerializeField] private float tuckBendSize = 3f;

    [Header("Materials")]
    [Tooltip("Normal cable materials (rubber, braided, coloured insulation...). One is picked per wire.")]
    [SerializeField] private Material[] wireMaterials;
    [Tooltip("Glowing neon materials (emission on). One is picked for glowing wires.")]
    [SerializeField] private Material[] glowMaterials;
    [Range(0f, 1f)]
    [SerializeField] private float glowChance = 0.15f;
    [SerializeField] private bool castShadows = true;

    [Header("Optional: props at cable ends")]
    [Tooltip("Plugs, junction boxes, sockets... placed at the ends of some runs.")]
    [SerializeField] private GameObject[] endPrefabs;
    [Range(0f, 1f)]
    [SerializeField] private float endPrefabChance = 0.3f;

    /// <summary>A point on a surface (floor or wall) and which way the surface faces there.</summary>
    private struct SurfacePoint
    {
        public Vector3 pos;
        public Vector3 normal;
        public SurfacePoint(Vector3 pos, Vector3 normal) { this.pos = pos; this.normal = normal; }
    }

    private const string ContainerName = "Generated Wires";
    private const float WallMaxNormalY = 0.35f;   // surfaces steeper than this count as walls
    private const float FloorMinNormalY = 0.7f;   // surfaces flatter than this count as floor

    private System.Random rng;
    private Material fallbackWire, fallbackGlow;
    private float Spacing => Mathf.Max(0.02f, pointSpacing);
    private LayerMask SurfaceLayers => groundLayers | wallLayers;

    private void Start()
    {
        if (!generateOnStart) return;
        if (randomSeedOnStart) seed = Random.Range(int.MinValue, int.MaxValue);
        Generate();
    }

    // ------------------------------------------------------------------ generation

    [ContextMenu("Generate")]
    public void Generate()
    {
        Clear();
        Physics.SyncTransforms(); // make sure raycasts see everything's current position (also in edit mode)
        rng = new System.Random(seed);

        Transform container = new GameObject(ContainerName).transform;
        container.SetParent(transform, false);

        var batches = new Dictionary<Material, List<CombineInstance>>();
        var tempMeshes = new List<Mesh>();

        int totalRuns = Mathf.Max(0, cableRuns) + Mathf.Max(0, wallRuns);
        for (int run = 0; run < totalRuns; run++)
        {
            List<SurfacePoint> path;
            if (run < cableRuns)
            {
                Vector3 start = transform.TransformPoint(RandomLocalPointInArea());
                path = BuildFloorPath(start, Range(0f, Mathf.PI * 2f), Range(runLength));
            }
            else
            {
                path = BuildWallPath();
            }
            if (path.Count < 2) continue;

            int bundle = rng.Next(Mathf.Max(1, wiresPerBundle.x), Mathf.Max(wiresPerBundle.x, wiresPerBundle.y) + 1);
            float baseRadius = Range(wireRadius);
            bool anyWire = false;

            for (int w = 0; w < bundle; w++)
            {
                float r = baseRadius * Range(0.8f, 1.2f);
                float sideOffset = (w - (bundle - 1) * 0.5f) * baseRadius * bundleSpacing;

                List<Vector3> points = Lift(OffsetAcrossSurface(path, sideOffset), r);
                if (points.Count < 2) continue;

                Mesh tube = BuildTube(points, r);
                tempMeshes.Add(tube);

                Material mat = PickMaterial();
                if (!batches.TryGetValue(mat, out var list)) batches[mat] = list = new List<CombineInstance>();
                list.Add(new CombineInstance { mesh = tube, transform = transform.worldToLocalMatrix });
                anyWire = true;
            }

            if (anyWire) PlaceEndProps(path, container);
        }

        // One mesh per material = very few draw calls
        foreach (var pair in batches)
        {
            var go = new GameObject("Wires - " + pair.Key.name);
            go.transform.SetParent(container, false);
            go.isStatic = true;

            var mesh = new Mesh { name = go.name, indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(pair.Value.ToArray(), true, true);
            mesh.RecalculateBounds();

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = pair.Key;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        foreach (Mesh m in tempMeshes) SafeDestroy(m);
    }

    [ContextMenu("Clear")]
    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name != ContainerName) continue;

            foreach (MeshFilter mf in child.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("Wires - ")) SafeDestroy(mf.sharedMesh);
            SafeDestroy(child.gameObject);
        }
    }

    public void NewSeed() => seed = Random.Range(int.MinValue, int.MaxValue);

    // ------------------------------------------------------------------ floor paths

    /// <summary>A path that wanders across the floor from a start point, snapped onto the ground.</summary>
    private List<SurfacePoint> BuildFloorPath(Vector3 startWorld, float heading, float length)
    {
        var result = new List<SurfacePoint>();
        float noiseSeed = Range(0f, 1000f);
        int steps = Mathf.Max(2, Mathf.CeilToInt(length / Spacing));
        Vector3 p = startWorld;

        for (int i = 0; i <= steps; i++)
        {
            if (!InsideArea(p)) break;

            if (TryGround(p, out RaycastHit hit)) result.Add(new SurfacePoint(hit.point, hit.normal));
            else if (result.Count > 0) break; // fell off the edge of the ground

            // Smooth random turning from Perlin noise
            float turn = (Mathf.PerlinNoise(noiseSeed, i * Spacing * 0.4f) - 0.5f) * 2f;
            heading += turn * curviness * Spacing;
            p += new Vector3(Mathf.Cos(heading), 0f, Mathf.Sin(heading)) * Spacing;
        }
        return result;
    }

    // ------------------------------------------------------------------ wall paths

    /// <summary>Finds a wall and builds a cable on it. Empty list if no wall was found.</summary>
    private List<SurfacePoint> BuildWallPath()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector3 origin = transform.TransformPoint(RandomLocalPointInArea());
            if (!TryGround(origin, out RaycastHit ground)) continue;

            Vector3 start = ground.point + Vector3.up * Range(wallHeight);
            float angle = Range(0f, Mathf.PI * 2f);
            Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

            if (!Physics.Raycast(start, dir, out RaycastHit wall, wallSearchDistance, wallLayers, QueryTriggerInteraction.Ignore))
                continue;
            if (Mathf.Abs(wall.normal.y) > WallMaxNormalY || !InsideArea(wall.point, 1f))
                continue;

            var wallStart = new SurfacePoint(wall.point, wall.normal);
            return Range(0f, 1f) < dropToFloorChance ? BuildDropPath(wallStart) : BuildAlongWallPath(wallStart);
        }
        return new List<SurfacePoint>();
    }

    /// <summary>Runs horizontally along a wall, wobbling a little up and down.</summary>
    private List<SurfacePoint> BuildAlongWallPath(SurfacePoint start)
    {
        Vector3 along = Vector3.Cross(Vector3.up, start.normal).normalized;
        if (rng.Next(2) == 0) along = -along;

        int steps = Mathf.Max(2, Mathf.CeilToInt(Range(alongWallLength) / Spacing));
        return WalkOnWall(start, along, steps, 0.25f, out _);
    }

    /// <summary>Runs down a wall to the floor, bends, and carries on across the floor.</summary>
    private List<SurfacePoint> BuildDropPath(SurfacePoint start)
    {
        int steps = Mathf.CeilToInt((wallHeight.y + 1f) / Spacing) + 2;
        List<SurfacePoint> path = WalkOnWall(start, Vector3.down, steps, 0.15f, out RaycastHit? floorHit);

        if (floorHit.HasValue && path.Count > 0)
        {
            SurfacePoint last = path[path.Count - 1];
            Vector3 floorPoint = floorHit.Value.point;

            // Rounded corner where the wall meets the floor
            Vector3 cornerPos = new Vector3(last.pos.x, floorPoint.y, last.pos.z);
            path.Add(new SurfacePoint(cornerPos, (last.normal + Vector3.up).normalized));

            // Carry on across the floor, heading away from the wall
            Vector3 away = new Vector3(last.normal.x, 0f, last.normal.z).normalized;
            float heading = Mathf.Atan2(away.z, away.x);
            List<SurfacePoint> floor = BuildFloorPath(cornerPos + away * Spacing, heading, Range(floorContinuation));
            path.AddRange(floor);
        }
        return path;
    }

    /// <summary>
    /// Walks across a wall surface in a direction, snapping every step onto the wall.
    /// Stops at the wall's edge, at an obstacle, or at the floor (reported in floorHit).
    /// </summary>
    private List<SurfacePoint> WalkOnWall(SurfacePoint start, Vector3 direction, int steps, float wobbleAmount,
                                          out RaycastHit? floorHit)
    {
        floorHit = null;
        var result = new List<SurfacePoint> { start };
        Vector3 p = start.pos;
        Vector3 n = start.normal;
        float noiseSeed = Range(0f, 1000f);
        LayerMask mask = SurfaceLayers;

        for (int i = 0; i < steps; i++)
        {
            Vector3 along = Vector3.ProjectOnPlane(direction, n).normalized;
            if (along.sqrMagnitude < 0.001f) break;
            Vector3 side = Vector3.Cross(n, along).normalized;

            float wobble = (Mathf.PerlinNoise(noiseSeed, i * Spacing * 0.4f) - 0.5f) * 2f * curviness * wobbleAmount;
            Vector3 step = (along + side * wobble).normalized * Spacing;

            // Something in the way (floor, ledge, inside corner)?
            Vector3 probeStart = p + n * 0.05f;
            if (Physics.Raycast(probeStart, step.normalized, out RaycastHit block, Spacing, mask, QueryTriggerInteraction.Ignore))
            {
                if (block.normal.y > FloorMinNormalY) floorHit = block;
                break;
            }

            // Snap the next point back onto the wall
            Vector3 q = p + step;
            if (!Physics.Raycast(q + n * 0.3f, -n, out RaycastHit snap, 0.6f, wallLayers, QueryTriggerInteraction.Ignore) ||
                Mathf.Abs(snap.normal.y) > 0.5f)
                break; // ran off the edge of the wall

            p = snap.point;
            n = snap.normal;
            result.Add(new SurfacePoint(p, n));
        }
        return result;
    }

    // ------------------------------------------------------------------ bundles

    /// <summary>Shifts a path sideways across the surface it lies on (for wires side by side).</summary>
    private List<SurfacePoint> OffsetAcrossSurface(List<SurfacePoint> path, float offset)
    {
        if (Mathf.Approximately(offset, 0f)) return path;

        var result = new List<SurfacePoint>(path.Count);
        LayerMask mask = SurfaceLayers;

        for (int i = 0; i < path.Count; i++)
        {
            Vector3 tangent = path[Mathf.Min(i + 1, path.Count - 1)].pos - path[Mathf.Max(i - 1, 0)].pos;
            Vector3 n = path[i].normal;
            Vector3 side = Vector3.Cross(n, tangent).normalized;
            Vector3 q = path[i].pos + side * offset;

            // Re-snap so the shifted wire still lies on the surface
            if (Physics.Raycast(q + n * 0.25f, -n, out RaycastHit hit, 0.5f, mask, QueryTriggerInteraction.Ignore))
                result.Add(new SurfacePoint(hit.point, hit.normal));
            else
                result.Add(new SurfacePoint(q, n));
        }
        return result;
    }

    /// <summary>Lifts the path off the surface by the wire's radius so the tube sits on top of it.</summary>
    private List<Vector3> Lift(List<SurfacePoint> path, float radius)
    {
        var result = new List<Vector3>(path.Count + 16);
        foreach (SurfacePoint sp in path) result.Add(sp.pos + sp.normal * (radius + groundOffset));

        if (tuckEnds && path.Count >= 2)
        {
            List<Vector3> startTail = TuckTail(path[0], path[1].pos, radius);
            startTail.Reverse();
            result.InsertRange(0, startTail);
            result.AddRange(TuckTail(path[path.Count - 1], path[path.Count - 2].pos, radius));
        }
        return result;
    }

    /// <summary>
    /// Extra points that carry on past the end of the wire and curve down into the surface
    /// (a quarter circle), so the wire looks like it goes into the floor or wall.
    /// </summary>
    private List<Vector3> TuckTail(SurfacePoint end, Vector3 previousPos, float radius)
    {
        var tail = new List<Vector3>();
        Vector3 n = end.normal;
        Vector3 forward = Vector3.ProjectOnPlane(end.pos - previousPos, n);
        if (forward.sqrMagnitude < 0.000001f) return tail;
        forward.Normalize();

        // Big enough to sink the whole tube below the surface
        float bend = Mathf.Max(tuckBendSize * radius * 2f, radius * 2.5f + groundOffset);
        Vector3 start = end.pos + n * (radius + groundOffset);

        const int steps = 6;
        for (int k = 1; k <= steps; k++)
        {
            float a = k / (float)steps * Mathf.PI * 0.5f;
            tail.Add(start + forward * (bend * Mathf.Sin(a)) - n * (bend * (1f - Mathf.Cos(a))));
        }
        return tail;
    }

    // ------------------------------------------------------------------ mesh

    /// <summary>Builds a round tube along the points, with capped ends.</summary>
    private Mesh BuildTube(List<Vector3> points, float radius)
    {
        int seg = Mathf.Clamp(roundness, 3, 16);
        int ringSize = seg + 1; // extra vertex for the UV seam
        int count = points.Count;

        var verts = new List<Vector3>(count * ringSize + 2 * (seg + 2));
        var normals = new List<Vector3>(verts.Capacity);
        var uvs = new List<Vector2>(verts.Capacity);
        var tris = new List<int>((count - 1) * seg * 6 + seg * 6);

        // Tangents and twist-free frames (parallel transport)
        var tangents = new Vector3[count];
        for (int i = 0; i < count; i++)
            tangents[i] = (points[Mathf.Min(i + 1, count - 1)] - points[Mathf.Max(i - 1, 0)]).normalized;

        Vector3 normal = Vector3.Cross(tangents[0], Vector3.up);
        if (normal.sqrMagnitude < 0.001f) normal = Vector3.Cross(tangents[0], Vector3.right);
        normal.Normalize();

        float distance = 0f;
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                distance += Vector3.Distance(points[i - 1], points[i]);
                Vector3 projected = Vector3.ProjectOnPlane(normal, tangents[i]);
                if (projected.sqrMagnitude > 0.0001f) normal = projected.normalized;
            }
            Vector3 binormal = Vector3.Cross(tangents[i], normal);

            for (int j = 0; j <= seg; j++)
            {
                float a = j / (float)seg * Mathf.PI * 2f;
                Vector3 n = Mathf.Cos(a) * normal + Mathf.Sin(a) * binormal;
                verts.Add(points[i] + n * radius);
                normals.Add(n);
                uvs.Add(new Vector2(j / (float)seg, distance * uvTiling));
            }
        }

        for (int i = 0; i < count - 1; i++)
        {
            for (int j = 0; j < seg; j++)
            {
                int a = i * ringSize + j;
                int b = a + ringSize;
                int c = a + 1;
                int d = b + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(c); tris.Add(d); tris.Add(b);
            }
        }

        // End caps
        AddCap(verts, normals, uvs, tris, 0, -tangents[0], seg, true);
        AddCap(verts, normals, uvs, tris, (count - 1) * ringSize, tangents[count - 1], seg, false);

        var mesh = new Mesh();
        mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        return mesh;
    }

    private static void AddCap(List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<int> tris,
                               int ringStart, Vector3 facing, int seg, bool isStart)
    {
        int centre = verts.Count;
        Vector3 centrePos = Vector3.zero;
        for (int j = 0; j < seg; j++) centrePos += verts[ringStart + j];
        centrePos /= seg;

        verts.Add(centrePos); normals.Add(facing); uvs.Add(new Vector2(0.5f, 0.5f));
        int first = verts.Count;
        for (int j = 0; j <= seg; j++)
        {
            verts.Add(verts[ringStart + j]);
            normals.Add(facing);
            uvs.Add(new Vector2(j / (float)seg, 0f));
        }

        for (int j = 0; j < seg; j++)
        {
            if (isStart) { tris.Add(centre); tris.Add(first + j + 1); tris.Add(first + j); }
            else { tris.Add(centre); tris.Add(first + j); tris.Add(first + j + 1); }
        }
    }

    // ------------------------------------------------------------------ props & materials

    private void PlaceEndProps(List<SurfacePoint> path, Transform parent)
    {
        if (endPrefabs == null || endPrefabs.Length == 0) return;

        for (int end = 0; end < 2; end++)
        {
            if (Range(0f, 1f) > endPrefabChance) continue;
            GameObject prefab = endPrefabs[rng.Next(endPrefabs.Length)];
            if (prefab == null) continue;

            SurfacePoint sp = end == 0 ? path[0] : path[path.Count - 1];
            Vector3 dir = end == 0 ? path[0].pos - path[1].pos : path[path.Count - 1].pos - path[path.Count - 2].pos;
            dir = Vector3.ProjectOnPlane(dir, sp.normal);
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.ProjectOnPlane(Vector3.forward, sp.normal);
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.ProjectOnPlane(Vector3.right, sp.normal);

            // The prop's up points out of the surface, so it sits flat on floors and walls alike
            Quaternion rot = Quaternion.LookRotation(dir.normalized, sp.normal);
            GameObject prop = Instantiate(prefab, sp.pos, rot, parent);
            prop.name = prefab.name;
        }
    }

    private Material PickMaterial()
    {
        bool glow = Range(0f, 1f) < glowChance;
        if (glow)
        {
            if (glowMaterials != null && glowMaterials.Length > 0)
            {
                Material g = glowMaterials[rng.Next(glowMaterials.Length)];
                if (g != null) return g;
            }
            return fallbackGlow != null ? fallbackGlow : (fallbackGlow = MakeFallback(true));
        }

        if (wireMaterials != null && wireMaterials.Length > 0)
        {
            Material m = wireMaterials[rng.Next(wireMaterials.Length)];
            if (m != null) return m;
        }
        return fallbackWire != null ? fallbackWire : (fallbackWire = MakeFallback(false));
    }

    private static Material MakeFallback(bool glow)
    {
        Debug.LogWarning("WireGenerator: no materials assigned, using a temporary one. " +
                         "Assign Wire Materials / Glow Materials so the wires keep their look after reloading the scene.");
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var mat = new Material(shader) { name = glow ? "Temp Glow Wire" : "Temp Wire" };
        Color baseColor = glow ? new Color(0f, 0.9f, 1f) : new Color(0.06f, 0.06f, 0.07f);
        mat.SetColor("_BaseColor", baseColor);
        mat.SetColor("_Color", baseColor);
        if (glow)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", baseColor * 4f);
        }
        return mat;
    }

    // ------------------------------------------------------------------ helpers

    private Vector3 RandomLocalPointInArea() =>
        new Vector3(Range(-0.5f, 0.5f) * areaSize.x, 0f, Range(-0.5f, 0.5f) * areaSize.y);

    private bool InsideArea(Vector3 world, float margin = 0f)
    {
        Vector3 local = transform.InverseTransformPoint(world);
        return Mathf.Abs(local.x) <= areaSize.x * 0.5f + margin && Mathf.Abs(local.z) <= areaSize.y * 0.5f + margin;
    }

    private bool TryGround(Vector3 world, out RaycastHit hit)
    {
        var origin = new Vector3(world.x, transform.position.y + rayHeight, world.z);
        return Physics.Raycast(origin, Vector3.down, out hit, rayHeight * 2f, groundLayers, QueryTriggerInteraction.Ignore);
    }

    private float Range(float min, float max) => min + (float)rng.NextDouble() * (max - min);
    private float Range(Vector2 minMax) => Range(minMax.x, minMax.y);

    private static void SafeDestroy(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0f, 1f, 1f, 0.6f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(areaSize.x, 0.05f, areaSize.y));
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(WireGenerator))]
public class WireGeneratorEditor : UnityEditor.Editor
{
    private bool autoRegenerate;

    public override void OnInspectorGUI()
    {
        var gen = (WireGenerator)target;

        UnityEditor.EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        bool changed = UnityEditor.EditorGUI.EndChangeCheck();

        GUILayout.Space(8);
        autoRegenerate = UnityEditor.EditorGUILayout.ToggleLeft("Regenerate when settings change", autoRegenerate);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Generate", GUILayout.Height(28))) Run(gen, gen.Generate);
        if (GUILayout.Button("New Seed + Generate", GUILayout.Height(28)))
        {
            UnityEditor.Undo.RecordObject(gen, "New wire seed");
            gen.NewSeed();
            Run(gen, gen.Generate);
        }
        if (GUILayout.Button("Clear", GUILayout.Height(28))) Run(gen, gen.Clear);
        GUILayout.EndHorizontal();

        if (changed && autoRegenerate && !Application.isPlaying) Run(gen, gen.Generate);
    }

    private static void Run(WireGenerator gen, System.Action action)
    {
        action();
        UnityEditor.EditorUtility.SetDirty(gen);
        if (!Application.isPlaying)
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
    }
}
#endif