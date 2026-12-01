using UnityEngine;

/// <summary>Bloom + vignette image effect for the built-in render pipeline.</summary>
[RequireComponent(typeof(Camera))]
public sealed class ArcadeBloom : MonoBehaviour
{
    public float threshold = 0.9f;
    public float intensity = 0.85f;
    public float vignette = 0.9f;

    const int Levels = 5;
    readonly RenderTexture[] chain = new RenderTexture[Levels];
    Material material;
    bool unsupported;

    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (material == null && !unsupported)
        {
            Shader shader = Resources.Load<Shader>("ArcadeShaders/ArcadeBloom");
            if (shader == null || !shader.isSupported) unsupported = true;
            else material = new Material(shader);
        }
        if (unsupported)
        {
            Graphics.Blit(source, destination);
            return;
        }
        material.SetFloat("_Threshold", threshold);
        material.SetFloat("_Intensity", intensity);
        material.SetFloat("_Vignette", vignette);

        int width = source.width / 2, height = source.height / 2;
        int used = 0;
        for (int i = 0; i < Levels && width >= 8 && height >= 8; i++)
        {
            chain[i] = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.DefaultHDR);
            chain[i].filterMode = FilterMode.Bilinear;
            Graphics.Blit(i == 0 ? source : chain[i - 1], chain[i], material, i == 0 ? 0 : 1);
            used++;
            width /= 2;
            height /= 2;
        }
        for (int i = used - 1; i > 0; i--) Graphics.Blit(chain[i], chain[i - 1], material, 2);
        if (used > 0) material.SetTexture("_BloomTex", chain[0]);
        Graphics.Blit(source, destination, material, 3);
        for (int i = 0; i < used; i++)
        {
            RenderTexture.ReleaseTemporary(chain[i]);
            chain[i] = null;
        }
    }
}
