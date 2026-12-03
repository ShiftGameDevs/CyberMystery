using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Real-time mirror reflections for puddles in HDRP.
///
/// Sets up an HDRP Planar Reflection Probe on this object. The mirror plane is this object's
/// height (facing up). Shiny surfaces inside the area, like the puddle decals from
/// PuddleGenerator, show the reflection automatically. Fresnel, lighting and fog are handled by HDRP.
///
/// Put this on an object at ground level (the PuddleGenerator object, which keeps the area in sync).
/// </summary>
[ExecuteAlways, DisallowMultipleComponent]
public class PlanarReflection : MonoBehaviour
{
    [Tooltip("Size of the reflecting area in metres (X, Z), centred on this object. PuddleGenerator sets this for you.")]
    [SerializeField] private Vector2 areaSize = new Vector2(30f, 30f);

    [Tooltip("How far above and below the mirror plane surfaces still get the reflection.")]
    [SerializeField] private float influenceHeight = 1f;

    [Tooltip("Reflection fades out over this distance at the edges of the area.")]
    [SerializeField] private float edgeBlend = 1f;

    [Tooltip("Layers that show up in reflections. Leave UI out.")]
    [SerializeField] private LayerMask reflectLayers = ~(1 << 5);

    [Tooltip("Brightness of the reflection. 1 = physically correct (subtle when looking down). " +
             "Raise it for stylised, mirror-like puddles. Also affects other shiny surfaces in the area.")]
    [Range(0f, 10f)]
    [SerializeField] private float intensity = 1.5f;

    [Tooltip("Off = reflected objects aren't fogged (fog is still applied once when you look at the puddle). " +
             "Keeps neon reflections bright in heavy fog.")]
    [SerializeField] private bool fogInReflection = false;

    private void OnEnable() => Apply(true);
    private void OnValidate() => Apply(false); // can't add components during OnValidate

    public void SetArea(Vector2 size)
    {
        areaSize = size;
        Apply(true);
    }

    private void Apply(bool allowAdd)
    {
        var probe = GetComponent<PlanarReflectionProbe>();
        if (probe == null)
        {
            if (!allowAdd) return;
            probe = gameObject.AddComponent<PlanarReflectionProbe>();
        }

        if (probe.mode != ProbeSettings.Mode.Realtime) probe.mode = ProbeSettings.Mode.Realtime;
        probe.realtimeMode = ProbeSettings.RealtimeMode.EveryFrame;
        probe.settingsRaw.cameraSettings.culling.cullingMask = reflectLayers;
        probe.multiplier = intensity;

        // Override just the fog frame setting for the reflection camera
        ref var cam = ref probe.settingsRaw.cameraSettings;
        cam.customRenderingSettings = true;
        cam.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.AtmosphericScattering] = true;
        cam.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.AtmosphericScattering, fogInReflection);

        var influence = probe.influenceVolume;
        influence.shape = InfluenceShape.Box;
        influence.boxSize = new Vector3(Mathf.Max(0.1f, areaSize.x), Mathf.Max(0.1f, influenceHeight), Mathf.Max(0.1f, areaSize.y));
        float blend = Mathf.Clamp(edgeBlend, 0f, Mathf.Min(areaSize.x, areaSize.y) * 0.5f);
        influence.boxBlendDistancePositive = new Vector3(blend, 0f, blend);
        influence.boxBlendDistanceNegative = new Vector3(blend, 0f, blend);
    }
}
