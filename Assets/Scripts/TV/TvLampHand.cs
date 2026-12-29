using System;

// How the matchbox lies in the player's hand (Night-O, 2026-12-28; RunSessionLamp). The hands that hold the lamps: RunHand before
// one's own eyes, TvHandGrip for the runners the others see.
public static class TvLampHand
{
    // How the box lies before the eyes: the lid seen from above and behind, the far end pointing inwards and away
    public static void BoxLies(int i, out V3 along, out V3 up)
    {
        float inward = i == 0 ? 1f : -1f;
        up = new V3(0.05f * inward, 0.82f, -0.55f).Normalized;
        along = V3.ProjectOnPlane(new V3(0.72f * inward, 0.2f, 0.7f), up).Normalized;
    }
}
