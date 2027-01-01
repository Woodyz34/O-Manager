using System;
using System.Collections.Generic;
using MapImport;

// Which floor a part of a town lies on, where the map itself can't say it (2027-01-01, Anders on Gooners University: "det
// är liksom ett överplan typ på ett hus ... inte samma nivå som asfalten på vägarna ... en nivå upp, trädgård"). A sprint
// map draws a raised garden, the deck a footbridge lands on and the street beside them in the same colour, and leaves the
// contours off them: the walls and bridges say that the height parts there, never how much. So the floors are written down
// here by hand, part by part: how far each lies over the ground the contours give. Stairs and ramps between two floors are
// worked out (Ease): an even climb from the one to the other, no climb through walls and houses. The step between a raised
// yard and the street on the other side of a house lies inside the house.
//
// A town is known by one of its bridges (Mark), not by its name, so this also holds for an edited copy of the map and after
// a rebuild. RAISE Key WHEN A TOWN'S FLOORS CHANGE: its ground is then worked out again (RunTownGround.Key).
public static class RunTownFloors
{
    public sealed class Town
    {
        public int Key;
        public float[] Mark;            // e0, n0, e1, n1: a line the map has
        public (string name, float up, float[] ring)[] Floors;      // the later ones on top of the earlier
        public string[] Held;           // the floors whose height is not evened out with the streets' (HoldDecks)
        public float[][] Ease;          // the rings of ramps and slopes between floors
        public float[][] Flights;       // stairs: e, n, up at the one end, e, n, up at the other, width
        public float[] Base;            // e, n: the ground the levels of the ramps are counted from
        // Ways narrower than the ground's 2 m cells, each with its own height: its ring, and e, n, up at the one end and at the
        // other (the same twice: level)
        public (float[] ring, float[] climb)[] Ramps;
        public (float[] ring, float[] climb)[] Local;      // the same, counted from the ground at each end itself
        // Built exactly as written, not in the ground's 1 m squares (2027-01-01, Anders: "Varför är det inte helt platt och fint
        // där?"): even places with sharp edges, and straight stairs: the middle line's two ends (e, n, up), width, and 1 where
        // a height is counted from the ground there itself
        public (float[] ring, float[] climb)[] Plates;
        public float[][] Steps;
        // A deck's edges where the map's walls slope down beside it: a railing and an even wall there instead (TvTown.deckEdges)
        public float[][] Edges;
        // The decks' planes: the same heights in the ground's own 2 m cells too, so nothing bumps between them
        public (string name, float[] ring, float[] climb)[] Decks;
        public Under[] Unders;
        public float[][] Stairs;        // stairs the map draws step by step and not straight: their middle line from the foot up
        public float StairWide;
    }

    // An open floor under a raised part: a garage under a deck, a passage under a landing. The same as an underpass hall
    // (TvTown.Hall), but nothing is dug down: the way out through its openings is level with the ground there.
    public sealed class Under
    {
        public float Rise;              // m from its floor up to the top of what lies over it
        public float[][] Walls;         // its sides in order round it, each the way round; the gaps between them are its openings
        public float[][] Street;        // sides with the street's level outside, at its floor's height
        public float[][] Free;          // sides that are only the edge of the floor below: on top one runs on over them (512.2)
    }

