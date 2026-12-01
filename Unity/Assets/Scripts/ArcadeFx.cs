using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Shared look: materials, procedural meshes, particles and atmosphere.</summary>
public static class Fx
{
    public static readonly Color Cyan = new Color(0.1f, 0.9f, 1f);
    public static readonly Color Magenta = new Color(1f, 0.16f, 0.72f);
    public static readonly Color Amber = new Color(1f, 0.68f, 0.16f);
    public static readonly Color Red = new Color(1f, 0.2f, 0.16f);
    public static readonly Color Ice = new Color(0.78f, 0.92f, 1f);
    public static readonly Color Hull = new Color(0.16f, 0.19f, 0.25f);
    public static readonly Color EnemyHull = new Color(0.07f, 0.05f, 0.09f);

    static Shader unlit, lit, additive, grid, sky;
    static Texture2D dot;
    static Mesh octa, quad;
    static ParticleSystem sparks;
    static Material skyMaterial;

    public static void Init(Transform host)
    {
        unlit = Load("ArcadeUnlit");
        lit = Load("ArcadeLit");
        additive = Load("ArcadeAdditive");
        grid = Load("ArcadeGrid");
        sky = Load("ArcadeSky");
        sparks = MakeParticles(host, "Fx sparks", 6000, false);
        Atmosphere(new Vector3(0.4f, 0.8f, -0.45f), Color.white, new Color(0.2f, 0.24f, 0.32f),
                   new Color(0.01f, 0.015f, 0.03f), 0f);
    }

    static Shader Load(string name)
    {
        Shader shader = Resources.Load<Shader>("ArcadeShaders/" + name);
        if (shader == null)
        {
            Debug.LogError("Missing shader Resources/ArcadeShaders/" + name);
            shader = Shader.Find("Sprites/Default");
        }
        return shader;
    }

    /// <summary>Global key light, ambient and distance fog used by every Arcade shader.</summary>
    public static void Atmosphere(Vector3 towardLight, Color light, Color ambient, Color fog, float fogDensity)
    {
        Shader.SetGlobalVector("_ArcLightDir", towardLight.normalized);
        Shader.SetGlobalColor("_ArcLightColor", light);
        Shader.SetGlobalColor("_ArcAmbient", ambient);
        Shader.SetGlobalColor("_ArcFogColor", fog);
        Shader.SetGlobalFloat("_ArcFogDensity", fogDensity);
    }

    public static void Sky(Color nebulaA, Color nebulaB, float stars, float nebula)
    {
        if (skyMaterial == null) skyMaterial = new Material(sky);
        skyMaterial.SetColor("_TintA", nebulaA);
        skyMaterial.SetColor("_TintB", nebulaB);
        skyMaterial.SetFloat("_Stars", stars);
        skyMaterial.SetFloat("_Nebula", nebula);
        RenderSettings.skybox = skyMaterial;
    }

    // ---- materials ----

    public static Material Glow(Color color, float intensity = 2f, float rim = 0f)
    {
        Material m = new Material(unlit);
        m.SetColor("_Color", color * intensity);
        m.SetColor("_RimColor", Color.white);
        m.SetFloat("_Rim", rim);
        return m;
    }

    public static Material Lit(Color color, Color rim, float spec = 0.4f, float rimPower = 3f)
    {
        Material m = new Material(lit);
        m.SetColor("_Color", color);
        m.SetColor("_RimColor", rim);
        m.SetFloat("_Spec", spec);
        m.SetFloat("_RimPower", rimPower);
        return m;
    }

    public static Material Additive(Color color, Texture texture = null)
    {
        Material m = new Material(additive);
        m.SetColor("_Color", color);
        if (texture != null) m.mainTexture = texture;
        return m;
    }

