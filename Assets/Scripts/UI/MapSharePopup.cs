using System.Collections.Generic;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// "Share a private map" in a lobby (MapGifts, 2026-12-31, Anders): pick one of the private maps this player may give,
// Locked or Open, and the players in the lobby who get it to keep. Opened from the "While you wait" card and from the
// course page.
public class MapSharePopup : MonoBehaviour
{
    static MapSharePopup open;

    public static void Open(string mapId = null)
    {
        if (open != null) return;
        if (!MapGifts.CanGiveNow())
        {
            UIToast.Show(MapGifts.Giveable().Count == 0
                ? "You have no private map to share. Import one as Private in the course builder first."
                : "There is nobody else in the lobby to share a map with yet.");
            return;
        }
        open = new GameObject("Share map").AddComponent<MapSharePopup>();
        open.Build(mapId);
    }

    MapDefinition map;
    bool openLevel;
    readonly HashSet<int> chosen = new HashSet<int>();
    RectTransform mapList, playerList;
    Button lockedButton, openButton, allButton, shareButton;
    TextMeshProUGUI levelText, footText;
    readonly List<Row> rows = new List<Row>();
    string shownPlayers = "";
    float nextLook;

    class Row
    {
        public PlayerRef who;
        public Image box, tick;
        public TextMeshProUGUI status;
    }

