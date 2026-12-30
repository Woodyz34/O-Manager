using System;

// The pictures of the town's walls, roofs and paving (Resources/Textures/TvTownAtlas.png, painted by Docs/town_atlas.py:
// 4 x 4 tiles of 512 px, each with 16 px padding), and the numbers that tell the shader TvTownLit to draw windows and
// doors on a plain rectangle of wall (2026-12-22, Anders: finer houses that are cheaper to draw). The styles' sizes are in
// the shader; keep the two in step.
public static class TvTownAtlas
{
    public const int PerSide = 4;
    public const float Padding = 16f / 512f;

    public const int Plaster = 0, Brick = 1, Boards = 2, LapBoards = 3, Concrete = 4, Metal = 5, Rubble = 6, Granite = 7,
        Pantiles = 8, SeamMetal = 9, Felt = 10, Slate = 11, BarrelTiles = 12, Slabs = 13, Setts = 14, Planks = 15;

    // Metres one picture covers
    static readonly float[] Sizes = { 3f, 1.92f, 1.92f, 1.92f, 3f, 2f, 2f, 1.6f, 2.0f, 2.4f, 3f, 2.4f, 2.0f, 2.4f, 1.6f, 1.2f };
    public static float Size(int tile) => Sizes[tile];

    // Windows
    public const int TownWindow = 0, VillaWindow = 1, FlatWindow = 2, SchoolWindow = 3, HallWindow = 4, OldWindow = 5, ShopWindow = 6,
        TallWindow = 7, BalconyWindow = 8, HomeWindow = 9;
    // Doors: one rectangle each, frame and all
    public const int PanelDoor = 10, GlassDoor = 11, ShopDoor = 12, GarageDoor = 13, PlankDoor = 14;
    // A glass door in an old stone house, out to a small balcony
    public const int OldBalcony = 15;

    // No picture but leaves the shader works out: a clipped hedge, a shrub
    public const int Leaves = 16;
    // An iron railing 0.95 m high, see-through between its bars (u, v in metres; its second number 1: an old one with rings)
    public const int Railing = 17;
    // A painted board over a shop (2026-12-23): u, v = 0..1 over the word's own field, more outside it; its second number
    // is the word (Resources/Textures/TvTownSigns.png, painted by Docs/town_signs.py)
    public const int Sign = 18;
    // A church's arched window and a belfry's louvred opening (u, v in metres from the middle of the sill, a band of stone
    // 0.16 m round it, nothing outside that; the second number: its width and height), and a clock face (u, v = -1..1; the
    // second number: the hour)
    public const int ArchWindow = 19, Louvres = 20, Clock = 21;
    public const int NordicWords = 24, Words = 32;

    // What the shop under each of those signs sells, for its windows (2026-12-30; TvRooms.cginc has the numbers): 1 bread,
    // 2 a café, 3 books, 4 flowers, 5 shoes, 6 clothes, 7 a hairdresser, 8 ice cream, 9 clocks, 10 bicycles, 11 toys,
    // 12 music, 13 sport and maps, 14 spectacles, 15 old things and tools
    static readonly byte[] ShopSells = { 1, 2, 3, 4, 5, 7, 8, 1, 9, 10, 6, 15, 2, 11, 14, 15, 12, 13, 6, 2, 2, 6, 13, 9, 1, 2, 2, 3, 4, 14, 15, 2 };
    // Added to the count of a shop's windows, so that the shader knows what stands in them
    public static float ShopOf(int word) => 64f * ShopSells[word];
    public static int SellsOf(int word) => ShopSells[word];

    // How high over its storey's floor a window's sill lies (the shader's own table)
    public static float SillOf(int style) => style == VillaWindow || style == FlatWindow ? 0.9f : style == OldWindow ? 0.8f : style == TallWindow ? 0.75f : style == HomeWindow ? 1f : 0.85f;

    // The frames' paint
    public const int White = 1, Cream = 2, Black = 3, Green = 4, Brown = 5, Blue = 6, Red = 7;

    // The number of a storey of wall with windows, or of a door. house: 0..15, the house's own. A whole number under
    // 65 536: a corner carries it in 16 bits (TvWorldView.TexturedCorner)
    public static float Panel(int wall, int style, int frame, int house) => 32768 + wall + 16 * style + 256 * frame + 2048 * (house & 15);

    // Its second number: the window step (2 cm) and the storey height (5 cm), or a door's width and height
    public static float Measure(float across, float up) => (float)Math.Round(Math.Min(across, 10.2f) * 50f) * 128f + (float)Math.Round(Math.Min(up, 6.3f) * 20f);

    // The two numbers as the corners carry them: -1 (no picture) .. 16 one step up, so 0 is no picture
    public static ushort Pack(float code) => (ushort)(code < 32768f ? code + 1.5f : code + 0.5f);
    public static ushort PackMeasure(float measure) => (ushort)(measure + 0.5f);
}
