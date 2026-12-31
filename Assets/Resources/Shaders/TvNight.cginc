// Night-O (2026-12-06, Anders: run at night with a headlamp, in the forest and in a town with lit houses and street
// lamps). Shared by the 3D world's shaders (TvVertexLit, TvAtlasLit, TvImpostor). Everything here is set from the game
// as global shader values (TV/NightLight.cs); when nothing has set them they are 0 and the world is lit by day as before.
//  - _TvNight: 0 day, 1 night. At night the sun becomes a faint moon, the sky light a dim blue, and the fog and the sky
//    nearly black, so only what the lamps light is seen.
//  - _TvLampPos / _TvLampDir: the player's own headlamp (at the eyes, pointing where they look, a little down).
//  - _TvLightPos / _TvLightCol / _TvLightDir: up to 16 more lights round the camera (the other runners' headlamps),
//    _TvLightCount of them.
//  - _TvStreetMap: the town's street lamps, all of them out to the end of sight (2026-12-26, Anders: they lit up as one
//    came near, and lit the street almost as by day). A map from above: which two lamps stand nearest each place.
//  - Glowing things (TvGlowColor): a street lamp's glass and a lit window shine by themselves at night.
// Each shader defines TV_SUN, TV_SKY_LIGHT, TV_GROUND_LIGHT and TV_FOG (the day's) before including this file.
#ifndef TV_NIGHT_INCLUDED
#define TV_NIGHT_INCLUDED

#define TV_NIGHT_LIGHTS 16

float _TvNight;
float4 _TvLampPos;      // xyz: where; w: strength (0 = no lamp)
float4 _TvLampDir;      // xyz: the way it points; w: cos of the edge of its beam; below -1.5: it lights all round (a lantern, a match)
float4 _TvLampCol;      // rgb: its colour; w: how far it reaches (m) (NightLamps.cs: every player chooses a lamp)
// 0: the runner's own eyes, in the dark but for the lamps. 1: a TV camera, which sees a little more than an eye does
float _TvNightLift;
// 1: the player's lamp is also a real Unity spot light (with shadows, run yourself), which lights everything drawn the
// ordinary way in the shaders' lamp pass; here it then only lights the copies drawn many at a time (trees,
// undergrowth, street things: Graphics.RenderMeshInstanced), which that pass does not reach (2026-12-07, Anders: the
// plants and trees were black in the lamp's light while the stones shone)
float _TvLampReal;
float _TvLightCount;
float4 _TvLightPos[TV_NIGHT_LIGHTS];    // xyz: where; w: how far it reaches (m)
float4 _TvLightCol[TV_NIGHT_LIGHTS];    // rgb: colour times strength; w: 0 = all round, 1 = a headlamp (a beam), 2 = a
                                        // beam that is also a real spot light (counted only for the instanced copies)
float4 _TvLightDir[TV_NIGHT_LIGHTS];    // a headlamp's way (xyz) and the cos of its beam's edge (w)

// The street lamps from above, point sampled. The lower half: the lamp nearest each square, the upper half the next
// nearest: xyz from the square's middle (at the map's height) to the lamp, w 1 (0: no lamp in reach)
sampler2D _TvStreetMap;
float4 _TvStreetAt;     // the map's corner (x, z), its height (y as z here), squares a metre (w; 0: no street lamps)
float4 _TvStreetCol;    // rgb: colour times strength; w: how far one lamp reaches (m)
#define TV_STREET_SQUARES 256.0