    static readonly Town[] towns =
    {
        new Town
        {
            // Gooners University. Ground floor: the streets and the garage. One up (4.2 m): the two footbridges, the deck
            // the southern one comes to, and the garden between the two long houses. Two up (7.6 m): the roofed landing at
            // the top of the deck's stairs, and the yard west of the row houses.
            Key = 5,
            Mark = new[] { 1219.0f, 2289.0f, 1201.7f, 2277.9f },
            Floors = new (string, float, float[])[]
            {
                ("west yard", 6.5f, new[] { 1167f,2303f, 1187f,2272.3f, 1189.2f,2268.8f, 1190.9f,2266.5f, 1188.6f,2264.9f, 1185.6f,2262.8f, 1190.9f,2254.6f, 1194f,2255.5f, 1201f,2253f, 1230f,2208f, 1225.7f,2204.7f,
                    1234.7f,2191.3f, 1240f,2194f, 1261f,2160f, 1266.5f,2140.5f, 1252.7f,2131.3f, 1246f,2142f, 1232f,2164f, 1216f,2183f, 1206f,2200f, 1190f,2230f, 1172f,2262f, 1160f,2290f }),
                ("deck", 4.2f, new[] { 1173.5f,2303.6f, 1177.6f,2306.3f, 1197.5f,2275.8f, 1201.3f,2278f, 1201.1f,2273.1f, 1207f,2263.1f, 1204.9f,2261.2f, 1202.9f,2264.3f, 1198.1f,2261.8f, 1196.3f,2260.6f, 1190.5f,2263.6f,
                    1189.3f,2265.3f, 1191f,2266.6f, 1189.3f,2268.8f, 1187.6f,2271.3f, 1192.5f,2275f, 1184f,2288f }),
                ("southern bridge", 4.2f, new[] { 1201.5f,2277f, 1220.5f,2289.1f, 1222f,2287f, 1201.5f,2274.2f }),
                ("northern bridge", 4.2f, new[] { 1219.8f,2353.6f, 1221.8f,2354.9f, 1235.7f,2332.8f, 1234f,2331.7f }),
                ("garden", 4.2f, new[] { 1221f,2290f, 1229.2f,2295.6f, 1227.5f,2298.4f, 1221f,2303f, 1236f,2318f, 1230f,2330f, 1233.4f,2331.3f, 1236.3f,2333.2f, 1243f,2333f, 1249.5f,2326f, 1253f,2328f, 1253f,2322f, 1252.5f,2311f, 1255.5f,2303f, 1256f,2296f, 1261f,2302f, 1266f,2307f,
                    1337f,2190f, 1335f,2186f, 1331.5f,2180.5f, 1333f,2178f, 1322f,2171.3f, 1319.3f,2174.7f, 1312f,2168.7f, 1307.5f,2167.5f, 1236.5f,2279f, 1241f,2280f, 1246f,2281f, 1248.5f,2286.5f, 1240f,2287f, 1234f,2290f, 1229f,2288.5f, 1223.2f,2285.6f }),
            },
            Held = new[] { "deck", "southern bridge" },
            Flights = new[]
            {
                // From the street up to the garden beside the southern bridge; from the deck to the roofed landing; from the
                // deck's south end to the street; from the garden's north-east corner to the yard
                new[] { 1218.9f,2290.7f,0f, 1228.4f,2296.8f,4.2f, 2.8f },
                new[] { 1196.9f,2271.7f,4.2f, 1190.2f,2267.7f,7.6f, 3.4f },
                new[] { 1206f,2262.1f,4.2f, 1208.7f,2258.6f,0f, 3.4f },
                // (two flights with a landing half way down, where the zigzag ramp comes by too)
                new[] { 1253.2f,2324.5f,4.2f, 1257.5f,2327.3f,1.8f, 3f },
                new[] { 1257.5f,2327.3f,1.8f, 1259.9f,2328.8f,1.8f, 3f },
                new[] { 1259.9f,2328.8f,1.8f, 1262.8f,2330.6f,0f, 3f },
            },
            Base = new[] { 1196f, 2267f },
            Ramps = new[]
            {
                // The roofed landing at the top of the stairs; the green bed in the corner of the deck, level with it
                (new[] { 1182.4f,2268.2f, 1185.4f,2262.6f, 1189.3f,2265.3f, 1191f,2266.6f, 1189.3f,2268.7f, 1187.6f,2271.3f }, new[] { 1184f,2266f,7.6f, 1188f,2268f,7.6f }),
                (new[] { 1192f,2264.1f, 1193.7f,2264.8f, 1196.3f,2260.6f, 1198.1f,2261.8f, 1200.7f,2262.6f, 1201.2f,2261.3f, 1195.9f,2257.8f }, new[] { 1194f,2262f,4.25f, 1197f,2260f,4.25f }),
            },
            Decks = new[]
            {
                // The deck, level; the strip north of it, down a little with the street; the southern bridge
                ("deck", new[] { 1192.5f,2275f, 1194.1f,2272.2f, 1195.8f,2273f, 1197.3f,2270.8f, 1193.8f,2268.4f, 1198.1f,2261.8f, 1200.5f,2262.6f, 1202.9f,2264.3f, 1204.9f,2261.2f, 1207f,2263.1f, 1200.3f,2272.1f, 1198.2f,2275.7f, 1197.5f,2275.8f, 1196.5f,2277.5f }, new[] { 1197f,2272f,4.2f, 1202f,2266f,4.2f }),
                ("strip", new[] { 1173.5f,2303.6f, 1177.6f,2306.3f, 1196.5f,2277.5f, 1192.5f,2275f, 1184f,2288f }, new[] { 1194.5f,2276.3f,4.2f, 1175.8f,2304.6f,3.1f }),
                ("southern bridge", new[] { 1198.2f,2275.7f, 1220.5f,2289.1f, 1222.3f,2286.8f, 1200.3f,2272.1f }, new[] { 1200.5f,2275f,4.2f, 1221f,2288f,3.85f }),
            },
            Plates = new[]
            {
                // The roofed landing beyond the passage under it; the ramp between walls from it, down, round and back to the deck
                (new[] { 1182.4f,2268.2f, 1185.4f,2262.6f, 1188.1f,2264.7f, 1184.8f,2269.7f }, new[] { 1185.1f,2266.3f,7.6f, 1185.3f,2266.5f,7.6f }),
                (new[] { 1185.7f,2263f, 1188f,2264.6f, 1192.2f,2258.3f, 1189.8f,2256.8f }, new[] { 1187f,2263.9f,7.6f, 1191.1f,2257.7f,5.7f }),
                (new[] { 1189.8f,2256.8f, 1191f,2254.8f, 1191.5f,2254.7f, 1196.2f,2257.7f, 1194.6f,2259.9f, 1192.4f,2258.5f }, new[] { 1191f,2257f,5.7f, 1194f,2258f,5.7f }),
                (new[] { 1192.4f,2258.5f, 1194.6f,2259.9f, 1192f,2264.1f, 1191f,2263.4f, 1189.75f,2262.6f }, new[] { 1193.5f,2259.2f,5.7f, 1190.85f,2263.3f,4.2f }),
                // (each an even plane: a bend in the height is the line between two of them)
                // The deck between the ramp's foot and the stairs, and the pocket on the stairs' other side
                (new[] { 1189.3f,2265.3f, 1188.3f,2264.9f, 1189.75f,2262.6f, 1191f,2263.4f, 1192f,2264.1f, 1193.7f,2264.8f, 1196.3f,2260.6f, 1198.1f,2262f, 1193.8f,2268.4f, 1191.6f,2267f }, new[] { 1191f,2265f,4.2f, 1195f,2265f,4.2f }),
                (new[] { 1187.6f,2271.3f, 1189.3f,2268.8f, 1194.1f,2272.2f, 1192.4f,2274.8f }, new[] { 1189f,2271f,4.2f, 1192f,2273f,4.2f }),
                // Between the deck's slanted edge and the bridge's end
                (new[] { 1198.2f,2275.7f, 1200.3f,2272.1f, 1201.2f,2274.6f, 1201f,2277.6f }, new[] { 1199.8f,2275f,4.2f, 1200.2f,2275f,4.2f }),
                // The landing of the stairs at the garden's north-east corner
                (new[] { 1257f,2328.2f, 1259.3f,2329.7f, 1260.5f,2328f, 1261.9f,2327.3f, 1264f,2324.4f, 1262.8f,2322.4f, 1259.4f,2322.4f, 1258.1f,2326.3f }, new[] { 1259f,2327f,1.75f, 1262f,2324f,1.75f }),
            },
            // The corner between the strip and the southern bridge, where the map's two walls run down beside the deck
            Edges = new[] { new[] { 1197.5f,2275.8f, 1201f,2277.9f } },
            Steps = new[]
            {
                new[] { 1218.8f,2290.9f,0f, 1228.3f,2297f,4.2f, 3.1f, 1f },
                new[] { 1196.9f,2271.7f,4.2f, 1190.2f,2267.7f,7.6f, 2.9f, 0f },
                new[] { 1208.7f,2258.6f,0.5f, 1206f,2262.1f,4.2f, 2.9f, 0f },
                // (2027-01-01, Anders: "en trappa med grönt på ... väldigt, väldigt brant": its lower flight was the slope of the
                // ground between the walls)
                new[] { 1253.16f,2324.52f,4f, 1257.54f,2327.32f,1.75f, 2.5f, 0f },
                new[] { 1259.9f,2328.82f,1.75f, 1262.77f,2330.65f,-0.1f, 1.9f, 0f },
            },
            Local = new (float[], float[])[]
            {
                // The green bed between the garden's wall and the long house (2027-01-01, Anders: "ett stort hål"): it comes up to
                // the paving at its one end and lies lower towards the other
                (new[] { 1223.7f,2285.2f, 1229f,2288.3f, 1232f,2289f, 1234f,2289.7f, 1240f,2286.8f, 1248.3f,2286.3f, 1245.3f,2280.1f, 1242.5f,2281f, 1239.5f,2280f, 1224.5f,2281.8f }, new[] { 1244.5f,2282f,3.95f, 1226f,2285f,2.4f }),
                // The ways out of the garage and the green beds between them, and under the deck's stairs: the street's level
                (new[] { 1188.2f,2289.8f, 1189.9f,2287.5f, 1193.2f,2289.9f, 1191.8f,2292.3f }, new[] { 1189.5f, 2289f, 0f, 1192f, 2291f, 0f }),
                (new[] { 1184.5f,2295.5f, 1182.6f,2298.4f, 1181.8f,2300f, 1184.6f,2300.6f, 1186.6f,2298f, 1185.6f,2296.1f }, new[] { 1184f, 2297.5f, 0f, 1185.5f, 2298.5f, 0f }),
                (new[] { 1181f,2300.9f, 1179.4f,2303.4f, 1182.8f,2305.6f, 1184.8f,2303.1f }, new[] { 1180.5f, 2302.3f, 0f, 1183.5f, 2304.3f, 0f }),
                (new[] { 1189.9f,2287.5f, 1195.8f,2278.5f, 1197.5f,2275.8f, 1201.2f,2277.9f, 1192.9f,2289.7f }, new[] { 1198.5f, 2277.5f, 0.4f, 1191.5f, 2288.5f, 0.4f }),
                (new[] { 1184.5f,2295.5f, 1188.2f,2289.8f, 1191.8f,2292.3f, 1184.8f,2303.1f, 1181f,2300.9f, 1184.6f,2300.6f, 1186.6f,2298f, 1185.6f,2296.1f }, new[] { 1189.5f, 2291.5f, 0.4f, 1184f, 2301.5f, 0.4f }),
                (new[] { 1179.4f,2303.4f, 1182.8f,2305.6f, 1179.7f,2310.7f, 1177.6f,2306.3f }, new[] { 1181f, 2305f, 0.4f, 1179f, 2308f, 0.4f }),
                (new[] { 1204.9f,2261.2f, 1207.1f,2262.9f, 1209.7f,2259.9f, 1207.1f,2258f }, new[] { 1206f, 2262f, 0f, 1208.5f, 2259f, 0f }),
                (new[] { 1201.2f,2261.3f, 1200.7f,2262.6f, 1202.9f,2264.3f, 1204.9f,2261.2f, 1207.1f,2258f, 1209f,2255f, 1205.5f,2254.8f }, new[] { 1203f, 2261f, 0f, 1206f, 2256f, 0f }),
                // The zigzag ramp at the garden's north-east corner, from the street to the landing half way up the stairs and on
                (new[] { 1266.5f,2328f, 1262.8f,2329.3f, 1271.9f,2315.4f, 1275.3f,2314.5f, 1269f,2324.3f }, new[] { 1267f, 2325f, 0f, 1273.2f, 2316f, 1f }),
                (new[] { 1264f,2324.4f, 1262.8f,2322.4f, 1269.9f,2311.5f, 1271.7f,2311.9f, 1275.3f,2314.5f, 1271.9f,2315.4f, 1270.7f,2314.6f }, new[] { 1270.8f, 2313.2f, 1f, 1263.8f, 2323.2f, 1.8f }),
                (new[] { 1257.2f,2328.3f, 1259.8f,2329.8f, 1261.4f,2328.5f, 1264f,2324.4f, 1262.8f,2322.4f, 1259.4f,2322.4f, 1257.6f,2325.2f }, new[] { 1259f, 2327f, 1.8f, 1262f, 2324f, 1.8f }),
                (new[] { 1262.8f,2322.4f, 1259.4f,2322.4f, 1265.5f,2312.7f, 1263.5f,2310.4f, 1264.9f,2308.2f, 1269.9f,2311.5f }, new[] { 1261.3f, 2321.5f, 1.8f, 1266.8f, 2312f, 2.55f }),
                (new[] { 1261.2f,2319.5f, 1265.5f,2312.7f, 1263.5f,2310.4f, 1259f,2317.9f }, new[] { 1264.4f, 2311.8f, 2.55f, 1260.3f, 2318.2f, 3.15f }),
                (new[] { 1258.2f,2317.5f, 1259f,2317.6f, 1264.4f,2309f, 1260.4f,2307f, 1260.4f,2310f, 1256.4f,2316.3f }, new[] { 1261.5f, 2309.5f, 3.7f, 1257.8f, 2316.6f, 3.15f }),
                (new[] { 1253.9f,2314.6f, 1259.4f,2306.4f, 1260.4f,2307f, 1260.4f,2310f, 1256.4f,2316.3f }, new[] { 1254.6f, 2315.7f, 4.2f, 1259.7f, 2308f, 3.7f }),
            },
            // The spiral stairs (2027-01-01, Anders: "typ en liten spiraltrappa ... från B-garaget och upp till nästa våning")
            Stairs = new[] { new[] { 1185.4f,2297f, 1185.6f,2298.2f, 1185.1f,2299.3f, 1184f,2299.8f, 1182.9f,2299.4f, 1181.7f,2298.6f } },
            StairWide = 1.5f,
            Unders = new[]
            {
                // The garage: under the deck and the whole dark strip north of it (ISSprOM 501.3, paving in a multi-level
                // structure; 2027-01-01, Anders: "Du ska kunna springa från A, det garaget, hela vägen ut till B"), out at the
                // triangles: to the street in the south, three ways out along the strip, and by the stairs' foot
                new Under
                {
                    Rise = 4.2f,
                    Walls = new[]
                    {
                        new[] { 1200.3f,2272.1f, 1198.2f,2275.7f, 1197.5f,2275.8f, 1195.8f,2278.5f, 1189.9f,2287.5f },
                        new[] { 1188.2f,2289.8f, 1184.5f,2295.5f },
                        new[] { 1182.5f,2297.7f, 1181.6f,2299.4f, 1181f,2300.9f },
                        new[] { 1179.4f,2303.4f, 1177.6f,2306.2f, 1173.8f,2303.7f, 1175.3f,2301.5f, 1192.5f,2274.9f, 1194.1f,2272.2f, 1195.8f,2273f, 1197.3f,2270.8f, 1193.8f,2268.4f, 1198.1f,2262f, 1200.5f,2262.6f, 1202.9f,2264.3f },
                        new[] { 1204.9f,2261.2f, 1207f,2263f },
                    },
                    Street = new[]
                    {
                        new[] { 1207f,2263f, 1200.3f,2272.1f, 1198.2f,2275.7f, 1177.6f,2306.2f }, new[] { 1202.9f,2264.3f, 1204.9f,2261.2f },
                    },
                    // (the spiral stairs from the yard by the middle way out end on the strip)
                    Free = new[]
                    {
                        new[] { 1182.5f,2297.7f, 1181.6f,2299.4f }, new[] { 1200.3f,2272.1f, 1198.2f,2275.7f }, new[] { 1192.5f,2274.9f, 1194.1f,2272.2f }, new[] { 1195.8f,2273f, 1197.3f,2270.8f },
                        new[] { 1193.8f,2268.4f, 1198.1f,2262f }, new[] { 1204.9f,2261.2f, 1207f,2263f },
                    },
                },
                // The passage under the roofed landing, from the one side of its stairs to the other
                new Under
                {
                    Rise = 3.4f,
                    Walls = new[]
                    {
                        new[] { 1189.3f,2268.7f, 1191f,2266.6f },
                        new[] { 1189.3f,2265.3f, 1188.1f,2264.7f, 1184.8f,2269.7f, 1187.6f,2271.3f },
                    },
                    Free = new[] { new[] { 1189.3f,2268.7f, 1191f,2266.6f }, new[] { 1188.1f,2264.7f, 1184.8f,2269.7f } },
                },
            },
            Ease = new[]
            {
                // The ramps and stairs at the garden's north-east corner; the stairs and the terrace at its south end
                new[] { 1253f,2328f, 1262f,2333f, 1266f,2331.5f, 1277.5f,2314f, 1272f,2310.5f, 1261f,2302f, 1256f,2296f, 1255.5f,2303f, 1252.5f,2311f, 1253f,2322f },
                new[] { 1331.5f,2180.5f, 1335f,2186f, 1340.5f,2184f, 1341.5f,2181f, 1337f,2177.5f, 1333f,2178f },
                new[] { 1304.7f,2160f, 1301f,2163.5f, 1307.5f,2167.5f, 1312f,2168.7f, 1319.3f,2174.7f, 1322f,2171.3f },
                // The land west and south of the west yard, out to the hill, and the stairs at its south end
                new[] { 1060f,2330f, 1160f,2310f, 1167f,2303f, 1160f,2290f, 1172f,2262f, 1190f,2230f, 1206f,2200f, 1216f,2183f, 1232f,2164f, 1246f,2142f, 1252.7f,2131.3f, 1249f,2126f, 1240f,2131f, 1212f,2122f,
                    1190f,2140f, 1165f,2165f, 1148f,2215f, 1060f,2225f },
            },
        },
    };

