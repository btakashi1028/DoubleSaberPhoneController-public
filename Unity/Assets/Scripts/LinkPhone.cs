using UnityEngine;

/// <summary>
/// The player's phone, on screen. It mirrors the real phone's attitude live and is the one
/// object every screen shares: on the link screen it idles, in the menu it sprouts the tool of
/// whichever hold the player is in, and before each game it shows the hold to take (a ghost)
/// while a ring fills. Anyone who wants it visible calls <see cref="Request"/> every frame;
/// when nobody asks it folds away.
/// </summary>
public sealed class LinkPhone : MonoBehaviour
{
    public enum Tool { None, Blade, Wings, Bars }

    public static readonly Vector3 MenuAnchor = new Vector3(0f, 0.18f, 3.1f);
    public static readonly Vector3 GateAnchor = new Vector3(0f, -0.02f, 2.9f);

    const float Width = 0.46f, Height = 0.96f, Depth = 0.05f;
    // Seen a little from above, the way one looks down at a phone in hand; a flat phone
    // would otherwise be edge-on to the camera.
    static readonly Quaternion ViewTilt = Quaternion.Euler(-22f, 0f, 0f);

    Transform root, model, ghost, blade, wings, bars;
    Material bodyMaterial, screenMaterial, ghostMaterial, bladeMaterial, wingMaterial, barMaterial;
    readonly float[] toolAmount = new float[4];
    float shown;
    Color accent = Color.white;

    bool requested, idle;
    Vector3 anchor = MenuAnchor, wantAnchor = MenuAnchor;
    Tool wantTool;
    Color wantAccent = Color.white;
    float wantGlow;
    Quaternion? wantGhost;

    /// <summary>Where the phone's centre is on the HUD canvas this frame.</summary>
    public Vector2 UiCenter { get; private set; }
    public bool Visible { get { return shown > 0.05f; } }

    public static LinkPhone Build(Transform parent)
    {
        LinkPhone phone = new GameObject("Link phone").AddComponent<LinkPhone>();
        phone.transform.SetParent(parent, false);
        phone.Construct();
        return phone;
    }

