using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The loading page while a 3D world is built (Run it yourself, Where did you start?): the game's own page with the forest,
// the control flag and the bar, not a plain green one (2026-12-29, Anders: the same loading page for everything).
// It lies under the pop-ups and the Esc menu, so one can leave while it loads.
public class WorldLoading
{
    const int Order = 90;
    const string ForestSprite = "Sprites/e2bf7ebc-02a1-4b78-b52f-e0211eeac746";   // the lobby's forest picture

    static WorldLoading last;
    // The chat stays away meanwhile, as with the other loading pages
    public static bool Showing => last != null && last.root != null && last.root.activeSelf;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => last = null;

    GameObject root;
    LoadingScreenUI ui;
    TextMeshProUGUI heading, plain;     // plain: the message when the game's page is not there
    string said;

    public Canvas Canvas { get; private set; }

    public static WorldLoading Show(Transform parent, string heading, string message)
    {
        var page = new WorldLoading();
        page.ui = SceneLoader.CopyPage(Order);
        if (page.ui != null)
        {
            page.root = page.ui.gameObject;
            page.root.transform.SetParent(parent, false);
            page.Canvas = page.root.GetComponent<Canvas>();
            foreach (TextMeshProUGUI t in page.root.GetComponentsInChildren<TextMeshProUGUI>(true)) if (t.name == "Heading") page.heading = t;
            if (page.heading != null)
            {
                page.heading.enableAutoSizing = true;
                page.heading.fontSizeMax = page.heading.fontSize;
                page.heading.fontSizeMin = 40f;
            }
            page.root.SetActive(true);
        }
        else page.BuildPlain(parent);
        last = page;
        page.Say(heading, message);
        return page;
    }

    // Started in the editor from a scene where no loading page has been seen yet
    void BuildPlain(Transform parent)
    {
        root = new GameObject("Loading page", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(parent, false);
        Canvas = root.GetComponent<Canvas>();
        Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        Canvas.sortingOrder = Order;
        ScreenSettings.Fit(root.GetComponent<CanvasScaler>());
        Image back = CourseUI.Panel("Background", root.transform, new Color(0.11f, 0.16f, 0.13f), false);
        CourseUI.Stretch(back.rectTransform);
        Sprite forest = Resources.Load<Sprite>(ForestSprite);
        if (forest != null)
        {
            Image picture = CourseUI.Panel("Forest", back.transform, new Color(0.55f, 0.62f, 0.56f), false);
            picture.sprite = forest;
            AspectRatioFitter fit = picture.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = forest.rect.width / Mathf.Max(1f, forest.rect.height);
        }
        Color cream = new Color(0.96f, 0.94f, 0.86f);
        heading = CourseUI.Text("Heading", back.transform, "", 90, cream, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(heading.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1400f, 130f));
        plain = CourseUI.Text("Message", back.transform, "", 32, cream, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Place(plain.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -40f), new Vector2(1500f, 60f));
        LoadingSpinner.Add(back.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -140f), 40f, 14f, cream);
    }

    // Up (again), from the beginning
    public void Say(string big, string message)
    {
        if (root == null) return;
        last = this;    // (another page may have come and gone since)
        root.SetActive(true);
        if (heading != null) heading.text = big;
        Set(message, 0f);
    }

    public void Set(string text, float share)
    {
        if (root == null) return;
        text = text.Replace("\n", " ");
        if (text != said)
        {
            said = text;
            if (ui != null) ui.SetMessage(text);
            else plain.text = text;
        }
        if (ui != null && ui.slider != null) ui.slider.normalizedValue = Mathf.Clamp01(share);
    }

    public void Hide()
    {
        if (root != null) root.SetActive(false);
    }

    public void Close()
    {
        if (root != null) Object.Destroy(root);
        root = null;
    }
}
