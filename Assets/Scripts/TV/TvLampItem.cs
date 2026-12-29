using UnityEngine;

// A lamp held in the hand, as objects in the scene (TvLamps has the shapes): the torch, the lantern with its door, glass
// and flame, or the match. For the other runners (TvStickFigure) and for the player's own hand (RunSessionLamp).
// Its own object is where the hand holds it, +z the way it points and +y up.
public class TvLampItem
{
    public readonly LampKind kind;
    public readonly Transform root;
    readonly Transform door, flame, glow;
    // How the flame is blown over (degrees; x: ahead, y: to the left) in a runner looking the way of LeanYaw
    public Vector2 Lean;
    public float LeanYaw;
    readonly MeshRenderer body, glass, doorGlass, glowRenderer, shellRenderer;
    readonly MaterialPropertyBlock glowBlock = new MaterialPropertyBlock(), glassBlock = new MaterialPropertyBlock();
    public bool Lit { get; private set; } = true;

    static Mesh torch, whole, bent, doorFrame, panes, doorPane, candle, candleShell, match, burntMatch, matchFlame, matchShell;
    static Material shining;

    // paint: what it is drawn with (a hand camera's is lit as by day). The flame always shines by itself at night
    public TvLampItem(LampKind kind, Transform parent, Material paint, bool shadows, int layer)
    {
        this.kind = kind;
        MakeShared();
        root = new GameObject(NightLamps.Name(kind)).transform;
        root.SetParent(parent, false);
        body = Part("Lamp", root, kind == LampKind.Torch ? torch : kind == LampKind.Lantern ? whole : burntMatch, paint, shadows, layer);
        if (kind == LampKind.Lantern)
        {
            Material clear = Clear();
            glass = Part("Glass", root, panes, clear, false, layer);
            MeshRenderer frame = Part("Door", root, doorFrame, paint, false, layer);
            door = frame.transform;
            door.localPosition = V(TvLamps.DoorHinge);
            doorGlass = Part("Door glass", door, doorPane, clear, false, layer);
        }
        if (kind != LampKind.Torch)
        {
            flame = Part("Flame", root, kind == LampKind.Lantern ? candle : matchFlame, shining, false, layer).transform;
            flame.localPosition = kind == LampKind.Lantern ? new Vector3(0f, WickY, 0f) : new Vector3(0f, 0f, TvLamps.MatchLength);
            MeshRenderer shell = Part("Flame's outside", flame, kind == LampKind.Lantern ? candleShell : matchShell, Clear(), false, layer);
            var thin = new MaterialPropertyBlock();
            thin.SetColor("_Color", new Color(1f, 1f, 1f, 0.55f));
            shell.SetPropertyBlock(thin);
            shellRenderer = shell;
        }
        glowRenderer = Part("Glow", root, NightLight.Quad(), kind == LampKind.Torch ? NightLight.GlowMaterial() : FlameGlow(), false, layer);
        glow = glowRenderer.transform;
        glow.localPosition = kind == LampKind.Torch ? new Vector3(0f, 0f, TvLamps.TorchLens + 0.004f) : flame.localPosition + new Vector3(0f, FlameHeight * 0.45f, 0f);
        Tint();
    }

    const float WickY = -0.238f;
    float FlameHeight => kind == LampKind.Lantern ? 0.032f : MatchFlame;
    const float MatchFlame = 0.034f;

    static Vector3 V(V3 v) => new Vector3(v.x, v.y, v.z);

    // Where the match burns, in its own space, and how far down over the wood its flame begins (2026-12-29, Anders: the match's
    // little ball was seen now in front of the flame, now behind it. It burns up at once, and the flame is all round the wood's end)
    Vector3 tip = new Vector3(0f, 0f, TvLamps.MatchLength);
    const float OverWood = 0.0045f;

    // The match as it is before it is struck, with its head
    public void Fresh()
    {
        if (kind == LampKind.Match) body.GetComponent<MeshFilter>().sharedMesh = match;
    }

    // The middle of the light
    public Vector3 LightAt => glow.position;

    // What is seen through (the glass, the flame's outside and its glow) in the drawing order among the map's sheets: a flame held
    // nearer than the raised map is drawn after it
    public void Order(int order)
    {
        if (glowRenderer.sortingOrder == order) return;
        foreach (MeshRenderer r in new[] { glass, doorGlass, shellRenderer, glowRenderer }) if (r != null) r.sortingOrder = order;
    }