// The night's own light (linear): a faint, cold moon, a dim sky, and black fog with a touch of blue
// (2026-12-28, Anders: without a lamp one should see only two or three metres; the moon let one run without any)
#define TV_NIGHT_MOON lerp(half3(0.0036, 0.0045, 0.0072), half3(0.030, 0.036, 0.055), _TvNightLift)
#define TV_NIGHT_SKY lerp(half3(0.0016, 0.0021, 0.0038), half3(0.012, 0.016, 0.028), _TvNightLift)
#define TV_NIGHT_FOG lerp(half3(0.0010, 0.0016, 0.0035), half3(0.0033, 0.0052, 0.011), _TvNightLift)
// What eyes used to the dark make out right round the runner: gone at TV_NIGHT_SEEN metres
// (2026-12-28, Anders: with the match out every straw of grass was seen; one should only just make out that there is a tree.
// So without a lamp of one's own there is about a quarter of it left; with one lit it is as he liked it)
// (later the same day: still too light looking straight down: a good deal less, and least of all on the ground)
// (2026-12-29, Anders: looking straight down the ground was still seen far too well, also beside a torch's beam, as a cylinder
// of light round him: now a soft glow that thins out all the way from the eyes, and very little of it on the ground. A beam
// lights only where it points: beside it there is a faint glow, little more than without a lamp. A flame lights all round, as he liked it)
// (later the same day: a little too dark now without any lamp, and a match gave too much light. The glow is a ball round the
// eyes, the same distance every way; a flame's light is a ball round the flame itself (TvLampLight), so little of it comes from here)
#define TV_NIGHT_FLAME (saturate(_TvLampPos.w) * (_TvLampDir.w < -1.5 ? 1.0 : 0.17))
#define TV_NIGHT_NEAR lerp(half3(0.190, 0.214, 0.274), half3(0.170, 0.185, 0.220), TV_NIGHT_FLAME)
#define TV_NIGHT_GROUND lerp(-0.16, 0.0, TV_NIGHT_FLAME)
#define TV_NIGHT_SEEN 4.0
#define TV_NIGHT_SOFT lerp(2.0, 2.2, TV_NIGHT_FLAME)
// What glows at night: a street lamp's glass, and the warm light out of a lit window
#define TV_GLOW_LAMP half3(4.0, 3.2, 2.0)
#define TV_GLOW_WINDOW half3(1.7, 1.15, 0.55)

half TvNightNow(half dayAlways)
{
    return _TvNight * (1.0 - dayAlways);
}

half3 TvSunNow(half night)
{
    return lerp(TV_SUN, TV_NIGHT_MOON, night);
}

// The light in the shade of the run-yourself forest by day (RunWorld.SetFogs, 2026-12-30, against Anders' photos: his forest
// floor was about twice as light as ours). How much more light than the plain sky gives; 0 in towns, at the TV controls and
// for everything at night. The same on every graphics level, so nobody sees more than another
float _TvWoodLight;

half3 TvAmbientNow(half up, half night)
{
    half3 day = lerp(TV_GROUND_LIGHT, TV_SKY_LIGHT, up);
    // (it has come through the crowns, so it is less blue than the sky; what lights the undersides comes up from the ground)
    day += _TvWoodLight * lerp(half3(0.19, 0.17, 0.11), half3(0.70, 0.71, 0.66), up);
    return lerp(day, lerp(half3(0, 0, 0), TV_NIGHT_SKY, up), night);
}

half3 TvFogNow(half night)
{
    return lerp(TV_FOG, TV_NIGHT_FOG, night);
}

// The run-yourself world's drawn sky (RunSky.cs, TvSky.cginc, 2026-12-28). xyz: towards the sun, w: 1 when there is one;
// all 0 on Low and at the TV controls, where the sky is one plain colour as before
float4 _TvSkySun;
// 1 while a picture is drawn that Ultra goes on working on (RunFine, TvFine.shader): the metres to what is seen are then
// left in the picture's alpha
float _TvFine;

// The fog's colour the way one looks (way: from the eyes, any length): warmer and lighter towards the sun, a little bluer away
// from it. The foot of the sky has the same colour, so the end of the world never shows as a line
half3 TvHaze(half night, float3 way)
{
    half3 fog = TvFogNow(night);
    UNITY_BRANCH
    if (_TvSkySun.w > 0.5)
    {
        half s = dot(way, _TvSkySun.xyz) * rsqrt(max(dot(way, way), 1e-8)) * 0.5 + 0.5;
        s *= s;
        s *= s;
        fog *= lerp(half3(1.0, 1.0, 1.0), lerp(half3(0.90, 0.95, 1.02), half3(1.46, 1.23, 1.08), s), 1.0 - night);
    }
    return fog;
}

// The thin mist between the trunks of a forest (RunWorld.SetFogs, 2026-12-28, Anders: he missed the misty feeling of the first
// pictures once he had set a long view). x: how much of it (0: none, as at the TV controls), y: over how many metres it
// builds up, z: how high up it thins out (m). The same on every graphics level, so nobody sees further than another
float4 _TvMist;

