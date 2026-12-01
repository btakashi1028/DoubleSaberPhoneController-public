using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 01 PHASE BLADE — rhythm game. The phone is the hilt of a blade that extends from its top
/// edge. Drones dive in on the beat toward four strike points (upper/lower, left/right) and
/// are cut down by swinging the blade through them. Swinging a phone is slow next to pressing
/// a button, so charts are thinned per difficulty: NORMAL leaves a note every two beats and
/// alternates sides so the back-and-forth of the swing is the rhythm.
/// </summary>
public sealed class PhaseBladeGame : ArcadeGame
{
    public override string PhoneMode { get { return "blade"; } }
    public override HoldStyle Hold { get { return HoldStyle.Upright; } }
    public override string Title { get { return "PHASE BLADE"; } }
    public override Color Accent { get { return Fx.Cyan; } }
    public override string PhoneExtra
    {
        get { return phase == Phase.Ready && songs.Count > 1 ? "SONG" : phase == Phase.Results ? "RETRY" : null; }
    }

    static readonly string[] Difficulties = { "EASY", "NORMAL", "HARD" };
    // Minimum beats between notes per difficulty (0 keeps the chart as written).
    static readonly float[] NoteGap = { 4f, 2f, 0f };

    const string Sections = "iiiibbbbbbbbAAAAAAAAAAAAAAAAkkkkBBBBBBBBBBBBBBBBoo";
    const float BuiltInBpm = 126f;
    const float Travel = 2.4f;          // seconds a drone is visible before it arrives
    const float DroneSpeed = 26f;
    const float BladeStart = 0.16f, BladeLength = 1.35f;
    const float WristRadius = 0.22f;
    const float CutRadius = 0.85f;      // around a strike point, judged as seen on screen
    const float HeavySwing = 5f;        // m/s at the point of contact that counts as a full swing
    const float WindowPerfect = 0.09f, WindowGreat = 0.17f, WindowGood = 0.3f;
    const float WindowEarly = 0.1f;     // a drone can be cut this long before it reaches its strike point
    const float GuideLead = 1.3f;       // seconds before arrival that a strike point's ring appears
    const float GateSpacing = 14f;
    const int GateCount = 12;
    const int Points = 4;
    static readonly Vector3 Center = new Vector3(0f, 1.15f, 0f);
    // Strike points: upper left, upper right, lower left, lower right.
    static readonly Vector3[] StrikePoints =
    {
        new Vector3(-0.95f, 1.8f, 0f), new Vector3(0.95f, 1.8f, 0f),
        new Vector3(-0.95f, 0.62f, 0f), new Vector3(0.95f, 0.62f, 0f),
    };

    enum Phase { Loading, Ready, Playing, Results }

    sealed class Drone
    {
        public float time;
        public int point;
        public Vector3 target;
        public Transform body;
        public bool judged;
    }

    Phase phase = Phase.Loading;
    readonly List<Chart> songs = new List<Chart>();
    int songIndex;
    Chart song;
    readonly List<Drone> drones = new List<Drone>();
    readonly List<Drone> live = new List<Drone>();
    int nextDrone;
    AudioSource music;
    double dspStart;
    float songTime;
    float latency;
    float resultsAt;

    Transform saber;
    Vector3 previousUp = Vector3.up, previousPosition = Center;
    Material floorMaterial, wallMaterial, droneMaterial, eyeMaterial;
    readonly Transform[] gates = new Transform[GateCount];
    readonly Transform[] rings = new Transform[Points];
    readonly Material[] ringMaterials = new Material[Points];
    Transform carrier;

    int score, combo, maxCombo, perfect, great, good, miss;
    int difficulty = 1;
    string judgeText = "";
    Color judgeColor;
    float judgeAt = -10f;
    float hurt;

    void Start()
    {
        latency = PlayerPrefs.GetFloat("blade_latency", 0.09f);
        difficulty = Mathf.Clamp(PlayerPrefs.GetInt("blade_difficulty", 1), 0, 2);
        Gate.Options = Difficulties;
        Gate.Selected = difficulty;
        music = gameObject.AddComponent<AudioSource>();
        music.playOnAwake = false;
        BuildStage();
        BuildSaber();
        StartCoroutine(Load());
    }