    // The floors of this map; null for every other map
    public static Town Of(WorldLayer layer)
    {
        if (layer?.lines == null) return null;
        foreach (Town t in towns)
            foreach (WorldLine l in layer.lines)
                if (l.xy != null && l.xy.Length >= 4 && Near(l.xy, 0, t.Mark, 0) && Near(l.xy, l.xy.Length - 2, t.Mark, 2)) return t;
        return null;
    }

    // The floors under its raised parts, in the town (TvTown.halls), and the map's lines along them taken out of the lists of
    // tunnels and bridges
    public static void AddUnders(WorldLayer layer, TvTown town)
    {
        if (!(Of(layer) is Town t) || t.Unders == null) return;
        if (t.Plates != null) foreach (var (ring, climb) in t.Plates) town.plates.Add((ring, (climb[0] + climb[3]) / 2f, (climb[1] + climb[4]) / 2f));
        if (t.Edges != null)
            foreach (float[] g in t.Edges)
            {
                town.deckEdges.Add((float[])g.Clone());
                // (in place of the walls the map draws along it, which followed the ground's slope down into the street)
                foreach (WorldLine l in layer.lines)
                {
                    if (l.xy == null || l.xy.Length < 4 || l.kind != WorldLineKind.HighWall && l.kind != WorldLineKind.Wall) continue;
                    var keep = new List<float>(l.xy);
                    while (keep.Count >= 4 && OnEdge(keep[0], keep[1], g) && OnEdge(keep[2], keep[3], g)) keep.RemoveRange(0, 2);
                    while (keep.Count >= 4 && OnEdge(keep[keep.Count - 2], keep[keep.Count - 1], g) && OnEdge(keep[keep.Count - 4], keep[keep.Count - 3], g)) keep.RemoveRange(keep.Count - 2, 2);
                    if (keep.Count == l.xy.Length) continue;
                    if (keep.Count < 4) l.kind = WorldLineKind.None; else l.xy = keep.ToArray();
                }
            }
        if (t.Steps != null)
        {
            while (town.stairWidths.Count < town.stairs.Count) town.stairWidths.Add(0f);
            while (town.stairFlags.Count < town.stairs.Count) town.stairFlags.Add(0);
            foreach (float[] f in t.Steps)
            {
                // (in place of the map's own)
                float[] ring = RingOf(f, 1f);
                for (int i = town.stairs.Count - 1; i >= 0; i--)
                {
                    float[] c = town.stairs[i];
                    if (!TvTown.InPolygon(ring, (c[0] + c[c.Length - 2]) / 2f, (c[1] + c[c.Length - 1]) / 2f)) continue;
                    town.stairs.RemoveAt(i); town.stairWidths.RemoveAt(i); town.stairFlags.RemoveAt(i);
                }
                town.stairs.Add(new[] { f[0], f[1], f[3], f[4] }); town.stairWidths.Add(f[6]); town.stairFlags.Add(TvBridges.Spiral | TvBridges.ExactStairs);
            }
        }
        if (t.Stairs != null)
        {
            while (town.stairWidths.Count < town.stairs.Count) town.stairWidths.Add(0f);
            while (town.stairFlags.Count < town.stairs.Count) town.stairFlags.Add(0);
            foreach (float[] s in t.Stairs) { town.stairs.Add((float[])s.Clone()); town.stairWidths.Add(t.StairWide); town.stairFlags.Add(TvBridges.Spiral); }
        }
        foreach (Under u in t.Unders)
        {
            town.AddFloorUnder(u.Walls, u.Rise, u.Street, u.Free);
            town.tunnels.RemoveAll(c => Along(u, c));
            town.bridges.RemoveAll(c => Along(u, c));
            town.tags.RemoveAll(c => Along(u, c));
            foreach (WorldLine l in layer.lines)
                if (l.kind == WorldLineKind.Bridge && l.xy != null && Along(u, l.xy)) l.kind = WorldLineKind.None;
        }
    }

