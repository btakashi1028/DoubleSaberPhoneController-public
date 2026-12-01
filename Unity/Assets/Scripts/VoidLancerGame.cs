using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 02 VOID LANCER — rail shooter. The phone is the interceptor: lying flat with its top edge as
/// the nose, pitch climbs and dives, banking slides sideways. Tap fires a bolt, holding
/// charges the lance and releasing fires it. Three sectors: debris belt, the trench on the
/// hive carrier's hull, and the hive core.
/// </summary>
public sealed class VoidLancerGame : ArcadeGame
{
    public override string PhoneMode { get { return "lancer"; } }
    public override HoldStyle Hold { get { return HoldStyle.Flat; } }
    public override string Title { get { return "VOID LANCER"; } }
    public override Color Accent { get { return Fx.Amber; } }
    public override string PhoneExtra { get { return phase == Phase.Results ? "RETRY" : null; } }

    const float DebrisEnd = 48f, TrenchStart = 50f, TrenchEnd = 108f, BossAt = 114f;
    const float CruiseSpeed = 45f;
    const float BoltSpeed = 150f, EnemyShotSpeed = 30f;
    const float ChargeDelay = 0.28f, ChargeTime = 1.1f;
    const float HomingTurn = 2.4f;      // rad/s a bolt can bend toward its target
    const float TrenchPiece = 80f;
    const int TrenchPieces = 6;
    const float BossHoldZ = 50f;
    const float CoreHp = 90f;

    enum Phase { Ready, Playing, Results }
    enum Kind { Rock, Drone, Turret, Gate, Node, Core }

    sealed class Ent
    {
        public Kind kind;
        public Transform tr;
        public Vector3 pos, vel, half, spin;
        public float hp, radius, age, fireAt, a, holdZ;
        public int points;
        public bool scrolls, dead;
    }

    sealed class Shot
    {
        public Transform tr;
        public Vector3 pos, vel;
        public float life;
        public Ent target;      // bolts curve toward this
    }

    Phase phase = Phase.Ready;
    bool won;
    float clock, scroll = CruiseSpeed, resultsAt;
    int stage = -1;     // 0 debris, 1 trench, 2 core, 3 collapse
    int score, kills;

    Transform ship, crosshair, chargeOrb;
    Vector3 shipPos, shipVel;
    float pitchZero, rollZero;
    float shield = 100f, invulnerable, flash, shake;
    float charge, lastBolt, lanceGlow;
    bool chargeReady, muzzleLeft;
    AudioSource chargeSound, music;
    LineRenderer lanceLine;
    ParticleSystem dust;

    readonly List<Ent> ents = new List<Ent>();
    readonly List<Shot> bolts = new List<Shot>(), enemyShots = new List<Shot>();
    readonly Stack<Transform> boltPool = new Stack<Transform>(), enemyShotPool = new Stack<Transform>();
    Material boltMaterial, enemyShotMaterial, rockMaterial, enemyMaterial, enemyEye, gateMaterial, nodeMaterial;

    readonly Transform[] trench = new Transform[TrenchPieces];
    float trenchFront = float.PositiveInfinity, trenchBack = float.PositiveInfinity;
    float rockTimer, turretTimer, gateTimer, waveTimer, tripleTimer, wallTimer;

    Transform boss, bossRing, bossShield;
    Vector3 bossPos;
    Ent core;
    int nodesAlive;
    float collapseAt;

    string card = "";
    float cardAt = -10f;

    void Start()
    {
        Fx.Sky(new Color(0.5f, 0.1f, 0.12f), new Color(0.3f, 0.06f, 0.45f), 1.1f, 1.2f);
        Fx.Atmosphere(new Vector3(-0.5f, 0.6f, -0.4f), new Color(1f, 0.92f, 0.85f), new Color(0.16f, 0.15f, 0.22f),
                      new Color(0.025f, 0.01f, 0.03f), 0.0042f);
        Hub.Cam.fieldOfView = 60f;

        boltMaterial = Fx.Glow(Fx.Amber, 3f);
        enemyShotMaterial = Fx.Glow(Fx.Red, 3f);
        rockMaterial = Fx.Lit(new Color(0.62f, 0.52f, 0.46f), new Color(0.9f, 0.4f, 0.15f), 0.15f, 2f);
        enemyMaterial = Fx.Lit(Fx.EnemyHull, Fx.Magenta * 1.4f, 0.7f, 2.2f);
        enemyEye = Fx.Glow(Fx.Red, 2.8f);
        gateMaterial = Fx.Lit(new Color(0.1f, 0.07f, 0.1f), Fx.Amber * 1.5f, 0.5f, 1.6f);
        nodeMaterial = Fx.Glow(Fx.Magenta, 1.8f, 1.5f);

        BuildShip();
        BuildTrench();
        dust = Fx.MakeParticles(transform, "Dust", 800, true);
        lanceLine = Fx.Line(transform, "Lance", Fx.Amber, 1f);
        lanceLine.enabled = false;
        music = gameObject.AddComponent<AudioSource>();
        music.loop = true;
        music.volume = 0.55f;
        StartCoroutine(BuildMusic());
        UpdateCamera(1f);
    }

    IEnumerator BuildMusic()
    {
        yield return null;
        music.clip = SongSynth.ToClip("Intercept", SongSynth.Render("AAAAAAAAkkkkBBBBBBBBBBBBAAAABBBB", 140f, 43, 77, 0f));
        if (phase == Phase.Playing) music.Play();
    }