    // The candle's wick, in the lantern's own space (where a match is held to light it)
    public static readonly Vector3 Wick = new Vector3(0f, WickY, 0f);

    public void SetLit(bool lit)
    {
        if (Lit == lit) return;
        Lit = lit;
        if (flame != null) flame.gameObject.SetActive(lit);
        if (lit && kind == LampKind.Match) body.GetComponent<MeshFilter>().sharedMesh = burntMatch;
        if (!lit) glowRenderer.enabled = false;
        Tint();
    }

    // The lantern knocked crooked and without its glass
    public void SetBroken(bool broken)
    {
        if (kind != LampKind.Lantern) return;
        body.GetComponent<MeshFilter>().sharedMesh = broken ? bent : whole;
        glass.enabled = doorGlass.enabled = !broken;
        door.localRotation = broken ? Quaternion.Euler(0f, -70f, 9f) : Quaternion.identity;
    }

    // The door's knob, where it is now
    public Vector3 Knob => door != null ? door.TransformPoint(new Vector3(TvLamps.DoorWide - 0.005f, -0.21f, 0.012f)) : root.position;

    // How far the match has burnt (0 to 1): the flame comes down towards the fingers
    public void Burn(float t)
    {
        if (kind != LampKind.Match) return;
        float left = Mathf.Lerp(1f, 0.3f, Mathf.Clamp01(t));
        body.transform.localScale = new Vector3(1f, 1f, left);
        tip = flame.localPosition = new Vector3(0f, 0f, TvLamps.MatchLength * left);
        glow.localPosition = flame.localPosition + new Vector3(0f, FlameHeight * 0.45f, 0f);
    }

    // 0 shut to 1 wide open
    public void OpenDoor(float open)
    {
        if (door != null) door.localRotation = Quaternion.Euler(0f, -115f * Mathf.SmoothStep(0f, 1f, open), 0f);
    }

    // Glass and light seen by the eye at `eye`: a flame's glow is seen from all round, a torch's only from ahead.
    // near: metres within which no glow is drawn (0 for the own hand). level: how strong the light is now
    public void Face(Vector3 eye, float near, float level = 1f)
    {
        if (!Lit) return;
        if (flame != null)
        {
            // The flame stands up however the lamp is held, and lives
            float h = 0.86f + 0.28f * level * Mathf.PerlinNoise(Time.time * 6.3f, root.GetInstanceID() * 0.13f);
            // (in the wind it flutters more, and is drawn out)
            float wind = Mathf.Clamp01(Lean.magnitude / 30f), shake = 14f + 16f * wind, fast = 1f + 2f * wind;
            flame.rotation = Quaternion.Euler(0f, LeanYaw, 0f)
                * Quaternion.Euler(Lean.x + (Mathf.PerlinNoise(Time.time * 2.7f * fast, 3f) - 0.5f) * shake, 0f, Lean.y + (Mathf.PerlinNoise(5f, Time.time * 2.9f * fast) - 0.5f) * shake);
            flame.localScale = new Vector3(1f - 0.14f * wind, h * (1f + 0.12f * wind), 1f - 0.14f * wind);
            if (kind == LampKind.Match) flame.position = root.TransformPoint(tip) - flame.up * (OverWood * root.lossyScale.y);
        }
        // (the light sits in the middle of the flame, wherever it is blown)
        if (flame != null) glow.position = flame.position + flame.up * (FlameHeight * 0.45f * flame.lossyScale.y);
        Vector3 to = eye - glow.position;
        float d = to.magnitude;
        if (d < 1e-3f) return;
        to /= d;
        float strength = kind == LampKind.Torch ? Mathf.Clamp01((Vector3.Dot(root.forward, to) - 0.2f) / 0.6f) : 1f;
        glowRenderer.enabled = strength > 0.02f && d >= near;
        if (!glowRenderer.enabled) return;
        // A flame's glow has the flame's own shape and leans with it (2026-12-28, Anders: it was a round bubble that did not
        // fit the flame)
        glow.rotation = Quaternion.LookRotation(-to, flame != null ? flame.up : Vector3.up);
        float size = kind == LampKind.Torch ? (0.1f + Mathf.Min(d, 250f) * 0.006f) * (0.5f + 0.5f * strength)
                                            : FlameHeight * GlowTall + Mathf.Max(0f, Mathf.Min(d, 120f) - 1.5f) * 0.004f;
        Vector3 scale = root.lossyScale;
        glow.localScale = new Vector3(size / Mathf.Max(scale.x, 1e-4f), size / Mathf.Max(scale.y, 1e-4f), 1f);
        Color c = kind == LampKind.Torch ? new Color(1f, 0.97f, 0.88f) : new Color(1f, 0.7f, 0.34f);
        c.a = kind == LampKind.Torch ? strength : 0.6f * level;
        glowBlock.SetColor("_Color", c);
        glowRenderer.SetPropertyBlock(glowBlock);
    }

