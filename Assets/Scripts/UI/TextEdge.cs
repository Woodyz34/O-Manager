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
    readonly TextMeshProUGUI[] back = new TextMeshProUGUI[Copies];

    // Call once the text has its place and size; width in the canvas' own pixels
    public static void Add(TextMeshProUGUI text, float width)
    {
        TextEdge edge = text.gameObject.AddComponent<TextEdge>();
        edge.front = text;
        for (int i = 0; i < Copies; i++)
        {
            TextMeshProUGUI copy = CourseUI.Text(text.name + " edge", text.transform.parent, "", text.fontSize, Color.black, text.fontStyle, text.alignment);
            copy.richText = text.richText;
            RectTransform from = text.rectTransform, to = copy.rectTransform;
            to.anchorMin = from.anchorMin;
            to.anchorMax = from.anchorMax;
            to.pivot = from.pivot;
            to.sizeDelta = from.sizeDelta;
            float angle = i * Mathf.PI * 2f / Copies;
            to.anchoredPosition = from.anchoredPosition + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * width;
            // Behind the white text
            to.SetSiblingIndex(from.GetSiblingIndex());
            edge.back[i] = copy;
        }
    }

    void LateUpdate()
    {
        if (front == null) return;
        foreach (TextMeshProUGUI copy in back)
            if (copy != null && copy.text != front.text) copy.text = front.text;
    }
}
