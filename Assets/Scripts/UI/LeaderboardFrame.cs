using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The leaderboard during the race (2026-11-19, test night): it was too big on ordinary screens. Now it sits right at
// the left edge, a little smaller, and a tab beside it hides it into the edge (and back) and makes it bigger or
// smaller. The player's choice is remembered.
// It reaches as far down the screen as it has rows for (2026-12-29, Anders: only the first 5 to 8 of 20 were seen), and its lower
// edge can be dragged to make it shorter or longer.
public class LeaderboardFrame : MonoBehaviour
{
    const string ScaleKey = "Leaderboard.Scale";
    const string HiddenKey = "Leaderboard.Hidden";
    const string LengthKey = "Leaderboard.Length";
    const float FreeBelow = 134f, LeastBelow = 16f;     // left free under it (the chat's button) by itself, and when dragged
    const float DefaultScale = 0.8f, MinScale = 0.5f, MaxScale = 1.3f, Step = 0.1f;

    RectTransform panel;
    float width;
    float scale;
    bool hidden;
    Button toggle;
    GameObject showTab;   // only while hidden: the small tab at the screen edge that brings it back

    float full, least;      // the height with every row, and the shortest it can be dragged to
    float length;           // how long the player has dragged it, on the screen; 0: as far down as it goes by itself
    float laidRoom = -1f, laidSplits, laidChat;
    GameObject grip;

    public static LeaderboardFrame Attach(RectTransform panel)
    {
        LeaderboardFrame frame = panel.GetComponent<LeaderboardFrame>();
        if (frame != null) return frame;
        frame = panel.gameObject.AddComponent<LeaderboardFrame>();
        frame.Setup(panel);
        return frame;
    }

    // The rows have become more or fewer
    public void Fit(float all, float shortest)
    {
        full = all;
        least = Mathf.Min(all, shortest);
        LayLength();
    }

    // From its upper edge down to the lower edge of the screen
    float Room => panel.parent is RectTransform page ? page.rect.height + panel.anchoredPosition.y : 1080f + panel.anchoredPosition.y;

    // The chat open under it, or its button: the leaderboard stops above (2026-12-31, Anders)
    float ChatTop => hidden || panel == null ? 0f : LobbyChat.TopLeftOf(width * scale);
    float Lowest => Mathf.Max(LeastBelow, laidChat + 10f);

    void LayLength()
    {
        if (panel == null || full <= 0f) return;
        laidRoom = Room;
        laidSplits = TvViewer.SplitsTop;
        laidChat = ChatTop;
        bool ending = endButton != null && endButton.gameObject.activeSelf;    // (it hangs under the card)
        float most = length > 0f ? Mathf.Min(length, laidRoom - Lowest - (ending ? 60f : 0f)) : laidRoom - Mathf.Max(FreeBelow, laidSplits + 14f, laidChat + 14f) - (ending ? 60f : 0f);
        panel.sizeDelta = new Vector2(panel.sizeDelta.x, Mathf.Clamp(most / scale, least, full));
        if (grip != null) grip.SetActive(!hidden && full > least + 1f);
    }

    // The lower edge dragged down (or up, below 0)
    void Drag(float down)
    {
        float now = Mathf.Clamp(panel.sizeDelta.y * scale + down, least * scale, Mathf.Max(least * scale, laidRoom - Lowest));
        // Every row is seen: as long as there is room for from now on too, when more players come
        length = now >= full * scale - 1f || now >= laidRoom - Lowest - 1f ? laidRoom - LeastBelow : now;
        LayLength();
    }

