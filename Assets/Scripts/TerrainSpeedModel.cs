using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

// How fast a runner is: ONE model for the whole game, the 2D race, the 3D run, the computer's routes and all times.
// (2026-12-29, Anders: "2D-farten ska vara lika snabb som 3D-farten. De ska vara alltid samma sak". They had their own top
// speeds and their own slopes before.) Never give one of them a speed or a slope of its own: change it here, for both.
//
// speed = Speed100 x the ground (the grid in 2D, RunTerrain in 3D: the same terrain sliders) x SlopeFactor x the card.
//
// The grid comes with a speed factor per cell and direction, made by an older script as
//   downhill: 1 + x        uphill: 1 / (1 + 2x)
// where x grows with the height difference to the neighbouring cell. The factors in the grid describe one consistent
// height model (going round any square adds up to zero, and diagonals are divided by their longer distance), with
// x = 5 x gradient. This turns x back into a gradient and works out a new factor from it with SlopeFactor.
// The ground's own slowness (forest, thicket, marsh) is still the grid's base speed; this factor is multiplied on top.
public static class TerrainSpeedModel
{
    // x in the grid's old factors is this many times the gradient (rise / run)
    public const float OldFactorPerGradient = 5f;

    // Real-life running speed (m/s) in white forest, flat, at the middle of every terrain slider, for a runner with 100
    // and for the player in 3D: 3:58 min/km (2026-11-19: was 3.4, then 3.8 in 3D; Anders expects about 6 min/km over a
    // whole course)
    public const float Speed100 = 4.2f;

    // What a base speed of 1 is without any scale, in m/s: 100 metres a real second, and the clock runs 20 times as fast
    const float UnscaledSpeed = 100f / PackRunning.GameSecondsPerSecond;

    // Every 2D speed is multiplied by this, so that a runner with 100 runs at Speed100, in the forest and on a sprint
    public const float RaceSpeedScale = Speed100 / UnscaledSpeed;

    // Arrays already converted, so a grid that is cached and loaded twice is not converted twice
    static readonly ConditionalWeakTable<float[,], object> converted = new ConditionalWeakTable<float[,], object>();

    // Replaces the old slope factors with the new model, cell by cell, using the ground of the cell the runner leaves
    public static void Apply(float[,] speedGrid, Dictionary<string, float[,]> slopeFactors)
    {
        if (speedGrid == null || slopeFactors == null)
        {
            return;
        }
        int rows = speedGrid.GetLength(0);
        int cols = speedGrid.GetLength(1);
        foreach (float[,] factors in slopeFactors.Values)
        {
            if (factors == null || converted.TryGetValue(factors, out _))
            {
                continue;
            }
            converted.Add(factors, null);
            for (int i = 0; i < rows; i++)
            {
                for (int j = 0; j < cols; j++)
                {
                    float ground = speedGrid[i, j];
                    if (ground <= 0.01f)
                    {
                        continue; // nobody runs here
                    }
                    factors[i, j] = Factor(GradientFromOldFactor(factors[i, j]), ground);
                }
            }
        }
    }

    // Factors that are already in the new model (made from heights), so Apply leaves them alone
    public static void MarkConverted(float[,] factors)
    {
        if (factors != null && !converted.TryGetValue(factors, out _))
        {
            converted.Add(factors, null);
        }
    }

    // Positive = uphill
    public static float GradientFromOldFactor(float oldFactor)
    {
        if (oldFactor >= 1f)
        {
            return -(oldFactor - 1f) / OldFactorPerGradient;
        }
        float x = (1f / Mathf.Max(oldFactor, 0.0001f) - 1f) / 2f;
        return x / OldFactorPerGradient;
    }

    // Speed compared with flat ground, for a gradient (positive = uphill) on ground with this grid speed
    public static float Factor(float gradient, float groundSpeed) => SlopeFactor(gradient, RoughOf(groundSpeed));

    // How rough ground of this grid speed is (RunTerrain.Ground.rough), which the grid does not know: 1 in white forest and
    // on anything quicker, 1.35 in light green, 1.55 in mid green, 1.7 in dark green
    static float RoughOf(float groundSpeed) => Table(groundSpeed, RoughSpeed, Rough);
    static readonly float[] RoughSpeed = { 0.35f, 0.45f, 0.70f, 0.80f, 1.00f };
    static readonly float[] Rough = { 1.70f, 1.55f, 1.35f, 1.30f, 1.00f };

    // Speed compared with flat ground on a slope (positive = uphill)
    public static float SlopeFactor(float gradient, float rough)
    {
        // Uphill (2026-12-17, Anders: the steepest hills went too fast, the middle ones too slow, the gentle ones a
        // little too slow too; it was the energy model, 0.3 from 30 % on): by hand, from a jog up a gentle rise to a
        // walk with the hands on the knees up the steepest
        if (gradient >= 0f) return Table(gradient, UpSlope, UpSpeed);
        // Downhill a little quicker on a gentle slope, then slower the steeper it is, more so in rough ground, but never a
        // crawl: a steep clear-cut slope downhill is still run at more than half speed (2026-11-19, Anders' test)
        float down = -gradient;
        // No quicker downhill in green (2026-12-20, Anders: in green nobody gets up speed)
        float gain = 1f - Mathf.Clamp01((rough - 1f) / 0.3f);
        if (down <= 0.08f) return 1f + down * gain;                              // up to 8 % quicker
        if (down <= 0.18f) return 1f + (0.08f - (down - 0.08f) * 0.8f) * gain;   // back to flat speed at 18 %
        // (2026-12-17, Anders: steep downhill a little too slow: 0.8 instead of 1.1 a step, never under 0.55)
        float steep = (down - 0.18f) * (0.8f + 0.5f * Mathf.Max(0f, rough - 1f));
        return Mathf.Max(0.55f, 1f - steep);
    }

    static readonly float[] UpSlope = { 0f, 0.05f, 0.10f, 0.15f, 0.20f, 0.30f, 0.40f, 0.55f, 0.80f };
    static readonly float[] UpSpeed = { 1f, 0.92f, 0.82f, 0.71f, 0.61f, 0.43f, 0.29f, 0.19f, 0.13f };

    static float Table(float x, float[] xs, float[] ys)
    {
        if (x <= xs[0]) return ys[0];
        for (int i = 1; i < xs.Length; i++)
            if (x <= xs[i]) return Mathf.Lerp(ys[i - 1], ys[i], (x - xs[i - 1]) / (xs[i] - xs[i - 1]));
        return ys[ys.Length - 1];
    }
}