    // Whether a point is within a metre of a deck's edge
    static bool OnEdge(float e, float n, float[] g)
    {
        float dx = g[2] - g[0], dz = g[3] - g[1], t = Math.Max(0f, Math.Min(1f, ((e - g[0]) * dx + (n - g[1]) * dz) / (dx * dx + dz * dz)));
        float x = e - g[0] - dx * t, z = n - g[1] - dz * t;
        return x * x + z * z < 1f;
    }

    // The outline of straight stairs (Town.Steps), wider by more on every side
    static float[] RingOf(float[] f, float more)
    {
        float dx = f[3] - f[0], dz = f[4] - f[1], l = (float)Math.Sqrt(dx * dx + dz * dz), w = f[6] / 2f + more;
        dx /= l; dz /= l;
        float ax = f[0] - dx * more, az = f[1] - dz * more, bx = f[3] + dx * more, bz = f[4] + dz * more, ox = -dz * w, oz = dx * w;
        return new[] { ax + ox, az + oz, bx + ox, bz + oz, bx - ox, bz - oz, ax - ox, az - oz };
    }

    // Is the point on one of its stairs between two floors (Flights)?
    public static bool OnFlight(WorldLayer layer, double e, double n)
    {
        if (!(Of(layer) is Town t)) return false;
        foreach (float[] f in t.Flights)
        {
            double dx = f[3] - f[0], dz = f[4] - f[1], l = Math.Sqrt(dx * dx + dz * dz), a = ((e - f[0]) * dx + (n - f[1]) * dz) / l, o = ((n - f[1]) * dx - (e - f[0]) * dz) / l;
            if (a >= 0 && a <= l && Math.Abs(o) <= f[6] / 2f) return true;
        }
        return false;
    }

