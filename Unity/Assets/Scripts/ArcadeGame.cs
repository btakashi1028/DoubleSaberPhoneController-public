using UnityEngine;

/// <summary>How the phone is held, which decides how "toward the monitor" is calibrated.</summary>
public enum HoldStyle
{
    /// <summary>Portrait, screen facing the player.</summary>
    Upright,
    /// <summary>Lying flat like a model aircraft, top edge toward the monitor.</summary>
    Flat,
    /// <summary>Landscape, standing up facing the player like a steering wheel.</summary>
    Landscape,
}

/// <summary>
/// One game of the collection. The hub creates the component on a fresh GameObject and
/// destroys that object to leave, so everything a game builds must live under its transform.
/// Every game shares the same frame: a hold gate to start, a HUD in the same places, and the
/// same results card.
/// </summary>
public abstract class ArcadeGame : MonoBehaviour
{
    protected ArcadeHub Hub { get { return ArcadeHub.I; } }

    /// <summary>Controller layout shown on the phone: "blade", "lancer" or "runner".</summary>
    public abstract string PhoneMode { get; }
    public abstract HoldStyle Hold { get; }
    public abstract string Title { get; }
    public abstract Color Accent { get; }
    public int Number { get { return (int)Hold + 1; } }

    /// <summary>Called from the hub's OnGUI with the Ui canvas ready.</summary>
    public abstract void Hud();

    /// <summary>Label of the phone's extra button right now, or null to hide it.</summary>
    public virtual string PhoneExtra { get { return "RETRY"; } }

    /// <summary>The player re-declared "this pose is neutral".</summary>
    public virtual void OnRecenter() { }

    PoseGate gate;
    protected PoseGate Gate { get { return gate ?? (gate = new PoseGate(this)); } }

    /// <summary>Top-left tag every game wears: number, name, and an optional sub line.</summary>
    protected void Tag(string sub = null)
    {
        Ui.Box(50f, 40f, 4f, sub != null ? 62f : 30f, Accent);
        Ui.Num(66f, 36f, 600f, 34f, Number.ToString("00") + "  " + Title, 26f, Color.white, TextAnchor.UpperLeft, true);
        if (sub != null) Ui.Num(66f, 70f, 600f, 30f, sub, 21f, Ui.Alpha(Accent, 0.9f));
    }

    /// <summary>Large transient callout in the middle of the screen (countdown, GO, judgements).</summary>
    protected static void Callout(string text, float age, float life, Color color, float size = 150f, float y = 380f)
    {
        if (age < 0f || age > life) return;
        float a = Mathf.Clamp01(Mathf.Min(age * 8f, (life - age) * 4f));
        float grow = 1f + (1f - Mathf.Clamp01(age * 6f)) * 0.25f;
        Ui.Num(0f, y - size * (grow - 1f) * 0.5f, Ui.W, size * 1.2f, text, size * grow, Ui.Alpha(color, a), TextAnchor.UpperCenter, true);
    }