    void Build(string mapId)
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 220;
        ScreenSettings.Fit(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.55f), false);
        CourseUI.Stretch(dim.rectTransform);
        dim.raycastTarget = true;

        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(920, 900));
        card.gameObject.AddComponent<ClickCatcher>();
        OutsideClick.Add(dim.transform, card.rectTransform, Close);
        CourseUI.Column(card.gameObject, 10, new RectOffset(40, 40, 30, 30));
        card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        CourseUI.Size(CourseUI.Text("Title", card.transform, "Share a private map", 40, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.TopLeft), 52);
        TextMeshProUGUI intro = CourseUI.Text("Intro", card.transform,
            "The players you pick get the map to keep on their computer, sent straight through the lobby. It is never put in the cloud. "
            + "Courses that anyone makes on it can be seen and raced by everyone who has the map, and by nobody else.",
            21, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        intro.textWrappingMode = TextWrappingModes.Normal;

        Heading(card.transform, "MAP");
        List<MapDefinition> maps = MapGifts.Giveable();
        map = maps.Find(m => m.id == mapId) ?? maps[0];
        mapList = CourseUI.ScrollList("Maps", card.transform, out ScrollRect mapScroll);
        CourseUI.Column(mapList.gameObject, 6, new RectOffset(0, 0, 0, 0));
        CourseUI.Size(mapList.parent.GetComponent<Image>(), Mathf.Min(maps.Count, 3) * 58f - 6f);
        foreach (MapDefinition m in maps)
        {
            MapDefinition pick = m;
            string type = (m.IsSprint ? "Sprint" : "Forest") + (m.isGiven ? "  ·  " + MapGifts.Label(m) : "  ·  imported by you");
            Button b = CourseUI.Button("Map " + m.id, mapList, m.displayName + "   <size=18><color=#5B7563>" + type + "</color></size>",
                CourseUI.ButtonKind.Light, () => { map = pick; Refresh(); }, 22);
            b.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft;
            CourseUI.Size(b, 52);
        }

        Heading(card.transform, "WHAT THEY MAY DO");
        RectTransform levels = CourseUI.Rect("Levels", card.transform);
        CourseUI.Row(levels.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        CourseUI.Size(levels, 56);
        lockedButton = CourseUI.Button("Locked", levels, "Locked", CourseUI.ButtonKind.Light, () => { openLevel = false; Refresh(); }, 24);
        openButton = CourseUI.Button("Open", levels, "Open", CourseUI.ButtonKind.Light, () => { openLevel = true; Refresh(); }, 24);
        HoverTip.Add(lockedButton, "They make courses on the map and race it alone. Only you can host lobby races on it and give it to others.");
        HoverTip.Add(openButton, "They can do all you can: host lobby races on it and give it to others too.");
        levelText = CourseUI.Text("Level", card.transform, "", 21, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        levelText.textWrappingMode = TextWrappingModes.Normal;
        CourseUI.Size(levelText, 58);

        Heading(card.transform, "PLAYERS");
        allButton = CourseUI.Button("All", card.transform, "Everyone in the lobby", CourseUI.ButtonKind.Light, ToggleAll, 22);
        CourseUI.Size(allButton, 50);
        playerList = CourseUI.ScrollList("Players", card.transform, out ScrollRect playerScroll);
        CourseUI.Column(playerList.gameObject, 6, new RectOffset(0, 0, 0, 0));
        CourseUI.Size(playerList.parent.GetComponent<Image>(), 200);

        footText = CourseUI.Text("Foot", card.transform, "", 19, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.TopLeft);
        footText.textWrappingMode = TextWrappingModes.Normal;
        CourseUI.Size(footText, 28);

        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Row(buttons.gameObject, 16, new RectOffset(0, 0, 8, 0)).childForceExpandWidth = true;
        CourseUI.Size(buttons, 70);
        CourseUI.Button("Close", buttons, "Close", CourseUI.ButtonKind.Light, Close, 24);
        shareButton = CourseUI.Button("Share", buttons, "Share map", CourseUI.ButtonKind.Primary, Share, 24);

        FillPlayers();
        Refresh();
    }

    static void Heading(Transform parent, string text)
    {
        TextMeshProUGUI heading = CourseUI.Text("Heading " + text, parent, text, 18, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.BottomLeft);
        heading.characterSpacing = 6f;
        CourseUI.Size(heading, 34);
    }

    // The players in the lobby: built again when someone comes or goes
    void FillPlayers()
    {
        List<NetworkPlayer> others = MapGifts.Others();
        var key = new System.Text.StringBuilder();
        foreach (NetworkPlayer p in others) key.Append(p.Object.StateAuthority.PlayerId).Append(MapGifts.NameOf(p)).Append('|');
        if (key.ToString() == shownPlayers) return;
        shownPlayers = key.ToString();
        for (int i = playerList.childCount - 1; i >= 0; i--) Destroy(playerList.GetChild(i).gameObject);
        rows.Clear();
        var still = new HashSet<int>();
        foreach (NetworkPlayer p in others)
        {
            PlayerRef who = p.Object.StateAuthority;
            if (chosen.Contains(who.PlayerId)) still.Add(who.PlayerId);
            var row = new Row { who = who };
            Button b = CourseUI.Button("Player " + who.PlayerId, playerList, MapGifts.NameOf(p), CourseUI.ButtonKind.Light, () =>
            {
                if (!chosen.Remove(who.PlayerId)) chosen.Add(who.PlayerId);
                Refresh();
            }, 22);
            CourseUI.Size(b, 52);
            TextMeshProUGUI name = b.GetComponentInChildren<TextMeshProUGUI>();
            name.alignment = TextAlignmentOptions.MidlineLeft;
            CourseUI.Stretch(name.rectTransform, 66f, 300f);
            // A drawn box to tick (the game's font has no tick)
            row.box = CourseUI.Panel("Box", b.transform, CourseUI.FieldBorder);
            CourseUI.Place(row.box.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(22f, 0f), new Vector2(30f, 30f));
            row.box.raycastTarget = false;
            Image inside = CourseUI.Panel("Inside", row.box.transform, Color.white);
            inside.raycastTarget = false;
            CourseUI.Stretch(inside.rectTransform, 3f, 3f, 3f, 3f);
            row.tick = CourseUI.Panel("Tick", row.box.transform, CourseUI.Accent);
            row.tick.raycastTarget = false;
            CourseUI.Stretch(row.tick.rectTransform, 7f, 7f, 7f, 7f);
            row.status = CourseUI.Text("Status", b.transform, "", 19, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.MidlineRight);
            row.status.enableWordWrapping = false;
            CourseUI.Stretch(row.status.rectTransform, 360f, 22f);
            rows.Add(row);
        }
        chosen.IntersectWith(still);
    }

    void ToggleAll()
    {
        bool all = rows.Count > 0 && chosen.Count == rows.Count;
        chosen.Clear();
        if (!all) foreach (Row r in rows) chosen.Add(r.who.PlayerId);
        Refresh();
    }

    void Refresh()
    {
        if (map == null) return;
        foreach (Transform child in mapList)
        {
            Button b = child.GetComponent<Button>();
            if (b != null) CourseUI.SetButtonColor(b, child.name == "Map " + map.id ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
            TextMeshProUGUI t = child.GetComponentInChildren<TextMeshProUGUI>();
            if (t != null) t.color = child.name == "Map " + map.id ? Color.white : CourseUI.Ink;
        }
        CourseUI.SetButtonColor(lockedButton, openLevel ? CourseUI.ButtonKind.Light : CourseUI.ButtonKind.Secondary);
        CourseUI.SetButtonColor(openButton, openLevel ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
        levelText.text = openLevel
            ? "<b>Open:</b> they can make courses on it, race it alone and host lobby races on it. They can also give it to others, Locked or Open."
            : "<b>Locked:</b> they can make courses on it, race it alone and race it in lobbies you host. They can't host a lobby race on it or give it to anyone else.";
        bool all = rows.Count > 0 && chosen.Count == rows.Count;
        CourseUI.SetButtonColor(allButton, all ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
        foreach (Row r in rows)
        {
            r.tick.enabled = chosen.Contains(r.who.PlayerId);
            r.box.color = r.tick.enabled ? CourseUI.Accent : CourseUI.FieldBorder;
            r.status.text = MapGifts.StatusOf(map.id, r.who) ?? "";
        }
        shareButton.interactable = chosen.Count > 0 && !MapGifts.Packing;
        CourseUI.SetButtonText(shareButton, chosen.Count <= 1 ? "Share map" : "Share with " + chosen.Count);
        footText.text = map.isGiven
            ? "You got this map Open from " + (string.IsNullOrEmpty(map.givenByName) ? "another player" : map.givenByName) + ", so you may share it on."
            : "Only you decide who gets it. You can share a newer version later the same way.";
    }

    void Share()
    {
        var to = new List<PlayerRef>();
        foreach (Row r in rows) if (chosen.Contains(r.who.PlayerId)) to.Add(r.who);
        if (to.Count == 0) return;
        MapGifts.Give(map, to, openLevel);
        chosen.Clear();
        Refresh();
    }

    void Update()
    {
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.4f;
        if (NetworkPlayer.Local == null) { Close(); return; }   // left the lobby
        FillPlayers();
        Refresh();
    }

    void Close()
    {
        open = null;
        Destroy(gameObject);
    }
}
