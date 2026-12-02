using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Real-time mirror reflections for flat water (puddles) in URP.
///
/// A hidden second camera renders the scene mirrored across a horizontal plane at this
/// object's height, into a texture the Puddle shader reads (_PlanarReflectionTexture).
///
/// Put this on an object at ground level (the PuddleGenerator object is a good place).
/// Everything reflected must be on one of the Reflect Layers.
/// </summary>
[DefaultExecutionOrder(10000)] // run after camera scripts, so the reflection matches this frame's view
public class PlanarReflection : MonoBehaviour
{
    [Tooltip("Camera to reflect. Empty = the main camera.")]
    [SerializeField] private Camera targetCamera;

    [Tooltip("Reflection texture size compared to the screen. Lower = faster, blurrier.")]
    [Range(0.1f, 1f)]
    [SerializeField] private float resolutionScale = 0.5f;

    [Tooltip("Layers that show up in reflections. Leave Water (the puddles themselves) and UI out.")]
    [SerializeField] private LayerMask reflectLayers = ~((1 << 4) | (1 << 5));

    [Tooltip("Shadows in the reflection. Looks nicer, costs more.")]
    [SerializeField] private bool reflectShadows = false;

    [Tooltip("Nudges the mirror plane to hide seams where objects touch the water.")]
    [SerializeField] private float clipPlaneOffset = 0.02f;

    private static readonly int ReflectionTexId = Shader.PropertyToID("_PlanarReflectionTexture");

    private Camera reflectionCamera;
    private RenderTexture reflectionTexture;

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += OnEndCamera;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.endCameraRendering -= OnEndCamera;
        GL.invertCulling = false;

        if (reflectionCamera != null) DestroySafe(reflectionCamera.gameObject);
        if (reflectionTexture != null) { reflectionTexture.Release(); DestroySafe(reflectionTexture); }
        reflectionCamera = null;
        reflectionTexture = null;
        Shader.SetGlobalTexture(ReflectionTexId, Texture2D.blackTexture);
    }

    private void LateUpdate()
    {
        Camera src = targetCamera != null ? targetCamera : Camera.main;
        if (src == null) return;

        EnsureResources(src);

        Vector3 planePos = transform.position;
        Vector3 normal = Vector3.up;

        // Nothing to reflect if the camera is below the water
        bool above = Vector3.Dot(src.transform.position - planePos, normal) > 0.01f;
        reflectionCamera.enabled = above;
        if (!above) return;

        // Match the main camera's lens
        reflectionCamera.orthographic = src.orthographic;
        reflectionCamera.orthographicSize = src.orthographicSize;
        reflectionCamera.fieldOfView = src.fieldOfView;
        reflectionCamera.aspect = src.aspect;
        reflectionCamera.nearClipPlane = src.nearClipPlane;
        reflectionCamera.farClipPlane = src.farClipPlane;
        reflectionCamera.clearFlags = src.clearFlags;
        reflectionCamera.backgroundColor = src.backgroundColor;
        reflectionCamera.cullingMask = reflectLayers;

        // Mirror the view across the water plane
        float d = -Vector3.Dot(normal, planePos) - clipPlaneOffset;
        var plane = new Vector4(normal.x, normal.y, normal.z, d);
        Matrix4x4 reflection = CalculateReflectionMatrix(plane);

        reflectionCamera.transform.position = reflection.MultiplyPoint(src.transform.position);
        reflectionCamera.worldToCameraMatrix = src.worldToCameraMatrix * reflection;

        // Clip away everything below the water so it doesn't show up in the reflection
        Vector4 clipPlane = CameraSpacePlane(reflectionCamera, planePos, normal);
        reflectionCamera.projectionMatrix = src.CalculateObliqueMatrix(clipPlane);

        Shader.SetGlobalTexture(ReflectionTexId, reflectionTexture);
    }

    private void EnsureResources(Camera src)
    {
        int width = Mathf.Max(16, Mathf.RoundToInt(src.pixelWidth * resolutionScale));
        int height = Mathf.Max(16, Mathf.RoundToInt(src.pixelHeight * resolutionScale));

        if (reflectionTexture == null || reflectionTexture.width != width || reflectionTexture.height != height)
        {
            if (reflectionTexture != null) { reflectionTexture.Release(); DestroySafe(reflectionTexture); }
            reflectionTexture = new RenderTexture(width, height, 24, RenderTextureFormat.DefaultHDR)
            {
                name = "Planar Reflection",
                useMipMap = false,
                hideFlags = HideFlags.DontSave
            };
            reflectionTexture.Create();
            if (reflectionCamera != null) reflectionCamera.targetTexture = reflectionTexture;
        }

        if (reflectionCamera == null)
        {
            var go = new GameObject("Planar Reflection Camera") { hideFlags = HideFlags.HideAndDontSave };
            reflectionCamera = go.AddComponent<Camera>();
            reflectionCamera.targetTexture = reflectionTexture;
            reflectionCamera.depth = src.depth - 10; // render before the main camera

            var data = reflectionCamera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = reflectShadows;
            data.requiresColorTexture = false;
            data.requiresDepthTexture = false;
            data.antialiasing = AntialiasingMode.None;
        }
    }

    // A mirrored view flips which side of each triangle faces the camera, so flip culling
    // while the reflection camera renders
    private void OnBeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (cam == reflectionCamera) GL.invertCulling = true;
    }

    private void OnEndCamera(ScriptableRenderContext context, Camera cam)
    {
        if (cam == reflectionCamera) GL.invertCulling = false;
    }

    private Vector4 CameraSpacePlane(Camera cam, Vector3 pos, Vector3 normal)
    {
        Vector3 offsetPos = pos + normal * clipPlaneOffset;
        Matrix4x4 m = cam.worldToCameraMatrix;
        Vector3 camPos = m.MultiplyPoint(offsetPos);
        Vector3 camNormal = m.MultiplyVector(normal).normalized;
        return new Vector4(camNormal.x, camNormal.y, camNormal.z, -Vector3.Dot(camPos, camNormal));
    }

    private static Matrix4x4 CalculateReflectionMatrix(Vector4 p)
    {
        var m = Matrix4x4.identity;
        m.m00 = 1f - 2f * p.x * p.x; m.m01 = -2f * p.x * p.y;      m.m02 = -2f * p.x * p.z;      m.m03 = -2f * p.w * p.x;
        m.m10 = -2f * p.y * p.x;      m.m11 = 1f - 2f * p.y * p.y; m.m12 = -2f * p.y * p.z;      m.m13 = -2f * p.w * p.y;
        m.m20 = -2f * p.z * p.x;      m.m21 = -2f * p.z * p.y;      m.m22 = 1f - 2f * p.z * p.z; m.m23 = -2f * p.w * p.z;
        m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
        return m;
    }

    private static void DestroySafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
