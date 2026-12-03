using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Holographic police tape for HDRP.
///
/// The tape stretches between this object's child objects (its "posts"), in Hierarchy order,
/// sagging slightly between them. It glows, scrolls its text, flutters, flickers and
/// glitches now and then. Move the posts and the tape follows, in the editor too.
///
/// Setup: add this to an empty GameObject, click "Add Post" a few times (or drop your own
/// objects in as children), then click "Create Hologram Material".
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class HoloTape : MonoBehaviour
{
    [Header("Shape")]
    [Tooltip("Tape height in metres.")]
    [SerializeField] private float width = 0.08f;
    [Tooltip("How much the tape droops between posts, per metre of tape.")]
    [SerializeField] private float sag = 0.03f;
    [Tooltip("Join the last post back to the first (to fence off an area).")]
    [SerializeField] private bool closedLoop = false;
    [Tooltip("Mesh detail: distance between points along the tape.")]
    [SerializeField] private float resolution = 0.1f;

    [Header("Glow")]
    [SerializeField] private Color tint = new Color(1f, 0.82f, 0.1f); // classic tape yellow
    [Tooltip("Brightness. Above 1 blooms if your Volume has Bloom.")]
    [SerializeField] private float intensity = 2f;

    [Header("Animation")]
    [Tooltip("How fast the text slides along the tape. Negative = other way.")]
    [SerializeField] private float scrollSpeed = 0.15f;
    [Tooltip("How much the tape twists in the wind, in degrees.")]
    [SerializeField] private float flutter = 12f;
    [SerializeField] private float flutterSpeed = 2f;
    [Tooltip("How much the brightness wavers (0 = steady).")]
    [Range(0f, 1f)]
    [SerializeField] private float flicker = 0.25f;
    [Tooltip("Average seconds between glitches (0 = never).")]
    [SerializeField] private float glitchInterval = 3f;
    [Tooltip("How far the tape jumps sideways during a glitch, in metres.")]
    [SerializeField] private float glitchJitter = 0.02f;

    [Header("Texture")]
    [Tooltip("Width ÷ height of the tape texture. Set automatically by 'Create Hologram Material'.")]
    [SerializeField] private float textureAspect = 8f;

    private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
    private static readonly int MapStId = Shader.PropertyToID("_UnlitColorMap_ST");

    private Mesh mesh;
    private MaterialPropertyBlock block;
    private readonly List<Vector3> verts = new List<Vector3>();
    private readonly List<Vector2> uvs = new List<Vector2>();
    private readonly List<int> tris = new List<int>();

    private float glitchUntil;
    private float nextGlitch;
    private float scrollOffset;

    public void SetTextureAspect(float aspect) => textureAspect = aspect;

    private void OnEnable()
    {
        mesh = new Mesh { name = "Holo Tape" };
        mesh.MarkDynamic();
        mesh.hideFlags = HideFlags.DontSave;
        GetComponent<MeshFilter>().sharedMesh = mesh;
        block = new MaterialPropertyBlock();
        nextGlitch = Time.time + Random.Range(0.5f, 1.5f) * glitchInterval;
    }

    private void OnDisable()
    {
        if (mesh == null) return;
        if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh);
    }

    private void LateUpdate()
    {
        float t = Application.isPlaying ? Time.time : (float)Time.realtimeSinceStartupAsDouble;
        float dt = Application.isPlaying ? Time.deltaTime : 0f;

        // Glitches: short bursts of jitter and brightness
        bool glitching = t < glitchUntil;
        if (Application.isPlaying && glitchInterval > 0f && t >= nextGlitch)
        {
            glitchUntil = t + Random.Range(0.05f, 0.18f);
            nextGlitch = t + Random.Range(0.4f, 1.6f) * glitchInterval;
            scrollOffset += Random.Range(-0.3f, 0.3f); // text skips
            glitching = true;
        }

        scrollOffset += scrollSpeed * dt;
        BuildMesh(t, glitching);
        ApplyLook(t, glitching);
    }

    // ------------------------------------------------------------------ mesh

    private void BuildMesh(float time, bool glitching)
    {
        verts.Clear(); uvs.Clear(); tris.Clear();

        int posts = transform.childCount;
        if (posts < 2) { mesh.Clear(); return; }

        int segments = closedLoop && posts > 2 ? posts : posts - 1;
        float distance = 0f;      // along the tape, for the texture
        float w = Mathf.Max(0.001f, width);
        float step = Mathf.Max(0.02f, resolution);

        for (int s = 0; s < segments; s++)
        {
            Vector3 a = transform.InverseTransformPoint(transform.GetChild(s).position);
            Vector3 b = transform.InverseTransformPoint(transform.GetChild((s + 1) % posts).position);
            float length = Vector3.Distance(a, b);
            if (length < 0.001f) continue;

            Vector3 tangent = (b - a) / length;
            Vector3 up = Vector3.ProjectOnPlane(transform.InverseTransformDirection(Vector3.up), tangent);
            if (up.sqrMagnitude < 0.0001f) up = Vector3.ProjectOnPlane(Vector3.forward, tangent);
            up.Normalize();
            Vector3 side = Vector3.Cross(tangent, up);

            int samples = Mathf.Max(2, Mathf.CeilToInt(length / step) + 1);
            float glitchShift = glitching ? Random.Range(-1f, 1f) * glitchJitter : 0f;
            int segStart = verts.Count;

            for (int i = 0; i < samples; i++)
            {
                float u = i / (float)(samples - 1);
                float bulge = 4f * u * (1f - u); // 0 at the posts, 1 in the middle

                Vector3 centre = Vector3.Lerp(a, b, u);
                centre -= up * (sag * length * bulge);                       // droop
                centre += side * (glitchShift * bulge);                      // glitch jump

                float twist = Mathf.Sin(time * flutterSpeed + (distance + u * length) * 1.7f + s) * flutter * bulge;
                Vector3 across = Quaternion.AngleAxis(twist, tangent) * up * (w * 0.5f);

                verts.Add(centre - across);
                verts.Add(centre + across);
                float texU = (distance + u * length) / (w * textureAspect);
                uvs.Add(new Vector2(texU, 0f));
                uvs.Add(new Vector2(texU, 1f));
            }

            for (int i = 0; i < samples - 1; i++)
            {
                int v = segStart + i * 2;
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                tris.Add(v + 1); tris.Add(v + 3); tris.Add(v + 2);
            }

            distance += length;
        }

        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    // ------------------------------------------------------------------ glow & scrolling

    private void ApplyLook(float time, bool glitching)
    {
        var mr = GetComponent<MeshRenderer>();
        if (mr.sharedMaterial == null) return;

        float wobble = 1f - flicker * Mathf.PerlinNoise(time * 6f, 0.37f);
        if (flicker > 0f && Mathf.PerlinNoise(time * 23f, 4.2f) > 0.82f) wobble *= 0.35f; // quick dropouts
        float brightness = intensity * wobble * (glitching ? Random.Range(0.3f, 2.2f) : 1f);

        mr.GetPropertyBlock(block);
        block.SetColor(ColorId, tint * brightness);
        block.SetVector(MapStId, new Vector4(1f, 1f, scrollOffset, 0f));
        mr.SetPropertyBlock(block);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(tint.r, tint.g, tint.b, 0.8f);
        for (int i = 0; i < transform.childCount; i++)
            Gizmos.DrawWireSphere(transform.GetChild(i).position, 0.05f);
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(HoloTape))]
public class HoloTapeEditor : UnityEditor.Editor
{
    private const string Folder = "Assets/HoloTape";

