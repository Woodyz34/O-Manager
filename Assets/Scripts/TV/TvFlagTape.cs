using System;

// Strips of reflector tape on the controls at Night-O (2026-12-31, Anders: "inte hela kontrollen är reflex, utan bara några
// stripes", to be turned on or off by the host: ExtraMode.Reflectors). Their colour tells the shader what they are
// (TvIsTape in TvNight.cginc), so they are only put on when the race is at night.
public static class TvFlagTape
{
    public enum Kind : byte
    {
        None,
        Bands,      // a thin band round the top of the flag and one round the bottom
        Slash,      // one along the line between the white and the orange
        Corners,    // one down each of the three corners
        Pole,       // three rings on the stand, none on the flag
        Patch       // a small square in the middle of each side
    }

    // The one the game has
    public const Kind Chosen = Kind.Bands;

    static readonly TvColor Tape = TvColor.Hex("#b08fd6");
    const float Low = 0.55f, High = 0.85f;      // the cloth, as in TvWorldBuilder.FlagShape

    // r: from the stand to the flag's corners
    public static void Add(TvShapeBuilder b, Kind kind, float r)
    {
        if (kind == Kind.None) return;
        if (kind == Kind.Pole)
        {
            for (int i = 0; i < 3; i++) b.Tube(0.026f, 0.026f, 0.07f, 0.15f + i * 0.13f, 8, Tape);
            return;
        }
        r *= 1.06f;     // just outside the cloth
        for (int i = 0; i < 3; i++)
        {
            double t0 = i * 2.094395, t1 = t0 + 2.094395;
            float x0 = (float)Math.Cos(t0) * r, z0 = (float)Math.Sin(t0) * r, x1 = (float)Math.Cos(t1) * r, z1 = (float)Math.Sin(t1) * r;
            // A four-cornered piece of the side: along it (0 - 1) and up (metres), its corners in order round it
            void Piece(float ua, float ya, float ub, float yb, float uc, float yc, float ud, float yd)
            {
                float X(float u) => x0 + (x1 - x0) * u;
                float Z(float u) => z0 + (z1 - z0) * u;
                b.Triangle(X(ua), ya, Z(ua), X(ub), yb, Z(ub), X(uc), yc, Z(uc), 0f, 0.7f, 0f, Tape);
                b.Triangle(X(ua), ya, Z(ua), X(uc), yc, Z(uc), X(ud), yd, Z(ud), 0f, 0.7f, 0f, Tape);
            }
            void Flat(float ua, float ub, float ya, float yb) => Piece(ua, ya, ub, ya, ub, yb, ua, yb);
            switch (kind)
            {
                case Kind.Bands:
                    Flat(0f, 1f, High - 0.055f, High - 0.01f);
                    Flat(0f, 1f, Low + 0.01f, Low + 0.055f);
                    break;
                case Kind.Slash:
                {
                    // (from the lower corner at 0 to the upper at 1, as the colours meet)
                    const float w = 0.032f;
                    Piece(0f, Low, w / 0.3f, Low, 1f, High - w, 1f, High);
                    Piece(0f, Low, 1f, High, 1f - w / 0.3f, High, 0f, Low + w);
                    break;
                }
                case Kind.Corners:
                    Flat(0f, 0.11f, Low, High);
                    Flat(0.89f, 1f, Low, High);
                    break;
                case Kind.Patch:
                    Flat(0.36f, 0.64f, 0.658f, 0.742f);
                    break;
            }
        }
    }
}
