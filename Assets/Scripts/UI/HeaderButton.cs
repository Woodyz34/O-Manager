using System;
using UnityEngine;
using UnityEngine.UI;

// The columns of the bar at the top of the lobby and the single player page (runner pool, game mode, course) can be clicked
// to change what they show (2026-12-29, Anders). A soft green shade under the mouse shows it.
public static class HeaderButton
{
    // Before the column's hover text is added: the shade is what the mouse is caught by
    public static void Add(Transform column, Action click)
    {
        if (column == null || column.GetComponent<Button>() != null) return;
        Button button = column.gameObject.AddComponent<Button>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        if (column.GetComponent<Graphic>() == null)
        {
            // (a child of its own, a little outside the texts, so that the column's layout is not touched)
            Image shade = CourseUI.Panel("Shade", column, CourseUI.Forest);
            shade.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            shade.transform.SetAsFirstSibling();
            CourseUI.Stretch(shade.rectTransform, -12, -12, -4, -4);
            button.targetGraphic = shade;
            ColorBlock colors = button.colors;
            colors.normalColor = colors.selectedColor = colors.disabledColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.16f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.3f);
            button.colors = colors;
        }
        else button.transition = Selectable.Transition.None;
        button.onClick.AddListener(() => click());
    }
}
