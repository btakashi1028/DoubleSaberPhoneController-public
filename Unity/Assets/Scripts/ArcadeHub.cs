using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NativeWebSocket;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// LINK: owns the phone link, turns sensor packets into game input, and switches between
/// the link screen, the menu and the three games. The on-screen phone (<see cref="LinkPhone"/>)
/// is the thread through all of them: the menu is chosen by how the phone is held.
/// Lives on one GameObject in the scene; everything else is built at runtime.
/// </summary>
[DefaultExecutionOrder(-100)]
public sealed class ArcadeHub : MonoBehaviour
{
    public static ArcadeHub I { get; private set; }

    [Header("Phone link")]
    [Tooltip("Leave as is: the HTTPS tunnel URL is fetched from the local server.")]
    public string publicBaseUrl = "https://YOUR-TUNNEL.trycloudflare.com";
    public string localServerUrl = "http://127.0.0.1:8765";
    [Tooltip("How quickly the game follows the phone's attitude (1/s). Lower is smoother but laggier.")]
    [Range(4f, 40f)] public float poseSmoothing = 13f;

    // ---- input, valid during every game's Update ----

    public Camera Cam { get; private set; }
    public LinkPhone Phone { get; private set; }
    /// <summary>
    /// Phone attitude in the player's frame (+Z = toward the monitor). Local axes:
    /// +X = phone's right edge, +Y = phone's top edge, +Z = out of the phone's back.
    /// </summary>
    public Quaternion Pose { get; private set; }
    /// <summary>Linear acceleration (gravity removed) in the player's frame, m/s^2.</summary>
    public Vector3 Accel { get; private set; }
    /// <summary>Rotation speed, deg/s.</summary>
    public float Spin { get; private set; }
    public bool PhoneConnected { get; private set; }
    public bool HasMotion { get { return Time.unscaledTime - lastMotionTime < 1f; } }
    /// <summary>Any touch zone went down / up this frame, or is held.</summary>
    public bool TouchHeld { get; private set; }
    public bool TouchDown { get; private set; }
    public bool TouchUp { get; private set; }
    public float TouchHeldTime { get; private set; }
    /// <summary>Length of the press that just ended, measured on the phone.</summary>
    public float LastHoldDuration { get; private set; }
    /// <summary>Scripted input for unattended runs (-demo).</summary>
    public bool Demo { get; private set; }

    public bool Button(string id) { return buttons.Contains(id); }
    /// <summary>Per-zone touch: "M" is the whole pad, "L"/"R" the two thumbs in the runner layout.</summary>
    public bool ZoneHeld(string zone) { return zonesHeld.Contains(zone); }
    public bool ZoneDown(string zone) { return zonesDown.Contains(zone); }

    // ---- link ----

    [Serializable]
    sealed class Packet
    {
        public string type;
        public string state;
        public string message;
        public float qx, qy, qz, qw;
        public float ax, ay, az;
        public float spin;
        public double t;
        public bool down;
        public float held;
        public string id;
        public string game;
        public string zone;
    }

    [Serializable] sealed class ServerConfig { public string publicBaseUrl; public string tunnelError; }

    struct TouchEvent { public string zone; public bool down; public float held; }

    // Model-local (x, y, z) -> (x, -z, y): model up becomes +Z, model forward becomes -Y.
    static readonly Quaternion DeviceToModel = Quaternion.LookRotation(Vector3.down, Vector3.forward);

    WebSocket socket;
    string room;
    string status = "CONNECTING";
    Texture2D qrTexture;
    string qrMessage = "PREPARING";
    bool calibrated;
    Quaternion lastPose = Quaternion.identity;
    Quaternion targetPose = Quaternion.identity;
    Quaternion yawInverse = Quaternion.identity;
    float lastMotionTime = -100f;
    readonly List<TouchEvent> pendingTouches = new List<TouchEvent>();
    readonly HashSet<string> zonesHeld = new HashSet<string>(), zonesDown = new HashSet<string>();
    float touchStart;
    readonly List<string> pendingButtons = new List<string>();
    readonly HashSet<string> buttons = new HashSet<string>();
    float lastHaptic;
    string sentMode;