    private string tapeText = "POLICE LINE * DO NOT CROSS * ";

    public override void OnInspectorGUI()
    {
        var tape = (HoloTape)target;
        DrawDefaultInspector();

        GUILayout.Space(8);
        if (GUILayout.Button("Add Post", GUILayout.Height(24))) AddPost(tape);

        GUILayout.Space(4);
        UnityEditor.EditorGUILayout.LabelField("Tape text (A-Z, spaces, * for a diamond, - for a dash)");
        tapeText = UnityEditor.EditorGUILayout.TextField(tapeText);
        if (GUILayout.Button("Create Hologram Material", GUILayout.Height(28))) CreateMaterial(tape, tapeText);
    }

    private static void AddPost(HoloTape tape)
    {
        int n = tape.transform.childCount;
        var post = new GameObject("Post " + (n + 1));
        UnityEditor.Undo.RegisterCreatedObjectUndo(post, "Add tape post");
        post.transform.SetParent(tape.transform, false);
        Vector3 last = n > 0 ? tape.transform.GetChild(n - 1).localPosition : new Vector3(0f, 1f, 0f);
        post.transform.localPosition = n > 0 ? last + Vector3.right * 2f : last;
        UnityEditor.Selection.activeGameObject = post;
    }

    // ------------------------------------------------------------------ material

