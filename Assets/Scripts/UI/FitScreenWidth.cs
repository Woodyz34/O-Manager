using UnityEngine;

// Keeps a bar inside the screen's width: shrunk evenly (scale) when its canvas is narrower than the bar, at any
// resolution (2026-12-18, Anders: the replay's bottom bar ran off both sides of the screen; "den ska alltid passa
// skärmens upplösning")
[RequireComponent(typeof(RectTransform))]
public class FitScreenWidth : MonoBehaviour
{
    public float margin = 24f;      // free space kept at each side, in the canvas's units

    RectTransform rect, canvasRect;
    float lastCanvas = -1f, lastWidth = -1f;

    public static FitScreenWidth Add(RectTransform r, float margin = 24f)
    {
        FitScreenWidth f = r.gameObject.GetComponent<FitScreenWidth>();
        if (f == null) f = r.gameObject.AddComponent<FitScreenWidth>();
        f.margin = margin;
        f.Fit();
        return f;
    }

    void OnEnable() { lastCanvas = -1f; Fit(); }

    void LateUpdate() => Fit();

    void Fit()
    {
        if (rect == null) rect = (RectTransform)transform;
        if (canvasRect == null)
        {
            Canvas c = GetComponentInParent<Canvas>();
            if (c == null) return;
            canvasRect = (RectTransform)c.rootCanvas.transform;
        }
        float cw = canvasRect.rect.width, w = rect.rect.width;
        if (cw == lastCanvas && w == lastWidth) return;
        lastCanvas = cw;
        lastWidth = w;
        if (w <= 0f || cw <= 0f) return;
        float s = Mathf.Min(1f, (cw - 2f * margin) / w);
        rect.localScale = new Vector3(s, s, 1f);
    }
}
