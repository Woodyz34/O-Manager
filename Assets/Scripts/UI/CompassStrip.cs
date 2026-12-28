using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// A compass as a strip at the top of the screen ("Where did you start?"): the way one looks is in its middle, and N, NE, E
// ... slide past as the head turns.
public class CompassStrip : MonoBehaviour
{
    const float Width = 720f, Height = 54f, Shown = 200f;    // degrees from edge to edge
    static readonly string[] Names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    class Sign
    {
        public float at;
        public RectTransform rect;
        public Graphic graphic;
        public float alpha;
    }

    readonly List<Sign> signs = new List<Sign>();
    float shown = -999f;

    public static CompassStrip Create(Transform parent)
    {
        Image back = CourseUI.Panel("Compass", parent, new Color(0.13f, 0.19f, 0.17f, 0.86f));
        back.raycastTarget = false;
        CourseUI.Place(back.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(Width, Height));
        // A canvas of its own: only the strip is laid out again as the head turns
        back.gameObject.AddComponent<Canvas>();
        CompassStrip strip = back.gameObject.AddComponent<CompassStrip>();
        RectTransform inside = CourseUI.Rect("Signs", back.transform);
        CourseUI.Stretch(inside);
        inside.gameObject.AddComponent<RectMask2D>();
        for (int i = 0; i < 24; i++)
        {
            float at = i * 15f;
            bool named = i % 3 == 0;
            RectTransform rect;
            Graphic graphic;
            if (named)
            {
                bool main = i % 6 == 0;
                TextMeshProUGUI text = CourseUI.Text(Names[i / 3], inside, Names[i / 3], main ? 31 : 24, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
                text.enableWordWrapping = false;
                rect = text.rectTransform;
                rect.sizeDelta = new Vector2(70f, Height);
                graphic = text;
            }
            else
            {
                Image tick = CourseUI.Panel("Tick", inside, Color.white, false);
                tick.raycastTarget = false;
                rect = tick.rectTransform;
                rect.sizeDelta = new Vector2(2f, 14f);
                graphic = tick;
            }
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            strip.signs.Add(new Sign { at = at, rect = rect, graphic = graphic, alpha = named ? 1f : 0.6f });
        }
        Image middle = CourseUI.Panel("You", back.transform, CourseUI.Accent, false);
        middle.raycastTarget = false;
        CourseUI.Place(middle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4f, Height));
        return strip;
    }

    public void Set(float yaw)
    {
        if (Mathf.Abs(Mathf.DeltaAngle(yaw, shown)) < 0.05f) return;
        shown = yaw;
        foreach (Sign s in signs)
        {
            float off = Mathf.DeltaAngle(yaw, s.at), edge = Mathf.Abs(off) / (Shown / 2f);
            bool on = edge < 1.05f;
            if (s.graphic.enabled != on) s.graphic.enabled = on;
            if (!on) continue;
            s.rect.anchoredPosition = new Vector2(off * Width / Shown, 0f);
            Color c = s.graphic.color;
            c.a = s.alpha * Mathf.Clamp01((1f - edge) * 5f);
            s.graphic.color = c;
        }
    }
}
