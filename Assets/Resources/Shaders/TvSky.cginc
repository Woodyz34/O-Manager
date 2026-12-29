// The sky of the run-yourself world (2026-12-28, Anders: "bättre och mer realistisk himmel med moln ... en sol då från den
// riktningen som man får skuggor"): the blue, the sun where the shadows come from, and the clouds, which TvSkyClouds.shader
// paints into a picture a small part at a time (RunSky.cs). Used by the sky itself (TvSky.shader) and by what mirrors it (the
// water, the windows). Comes after TvNight.cginc, which has _TvSkySun and the haze (TvHaze) that the fog and the foot of the
// sky share. All colours are linear and as they are shown (the 3D world's own have been through TvTone already).
#ifndef TV_SKY_INCLUDED
#define TV_SKY_INCLUDED

// Two pictures of the whole sky dome, the earlier and the later: rgb the clouds' light, a the share of the sky behind that
// shows through them. The middle is straight up, the rim the horizon (stereographic, so nothing is torn or squeezed)
sampler2D _TvCloudsA, _TvCloudsB;
float4 _TvCloudsMix;    // x: how far from A to B; y: 1 when there are clouds; z, w: seconds since A and B were painted
float4 _TvCloudsWind;   // xz: how far the clouds go in a second, in cloud heights

float2 TvDomeAt (float3 d)
{
    return d.xz / (1.0 + max(d.y, 0.0)) * 0.5 + 0.5;
}

// The way to where the cloud seen in a direction was some seconds ago
float3 TvCloudWas (float3 d, float seconds)
{
    float low = max(d.y, 0.02);
    return normalize(float3(d.x - _TvCloudsWind.x * seconds * low, d.y, d.z - _TvCloudsWind.z * seconds * low));
}

half4 TvClouds (float3 d)
{
    half4 a = tex2Dlod(_TvCloudsA, float4(TvDomeAt(TvCloudWas(d, _TvCloudsMix.z)), 0.0, 0.0));
    half4 b = tex2Dlod(_TvCloudsB, float4(TvDomeAt(TvCloudWas(d, _TvCloudsMix.w)), 0.0, 0.0));
    return lerp(a, b, _TvCloudsMix.x);
}

// The sky without clouds; d: unit, night: 0 day, 1 night
half3 TvClearSky (float3 d, half night)
{
    float el = max(d.y, 0.0);
    half3 day = lerp(half3(0.33, 0.53, 0.78), half3(0.105, 0.255, 0.56), smoothstep(0.12, 0.95, el));
    float c = saturate(dot(d, _TvSkySun.xyz));
    float c2 = c * c, c4 = c2 * c2;
    // paler all round the sun
    day += half3(0.23, 0.24, 0.19) * (c4 * 0.45) + half3(0.52, 0.48, 0.38) * (pow(c, 48.0) * 0.45);
    half3 dark = lerp(TV_NIGHT_FOG * 1.6, lerp(half3(0.0006, 0.0010, 0.0024), half3(0.0016, 0.0026, 0.0062), _TvNightLift), smoothstep(0.0, 0.7, el));
    return lerp(TvHaze(night, d), lerp(day, dark, night), smoothstep(0.015, 0.24, el));
}

// The light that TvTone turns into a shown colour (its curve the other way): for what is mirrored in a surface whose own light
// goes through TvTone afterwards
half3 TvUntone (half3 shown)
{
    float3 y = clamp(shown, 0.0, 0.97);
    y = lerp(dot(y, float3(0.25, 0.60, 0.15)), y, 0.75);        // (its colours come out stronger on the other side)
    float3 a = 1.0 - 0.983729 * y, b = 0.0245786 - 0.4329510 * y, c = 0.000090537 + 0.238081 * y;
    return (sqrt(b * b + 4.0 * a * c) - b) / (2.0 * a) * (0.6 / 1.05);
}

// The whole sky in a direction, but for the sun's (or the moon's) own disc and the stars
// through: how much of what is behind the clouds shows
half3 TvSkyIn (float3 d, half night, out half through)
{
    half3 sky = TvClearSky(d, night);
    through = 1.0;
    UNITY_BRANCH
    if (_TvCloudsMix.y > 0.5)
    {
        half4 cloud = TvClouds(d);
        // (they melt into the haze low over the horizon, where the forest's own edge is)
        half seen = smoothstep(0.025, 0.13, d.y);
        through = 1.0 - (1.0 - cloud.a) * seen;
        sky = sky * through + cloud.rgb * (seen * lerp(1.0, lerp(0.007, 0.022, _TvNightLift), night));
    }
    return sky;
}

#endif
