using UnityEngine;

public class ScreenLightSync : MonoBehaviour
{
    [Header("References")]
    public Light screenLight;
    public Renderer screenRenderer;
    public string texturePropertyName = "_BaseMap"; // Match your Shader Graph Reference name

    [Header("Settings")]
    public float updateInterval = 0.1f; // 10 times/sec is plenty for smooth light
    public float intensityMultiplier = 3.0f;

    private Texture2D readbackTex;
    private float timer;

    void Start()
    {
        // Tiny 1x1 texture used to sample the average color of RenderTextures
        readbackTex = new Texture2D(1, 1, TextureFormat.RGB24, false);
    }

    void Update()
    {
        if (screenLight == null || screenRenderer == null) return;

        timer += Time.deltaTime;
        if (timer < updateInterval) return;
        timer = 0f;

        Texture tex = screenRenderer.material.GetTexture(texturePropertyName);
        if (tex == null) return;

        Color sampledColor = Color.black;

        if (tex is RenderTexture rt)
        {
            // Downsample GPU RenderTexture into 1x1 pixel to get average screen color
            RenderTexture prev = RenderTexture.active;
            RenderTexture temp = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.Default);
            Graphics.Blit(rt, temp);
            RenderTexture.active = temp;
            readbackTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
            readbackTex.Apply();
            sampledColor = readbackTex.GetPixel(0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(temp);
        }
        else if (tex is Texture2D tex2D && tex2D.isReadable)
        {
            // Sample the center pixel of a static Texture2D
            sampledColor = tex2D.GetPixelBilinear(0.5f, 0.5f);
        }

        screenLight.color = sampledColor;
        screenLight.intensity = sampledColor.grayscale * intensityMultiplier;
    }

    void OnDestroy()
    {
        if (readbackTex != null) Destroy(readbackTex);
    }
}