    void Tint()
    {
        if (glass == null) return;
        // (glass in the dark is hardly seen; round a flame it is warm)
        glassBlock.SetColor("_Color", Lit ? new Color(1f, 0.74f, 0.4f, 0.13f) : new Color(0.3f, 0.36f, 0.4f, 0.09f));
        glass.SetPropertyBlock(glassBlock);
        doorGlass.SetPropertyBlock(glassBlock);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
    }

    // The glow round a flame: its own outline, going out softly round it. GlowTall: the picture's height, in flames
    const float GlowTall = 2f;
    static Material flameGlow;
    static Material FlameGlow()
    {
        if (flameGlow != null) return flameGlow;
        const int Size = 96, Line = 40;
        var t = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Flame's glow", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[Size * Size];
        var wide = new float[Line + 1];
        for (int i = 0; i <= Line; i++) wide[i] = TvLamps.FlameWide(i / (float)Line);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                // In flame heights: the foot of the flame is 0.45 below the middle of the picture
                float u = Mathf.Abs((x + 0.5f) / Size - 0.5f) * GlowTall, v = ((y + 0.5f) / Size - 0.5f) * GlowTall + 0.45f, off = 9f;
                for (int i = 0; i <= Line; i++)
                {
                    float dx = Mathf.Max(0f, u - wide[i]), dy = v - i / (float)Line;
                    off = Mathf.Min(off, dx * dx + dy * dy);
                }
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(off) / 0.34f);
                px[y * Size + x] = new Color32(255, 255, 255, (byte)(a * a * a * 255f));
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        flameGlow = new Material(Shader.Find("Sprites/Default")) { name = "Flame's glow", mainTexture = t, renderQueue = 3100 };
        return flameGlow;
    }

    static Material clearMaterial;
    public static Material Clear()
    {
        if (clearMaterial == null) clearMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Lamp glass", renderQueue = 3050 };
        return clearMaterial;
    }

    static MeshRenderer Part(string name, Transform parent, Mesh mesh, Material material, bool shadows, int layer)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = shadows;
        return r;
    }

    static void MakeShared()
    {
        if (shining == null) shining = TvWorldView.NewMaterial(Color.white);
        if (torch != null) return;
        torch = TvWorldView.ToMesh(TvLamps.Torch(), "Torch");
        whole = TvWorldView.ToMesh(TvLamps.Lantern(false), "Lantern");
        bent = TvWorldView.ToMesh(TvLamps.Lantern(true), "Broken lantern");
        doorFrame = TvWorldView.ToMesh(TvLamps.LanternDoor(), "Lantern door");
        panes = TvWorldView.ToMesh(TvLamps.LanternGlass(false), "Lantern glass");
        doorPane = TvWorldView.ToMesh(TvLamps.LanternGlass(true), "Lantern door glass");
        candle = TvWorldView.ToMesh(TvLamps.Flame(0.032f), "Candle flame");
        candleShell = TvWorldView.ToMesh(TvLamps.FlameShell(0.032f), "Candle flame's outside");
        match = TvWorldView.ToMesh(TvLamps.Match(false), "Match");
        burntMatch = TvWorldView.ToMesh(TvLamps.Match(true), "Burnt match");
        matchFlame = TvWorldView.ToMesh(TvLamps.Flame(MatchFlame), "Match flame");
        matchShell = TvWorldView.ToMesh(TvLamps.FlameShell(MatchFlame), "Match flame's outside");
    }
}
