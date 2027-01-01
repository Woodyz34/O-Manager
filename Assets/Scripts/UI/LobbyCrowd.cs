using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Everyone in the lobby in the open space between the cards (2026-12-28, Anders: the runners stood in one row out past
// the screen; they should fill rows from the top left, and 100 must fit): each with its colour and name. A few are large; the
// more they are, the smaller, so that all 100 always show without scrolling. A new runner bounces in, everyone glides
// to the free places when someone leaves, and now and then a wave runs through the crowd.
// The players' own dots on the map (RunnerMarker) are hidden while the lobby shows.
public class LobbyCrowd : MonoBehaviour
{
    const float SideSpace = 492f;                          // the cards on the left and right, on a 1920 wide page
    const float TopSpace = 168f, BottomSpace = 184f;       // the bar at the top, Start game at the bottom
    const float LargestCell = 200f, SmallestCell = 60f;

    class Spot
    {
        public NetworkPlayer player;
        public RectTransform root, dot, tag;
        public Image colour, ring;
        public TextMeshProUGUI name;
        public Vector2 at;
        public float born;
        public bool placed;
        public bool? talking;   // (drawn so: the ring is changed only when it changes)
    }

    readonly List<Spot> spots = new List<Spot>();
    readonly List<NetworkPlayer> players = new List<NetworkPlayer>();
    RectTransform area;
    float nextLook;
    int columns = 1;
    float cellWide = LargestCell, cellHigh = 120f, dotSize = 60f;

    public static void Add(Transform canvas)
    {
        if (canvas == null || canvas.Find("Crowd") != null) return;
        RectTransform rect = CourseUI.Rect("Crowd", canvas);
        rect.SetAsFirstSibling();   // under the cards and the pop-ups
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(SideSpace, BottomSpace);
        rect.offsetMax = new Vector2(-SideSpace, -TopSpace);
        // A canvas of its own: the moving runners do not make the whole page be drawn anew
        rect.gameObject.AddComponent<Canvas>();
        rect.gameObject.AddComponent<GraphicRaycaster>();
        rect.gameObject.AddComponent<LobbyCrowd>().area = rect;
    }

    void Update()
    {
        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + 0.25f;
            Look();
        }
        float time = Time.unscaledTime;
        float follow = 1f - Mathf.Exp(-9f * Time.unscaledDeltaTime);
        for (int i = 0; i < spots.Count; i++)
        {
            Spot s = spots[i];
            Vector2 goal = new Vector2((i % columns + 0.5f) * cellWide, -(i / columns + 0.5f) * cellHigh);
            s.at = s.placed ? Vector2.Lerp(s.at, goal, follow) : goal;
            s.placed = true;
            s.root.anchoredPosition = s.at;
            // In with a bounce
            float age = Mathf.Clamp01((time - s.born) / 0.45f);
            float size = age >= 1f ? 1f : 1f + 2.7f * Mathf.Pow(age - 1f, 3f) + 1.7f * Mathf.Pow(age - 1f, 2f);
            s.root.localScale = new Vector3(size, size, 1f);
            // The wave goes from the top left to the bottom right every eight seconds
            float wave = Mathf.Repeat(time, 8f) - (i % columns + i / columns) * 0.09f;
            float hop = wave > 0f && wave < 0.5f ? Mathf.Sin(wave / 0.5f * Mathf.PI) : 0f;
            s.dot.anchoredPosition = new Vector2(0f, -dotSize * 0.5f - 6f + hop * dotSize * 0.22f);
            Talk(s, time);
        }
    }

    // Who is here now, and how large they can be
    void Look()
    {
        players.Clear();
        foreach (NetworkPlayer p in NetworkPlayer.All())
            if (p != null && p.Object != null && p.Object.IsValid) players.Add(p);
        players.Sort((a, b) => a.Object.StateAuthority.PlayerId.CompareTo(b.Object.StateAuthority.PlayerId));

        for (int i = spots.Count - 1; i >= 0; i--)
        {
            if (spots[i].player != null && players.Contains(spots[i].player)) continue;
            Destroy(spots[i].root.gameObject);
            spots.RemoveAt(i);
        }
        foreach (NetworkPlayer p in players)
        {
            bool have = false;
            foreach (Spot s in spots) have |= s.player == p;
            if (!have) spots.Add(Make(p));
        }
        spots.Sort((a, b) => players.IndexOf(a.player).CompareTo(players.IndexOf(b.player)));
        if (spots.Count == 0) return;

        Vector2 room = area.rect.size;
        cellWide = SmallestCell;
        for (float wide = LargestCell; wide >= SmallestCell; wide -= 4f)
        {
            int across = Mathf.Max(1, Mathf.FloorToInt(room.x / wide));
            int rows = (spots.Count + across - 1) / across;
            cellWide = wide;
            if (rows * High(wide) <= room.y) break;
        }
        columns = Mathf.Max(1, Mathf.FloorToInt(room.x / cellWide));
        cellHigh = High(cellWide);
        dotSize = Dot(cellWide);
        foreach (Spot s in spots) Dress(s);
    }

    static float Dot(float wide) => Mathf.Clamp(wide * 0.34f, 22f, 64f);
    static float Letters(float wide) => Mathf.Clamp(wide * 0.125f, 13f, 23f);
    static float High(float wide) => Dot(wide) + Letters(wide) * 1.55f + 18f;

    Spot Make(NetworkPlayer player)
    {
        var s = new Spot { player = player, born = Time.unscaledTime };
        s.root = CourseUI.Rect("Runner", area);
        s.root.anchorMin = s.root.anchorMax = new Vector2(0f, 1f);
        s.root.pivot = new Vector2(0.5f, 0.5f);
        s.root.localScale = Vector3.zero;
        s.dot = CourseUI.Rect("Dot", s.root);
        s.dot.anchorMin = s.dot.anchorMax = new Vector2(0.5f, 1f);
        s.dot.pivot = new Vector2(0.5f, 0.5f);
        s.ring = Disc("Ring", s.dot);
        s.colour = Disc("Colour", s.dot);
        Image tag = CourseUI.Panel("Name tag", s.root, CourseUI.Hex("1F3D2B", 0.82f));
        if (CourseUI.Skin != null && CourseUI.Skin.pill != null) tag.sprite = CourseUI.Skin.pill;
        tag.raycastTarget = false;
        s.tag = tag.rectTransform;
        s.tag.anchorMin = s.tag.anchorMax = s.tag.pivot = new Vector2(0.5f, 0f);
        s.name = CourseUI.Text("Name", s.tag, "", 20, CourseUI.Hex("F6F0DC"), FontStyles.Bold, TextAlignmentOptions.Center);
        s.name.richText = false;
        s.name.enableWordWrapping = false;
        CourseUI.Stretch(s.name.rectTransform, 8, 8, 0, 0);
        HoverTip.Add(s.root, () => Tip(player));
        return s;
    }

    static Image Disc(string name, Transform parent)
    {
        Image image = CourseUI.Panel(name, parent, Color.white, false);
        image.sprite = Circle();
        image.type = Image.Type.Simple;
        image.raycastTarget = false;
        CourseUI.Stretch(image.rectTransform);
        return image;
    }

    void Dress(Spot s)
    {
        NetworkPlayer p = s.player;
        s.root.sizeDelta = new Vector2(cellWide - 6f, cellHigh - 4f);
        s.dot.sizeDelta = new Vector2(dotSize, dotSize);
        s.colour.color = ColourOf(p);
        // Everyone the same thin light ring (2027-01-01, Anders: no orange ring on your own); it goes green while one talks
        s.talking = null;

        float letters = Letters(cellWide);
        s.name.text = NameOf(p);
        s.name.enableAutoSizing = true;
        s.name.fontSizeMax = letters;
        s.name.fontSizeMin = Mathf.Min(letters, 10f);
        float wide = Mathf.Min(s.name.GetPreferredValues(s.name.text).x + 24f, cellWide - 8f);
        s.tag.sizeDelta = new Vector2(Mathf.Max(wide, letters * 2.6f), letters * 1.5f);
        s.tag.anchoredPosition = new Vector2(0f, 3f);
    }

    // Voice chat (2027-01-01, Anders: like Discord): a broad green ring while the player talks, gently beating
    void Talk(Spot s, float time)
    {
        NetworkPlayer p = s.player;
        bool talking = p != null && p.Object != null && p.Object.IsValid && VoiceChat.Talking(p.Object.StateAuthority.PlayerId);
        if (talking)
        {
            float beat = 0.5f + 0.5f * Mathf.Sin(time * 9f);
            float edge = Mathf.Max(3f, dotSize * (0.13f + 0.03f * beat));
            CourseUI.Stretch(s.colour.rectTransform, edge, edge, edge, edge);
            if (s.talking != true) s.ring.color = VoiceLook.Talk;
        }
        else if (s.talking != false)
        {
            float edge = Mathf.Max(2f, dotSize * 0.07f);
            CourseUI.Stretch(s.colour.rectTransform, edge, edge, edge, edge);
            s.ring.color = CourseUI.Hex("F6F0DC");
        }
        s.talking = talking;
    }

    static string NameOf(NetworkPlayer p)
    {
        string name = p.nickName.ToString();
        return string.IsNullOrWhiteSpace(name) ? "Player " + p.Object.StateAuthority.PlayerId : name.Trim();
    }

    static string Tip(NetworkPlayer p)
    {
        if (p == null || p.Object == null || !p.Object.IsValid) return null;
        string text = NameOf(p) + (p.Object.HasStateAuthority ? " (you)" : "");
        return LobbySettingsUI.HasCourse(p) ? text : text + ": getting the course...";
    }

    public static Color ColourOf(NetworkPlayer p)
    {
        if (p.playerColor > 0) return PlayerColor.Unpack(p.playerColor);
        // Not chosen: what its dot on the map has
        RunnerMarker marker = p.GetComponentInChildren<RunnerMarker>(true);
        Material material = marker != null && marker.circle != null ? marker.circle.sharedMaterial : null;
        Color colour = material != null && material.HasProperty("_Color") ? material.color : CourseUI.Forest;
        colour.a = 1f;
        return colour;
    }

    static Sprite circle;

    public static Sprite Circle()
    {
        if (circle != null) return circle;
        const int size = 128;
        var picture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Crowd circle", wrapMode = TextureWrapMode.Clamp };
        var dots = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float far = Mathf.Sqrt((x + 0.5f - size / 2f) * (x + 0.5f - size / 2f) + (y + 0.5f - size / 2f) * (y + 0.5f - size / 2f));
                dots[y * size + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(size / 2f - 1f - far)));
            }
        picture.SetPixels32(dots);
        picture.Apply(true, true);
        circle = Sprite.Create(picture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        return circle;
    }
}