    IEnumerator Load()
    {
        yield return null;   // let the "loading" frame draw before the synth blocks
        float[] audio = SongSynth.Render(Sections, BuiltInBpm, 45, 2291, 2f);
        Chart builtIn = SongSynth.BuildChart(Sections, BuiltInBpm, 2291, "CARRIER WAVE");
        builtIn.clip = SongSynth.ToClip("CARRIER WAVE", audio);
        songs.Add(builtIn);
        SongSynth.WriteTemplate(builtIn, audio);

        foreach (Chart chart in SongSynth.FindCharts())
        {
            string path = Path.Combine(chart.folder, chart.audio ?? "song.wav");
            if (!File.Exists(path)) continue;
            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.WAV))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) continue;
                chart.clip = DownloadHandlerAudioClip.GetContent(request);
            }
            if (chart.clip != null) songs.Add(chart);
        }
        song = songs[0];
        phase = Phase.Ready;
        Gate.Reset();
    }

    void BuildStage()
    {
        Fx.Sky(new Color(0.1f, 0.12f, 0.5f), new Color(0.5f, 0.05f, 0.4f), 0.8f, 1.3f);
        Fx.Atmosphere(new Vector3(0.2f, 0.9f, -0.4f), new Color(0.8f, 0.9f, 1f), new Color(0.16f, 0.18f, 0.26f),
                      new Color(0.02f, 0.012f, 0.05f), 0.011f);
        Hub.Cam.transform.position = new Vector3(0f, 1.55f, -3.7f);
        Hub.Cam.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 1.3f, 6f) - Hub.Cam.transform.position);
        Hub.Cam.fieldOfView = 62f;

        floorMaterial = Fx.Grid(new Color(0.012f, 0.014f, 0.03f), Fx.Cyan * 1.1f, 0.5f, 0.018f);
        wallMaterial = Fx.Grid(new Color(0.014f, 0.01f, 0.03f), Fx.Magenta * 0.95f, 0.5f, 0.018f);
        Fx.Prim(PrimitiveType.Cube, "Floor", transform, new Vector3(0f, -1.2f, 100f), new Vector3(18f, 0.2f, 230f), floorMaterial);
        Fx.Prim(PrimitiveType.Cube, "Wall L", transform, new Vector3(-9f, 3.3f, 100f), new Vector3(0.2f, 9f, 230f), wallMaterial);
        Fx.Prim(PrimitiveType.Cube, "Wall R", transform, new Vector3(9f, 3.3f, 100f), new Vector3(0.2f, 9f, 230f), wallMaterial);

        Material gateCyan = Fx.Glow(Fx.Cyan, 1.5f), gateMagenta = Fx.Glow(Fx.Magenta, 1.5f);
        for (int i = 0; i < GateCount; i++)
        {
            Transform gate = new GameObject("Gate").transform;
            gate.SetParent(transform, false);
            Material m = i % 2 == 0 ? gateCyan : gateMagenta;
            Fx.Prim(PrimitiveType.Cube, "Top", gate, new Vector3(0f, 7.6f, 0f), new Vector3(17.4f, 0.16f, 0.16f), m);
            Fx.Prim(PrimitiveType.Cube, "Left", gate, new Vector3(-8.7f, 3.3f, 0f), new Vector3(0.16f, 8.8f, 0.16f), m);
            Fx.Prim(PrimitiveType.Cube, "Right", gate, new Vector3(8.7f, 3.3f, 0f), new Vector3(0.16f, 8.8f, 0.16f), m);
            gates[i] = gate;
        }

        carrier = Fx.Prim(PrimitiveType.Sphere, "Carrier core", transform, new Vector3(0f, 3.2f, 190f), Vector3.one * 16f,
                          Fx.NoFog(Fx.Glow(new Color(0.3f, 0.5f, 1f), 0.85f, 0.5f))).transform;
        Fx.NoFog(Fx.Halo("Carrier halo", carrier, Vector3.zero, 5f, new Color(0.16f, 0.26f, 0.6f)).GetComponent<Renderer>().sharedMaterial);

        // Each strike point has a rail the drones ride in on, a dim marker, and a ring that
        // closes in on the point as a drone arrives.
        Material marker = Fx.Glow(Fx.Ice, 0.5f);
        Mesh markerMesh = Fx.Torus(0.3f, 0.006f, 40, 6);
        Mesh ringMesh = Fx.Torus(0.3f, 0.012f, 40, 6);
        for (int i = 0; i < Points; i++)
        {
            Fx.MeshObject("Strike point", transform, markerMesh, marker).transform.position = StrikePoints[i];
            LineRenderer rail = Fx.Line(transform, "Rail", new Color(0.5f, 0.7f, 1f, 0.45f), 0.016f);
            rail.SetPosition(0, StrikePoints[i]);
            rail.SetPosition(1, StrikePoints[i] + Vector3.forward * (Travel * DroneSpeed));
            ringMaterials[i] = Fx.Glow(Color.white, 1f);
            rings[i] = Fx.MeshObject("Closing ring", transform, ringMesh, ringMaterials[i]).transform;
            rings[i].position = StrikePoints[i];
            rings[i].gameObject.SetActive(false);
        }

        droneMaterial = Fx.Lit(Fx.EnemyHull, Fx.Magenta * 1.6f, 0.7f, 2f);
        eyeMaterial = Fx.Glow(Fx.Red, 2.8f);
    }

    void BuildSaber()
    {
        saber = new GameObject("Phase blade").transform;
        saber.SetParent(transform, false);
        saber.position = Center;
        Material grip = Fx.Lit(Fx.Hull, new Color(0.2f, 0.5f, 0.7f), 0.6f);
        Material metal = Fx.Lit(new Color(0.3f, 0.33f, 0.4f), new Color(0.5f, 0.6f, 0.8f), 0.8f);
        Fx.Prim(PrimitiveType.Cube, "Phone", saber, Vector3.zero, new Vector3(0.092f, 0.24f, 0.023f), grip);
        Fx.Prim(PrimitiveType.Cube, "Display", saber, new Vector3(0f, 0f, -0.014f), new Vector3(0.076f, 0.2f, 0.003f),
                Fx.Glow(new Color(0.1f, 0.35f, 0.45f), 1f));
        Fx.Prim(PrimitiveType.Cube, "Guard", saber, new Vector3(0f, 0.135f, 0f), new Vector3(0.3f, 0.035f, 0.06f), metal);
        Fx.Prim(PrimitiveType.Cylinder, "Emitter", saber, new Vector3(0f, 0.16f, 0f), new Vector3(0.1f, 0.02f, 0.1f), metal);
        Fx.Prim(PrimitiveType.Sphere, "Pommel", saber, new Vector3(0f, -0.14f, 0f), Vector3.one * 0.07f, Fx.Glow(Fx.Cyan, 1.6f));
        float mid = BladeStart + BladeLength * 0.5f;
        Fx.Prim(PrimitiveType.Cylinder, "Blade", saber, new Vector3(0f, mid, 0f),
                new Vector3(0.075f, BladeLength * 0.5f, 0.075f), Fx.Glow(Fx.Cyan, 2.2f));
        Fx.Prim(PrimitiveType.Cylinder, "Blade core", saber, new Vector3(0f, mid, 0f),
                new Vector3(0.028f, BladeLength * 0.5f + 0.004f, 0.028f), Fx.Glow(Color.white, 3f));
        Fx.Trail(saber, new Vector3(0f, BladeStart + BladeLength, 0f), Fx.Cyan, 0.14f, 0.22f);
        Fx.Trail(saber, new Vector3(0f, BladeStart + BladeLength * 0.6f, 0f), Fx.Cyan * 0.6f, 0.11f, 0.34f);
    }


    void Update()
    {
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        previousUp = saber.up;
        previousPosition = saber.position;
        saber.rotation = Quaternion.Slerp(saber.rotation, Hub.Pose, 1f - Mathf.Exp(-24f * dt));
        // Pretend the wrist pivots a little below the middle of the phone.
        saber.position = Center + saber.rotation * (Vector3.up * WristRadius) - Vector3.up * WristRadius;
        hurt = Mathf.MoveTowards(hurt, 0f, dt * 3f);
        // Before the start the on-screen phone is the blade; the stage blade takes over after.
        bool armed = phase == Phase.Playing || phase == Phase.Results;
        if (saber.gameObject.activeSelf != armed) saber.gameObject.SetActive(armed);

        if (phase == Phase.Ready)
        {
            if (songs.Count > 1 && (Hub.Button("next") || Input.GetKeyDown(KeyCode.Tab)))
            {
                songIndex = (songIndex + 1) % songs.Count;
                song = songs[songIndex];
                Sfx.Play("blip");
            }
            Gate.Detail = songs.Count > 1 ? song.title + "   " + (songIndex + 1) + " / " + songs.Count : song.title;
            if (Gate.Tick(Time.unscaledDeltaTime)) Begin(Gate.Selected);
        }
        else if (phase == Phase.Playing)
        {
            songTime = (float)(AudioSettings.dspTime - dspStart);
            Play(dt);
        }
        else if (phase == Phase.Results)
        {
            if (Hub.Button("next")) { phase = Phase.Ready; Gate.Reset(); }
            else if (Hub.TouchDown && Time.unscaledTime - resultsAt > 1.5f) Hub.ReturnToMenu();
        }
        Animate(phase == Phase.Playing ? songTime : Time.time * 0.25f);
    }

    void Begin(int level)
    {
        difficulty = level;
        PlayerPrefs.SetInt("blade_difficulty", level);
        foreach (Drone old in live)
            if (old.body != null) Destroy(old.body.gameObject);
        live.Clear();
        drones.Clear();
        float beatSeconds = 60f / song.bpm;
        foreach (ChartNote n in SongSynth.Thin(song.notes, NoteGap[level]))
        {
            int point = ((n.pos % Points) + Points) % Points;
            drones.Add(new Drone { time = song.offset + n.beat * beatSeconds, point = point, target = StrikePoints[point] });
        }
        drones.Sort((a, b) => a.time.CompareTo(b.time));
        nextDrone = 0;
        score = combo = maxCombo = perfect = great = good = miss = 0;
        dspStart = AudioSettings.dspTime + 2.5;
        music.clip = song.clip;
        music.volume = 0.85f;
        music.PlayScheduled(dspStart);
        phase = Phase.Playing;
        Sfx.Play("ready");
    }

    void Play(float dt)
    {
        while (nextDrone < drones.Count && drones[nextDrone].time - Travel <= songTime) Spawn(drones[nextDrone++]);

        // Drones are drawn on the latency-corrected clock, the same one they are judged on,
        // so a drone is cut where it is seen: at its strike point, not metres before it.
        float judgeTime = songTime - latency;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            Drone drone = live[i];
            float z = (drone.time - judgeTime) * DroneSpeed;
            float error = judgeTime - drone.time;
            if (drone.body != null)
            {
                Vector3 sway = new Vector3(Mathf.Sin(z * 0.35f + drone.point), Mathf.Cos(z * 0.27f + drone.point), 0f)
                             * (0.012f * Mathf.Clamp(z, 0f, 30f));
                drone.body.position = drone.target + sway + Vector3.forward * z;
                drone.body.rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(z * 0.5f + drone.point) * 18f);
            }
            if (!drone.judged)
            {
                if (error > WindowGood) Breach(drone);
                else if (error >= -WindowEarly) TryCut(drone, error, dt);
            }
            if (drone.body != null && z < -5f)
            {
                Destroy(drone.body.gameObject);
                drone.body = null;
            }
            if (drone.body == null) live.RemoveAt(i);
        }

        for (int i = 0; i < Points; i++)
        {
            Drone soonest = null;
            foreach (Drone drone in live)
                if (!drone.judged && drone.point == i && (soonest == null || drone.time < soonest.time)) soonest = drone;
            float wait = soonest != null ? soonest.time - judgeTime : float.MaxValue;
            bool show = wait < GuideLead;
            rings[i].gameObject.SetActive(show);
            if (!show) continue;
            float closing = Mathf.Clamp01(wait / GuideLead);
            rings[i].localScale = Vector3.one * (1f + closing * 1.1f);
            ringMaterials[i].SetColor("_Color", Color.Lerp(Color.white, Fx.Magenta, closing) * Mathf.Lerp(2.2f, 0.6f, closing));
        }

        bool finished = nextDrone >= drones.Count && live.Count == 0 &&
                        (drones.Count == 0 || songTime > drones[drones.Count - 1].time + 2.5f);
        if (finished || (song.clip != null && songTime > song.clip.length + 0.5f))
        {
            music.Stop();
            foreach (Transform ring in rings) ring.gameObject.SetActive(false);
            PlayerPrefs.SetFloat("blade_latency", latency);
            phase = Phase.Results;
            resultsAt = Time.unscaledTime;
            Sfx.Play("ready");
        }
    }

    void Spawn(Drone drone)
    {
        Transform body = new GameObject("Scout").transform;
        body.SetParent(transform, false);
        body.localScale = Vector3.one * 1.5f;
        Fx.MeshObject("Hull", body, Fx.Octa, droneMaterial).transform.localScale = new Vector3(0.62f, 0.3f, 0.62f);
        Fx.Prim(PrimitiveType.Sphere, "Eye", body, new Vector3(0f, 0f, -0.24f), Vector3.one * 0.17f, eyeMaterial);
        for (int side = -1; side <= 1; side += 2)
            Fx.Prim(PrimitiveType.Cube, "Fin", body, new Vector3(side * 0.36f, 0f, 0.06f), new Vector3(0.32f, 0.02f, 0.3f), droneMaterial)
              .transform.localRotation = Quaternion.Euler(0f, 0f, side * 28f);
        drone.body = body;
        live.Add(drone);
    }

    /// <summary>
    /// The drone is cut when the blade, as seen on screen, crosses its strike point inside the
    /// timing window. Judging in screen space ignores depth: a blade tilted toward or away from
    /// the monitor still cuts what it visibly overlaps.
    /// The swing is sampled between frames so fast cuts are not skipped; a blade simply held
    /// in the way cuts too, a real swing just hits harder.
    /// </summary>
    void TryCut(Drone drone, float error, float dt)
    {
        for (int k = 0; k <= 2; k++)
        {
            float f = k * 0.5f;
            Vector3 up = Vector3.Slerp(previousUp, saber.up, f);
            Vector3 origin = Vector3.Lerp(previousPosition, saber.position, f);
            float along;
            if (!OverlapsOnScreen(origin, up, drone.target, out along)) continue;
            Vector3 velocity = ((saber.position + saber.up * along) - (previousPosition + previousUp * along)) / dt;
            float off = Mathf.Abs(error);
            int grade = off <= WindowPerfect ? 3 : off <= WindowGreat ? 2 : 1;
            Kill(drone, grade, error, velocity);
            return;
        }
    }

    /// <summary>Screen-space distance from the blade segment to a strike point, against the cut radius.</summary>
    bool OverlapsOnScreen(Vector3 origin, Vector3 up, Vector3 target, out float along)
    {
        Camera cam = Hub.Cam;
        float h = Mathf.Max(1, Screen.height);
        Vector2 Flat(Vector3 world) { Vector3 p = cam.WorldToScreenPoint(world); return new Vector2(p.x, p.y) / h; }
        Vector2 a = Flat(origin + up * BladeStart), b = Flat(origin + up * (BladeStart + BladeLength));
        Vector2 t = Flat(target);
        float radius = (Flat(target + Vector3.right * CutRadius) - t).magnitude;
        Vector2 ab = b - a;
        float f = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(t - a, ab) / ab.sqrMagnitude) : 0f;
        along = BladeStart + BladeLength * f;
        return (a + ab * f - t).sqrMagnitude <= radius * radius;
    }

    void Kill(Drone drone, int grade, float error, Vector3 velocity)
    {
        drone.judged = true;
        judgeText = grade == 3 ? "PERFECT" : grade == 2 ? "GREAT" : "GOOD";
        judgeColor = grade == 3 ? Color.white : grade == 2 ? Fx.Cyan : Fx.Amber;
        judgeAt = Time.unscaledTime;
        if (grade == 3) perfect++; else if (grade == 2) great++; else good++;
        combo++;
        maxCombo = Mathf.Max(maxCombo, combo);
        int multiplier = combo >= 50 ? 4 : combo >= 25 ? 3 : combo >= 10 ? 2 : 1;
        score += (grade == 3 ? 100 : grade == 2 ? 70 : 40) * multiplier;
        // Drift the latency estimate toward the player's average timing.
        latency = Mathf.Clamp(latency + Mathf.Clamp(error, -0.1f, 0.1f) * 0.05f, 0f, 0.3f);

        // A harder swing throws the wreckage further and kicks the phone harder.
        float power = Mathf.Clamp01(velocity.magnitude / HeavySwing);
        Vector3 at = drone.body != null ? drone.body.position : drone.target;
        Vector3 fling = velocity * 0.45f;
        Fx.Burst(at, Fx.Magenta, 26 + (int)(power * 30f), 6f + power * 6f, 0.13f, 0.5f, fling);
        Fx.Burst(at, Fx.Amber, 10 + (int)(power * 14f), 4f + power * 5f, 0.1f, 0.4f, fling * 1.4f);
        Fx.Burst(at, Color.white, 8, 3f, 0.16f, 0.22f);
        Sfx.Play("slice", 0.6f, grade == 3 ? 1.15f : grade == 2 ? 1f : 0.85f);
        Sfx.Play("boom", 0.22f + power * 0.3f, 1.7f - power * 0.4f);
        if (grade == 3) Sfx.Play("chime", 0.3f);
        Hub.Haptic(20 + (int)(power * 40f));
        if (drone.body != null)
        {
            // A white flash where the cut landed.
            Fx.Burst(drone.body.position, Color.white * 2f, 1, 0f, 1.6f + power, 0.12f);
            Destroy(drone.body.gameObject);
        }
        drone.body = null;
    }

    /// <summary>The drone got past the blade.</summary>
    void Breach(Drone drone)
    {
        drone.judged = true;
        judgeText = "MISS";
        judgeColor = Fx.Red;
        judgeAt = Time.unscaledTime;
        miss++;
        hurt = 1f;
        if (combo >= 10) Sfx.Play("miss", 0.4f);
        combo = 0;
    }

    void Animate(float t)
    {
        float bpm = song != null ? song.bpm : BuiltInBpm;
        float pulse = Mathf.Exp(-Mathf.Repeat(t * bpm / 60f, 1f) * 4f);
        float scroll = t * DroneSpeed * 0.5f;
        floorMaterial.SetVector("_Scroll", new Vector4(0f, scroll, 0f, 0f));
        wallMaterial.SetVector("_Scroll", new Vector4(scroll, 0f, 0f, 0f));
        floorMaterial.SetFloat("_Glow", 0.7f + pulse * 1.1f);
        wallMaterial.SetFloat("_Glow", 0.7f + pulse * 1.1f);
        for (int i = 0; i < GateCount; i++)
        {
            float z = Mathf.Repeat(i * GateSpacing - t * DroneSpeed, GateSpacing * GateCount) - 6f;
            gates[i].localPosition = new Vector3(0f, 0f, z);
            gates[i].localScale = Vector3.one * (1f + pulse * 0.025f);
        }
        carrier.localScale = Vector3.one * (16f + pulse * 2.5f);
    }

    public override void Hud()
    {
        float w = Ui.W;
        if (phase == Phase.Loading)
        {
            float spin = Time.unscaledTime * 0.8f % 1f;
            Ui.Arc(w * 0.5f, 540f, 54f, 5f, spin, spin + 0.3f, Fx.Cyan);
            return;
        }
        if (phase == Phase.Ready)
        {
            Gate.Draw();
            return;
        }
        if (hurt > 0f) Ui.Box(0f, 0f, w, Ui.H, new Color(1f, 0.12f, 0.1f, hurt * 0.14f));
        if (phase == Phase.Results)
        {
            DrawResults();
            return;
        }

        Tag(Difficulties[difficulty] + "   " + song.title);
        Ui.Num(0f, 30f, w, 80f, score.ToString("N0"), 68f, Color.white, TextAnchor.UpperCenter, true);
        if (combo > 1)
        {
            int multiplier = combo >= 50 ? 4 : combo >= 25 ? 3 : combo >= 10 ? 2 : 1;
            Color c = multiplier > 1 ? Fx.Amber : Color.white;
            Ui.Num(w - 470f, 26f, 420f, 90f, combo.ToString(), 76f, c, TextAnchor.UpperRight, true);
            Ui.Num(w - 470f, 108f, 420f, 30f, multiplier > 1 ? "COMBO  x" + multiplier : "COMBO", 22f, Ui.Alpha(c, 0.85f), TextAnchor.UpperRight);
        }
        Callout(judgeText, Time.unscaledTime - judgeAt, 0.55f, judgeColor, 60f, 170f);
        if (songTime < 0f) Callout(Mathf.CeilToInt(-songTime).ToString(), 1f - Mathf.Repeat(-songTime, 1f), 1f, Fx.Cyan, 140f, 400f);

        float length = song.clip != null ? song.clip.length : 1f;
        Ui.Track(w * 0.5f - 400f, Ui.H - 56f, 800f, songTime / length, Fx.Cyan);
    }

    void DrawResults()
    {
        float accuracy = Accuracy();
        string rank = accuracy >= 0.93f ? "S" : accuracy >= 0.85f ? "A" : accuracy >= 0.72f ? "B" : accuracy >= 0.55f ? "C" : "D";
        int hits = perfect + great + good;
        Results(true, song.title + "   " + Difficulties[difficulty], rank, score.ToString("N0"),
                new[] { "HIT", "MAX COMBO", "PERFECT" },
                new[] { hits + " / " + (hits + miss), maxCombo.ToString(), perfect.ToString() },
                false, Time.unscaledTime - resultsAt);
    }

    /// <summary>Kill rate weighted by timing quality; decides the rank.</summary>
    float Accuracy()
    {
        int total = perfect + great + good + miss;
        return total == 0 ? 0f : (perfect + great * 0.8f + good * 0.55f) / total;
    }
}