    void BuildShip()
    {
        ship = new GameObject("Ship").transform;
        ship.SetParent(transform, false);
        Material hull = Fx.Lit(new Color(0.5f, 0.55f, 0.62f), Fx.Cyan * 0.9f, 0.8f, 2.5f);
        Material dark = Fx.Lit(Fx.Hull, Fx.Cyan * 0.6f, 0.5f);
        Material engine = Fx.Glow(Fx.Cyan, 3f);
        Fx.Prim(PrimitiveType.Cube, "Fuselage", ship, new Vector3(0f, 0f, 0.1f), new Vector3(0.5f, 0.3f, 2.3f), hull);
        Fx.MeshObject("Nose", ship, Fx.Octa, hull).transform.localScale = new Vector3(0.5f, 0.3f, 2.2f);
        ship.Find("Nose").localPosition = new Vector3(0f, 0f, 1.25f);
        Fx.Prim(PrimitiveType.Cube, "Canopy", ship, new Vector3(0f, 0.2f, 0.35f), new Vector3(0.3f, 0.16f, 0.7f),
                Fx.Glow(new Color(0.15f, 0.5f, 0.7f), 1.2f, 2f));
        for (int side = -1; side <= 1; side += 2)
        {
            Transform wing = Fx.Prim(PrimitiveType.Cube, "Wing", ship, new Vector3(side * 0.95f, -0.04f, -0.45f),
                                     new Vector3(1.7f, 0.06f, 0.75f), dark).transform;
            wing.localRotation = Quaternion.Euler(0f, side * 24f, side * -6f);
            Fx.Prim(PrimitiveType.Cube, "Cannon", ship, new Vector3(side * 1.55f, -0.08f, -0.2f), new Vector3(0.1f, 0.1f, 1.1f), hull);
            Fx.Prim(PrimitiveType.Cube, "Fin", ship, new Vector3(side * 0.3f, 0.3f, -0.9f), new Vector3(0.05f, 0.5f, 0.5f), dark)
              .transform.localRotation = Quaternion.Euler(-20f, 0f, side * -18f);
            Fx.Prim(PrimitiveType.Sphere, "Engine", ship, new Vector3(side * 0.2f, 0f, -1.1f), Vector3.one * 0.26f, engine);
            Fx.Trail(ship, new Vector3(side * 0.2f, 0f, -1.2f), Fx.Cyan, 0.22f, 0.3f);
            Fx.Trail(ship, new Vector3(side * 1.75f, -0.1f, -0.7f), Fx.Ice * 0.5f, 0.35f, 0.07f);
        }
        chargeOrb = Fx.Halo("Charge", ship, new Vector3(0f, 0f, 2.5f), 1f, Fx.Amber * 1.5f).transform;
        chargeOrb.localScale = Vector3.zero;
        crosshair = Fx.MeshObject("Crosshair", transform, Fx.Torus(0.9f, 0.035f, 40, 6), Fx.Glow(Fx.Amber, 2.2f)).transform;
        Fx.Prim(PrimitiveType.Sphere, "Dot", crosshair, Vector3.zero, Vector3.one * 0.14f, boltMaterial);
    }

    void BuildTrench()
    {
        Material hull = Fx.Grid(new Color(0.03f, 0.018f, 0.035f), Fx.Magenta * 0.9f, 0.2f, 0.035f);
        Material strip = Fx.Glow(Fx.Red, 1.6f);
        for (int i = 0; i < TrenchPieces; i++)
        {
            Transform piece = new GameObject("Trench").transform;
            piece.SetParent(transform, false);
            Fx.Prim(PrimitiveType.Cube, "Floor", piece, new Vector3(0f, -6.5f, TrenchPiece * 0.5f), new Vector3(21f, 1f, TrenchPiece), hull);
            for (int side = -1; side <= 1; side += 2)
            {
                Fx.Prim(PrimitiveType.Cube, "Wall", piece, new Vector3(side * 10.5f, 0.5f, TrenchPiece * 0.5f), new Vector3(1f, 14f, TrenchPiece), hull);
                Fx.Prim(PrimitiveType.Cube, "Lip", piece, new Vector3(side * 13f, 7.4f, TrenchPiece * 0.5f), new Vector3(6f, 0.6f, TrenchPiece), hull);
                Fx.Prim(PrimitiveType.Cube, "Strip", piece, new Vector3(side * 9.95f, -2.5f, TrenchPiece * 0.5f), new Vector3(0.1f, 0.12f, TrenchPiece), strip);
                Fx.Prim(PrimitiveType.Cube, "Rib", piece, new Vector3(side * 9.7f, 0.5f, 20f + i % 2 * 30f), new Vector3(0.6f, 14f, 1.2f), hull);
            }
            piece.gameObject.SetActive(false);
            trench[i] = piece;
        }
    }

