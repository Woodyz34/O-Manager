using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Choosing a lamp for Night-O (2026-12-28, Anders: bubbles that come up when Night is on): a row of round pictures.
//  - LampStrip: a card of its own beside "Start game" in the lobby and on the single player page, shown only while the race
//    is a night race. Everyone picks their own lamp there; when the host has picked one for all, it shows that one.
//  - The host's "Lamp" row among the options of "Run it yourself (3D)" (ModesPopup): one lamp for all, or everyone chooses.
public static class LampChooser
{
    static readonly Dictionary<LampKind, Texture2D> pictures = new Dictionary<LampKind, Texture2D>();

    static Texture2D Picture(LampKind kind)
    {
        if (!pictures.TryGetValue(kind, out Texture2D t) || t == null) pictures[kind] = t = Resources.Load<Texture2D>("Lamps/" + kind);
        return t;
    }

    // chosen: the one that is on. free: also "Everyone chooses" first (LampKind.None). locked: only shows, no clicks
    public static RectTransform Row(Transform parent, LampKind chosen, bool free, bool locked, float size, Action<LampKind> pick)
    {
        RectTransform row = CourseUI.Rect("Lamps", parent);
        CourseUI.Size(row, size + 48f);
        HorizontalLayoutGroup group = CourseUI.Row(row.gameObject, 4, new RectOffset(0, 0, 0, 0));
        group.childControlWidth = group.childForceExpandWidth = true;
        if (free) Bubble(row, LampKind.None, chosen, locked, size, pick);
        foreach (LampKind kind in NightLamps.All) Bubble(row, kind, chosen, locked, size, pick);
        return row;
    }

    static void Bubble(Transform row, LampKind kind, LampKind chosen, bool locked, float size, Action<LampKind> pick)
    {
        bool on = kind == chosen;
        RectTransform cell = CourseUI.Rect(NightLamps.Name(kind), row);
        CourseUI.Size(cell, size + 48f, -1, 1);
        Image back = cell.gameObject.AddComponent<Image>();
        back.color = new Color(0f, 0f, 0f, 0f);         // (catches the mouse all over the cell)
        // The ring round the picture: green for the chosen one
        Texture2D picture = Picture(kind);
        RawImage ring = CourseUI.Rect("Ring", cell).gameObject.AddComponent<RawImage>();
        ring.texture = Disc();
        ring.color = on ? CourseUI.Accent : CourseUI.FieldBorder;
        ring.raycastTarget = false;
        CourseUI.Place(ring.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(size, size));
        RawImage face = CourseUI.Rect("Picture", ring.transform).gameObject.AddComponent<RawImage>();
        face.texture = picture != null ? picture : Disc();
        face.color = picture == null ? CourseUI.Forest : on || !locked ? Color.white : new Color(1f, 1f, 1f, 0.4f);
        face.raycastTarget = false;
        float edge = on ? 5f : 2f;
        CourseUI.Stretch(face.rectTransform, edge, edge, edge, edge);
        if (kind == LampKind.None)
        {
            TextMeshProUGUI all = CourseUI.Text("Free", ring.transform, "Free", size * 0.27f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            all.enableWordWrapping = false;
            CourseUI.Stretch(all.rectTransform);
        }
        TextMeshProUGUI name = CourseUI.Text("Name", cell, Short(kind), 17, on ? CourseUI.Ink : CourseUI.InkMuted, on ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.Top);
        CourseUI.Place(name.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -size - 3f), new Vector2(124f, 44f));
        name.lineSpacing = -12f;
        string level = NightLamps.Level(kind);
        HoverTip.Add(back, "<b>" + NightLamps.Name(kind) + "</b>" + (level.Length > 0 ? "  (" + level + ")" : "") + "\n" + NightLamps.About(kind));
        if (locked) return;
        Button button = cell.gameObject.AddComponent<Button>();
        button.targetGraphic = face;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.86f, 0.86f, 0.86f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
        colors.fadeDuration = 0.04f;
        button.colors = colors;
        button.onClick.AddListener(() => pick(kind));
    }

    // The name and how hard it is, on two lines
    static string Short(LampKind kind)
    {
        string level = NightLamps.Level(kind);
        string name = kind == LampKind.None ? "Everyone\nchooses" : kind == LampKind.Race ? "Race lamp" : kind == LampKind.Small ? "Small lamp" : kind == LampKind.Lantern ? "Lantern" : NightLamps.Name(kind);
        return level.Length > 0 ? name + "\n<size=85%>" + level + "</size>" : name;
    }

    static Texture2D disc;

    // A filled circle with a soft edge
    static Texture2D Disc()
    {
        if (disc != null) return disc;
        const int N = 128;
        disc = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "Disc", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = x + 0.5f - N * 0.5f, dy = y + 0.5f - N * 0.5f;
                px[y * N + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(N * 0.5f - 0.5f - Mathf.Sqrt(dx * dx + dy * dy))));
            }
        disc.SetPixels32(px);
        disc.Apply(true, true);
        return disc;
    }
}

// The card with the player's own lamp, bottom right beside "Start game". It comes and goes with Night-O
public class LampStrip : MonoBehaviour
{
    Func<ExtraMode> modes;
    GameObject card;
    bool shown;
    LampKind shownChosen, shownAll;
    float next;

    public static void Add(Transform page, Func<ExtraMode> modes)
    {
        RectTransform rect = CourseUI.Rect("Lamp strip", page);
        CourseUI.Place(rect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-48f, 30f), new Vector2(640f, 178f));
        rect.gameObject.AddComponent<LampStrip>().modes = modes;
    }

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.2f;
        ExtraMode now = modes();
        // (only the 3D race has a night one runs in oneself)
        bool night = (now & ExtraMode.Night) != 0 && (now & ExtraModes.RunModes) != 0;
        LampKind all = ExtraModes.LampForAll(now), chosen = NightLamps.Chosen;
        if (night == shown && (!night || (all == shownAll && chosen == shownChosen))) return;
        shown = night;
        shownAll = all;
        shownChosen = chosen;
        if (card != null) Destroy(card);
        card = null;
        if (!night) return;
        Image panel = CourseUI.CardPanel("Lamps", transform);
        CourseUI.Stretch(panel.rectTransform);
        card = panel.gameObject;
        CourseUI.Column(card, 6, new RectOffset(18, 18, 10, 6));
        bool free = all == LampKind.None;
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, free ? "Your lamp for Night-O" : "Lamp for Night-O  <size=75%><color=#5B7563>picked by the host for everyone</color></size>", 22, CourseUI.Ink, FontStyles.Bold);
        title.enableWordWrapping = false;
        CourseUI.Size(title, 28);
        LampChooser.Row(card.transform, free ? chosen : all, false, !free, 80f, kind =>
        {
            NightLamps.Chosen = kind;
            next = 0f;
        });
    }
}