    // ---- screens ----

    enum View { Link, Menu, Game }

    sealed class Entry
    {
        public string id, name, word;
        public HoldStyle hold;
        public Color accent;
    }

    static readonly Entry[] Games =
    {
        new Entry { id = "blade", name = "PHASE BLADE", word = "斬る", hold = HoldStyle.Upright, accent = Fx.Cyan },
        new Entry { id = "lancer", name = "VOID LANCER", word = "撃つ", hold = HoldStyle.Flat, accent = Fx.Amber },
        new Entry { id = "runner", name = "RING RUNNER", word = "駆ける", hold = HoldStyle.Landscape, accent = Fx.Magenta },
    };

    View view = View.Link;
    ArcadeGame current;
    GameObject menuRoot;
    readonly Material[] pillarMaterials = new Material[3];
    readonly float[] highlight = new float[3];
    float menuSince;
    AudioSource menuMusic;
    string demoGame;
    string shotDirectory;
    float wipe;
    Color wipeColor = Color.white;

    void Awake()
    {
        I = this;
        Pose = Quaternion.identity;
        Application.runInBackground = true;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-demo") demoGame = args[i + 1];
            if (args[i] == "-shots") shotDirectory = args[i + 1];
        }
        Demo = demoGame != null;

        Cam = Camera.main;
        if (Cam == null)
        {
            Cam = new GameObject("Main Camera").AddComponent<Camera>();
            Cam.tag = "MainCamera";
        }
        if (FindFirstObjectByType<AudioListener>() == null) Cam.gameObject.AddComponent<AudioListener>();
        if (Cam.GetComponent<ArcadeBloom>() == null) Cam.gameObject.AddComponent<ArcadeBloom>();
        Cam.allowHDR = true;
        Cam.clearFlags = CameraClearFlags.Skybox;
        Cam.nearClipPlane = 0.1f;
        Cam.farClipPlane = 4000f;

