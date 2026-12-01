using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// 03 RING RUNNER — time attack on a hover bike that drives itself forward. The phone is
/// held landscape, upright and facing the player, in both hands like a steering wheel: turning
/// it steers. The angle comes from gravity in the phone's own frame, so it is steady and does
/// not drift with the compass. Left thumb holds the air brake (slower, tighter turns), right
/// thumb fires a boost from the capacitor, which charges as you ride.
/// </summary>
public sealed class RingRunnerGame : ArcadeGame
{
    public override string PhoneMode { get { return "runner"; } }
    public override HoldStyle Hold { get { return HoldStyle.Landscape; } }
    public override string Title { get { return "RING RUNNER"; } }
    public override Color Accent { get { return Fx.Magenta; } }
    public override string PhoneExtra { get { return phase == Phase.Results ? "RETRY" : null; } }

    const float Step = 4f;              // metres between track samples
    const float HalfWidth = 7f;
    const float StartS = 24f;
    const float TimeLimit = 120f;
    const float GhostInterval = 0.2f;
    const float Cruise = 44f, BrakeSpeed = 24f, BoostSpeed = 24f;
    const float BoostCost = 0.34f;
    const float WheelDeadZone = 1.5f;   // degrees of wheel turn that are ignored (sensor jitter only)
    const float WheelFullLock = 30f;    // degrees for full steering
    const float TurnRate = 0.7f;        // heading command at full lock (rad/s before centring)
    const float Centring = 2.5f;        // how fast the heading settles on what the wheel asks for (1/s)
    const float HandlebarTurn = 30f;    // degrees the bike's handlebar shows at full lock

    // Track layout: length (m), curvature (1/m, positive = right), slope (rise per metre).
    static readonly float[,] Layout =
    {
        { 220f, 0f, 0f }, { 220f, 1f / 140f, 0f }, { 120f, 0f, -0.03f }, { 260f, -1f / 110f, 0f },
        { 100f, 0f, 0.04f }, { 180f, 1f / 90f, 0.02f }, { 180f, -1f / 90f, 0.02f }, { 240f, 0f, -0.05f },
        { 300f, 1f / 120f, 0f }, { 140f, -1f / 75f, 0f }, { 140f, 1f / 75f, 0f }, { 220f, 0f, 0.03f },
        { 300f, -1f / 150f, -0.02f }, { 220f, 0f, 0f },
    };

    enum Phase { Ready, Countdown, Racing, Results }

    sealed class Marker
    {
        public float s, d, cooldown;
        public Transform tr;
    }

    Phase phase = Phase.Ready;
    bool finished;
    float countdown, raceTime, resultsAt, goAt = -10f;

    int count;
    float length, finishS;
    Vector3[] points, tangents, rights, ups;
    float[] curvature;

    Transform bike, handlebar, thruster, ghostBike;
    Material phoneScreen;
    float s = StartS, d, heading, speed, steer, wheelZero;
    float capacitor, boostTime, wallSfx, topSpeed;
    int hits;
    readonly List<Marker> pads = new List<Marker>(), pylons = new List<Marker>();
    readonly List<Vector2> recording = new List<Vector2>();
    List<Vector2> ghost;
    float best;
    bool newRecord;
    ParticleSystem streaks;
    AudioSource engine, music;

    void Start()
    {
        Fx.Sky(new Color(0.05f, 0.25f, 0.45f), new Color(0.35f, 0.08f, 0.45f), 1f, 1f);
        Fx.Atmosphere(new Vector3(0.3f, 0.8f, -0.3f), new Color(0.9f, 0.95f, 1f), new Color(0.15f, 0.18f, 0.26f),
                      new Color(0.012f, 0.012f, 0.04f), 0.0042f);
        BuildTrack();
        BuildScenery();
        BuildBike();
        streaks = Fx.MakeParticles(transform, "Streaks", 600, true);

        best = PlayerPrefs.GetFloat("runner_best", 0f);
        ghost = ParseGhost(PlayerPrefs.GetString("runner_ghost", ""));
        if (ghost != null) ghostBike = BuildGhost();

        engine = gameObject.AddComponent<AudioSource>();
        engine.loop = true;
        engine.clip = EngineLoop();
        engine.volume = 0f;
        engine.Play();
        music = gameObject.AddComponent<AudioSource>();
        music.loop = true;
        music.volume = 0.5f;
        StartCoroutine(BuildMusic());
        PlaceBike(1f);
    }