    public static Material Grid(Color baseColor, Color lineColor, float cellsPerUnit, float width,
                                bool useUv = false, bool additiveBlend = false)
    {
        Material m = new Material(grid);
        m.SetColor("_Color", baseColor);
        m.SetColor("_LineColor", lineColor);
        m.SetFloat("_Scale", cellsPerUnit);
        m.SetFloat("_Width", width);
        m.SetFloat("_UseUV", useUv ? 1f : 0f);
        if (additiveBlend)
        {
            m.SetFloat("_SrcBlend", (float)BlendMode.One);
            m.SetFloat("_DstBlend", (float)BlendMode.One);
            m.SetFloat("_ZWrite", 0f);
            m.renderQueue = 3000;
        }
        return m;
    }

    /// <summary>Exempts far-away scenery (planets, suns) from distance fog.</summary>
    public static Material NoFog(Material material)
    {
        material.SetFloat("_FogScale", 0f);
        return material;
    }

    /// <summary>Soft round sprite for particles and halos.</summary>
    public static Texture2D Dot
    {
        get
        {
            if (dot != null) return dot;
            const int size = 64;
            dot = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size, size) * 0.5f) / (size * 0.5f);
                float a = Mathf.Clamp01(1f - d);
                byte v = (byte)(a * a * 255f);
                pixels[y * size + x] = new Color32(v, v, v, 255);
            }
            dot.SetPixels32(pixels);
            dot.Apply();
            return dot;
        }
    }

    // ---- objects ----

    public static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPosition,
                                  Vector3 localScale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Collider collider = go.GetComponent<Collider>();
        if (collider != null) Object.Destroy(collider);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = localScale;
        Plain(go.GetComponent<Renderer>()).sharedMaterial = material;
        return go;
    }

    public static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material material)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        Plain(go.AddComponent<MeshRenderer>()).sharedMaterial = material;
        return go;
    }

    /// <summary>Camera-facing additive glow sprite.</summary>
    public static GameObject Halo(string name, Transform parent, Vector3 localPosition, float size, Color color)
    {
        GameObject go = MeshObject(name, parent, Quad, Additive(color, Dot));
        go.transform.localPosition = localPosition;
        go.transform.localScale = Vector3.one * size;
        go.AddComponent<ArcadeBillboard>();
        return go;
    }

    public static TrailRenderer Trail(Transform parent, Vector3 localPosition, Color color, float time, float width)
    {
        GameObject go = new GameObject("Trail");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        TrailRenderer trail = go.AddComponent<TrailRenderer>();
        trail.time = time;
        trail.minVertexDistance = 0.03f;
        trail.startWidth = width;
        trail.endWidth = 0f;
        trail.sharedMaterial = Additive(Color.white);
        trail.startColor = new Color(color.r, color.g, color.b, 0.8f);
        trail.endColor = new Color(color.r, color.g, color.b, 0f);
        Plain(trail);
        return trail;
    }

    public static LineRenderer Line(Transform parent, string name, Color color, float width)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = line.endWidth = width;
        line.sharedMaterial = Additive(Color.white);
        line.startColor = line.endColor = color;
        Plain(line);
        return line;
    }

    static Renderer Plain(Renderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return renderer;
    }

    // ---- meshes ----

    public static Mesh Quad
    {
        get
        {
            if (quad != null) return quad;
            quad = new Mesh { name = "Quad" };
            quad.vertices = new[] { new Vector3(-.5f, -.5f), new Vector3(.5f, -.5f), new Vector3(.5f, .5f), new Vector3(-.5f, .5f) };
            quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            quad.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            return quad;
        }
    }

    /// <summary>Flat-shaded octahedron, radius 0.5.</summary>
    public static Mesh Octa
    {
        get
        {
            if (octa != null) return octa;
            Vector3[] p = { Vector3.up, Vector3.right, Vector3.forward, Vector3.left, Vector3.back, Vector3.down };
            int[,] faces = { {0,1,2}, {0,2,3}, {0,3,4}, {0,4,1}, {5,2,1}, {5,3,2}, {5,4,3}, {5,1,4} };
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            for (int f = 0; f < 8; f++)
            {
                Vector3 a = p[faces[f, 0]] * 0.5f, b = p[faces[f, 1]] * 0.5f, c = p[faces[f, 2]] * 0.5f;
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                // Wind every face so its normal points away from the centre.
                if (Vector3.Dot(n, a + b + c) < 0f) { Vector3 t = b; b = c; c = t; n = -n; }
                int start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c);
                normals.Add(n); normals.Add(n); normals.Add(n);
                triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            }
            octa = new Mesh { name = "Octa" };
            octa.SetVertices(vertices);
            octa.SetNormals(normals);
            octa.SetTriangles(triangles, 0);
            return octa;
        }
    }

    /// <summary>Ring in the local XY plane.</summary>
    public static Mesh Torus(float radius, float tube, int segments = 48, int sides = 8)
    {
        var vertices = new Vector3[segments * sides];
        var normals = new Vector3[segments * sides];
        var triangles = new int[segments * sides * 6];
        for (int s = 0; s < segments; s++)
        {
            float a = s * Mathf.PI * 2f / segments;
            Vector3 centre = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            for (int k = 0; k < sides; k++)
            {
                float b = k * Mathf.PI * 2f / sides;
                Vector3 n = centre * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                vertices[s * sides + k] = centre * radius + n * tube;
                normals[s * sides + k] = n;
                int s2 = (s + 1) % segments, k2 = (k + 1) % sides;
                int t = (s * sides + k) * 6;
                triangles[t] = s * sides + k; triangles[t + 1] = s2 * sides + k; triangles[t + 2] = s * sides + k2;
                triangles[t + 3] = s * sides + k2; triangles[t + 4] = s2 * sides + k; triangles[t + 5] = s2 * sides + k2;
            }
        }
        Mesh mesh = new Mesh { name = "Torus" };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        return mesh;
    }

    // ---- particles ----

    public static ParticleSystem MakeParticles(Transform parent, string name, int max, bool stretched)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        ParticleSystem system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = max;
        main.startSpeed = 0f;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;
        ParticleSystem.ColorOverLifetimeModule fade = system.colorOverLifetime;
        fade.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        fade.color = new ParticleSystem.MinMaxGradient(gradient);
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = Additive(Color.white * 1.6f, Dot);
        if (stretched)
        {
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.035f;
            renderer.lengthScale = 1f;
        }
        Plain(renderer);
        system.Play();
        return system;
    }

    public static void Emit(ParticleSystem system, Vector3 position, Vector3 velocity, Color color, float size, float life)
    {
        var p = new ParticleSystem.EmitParams
        {
            position = position, velocity = velocity, startColor = color, startSize = size, startLifetime = life,
        };
        system.Emit(p, 1);
    }

    public static void Burst(Vector3 position, Color color, int count, float speed, float size = 0.12f,
                             float life = 0.5f, Vector3 drift = default)
    {
        for (int i = 0; i < count; i++)
        {
            Emit(sparks, position, Random.onUnitSphere * (speed * Random.Range(0.25f, 1f)) + drift,
                 color, size * Random.Range(0.5f, 1.4f), life * Random.Range(0.5f, 1.2f));
        }
    }

    public static void ClearParticles()
    {
        if (sparks != null) sparks.Clear();
    }
}