    // Is the point in such a floor, or at most 2 m outside it?
    public static bool Reaches(Under u, UnityEngine.Vector2 p)
    {
        var ring = new List<float>();
        foreach (float[] w in u.Walls) ring.AddRange(w);
        float[] r = ring.ToArray();
        if (TvTown.InPolygon(r, p.x, p.y)) return true;
        for (int q = 0; q < r.Length; q += 2) if (Off(p.x, p.y, r[q], r[q + 1], r[(q + 2) % r.Length], r[(q + 3) % r.Length]) < 2f) return true;
        return false;
    }

    // A line of the map along the edge of such a floor
    public static bool Along(Under u, float[] c)
    {
        if (c.Length < 4) return false;
        bool On(float e, float n)
        {
            for (int w = 0; w < u.Walls.Length; w++)
            {
                float[] a = u.Walls[w], b = u.Walls[(w + 1) % u.Walls.Length];
                for (int q = 0; q + 3 < a.Length; q += 2) if (Off(e, n, a[q], a[q + 1], a[q + 2], a[q + 3]) < 0.6f) return true;
                if (Off(e, n, a[a.Length - 2], a[a.Length - 1], b[0], b[1]) < 0.6f) return true;
            }
            return false;
        }
        for (int q = 0; q + 3 < c.Length; q += 2)
            if (!On(c[q], c[q + 1]) || !On(c[q + 2], c[q + 3]) || !On((c[q] + c[q + 2]) / 2f, (c[q + 1] + c[q + 3]) / 2f)) return false;
        return true;
    }