    void Construct()
    {
        root = new GameObject("Root").transform;
        root.SetParent(transform, false);
        model = new GameObject("Model").transform;
        model.SetParent(root, false);

        bodyMaterial = Fx.Lit(new Color(0.07f, 0.08f, 0.1f), Color.white, 0.9f, 2.2f);
        screenMaterial = Fx.Glow(Color.white, 1f);
        Material bezel = Fx.Glow(new Color(0.02f, 0.025f, 0.035f), 1f);
        Fx.Prim(PrimitiveType.Cube, "Body", model, Vector3.zero, new Vector3(Width, Height, Depth), bodyMaterial);
        // The screen faces the player (-Z; +Z is out of the phone's back).
        Fx.Prim(PrimitiveType.Cube, "Bezel", model, new Vector3(0f, 0f, -Depth * 0.5f - 0.002f), new Vector3(Width - 0.02f, Height - 0.02f, 0.003f), bezel);
        Fx.Prim(PrimitiveType.Cube, "Screen", model, new Vector3(0f, -0.01f, -Depth * 0.5f - 0.004f), new Vector3(Width - 0.06f, Height - 0.1f, 0.003f), screenMaterial);
        Fx.Prim(PrimitiveType.Sphere, "Camera", model, new Vector3(0f, Height * 0.5f - 0.035f, -Depth * 0.5f - 0.004f), new Vector3(0.025f, 0.025f, 0.004f), bezel);
        Fx.Prim(PrimitiveType.Cube, "Lens", model, new Vector3(-0.12f, Height * 0.5f - 0.11f, Depth * 0.5f + 0.006f), new Vector3(0.12f, 0.12f, 0.012f), bezel);

        // BLADE: a beam out of the top edge.
        blade = new GameObject("Blade").transform;
        blade.SetParent(model, false);
        blade.localPosition = new Vector3(0f, Height * 0.5f, 0f);
        bladeMaterial = Fx.Glow(Color.white, 2.2f);
        Fx.Prim(PrimitiveType.Cylinder, "Beam", blade, new Vector3(0f, 0.75f, 0f), new Vector3(0.07f, 0.75f, 0.07f), bladeMaterial);
        Fx.Prim(PrimitiveType.Cylinder, "Core", blade, new Vector3(0f, 0.75f, 0f), new Vector3(0.025f, 0.752f, 0.025f), Fx.Glow(Color.white, 3f));

        // LANCER: swept wings off the long edges; the top edge is the nose.
        wings = new GameObject("Wings").transform;
        wings.SetParent(model, false);
        wingMaterial = Fx.Glow(Color.white, 1.6f);
        Material wingBody = Fx.Lit(new Color(0.12f, 0.13f, 0.16f), Color.white, 0.6f, 2f);
        for (int side = -1; side <= 1; side += 2)
        {
            Transform wing = new GameObject("Wing").transform;
            wing.SetParent(wings, false);
            wing.localPosition = new Vector3(side * Width * 0.5f, -0.12f, 0f);
            wing.localRotation = Quaternion.Euler(0f, 0f, side * 24f);
            Fx.Prim(PrimitiveType.Cube, "Plate", wing, new Vector3(side * 0.36f, 0f, 0f), new Vector3(0.72f, 0.34f, 0.018f), wingBody);
            Fx.Prim(PrimitiveType.Cube, "Edge", wing, new Vector3(side * 0.36f, 0.17f, 0f), new Vector3(0.72f, 0.025f, 0.03f), wingMaterial);
            Fx.Prim(PrimitiveType.Cube, "Tip", wing, new Vector3(side * 0.72f, 0f, 0f), new Vector3(0.03f, 0.36f, 0.05f), wingMaterial);
        }

        // RUNNER: grips at both short edges make a handlebar of a landscape phone.
        bars = new GameObject("Bars").transform;
        bars.SetParent(model, false);
        barMaterial = Fx.Glow(Color.white, 1.8f);
        Material grip = Fx.Lit(new Color(0.1f, 0.1f, 0.12f), Color.white, 0.4f, 2f);
        for (int end = -1; end <= 1; end += 2)
        {
            Fx.Prim(PrimitiveType.Cylinder, "Stem", bars, new Vector3(0f, end * (Height * 0.5f + 0.06f), 0f), new Vector3(0.06f, 0.06f, 0.06f), barMaterial);
            Fx.Prim(PrimitiveType.Capsule, "Grip", bars, new Vector3(0f, end * (Height * 0.5f + 0.27f), 0.02f), new Vector3(0.13f, 0.17f, 0.13f), grip);
            Fx.Prim(PrimitiveType.Cylinder, "Band", bars, new Vector3(0f, end * (Height * 0.5f + 0.13f), 0.02f), new Vector3(0.15f, 0.012f, 0.15f), barMaterial);
        }

        ghostMaterial = Fx.Additive(new Color(1f, 1f, 1f, 1f) * 0.25f);
        ghost = Fx.Prim(PrimitiveType.Cube, "Ghost", root, Vector3.zero, new Vector3(Width, Height, Depth), ghostMaterial).transform;
        root.localScale = Vector3.zero;
        root.gameObject.SetActive(false);
    }

