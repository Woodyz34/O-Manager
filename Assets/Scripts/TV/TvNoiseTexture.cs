using UnityEngine;
using UnityEngine.Experimental.Rendering;

// The small 3D picture of random values that the 3D world's shaders read their noise from (TvNoise.cginc): moss and
// lichen on the bark, patches on the rock, the grain of walls and roads. Working the same noise out for every pixel was
// more than half of what a pixel cost (2026-12-22). 64 cells a side, 256 kB, made once in a few milliseconds and always
// the same, so the world looks the same to every player.
public static class TvNoiseTexture
{
    public const int Cells = 64;    // (TvNoise.cginc divides by it)

    static Texture3D texture;
    static readonly int Name = Shader.PropertyToID("_TvNoise3D");

    // Called whenever a material of the 3D world is made
    public static void Ensure()
    {
        if (texture != null) return;
        texture = new Texture3D(Cells, Cells, Cells, GraphicsFormat.R8_UNorm, TextureCreationFlags.None)
        {
            name = "3D noise",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixelData(Values(), 0);
        texture.Apply(false, true);
        Shader.SetGlobalTexture(Name, texture);
    }

    static byte[] Values()
    {
        var values = new byte[Cells * Cells * Cells];
        uint x = 2463534242u;       // (xorshift)
        for (int i = 0; i < values.Length; i++)
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            values[i] = (byte)(x >> 11);
        }
        return values;
    }
}