/// <summary>
/// Immediate-mode HUD drawing on a virtual 1080-pixel-tall canvas. Two typefaces: a condensed
/// display face for Latin words and numbers, and a Japanese body face. Shapes (rings, arcs,
/// lines) are vector-drawn so the HUD can speak in gauges instead of sentences.
/// </summary>
public static class Ui
{
    static GUIStyle body, display;
    static Material shape;
    static float scale = 1f;

    public const float H = 1080f;
    public static float W { get { return H * Screen.width / Mathf.Max(1, Screen.height); } }
    public static readonly Color Dim = new Color(0.62f, 0.7f, 0.8f);

    public static void Begin()
    {
        scale = Screen.height / H;
        if (body != null) return;
        Font jp = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "Segoe UI", "Arial" }, 32);
        Font latin = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI", "Arial" }, 32);
        body = new GUIStyle { font = jp, wordWrap = false, richText = true, clipping = TextClipping.Overflow };
        display = new GUIStyle(body) { font = latin };
        Shader shader = Resources.Load<Shader>("ArcadeShaders/ArcadeUi");
        if (shader != null && shader.isSupported) shape = new Material(shader);
    }

    static Rect R(float x, float y, float w, float h)
    {
        return new Rect(x * scale, y * scale, w * scale, h * scale);
    }

    static void Draw(GUIStyle style, float x, float y, float w, float h, string text, float size, Color color,
                     TextAnchor anchor, bool bold)
    {
        style.fontSize = Mathf.Max(8, Mathf.RoundToInt(size * scale));
        style.alignment = anchor;
        style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        float offset = Mathf.Clamp(size * 0.04f, 1f, 3f);
        style.normal.textColor = new Color(0f, 0f, 0f, color.a * 0.6f);
        GUI.Label(R(x + offset, y + offset, w, h), text, style);
        style.normal.textColor = color;
        GUI.Label(R(x, y, w, h), text, style);
    }

    /// <summary>Japanese text (labels, one-word captions).</summary>
    public static void Text(float x, float y, float w, float h, string text, float size, Color color,
                            TextAnchor anchor = TextAnchor.UpperLeft, bool bold = false)
    {
        Draw(body, x, y, w, h, text, size, color, anchor, bold);
    }

    /// <summary>Latin words and numbers in the display face.</summary>
    public static void Num(float x, float y, float w, float h, string text, float size, Color color,
                           TextAnchor anchor = TextAnchor.UpperLeft, bool bold = false)
    {
        Draw(display, x, y, w, h, text, size, color, anchor, bold);
    }

    public static float Measure(string text, float size, bool latin = true)
    {
        GUIStyle style = latin ? display : body;
        style.fontSize = Mathf.Max(8, Mathf.RoundToInt(size * scale));
        style.fontStyle = FontStyle.Normal;
        return style.CalcSize(new GUIContent(text)).x / scale;
    }

    public static void Box(float x, float y, float w, float h, Color color)
    {
        Color old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(R(x, y, w, h), Texture2D.whiteTexture);
        GUI.color = old;
    }

    public static void Frame(float x, float y, float w, float h, Color color, float t = 2f)
    {
        Box(x, y, w, t, color);
        Box(x, y + h - t, w, t, color);
        Box(x, y, t, h, color);
        Box(x + w - t, y, t, h, color);
    }

    /// <summary>Dark translucent panel with corner ticks in the accent colour.</summary>
    public static void Panel(float x, float y, float w, float h, Color accent, float glow = 0.35f)
    {
        Box(x, y, w, h, new Color(0.008f, 0.014f, 0.03f, 0.72f));
        Frame(x, y, w, h, Alpha(accent, glow * 0.6f), 1.5f);
        const float c = 18f, t = 3f;
        Box(x, y, c, t, accent); Box(x, y, t, c, accent);
        Box(x + w - c, y, c, t, accent); Box(x + w - t, y, t, c, accent);
        Box(x, y + h - t, c, t, accent); Box(x, y + h - c, t, c, accent);
        Box(x + w - c, y + h - t, c, t, accent); Box(x + w - t, y + h - c, t, c, accent);
    }

    /// <summary>Thin segmented meter with a small caption above it.</summary>
    public static void Meter(float x, float y, float w, string label, float fraction, Color color, string value = null)
    {
        fraction = Mathf.Clamp01(fraction);
        Num(x, y, w, 26f, label, 20f, Alpha(color, 0.85f));
        if (value != null) Num(x, y, w, 26f, value, 20f, Color.white, TextAnchor.UpperRight);
        const int segments = 24;
        float gap = 3f, sw = (w - gap * (segments - 1)) / segments;
        for (int i = 0; i < segments; i++)
        {
            float fill = Mathf.Clamp01(fraction * segments - i);
            Box(x + i * (sw + gap), y + 32f, sw, 10f, new Color(1f, 1f, 1f, 0.08f));
            if (fill > 0f) Box(x + i * (sw + gap), y + 32f, sw * fill, 10f, color);
        }
    }

    /// <summary>Hairline progress track with a bright head.</summary>
    public static void Track(float x, float y, float w, float fraction, Color color)
    {
        fraction = Mathf.Clamp01(fraction);
        Box(x, y, w, 2f, new Color(1f, 1f, 1f, 0.16f));
        Box(x, y - 1f, w * fraction, 4f, color);
        Disc(x + w * fraction, y + 1f, 7f, Color.white);
    }

    public static void Bar(float x, float y, float w, float h, float fraction, Color color)
    {
        Box(x, y, w, h, new Color(0f, 0f, 0f, 0.55f));
        Box(x + 2f, y + 2f, (w - 4f) * Mathf.Clamp01(fraction), h - 4f, color);
    }

    public static void Image(float x, float y, float w, float h, Texture texture)
    {
        GUI.DrawTexture(R(x, y, w, h), texture, ScaleMode.ScaleToFit);
    }

    /// <summary>Ring segment around (cx, cy), clockwise from 12 o'clock; from/to are in turns.</summary>
    public static void Arc(float cx, float cy, float radius, float thickness, float from, float to, Color color)
    {
        if (shape == null || to <= from || radius <= 0f) return;
        shape.SetColor("_Color", color);
        shape.SetFloat("_Inner", thickness <= 0f ? 0f : Mathf.Clamp01(1f - thickness / radius));
        shape.SetFloat("_From", from);
        shape.SetFloat("_To", to);
        Graphics.DrawTexture(R(cx - radius, cy - radius, radius * 2f, radius * 2f), Texture2D.whiteTexture, shape);
    }

    public static void Ring(float cx, float cy, float radius, float thickness, Color color)
    {
        Arc(cx, cy, radius, thickness, 0f, 1f, color);
    }

    public static void Disc(float cx, float cy, float radius, Color color)
    {
        Arc(cx, cy, radius, 0f, 0f, 1f, color);
    }

    public static void Line(float x1, float y1, float x2, float y2, float width, Color color)
    {
        Vector2 a = new Vector2(x1, y1) * scale, b = new Vector2(x2, y2) * scale;
        float length = (b - a).magnitude;
        if (length < 0.01f) return;
        Matrix4x4 matrix = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
        Color old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(new Rect(a.x, a.y - width * scale * 0.5f, length, width * scale), Texture2D.whiteTexture);
        GUI.color = old;
        GUI.matrix = matrix;
    }

    /// <summary>Key cap plus caption, e.g. [TAP] MENU. Returns the width used.</summary>
    public static float Chip(float x, float y, string key, string label, Color color, float alpha = 1f)
    {
        float kw = Measure(key, 20f) + 22f;
        Frame(x, y, kw, 34f, Alpha(color, 0.9f * alpha), 1.5f);
        Num(x, y, kw, 34f, key, 20f, Alpha(color, alpha), TextAnchor.MiddleCenter, true);
        float lw = string.IsNullOrEmpty(label) ? 0f : Measure(label, 22f) + 14f;
        if (lw > 0f) Num(x + kw + 12f, y, lw, 34f, label, 22f, Alpha(Color.white, 0.85f * alpha), TextAnchor.MiddleLeft);
        return kw + 12f + lw;
    }

    public static float ChipWidth(string key, string label)
    {
        return Measure(key, 20f) + 22f + 12f + (string.IsNullOrEmpty(label) ? 0f : Measure(label, 22f) + 14f);
    }

    /// <summary>A centred row of chips: pairs of (key, label).</summary>
    public static void Chips(float y, Color color, float alpha, params string[] pairs)
    {
        float total = 0f, gap = 40f;
        for (int i = 0; i + 1 < pairs.Length; i += 2) total += ChipWidth(pairs[i], pairs[i + 1]) + gap;
        float x = (W - total + gap) * 0.5f;
        for (int i = 0; i + 1 < pairs.Length; i += 2) x += Chip(x, y, pairs[i], pairs[i + 1], color, alpha) + gap;
    }

    /// <summary>
    /// Pictogram of a phone in one of the three holds, seen from the player:
    /// 0 portrait upright, 1 lying flat (drawn in perspective), 2 landscape upright.
    /// </summary>
    public static void PhoneIcon(float cx, float cy, float size, int hold, Color color, float width = 3f)
    {
        Vector2[] p;
        Vector2 top;
        if (hold == 1)
        {
            float w = size * 0.42f, d = size * 0.3f, skew = size * 0.12f;
            p = new[] { new Vector2(-w + skew, -d), new Vector2(w - skew, -d), new Vector2(w, d), new Vector2(-w, d) };
            top = new Vector2(0f, -d + 9f);
        }
        else
        {
            float hw = hold == 2 ? size * 0.5f : size * 0.26f, hh = hold == 2 ? size * 0.26f : size * 0.5f;
            p = new[] { new Vector2(-hw, -hh), new Vector2(hw, -hh), new Vector2(hw, hh), new Vector2(-hw, hh) };
            top = hold == 2 ? new Vector2(-hw + 10f, 0f) : new Vector2(0f, -hh + 10f);
        }
        for (int i = 0; i < 4; i++)
            Line(cx + p[i].x, cy + p[i].y, cx + p[(i + 1) % 4].x, cy + p[(i + 1) % 4].y, width, color);
        // A dot marks the top edge so the direction of the hold reads.
        Disc(cx + top.x, cy + top.y, width * 1.3f, color);
    }

    /// <summary>Projects a world point to canvas coordinates; false when behind the camera.</summary>
    public static bool FromWorld(Camera camera, Vector3 world, out Vector2 canvas)
    {
        Vector3 p = camera.WorldToScreenPoint(world);
        canvas = new Vector2(p.x / scale, (Screen.height - p.y) / scale);
        return p.z > 0f;
    }

    public static Color Alpha(Color color, float a)
    {
        return new Color(color.r, color.g, color.b, a);
    }
}