// The edge of the map (2026-12-31, Anders: "det som jag har ritat in är kanten av världen", and beyond it lies fog): _TvEdge is
// the rectangle _TvEdgeTex covers in the scene (x, z of its corners: min x, min z, max x, max z); the picture holds how far
// inside the map's edge a place lies, 1 at _TvEdgeFog.x metres or more, 0 at the edge and outside. _TvEdgeFog: y..z the
// metres from the eyes over which the edge fog comes in, w 1 when on (0: none, as at the TV controls). RunWorld.SetFogs.
float4 _TvEdge;
float4 _TvEdgeFog;
sampler2D _TvEdgeTex;

// How much of what is seen the fog takes: the mist, and the thicker fog where the world ends (from start to end metres),
// and by the map's edge. way: from the eyes to it, in metres
float TvFogOver(float start, float end, float depth, float3 way, half night)
{
    float far = smoothstep(start, end, depth);
    UNITY_BRANCH
    if (_TvEdgeFog.w > 0.5)
    {
        float2 uv = (_WorldSpaceCameraPos.xz + way.xz - _TvEdge.xy) / max(_TvEdge.zw - _TvEdge.xy, float2(1.0, 1.0));
        float inside = tex2Dlod(_TvEdgeTex, float4(saturate(uv), 0.0, 0.0)).r;
        // (what is close to the eyes stays clear, so a runner by the edge still sees the ground at his feet)
        float edge = (1.0 - smoothstep(0.0, 1.0, inside)) * smoothstep(_TvEdgeFog.y, _TvEdgeFog.z, depth);
        far = max(far, edge);
    }
    UNITY_BRANCH
    if (_TvMist.x > 0.001)
    {
        // It lies along the ground: looking up into the crowns there is less and less of it on the way
        float up = clamp(way.y / _TvMist.z, 0.02, 12.0);
        float air = length(way) * (1.0 - exp(-up)) / up;
        float s = dot(way, _TvSkySun.xyz) * rsqrt(max(dot(way, way), 1e-8)) * 0.5 + 0.5;     // 1 towards the sun
        float mist = _TvMist.x * (0.55 + 0.75 * s * s * s) * (1.0 - exp(-air / _TvMist.y)) * (1.0 - night);
        far = 1.0 - (1.0 - far) * (1.0 - saturate(mist));
    }
    return far;
}

// What a solid thing leaves in the picture's alpha
float TvAlphaOut(float depth)
{
    return _TvFine > 0.5 ? max(depth, 0.01) : 1.0;
}

// A street lamp's glass (TvCityShapes "Glow" #fff0b8, give or take the few per cent a side is shaded): read from the
// corner's own colour as written (sRGB), before any picture or grain
bool TvIsLampGlass(half3 raw)
{
    return raw.r > 0.9 && raw.g > 0.83 && raw.g < raw.r && raw.b > 0.6 && raw.b < 0.8 && raw.r - raw.b > 0.18;
}

// A lit window of the small ready-made houses (TvCityShapes.WindowRow: warm glass behind a curtain, #d9c9a0)
bool TvIsWarmWindow(half3 raw)
{
    half3 d = abs(raw - half3(0.851, 0.788, 0.627));
    return max(d.r, max(d.g, d.b)) < 0.045;
}

// How much light falls on a point from one lamp: dist² fall-off, a soft end at its reach, and a beam when it is a
// headlamp (a hot middle, a soft edge and a little spill round it)
half3 TvLampLight(float3 wp, half3 n, half foliage, float3 pos, float reach, half3 col, half beam, float3 dir, float cosEdge)
{
    float3 l = pos - wp;
    float d2 = max(dot(l, l), 1e-4);
    l *= rsqrt(d2);
    // as Unity's own lights fall off (1 / (1 + 25 (d / reach)^2)), faded to nothing at the reach, so a lamp summed
    // here looks the same as the real spot light it stands for
    float r2 = d2 / (reach * reach);
    float end = saturate(1.0 - r2);
    end *= end;
    float shape = 1.0;
    if (beam > 0.5)
    {
        float c = dot(-l, dir);
        float hot = smoothstep(cosEdge, lerp(cosEdge, 1.0, 0.6), c);
        float spill = smoothstep(cosEdge - min(0.3, (1.0 - cosEdge) * 0.5), cosEdge, c);
        shape = hot * 0.85 + spill * 0.15;
    }
    half d = dot(n, (half3)l);
    half nl = foliage > 0.5 ? saturate((d + 0.45) / 1.45) : saturate(d);
    return col * (shape * end * nl / (1.0 + 25.0 * r2));
}