    /// <summary>
    /// The shared results card: a rank in a ring, one headline number, three stats.
    /// No sentences; the numbers are the feedback.
    /// </summary>
    protected void Results(bool success, string headline, string rank, string main, string[] labels, string[] values,
                           bool record, float age)
    {
        Color accent = success ? Accent : Fx.Red;
        float w = Ui.W, appear = Mathf.Clamp01(age * 2.5f);
        Ui.Box(0f, 0f, w, Ui.H, new Color(0f, 0.005f, 0.015f, 0.55f * appear));

        float cx = w * 0.5f - 330f, cy = 470f, r = 190f;
        Ui.Ring(cx, cy, r, 3f, Ui.Alpha(Color.white, 0.12f));
        Ui.Arc(cx, cy, r + 14f, 8f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age * 1.4f)), accent);
        Ui.Num(cx - r, cy - 150f, r * 2f, 260f, rank, 230f, Ui.Alpha(rank == "S" ? Fx.Amber : Color.white, appear),
               TextAnchor.MiddleCenter, true);

        float x = w * 0.5f - 60f;
        Ui.Num(x, 270f, 800f, 34f, Number.ToString("00") + "  " + Title, 26f, Ui.Alpha(accent, appear), TextAnchor.UpperLeft, true);
        Ui.Num(x, 304f, 800f, 60f, headline, 48f, Ui.Alpha(Color.white, appear), TextAnchor.UpperLeft, true);
        Ui.Num(x - 4f, 360f, 800f, 120f, main, 104f, Ui.Alpha(Fx.Ice, appear), TextAnchor.UpperLeft, true);
        if (record)
        {
            float blink = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f);
            Ui.Num(x, 478f, 400f, 30f, "NEW RECORD", 24f, Ui.Alpha(Fx.Amber, blink * appear), TextAnchor.UpperLeft, true);
        }
        for (int i = 0; i < labels.Length; i++)
        {
            float sx = x + i * 220f;
            Ui.Box(sx, 530f, 2f, 74f, Ui.Alpha(accent, 0.6f * appear));
            Ui.Num(sx + 16f, 528f, 200f, 26f, labels[i], 19f, Ui.Alpha(Ui.Dim, appear));
            Ui.Num(sx + 16f, 556f, 200f, 50f, values[i], 40f, Ui.Alpha(Color.white, appear), TextAnchor.UpperLeft, true);
        }
        if (age > 1.2f) Ui.Chips(Ui.H - 120f, accent, Mathf.Clamp01((age - 1.2f) * 3f), "TAP", "MENU", "RETRY", null);
    }
}

/// <summary>
/// The start ritual every game shares: take the hold shown by the ghost phone and keep it
/// still while the ring fills. Completing it calibrates "toward the monitor". With choices,
/// tilting the phone left or right picks one (the blade points at it). A tap skips the wait.
/// </summary>
public sealed class PoseGate
{
    const float FillTime = 1.1f;

    readonly ArcadeGame game;
    public string[] Options;
    public int Selected;
    /// <summary>Optional line under the title, e.g. the song.</summary>
    public string Detail;

    float fill, age, motion;
    Quaternion lastPose = Quaternion.identity;

    public PoseGate(ArcadeGame game) { this.game = game; }

    public void Reset()
    {
        fill = 0f;
        age = 0f;
    }

    static string Phrase(HoldStyle hold)
    {
        return hold == HoldStyle.Flat ? "水平に寝かせる" : hold == HoldStyle.Landscape ? "横にして立てる" : "縦に構える";
    }

    /// <summary>Advances the gate; true on the frame it completes.</summary>
    public bool Tick(float dt)
    {
        ArcadeHub hub = ArcadeHub.I;
        age += dt;
        Quaternion pose = hub.Pose;
        float speed = Quaternion.Angle(pose, lastPose) / Mathf.Max(dt, 0.0001f);
        lastPose = pose;
        motion = Mathf.Lerp(motion, speed, 1f - Mathf.Exp(-8f * dt));
        bool matched = LinkPhone.Matches(game.Hold, pose);

        if (Options != null && Options.Length > 0)
        {
            int pick = Selected;
            if (hub.HasMotion)
            {
                float lean = LinkPhone.WheelAngle(pose, game.Hold);
                pick = Options.Length == 3 ? (lean < -13f ? 0 : lean > 13f ? 2 : 1) : Selected;
            }
            else
            {
                if (Input.GetKeyDown(KeyCode.LeftArrow)) pick--;
                if (Input.GetKeyDown(KeyCode.RightArrow)) pick++;
            }
            pick = Mathf.Clamp(pick, 0, Options.Length - 1);
            if (pick != Selected)
            {
                Selected = pick;
                fill = Mathf.Min(fill, 0.25f);
                Sfx.Play("blip", 0.45f, 0.9f + pick * 0.12f);
            }
        }

        bool steady = motion < 80f;
        float before = fill;
        fill = Mathf.Clamp01(matched && steady ? fill + dt / FillTime : fill - dt * 1.6f);
        if (fill > 0f && Mathf.Floor(fill * 4f) > Mathf.Floor(before * 4f)) Sfx.Play("blip", 0.25f, 1f + fill * 0.6f);

        hub.Phone.Request(LinkPhone.GateAnchor, matched ? LinkPhone.ToolFor(game.Hold) : LinkPhone.Tool.None,
                          game.Accent, fill, LinkPhone.TargetPose(game.Hold, pose));

        bool skip = hub.TouchDown && age > 0.5f;
        if (fill >= 1f || skip)
        {
            fill = 0f;
            age = 0f;
            Sfx.Play("ready", 0.8f);
            hub.Haptic(70);
            hub.Recenter();
            return true;
        }
        return false;
    }

