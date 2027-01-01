using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Box = ChatPlace.Box;

// On something that makes room for the chat by itself (the leaderboard and the 3D race's list of runners get shorter)
public class MakesRoomForChat : MonoBehaviour { }

// The chat keeps clear of everything that can be clicked, on every page (2026-12-31, Anders). Its place is the lower left corner; where a
// page has a button there it moves, mostly up over it, and back again afterwards.
public partial class LobbyChat
{
    static readonly Vector2 RaceHome = new Vector2(0f, 24f), LobbyHome = new Vector2(484f, 48f);
    static readonly Vector2 RaceSize = new Vector2(460f, 340f), LobbySize = new Vector2(480f, 420f);
    static readonly Vector2 TabSize = new Vector2(244f, 56f);   // (with the Mic button since 2027-01-01)
    const float LookEvery = 0.15f;

    // The chat's button is in the corner (or can be): pages that are made of code leave this much free to the left of their lowest buttons
    public static bool InCorner => InRace();
    public const float CornerWidth = 264f;

    static Selectable[] all = new Selectable[256];
    static readonly Vector3[] corners = new Vector3[4];
    readonly List<Box> buttons = new List<Box>(), cards = new List<Box>();
    float nextLook;
    int seen;
    bool placed;
    Vector2 tabAt, windowAt, previewAt;     // where they are going
    GameObject shownPart;

    // How far up the chat reaches in what lies left of this, 0 when it is not there
    public static float TopLeftOf(float right)
    {
        if (instance == null || instance.root == null || !instance.root.activeSelf || !instance.placedForRace) return 0f;
        bool open = instance.window.activeSelf;
        Vector2 at = open ? instance.windowAt : instance.tabAt;
        return at.x >= right ? 0f : at.y + (open ? RaceSize.y : TabSize.y);
    }

    // The top of the lobby's open chat window, 0 when it is closed (VoiceTalkers goes over it)
    public static float LobbyWindowTop()
    {
        if (instance == null || instance.root == null || !instance.root.activeSelf || instance.placedForRace || !instance.window.activeSelf) return 0f;
        return instance.windowAt.y + LobbySize.y;
    }

    void KeepClear(bool race)
    {
        GameObject part = window.activeSelf ? window : tab;
        bool jump = !placed || part != shownPart;       // (newly opened or closed: there at once)
        shownPart = part;
        if (jump || Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + LookEvery;
            LookAround();
            Vector2 page = ((RectTransform)root.transform).rect.size;
            // Nothing has moved: neither does the chat
            int now = race ? 1 : 0;
            foreach (Box b in buttons) now = now * 31 + ((int)b.x0 * 7 + (int)b.y0) * 31 + (int)b.x1 * 7 + (int)b.y1;
            now = (now * 31 + (int)page.x) * 31 + (int)previewRect.sizeDelta.y;
            if (jump || now != seen)
            {
                seen = now;
                tabAt = Free(RaceHome, TabSize, page, true);
                windowAt = Free(race ? RaceHome : LobbyHome, race ? RaceSize : LobbySize, page, false);
                if (race) buttons.Add(new Box(tabAt.x, tabAt.y, tabAt.x + TabSize.x, tabAt.y + TabSize.y));     // (nor over its own button)
                previewAt = Free(race ? tabAt + new Vector2(TabSize.x + 10f, 0f) : LobbyHome, previewRect.sizeDelta, page, false);
            }
        }
        placed = true;
        Glide((RectTransform)tab.transform, tabAt, jump);
        Glide((RectTransform)window.transform, windowAt, jump);
        Glide(previewRect, previewAt, jump || !preview.activeSelf);
    }

    Vector2 Free(Vector2 home, Vector2 size, Vector2 page, bool edge)
    {
        ChatPlace.Find(home.x, home.y, size.x, size.y, page.x, page.y, buttons, cards, edge, out float x, out float y);
        return new Vector2(x, y);
    }

    static void Glide(RectTransform what, Vector2 to, bool jump)
    {
        Vector2 at = what.anchoredPosition;
        if (at == to) return;
        what.anchoredPosition = jump || (to - at).sqrMagnitude < 1f ? to : Vector2.Lerp(at, to, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
    }

    // Every button, slider and text box on the screen now, and the cards they are on
    void LookAround()
    {
        buttons.Clear();
        cards.Clear();
        float scale = Mathf.Max(0.01f, root.GetComponent<Canvas>().scaleFactor);
        Rect page = ((RectTransform)root.transform).rect;
        var screen = new Box(0f, 0f, page.width, page.height);
        if (Selectable.allSelectableCount > all.Length) all = new Selectable[Selectable.allSelectableCount * 2];
        int count = Selectable.AllSelectablesNoAlloc(all);
        for (int i = 0; i < count; i++)
        {
            Selectable s = all[i];
            all[i] = null;
            if (s == null || !(s.transform is RectTransform rect) || rect.IsChildOf(root.transform)) continue;
            Canvas canvas = s.GetComponentInParent<Canvas>();
            if (canvas == null || !canvas.enabled) continue;
            Canvas over = canvas.rootCanvas;
            if (!over.enabled || over.renderMode == RenderMode.WorldSpace) continue;
            Camera cam = over.renderMode == RenderMode.ScreenSpaceCamera ? over.worldCamera : null;
            Box box = On(rect, cam, scale).Cut(screen);
            if (box.Empty || PageWide(box, screen)) continue;
            // Up through what it lies in: a list shows only a part of its rows
            bool counts = true;
            Box card = box;
            for (Transform up = rect; counts && up != null && up != over.transform; up = up.parent)
            {
                if (up.TryGetComponent(out MakesRoomForChat _)) counts = false;
                else if (up.TryGetComponent(out CanvasGroup group) && (group.alpha <= 0.01f || !group.blocksRaycasts)) counts = false;
                else if (up != rect && up is RectTransform outer)
                {
                    if (up.TryGetComponent(out ScrollRect list)) box = box.Cut(On(list.viewport != null ? list.viewport : outer, cam, scale));
                    if (up.TryGetComponent(out Graphic drawn) && drawn.enabled)
                    {
                        Box around = On(outer, cam, scale).Cut(screen);
                        if (!around.Empty && !PageWide(around, screen)) card = around;
                    }
                }
                if (box.Empty) counts = false;
            }
            if (!counts) continue;
            buttons.Add(box);
            bool had = false;
            foreach (Box c in cards) had |= c.x0 == card.x0 && c.y0 == card.y0 && c.x1 == card.x1 && c.y1 == card.y1;
            if (!had) cards.Add(card);
        }
    }

    // A whole page (one that closes at a click beside its card) is nothing to keep clear of
    static bool PageWide(Box b, Box screen) => b.x1 - b.x0 > screen.x1 * 0.7f && b.y1 - b.y0 > screen.y1 * 0.7f;

    // In the chat's own canvas, whichever canvas it is on
    static Box On(RectTransform rect, Camera cam, float scale)
    {
        rect.GetWorldCorners(corners);
        Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]), b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        return new Box(Mathf.Min(a.x, b.x) / scale, Mathf.Min(a.y, b.y) / scale, Mathf.Max(a.x, b.x) / scale, Mathf.Max(a.y, b.y) / scale);
    }
}
