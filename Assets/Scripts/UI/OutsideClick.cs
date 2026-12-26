using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Closes a pop-up when the player clicks outside its card (2026-12-26, Anders: every pop-up in the game). It lies behind
// the card, over the whole screen, so what is behind the pop-up is never clicked by the same click.
public class OutsideClick : MonoBehaviour, IPointerClickHandler
{
    RectTransform card;
    Action close;

    // window: what covers the screen behind the card (or the card itself, with beyond = how far past its edges the
    // clicks count). close: the same as the pop-up's own Close or Cancel button.
    public static void Add(Transform window, RectTransform card, Action close, float beyond = 0f)
    {
        RectTransform rect = CourseUI.Rect("Outside", window);
        CourseUI.Stretch(rect, -beyond, -beyond, -beyond, -beyond);
        rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0.001f);
        rect.SetAsFirstSibling();
        OutsideClick outside = rect.gameObject.AddComponent<OutsideClick>();
        outside.card = card;
        outside.close = close;
    }

    // Pressed and let go outside the card: marking text in a field and letting go beside the card is not a click there
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || eventData.dragging) return;
        if (card != null && (RectTransformUtility.RectangleContainsScreenPoint(card, eventData.pressPosition, eventData.pressEventCamera)
                             || RectTransformUtility.RectangleContainsScreenPoint(card, eventData.position, eventData.pressEventCamera))) return;
        close?.Invoke();
    }
}