        Fx.Init(transform);
        Sfx.Init(gameObject);
        Phone = LinkPhone.Build(transform);
        BuildMenuBackdrop();
        ShowBackdrop();
    }

    async void Start()
    {
        room = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
        RefreshQR();
        StartCoroutine(BuildMenuMusic());
        if (Demo) StartCoroutine(RunDemo());

        // The game connects straight to the local server, never through the public tunnel.
        // Connect() only returns once the connection has ended, so looping here keeps the
        // room alive across server restarts and dropped sockets.
        string wsBase = localServerUrl.TrimEnd('/').Replace("http://", "ws://").Replace("https://", "wss://");
        while (!closing)
        {
            socket = new WebSocket(wsBase + "/ws?role=unity&room=" + room);
            socket.OnOpen += () => status = PhoneConnected ? "LINKED" : "WAITING";
            socket.OnError += error => { status = "SERVER OFFLINE"; Debug.LogWarning("Server: " + error); };
            socket.OnMessage += bytes =>
            {
                try
                {
                    Packet packet = JsonUtility.FromJson<Packet>(Encoding.UTF8.GetString(bytes));
                    if (packet != null) OnPacket(packet);
                }
                catch (Exception e) { Debug.LogWarning("Bad phone message: " + e.Message); }
            };
            try { await socket.Connect(); }
            catch (Exception e) { status = "SERVER OFFLINE"; Debug.LogWarning("Server: " + e.Message); }
            PhoneConnected = false;
            sentMode = null;
            if (closing) break;
            status = "RECONNECTING";
            await System.Threading.Tasks.Task.Delay(1500);
        }
    }

    bool closing;

    void OnPacket(Packet p)
    {
        switch (p.type)
        {
            case "status":
                if (p.state == "phone_connected")
                {
                    PhoneConnected = true;
                    status = "LINKED";
                    Sfx.Play("ready", 0.7f);
                    if (view == View.Link) EnterMenu();
                    sentMode = null;
                }
                else if (p.state == "phone_disconnected")
                {
                    PhoneConnected = false;
                    status = "SIGNAL LOST";
                }
                break;
            case "motion": OnMotion(p); break;
            case "recenter": Recenter(); break;
            case "touch":
                pendingTouches.Add(new TouchEvent { zone = string.IsNullOrEmpty(p.zone) ? "M" : p.zone, down = p.down, held = p.held * 0.001f });
                break;
            case "button":
                if (p.id == "menu") ReturnToMenu();
                else if (!string.IsNullOrEmpty(p.id)) pendingButtons.Add(p.id);
                break;
            case "select": StartGame(p.game); break;
        }
    }

    void OnMotion(Packet p)
    {
        // JS orientation uses axes (east, north, up). Unity world uses (east, up, north).
        // Swapping the Y/Z basis has negative determinant, so the vector part of the
        // quaternion transforms via -S: (-qx, -qz, -qy, qw).
        Quaternion raw = new Quaternion(-p.qx, -p.qz, -p.qy, p.qw);
        float norm = Mathf.Sqrt(raw.x * raw.x + raw.y * raw.y + raw.z * raw.z + raw.w * raw.w);
        if (norm < 0.1f || float.IsNaN(norm)) return;
        raw = new Quaternion(raw.x / norm, raw.y / norm, raw.z / norm, raw.w / norm);
        // raw maps (device x, device z, device y) to (east, up, north). Game models use
        // (device x, device y, -device z). DeviceToModel bridges the two, giving the phone's
        // absolute attitude, so pitch and roll always match gravity and only the compass
        // heading needs calibrating.
        Quaternion pose = raw * DeviceToModel;
        lastPose = pose;
        if (!calibrated)
        {
            CalibrateYaw(pose);
            calibrated = true;
        }
        targetPose = yawInverse * pose;
        Accel = Vector3.ClampMagnitude(yawInverse * new Vector3(p.ax, p.ay, p.az), 40f);
        Spin = p.spin;
        lastMotionTime = Time.unscaledTime;
    }

    /// <summary>
    /// Sensor "north" is unrelated to where the monitor is. Take a direction the phone
    /// defines right now as "toward the monitor" and rotate the world so it becomes +Z.
    /// </summary>
    void CalibrateYaw(Quaternion pose)
    {
        Vector3 back = pose * Vector3.forward;
        Vector3 top = pose * Vector3.up;
        back.y = 0f;
        top.y = 0f;
        HoldStyle hold = current != null ? current.Hold : HoldStyle.Upright;
        Vector3 forward;
        if (hold == HoldStyle.Flat) forward = top.sqrMagnitude > 0.04f ? top : back;
        else if (hold == HoldStyle.Landscape) forward = back.sqrMagnitude > 0.04f ? back : Vector3.Cross(top, Vector3.up);
        else forward = back.sqrMagnitude >= top.sqrMagnitude ? back : top;
        if (forward.sqrMagnitude < 1e-6f) return;
        yawInverse = Quaternion.Inverse(Quaternion.LookRotation(forward.normalized, Vector3.up));
    }

    public void Recenter()
    {
        if (HasMotion)
        {
            CalibrateYaw(lastPose);
            targetPose = Pose = yawInverse * lastPose;
            calibrated = true;
        }
        if (current != null) current.OnRecenter();
    }

    void Send(string json)
    {
        if (socket != null && socket.State == WebSocketState.Open) _ = socket.SendText(json);
    }

    /// <summary>Tells the phone which controller to show; resent whenever it changes.</summary>
    void SyncPhoneMode()
    {
        string mode = view == View.Game && current != null ? current.PhoneMode : "menu";
        string extra = view == View.Game && current != null ? current.PhoneExtra : null;
        string key = mode + "|" + extra;
        if (key == sentMode || socket == null || socket.State != WebSocketState.Open) return;
        sentMode = key;
        Send("{\"type\":\"mode\",\"mode\":\"" + mode + "\",\"extra\":" + (extra == null ? "null" : "\"" + extra + "\"") + "}");
    }

    /// <summary>Vibrates the phone (Android only) and flashes its screen (all phones).</summary>
    public void Haptic(int milliseconds)
    {
        if (Time.unscaledTime - lastHaptic < 0.06f) return;
        lastHaptic = Time.unscaledTime;
        Send("{\"type\":\"haptic\",\"ms\":" + milliseconds + "}");
    }

    // ---- flow ----

    public void StartGame(string id)
    {
        Type type = id == "blade" ? typeof(PhaseBladeGame)
                  : id == "lancer" ? typeof(VoidLancerGame)
                  : id == "runner" ? typeof(RingRunnerGame) : null;
        if (type == null) return;
        CloseGame();
        menuRoot.SetActive(false);
        if (menuMusic != null) menuMusic.Stop();
        view = View.Game;
        current = (ArcadeGame)new GameObject(type.Name).AddComponent(type);
        Wipe(current.Accent);
        Sfx.Play("boost", 0.5f, 1.4f);
    }

    public void ReturnToMenu()
    {
        if (view != View.Game) return;
        CloseGame();
        EnterMenu();
        ShowBackdrop();
        Wipe(Color.white);
    }

    void EnterMenu()
    {
        view = View.Menu;
        menuSince = Time.unscaledTime;
    }

    void Wipe(Color color)
    {
        wipe = 1f;
        wipeColor = color;
    }

    void CloseGame()
    {
        if (current != null) Destroy(current.gameObject);
        current = null;
        Time.timeScale = 1f;
        Fx.ClearParticles();
    }

    void ShowBackdrop()
    {
        menuRoot.SetActive(true);
        Cam.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        Cam.fieldOfView = 55f;
        Fx.Sky(new Color(0.03f, 0.06f, 0.14f), new Color(0.1f, 0.04f, 0.12f), 0.6f, 0.45f);
        Fx.Atmosphere(new Vector3(-0.3f, 0.6f, -0.7f), new Color(1f, 0.97f, 0.92f), new Color(0.12f, 0.14f, 0.2f),
                      new Color(0.006f, 0.009f, 0.02f), 0.02f);
        if (menuMusic != null && menuMusic.clip != null && !menuMusic.isPlaying) menuMusic.Play();
    }

    /// <summary>
    /// A quiet stage: a dark floor that fades into fog and three columns of light, one per
    /// game, standing behind the phone. The column of the matching hold lights up.
    /// </summary>
    void BuildMenuBackdrop()
    {
        menuRoot = new GameObject("Menu backdrop");
        Transform root = menuRoot.transform;
        root.SetParent(transform, false);
        Fx.Prim(PrimitiveType.Cube, "Floor", root, new Vector3(0f, -2.4f, 40f), new Vector3(120f, 0.1f, 120f),
                Fx.Grid(new Color(0.008f, 0.01f, 0.02f), new Color(0.35f, 0.45f, 0.6f) * 0.5f, 0.5f, 0.02f));
        for (int i = 0; i < 3; i++)
        {
            Vector3 at = new Vector3((i - 1) * 9f, 6f, 34f);
            pillarMaterials[i] = Fx.Glow(Games[i].accent, 0.5f);
            Fx.Prim(PrimitiveType.Cube, "Column", root, at, new Vector3(0.12f, 17f, 0.12f), pillarMaterials[i]);
            Fx.Prim(PrimitiveType.Cube, "Base", root, new Vector3(at.x, -2.3f, at.z), new Vector3(3.2f, 0.06f, 0.12f), pillarMaterials[i]);
            Fx.Halo("Column glow", root, new Vector3(at.x, -1.8f, at.z), 9f, Games[i].accent * 0.3f);
        }
    }

    IEnumerator BuildMenuMusic()
    {
        yield return null;
        menuMusic = gameObject.AddComponent<AudioSource>();
        menuMusic.loop = true;
        menuMusic.volume = 0.5f;
        menuMusic.clip = SongSynth.ToClip("Lobby", SongSynth.Render("iiiiiiii", 84f, 45, 7, 0f));
        if (view != View.Game) menuMusic.Play();
    }

    IEnumerator RunDemo()
    {
        yield return new WaitForSecondsRealtime(1f);
        if (demoGame == "menu") EnterMenu();
        else if (demoGame != "link") StartGame(demoGame);
        if (string.IsNullOrEmpty(shotDirectory)) yield break;
        Directory.CreateDirectory(shotDirectory);
        float[] times = demoGame == "menu" || demoGame == "link" ? new[] { 2f } : new[] { 1.2f, 7f, 16f, 30f, 62f, 76f, 132f };
        float elapsed = 0f;
        for (int i = 0; i < times.Length; i++)
        {
            yield return new WaitForSecondsRealtime(times[i] - elapsed);
            elapsed = times[i];
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDirectory, demoGame + "_" + i + ".png"));
        }
        yield return new WaitForSecondsRealtime(1f);
        Application.Quit();
    }

    void Update()
    {
        if (!HasMotion) SimulateInput();

        // Sensor packets are noisy and arrive in bursts; games read an eased attitude so
        // nothing on screen twitches.
        Pose = Quaternion.Slerp(Pose, targetPose, 1f - Mathf.Exp(-poseSmoothing * Time.unscaledDeltaTime));

        bool wasHeld = TouchHeld;
        TouchDown = TouchUp = false;
        zonesDown.Clear();
        foreach (TouchEvent e in pendingTouches)
        {
            if (e.down) { zonesHeld.Add(e.zone); zonesDown.Add(e.zone); TouchDown = true; }
            else { zonesHeld.Remove(e.zone); TouchUp = true; LastHoldDuration = e.held; }
        }
        pendingTouches.Clear();
        TouchHeld = zonesHeld.Count > 0;
        if (TouchHeld && !wasHeld) touchStart = Time.unscaledTime;
        TouchHeldTime = TouchHeld ? Time.unscaledTime - touchStart : 0f;
        buttons.Clear();
        buttons.UnionWith(pendingButtons);
        pendingButtons.Clear();

        if (Input.GetKeyDown(KeyCode.R)) Recenter();
        if (Input.GetKeyDown(KeyCode.G)) RefreshQR();
        if (Input.GetKeyDown(KeyCode.Escape)) ReturnToMenu();
        if (view == View.Link && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))) EnterMenu();
        if (view == View.Link) Phone.Request(LinkPhone.MenuAnchor + new Vector3(0.05f, -0.12f, 0f), LinkPhone.Tool.None, Color.white, 0.2f, null, true);
        else if (view == View.Menu) UpdateMenu();
        if (view != View.Game)
        {
            float t = Time.unscaledTime;
            Cam.transform.rotation = Quaternion.Euler(4f + Mathf.Sin(t * 0.21f) * 0.8f, Mathf.Sin(t * 0.13f) * 1.5f, 0f);
        }
        wipe = Mathf.MoveTowards(wipe, 0f, Time.unscaledDeltaTime * 2.2f);
        SyncPhoneMode();
    }

    /// <summary>
    /// The menu is chosen by hand: holding the phone in a game's hold lights that game
    /// (and grows its tool on the on-screen phone); a tap starts it.
    /// </summary>
    void UpdateMenu()
    {
        int matched = LinkPhone.MatchHold(Pose);
        int pick = -1;
        for (int i = 0; i < Games.Length; i++)
        {
            if ((int)Games[i].hold == matched) pick = i;
            highlight[i] = Mathf.MoveTowards(highlight[i], i == pick ? 1f : 0f, Time.unscaledDeltaTime * 4f);
            pillarMaterials[i].SetColor("_Color", Games[i].accent * (0.4f + highlight[i] * 2.4f));
        }
        Color tint = pick >= 0 ? Games[pick].accent : Color.white;
        Phone.Request(LinkPhone.MenuAnchor, pick >= 0 ? LinkPhone.ToolFor(Games[pick].hold) : LinkPhone.Tool.None, tint, pick >= 0 ? 0.6f : 0.15f);

        for (int i = 0; i < Games.Length; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) { StartGame(Games[i].id); return; }
        if (TouchDown && Time.unscaledTime - menuSince > 0.6f)
        {
            if (pick >= 0) StartGame(Games[pick].id);
            else Sfx.Play("miss", 0.4f, 1.4f);
        }
    }

    /// <summary>Keyboard stand-in for the phone: arrows tilt, Space is the pad (boost), Down brakes.</summary>
    void SimulateInput()
    {
        HoldStyle hold = current != null ? current.Hold : HoldStyle.Upright;
        float t = Time.unscaledTime;
        Vector2 axis = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        string zone = hold == HoldStyle.Landscape ? "R" : "M";
        if (Demo)
        {
            if (hold == HoldStyle.Upright) axis = new Vector2(0.75f, 0f);
            else if (hold == HoldStyle.Flat) axis = new Vector2(Mathf.Sin(t * 1.1f), Mathf.Sin(t * 0.7f) * 0.8f);
            else axis = Vector2.zero;
            float phase = Mathf.Repeat(t, 6f), last = Mathf.Repeat(t - Time.unscaledDeltaTime, 6f);
            if (phase < last) Touch(zone, true, 0f);
            else if (phase >= 1.6f && last < 1.6f) Touch(zone, false, 1.6f);
            else if (phase > 2f && Mathf.Floor(phase / 0.35f) != Mathf.Floor(last / 0.35f)) { Touch(zone, true, 0f); Touch(zone, false, 0.05f); }
        }
        else
        {
            if (Input.GetKeyDown(KeyCode.Space)) { Touch(zone, true, 0f); spaceAt = t; }
            if (Input.GetKeyUp(KeyCode.Space)) Touch(zone, false, t - spaceAt);
            if (hold == HoldStyle.Landscape)
            {
                if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) Touch("L", true, 0f);
                if (Input.GetKeyUp(KeyCode.DownArrow) || Input.GetKeyUp(KeyCode.S)) Touch("L", false, 0f);
            }
        }

        if (hold == HoldStyle.Upright)
        {
            simAngle += axis.x * 420f * Time.unscaledDeltaTime;
            targetPose = Quaternion.AngleAxis(-simAngle, Vector3.forward) * Quaternion.AngleAxis(axis.y * 35f, Vector3.right);
            Spin = Mathf.Abs(axis.x) * 420f;
        }
        else if (hold == HoldStyle.Flat)
        {
            simTilt = Vector2.Lerp(simTilt, axis, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
            targetPose = Quaternion.Euler(-simTilt.y * 32f, simTilt.x * 14f, -simTilt.x * 34f)
                 * Quaternion.LookRotation(Vector3.down, Vector3.forward);
        }
        else
        {
            // Turning the wheel: arrows rotate the landscape phone about the axis to the monitor.
            simTilt = Vector2.Lerp(simTilt, new Vector2(axis.x, 0f), 1f - Mathf.Exp(-7f * Time.unscaledDeltaTime));
            targetPose = Quaternion.AngleAxis(-simTilt.x * 35f, Vector3.forward)
                 * Quaternion.LookRotation(Vector3.forward, Vector3.right);
        }
        Accel = Vector3.zero;
    }

    void Touch(string zone, bool down, float held)
    {
        pendingTouches.Add(new TouchEvent { zone = zone, down = down, held = held });
    }

    float simAngle, spaceAt;
    Vector2 simTilt;

    void RefreshQR()
    {
        if (qrRoutine != null) StopCoroutine(qrRoutine);
        qrRoutine = StartCoroutine(UpdateQR());
    }

    Coroutine qrRoutine;

    IEnumerator UpdateQR()
    {
        // The local server and its HTTPS tunnel are started outside the game (Start-Game.cmd or
        // the Editor's Play). Keep asking until there is a URL, and say what is missing meanwhile.
        float since = Time.realtimeSinceStartup;
        while (string.IsNullOrWhiteSpace(publicBaseUrl) || publicBaseUrl.Contains("YOUR-TUNNEL"))
        {
            using (UnityWebRequest config = UnityWebRequest.Get(localServerUrl.TrimEnd('/') + "/config"))
            {
                config.timeout = 5;
                yield return config.SendWebRequest();
                if (config.result != UnityWebRequest.Result.Success)
                    qrMessage = Time.realtimeSinceStartup - since > 4f ? "NO SERVER\nRUN Start-Game.cmd" : "PREPARING";
                else
                {
                    var settings = JsonUtility.FromJson<ServerConfig>(config.downloadHandler.text);
                    if (settings != null && !string.IsNullOrWhiteSpace(settings.publicBaseUrl))
                    {
                        publicBaseUrl = settings.publicBaseUrl;
                        break;
                    }
                    string error = settings != null ? settings.tunnelError : null;
                    qrMessage = error == "rate_limited" ? "TUNNEL BUSY\nWAIT A FEW MINUTES"
                              : error == "failed" ? "TUNNEL FAILED\nSEE .runtime LOGS"
                              : Time.realtimeSinceStartup - since > 60f ? "STILL WAITING FOR TUNNEL" : "PREPARING";
                }
            }
            yield return new WaitForSecondsRealtime(2f);
        }
        qrMessage = "NO QR\n[G] RETRY";
        if (string.IsNullOrWhiteSpace(publicBaseUrl) || !publicBaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            yield break;
        string url = localServerUrl.TrimEnd('/') + "/qr?room=" + room +
                     "&base=" + Uri.EscapeDataString(publicBaseUrl.TrimEnd('/'));
        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(url))
        {
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success) yield break;
            if (qrTexture != null) Destroy(qrTexture);
            qrTexture = DownloadHandlerTexture.GetContent(request);
        }
    }

    // ---- screens ----

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        Ui.Begin();
        if (view == View.Link) DrawLink();
        else if (view == View.Menu) DrawMenu();
        else if (current != null)
        {
            current.Hud();
            DrawLinkState(Ui.W - 60f, Ui.H - 46f, TextAnchor.MiddleRight);
        }
        if (wipe > 0f)
        {
            float e = 1f - wipe;
            Ui.Box(0f, 0f, Ui.W, Ui.H, new Color(0f, 0f, 0f, wipe * wipe * 0.95f));
            Ui.Ring(Ui.W * 0.5f, Ui.H * 0.5f, 40f + e * e * Ui.W * 0.75f, 6f + wipe * 10f, Ui.Alpha(wipeColor, wipe));
        }
    }

    /// <summary>A dot and a word: LINK when the phone streams motion, otherwise KEYS.</summary>
    void DrawLinkState(float x, float y, TextAnchor anchor)
    {
        bool live = HasMotion;
        string word = live ? "LINK" : PhoneConnected ? "NO SIGNAL" : "KEYS";
        float tw = Ui.Measure(word, 20f);
        float left = anchor == TextAnchor.MiddleRight ? x - tw : x + 22f;
        Color color = live ? Fx.Cyan : Fx.Amber;
        float blink = live ? 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 4f) : 0.8f;
        Ui.Disc(left - 16f, y, 6f, Ui.Alpha(color, blink));
        Ui.Num(left, y - 15f, tw + 10f, 30f, word, 20f, Ui.Alpha(color, 0.85f), TextAnchor.MiddleLeft, true);
    }

    /// <summary>The wordmark: LINK over a three-colour rule, one segment per game.</summary>
    static void DrawWordmark(float x, float y, float size)
    {
        Ui.Num(x - size * 0.04f, y, 900f, size * 1.15f, "LINK", size, Color.white, TextAnchor.UpperLeft, true);
        float rule = size * 2.3f, segment = rule / 3f;
        for (int i = 0; i < 3; i++) Ui.Box(x + i * segment, y + size * 1.12f, segment - 6f, Mathf.Max(3f, size * 0.05f), Games[i].accent);
        Ui.Num(x, y + size * 1.22f, 900f, size * 0.32f, "PHONE  ×  SCREEN", size * 0.2f, Ui.Alpha(Ui.Dim, 0.9f));
    }

    void DrawLink()
    {
        float w = Ui.W;
        DrawWordmark(110f, 170f, 170f);
        for (int i = 0; i < Games.Length; i++)
        {
            float ly = 560f + i * 64f;
            Ui.PhoneIcon(130f, ly + 20f, 36f, (int)Games[i].hold, Games[i].accent, 2.5f);
            Ui.Num(170f, ly, 500f, 40f, Games[i].name, 30f, Color.white, TextAnchor.UpperLeft, true);
            Ui.Text(420f, ly + 4f, 200f, 40f, Games[i].word, 24f, Ui.Alpha(Games[i].accent, 0.9f));
        }
        Ui.Chip(110f, Ui.H - 110f, "ENTER", "KEYBOARD", Ui.Dim, 0.8f);

        float size = 400f, x = w - size - 150f, y = 210f;
        Ui.Panel(x - 30f, y - 30f, size + 60f, size + 200f, Fx.Cyan);
        if (qrTexture != null)
        {
            Ui.Box(x, y, size, size, Color.white);
            Ui.Image(x, y, size, size, qrTexture);
        }
        else
        {
            float spin = Time.unscaledTime * 0.6f % 1f;
            Ui.Arc(x + size * 0.5f, y + size * 0.5f, 60f, 5f, spin, spin + 0.25f, Fx.Cyan);
            Ui.Num(x, y + size * 0.5f + 80f, size, 70f, qrMessage, 24f, Ui.Dim, TextAnchor.UpperCenter);
        }
        Ui.Num(x, y + size + 28f, size, 50f, "SCAN", 44f, Color.white, TextAnchor.UpperCenter, true);
        Ui.Num(x, y + size + 84f, size, 30f, "ROOM  " + room + "   ·   " + status, 20f, Ui.Alpha(Fx.Cyan, 0.85f), TextAnchor.UpperCenter);
    }

    void DrawMenu()
    {
        float w = Ui.W;
        DrawWordmark(80f, 60f, 64f);
        DrawLinkState(w - 80f, 84f, TextAnchor.MiddleRight);
        if (!PhoneConnected && qrTexture != null)
        {
            Ui.Box(w - 240f, 120f, 160f, 160f, Color.white);
            Ui.Image(w - 240f, 120f, 160f, 160f, qrTexture);
        }

        // How to choose, in two key caps.
        Ui.Chips(Ui.H - 386f, Color.white, 0.75f, "HOLD", null, "TAP", null);

        float gap = 30f, x0 = 80f, cw = (w - x0 * 2f - gap * 2f) / 3f, ch = 250f, cy = Ui.H - ch - 70f;
        for (int i = 0; i < Games.Length; i++)
        {
            Entry e = Games[i];
            float h = highlight[i], x = x0 + i * (cw + gap), y = cy - h * 18f;
            Ui.Panel(x, y, cw, ch, Ui.Alpha(e.accent, 0.4f + h * 0.6f), 0.3f + h * 0.7f);
            Ui.Box(x, y, cw * (0.08f + h * 0.92f), 5f, e.accent);
            Ui.Num(x + 34f, y + 30f, 100f, 30f, (i + 1).ToString("00"), 24f, e.accent, TextAnchor.UpperLeft, true);
            Ui.Num(x + 34f, y + 62f, cw, 70f, e.name, 54f, Color.white, TextAnchor.UpperLeft, true);
            Ui.Text(x + 36f, y + 136f, cw, 44f, e.word, 32f, Ui.Alpha(e.accent, 0.95f));
            Ui.PhoneIcon(x + cw - 100f, y + ch - 92f, 92f, (int)e.hold, Ui.Alpha(h > 0.5f ? Color.white : e.accent, 0.5f + h * 0.5f), 3f);
            if (h > 0.01f) Ui.Chip(x + 34f, y + ch - 62f, "TAP", null, Color.white, h);
            else Ui.Num(x + 34f, y + ch - 60f, 200f, 30f, "[" + (i + 1) + "]", 20f, Ui.Alpha(Ui.Dim, 0.6f));
        }
    }

    async void OnDestroy()
    {
        closing = true;
        if (socket != null && socket.State == WebSocketState.Open)
        {
            try { await socket.Close(); }
            catch (Exception) { /* shutting down */ }
        }
    }
}