    IEnumerator BuildMusic()
    {
        yield return null;
        music.clip = SongSynth.ToClip("Ring run", SongSynth.Render("AAAAAAAABBBBBBBBAAAABBBBBBBBBBBB", 150f, 40, 31, 0f));
        if (phase == Phase.Racing || phase == Phase.Countdown) music.Play();
    }

    static AudioClip EngineLoop()
    {
        int n = SongSynth.Rate;
        float[] data = new float[n];
        float low = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            float saw = Mathf.Repeat(t * 55f, 1f) * 2f - 1f;
            float saw2 = Mathf.Repeat(t * 83f, 1f) * 2f - 1f;
            low += ((saw + saw2 * 0.6f) - low) * 0.12f;
            data[i] = low * 0.5f + Mathf.Sin(t * 110f * 6.2832f) * 0.15f;
        }
        return SongSynth.ToClip("Hover", data);
    }

    // ---- track ----

    void BuildTrack()
    {
        float total = 0f;
        for (int i = 0; i < Layout.GetLength(0); i++) total += Layout[i, 0];
        length = total;
        finishS = length - 60f;
        count = Mathf.FloorToInt(length / Step) + 1;
        points = new Vector3[count];
        tangents = new Vector3[count];
        rights = new Vector3[count];
        ups = new Vector3[count];
        curvature = new float[count];

        Vector3 p = Vector3.zero;
        float dir = 0f, k = 0f, slope = 0f;
        int segment = 0;
        float segmentEnd = Layout[0, 0];
        for (int i = 0; i < count; i++)
        {
            float at = i * Step;
            while (at > segmentEnd && segment < Layout.GetLength(0) - 1) segmentEnd += Layout[++segment, 0];
            // Ease into each segment so corners have entry and exit transitions.
            k = Mathf.Lerp(k, Layout[segment, 1], 0.12f);
            slope = Mathf.Lerp(slope, Layout[segment, 2], 0.08f);
            Vector3 direction = new Vector3(Mathf.Sin(dir), slope, Mathf.Cos(dir)).normalized;
            Vector3 flatRight = new Vector3(Mathf.Cos(dir), 0f, -Mathf.Sin(dir));
            // Bank into the corner: the inside edge drops.
            Vector3 right = Quaternion.AngleAxis(-Mathf.Clamp(k * 1100f, -24f, 24f), direction) * flatRight;
            points[i] = p;
            tangents[i] = direction;
            rights[i] = right;
            ups[i] = Vector3.Cross(direction, right).normalized;
            curvature[i] = k;
            p += direction * Step;
            dir += k * Step;
        }

        // Road surface: UV.x counts 2 m lanes, UV.y counts 4 m along the track.
        var vertices = new Vector3[count * 2];
        var normals = new Vector3[count * 2];
        var uvs = new Vector2[count * 2];
        var triangles = new int[(count - 1) * 6];
        for (int i = 0; i < count; i++)
        {
            vertices[i * 2] = points[i] - rights[i] * HalfWidth;
            vertices[i * 2 + 1] = points[i] + rights[i] * HalfWidth;
            normals[i * 2] = normals[i * 2 + 1] = ups[i];
            uvs[i * 2] = new Vector2(0f, i * Step / 4f);
            uvs[i * 2 + 1] = new Vector2(HalfWidth, i * Step / 4f);
            if (i == count - 1) break;
            int t = i * 6, v = i * 2;
            triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
            triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
        }
        Mesh road = new Mesh { name = "Road" };
        road.vertices = vertices;
        road.normals = normals;
        road.uv = uvs;
        road.triangles = triangles;
        road.RecalculateBounds();
        Fx.MeshObject("Road", transform, road, Fx.Grid(new Color(0.012f, 0.014f, 0.03f), new Color(0.5f, 0.6f, 0.8f) * 0.6f, 1f, 0.025f, true));

        // Edge strips in the game's colour; white centre dashes give the eye a speed reference.
        Fx.MeshObject("Rail L", transform, RailMesh(-1f, 0.6f), Fx.Glow(Fx.Magenta, 1.9f));
        Fx.MeshObject("Rail R", transform, RailMesh(1f, 0.6f), Fx.Glow(Fx.Magenta, 1.9f));
        Material dash = Fx.Glow(Color.white, 1.2f);
        for (float at = 30f; at < length - 8f; at += 12f)
        {
            Transform mark = Fx.Prim(PrimitiveType.Cube, "Centre dash", transform, Vector3.zero, new Vector3(0.14f, 0.02f, 4f), dash).transform;
            Place(mark, at, 0f, 0.02f);
        }
    }

    /// <summary>Glowing guard strip standing on one edge of the road.</summary>
    Mesh RailMesh(float side, float height)
    {
        var vertices = new Vector3[count * 2];
        var normals = new Vector3[count * 2];
        var triangles = new int[(count - 1) * 6];
        for (int i = 0; i < count; i++)
        {
            Vector3 foot = points[i] + rights[i] * (side * HalfWidth);
            vertices[i * 2] = foot;
            vertices[i * 2 + 1] = foot + ups[i] * height;
            normals[i * 2] = normals[i * 2 + 1] = -rights[i] * side;
            if (i == count - 1) break;
            int t = i * 6, v = i * 2;
            triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
            triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
        }
        Mesh mesh = new Mesh { name = "Rail" };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    void Frame(float distance, out Vector3 p, out Vector3 t, out Vector3 r, out Vector3 u)
    {
        float f = Mathf.Clamp(distance / Step, 0f, count - 1.001f);
        int i = (int)f;
        float blend = f - i;
        p = Vector3.Lerp(points[i], points[i + 1], blend);
        t = Vector3.Lerp(tangents[i], tangents[i + 1], blend).normalized;
        r = Vector3.Lerp(rights[i], rights[i + 1], blend).normalized;
        u = Vector3.Lerp(ups[i], ups[i + 1], blend).normalized;
    }

    float CurvatureAt(float distance)
    {
        return curvature[Mathf.Clamp(Mathf.RoundToInt(distance / Step), 0, count - 1)];
    }

    Transform Place(Transform item, float distance, float lateral, float height)
    {
        Vector3 p, t, r, u;
        Frame(distance, out p, out t, out r, out u);
        item.SetPositionAndRotation(p + r * lateral + u * height, Quaternion.LookRotation(t, u));
        return item;
    }

    void BuildScenery()
    {
        // Thin arches over the road: a light ring every 48 m makes speed readable.
        Material arch = Fx.Glow(new Color(0.75f, 0.8f, 1f), 1.1f);
        Material finish = Fx.Glow(Fx.Amber, 2.4f);
        Mesh ring = Fx.Torus(HalfWidth + 2.2f, 0.07f, 48, 6);
        for (float at = 40f; at < length - 8f; at += 48f)
        {
            bool gate = Mathf.Abs(at - 40f) < 1f || (at > finishS - 24f && at <= finishS + 24f);
            Transform rib = Place(new GameObject("Arch").transform, at, 0f, 0f);
            rib.SetParent(transform, true);
            Fx.MeshObject("Ring", rib, ring, gate ? finish : arch).transform.localPosition = Vector3.zero;
        }

        Material padMaterial = Fx.Glow(Fx.Amber, 1.7f);
        float[] padLanes = { -3.6f, 3.6f, 0f };
        for (int i = 0; i < 12; i++)
        {
            float at = 260f + i * 205f;
            if (at > finishS - 60f) break;
            Transform pad = Fx.Prim(PrimitiveType.Cube, "Boost pad", transform, Vector3.zero, new Vector3(3.2f, 0.05f, 8f), padMaterial).transform;
            pads.Add(new Marker { s = at, d = padLanes[i % 3], tr = Place(pad, at, padLanes[i % 3], 0.05f) });
        }
        Material pylonMaterial = Fx.Glow(Fx.Red, 1.25f);
        float[] pylonLanes = { 3.6f, -3.6f, 0f, -5f, 5f };
        for (int i = 0; i < 14; i++)
        {
            float at = 370f + i * 165f;
            if (at > finishS - 60f) break;
            Transform pylon = Fx.Prim(PrimitiveType.Cylinder, "Pylon", transform, Vector3.zero, new Vector3(0.9f, 1.7f, 0.9f), pylonMaterial).transform;
            pylons.Add(new Marker { s = at, d = pylonLanes[i % 5], tr = Place(pylon, at, pylonLanes[i % 5], 1.7f) });
        }

        // A planet far below the ring.
        Vector3 middle = points[count / 2];
        Fx.Prim(PrimitiveType.Sphere, "Planet", transform, middle + new Vector3(600f, -2600f, 400f), Vector3.one * 4200f,
                Fx.NoFog(Fx.Lit(new Color(0.3f, 0.22f, 0.3f), new Color(0.6f, 0.4f, 1.1f), 0.05f, 2f)));
    }

    /// <summary>
    /// Low, long hover bike. Its handlebar is the player's phone: a landscape slab with a
    /// glowing screen between two grips, turned by exactly what the player's hands do.
    /// </summary>
    void BuildBike()
    {
        bike = new GameObject("Hover bike").transform;
        bike.SetParent(transform, false);
        Material hull = Fx.Lit(new Color(0.72f, 0.74f, 0.8f), Fx.Magenta * 0.9f, 0.9f, 2.5f);
        Material dark = Fx.Lit(new Color(0.06f, 0.06f, 0.08f), Fx.Magenta * 0.6f, 0.5f);
        Material glow = Fx.Glow(Fx.Magenta, 2.2f);

        Transform body = Fx.MeshObject("Body", bike, Fx.Octa, hull).transform;
        body.localPosition = new Vector3(0f, 0f, 0.2f);
        body.localScale = new Vector3(0.9f, 0.38f, 3.4f);
        Fx.Prim(PrimitiveType.Cube, "Spine", bike, new Vector3(0f, 0.12f, -0.3f), new Vector3(0.36f, 0.16f, 1.8f), dark);
        Fx.Prim(PrimitiveType.Cube, "Seat", bike, new Vector3(0f, 0.25f, -0.55f), new Vector3(0.34f, 0.08f, 0.7f), dark);
        for (int side = -1; side <= 1; side += 2)
        {
            Transform pod = Fx.MeshObject("Pod", bike, Fx.Octa, dark).transform;
            pod.localPosition = new Vector3(side * 0.62f, -0.12f, -0.6f);
            pod.localScale = new Vector3(0.36f, 0.3f, 1.8f);
            Fx.Prim(PrimitiveType.Cube, "Pod light", bike, new Vector3(side * 0.62f, -0.3f, -0.6f), new Vector3(0.06f, 0.04f, 1.4f), glow);
            Fx.Trail(bike, new Vector3(side * 0.62f, -0.12f, -1.45f), Fx.Magenta, 0.3f, 0.24f);
        }
        thruster = Fx.Prim(PrimitiveType.Sphere, "Thruster", bike, new Vector3(0f, 0.02f, -1.45f), Vector3.one * 0.3f, glow).transform;

        // Rider, leaning in.
        Fx.Prim(PrimitiveType.Capsule, "Rider", bike, new Vector3(0f, 0.68f, -0.3f), new Vector3(0.4f, 0.42f, 0.34f), dark)
          .transform.localRotation = Quaternion.Euler(48f, 0f, 0f);
        Fx.Prim(PrimitiveType.Sphere, "Helmet", bike, new Vector3(0f, 1.0f, 0.12f), Vector3.one * 0.3f, hull);
        Fx.Prim(PrimitiveType.Cube, "Visor", bike, new Vector3(0f, 1.0f, 0.26f), new Vector3(0.22f, 0.07f, 0.04f), Fx.Glow(Fx.Ice, 2f));

        // The handlebar: a phone held landscape, turned like a wheel around the bike's long axis.
        handlebar = new GameObject("Handlebar").transform;
        handlebar.SetParent(bike, false);
        handlebar.localPosition = new Vector3(0f, 0.62f, 0.55f);
        handlebar.localRotation = Quaternion.Euler(-35f, 0f, 0f);
        Fx.Prim(PrimitiveType.Cube, "Phone", handlebar, Vector3.zero, new Vector3(0.5f, 0.24f, 0.03f), dark);
        phoneScreen = Fx.Glow(Fx.Magenta, 1.4f);
        Fx.Prim(PrimitiveType.Cube, "Screen", handlebar, new Vector3(0f, 0f, -0.017f), new Vector3(0.44f, 0.19f, 0.004f), phoneScreen);
        for (int side = -1; side <= 1; side += 2)
        {
            Fx.Prim(PrimitiveType.Capsule, "Grip", handlebar, new Vector3(side * 0.38f, 0f, 0f), new Vector3(0.08f, 0.13f, 0.08f), dark)
              .transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Fx.Prim(PrimitiveType.Capsule, "Arm", bike, new Vector3(side * 0.24f, 0.72f, 0.2f), new Vector3(0.1f, 0.26f, 0.1f), dark)
              .transform.localRotation = Quaternion.Euler(70f, 0f, side * -28f);
        }
        Fx.Prim(PrimitiveType.Cylinder, "Column", bike, new Vector3(0f, 0.42f, 0.66f), new Vector3(0.06f, 0.2f, 0.06f), hull)
          .transform.localRotation = Quaternion.Euler(-35f, 0f, 0f);
    }

    Transform BuildGhost()
    {
        Transform root = new GameObject("Ghost").transform;
        root.SetParent(transform, false);
        Material light = Fx.Additive(Fx.Cyan * 0.45f);
        Transform body = Fx.MeshObject("Body", root, Fx.Octa, light).transform;
        body.localScale = new Vector3(0.9f, 0.38f, 3.4f);
        Fx.Prim(PrimitiveType.Capsule, "Rider", root, new Vector3(0f, 0.68f, -0.3f), new Vector3(0.4f, 0.42f, 0.34f), light)
          .transform.localRotation = Quaternion.Euler(48f, 0f, 0f);
        return root;
    }

    // ---- ghost storage ----

    static List<Vector2> ParseGhost(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var list = new List<Vector2>();
        foreach (string pair in text.Split(';'))
        {
            string[] parts = pair.Split(':');
            float a, b;
            if (parts.Length == 2 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a)
                                  && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b))
                list.Add(new Vector2(a, b));
        }
        return list.Count > 1 ? list : null;
    }

    static string FormatGhost(List<Vector2> samples)
    {
        var sb = new StringBuilder();
        foreach (Vector2 v in samples)
        {
            if (sb.Length > 0) sb.Append(';');
            sb.Append(v.x.ToString("F1", CultureInfo.InvariantCulture)).Append(':').Append(v.y.ToString("F1", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    // ---- steering ----

    float WheelAngle()
    {
        return LinkPhone.WheelAngle(Hub.Pose, HoldStyle.Landscape);
    }

    public override void OnRecenter()
    {
        // Whatever the hands are doing at the start is "straight", within reason.
        wheelZero = Mathf.Clamp(WheelAngle(), -15f, 15f);
    }

    /// <summary>Wheel turn to steering in -1..1: a small dead zone, then a gentle curve.</summary>
    float SteerInput()
    {
        float angle = Mathf.DeltaAngle(wheelZero, WheelAngle());
        float beyond = Mathf.Clamp01((Mathf.Abs(angle) - WheelDeadZone) / (WheelFullLock - WheelDeadZone));
        // Linear past the tiny dead zone: a small turn of the hands gives a small turn of the bike.
        return Mathf.Sign(angle) * beyond;
    }

    /// <summary>Unattended runs (-demo): follow the road's curve and hold the centre line.</summary>
    float AutoPilot()
    {
        float want = CurvatureAt(s + speed * 0.3f) * speed * 0.7f / TurnRate - d * 0.08f;
        return Mathf.Clamp(want, -1f, 1f);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        float input = phase == Phase.Racing || phase == Phase.Countdown ? (Hub.Demo ? AutoPilot() : SteerInput()) : 0f;
        steer = Mathf.Lerp(steer, input, 1f - Mathf.Exp(-12f * dt));

        if (phase == Phase.Ready)
        {
            if (Gate.Tick(Time.unscaledDeltaTime))
            {
                phase = Phase.Countdown;
                countdown = 3f;
                if (music.clip != null) music.Play();
            }
        }
        else if (phase == Phase.Countdown)
        {
            float before = countdown;
            countdown -= dt;
            if (Mathf.Ceil(countdown) != Mathf.Ceil(before)) Sfx.Play(countdown <= 0f ? "ready" : "blip", 0.8f);
            if (countdown <= 0f)
            {
                phase = Phase.Racing;
                goAt = Time.unscaledTime;
                Hub.Haptic(80);
            }
        }
        else if (phase == Phase.Racing) Race(dt);
        else
        {
            speed = Mathf.MoveTowards(speed, 0f, 25f * dt);
            s = Mathf.Min(s + speed * dt, length - 12f);
            heading = Mathf.MoveTowards(heading, 0f, dt);
            if (Hub.Button("next")) Hub.StartGame(PhoneMode);
            else if (Hub.TouchDown && Time.unscaledTime - resultsAt > 1.5f) Hub.ReturnToMenu();
        }

        PlaceBike(dt);
        engine.pitch = 0.55f + speed / 45f;
        engine.volume = Mathf.Lerp(engine.volume, phase == Phase.Results || phase == Phase.Ready ? 0.04f : 0.22f, 4f * dt);
    }

    void Race(float dt)
    {
        raceTime += dt;
        boostTime -= dt;
        bool braking = Hub.ZoneHeld("L");

        // The bike drives itself: speed eases toward cruise, the brake or a boost.
        float target = braking ? BrakeSpeed : Cruise + (boostTime > 0f ? BoostSpeed : 0f);
        float rate = target < speed ? (braking ? 1.8f : 0.5f) : (boostTime > 0f ? 2.2f : 0.7f);
        speed = Mathf.MoveTowards(speed, target, Mathf.Abs(target - speed) * rate * dt + 2f * dt);
        topSpeed = Mathf.Max(topSpeed, speed);
        s += speed * dt;

        // The wheel asks for a heading relative to the road and the bike settles on it quickly
        // (first order, so it does not swing back and forth). The road bending away under the
        // bike pulls the heading outward, so corners need the wheel held a little into them.
        float turn = steer * TurnRate * (braking ? 1.45f : 1f);
        heading += (turn - CurvatureAt(s) * speed * 0.7f - heading * Centring) * dt;
        heading = Mathf.Clamp(heading, -0.4f, 0.4f);
        d += speed * Mathf.Sin(heading) * dt;

        float limit = HalfWidth - 0.9f;
        if (Mathf.Abs(d) > limit)
        {
            d = Mathf.Clamp(d, -limit, limit);
            if (Mathf.Sign(heading) == Mathf.Sign(d)) heading *= 0.2f;
            if (speed > 12f)
            {
                speed -= speed * 1.2f * dt;
                Fx.Burst(bike.position + bike.right * Mathf.Sign(d) * 0.8f, Fx.Magenta, 3, 7f, 0.1f, 0.3f, bike.forward * speed * 0.5f);
                wallSfx -= dt;
                if (wallSfx <= 0f)
                {
                    wallSfx = 0.18f;
                    Sfx.Play("hit", 0.3f, 0.6f);
                    Hub.Haptic(30);
                }
            }
        }

        capacitor = Mathf.Clamp01(capacitor + 0.075f * dt);
        if (Hub.ZoneDown("R") && capacitor >= BoostCost)
        {
            capacitor -= BoostCost;
            Boost(1.7f);
        }
        foreach (Marker pad in pads)
        {
            pad.cooldown -= dt;
            if (pad.cooldown > 0f || Mathf.Abs(pad.s - s) > 4.5f || Mathf.Abs(pad.d - d) > 2.1f) continue;
            pad.cooldown = 2f;
            speed += 10f;
            capacitor = Mathf.Clamp01(capacitor + 0.12f);
            Boost(1f);
        }
        foreach (Marker pylon in pylons)
        {
            pylon.cooldown -= dt;
            if (pylon.cooldown > 0f || Mathf.Abs(pylon.s - s) > 1.8f || Mathf.Abs(pylon.d - d) > 1.5f) continue;
            pylon.cooldown = 1.5f;
            speed *= 0.5f;
            hits++;
            Fx.Burst(bike.position, Fx.Red, 50, 14f, 0.2f, 0.6f, bike.forward * speed);
            Sfx.Play("damage", 0.8f);
            Hub.Haptic(120);
        }

        if (recording.Count * GhostInterval <= raceTime) recording.Add(new Vector2(s, d));
        // Speed lines streaming past.
        if (Random.value < speed * dt * 0.9f)
        {
            Vector3 p, t, r, u;
            Frame(s + 110f, out p, out t, out r, out u);
            Fx.Emit(streaks, p + r * Random.Range(-13f, 13f) + u * Random.Range(0.4f, 9f), -t * speed * 0.5f,
                    new Color(0.6f, 0.85f, 1f, 0.5f), 0.09f, 1.3f);
        }

        if (s >= finishS)
        {
            finished = true;
            newRecord = best <= 0f || raceTime < best;
            if (newRecord)
            {
                best = raceTime;
                PlayerPrefs.SetFloat("runner_best", best);
                PlayerPrefs.SetString("runner_ghost", FormatGhost(recording));
            }
            End();
            Sfx.Play("ready", 0.9f);
            Hub.Haptic(200);
        }
        else if (raceTime >= TimeLimit)
        {
            End();
            Sfx.Play("damage", 0.8f, 0.6f);
        }
    }

    void Boost(float seconds)
    {
        boostTime = Mathf.Max(boostTime, seconds);
        Sfx.Play("boost", 0.8f);
        Hub.Haptic(60);
        Fx.Burst(bike.position - bike.forward * 1.4f, Fx.Amber, 30, 10f, 0.16f, 0.5f, -bike.forward * 12f);
    }

    void End()
    {
        phase = Phase.Results;
        resultsAt = Time.unscaledTime;
        PlayerPrefs.Save();
    }

    void PlaceBike(float dt)
    {
        Vector3 p, t, r, u;
        Frame(s, out p, out t, out r, out u);
        float hover = 0.95f + Mathf.Sin(Time.time * 3f) * 0.05f;
        float yaw = heading * Mathf.Rad2Deg;
        bike.SetPositionAndRotation(p + r * d + u * hover,
                                    Quaternion.LookRotation(t, u) * Quaternion.Euler(0f, yaw, -steer * 14f));
        handlebar.localRotation = Quaternion.Euler(-35f, 0f, 0f) * Quaternion.Euler(0f, 0f, -steer * HandlebarTurn);
        float burn = 0.18f + Mathf.Clamp01(speed / 70f) * 0.2f + (boostTime > 0f ? 0.25f : 0f);
        thruster.localScale = new Vector3(burn, burn, burn * 2.4f);
        phoneScreen.SetColor("_Color", (boostTime > 0f ? Fx.Amber : Fx.Magenta) * (1.2f + capacitor * 0.8f));
        foreach (Marker pad in pads)
            pad.tr.localScale = new Vector3(3.2f, 0.05f, 8f) * (1f + Mathf.Sin(Time.time * 6f + pad.s) * 0.04f);

        if (ghostBike != null)
        {
            bool show = phase == Phase.Racing && ghost != null;
            ghostBike.gameObject.SetActive(show);
            if (show)
            {
                float f = Mathf.Min(raceTime / GhostInterval, ghost.Count - 1.001f);
                Vector2 sample = Vector2.Lerp(ghost[(int)f], ghost[(int)f + 1], f - (int)f);
                Place(ghostBike, sample.x, sample.y, 0.95f);
            }
        }

        Vector3 cp, ct, cr, cu;
        Frame(s - 7f, out cp, out ct, out cr, out cu);
        Vector3 lp, lt, lr, lu;
        Frame(s + 16f, out lp, out lt, out lr, out lu);
        Transform cam = Hub.Cam.transform;
        Vector3 eye = cp + cr * d * 0.85f + cu * 2.9f;
        cam.position = Vector3.Lerp(cam.position, eye, 1f - Mathf.Exp(-12f * dt));
        // The camera rolls with the wheel a little, so turning the phone tilts the world.
        cam.rotation = Quaternion.Slerp(cam.rotation,
            Quaternion.LookRotation(lp + lr * (d + heading * 4f) + lu * 1.2f - eye, Quaternion.AngleAxis(-steer * 4f, t) * u),
            1f - Mathf.Exp(-10f * dt));
        Hub.Cam.fieldOfView = Mathf.Lerp(Hub.Cam.fieldOfView, 60f + speed * 0.3f + (boostTime > 0f ? 8f : 0f), 1f - Mathf.Exp(-5f * dt));
    }

    // ---- HUD ----

    static string Clock(float seconds)
    {
        return Mathf.FloorToInt(seconds / 60f) + ":" + (seconds % 60f).ToString("00.00", CultureInfo.InvariantCulture);
    }

    public override void Hud()
    {
        float w = Ui.W;
        if (phase == Phase.Ready)
        {
            Gate.Draw();
            return;
        }
        if (phase == Phase.Results)
        {
            DrawResults();
            return;
        }

        Tag(best > 0f ? "BEST  " + Clock(best) : null);
        Ui.Num(0f, 30f, w, 80f, Clock(raceTime), 64f, Color.white, TextAnchor.UpperCenter, true);
        Ui.Num(w - 470f, 22f, 420f, 110f, Mathf.RoundToInt(speed * 3.6f).ToString(), 96f, boostTime > 0f ? Fx.Amber : Color.white, TextAnchor.UpperRight, true);
        Ui.Num(w - 470f, 124f, 420f, 30f, "KM/H", 22f, Ui.Dim, TextAnchor.UpperRight);

        // Thumbs: left brake, right boost.
        bool braking = Hub.ZoneHeld("L"), charged = capacitor >= BoostCost;
        Ui.Meter(60f, Ui.H - 120f, 380f, "BOOST", capacitor, charged ? Fx.Amber : Ui.Alpha(Fx.Amber, 0.5f), charged ? "R" : null);
        Ui.Num(60f, Ui.H - 70f, 380f, 30f, "BRAKE", 20f, braking ? Color.white : Ui.Alpha(Ui.Dim, 0.5f), TextAnchor.UpperLeft, braking);
        if (braking) Ui.Box(60f, Ui.H - 40f, 80f, 4f, Color.white);

        // Wheel: an arc across the top of a circle with a marker where the wheel is turned.
        float cx = w * 0.5f, cy = Ui.H - 40f, rr = 170f;
        Ui.Arc(cx, cy, rr, 3f, 0.875f, 1f, Ui.Alpha(Color.white, 0.2f));
        Ui.Arc(cx, cy, rr, 3f, 0f, 0.125f, Ui.Alpha(Color.white, 0.2f));
        float mark = steer * 0.11f;
        if (mark >= 0f) Ui.Arc(cx, cy, rr, 12f, mark, mark + 0.012f, Fx.Magenta);
        else Ui.Arc(cx, cy, rr, 12f, 1f + mark - 0.012f, 1f + mark, Fx.Magenta);

        float barX = w * 0.5f + 330f, barW = w - barX - 60f, progress = Mathf.InverseLerp(StartS, finishS, s);
        Ui.Num(barX, Ui.H - 140f, barW, 30f, Mathf.RoundToInt(Mathf.Max(0f, finishS - s)) + " M", 20f, Ui.Dim, TextAnchor.UpperRight);
        Ui.Track(barX, Ui.H - 96f, barW, progress, Fx.Magenta);
        if (ghost != null && phase == Phase.Racing)
        {
            float f = Mathf.Min(raceTime / GhostInterval, ghost.Count - 1f);
            float ghostProgress = Mathf.InverseLerp(StartS, finishS, ghost[(int)f].x);
            Ui.Box(barX + barW * ghostProgress - 1.5f, Ui.H - 108f, 3f, 26f, Fx.Cyan);
        }

        if (phase == Phase.Countdown)
            Callout(Mathf.CeilToInt(countdown).ToString(), 1f - Mathf.Repeat(countdown, 1f), 1f, Fx.Magenta, 150f, 360f);
        Callout("GO", Time.unscaledTime - goAt, 1f, Color.white, 150f, 360f);
    }

    void DrawResults()
    {
        string rank = !finished ? "-" : raceTime < 50f ? "S" : raceTime < 55f ? "A" : raceTime < 62f ? "B" : "C";
        Results(finished, finished ? "FINISH" : "TIME OVER", rank,
                finished ? Clock(raceTime) : Mathf.RoundToInt(Mathf.Max(0f, finishS - s)) + " M",
                new[] { "BEST", "TOP SPEED", "PYLON HITS" },
                new[] { best > 0f ? Clock(best) : "-", Mathf.RoundToInt(topSpeed * 3.6f) + " KM/H", hits.ToString() },
                newRecord, Time.unscaledTime - resultsAt);
    }
}