    public void Draw()
    {
        ArcadeHub hub = ArcadeHub.I;
        float w = Ui.W;
        Color accent = game.Accent;
        Ui.Box(0f, 0f, w, Ui.H, new Color(0f, 0.004f, 0.012f, 0.45f));

        Ui.Num(0f, 54f, w, 34f, game.Number.ToString("00"), 28f, accent, TextAnchor.UpperCenter, true);
        Ui.Num(0f, 84f, w, 96f, game.Title, 80f, Color.white, TextAnchor.UpperCenter, true);
        if (!string.IsNullOrEmpty(Detail)) Ui.Num(0f, 178f, w, 34f, Detail, 24f, Ui.Alpha(Fx.Ice, 0.8f), TextAnchor.UpperCenter);

        Vector2 c = hub.Phone.Visible ? hub.Phone.UiCenter : new Vector2(w * 0.5f, 560f);
        const float r = 250f;
        Ui.Ring(c.x, c.y, r, 2f, Ui.Alpha(Color.white, 0.16f));
        for (int i = 1; i < 4; i++)
            Ui.Arc(c.x, c.y, r + 16f, 4f, i * 0.25f - 0.006f, i * 0.25f + 0.006f, Ui.Alpha(accent, 0.7f));
        Ui.Arc(c.x, c.y, r + 16f, 4f, 0f, 0.006f, Ui.Alpha(accent, 0.7f));
        Ui.Arc(c.x, c.y, r + 16f, 4f, 0.994f, 1f, Ui.Alpha(accent, 0.7f));
        Ui.Arc(c.x, c.y, r, 10f, 0f, fill, accent);

        if (Options != null)
        {
            for (int i = 0; i < Options.Length; i++)
            {
                float angle = (i - (Options.Length - 1) * 0.5f) * 34f * Mathf.Deg2Rad;
                float ox = c.x + Mathf.Sin(angle) * (r + 92f), oy = c.y - Mathf.Cos(angle) * (r + 92f);
                bool on = i == Selected;
                if (on) Ui.Disc(ox, oy + 2f, 62f, Ui.Alpha(accent, 0.18f));
                Ui.Num(ox - 120f, oy - 20f, 240f, 44f, Options[i], on ? 34f : 24f, on ? Color.white : Ui.Alpha(Ui.Dim, 0.7f),
                       TextAnchor.MiddleCenter, on);
            }
        }

        float py = c.y + r + 40f;
        float tw = Ui.Measure(Phrase(game.Hold), 34f, false);
        Ui.PhoneIcon(w * 0.5f - tw * 0.5f - 46f, py + 22f, 48f, (int)game.Hold, accent, 3f);
        Ui.Text(w * 0.5f - tw * 0.5f, py, tw + 10f, 44f, Phrase(game.Hold), 34f, Color.white);
        Ui.Chips(Ui.H - 100f, accent, 0.8f, "TAP", "SKIP");
    }
}