    class Grip : MonoBehaviour, IDragHandler, IBeginDragHandler, IEndDragHandler
    {
        public LeaderboardFrame frame;
        public void OnBeginDrag(PointerEventData data) { }
        public void OnDrag(PointerEventData data)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (data.button == PointerEventData.InputButton.Left) frame.Drag(-data.delta.y / Mathf.Max(0.01f, canvas != null ? canvas.rootCanvas.scaleFactor : 1f));
        }
        public void OnEndDrag(PointerEventData data) => frame.Save();
    }

    void MakeGrip()
    {
        // Broad enough to take hold of, over the card's lower edge; what is seen is a short bar
        Image hold = CourseUI.Panel("Drag the edge", panel, new Color(1f, 1f, 1f, 0.001f), false);
        RectTransform r = hold.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = new Vector2(1f, 0f);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.sizeDelta = new Vector2(0f, 26f);
        r.anchoredPosition = new Vector2(0f, 3f);
        hold.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Image bar = CourseUI.Panel("Bar", hold.transform, new Color(0.12f, 0.24f, 0.17f, 0.45f));
        bar.raycastTarget = false;
        CourseUI.Place(bar.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 3f), new Vector2(84f, 6f));
        bar.pixelsPerUnitMultiplier = 10f;
        hold.gameObject.AddComponent<Grip>().frame = this;
        HoverTip.Add(hold, "Drag the edge up or down: a shorter or a longer leaderboard.");
        grip = hold.gameObject;
    }

    void Setup(RectTransform target)
    {
        panel = target;
        width = panel.rect.width;
        // Flush with the left edge of the screen, at the same height as before
        Vector2 min = panel.anchorMin, max = panel.anchorMax;
        panel.anchorMin = new Vector2(0f, min.y);
        panel.anchorMax = new Vector2(0f, max.y);
        panel.pivot = new Vector2(0f, panel.pivot.y);
        panel.sizeDelta = new Vector2(width, panel.sizeDelta.y);
        scale = Mathf.Clamp(PlayerPrefs.GetFloat(ScaleKey, DefaultScale), MinScale, MaxScale);
        hidden = PlayerPrefs.GetInt(HiddenKey, 0) == 1;
        length = Mathf.Max(0f, PlayerPrefs.GetFloat(LengthKey, 0f));

        // The buttons are drawn signs (2026-11-24): white minus and plus, and a green arrow in and out of the edge;
        // the tab that brings it back has the arrow too.
        // The controls sit inside the card, in the top right corner beside the "Leaderboard" heading (2026-11-19, the
        // user: a box of their own beside the card did not look like part of it): smaller, bigger, hide
        RectTransform controls = CourseUI.Rect("Leaderboard controls", panel);
        CourseUI.Place(controls, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-14f, -14f), new Vector2(3 * 36f + 2 * 6f, 36f));
        controls.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;   // the card may have a layout of its own
        CourseUI.Row(controls.gameObject, 6, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = false;
        Button smaller = CourseUI.IconButton("Smaller", controls, CourseUI.Icon.Minus, CourseUI.ButtonKind.Light, () => Resize(-Step));
        Fixed(smaller);
        Button bigger = CourseUI.IconButton("Bigger", controls, CourseUI.Icon.Plus, CourseUI.ButtonKind.Light, () => Resize(Step));
        Fixed(bigger);
        toggle = CourseUI.IconButton("Hide", controls, CourseUI.Icon.Arrow, CourseUI.ButtonKind.Secondary, Toggle);
        Fixed(toggle);

        // While hidden only this tab shows, at the edge of the screen, joined to the card's right side
        Image tab = CourseUI.Panel("Leaderboard tab", panel, CourseUI.Card);
        CourseUI.Place(tab.rectTransform, new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(46f, 52f));
        tab.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Button show = CourseUI.IconButton("Show", tab.transform, CourseUI.Icon.Arrow, CourseUI.ButtonKind.Secondary, Toggle);
        CourseUI.PointIcon(show, true);
        CourseUI.Place((RectTransform)show.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(36f, 36f));
        showTab = tab.gameObject;
        HoverTip.Add(show, "Show the leaderboard again.");
        HoverTip.Add(toggle, "Hide the leaderboard in the edge of the screen.");
        HoverTip.Add(bigger, "Make the leaderboard bigger.");
        HoverTip.Add(smaller, "Make the leaderboard smaller.");

        // Under the card, for the host once they are in themselves while others are still out (2026-12-08, Anders):
        // ends it for everyone. The ones who are in get their money on the results page, the others are DNF.
        endButton = CourseUI.Button("End competition", panel, "End competition for all", CourseUI.ButtonKind.Danger, OnEnd, 24);
        RectTransform endRect = (RectTransform)endButton.transform;
        CourseUI.Place(endRect, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(Mathf.Max(260f, width - 40f), 56f));
        endButton.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        HoverTip.Add(endButton, "Ends the race for everyone and shows the results. Those still out get DNF and half the money for the time.");
        endButton.gameObject.SetActive(false);
        MakeGrip();
        panel.gameObject.AddComponent<MakesRoomForChat>();
        Apply();
    }

    Button endButton;
    float endConfirmUntil = -1f;
    float nextEndCheck;

    void Update()
    {
        if (Mathf.Abs(ChatTop - laidChat) > 0.5f) LayLength();
        if (endButton == null || Time.unscaledTime < nextEndCheck) return;
        nextEndCheck = Time.unscaledTime + 0.3f;
        bool show = ShowEnd();
        bool changed = endButton.gameObject.activeSelf != show;
        if (changed) endButton.gameObject.SetActive(show);
        if (changed || Mathf.Abs(Room - laidRoom) > 0.5f || laidSplits != TvViewer.SplitsTop) LayLength();      // (or another size of the window)
        if (show) CourseUI.SetButtonText(endButton, Time.unscaledTime < endConfirmUntil ? "Sure? Click again" : "End competition for all");
    }

    static bool ShowEnd()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid || local.Runner == null) return false;
        if (local.Runner.GameMode == Fusion.GameMode.Single || MondayRelay.Active || CompetitionFlow.ResultsShown) return false;
        if (!CompetitionFlow.LocalIsHost() || !local.raceFinished) return false;
        return CompetitionFlow.AnyoneStillOut;
    }

    void OnEnd()
    {
        if (!ShowEnd()) return;
        // A big step for everyone, so it asks once more
        if (Time.unscaledTime >= endConfirmUntil)
        {
            endConfirmUntil = Time.unscaledTime + 5f;
            CourseUI.SetButtonText(endButton, "Sure? Click again");
            return;
        }
        endConfirmUntil = -1f;
        CompetitionFlow.HostEndCompetition(NetworkPlayer.Local.Runner);
    }

    static void Fixed(Button button)
    {
        LayoutElement size = button.gameObject.AddComponent<LayoutElement>();
        size.minWidth = size.preferredWidth = 36f;
        size.minHeight = size.preferredHeight = 36f;
    }

    void Toggle()
    {
        hidden = !hidden;
        Save();
        Apply();
    }

    void Resize(float change)
    {
        scale = Mathf.Clamp(scale + change, MinScale, MaxScale);
        Save();
        Apply();
    }

    void Save()
    {
        PlayerPrefs.SetFloat(ScaleKey, scale);
        PlayerPrefs.SetFloat(LengthKey, length);
        PlayerPrefs.SetInt(HiddenKey, hidden ? 1 : 0);
        PlayerPrefs.Save();
    }

    void Apply()
    {
        if (panel == null) return;
        panel.localScale = new Vector3(scale, scale, 1f);
        panel.anchoredPosition = new Vector2(hidden ? -width * scale : 0f, panel.anchoredPosition.y);
        if (showTab != null) showTab.SetActive(hidden);
        LayLength();
    }
}

