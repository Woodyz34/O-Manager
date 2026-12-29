using UnityEngine;
using UnityEngine.UI;

// The hand that holds the map (RunMap), from Anders' own photo of 2026-12-29: the thumb and the back of the hand on top of the
// map, the first finger's side behind it. Docs/people/map_hand.py makes the pictures from the photo. Not flat: the picture lies
// over the hand's own shape, so it turns like a hand while the map is lifted; held up it looks exactly as on the photo.
// Its origin is where the compass's capsule had its middle on the photo; 1 unit is 1 pixel of the photo.
[RequireComponent(typeof(CanvasRenderer))]
public class RunHandPicture : MaskableGraphic
{
    public const float W = 944f, H = 1224f;
    // The middle and the radius of the capsule on the photo, pixels from the upper left corner
    public const float CapsuleX = 732f, CapsuleY = 487f, CapsuleR = 176f;
    // The skin tone of the pictures (REF in map_hand.py)
    static readonly Color Skin = new Color(240f / 255f, 200f / 255f, 166f / 255f);

    // How high the hand is over the map there (9: all of it), a row for every 1/25 of the picture's height
    const float Most = 0.014f;
    static readonly string[] Shape =
    {
        "00000000001200000000", "00000000014520000000", "00000000025620000000", "00000000036520000000", "00000000046510000000",
        "00000000156410000000", "00003200366400000000", "00346510466300000000", "01577631576200000000", "01578754676200000000",
        "01688877886200000000", "02689988986100000000", "02799999985100000000", "02799999985000000000", "03799999985000000000",
        "03799999984000000000", "04899999973000000000", "04899999872000000000", "05899999861000000000", "16899999840000000000",
        "16899999730000000000", "16899999720000000000", "27999998610000000000", "27999998500000000000", "27999998400000000000",
        "37999997300000000000",
    };

    Texture picture;
    Vector3 eye;            // where the eyes are when the map is held up, in this picture's own units
    float over;             // how far this picture is behind the hand's own plane (OnMap), in the same units
    float high;             // Most, in the same units (0: flat)

    public override Texture mainTexture => picture != null ? picture : s_WhiteTexture;

    // Where the thumb's picture lies, in front of the sheet. One behind the sheet is drawn as large as if it lay there too, so the two
    // meet without a step at the hand's edge
    public const float OnMap = -0.002f;

    // The colour that makes the pictures' skin this skin
    public static Color Tint(Color skin) => new Color(Mathf.Min(1f, skin.r / Skin.r), Mathf.Min(1f, skin.g / Skin.g), Mathf.Min(1f, skin.b / Skin.b));

    // order: where in the drawing order (the paper is 5, the compass 10). size: metres for a pixel. eyes: in the parent's space
    public static RunHandPicture Make(string name, Transform parent, Camera cam, string file, int order, float size, bool mirrored, float z, bool raised, Vector3 eyes)
    {
        Canvas canvas = new GameObject(name, typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;
        RectTransform rect = (RectTransform)canvas.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(W, H);
        rect.pivot = new Vector2(CapsuleX / W, 1f - CapsuleY / H);
        rect.localScale = new Vector3(mirrored ? -size : size, size, size);
        rect.localPosition = new Vector3(0f, 0f, z);
        rect.localRotation = Quaternion.identity;
        canvas.overrideSorting = true;
        canvas.sortingOrder = order;
        RunHandPicture p = new GameObject(file).AddComponent<RunHandPicture>();
        p.transform.SetParent(rect, false);
        p.rectTransform.pivot = rect.pivot;
        CourseUI.Stretch(p.rectTransform);
        p.raycastTarget = false;
        p.picture = Resources.Load<Texture2D>("Hands/" + file);
        p.eye = new Vector3((mirrored ? -eyes.x : eyes.x) / size, eyes.y / size, (eyes.z - z) / size);
        p.over = (z - OnMap) / size;
        p.high = raised ? Most / size : 0f;
        p.SetAllDirty();
        return p;
    }

    static float Height(int row, int column) => (Shape[Mathf.Clamp(row, 0, Shape.Length - 1)][Mathf.Clamp(column, 0, 19)] - '0') / 9f;

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (picture == null) return;
        const int Columns = 20, Rows = 26;
        for (int r = 0; r <= Rows; r++)
            for (int c = 0; c <= Columns; c++)
            {
                float u = c / (float)Columns, v = r / (float)Rows;
                var at = new Vector3(u * W - CapsuleX, CapsuleY - v * H, 0f);
                if (over > 0f && eye.z < -over - 1f)
                {
                    float k = -eye.z / (-over - eye.z);
                    at = new Vector3(eye.x + (at.x - eye.x) * k, eye.y + (at.y - eye.y) * k, 0f);
                }
                float h = high * (Height(r - 1, c - 1) + Height(r - 1, c) + Height(r, c - 1) + Height(r, c)) * 0.25f;
                // Nearer the eyes, along the line of sight: held up the picture is the photo's
                if (eye.z < -1f) at += (eye - at) * (h / -eye.z);
                vh.AddVert(at, color, new Vector2(u, 1f - v));
            }
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
            {
                int a = r * (Columns + 1) + c, b = a + Columns + 1;
                vh.AddTriangle(a, a + 1, b + 1);
                vh.AddTriangle(a, b + 1, b);
            }
    }
}
