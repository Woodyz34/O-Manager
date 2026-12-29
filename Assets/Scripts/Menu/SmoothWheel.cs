using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Every notch of the mouse wheel moves a list the same distance, and the list glides there instead of jumping
// (2026-12-28, Anders: sometimes the first step went very far, then slowly). Before, a fast spin raised the list's
// scrollSensitivity up to 5 times, and it was put back only after the next spin's first notch had already used it. Now the
// ScrollRect's own wheel is off (scrollSensitivity 0) and this moves the list. A long list is crossed quickly with
// its bar (FastScroll) or by spinning on: the notches add up while it glides.
public class SmoothWheel : MonoBehaviour, IScrollHandler
{
    const float Step = 130f;       // canvas pixels a notch
    const float Glide = 16f;       // how quickly it gets there: about 0.15 s for most of the way
    const float MostNotches = 3f;  // in one frame: a touchpad or a free-running wheel can send many at once

    ScrollRect scroll;
    float step = Step;
    bool gliding;
    float target;      // pixels from the top (or from the left end of a list that only goes sideways)
    float last;        // where this left the list: somewhere else now = the bar, a key or a drag moved it

    public static SmoothWheel Add(ScrollRect scroll, float step = 0f)
    {
        if (scroll == null) return null;
        SmoothWheel wheel = scroll.GetComponent<SmoothWheel>();
        if (wheel == null) wheel = scroll.gameObject.AddComponent<SmoothWheel>();
        wheel.scroll = scroll;
        if (step > 0f) wheel.step = step;
        scroll.scrollSensitivity = 0f;
        return wheel;
    }

    bool Sideways => !scroll.vertical;

    // How much of the list does not fit
    float Hidden
    {
        get
        {
            if (scroll.content == null) return 0f;
            Rect view = (scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform).rect;
            return Sideways ? scroll.content.rect.width - view.width : scroll.content.rect.height - view.height;
        }
    }

    float At(float hidden) => (Sideways ? scroll.horizontalNormalizedPosition : 1f - scroll.verticalNormalizedPosition) * hidden;

    public void OnScroll(PointerEventData data)
    {
        if (scroll == null || !scroll.isActiveAndEnabled) return;
        float notches = Mathf.Clamp(Input.mouseScrollDelta.y, -MostNotches, MostNotches);
        float hidden = Hidden;
        if (notches == 0f || hidden <= 0f) return;
        float now = At(hidden);
        // Turned the other way: from where it is, not from where it was going
        if (!gliding || (target - now) * -notches < 0f) target = now;
        target = Mathf.Clamp(target - notches * step, 0f, hidden);
        last = now;
        gliding = true;
        scroll.StopMovement();
    }

    public bool Gliding => gliding;

    // Glides to a place in the list: pixels from its top
    public void GoTo(float place)
    {
        float hidden = scroll != null ? Hidden : 0f;
        if (hidden <= 0f) return;
        target = Mathf.Clamp(place, 0f, hidden);
        last = At(hidden);
        gliding = true;
        scroll.StopMovement();
    }

    void Update()
    {
        if (!gliding) return;
        float hidden = scroll != null ? Hidden : 0f;
        if (hidden <= 0f)
        {
            gliding = false;
            return;
        }
        float now = At(hidden);
        if (Mathf.Abs(now - last) > 3f)
        {
            gliding = false;
            return;
        }
        target = Mathf.Min(target, hidden);
        float next = Mathf.Lerp(now, target, 1f - Mathf.Exp(-Glide * Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
        if (Mathf.Abs(target - next) < 0.5f)
        {
            next = target;
            gliding = false;
        }
        if (Sideways) scroll.horizontalNormalizedPosition = next / hidden;
        else scroll.verticalNormalizedPosition = 1f - next / hidden;
        last = next;
    }

    void OnDisable() => gliding = false;
}
