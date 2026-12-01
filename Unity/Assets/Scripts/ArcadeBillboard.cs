using UnityEngine;

/// <summary>Keeps a quad facing the main camera.</summary>
public sealed class ArcadeBillboard : MonoBehaviour
{
    void LateUpdate()
    {
        Camera cam = ArcadeHub.I != null ? ArcadeHub.I.Cam : Camera.main;
        if (cam != null) transform.rotation = cam.transform.rotation;
    }
}