// A row of the leaderboard: click to watch that player's runner (your own row: back to your own). The host can
// right-click someone else's row to take them out of the game (someone away from the keyboard).
public class LeaderboardRow : MonoBehaviour, IPointerClickHandler
{
    public NetworkPlayer player;
    bool tipAdded;

    public void Set(NetworkPlayer who)
    {
        player = who;
        if (tipAdded) return;
        tipAdded = true;
        HoverTip.Add(this, () =>
        {
            string tip = "Click to watch this runner. Click your own row to come back to your own.";
            if (CompetitionFlow.LocalIsHost() && player != null && player.Object != null && player.Object.IsValid && !player.Object.HasStateAuthority)
            {
                tip += " Right-click to take the player out of the game.";
            }
            return tip;
        });
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (player == null || player.Object == null || !player.Object.IsValid) return;
        NetworkPlayer local = NetworkPlayer.Local;
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            CameraController camera = local != null && local.agentMovement != null ? local.agentMovement.CamController : null;
            if (camera != null) camera.ShowRunner(player.transform);
            return;
        }
        if (eventData.button != PointerEventData.InputButton.Right) return;
        // (the Monday relay's host is just whoever came first: no kicking there, PlayerKick)
        if (PlayerKick.CanKick(player)) PlayerKick.Ask(player);
    }
}