    /// <summary>Keep the phone on screen this frame.</summary>
    /// <param name="cameraLocal">Position in front of the camera.</param>
    /// <param name="glow">0..1, brightens the screen (e.g. as a ring fills).</param>
    /// <param name="ghostPose">Hold to show as a translucent target, in the player's frame.</param>
    /// <param name="idleSpin">Turn slowly on its own instead of following the real phone.</param>
    public void Request(Vector3 cameraLocal, Tool tool, Color tint, float glow = 0f, Quaternion? ghostPose = null, bool idleSpin = false)
    {
        requested = true;
        wantAnchor = cameraLocal;
        wantTool = tool;
        wantAccent = tint;
        wantGlow = glow;
        wantGhost = ghostPose;
        idle = idleSpin;
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        bool want = requested;
        requested = false;
        shown = Mathf.MoveTowards(shown, want ? 1f : 0f, dt * (want ? 3f : 5f));
        bool active = shown > 0.001f;
        if (root.gameObject.activeSelf != active) root.gameObject.SetActive(active);
        if (!active) return;

        ArcadeHub hub = ArcadeHub.I;
        Camera cam = hub.Cam;
        if (want) anchor = Vector3.Lerp(anchor, wantAnchor, 1f - Mathf.Exp(-8f * dt));
        Vector3 position = cam.transform.TransformPoint(anchor);
        float ease = 1f - Mathf.Pow(1f - shown, 3f);
        root.SetPositionAndRotation(position, cam.transform.rotation * ViewTilt);
        root.localScale = Vector3.one * ease;

        float t = Time.unscaledTime;
        Quaternion pose = idle ? Quaternion.Euler(Mathf.Sin(t * 0.7f) * 18f, t * 35f, Mathf.Sin(t * 0.5f) * 10f) : hub.Pose;
        model.localRotation = pose;

        accent = Color.Lerp(accent, wantAccent, 1f - Mathf.Exp(-6f * dt));
        bodyMaterial.SetColor("_RimColor", accent * 1.4f);
        float pulse = 0.5f + 0.5f * Mathf.Sin(t * 3f);
        screenMaterial.SetColor("_Color", accent * (0.35f + wantGlow * 1.1f + pulse * 0.08f));
        bladeMaterial.SetColor("_Color", accent * 2.4f);
        wingMaterial.SetColor("_Color", accent * 2f);
        barMaterial.SetColor("_Color", accent * 2f);

        for (int i = 0; i < toolAmount.Length; i++)
            toolAmount[i] = Mathf.MoveTowards(toolAmount[i], i == (int)wantTool ? 1f : 0f, dt * 3.2f);
        Grow(blade, toolAmount[(int)Tool.Blade], new Vector3(1f, 0f, 1f));
        Grow(wings, toolAmount[(int)Tool.Wings], new Vector3(0f, 1f, 1f));
        Grow(bars, toolAmount[(int)Tool.Bars], new Vector3(1f, 0f, 1f));

        bool showGhost = wantGhost.HasValue && want;
        ghost.gameObject.SetActive(showGhost);
        if (showGhost)
        {
            ghost.localRotation = Quaternion.Slerp(ghost.localRotation, wantGhost.Value, 1f - Mathf.Exp(-10f * dt));
            ghostMaterial.SetColor("_Color", accent * (0.18f + 0.1f * pulse));
        }

        Vector2 canvas;
        if (Ui.FromWorld(cam, position, out canvas)) UiCenter = canvas;
    }

    /// <summary>Scales a tool in from its mount; <paramref name="from"/> is its collapsed scale.</summary>
    static void Grow(Transform tool, float amount, Vector3 from)
    {
        float e = amount * amount * (3f - 2f * amount);
        bool on = e > 0.002f;
        if (tool.gameObject.activeSelf != on) tool.gameObject.SetActive(on);
        tool.localScale = Vector3.Lerp(from + Vector3.one * 0.001f, Vector3.one, e);
    }

    // ---- holds ----

    /// <summary>Which hold the phone is in, from gravity alone (so it works before calibrating).</summary>
    public static int MatchHold(Quaternion pose)
    {
        Vector3 top = pose * Vector3.up, back = pose * Vector3.forward, right = pose * Vector3.right;
        if (back.y < -0.7f) return (int)HoldStyle.Flat;
        if (top.y > 0.72f) return (int)HoldStyle.Upright;
        if (Mathf.Abs(right.y) > 0.72f) return (int)HoldStyle.Landscape;
        return -1;
    }

    public static bool Matches(HoldStyle hold, Quaternion pose)
    {
        return MatchHold(pose) == (int)hold;
    }

    /// <summary>The ideal pose of a hold, turned toward the side the player is already using.</summary>
    public static Quaternion TargetPose(HoldStyle hold, Quaternion current)
    {
        if (hold == HoldStyle.Flat) return Quaternion.LookRotation(Vector3.down, Vector3.forward);
        if (hold == HoldStyle.Landscape)
            return Quaternion.LookRotation(Vector3.forward, (current * Vector3.right).y > 0f ? Vector3.left : Vector3.right);
        return Quaternion.identity;
    }

    public static Tool ToolFor(HoldStyle hold)
    {
        return hold == HoldStyle.Flat ? Tool.Wings : hold == HoldStyle.Landscape ? Tool.Bars : Tool.Blade;
    }

    /// <summary>
    /// How far a phone held facing the player is turned like a steering wheel, in degrees,
    /// positive clockwise as the player sees it. Computed from gravity in the phone's own frame,
    /// so it does not care where the monitor is. Works for portrait and landscape holds.
    /// </summary>
    public static float WheelAngle(Quaternion pose, HoldStyle hold)
    {
        Vector3 g = Quaternion.Inverse(pose) * Vector3.down;
        if (hold == HoldStyle.Landscape)
        {
            float side = g.x >= 0f ? 1f : -1f;
            return Mathf.Atan2(side * g.y, side * g.x) * Mathf.Rad2Deg;
        }
        return Mathf.Atan2(g.x, -g.y) * Mathf.Rad2Deg;
    }
}
