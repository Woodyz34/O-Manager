using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The lobby's bar at the top (runner pool, game mode, course) always keeps between "Leave lobby" and the money pill, on
// every screen and with any names (2026-12-28, Anders: with many game modes it ran in under both). It is as wide as
// its texts want while there is room; then the texts get smaller.
public class LobbyTopBar : MonoBehaviour
{
    const float Gap = 24f;

    RectTransform bar, leave, money;
    float nextLook;
    static readonly Vector3[] corners = new Vector3[4];

    public static void Add(RectTransform card, params TextMeshProUGUI[] values)
    {
        if (card == null || card.GetComponent<LobbyTopBar>() != null) return;
        card.gameObject.AddComponent<LobbyTopBar>().bar = card;
        ContentSizeFitter fitter = card.GetComponent<ContentSizeFitter>();
        if (fitter != null) fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        foreach (TextMeshProUGUI text in values)
        {
            if (text == null) continue;
            if (!text.enableAutoSizing)
            {
                text.fontSizeMax = text.fontSize;
                text.fontSizeMin = Mathf.Min(12f, text.fontSize);
                text.enableAutoSizing = true;
            }
            text.overflowMode = TextOverflowModes.Truncate;
        }
    }

    void Find()
    {
        nextLook = Time.unscaledTime + 1f;
        foreach (Transform t in bar.parent.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "LeaveLobby") leave = (RectTransform)t;
            else if (t.name == "Money pill") money = (RectTransform)t;
        }
    }

    // The left and right edge of something, from the middle of the page
    void Edges(RectTransform thing, out float left, out float right)
    {
        thing.GetWorldCorners(corners);
        RectTransform page = (RectTransform)bar.parent;
        left = page.InverseTransformPoint(corners[0]).x - page.rect.center.x;
        right = page.InverseTransformPoint(corners[2]).x - page.rect.center.x;
    }

    void LateUpdate()
    {
        if (bar == null || bar.parent == null) return;
        if ((leave == null || money == null) && Time.unscaledTime >= nextLook) Find();
        float half = ((RectTransform)bar.parent).rect.width * 0.5f;
        float from = -half + Gap, to = half - Gap;
        // (which of them stands left and which right is up to LobbyVisit)
        foreach (RectTransform thing in new[] { leave, money })
        {
            if (thing == null || !thing.gameObject.activeInHierarchy) continue;
            Edges(thing, out float left, out float right);
            if (left + right < 0f) from = Mathf.Max(from, right + Gap);
            else to = Mathf.Min(to, left - Gap);
        }
        float room = Mathf.Max(200f, to - from);
        float width = Mathf.Min(LayoutUtility.GetPreferredWidth(bar), room);
        // In the middle of the page as long as it fits there
        float x = Mathf.Clamp(0f, from + width * 0.5f, Mathf.Max(from + width * 0.5f, to - width * 0.5f));
        if (Mathf.Abs(bar.sizeDelta.x - width) > 0.5f) bar.sizeDelta = new Vector2(width, bar.sizeDelta.y);
        if (Mathf.Abs(bar.anchoredPosition.x - x) > 0.5f) bar.anchoredPosition = new Vector2(x, bar.anchoredPosition.y);
    }
}