// Reflector cloth, the white of a control's flag (TvWorldBuilder.FlagShape #b08fd6, a colour nothing else has; 2026-12-31): read from the corner's
// own colour as written (sRGB)
bool TvIsTape(half3 raw)
{
    half3 d = abs(raw - half3(0.690, 0.561, 0.839));
    return max(d.r, max(d.g, d.b)) < 0.006;
}

// By itself it is as white as the ordinary cloth (#f4f2ea, linear)
#define TV_TAPE_CLOTH half3(0.905, 0.888, 0.823)
// How much brighter than white paper it is, how much further off than the ground it shows, and how near the lamp the eye must
// be (about the angle at the tape, in radians): it sends the light back to where it came from, so one sees it in the
// light of one's own lamp, and in another runner's only when standing right by them. Close by it
// looks as the ordinary cloth, from about ten metres it shines
#define TV_TAPE_GAIN 9.0
#define TV_TAPE_REACH 1.5
#define TV_TAPE_ANGLE 0.09

half3 TvTapeLight(float3 wp, half3 n, float3 eye, float3 pos, float reach, half3 col, half beam, float3 dir, float cosEdge)
{
    float3 l = normalize(pos - wp), off = l - eye;
    half back = (0.015 + 0.985 * smoothstep(2.0, 11.0, length(pos - wp))) * exp(-dot(off, off) / (TV_TAPE_ANGLE * TV_TAPE_ANGLE)) * smoothstep(0.05, 0.55, dot(n, (half3)l));
    return TvLampLight(wp, (half3)l, 0.0, pos, reach * TV_TAPE_REACH, col, beam, dir, cosEdge) * (back * TV_TAPE_GAIN);
}

half3 TvTape(float3 wp, half3 n, half night)
{
    float3 eye = normalize(_WorldSpaceCameraPos.xyz - wp);
    half3 sum = half3(0, 0, 0);
    if (_TvLampPos.w > 0.0)
        sum += TvTapeLight(wp, n, eye, _TvLampPos.xyz, _TvLampCol.w, _TvLampCol.rgb * _TvLampPos.w, _TvLampDir.w > -1.5 ? 1.0 : 0.0, _TvLampDir.xyz, _TvLampDir.w);
    int count = (int)_TvLightCount;
    UNITY_LOOP
    for (int i = 0; i < TV_NIGHT_LIGHTS; i++)
    {
        if (i >= count) break;
        sum += TvTapeLight(wp, n, eye, _TvLightPos[i].xyz, _TvLightPos[i].w, _TvLightCol[i].rgb, min(_TvLightCol[i].w, 1.0), _TvLightDir[i].xyz, _TvLightDir[i].w);
    }
    return sum * night;
}

// What falls out through the lit windows (2026-12-31, Anders: they should light up the ground outside), worked out ahead for
// each place, houses in the way and all (TvWindowLight.cs), seen from above. xyz: the way to where the light comes from (y over
// _TvWindowLevel) times w, w: how much of it. Smoothly mixed, so one look is enough however many windows there are
sampler2D _TvWindowMap;
float4 _TvWindowAt;     // the map's corner (x, z), one over its side (z; 0: no windows), how strong (w)
float _TvWindowLevel;
#define TV_WINDOW_LIFT 1.4