/// <summary>Procedurally synthesized one-shot sound effects.</summary>
public static class Sfx
{
    const int Rate = 44100;
    delegate float Generator(float t, float u);
    static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
    static AudioSource[] pool;
    static int next;

    public static void Init(GameObject host)
    {
        pool = new AudioSource[12];
        for (int i = 0; i < pool.Length; i++)
        {
            pool[i] = host.AddComponent<AudioSource>();
            pool[i].playOnAwake = false;
            pool[i].spatialBlend = 0f;
        }
        float ph = 0f, lp = 0f;
        Add("laser", 0.16f, (t, u) =>
        {
            ph += Mathf.Lerp(1900f, 260f, Mathf.Sqrt(u)) / Rate;
            return (Square(ph) * 0.4f + Mathf.Sin(ph * 6.2832f) * 0.6f) * (1f - u) * (1f - u) * 0.5f;
        });
        ph = 0f;
        Add("lance", 0.75f, (t, u) =>
        {
            ph += Mathf.Lerp(420f, 48f, Mathf.Sqrt(u)) / Rate;
            lp += (Noise() - lp) * Mathf.Lerp(0.6f, 0.05f, u);
            return (Saw(ph) * 0.5f + lp * 0.9f) * Mathf.Exp(-u * 3.2f) * 0.9f;
        });
        ph = 0f;
        Add("hit", 0.1f, (t, u) =>
        {
            ph += 520f / Rate;
            return (Noise() * 0.6f + Square(ph) * 0.3f) * (1f - u) * (1f - u) * 0.6f;
        });
        ph = 0f; lp = 0f;
        Add("boom", 0.9f, (t, u) =>
        {
            ph += Mathf.Lerp(95f, 32f, u) / Rate;
            lp += (Noise() - lp) * Mathf.Lerp(0.5f, 0.02f, Mathf.Sqrt(u));
            return (lp * 1.4f + Mathf.Sin(ph * 6.2832f) * 0.7f) * Mathf.Exp(-u * 4f);
        });
        ph = 0f; lp = 0f;
        Add("slice", 0.2f, (t, u) =>
        {
            ph += Mathf.Lerp(900f, 2100f, u) / Rate;
            float n = Noise();
            float high = n - lp;
            lp = n;
            return (high * 0.35f * (1f - u) + Mathf.Sin(ph * 6.2832f) * 0.35f * Mathf.Exp(-u * 5f)) * 0.8f;
        });
        ph = 0f;
        Add("chime", 0.35f, (t, u) =>
        {
            ph += 1320f / Rate;
            return (Mathf.Sin(ph * 6.2832f) + Mathf.Sin(ph * 1.5f * 6.2832f) * 0.6f) * Mathf.Exp(-u * 6f) * 0.3f;
        });
        ph = 0f;
        Add("miss", 0.18f, (t, u) =>
        {
            ph += Mathf.Lerp(150f, 90f, u) / Rate;
            return Square(ph) * (1f - u) * 0.3f;
        });
        ph = 0f;
        Add("blip", 0.07f, (t, u) =>
        {
            ph += 1250f / Rate;
            return Mathf.Sin(ph * 6.2832f) * (1f - u) * 0.35f;
        });
        ph = 0f;
        Add("ready", 0.28f, (t, u) =>
        {
            ph += (u < 0.5f ? 880f : 1320f) / Rate;
            return Mathf.Sin(ph * 6.2832f) * Mathf.Exp(-Mathf.Repeat(u, 0.5f) * 8f) * 0.4f;
        });
        ph = 0f; lp = 0f;
        Add("boost", 0.6f, (t, u) =>
        {
            ph += Mathf.Lerp(180f, 720f, u) / Rate;
            lp += (Noise() - lp) * Mathf.Lerp(0.05f, 0.5f, u);
            return (lp * 0.9f + Saw(ph) * 0.25f) * Mathf.Sin(u * Mathf.PI) * 0.7f;
        });
        ph = 0f; lp = 0f;
        Add("damage", 0.32f, (t, u) =>
        {
            ph += Mathf.Lerp(300f, 70f, u) / Rate;
            lp += (Noise() - lp) * 0.3f;
            return (Saw(ph) * 0.5f + lp * 0.8f) * (1f - u) * 0.8f;
        });
        ph = 0f;
        Add("charge", 1.3f, (t, u) =>
        {
            ph += Mathf.Lerp(160f, 980f, u * u) / Rate;
            return (Mathf.Sin(ph * 6.2832f) * 0.6f + Saw(ph * 0.5f) * 0.2f) * Mathf.Lerp(0.15f, 0.5f, u);
        });
    }

    static float Square(float phase) { return Mathf.Repeat(phase, 1f) < 0.5f ? 1f : -1f; }
    static float Saw(float phase) { return Mathf.Repeat(phase, 1f) * 2f - 1f; }
    static float Noise() { return Random.value * 2f - 1f; }

    static void Add(string name, float duration, Generator generator)
    {
        int n = (int)(duration * Rate);
        float[] data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float edge = Mathf.Clamp01((n - i) / 220f) * Mathf.Clamp01(i / 40f);
            data[i] = Mathf.Clamp(generator(i / (float)Rate, i / (float)n), -1f, 1f) * edge;
        }
        AudioClip clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        clips[name] = clip;
    }

    public static AudioSource Play(string name, float volume = 1f, float pitch = 1f)
    {
        AudioClip clip;
        if (pool == null || !clips.TryGetValue(name, out clip)) return null;
        AudioSource source = pool[next];
        next = (next + 1) % pool.Length;
        source.Stop();
        source.clip = clip;
        source.volume = volume;
        source.pitch = pitch;
        source.Play();
        return source;
    }
}