    static float Off(float e, float n, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz, t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, ((e - ax) * dx + (n - az) * dz) / l2)) : 0f;
        float px = ax + dx * t - e, pz = az + dz * t - n;
        return (float)Math.Sqrt(px * px + pz * pz);
    }

    // Its narrow ramps, as places with their own height (RunLandings), into the town's ground. ground: the contours' alone.
    public static void AddRamps(TvHeights made, TvHeights ground, WorldLayer layer)
    {
        if (made == null || ground?.h == null || !(Of(layer) is Town t) || t.Ramps == null) return;
        float zero = ground.At(t.Base[0], t.Base[1]);
        var all = new List<(float[] ring, float[] climb, float a, float b)>();
        if (t.Steps != null)
            foreach (float[] f in t.Steps) all.Add((RingOf(f, 0f), new[] { f[0], f[1], f[2], f[3], f[4], f[5] }, f[7] > 0f ? ground.At(f[0], f[1]) : zero, f[7] > 0f ? ground.At(f[3], f[4]) : zero));
        if (t.Plates != null) foreach (var (ring, climb) in t.Plates) all.Add((ring, climb, zero, zero));
        int decks = all.Count;
        if (t.Decks != null) foreach (var (_, ring, climb) in t.Decks) all.Add((ring, climb, zero, zero));
        int others = all.Count;
        foreach (var (ring, climb) in t.Ramps) all.Add((ring, climb, zero, zero));
        if (t.Local != null) foreach (var (ring, climb) in t.Local) all.Add((ring, climb, ground.At(climb[0], climb[1]), ground.At(climb[3], climb[4])));
        const float C = TvLanding.Cell;
        var mine = new List<TvLanding>();
        foreach (var (ring, climb, a, b) in all)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int q = 0; q + 1 < ring.Length; q += 2) { x0 = Math.Min(x0, ring[q]); x1 = Math.Max(x1, ring[q]); z0 = Math.Min(z0, ring[q + 1]); z1 = Math.Max(z1, ring[q + 1]); }
            var l = new TvLanding { minE = x0, minN = z0, cols = (int)((x1 - x0) / C) + 2, rows = (int)((z1 - z0) / C) + 2, level = a + climb[2] };
            l.inside = new bool[l.cols * l.rows];
            for (int r = 0; r < l.rows; r++)
                for (int c = 0; c < l.cols; c++) l.inside[r * l.cols + c] = TvTown.InPolygon(ring, x0 + c * C, z0 + r * C);
            if (Math.Abs(a + climb[2] - b - climb[5]) > 0.02f) l.climb = new[] { climb[0], climb[1], a + climb[2], climb[3], climb[4], b + climb[5] };
            mine.Add(l);
        }
        if (others > decks && made.h != null)
        {
            made.h = (float[])made.h.Clone();
            for (int q = decks; q < others; q++)
            {
                TvLanding l = mine[q];
                Fill(made, all[q].ring, k => made.h[k] = l.LevelAt(made.minx + k % made.cols * (double)made.cell, made.miny + k / made.cols * (double)made.cell));
            }
        }
        // (first, so they win over the landings worked out there)
        made.landings = made.landings == null ? new List<TvLanding>() : new List<TvLanding>(made.landings);
        made.landings.RemoveAll(o => mine.Exists(m => Meet(o, m)));
        made.landings.InsertRange(0, mine);
    }

    static bool Meet(TvLanding a, TvLanding b)
    {
        for (int r = 0; r < a.rows; r++)
            for (int c = 0; c < a.cols; c++)
                if (a.inside[r * a.cols + c] && b.At(a.minE + c * TvLanding.Cell, a.minN + r * TvLanding.Cell)) return true;
        return false;
    }

    static bool Near(float[] a, int i, float[] b, int j) => Math.Abs(a[i] - b[j]) < 0.5f && Math.Abs(a[i + 1] - b[j + 1]) < 0.5f;

    // The decks a garage lies under, and their stairs, held at their own floor's height once the town's heights are evened out
    // (RunTownLevels: paving up on a deck and the street beside it pull at each other, a deck went up a metre and its
    // bridge did not). floors: the ground with the floors on it (Apply).
    public static void HoldDecks(TvHeights made, TvHeights floors, WorldLayer layer)
    {
        if (made?.h == null || floors?.h == null || made.h.Length != floors.h.Length || !(Of(layer) is Town t) || t.Held == null) return;
        foreach (var (name, _, ring) in t.Floors)
            if (Array.IndexOf(t.Held, name) >= 0) Fill(made, ring, k => made.h[k] = floors.h[k]);
    }

    // The ground from the contours with the town's floors on it; the same ground back for a map without. bridges: how much
    // of it at each cell is a bridge's deck only, with the street on below it (the land under it, TvHeights.land).
    public static TvHeights Apply(TvHeights g, WorldLayer layer, out float[] bridges, Action<string> log = null)
    {
        bridges = null;
        Town town = Of(layer);
        if (town == null || g?.h == null) return g;
        int C = g.cols, R = g.rows, n = C * R;
        float res = g.cell;
        var up = new float[n];
        var ease = new bool[n];
        foreach (float[] ring in town.Ease) Fill(g, ring, k => ease[k] = true);
        var under = new float[n];
        foreach (var (name, height, ring) in town.Floors)
            Fill(g, ring, k => { up[k] = height; ease[k] = false; under[k] = name.EndsWith(" bridge") ? height : 0f; });
        foreach (float[] f in town.Flights)
        {
            float dx = f[3] - f[0], dz = f[4] - f[1], l = (float)Math.Sqrt(dx * dx + dz * dz), w = f[6] / 2f;
            float ox = -dz / l * w, oz = dx / l * w;
            Fill(g, new[] { f[0] + ox, f[1] + oz, f[3] + ox, f[4] + oz, f[3] - ox, f[4] - oz, f[0] - ox, f[1] - oz }, k =>
            {
                float t = (((float)(g.minx + k % C * (double)res) - f[0]) * dx + ((float)(g.miny + k / C * (double)res) - f[1]) * dz) / (l * l);
                up[k] = f[2] + (f[5] - f[2]) * Math.Max(0f, Math.Min(1f, t));
                ease[k] = false;
                under[k] = 0f;
            });
        }
        bridges = under;

        // Nothing climbs through a wall or a house
        var shut = new bool[n];
        var house = new bool[n];
        foreach (WorldLine l in layer.lines)
            if (l.xy != null && (l.kind == WorldLineKind.Wall || l.kind == WorldLineKind.HighWall || l.kind == WorldLineKind.Cliff || l.kind == WorldLineKind.EarthBank))
                for (int q = 0; q + 3 < l.xy.Length; q += 2)
                {
                    float dx = l.xy[q + 2] - l.xy[q], dz = l.xy[q + 3] - l.xy[q + 1];
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / (res * 0.4f)));
                    for (int s = 0; s <= steps; s++)
                    {
                        int k = At(g, l.xy[q] + dx * s / steps, l.xy[q + 1] + dz * s / steps);
                        if (k >= 0) shut[k] = true;
                    }
                }
        var cells = new List<int>();
        for (int k = 0; k < n; k++)
        {
            int i = k % C, j = k / C;
            if (!ease[k] || i == 0 || j == 0 || i == C - 1 || j == R - 1) continue;
            house[k] = (layer.At(g.minx + i * (double)res, g.miny + j * (double)res) & WorldCell.BaseMask) == WorldCell.Building;
            cells.Add(k);
        }
        // Between the floors: every cell the mean of its neighbours, so a flight of stairs climbs evenly
        var open = cells.FindAll(k => !shut[k] && !house[k]);
        int[] side = { 1, -1, C, -C };
        // (a pocket between walls that no floor reaches: it takes the height beside it, as the walls do)
        var reached = new bool[n];
        var next = new Stack<int>();
        foreach (int k in open) foreach (int d in side) if (!ease[k + d] && !shut[k + d] && !reached[k]) { reached[k] = true; next.Push(k); }
        while (next.Count > 0)
        {
            int k = next.Pop();
            foreach (int d in side) if (ease[k + d] && !shut[k + d] && !house[k + d] && !reached[k + d]) { reached[k + d] = true; next.Push(k + d); }
        }
        open.RemoveAll(k => !reached[k]);
        for (int it = 0; it < 1500; it++)
        {
            float most = 0f;
            foreach (int k in open)
            {
                float sum = 0f;
                int count = 0;
                foreach (int d in side)
                {
                    int o = k + d;
                    if (ease[o] && (shut[o] || house[o])) continue;
                    if (shut[o] && up[o] != up[k] && !ease[o]) continue;
                    sum += up[o];
                    count++;
                }
                if (count == 0) continue;
                float v = 1.8f * (sum / count - up[k]);
                up[k] += v;
                most = Math.Max(most, Math.Abs(v));
            }
            if (most < 0.002f) break;
        }
        // A wall and a house take the height beside them
        var rest = cells.FindAll(k => shut[k] || house[k] || !reached[k]);
        var done = new bool[n];
        for (int k = 0; k < n; k++) done[k] = !ease[k];
        foreach (int k in open) done[k] = true;
        for (int round = 0; rest.Count > 0 && round < 200; round++)
        {
            var now = new List<(int k, float v)>();
            foreach (int k in rest)
            {
                float best = float.MinValue;
                foreach (int d in side) if (done[k + d]) best = Math.Max(best, up[k + d]);
                if (best > float.MinValue) now.Add((k, best));
            }
            if (now.Count == 0) break;
            foreach (var (k, v) in now) { up[k] = v; done[k] = true; }
            rest.RemoveAll(k => done[k]);
        }

        var h = (float[])g.h.Clone();
        for (int k = 0; k < n; k++) h[k] += up[k];
        log?.Invoke("floors: " + town.Floors.Length + " raised parts, " + cells.Count + " cells between them");
        return new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = R, cols = C, h = h };
    }

    static int At(TvHeights g, float e, float nn)
    {
        int i = (int)Math.Round((e - g.minx) / g.cell), j = (int)Math.Round((nn - g.miny) / g.cell);
        return i >= 0 && j >= 0 && i < g.cols && j < g.rows ? j * g.cols + i : -1;
    }

    static void Fill(TvHeights g, float[] ring, Action<int> each)
    {
        var at = new List<double>();
        for (int j = 0; j < g.rows; j++)
        {
            double z = g.miny + j * (double)g.cell;
            at.Clear();
            for (int a = 0, b = ring.Length - 2; a < ring.Length; b = a, a += 2)
                if (ring[a + 1] > z != ring[b + 1] > z) at.Add(ring[a] + (z - ring[a + 1]) * (ring[b] - ring[a]) / (ring[b + 1] - ring[a + 1]));
            at.Sort();
            for (int s = 0; s + 1 < at.Count; s += 2)
                for (int i = Math.Max(0, (int)Math.Ceiling((at[s] - g.minx) / g.cell)); i < g.cols && g.minx + i * (double)g.cell <= at[s + 1]; i++) each(j * g.cols + i);
        }
    }
}
