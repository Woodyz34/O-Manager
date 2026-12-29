using System.Collections.Generic;
using TMPro;
using UnityEngine;

// No text in the game is cut off (2026-12-28, Anders: "Route choice ga", "Good routes c", "Run it yo"): a text that does
// not get room in its box, on any page and any screen, is made smaller until it does, at most down to 60 %. It grows
// back when the text gets shorter or the box larger. Texts that fit are never touched.
// Only texts that cut themselves (Truncate, what CourseUI.Text makes, and Ellipsis); the ones that may run over do so.
public class TextFits : MonoBehaviour
{
    const float Least = 0.6f, SmallestLetters = 11f;

    static readonly HashSet<TMP_Text> drawnNow = new HashSet<TMP_Text>();
    static readonly List<TMP_Text> now = new List<TMP_Text>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        drawnNow.Clear();
        GameObject go = new GameObject("Texts fit");
        DontDestroyOnLoad(go);
        go.AddComponent<TextFits>();
    }

    void OnEnable() => TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextDrawn);
    void OnDisable() => TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextDrawn);

    // Every time any text has been laid out
    static void OnTextDrawn(Object drawn)
    {
        if (drawn is TextMeshProUGUI text && Cuts(text)) drawnNow.Add(text);
    }

    static bool Cuts(TMP_Text text) => !text.enableAutoSizing
        && (text.overflowMode == TextOverflowModes.Truncate || text.overflowMode == TextOverflowModes.Ellipsis);

    // (a text on one line that is too wide is not always told as overflowing: measured)
    static bool TooLong(TMP_Text text, Rect box) => text.isTextOverflowing || text.isTextTruncated
        || (!text.enableWordWrapping && text.preferredWidth > box.width - text.margin.x - text.margin.z + 0.5f);

    // Afterwards, not while the page is being laid out: many boxes have no size yet the first time
    void LateUpdate()
    {
        if (drawnNow.Count == 0) return;
        now.Clear();
        now.AddRange(drawnNow);
        drawnNow.Clear();
        foreach (TMP_Text text in now)
        {
            if (text == null || !Cuts(text)) continue;
            Rect box = text.rectTransform.rect;
            if (box.width < 20f || box.height < 8f || !TooLong(text, box)) continue;
            float size = text.fontSize;
            text.fontSizeMax = size;
            text.fontSizeMin = Mathf.Min(size, Mathf.Max(SmallestLetters, size * Least));
            text.enableAutoSizing = true;
        }
    }
}
