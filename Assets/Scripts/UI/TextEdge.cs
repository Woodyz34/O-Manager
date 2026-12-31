using TMPro;
using UnityEngine;

// A black edge round big white text over the map, "3, 2, 1, GO!" (2026-12-26, Anders: it could not be read on a white
// map). TextMeshPro's own outline needs a shader variant that the game's font material does not have on, so it never
// showed. Here the same text stands eight times in black behind, moved a little each way: works on every computer.
[RequireComponent(typeof(TextMeshProUGUI))]
public class TextEdge : MonoBehaviour
{
    const int Copies = 8;

    TextMeshProUGUI front;
    float width;
    readonly TextMeshProUGUI[] back = new TextMeshProUGUI[Copies];

    // width in the canvas' own pixels
    public static void Add(TextMeshProUGUI text, float width)
    {
        TextEdge edge = text.gameObject.AddComponent<TextEdge>();
        edge.front = text;
        for (int i = 0; i < Copies; i++)
        {
            TextMeshProUGUI copy = CourseUI.Text(text.name + " edge", text.transform.parent, "", text.fontSize, Color.black, text.fontStyle, text.alignment);
            copy.richText = text.richText;
            // Behind the white text
            copy.rectTransform.SetSiblingIndex(text.rectTransform.GetSiblingIndex());
            edge.back[i] = copy;
        }
        edge.width = width;
        edge.Follow();
    }

    // The black lies where the white is, also when that is moved afterwards (2026-12-31, Anders' picture: they came apart as the map
    // was opened)
    void Follow()
    {
        RectTransform from = front.rectTransform;
        for (int i = 0; i < Copies; i++)
        {
            if (back[i] == null) continue;
            RectTransform to = back[i].rectTransform;
            float angle = i * Mathf.PI * 2f / Copies;
            Vector2 at = from.anchoredPosition + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * width;
            if (to.anchorMin != from.anchorMin) to.anchorMin = from.anchorMin;
            if (to.anchorMax != from.anchorMax) to.anchorMax = from.anchorMax;
            if (to.pivot != from.pivot) to.pivot = from.pivot;
            if (to.sizeDelta != from.sizeDelta) to.sizeDelta = from.sizeDelta;
            if (to.anchoredPosition != at) to.anchoredPosition = at;
        }
    }

    void LateUpdate()
    {
        if (front == null) return;
        Follow();
        foreach (TextMeshProUGUI copy in back)
            if (copy != null && copy.text != front.text) copy.text = front.text;
    }
}
