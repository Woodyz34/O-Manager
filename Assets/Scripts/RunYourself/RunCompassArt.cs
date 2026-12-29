using UnityEngine;

// The pictures of the thumb compass: the plate, the capsule and the needle, from Anders' own photo of 2026-12-29 (before that they
// were drawn in code and looked drawn beside the hand from the same photo). Docs/people/map_compass.py makes them. Made for the
// left thumb (the right one is the mirror image); millimetres from the place under the strap, the front up.
public static class RunCompassArt
{
    public const float PlateW = 63f, PlateH = 72f, OriginX = 13f, OriginY = 34f;
    public const float CapsuleX = 30.5f, CapsuleY = -9f, CapsuleD = 33f;
    // The capsule's picture has its shadow on the map round it
    public const float CapsulePicture = CapsuleD * 1.3f;
    public const float NeedleW = 7f, NeedleH = 28f;

    public static Texture2D Baseplate() => Load("CompassPlate");
    public static Texture2D Capsule() => Load("CompassCapsule");
    public static Texture2D Needle() => Load("CompassNeedle");

    static Texture2D Load(string name) => Resources.Load<Texture2D>("Hands/" + name);
}
