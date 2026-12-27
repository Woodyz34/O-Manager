using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// One button shape everywhere (2026-12-06): the round pill (like the money pill and the lobby's Choose course /
// Runner pool buttons). Buttons made in the scenes or in code with a sharp-cornered or slightly rounded square
// look get the pill shape at runtime. Icon buttons, swatches, list rows, tiles and card-sized buttons keep their look.
public class ButtonShape : MonoBehaviour
{
    const float MinHeight = 36f;
    const float MaxHeight = 110f;
    const float MinAspect = 1.4f;

    static ButtonShape instance;
    float nextCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Button shape");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ButtonShape>();
    }

    void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }
    void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) { nextCheck = 0f; }

    void Update()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.5f;
        // Not in a 3D race: searches there are expensive on big maps (see ScreenSettings)
        if (RunSession.Active != null) return;
        CourseUISkin skin = CourseUI.Skin;
        if (skin == null || skin.pill == null) return;
        foreach (Button button in FindObjectsByType<Button>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            Apply(button, skin.pill, skin.rounded);
        }
    }

    static void Apply(Button button, Sprite pill, Sprite rounded)
    {
        Image image = button.targetGraphic as Image;
        if (image == null) image = button.GetComponent<Image>();
        if (image == null || image.sprite == pill) return;
        if (image.color.a < 0.5f || button.GetComponent<KeepShape>() != null) return;
        // Only the old shapes: no picture, Unity's built-in square, or the game's rounded square
        Sprite sprite = image.sprite;
        bool oldShape = sprite == null || sprite == rounded || sprite.name == "UISprite" || sprite.name == "ui_rounded";
        if (!oldShape) return;
        if (button.GetComponentInChildren<TMP_Text>(true) == null) return;   // icon buttons, dim backdrops and swatches have no label
        if (button.GetComponentInParent<ScrollRect>() != null) return;       // rows in lists stay rows
        RectTransform rect = (RectTransform)image.transform;
        float height = rect.rect.height;
        float width = rect.rect.width;
        if (height < MinHeight || height > MaxHeight || width < height * MinAspect) return;
        image.sprite = pill;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 128f / height;
    }
}