    private static void CreateMaterial(HoloTape tape, string text)
    {
        if (!UnityEditor.AssetDatabase.IsValidFolder(Folder)) UnityEditor.AssetDatabase.CreateFolder("Assets", "HoloTape");

        string safeName = MakeFileName(text);
        string texPath = $"{Folder}/HoloTape_{safeName}.png";
        string matPath = $"{Folder}/HoloTape_{safeName}.mat";

        float aspect = BakeTexture(text, texPath);
        var tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

        var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find("HDRP/Unlit"));
            UnityEditor.AssetDatabase.CreateAsset(mat, matPath);
        }
        mat.SetTexture("_UnlitColorMap", tex);
        mat.SetColor("_UnlitColor", Color.white);
        mat.SetFloat("_SurfaceType", 1f);              // transparent
        mat.SetFloat("_BlendMode", 1f);                // additive: glows, black = see-through
        mat.SetFloat("_DoubleSidedEnable", 1f);        // visible from both sides
        mat.SetFloat("_EnableFogOnTransparent", 1f);   // sits inside your fog
        mat.SetFloat("_TransparentZWrite", 0f);
        HDMaterial.ValidateMaterial(mat);
        UnityEditor.EditorUtility.SetDirty(mat);
        UnityEditor.AssetDatabase.SaveAssets();

        var mr = tape.GetComponent<MeshRenderer>();
        UnityEditor.Undo.RecordObject(mr, "Assign holo tape material");
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        UnityEditor.Undo.RecordObject(tape, "Set tape aspect");
        tape.SetTextureAspect(aspect);
        UnityEditor.EditorUtility.SetDirty(tape);
    }

    private static string MakeFileName(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in text.ToUpperInvariant())
            if (c >= 'A' && c <= 'Z') sb.Append(c);
            else if (c == ' ' && sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
        string s = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(s) ? "Tape" : (s.Length > 32 ? s.Substring(0, 32) : s);
    }

    /// <summary>
    /// Draws the tape graphic in a blocky pixel font: glowing border lines, faint scanlines and
    /// the text. Black = see-through (the material is additive). Returns width ÷ height.
    /// </summary>
    private static float BakeTexture(string text, string path)
    {
        if (string.IsNullOrEmpty(text)) text = " ";
        text = text.ToUpperInvariant();

        const int height = 128;
        const int scale = 8;               // each font pixel = 8x8 texture pixels
        const int advance = 6 * scale;     // 5 wide + 1 gap
        const int textTop = 36;            // 7 rows * 8 = 56 tall, centred
        int texWidth = text.Length * advance;

        var tex = new Texture2D(texWidth, height, TextureFormat.RGBA32, true);
        var px = new Color32[texWidth * height];

        for (int y = 0; y < height; y++)
        {
            int row = height - 1 - y; // row 0 = top
            bool border = (row >= 8 && row < 15) || (row >= 113 && row < 120);
            float scan = (row % 4 < 2) ? 0.16f : 0.07f;
            float value = border ? 0.85f : scan;
            byte b = (byte)(value * 255f);
            for (int x = 0; x < texWidth; x++) px[y * texWidth + x] = new Color32(b, b, b, 255);
        }

        for (int i = 0; i < text.Length; i++)
        {
            string[] glyph = Glyph(text[i]);
            if (glyph == null) continue;
            int gx = i * advance + scale / 2;

            for (int gy = 0; gy < 7; gy++)
            for (int gxp = 0; gxp < 5; gxp++)
            {
                if (glyph[gy][gxp] != '1') continue;
                for (int sy = 0; sy < scale; sy++)
                for (int sx = 0; sx < scale; sx++)
                {
                    int x = gx + gxp * scale + sx;
                    int row = textTop + gy * scale + sy;
                    int y = height - 1 - row;
                    // Light scanline texture inside the letters too, for a projected look
                    byte v = (byte)((row % 4 < 3) ? 255 : 190);
                    px[y * texWidth + x] = new Color32(v, v, v, 255);
                }
            }
        }

        tex.SetPixels32(px);
        tex.Apply();
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        UnityEditor.AssetDatabase.ImportAsset(path);
        var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
        importer.wrapModeU = TextureWrapMode.Repeat;
        importer.wrapModeV = TextureWrapMode.Clamp;
        importer.mipmapEnabled = true;
        importer.npotScale = UnityEditor.TextureImporterNPOTScale.None; // keep exact width so it tiles
        importer.maxTextureSize = 8192;
        importer.SaveAndReimport();

        return texWidth / (float)height;
    }

    // 5x7 pixel font
    private static string[] Glyph(char c)
    {
        switch (c)
        {
            case 'A': return new[] { "01110", "10001", "10001", "11111", "10001", "10001", "10001" };
            case 'B': return new[] { "11110", "10001", "10001", "11110", "10001", "10001", "11110" };
            case 'C': return new[] { "01111", "10000", "10000", "10000", "10000", "10000", "01111" };
            case 'D': return new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" };
            case 'E': return new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" };
            case 'F': return new[] { "11111", "10000", "10000", "11110", "10000", "10000", "10000" };
            case 'G': return new[] { "01111", "10000", "10000", "10111", "10001", "10001", "01111" };
            case 'H': return new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" };
            case 'I': return new[] { "11111", "00100", "00100", "00100", "00100", "00100", "11111" };
            case 'J': return new[] { "00111", "00010", "00010", "00010", "00010", "10010", "01100" };
            case 'K': return new[] { "10001", "10010", "10100", "11000", "10100", "10010", "10001" };
            case 'L': return new[] { "10000", "10000", "10000", "10000", "10000", "10000", "11111" };
            case 'M': return new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" };
            case 'N': return new[] { "10001", "11001", "11001", "10101", "10011", "10011", "10001" };
            case 'O': return new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" };
            case 'P': return new[] { "11110", "10001", "10001", "11110", "10000", "10000", "10000" };
            case 'Q': return new[] { "01110", "10001", "10001", "10001", "10101", "10010", "01101" };
            case 'R': return new[] { "11110", "10001", "10001", "11110", "10100", "10010", "10001" };
            case 'S': return new[] { "01111", "10000", "10000", "01110", "00001", "00001", "11110" };
            case 'T': return new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" };
            case 'U': return new[] { "10001", "10001", "10001", "10001", "10001", "10001", "01110" };
            case 'V': return new[] { "10001", "10001", "10001", "10001", "10001", "01010", "00100" };
            case 'W': return new[] { "10001", "10001", "10001", "10101", "10101", "10101", "01010" };
            case 'X': return new[] { "10001", "10001", "01010", "00100", "01010", "10001", "10001" };
            case 'Y': return new[] { "10001", "10001", "01010", "00100", "00100", "00100", "00100" };
            case 'Z': return new[] { "11111", "00001", "00010", "00100", "01000", "10000", "11111" };
            case '*': return new[] { "00000", "00100", "01110", "11111", "01110", "00100", "00000" };
            case '-': return new[] { "00000", "00000", "00000", "11111", "00000", "00000", "00000" };
            default: return null; // space or unsupported
        }
    }
}
#endif