half3 TvWindowLight(float3 wp, half3 n, half foliage)
{
    // (a wall asks a little way out from itself: right on it half the map's square lies indoors, where there is no light)
    float2 uv = (wp.xz + n.xz * 0.4 - _TvWindowAt.xy) * _TvWindowAt.z;
    float2 edge = saturate((0.5 - abs(uv - 0.5)) * 12.0);
    float4 m = tex2Dlod(_TvWindowMap, float4(uv, 0.0, 0.0));
    float much = m.w * edge.x * edge.y;
    if (much < 1e-5) return half3(0, 0, 0);
    float3 l = m.xyz / m.w;
    l.y += _TvWindowLevel - wp.y;
    float flat2 = dot(l.xz, l.xz), d2 = flat2 + l.y * l.y + 0.2;
    float lift = (flat2 + TV_WINDOW_LIFT) / d2;
    // (less from the side: boards and stones stand in the way of what comes along a wall)
    float d = dot(n, l) * rsqrt(d2) * 1.2 - 0.2 * (1.0 - abs(n.y));
    float nl = foliage > 0.5 ? saturate((d + 0.45) / 1.45) : saturate(d);
    // (and a little from every way: what the lit ground and walls throw back)
    lift *= sqrt(lift);
    return TV_GLOW_WINDOW * (_TvWindowAt.w * much * min(lift, 1.4) * (nl + 0.03));
}

// All the lamps' light on a point (linear, to be multiplied by the albedo)
// withReal: also the lamps that are real spot lights (for the instanced copies, which their pass does not light)
half3 TvNightLights(float3 wp, half3 n, half foliage, half night, bool withReal)
{
    half3 sum = half3(0, 0, 0);
    if (night < 0.001) return sum;
    if (_TvLampPos.w > 0.0 && (withReal || _TvLampReal < 0.5))
        sum += TvLampLight(wp, n, foliage, _TvLampPos.xyz, _TvLampCol.w, _TvLampCol.rgb * _TvLampPos.w, _TvLampDir.w > -1.5 ? 1.0 : 0.0, _TvLampDir.xyz, _TvLampDir.w);
    float3 eye = _WorldSpaceCameraPos.xyz - wp;
    float off0 = length(eye), thin = off0 / TV_NIGHT_SOFT;
    sum += TV_NIGHT_NEAR * (exp(-thin * thin) * (1.0 - smoothstep(TV_NIGHT_SEEN * 0.6, TV_NIGHT_SEEN, off0)) * (1.0 - _TvNightLift) * (0.6 + TV_NIGHT_GROUND * saturate(n.y)));
    int count = (int)_TvLightCount;
    UNITY_LOOP
    for (int i = 0; i < TV_NIGHT_LIGHTS; i++)
    {
        if (i >= count) break;
        if (_TvLightCol[i].w > 1.5 && !withReal) continue;
        // out of its reach: nothing to work out (most of the 16 are, for any one pixel)
        float3 off = _TvLightPos[i].xyz - wp;
        UNITY_BRANCH
        if (dot(off, off) < _TvLightPos[i].w * _TvLightPos[i].w)
            sum += TvLampLight(wp, n, foliage, _TvLightPos[i].xyz, _TvLightPos[i].w, _TvLightCol[i].rgb, min(_TvLightCol[i].w, 1.0), _TvLightDir[i].xyz, _TvLightDir[i].w);
    }
    UNITY_BRANCH
    if (_TvStreetAt.w > 0.0)
    {
        float2 q = floor((wp.xz - _TvStreetAt.xy) * _TvStreetAt.w);
        UNITY_BRANCH
        if (min(q.x, q.y) >= 0.0 && max(q.x, q.y) < TV_STREET_SQUARES)
        {
            float3 mid = float3((q.x + 0.5) / _TvStreetAt.w + _TvStreetAt.x, _TvStreetAt.z, (q.y + 0.5) / _TvStreetAt.w + _TvStreetAt.y);
            float2 uv = (q + 0.5) / float2(TV_STREET_SQUARES, TV_STREET_SQUARES * 2.0);
            float4 a = tex2Dlod(_TvStreetMap, float4(uv, 0.0, 0.0));
            float4 b = tex2Dlod(_TvStreetMap, float4(uv.x, uv.y + 0.5, 0.0, 0.0));
            if (a.w > 0.5) sum += TvLampLight(wp, n, foliage, mid + a.xyz, _TvStreetCol.w, _TvStreetCol.rgb, 0.0, float3(0.0, 1.0, 0.0), 1.0);
            if (b.w > 0.5) sum += TvLampLight(wp, n, foliage, mid + b.xyz, _TvStreetCol.w, _TvStreetCol.rgb, 0.0, float3(0.0, 1.0, 0.0), 1.0);
        }
    }
    UNITY_BRANCH
    if (_TvWindowAt.z > 0.0) sum += TvWindowLight(wp, n, foliage);
    return sum * night;
}

#endif