    public override void OnRecenter()
    {
        Vector3 nose = Hub.Pose * Vector3.up, right = Hub.Pose * Vector3.right;
        // Keep a slight nose-up hold comfortable: whatever tilt the player has now is level flight.
        pitchZero = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(nose.y, -1f, 1f)), -0.9f, 0.9f);
        rollZero = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(right.y, -1f, 1f)), -0.6f, 0.6f);
    }

    void Card(string title) { card = title; cardAt = Time.unscaledTime; Sfx.Play("ready", 0.5f); }

    void Update()
    {
        float dt = Time.deltaTime;
        if (phase == Phase.Ready)
        {
            Steer(dt);
            if (Gate.Tick(Time.unscaledDeltaTime))
            {
                phase = Phase.Playing;
                if (music.clip != null) music.Play();
                Sfx.Play("boost", 0.7f);
            }
        }
        else if (phase == Phase.Playing)
        {
            clock += dt;
            Timeline(dt);
            Steer(dt);
            Weapons(dt);
            UpdateEnts(dt);
            UpdateShots(dt);
            if (stage >= 2) UpdateBoss(dt);
        }
        else
        {
            music.volume = Mathf.MoveTowards(music.volume, 0.25f, dt * 0.3f);
            if (Hub.Button("next")) Hub.StartGame(PhoneMode);
            else if (Hub.TouchDown && Time.unscaledTime - resultsAt > 1.5f) Hub.ReturnToMenu();
            if (won) Steer(dt);
            UpdateShots(dt);
        }
        UpdateTrench(dt);
        UpdateCamera(dt);
        invulnerable -= dt;
        flash = Mathf.MoveTowards(flash, 0f, dt * 2.2f);
        shake = Mathf.MoveTowards(shake, 0f, dt * 2.5f);
        for (int i = 0; i < 2; i++)
            Fx.Emit(dust, new Vector3(Random.Range(-30f, 30f), Random.Range(-18f, 18f), 170f),
                    new Vector3(0f, 0f, -(scroll * 1.6f + 20f)), new Color(0.5f, 0.6f, 0.8f, 0.6f), 0.1f, 2.4f);
    }

    // ---- flight ----

    void Steer(float dt)
    {
        Vector3 nose = Hub.Pose * Vector3.up, right = Hub.Pose * Vector3.right;
        float pitch = Mathf.Asin(Mathf.Clamp(nose.y, -1f, 1f)) - pitchZero;
        float roll = Mathf.Asin(Mathf.Clamp(right.y, -1f, 1f)) - rollZero;   // positive = right wing up
        float yaw = Mathf.Atan2(nose.x, Mathf.Max(0.2f, nose.z));
        float boundX = stage == 1 ? 7f : 8.5f, boundY = stage == 1 ? 4f : 4.8f;
        Vector3 target = new Vector3(Mathf.Clamp(-roll * 11f + yaw * 7f, -boundX, boundX),
                                     Mathf.Clamp(pitch * 11f, -boundY, boundY), 0f);
        Vector3 previous = shipPos;
        shipPos = Vector3.Lerp(shipPos, target, 1f - Mathf.Exp(-5.5f * dt));
        shipVel = Vector3.Lerp(shipVel, (shipPos - previous) / Mathf.Max(dt, 0.0001f), 1f - Mathf.Exp(-6f * dt));
        ship.position = shipPos;
        ship.rotation = Quaternion.Euler(-shipVel.y * 2.4f, shipVel.x * 1.6f, -shipVel.x * 4.5f);
        // Flicker while the shield recovers from a hit.
        ship.gameObject.SetActive(invulnerable <= 0f || Mathf.Repeat(Time.time, 0.12f) < 0.07f);
    }

    void UpdateCamera(float dt)
    {
        Vector3 jitter = Random.insideUnitSphere * shake * 0.5f;
        Vector3 position = new Vector3(shipPos.x * 0.55f, shipPos.y * 0.5f + 1.7f, -10.5f) + jitter;
        Transform cam = Hub.Cam.transform;
        cam.position = Vector3.Lerp(cam.position, position, 1f - Mathf.Exp(-9f * dt));
        cam.rotation = Quaternion.LookRotation(new Vector3(shipPos.x * 0.75f, shipPos.y * 0.7f + 0.4f, 34f) - cam.position,
                                               Quaternion.Euler(0f, 0f, -shipVel.x * 0.6f) * Vector3.up);
        Hub.Cam.fieldOfView = 60f + charge * 4f - lanceGlow * 5f;
    }

    // ---- weapons ----

    Ent FindTarget()
    {
        Ent best = null;
        float bestScore = float.MaxValue;
        foreach (Ent e in ents)
        {
            if (e.dead || e.kind == Kind.Gate || e.pos.z < 5f || e.pos.z > 230f) continue;
            if (e.kind == Kind.Core && nodesAlive > 0) continue;
            float lateral = Vector2.Distance(new Vector2(e.pos.x, e.pos.y), new Vector2(shipPos.x, shipPos.y));
            float allowed = 2.4f + e.pos.z * 0.055f + e.radius * 0.6f;
            if (lateral > allowed) continue;
            float rank = lateral / allowed + e.pos.z * 0.004f - (e.kind == Kind.Rock ? 0f : 0.5f);
            if (rank < bestScore) { bestScore = rank; best = e; }
        }
        return best;
    }

    Vector3 AimDirection(Vector3 from, Ent target)
    {
        if (target == null) return Vector3.forward;
        Vector3 velocity = target.vel + (target.scrolls ? Vector3.back * scroll : Vector3.zero);
        float time = Vector3.Distance(target.pos, from) / BoltSpeed;
        return (target.pos + velocity * time - from).normalized;
    }

    void Weapons(float dt)
    {
        Ent target = FindTarget();
        crosshair.position = target != null ? target.pos + Vector3.back * (target.radius + 0.2f) : shipPos + Vector3.forward * 45f;
        crosshair.Rotate(0f, 0f, (target != null ? 220f : 40f) * dt);
        crosshair.localScale = Vector3.one * (target != null ? Mathf.Max(1f, target.radius * 1.15f) : 1f);

        if (Hub.TouchDown && clock - lastBolt > 0.07f)
        {
            lastBolt = clock;
            muzzleLeft = !muzzleLeft;
            Vector3 muzzle = ship.TransformPoint(new Vector3(muzzleLeft ? -1.55f : 1.55f, -0.08f, 0.5f));
            Transform tr = boltPool.Count > 0 ? boltPool.Pop() : Fx.Prim(PrimitiveType.Cube, "Bolt", transform, Vector3.zero,
                                                                        new Vector3(0.13f, 0.13f, 3f), boltMaterial).transform;
            tr.gameObject.SetActive(true);
            Vector3 direction = AimDirection(muzzle, target);
            tr.rotation = Quaternion.LookRotation(direction);
            bolts.Add(new Shot { tr = tr, pos = muzzle, vel = direction * BoltSpeed, life = 1.8f, target = target });
            Sfx.Play("laser", 0.35f, Random.Range(0.94f, 1.06f));
        }

        if (Hub.TouchHeld && Hub.TouchHeldTime > ChargeDelay)
        {
            if (charge <= 0f) chargeSound = Sfx.Play("charge", 0.5f);
            charge = Mathf.Clamp01((Hub.TouchHeldTime - ChargeDelay) / ChargeTime);
            if (charge >= 1f && !chargeReady)
            {
                chargeReady = true;
                Sfx.Play("ready", 0.6f, 1.3f);
                Hub.Haptic(40);
            }
            Vector3 orb = ship.TransformPoint(new Vector3(0f, 0f, 2.5f));
            Fx.Emit(dust, orb + Random.onUnitSphere * 1.6f, Vector3.zero, Fx.Amber, 0.07f, 0.12f);
        }
        if (Hub.TouchUp)
        {
            if (charge > 0.15f) FireLance(charge, target);
            if (chargeSound != null && chargeSound.isPlaying && chargeSound.clip.name == "charge") chargeSound.Stop();
            charge = 0f;
            chargeReady = false;
        }
        float orbSize = charge * (2.2f + Mathf.Sin(Time.time * 40f) * 0.25f);
        chargeOrb.localScale = Vector3.one * orbSize;

        lanceGlow = Mathf.MoveTowards(lanceGlow, 0f, dt * 3.5f);
        lanceLine.enabled = lanceGlow > 0f;
        lanceLine.startWidth = lanceLine.endWidth = lanceWidth * lanceGlow;
    }

    float lanceWidth;

    void FireLance(float power, Ent target)
    {
        Vector3 muzzle = ship.TransformPoint(new Vector3(0f, 0f, 2.4f));
        Vector3 direction = AimDirection(muzzle, target);
        float radius = 0.7f + power * 1.5f, damage = 4f + power * 18f;
        foreach (Ent e in ents.ToArray())
        {
            if (e.dead || e.kind == Kind.Gate) continue;
            Vector3 offset = e.pos - muzzle;
            float along = Vector3.Dot(offset, direction);
            if (along < 0f || along > 320f) continue;
            if ((offset - direction * along).magnitude > radius + e.radius) continue;
            Damage(e, damage, muzzle + direction * along);
        }
        lanceWidth = radius * 1.6f;
        lanceGlow = 1f;
        lanceLine.SetPosition(0, muzzle);
        lanceLine.SetPosition(1, muzzle + direction * 320f);
        Fx.Burst(muzzle, Fx.Amber, 30, 12f, 0.16f, 0.4f, direction * 30f);
        Sfx.Play("lance", 0.5f + power * 0.5f, 1.25f - power * 0.35f);
        shake = Mathf.Max(shake, 0.25f + power * 0.5f);
        Hub.Haptic(40 + (int)(power * 80f));
    }

    void Damage(Ent e, float amount, Vector3 at)
    {
        if (e.dead) return;
        if (e.kind == Kind.Core && nodesAlive > 0)
        {
            Fx.Burst(at, Fx.Magenta, 6, 5f, 0.1f, 0.25f);
            return;
        }
        e.hp -= amount;
        Fx.Burst(at, Fx.Amber, 5, 6f, 0.09f, 0.25f);
        if (e.hp > 0f)
        {
            Sfx.Play("hit", 0.25f, Random.Range(0.9f, 1.2f));
            return;
        }
        Kill(e, true);
    }

    void Kill(Ent e, bool byPlayer)
    {
        if (e.dead) return;
        e.dead = true;
        float size = Mathf.Max(0.8f, e.radius);
        Color color = e.kind == Kind.Rock ? new Color(1f, 0.6f, 0.3f) : Fx.Magenta;
        Fx.Burst(e.pos, color, (int)(18 * size), 9f * size, 0.16f * size, 0.6f);
        Fx.Burst(e.pos, Color.white, (int)(6 * size), 4f * size, 0.22f * size, 0.35f);
        Sfx.Play("boom", Mathf.Clamp01(0.25f + size * 0.2f), Mathf.Clamp(1.5f - size * 0.25f, 0.6f, 1.5f));
        if (byPlayer)
        {
            score += e.points;
            kills++;
            Hub.Haptic(15);
        }
        if (e.kind == Kind.Node)
        {
            nodesAlive--;
            if (nodesAlive == 0)
            {
                if (bossShield != null) bossShield.gameObject.SetActive(false);
                Card("CORE EXPOSED");
            }
        }
        if (e.kind == Kind.Core)
        {
            stage = 3;
            collapseAt = clock;
            shake = 1.2f;
            foreach (Shot s in enemyShots) Recycle(s, enemyShotPool);
            enemyShots.Clear();
        }
        else if (e.tr != null) Destroy(e.tr.gameObject);
    }

    void HurtPlayer(float amount)
    {
        // The unattended demo flies badly; keep it alive so every sector gets shown.
        if (invulnerable > 0f || phase != Phase.Playing || stage == 3 || Hub.Demo) return;
        shield -= amount;
        invulnerable = 0.8f;
        flash = 1f;
        shake = Mathf.Max(shake, 0.7f);
        Sfx.Play("damage", 0.7f);
        Hub.Haptic(110);
        Fx.Burst(shipPos, Fx.Cyan, 24, 8f, 0.12f, 0.4f);
        if (shield > 0f) return;
        shield = 0f;
        Fx.Burst(shipPos, Fx.Amber, 80, 16f, 0.3f, 0.9f);
        Sfx.Play("boom", 1f, 0.7f);
        Finish(false);
    }

    void Finish(bool victory)
    {
        won = victory;
        if (victory) score += Mathf.RoundToInt(shield) * 30;
        phase = Phase.Results;
        resultsAt = Time.unscaledTime;
        charge = 0f;
        chargeOrb.localScale = Vector3.zero;
        lanceLine.enabled = false;
        ship.gameObject.SetActive(victory);
    }

    // ---- shots ----

    void Recycle(Shot shot, Stack<Transform> pool)
    {
        shot.tr.gameObject.SetActive(false);
        pool.Push(shot.tr);
    }

    void UpdateShots(float dt)
    {
        for (int i = bolts.Count - 1; i >= 0; i--)
        {
            Shot b = bolts[i];
            bool spent = false;
            if (b.target != null)
            {
                Vector3 toTarget = b.target.pos - b.pos;
                // Let go once the target is gone or the bolt has flown past it.
                if (b.target.dead || Vector3.Dot(toTarget, b.vel) <= 0f) b.target = null;
                else
                {
                    b.vel = Vector3.RotateTowards(b.vel, toTarget.normalized * BoltSpeed, HomingTurn * dt, 0f);
                    b.tr.rotation = Quaternion.LookRotation(b.vel);
                }
            }
            for (int sub = 0; sub < 2 && !spent; sub++)
            {
                b.pos += b.vel * (dt * 0.5f);
                foreach (Ent e in ents)
                {
                    if (e.dead) continue;
                    if (e.kind == Kind.Gate)
                    {
                        Vector3 d = b.pos - e.pos;
                        if (Mathf.Abs(d.x) > e.half.x + 0.2f || Mathf.Abs(d.y) > e.half.y + 0.2f || Mathf.Abs(d.z) > e.half.z + 1f) continue;
                        Fx.Burst(b.pos, Fx.Amber, 4, 4f, 0.08f, 0.2f);
                    }
                    else
                    {
                        if ((b.pos - e.pos).sqrMagnitude > (e.radius + 0.4f) * (e.radius + 0.4f)) continue;
                        Damage(e, 1f, b.pos);
                    }
                    spent = true;
                    break;
                }
            }
            b.life -= dt;
            b.tr.position = b.pos;
            if (spent || b.life <= 0f)
            {
                Recycle(b, boltPool);
                bolts.RemoveAt(i);
            }
        }

        for (int i = enemyShots.Count - 1; i >= 0; i--)
        {
            Shot s = enemyShots[i];
            s.pos += s.vel * dt;
            s.life -= dt;
            s.tr.position = s.pos;
            bool hit = (s.pos - shipPos).sqrMagnitude < 0.85f * 0.85f;
            if (hit) HurtPlayer(10f);
            if (hit || s.life <= 0f || s.pos.z < -14f)
            {
                Recycle(s, enemyShotPool);
                enemyShots.RemoveAt(i);
            }
        }
    }

    void EnemyFire(Vector3 from, Vector3 aimAt, float speed)
    {
        Transform tr = enemyShotPool.Count > 0 ? enemyShotPool.Pop()
                     : Fx.Prim(PrimitiveType.Sphere, "Plasma", transform, Vector3.zero, Vector3.one * 0.55f, enemyShotMaterial).transform;
        tr.gameObject.SetActive(true);
        enemyShots.Add(new Shot { tr = tr, pos = from, vel = (aimAt - from).normalized * speed, life = 9f });
    }

    // ---- enemies ----

    void Timeline(float dt)
    {
        if (stage < 0) { stage = 0; Card("SECTOR 1   DEBRIS"); }
        if (stage == 0 && clock >= TrenchStart)
        {
            stage = 1;
            trenchFront = 340f;
            Card("SECTOR 2   TRENCH");
        }
        if (stage == 1 && clock >= TrenchEnd - 4f && float.IsPositiveInfinity(trenchBack)) trenchBack = 340f;
        if (stage == 1 && clock >= BossAt)
        {
            stage = 2;
            SpawnBoss();
            Card("SECTOR 3   CORE");
        }
        if (stage == 3)
        {
            if (Random.value < dt * 14f)
                Fx.Burst(bossPos + Random.insideUnitSphere * 7f, Random.value < 0.5f ? Fx.Magenta : Fx.Amber, 40, 18f, 0.5f, 0.9f);
            if (Random.value < dt * 5f) Sfx.Play("boom", 0.7f, Random.Range(0.6f, 1.1f));
            shake = Mathf.Max(shake, 0.35f);
            if (clock - collapseAt > 1.4f && boss != null)
            {
                Fx.Burst(bossPos, Color.white, 220, 45f, 1.1f, 1.4f);
                Destroy(boss.gameObject);
                boss = null;
                flash = 0.6f;
            }
            if (clock - collapseAt > 3.4f) Finish(true);
            return;
        }
        scroll = Mathf.MoveTowards(scroll, stage == 2 ? 8f : CruiseSpeed, dt * 14f);

        rockTimer -= dt;
        if (stage == 0 && clock > 2.5f && clock < DebrisEnd - 1f && rockTimer <= 0f)
        {
            rockTimer = Mathf.Lerp(0.38f, 0.24f, clock / DebrisEnd);
            SpawnRock();
        }
        waveTimer -= dt;
        if (waveTimer <= 0f)
        {
            if (stage == 0 && clock > 7f) { SpawnWave(4 + (int)(clock / 20f)); waveTimer = 8.5f; }
            else if (stage == 1 && clock > TrenchStart + 10f && clock < TrenchEnd) { SpawnWave(3); waveTimer = 15f; }
            else if (stage == 2 && nodesAlive == 0 && core != null && !core.dead) { SpawnWave(3); waveTimer = 12f; }
        }
        // Stop before the trench's far end is spawned so nothing floats beyond it.
        if (stage == 1 && clock > TrenchStart + 6f && clock < TrenchEnd - 6f)
        {
            turretTimer -= dt;
            if (turretTimer <= 0f) { turretTimer = 1.5f; SpawnTurret(); }
            gateTimer -= dt;
            if (gateTimer <= 0f) { gateTimer = 8f; SpawnGate(); }
        }
    }

    Ent Add(Kind kind, Transform tr, Vector3 pos, float radius, float hp, int points, bool scrolls)
    {
        tr.position = pos;
        Ent e = new Ent { kind = kind, tr = tr, pos = pos, radius = radius, hp = hp, points = points, scrolls = scrolls,
                          fireAt = Random.Range(1f, 2.5f) };
        ents.Add(e);
        return e;
    }

    void SpawnRock()
    {
        float radius = Random.Range(0.9f, 3.2f);
        Transform tr = Fx.Prim(PrimitiveType.Sphere, "Rock", transform, Vector3.zero,
                               new Vector3(Random.Range(0.75f, 1.25f), Random.Range(0.7f, 1.2f), Random.Range(0.75f, 1.3f)) * radius * 2f,
                               rockMaterial).transform;
        tr.rotation = Random.rotation;
        Ent e = Add(Kind.Rock, tr, new Vector3(Random.Range(-11f, 11f), Random.Range(-6.5f, 6.5f), 240f),
                    radius, Mathf.Round(radius * 2.2f), 40, true);
        e.vel = new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(-1f, 1f), 0f);
        e.spin = Random.insideUnitSphere * 50f;
    }

    void SpawnWave(int count)
    {
        float cx = Random.Range(-3.5f, 3.5f), cy = Random.Range(-1.5f, 2f);
        for (int i = 0; i < count; i++)
        {
            Transform tr = new GameObject("Drone").transform;
            tr.SetParent(transform, false);
            Fx.MeshObject("Body", tr, Fx.Octa, enemyMaterial).transform.localScale = new Vector3(1.9f, 0.8f, 1.9f);
            Fx.Prim(PrimitiveType.Sphere, "Eye", tr, new Vector3(0f, 0f, -0.75f), Vector3.one * 0.42f, enemyEye);
            for (int side = -1; side <= 1; side += 2)
                Fx.Prim(PrimitiveType.Cube, "Fin", tr, new Vector3(side * 1.05f, 0f, 0.2f), new Vector3(0.9f, 0.05f, 0.9f), enemyMaterial)
                  .transform.localRotation = Quaternion.Euler(0f, 0f, side * 30f);
            Ent e = Add(Kind.Drone, tr, new Vector3(cx + (i - count * 0.5f) * 2.5f, cy, 230f + i * 9f), 0.95f, 2f, 150, false);
            e.a = i * 1.3f;
            e.holdZ = 30f + i * 6f;
            e.half = new Vector3(cx, cy, 0f);   // hover centre
        }
    }

    void SpawnTurret()
    {
        int side = Random.Range(0, 3);
        Vector3 pos = side == 0 ? new Vector3(-9.4f, Random.Range(-3.5f, 3.5f), 280f)
                    : side == 1 ? new Vector3(9.4f, Random.Range(-3.5f, 3.5f), 280f)
                    : new Vector3(Random.Range(-6f, 6f), -5.9f, 280f);
        Transform tr = new GameObject("Turret").transform;
        tr.SetParent(transform, false);
        Fx.Prim(PrimitiveType.Cube, "Base", tr, Vector3.zero, Vector3.one * 1.5f, enemyMaterial).transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
        Fx.Prim(PrimitiveType.Sphere, "Eye", tr, new Vector3(0f, 0f, -0.7f), Vector3.one * 0.7f, enemyEye);
        Add(Kind.Turret, tr, pos, 1.15f, 3f, 200, true);
    }

    void SpawnGate()
    {
        // Blocks part of the trench cross-section (x -10..10, y -6..7); fly through the opening.
        int type = Random.Range(0, 6);
        Vector3[] centers, halves;
        if (type == 0) { centers = new[] { new Vector3(-5.5f, 0.5f, 0f) }; halves = new[] { new Vector3(4.5f, 6.5f, 1f) }; }
        else if (type == 1) { centers = new[] { new Vector3(5.5f, 0.5f, 0f) }; halves = new[] { new Vector3(4.5f, 6.5f, 1f) }; }
        else if (type == 2) { centers = new[] { new Vector3(0f, 3.75f, 0f) }; halves = new[] { new Vector3(10f, 3.25f, 1f) }; }
        else if (type == 3) { centers = new[] { new Vector3(0f, -3.25f, 0f) }; halves = new[] { new Vector3(10f, 2.75f, 1f) }; }
        else if (type == 4) { centers = new[] { new Vector3(0f, 0.5f, 0f) }; halves = new[] { new Vector3(3f, 6.5f, 1f) }; }
        else
        {
            centers = new[] { new Vector3(0f, 4.5f, 0f), new Vector3(0f, -4f, 0f) };
            halves = new[] { new Vector3(10f, 2.5f, 1f), new Vector3(10f, 2f, 1f) };
        }
        for (int i = 0; i < centers.Length; i++)
        {
            Transform tr = Fx.Prim(PrimitiveType.Cube, "Bulkhead", transform, Vector3.zero, halves[i] * 2f, gateMaterial).transform;
            Ent e = Add(Kind.Gate, tr, centers[i] + Vector3.forward * 330f, 0f, 1f, 0, true);
            e.half = halves[i];
        }
    }

    void UpdateEnts(float dt)
    {
        for (int i = ents.Count - 1; i >= 0; i--)
        {
            Ent e = ents[i];
            if (e.dead) { ents.RemoveAt(i); continue; }
            e.age += dt;
            if (e.scrolls) e.pos += (e.vel + Vector3.back * scroll) * dt;

            if (e.kind == Kind.Rock) e.tr.Rotate(e.spin * dt, Space.World);
            else if (e.kind == Kind.Drone)
            {
                bool arrived = e.pos.z <= e.holdZ + 0.5f;
                if (!arrived) e.pos.z -= 75f * dt;
                else e.fireAt -= dt;
                float hover = Mathf.Max(0f, e.age - (230f - e.holdZ) / 75f);
                if (hover > 7.5f) e.pos.z -= 60f * dt;     // give up and fly past
                Vector3 goal = new Vector3(e.half.x + Mathf.Sin(e.age * 1.3f + e.a) * 4f,
                                           e.half.y + Mathf.Cos(e.age * 1.7f + e.a * 2f) * 2f, e.pos.z);
                Vector3 before = e.pos;
                e.pos = Vector3.Lerp(e.pos, goal, 1f - Mathf.Exp(-3f * dt));
                e.vel = (e.pos - before) / Mathf.Max(dt, 0.0001f);
                e.tr.rotation = Quaternion.Euler(0f, 0f, -e.vel.x * 5f);
                if (arrived && hover < 7.5f && e.fireAt <= 0f)
                {
                    e.fireAt = Random.Range(1.8f, 2.8f);
                    EnemyFire(e.pos, shipPos, EnemyShotSpeed);
                }
            }
            else if (e.kind == Kind.Turret)
            {
                e.fireAt -= dt;
                if (e.pos.z > 25f && e.pos.z < 130f && e.fireAt <= 0f)
                {
                    e.fireAt = 1.8f;
                    EnemyFire(e.pos, shipPos, EnemyShotSpeed + scroll * 0.5f);
                }
            }
            if (e.tr != null) e.tr.position = e.pos;

            // Collision with the ship (which sits on the z = 0 plane).
            if (e.kind == Kind.Gate)
            {
                Vector3 d = shipPos - e.pos;
                if (Mathf.Abs(d.z) < e.half.z + 0.7f && Mathf.Abs(d.x) < e.half.x + 0.5f && Mathf.Abs(d.y) < e.half.y + 0.3f)
                {
                    HurtPlayer(28f);
                    Fx.Burst(shipPos, Fx.Amber, 40, 12f, 0.2f, 0.5f);
                    e.dead = true;
                    Destroy(e.tr.gameObject);
                }
            }
            else if (e.kind != Kind.Core && (e.pos - shipPos).sqrMagnitude < (e.radius + 0.6f) * (e.radius + 0.6f))
            {
                HurtPlayer(18f);
                if (e.kind != Kind.Node) Kill(e, false);
            }
            if (!e.dead && e.kind != Kind.Core && e.kind != Kind.Node && e.pos.z < -16f)
            {
                e.dead = true;
                Destroy(e.tr.gameObject);
            }
        }
    }

    void UpdateTrench(float dt)
    {
        if (float.IsPositiveInfinity(trenchFront)) return;
        trenchFront -= scroll * dt;
        if (!float.IsPositiveInfinity(trenchBack)) trenchBack -= scroll * dt;
        float span = TrenchPiece * TrenchPieces;
        for (int i = 0; i < TrenchPieces; i++)
        {
            float z = trenchFront + i * TrenchPiece;
            if (z < -110f) z += span * Mathf.Ceil((-110f - z) / span);
            bool visible = z >= trenchFront - 1f && z + TrenchPiece <= trenchBack + 1f && z < 380f;
            trench[i].gameObject.SetActive(visible);
            trench[i].localPosition = new Vector3(0f, 0f, z);
        }
    }

    // ---- boss ----

    void SpawnBoss()
    {
        bossPos = new Vector3(0f, 0f, 440f);
        boss = new GameObject("Hive core").transform;
        boss.SetParent(transform, false);
        Fx.Prim(PrimitiveType.Sphere, "Shell", boss, Vector3.zero, Vector3.one * 7.2f, Fx.Lit(Fx.EnemyHull, Fx.Red * 1.6f, 0.9f, 1.8f));
        Fx.Prim(PrimitiveType.Sphere, "Eye", boss, new Vector3(0f, 0f, -2.6f), Vector3.one * 3.2f, Fx.Glow(Fx.Red, 2.6f, 1f));
        Fx.Halo("Glow", boss, new Vector3(0f, 0f, -4f), 16f, Fx.Red * 0.7f);
        bossRing = Fx.MeshObject("Ring", boss, Fx.Torus(7.5f, 0.35f, 56, 8), enemyMaterial).transform;
        Fx.MeshObject("Ring 2", bossRing, Fx.Torus(9.5f, 0.2f, 56, 6), Fx.Glow(Fx.Magenta, 1.4f)).transform.localRotation = Quaternion.Euler(70f, 0f, 0f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 60f * Mathf.Deg2Rad;
            Fx.Prim(PrimitiveType.Cube, "Spire", boss, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0.3f) * 5.2f, new Vector3(0.7f, 5f, 0.7f), enemyMaterial)
              .transform.localRotation = Quaternion.Euler(0f, 0f, i * 60f - 90f);
        }
        bossShield = Fx.Prim(PrimitiveType.Sphere, "Shield", boss, Vector3.zero, Vector3.one * 10f,
                             Fx.Additive(Fx.Magenta * 0.22f)).transform;
        boss.localScale = Vector3.one * 1.4f;
        core = Add(Kind.Core, boss, bossPos, 5.2f, CoreHp, 5000, false);
        nodesAlive = 4;
        for (int i = 0; i < 4; i++)
        {
            Transform node = Fx.MeshObject("Shield node", transform, Fx.Octa, nodeMaterial).transform;
            node.localScale = Vector3.one * 2.4f;
            Fx.MeshObject("Core", node, Fx.Octa, Fx.Glow(Color.white, 2.5f)).transform.localScale = Vector3.one * 0.4f;
            Ent e = Add(Kind.Node, node, bossPos, 1.35f, 12f, 800, false);
            e.a = i * Mathf.PI * 0.5f;
        }
        tripleTimer = 3f;
        wallTimer = 7f;
        waveTimer = 6f;
    }

    void UpdateBoss(float dt)
    {
        if (stage != 2 || core == null || core.dead) return;
        bossPos.z = Mathf.MoveTowards(bossPos.z, BossHoldZ, 60f * dt);
        bool arrived = bossPos.z <= BossHoldZ + 0.01f;
        core.pos = bossPos;
        boss.position = bossPos;
        bossRing.Rotate(0f, 0f, 30f * dt, Space.Self);
        if (bossShield != null) bossShield.localScale = Vector3.one * (10f + Mathf.Sin(Time.time * 5f) * 0.25f);
        foreach (Ent e in ents)
        {
            if (e.kind != Kind.Node || e.dead) continue;
            float angle = clock * 0.7f + e.a;
            e.pos = bossPos + new Vector3(Mathf.Cos(angle) * 7.6f, Mathf.Sin(angle) * 4.2f, -8f);
            e.tr.position = e.pos;
            e.tr.Rotate(60f * dt, 90f * dt, 0f, Space.Self);
        }
        if (!arrived) return;
        bool exposed = nodesAlive == 0;
        tripleTimer -= dt;
        if (tripleTimer <= 0f)
        {
            tripleTimer = exposed ? 1.3f : 2.1f;
            Vector3 from = bossPos + Vector3.back * 6f;
            for (int k = -1; k <= 1; k++) EnemyFire(from, shipPos + new Vector3(k * 2.4f, 0f, 0f), EnemyShotSpeed);
            Sfx.Play("laser", 0.25f, 0.5f);
        }
        wallTimer -= dt;
        if (wallTimer <= 0f)
        {
            // A row of plasma with one gap: slide to the gap, or climb/dive past the row.
            wallTimer = exposed ? 4.5f : 6.5f;
            int gap = Random.Range(0, 6);
            Vector3 from = bossPos + Vector3.back * 6f;
            for (int k = 0; k < 7; k++)
            {
                if (k == gap || k == gap + 1) continue;
                EnemyFire(from, new Vector3(-7.5f + k * 2.5f, shipPos.y, 0f), EnemyShotSpeed * 0.9f);
            }
            Sfx.Play("lance", 0.3f, 1.6f);
        }
    }

    // ---- HUD ----

    public override void Hud()
    {
        float w = Ui.W;
        if (phase == Phase.Ready)
        {
            Gate.Draw();
            return;
        }
        if (flash > 0f) Ui.Box(0f, 0f, w, Ui.H, new Color(1f, 0.15f, 0.1f, flash * 0.3f));
        if (phase == Phase.Results)
        {
            DrawResults();
            return;
        }

        Tag(stage <= 0 ? "SECTOR 1   DEBRIS" : stage == 1 ? "SECTOR 2   TRENCH" : "SECTOR 3   CORE");
        Ui.Num(0f, 30f, w, 80f, score.ToString("N0"), 68f, Color.white, TextAnchor.UpperCenter, true);

        Ui.Meter(60f, Ui.H - 110f, 380f, "SHIELD", shield / 100f, shield > 30f ? Fx.Cyan : Fx.Red, Mathf.RoundToInt(shield).ToString());
        // Lance charge: a ring that closes while the pad is held.
        float cx = w * 0.5f, cy = Ui.H - 120f;
        Ui.Ring(cx, cy, 54f, 2f, Ui.Alpha(Color.white, 0.2f));
        Ui.Arc(cx, cy, 54f, 9f, 0f, charge, charge >= 1f ? Color.white : Fx.Amber);
        Ui.Num(cx - 100f, cy - 15f, 200f, 30f, "LANCE", 18f, charge >= 1f ? Color.white : Ui.Alpha(Fx.Amber, 0.8f), TextAnchor.MiddleCenter, true);

        if (stage == 2 && core != null && !core.dead)
        {
            bool exposed = nodesAlive == 0;
            Color c = exposed ? Fx.Red : Fx.Magenta;
            Ui.Meter(w - 460f, Ui.H - 110f, 400f, exposed ? "CORE" : "NODES", exposed ? core.hp / CoreHp : nodesAlive / 4f, c,
                     exposed ? null : nodesAlive + " / 4");
        }
        float age = Time.unscaledTime - cardAt;
        if (age < 3f)
        {
            float a = Mathf.Clamp01(Mathf.Min(age * 3f, 3f - age));
            Ui.Num(0f, 300f, w, 80f, card, 60f, Ui.Alpha(Color.white, a), TextAnchor.MiddleCenter, true);
            Ui.Box(w * 0.5f - 240f * a, 390f, 480f * a, 3f, Ui.Alpha(Fx.Amber, a));
        }
    }

    void DrawResults()
    {
        string rank = !won ? "-" : score >= 16000 ? "S" : score >= 13000 ? "A" : score >= 10500 ? "B" : "C";
        Results(won, won ? "HIVE DOWN" : "SHIP LOST", rank, score.ToString("N0"),
                new[] { "KILLS", "SHIELD", "SECTOR" },
                new[] { kills.ToString(), Mathf.RoundToInt(shield) + "%", Mathf.Clamp(stage + 1, 1, 3) + " / 3" },
                false, Time.unscaledTime - resultsAt);
    }
}
