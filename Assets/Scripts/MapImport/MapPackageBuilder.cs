using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

// From a map file to everything the game needs for a new map: the grid, the map objects (stones, paths, streams ...)
// and the picture. Plain C#, so the heavy work can run on a background thread.
namespace MapImport
{
    [Serializable]
    public class MapPackageInfo
    {
        public string id;
        public string name;
        public string mapType = "forest";     // "forest", "sprint" or "both"
        public string sourceFile;
        public string sourceFormat;           // "OCAD 12.4", "OpenOrienteering Mapper 9"
        public float scale;
        public float cellSize;
        public int rows, cols;
        // Grid bounds in the game's convention: the centres of the first and last cells, in metres
        public float minx, miny, maxx, maxy;
        // Picture: its size, how many pixels to a metre on the ground, and the pixel (from the bottom left)
        // at the centre of the grid. The drawn picture starts at the grid's bottom left corner.
        public int pictureWidth, pictureHeight;
        public float pixelsPerMeter;
        public float pivotX, pivotY;
        public bool ownPicture;               // the player gave a PNG instead of the drawn one
        public bool hasHeights;
        public float contourInterval;         // metres, used for the heights
        // Where the map lies in the national grid, when the file says so
        public bool georeferenced;
        public double refEast, refNorth;
        public float gridAngle;
        public int crs;
        // The game's coordinates are the paper's in metres plus these, so they are never negative
        // (courses are sent as whole positive metres): ground = paper mm * scale / 1000 + offset
        public double offsetEast, offsetNorth;
        public string author;
        // Who sent the map in and the club that owns it, so the game's owner can ask if a club gets in touch
        public string sender;
        public string ownerClub;
        public string contact;
        public string created;                // ISO date
        // Which version of the map this is (unix seconds of the build or the last edit). A copy newer than the one
        // built into the game is used and shared until the newer one is built in (2026-11-20). 0: before versions.
        public long editedAt;
        public bool permissionConfirmed;      // the uploader says the map's owner allows it
        public double[] boundary;             // the edge of the finished map the player chose (paper mm), or empty for all of it
        // How quick the kinds of ground are (the sliders at import). All in the middle = the game's normal speeds.
        public TerrainSpeeds terrain = new TerrainSpeeds();
        // What the terrain looks like in the 3D view of a TV control (ground, trees, undergrowth); see TerrainLook
        public TerrainLook look = new TerrainLook();
        // A copy of a map another player shared through Unity Cloud (see SharedMaps): their player id and when they
        // shared it (unix seconds). Empty for maps imported on this computer and for maps built into the game.
        public string sharedBy;
        public long sharedAt;
        // Private: only the player who imported it can use it. It is never sent in or shared; other players only
        // get a short-lived copy when the owner hosts a lobby race on it (see PrivateMaps). The map file is kept
        // in the folder as source.<ext> for that, and privateSourceKey is its key in the owner's Cloud Save Files
        // once it has been uploaded (empty before).
        public bool isPrivate;
        public string privateSourceKey;
        // A private map another player gave this player to keep, in a lobby (MapGifts, 2026-12-31): the Unity player id and
        // name of the player who imported it, and whether it was given Open (may be raced in a lobby this player hosts and
        // given on to others) or Locked (only courses and races alone). Empty for everything else.
        public string givenBy;
        public string givenByName;
        public bool givenOpen;
        // The version of the passability rules the grid was built with (SymbolRules.RulesVersion); 0 = before 2026-11-20.
        // A map built with older rules is built again from its file when it is saved in Edit map.
        public int rulesVersion;
        // The version of the ready 3D ground in runheights.bytes (RunTownGround.Newest); 0 = before 2026-12-12
        public int groundVersion;
        // The player's answers about contours the game was unsure of, from Edit map (RunContourField.Answer: five
        // numbers each, game metres). Written into points.json too, so the 3D ground follows them. Empty when none.
        public double[] heightAnswers;
    }

    public class MapPackage
    {
        public MapPackageInfo info;
        public byte[] grid;            // GridBinary version 2
        public string pointsJson;      // GeoJSON, same layer names as the old Illern files
        public string linesJson;
        public byte[] kinds;            // one GroundKind per grid cell, for the runners' map reading
        public byte[] world;            // what the terrain is made of, for the 3D view of a TV control (WorldLayer)
        public byte[] runHeights;       // the run-yourself 3D ground worked out from the contours (RunContours.Bake), gzipped
        public byte[] pictureRgba;     // row 0 at the top
        // On the paper, in mm: the grid, and every object of the map (an exported PNG of the whole map covers that)
        public MapExtent gridExtent;
        public MapExtent fullExtent;
        public double metersPerMm;
        public List<string> log = new List<string>();
    }

    public static class MapPackageBuilder
    {
        public const float ForestCell = 10f;
        public const float SprintCell = 2f;

        // Reads either file type
        public static MapFile ReadMapFile(byte[] bytes)
        {
            bytes = CloudPack.Unzip(bytes);   // as it lies in the cloud
            MapFile map = OcadReader.IsOcad(bytes) ? OcadReader.Read(bytes) : OmapReader.IsOmap(bytes) ? OmapReader.Read(bytes) : null;
            if (map != null)
            {
                SymbolNames.Understand(map);
                SymbolRules.MarkOldNumbers(map);
                SymbolRules.MarkOwnForest(map);
                OpenWater.Mark(map);
                return map;
            }
            throw new InvalidDataException("The file is not a map file the game knows. It reads OCAD files (.ocd, OCAD 6 or newer) and OpenOrienteering Mapper files (.omap/.xmap).");
        }

        public static string DescribeVersion(byte[] bytes)
        {
            if (OcadReader.IsOcad(bytes)) return OcadReader.VersionOf(bytes);
            if (OmapReader.IsOmap(bytes)) return OmapReader.VersionOf(bytes);
            return null;
        }

        // pixelsPerMm: picture resolution (24 is about 600 dpi); maxPictureSide caps it
        public static MapPackage Build(MapFile map, string name, bool sprint, double pixelsPerMm, int maxPictureSide,
                                       bool drawPicture, Action<string, float> progress = null)
        {
            var pkg = new MapPackage();
            void Log(string s) { pkg.log.Add(s); }
            progress?.Invoke("Reading the map", 0.05f);
            Log($"Walls and fences drawn out to what they end against: {WallJoints.Close(map, sprint)}");
            MapExtent whole = MapExtent.Of(map);
            MapExtent extent = MapBoundary.Clip(whole, map.boundary);
            float cell = sprint ? SprintCell : ForestCell;

            progress?.Invoke("Building the grid and the heights", 0.15f);
            MapGrid2 grid = GridBuilder.Build(map, extent, sprint, cell, Log);
            double mpm = map.MetersPerMm;
            var gridExtent = new MapExtent
            {
                minX = extent.minX,
                minY = extent.minY,
                maxX = extent.minX + grid.cols * cell / mpm,
                maxY = extent.minY + grid.rows * cell / mpm
            };
            pkg.gridExtent = gridExtent;
            pkg.fullExtent = MapExtent.Full(map);
            pkg.metersPerMm = mpm;

            // Coordinates start at 1000 m, so a course's points are never negative. Taken from the whole map, not the
            // edge, so a course made on the map imported without an edge stays in the same place on it
            double offE = 1000 - Math.Floor(whole.minX * mpm), offN = 1000 - Math.Floor(whole.minY * mpm);
            var info = new MapPackageInfo
            {
                offsetEast = offE,
                offsetNorth = offN,
                name = name,
                mapType = sprint ? "sprint" : "forest",
                rulesVersion = SymbolRules.RulesVersion,
                groundVersion = global::RunTownGround.Newest(sprint ? "sprint" : "forest"),
                sourceFormat = (map.format + " " + map.version).Trim(),
                scale = (float)map.scale,
                cellSize = cell,
                rows = grid.rows,
                cols = grid.cols,
                minx = (float)(grid.minE + offE + cell / 2.0),
                miny = (float)(grid.minN + offN + cell / 2.0),
                maxx = (float)(grid.minE + offE + (grid.cols - 0.5) * cell),
                maxy = (float)(grid.minN + offN + (grid.rows - 0.5) * cell),
                hasHeights = grid.hasHeights,
                contourInterval = (float)SymbolRules.Equidistance(map),
                georeferenced = map.georeferenced,
                refEast = map.refEast,
                refNorth = map.refNorth,
                gridAngle = (float)map.gridAngle,
                boundary = map.boundary != null && map.boundary.Length >= 6 ? map.boundary : null,
                terrain = map.terrain != null ? map.terrain.Copy() : new TerrainSpeeds(),
                look = map.look != null ? map.look.Safe() : new TerrainLook(),
                heightAnswers = HeightAnswers.Clean(map.heightAnswers),
                crs = map.crsCode,
                created = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                editedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            pkg.info = info;
            pkg.grid = WriteGrid(grid, info);
            pkg.kinds = grid.kind;

            // What grows where, the stones, cliffs and paths: for the 3D view of a TV control. The map works without it.
            WorldLayer world = null;
            try
            {
                var worldSw = System.Diagnostics.Stopwatch.StartNew();
                world = WorldLayer.Build(map, extent, offE, offN, sprint);
                pkg.world = world.ToBytes();
                Log($"World layer: {world.cols} x {world.rows} cells of {world.cell:0.#} m, {world.points.Count} points, {world.lines.Count} lines, {pkg.world.Length / 1024} kB in {worldSw.ElapsedMilliseconds} ms");
            }
            catch (Exception e)
            {
                Log("World layer: could not be made (" + e.Message + "); the map gets no TV controls");
            }

            progress?.Invoke("Picking out stones, paths and streams", 0.35f);
            WriteLayers(map, offE, offN, out pkg.pointsJson, out pkg.linesJson);

            // The 3D ground from the contours, worked out once here and not by every player before their first race on
            // the map (2026-11-25: Fossum took minutes on each computer). The map works without it.
            if (grid.hasHeights)
            {
                progress?.Invoke("Shaping the 3D ground from the contours", 0.4f);
                try
                {
                    var groundSw = System.Diagnostics.Stopwatch.StartNew();
                    pkg.runHeights = global::RunContours.Bake(global::TvHeights.Read(pkg.grid), Encoding.UTF8.GetBytes(pkg.linesJson),
                                                              Encoding.UTF8.GetBytes(pkg.pointsJson), info.contourInterval, null, WorldLayer.LakeTest(world));
                    Log(pkg.runHeights != null
                        ? $"3D ground: {pkg.runHeights.Length / 1024} kB in {groundSw.ElapsedMilliseconds} ms"
                        : "3D ground: the contours could not be solved; it is made in the race from the grid");
                    // The grid's heights (the runners' uphill and downhill, and the ground of a 3D world when the
                    // baked one can't be used) from the same solved ground
                    if (HeightsFromGround(grid.height, grid.rows, grid.cols, info.minx, info.miny, cell, pkg.runHeights))
                        pkg.grid = WriteGrid(grid, info);
                    // A town's streets, bridges and tunnels: made here once, so a race starts at once (2026-12-12)
                    if (sprint && pkg.runHeights != null)
                    {
                        progress?.Invoke("Shaping the streets, bridges and tunnels", 0.5f);
                        groundSw.Restart();
                        pkg.runHeights = global::RunTownGround.AddTo(pkg.runHeights, pkg.world, Encoding.UTF8.GetBytes(pkg.linesJson), RunInterval(info.contourInterval));
                        Log($"Town ground: {groundSw.ElapsedMilliseconds} ms");
                        pkg.grid = GridWithTownHeights(pkg.grid, pkg.runHeights, pkg.world, Encoding.UTF8.GetBytes(pkg.linesJson), RunInterval(info.contourInterval)) ?? pkg.grid;
                    }
                }
                catch (Exception e)
                {
                    pkg.runHeights = null;
                    Log("3D ground: could not be made (" + e.Message + "); it is made in the race");
                }
            }

            if (drawPicture)
            {
                progress?.Invoke("Drawing the map picture", 0.45f);
                double ppm = MapPainter.PixelsPerMm(gridExtent, pixelsPerMm, maxPictureSide - 4);
                // The picture starts at the grid's bottom left corner and is made a multiple of 4 pixels each way,
                // so the graphics card can keep it compressed
                int w = (int)Math.Ceiling(gridExtent.Width * ppm / 4.0) * 4;
                int h = (int)Math.Ceiling(gridExtent.Height * ppm / 4.0) * 4;
                var pictureExtent = new MapExtent
                {
                    minX = gridExtent.minX,
                    minY = gridExtent.minY,
                    maxX = gridExtent.minX + (w - 0.01) / ppm,
                    maxY = gridExtent.minY + (h - 0.01) / ppm
                };
                var painter = new MapPainter(map, pictureExtent, ppm);
                painter.Paint(p => progress?.Invoke("Drawing the map picture", 0.45f + 0.5f * p));
                pkg.pictureRgba = painter.rgba;
                info.pictureWidth = painter.width;
                info.pictureHeight = painter.height;
                info.pixelsPerMeter = (float)(ppm / mpm);
                info.pivotX = (float)(gridExtent.Width * ppm / 2.0);
                info.pivotY = (float)(gridExtent.Height * ppm / 2.0);
            }
            progress?.Invoke("Done", 1f);
            return pkg;
        }

        // Fits a PNG the player exported from OCAD or OOM. It has to show the whole map (all objects), so it covers
        // fullExtent; the result is null and a reason is given if its shape does not match.
        public static bool FitOwnPicture(MapPackage pkg, int width, int height, out string problem)
        {
            problem = null;
            MapExtent full = pkg.fullExtent;
            double ratio = width / (double)height, expected = full.Width / full.Height;
            if (Math.Abs(ratio / expected - 1) > 0.03)
            {
                problem = string.Format(CultureInfo.InvariantCulture,
                    "The picture has the wrong shape ({0} x {1} pixels). Export the whole map, all objects, as PNG: it should be about {2:0.00} times as wide as it is high.",
                    width, height, expected);
                return false;
            }
            double ppmX = width / full.Width, ppmY = height / full.Height;
            MapExtent g = pkg.gridExtent;
            pkg.info.pictureWidth = width;
            pkg.info.pictureHeight = height;
            pkg.info.pixelsPerMeter = (float)(ppmX / pkg.metersPerMm);
            pkg.info.pivotX = (float)((g.minX - full.minX + g.Width / 2) * ppmX);
            pkg.info.pivotY = (float)((g.minY - full.minY + g.Height / 2) * ppmY);
            pkg.info.ownPicture = true;
            return true;
        }

        // ---- The package folder ----

        public const int ThumbnailSide = 768;

        // Writes map.json, grid.bytes, kinds.bytes, world.bytes, runheights.bytes, points.json, lines.json, picture.png and (for a drawn picture) thumb.png.
        // Safe on a background thread. ownPng: a picture the player gave (FitOwnPicture first); its thumbnail is made by the caller.
        public static void WriteFolder(string folder, MapPackage pkg, byte[] ownPng, Action<string, float> progress = null)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "grid.bytes"), pkg.grid);
            File.WriteAllText(Path.Combine(folder, "points.json"), pkg.pointsJson);
            File.WriteAllText(Path.Combine(folder, "lines.json"), pkg.linesJson);
            if (pkg.kinds != null) File.WriteAllBytes(Path.Combine(folder, "kinds.bytes"), pkg.kinds);
            if (pkg.world != null) File.WriteAllBytes(Path.Combine(folder, "world.bytes"), pkg.world);
            string runHeights = Path.Combine(folder, "runheights.bytes");
            if (pkg.runHeights != null) File.WriteAllBytes(runHeights, pkg.runHeights);
            else if (File.Exists(runHeights)) File.Delete(runHeights);   // one from an older build would not match
            if (ownPng != null)
            {
                File.WriteAllBytes(Path.Combine(folder, "picture.png"), ownPng);
            }
            else if (pkg.pictureRgba != null)
            {
                progress?.Invoke("Saving the map picture", 0.96f);
                // 256 colours: a big map as RGBA was over GitHub's 100 MB limit (Oslo 153 MB -> 38 MB), see PngPalette
                PngPalette.Write(Path.Combine(folder, "picture.png"), pkg.pictureRgba, pkg.info.pictureWidth, pkg.info.pictureHeight);
                byte[] thumb = PngFile.Shrink(pkg.pictureRgba, pkg.info.pictureWidth, pkg.info.pictureHeight, ThumbnailSide, out int tw, out int th);
                PngFile.Write(Path.Combine(folder, "thumb.png"), thumb, tw, th);
                pkg.pictureRgba = null;
            }
            WriteInfo(folder, pkg.info);
        }

        // map.json, written by hand so it works without Unity (Unity's JsonUtility reads it back)
        public static void WriteInfo(string folder, MapPackageInfo i)
        {
            var sb = new StringBuilder("{\n");
            void S(string k, string v) { sb.Append("  \"").Append(k).Append("\": \"").Append(Escape(v ?? "")).Append("\",\n"); }
            void N(string k, double v) { sb.Append("  \"").Append(k).Append("\": ").Append(v.ToString("R", CultureInfo.InvariantCulture)).Append(",\n"); }
            void B(string k, bool v) { sb.Append("  \"").Append(k).Append("\": ").Append(v ? "true" : "false").Append(",\n"); }
            S("id", i.id); S("name", i.name); S("mapType", i.mapType); S("sourceFile", i.sourceFile); S("sourceFormat", i.sourceFormat);
            N("scale", i.scale); N("cellSize", i.cellSize); N("rows", i.rows); N("cols", i.cols);
            N("minx", i.minx); N("miny", i.miny); N("maxx", i.maxx); N("maxy", i.maxy);
            N("pictureWidth", i.pictureWidth); N("pictureHeight", i.pictureHeight); N("pixelsPerMeter", i.pixelsPerMeter);
            N("pivotX", i.pivotX); N("pivotY", i.pivotY); B("ownPicture", i.ownPicture); B("hasHeights", i.hasHeights); N("contourInterval", i.contourInterval);
            B("georeferenced", i.georeferenced); N("refEast", i.refEast); N("refNorth", i.refNorth); N("gridAngle", i.gridAngle); N("crs", i.crs);
            N("offsetEast", i.offsetEast); N("offsetNorth", i.offsetNorth);
            if (i.boundary != null && i.boundary.Length >= 6)
            {
                sb.Append("  \"boundary\": [");
                for (int k = 0; k < i.boundary.Length; k++) sb.Append(k > 0 ? "," : "").Append(i.boundary[k].ToString("0.###", CultureInfo.InvariantCulture));
                sb.Append("],\n");
            }
            double[] answers = HeightAnswers.Clean(i.heightAnswers);
            if (answers != null)
            {
                sb.Append("  \"heightAnswers\": [");
                for (int k = 0; k < answers.Length; k++) sb.Append(k > 0 ? "," : "").Append(answers[k].ToString("0.##", CultureInfo.InvariantCulture));
                sb.Append("],\n");
            }
            S("author", i.author); S("sender", i.sender); S("ownerClub", i.ownerClub); S("contact", i.contact); S("created", i.created); N("editedAt", i.editedAt);
            S("sharedBy", i.sharedBy); N("sharedAt", i.sharedAt);
            B("isPrivate", i.isPrivate); S("privateSourceKey", i.privateSourceKey); S("givenBy", i.givenBy); S("givenByName", i.givenByName); B("givenOpen", i.givenOpen); N("rulesVersion", i.rulesVersion); N("groundVersion", i.groundVersion);
            TerrainSpeeds t = i.terrain ?? new TerrainSpeeds();
            sb.Append("  \"terrain\": {");
            void T(string k, float v, bool last = false) { sb.Append('"').Append(k).Append("\": ").Append(v.ToString("0.###", CultureInfo.InvariantCulture)).Append(last ? "" : ", "); }
            T("overall", t.overall); T("roads", t.roads); T("paths", t.paths); T("forest", t.forest); T("lightGreen", t.lightGreen);
            T("midGreen", t.midGreen); T("darkGreen", t.darkGreen); T("marsh", t.marsh); T("stony", t.stony); T("open", t.open);
            T("roughOpen", t.roughOpen); T("paved", t.paved, true);
            sb.Append("},\n");
            TerrainLook look = (i.look ?? new TerrainLook()).Safe();
            sb.Append("  \"look\": {\"ground\": \"").Append(Escape(look.ground)).Append("\", \"forest\": \"").Append(Escape(look.forest)).Append("\", \"town\": \"").Append(Escape(look.town))
              .Append("\", \"undergrowth\": ").Append(look.undergrowth.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(", \"text\": \"").Append(Escape(look.text)).Append("\"},\n");
            sb.Append("  \"permissionConfirmed\": ").Append(i.permissionConfirmed ? "true" : "false").Append("\n}\n");
            File.WriteAllText(Path.Combine(folder, "map.json"), sb.ToString());
        }

        // ---- Grid file: GridBinary version 2 (speed and height per cell, then the StepWalls section) ----

        public static byte[] WriteGrid(MapGrid2 g, MapPackageInfo info)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(0x4452474F);   // "OGRD"
                w.Write(2);
                w.Write(info.minx);
                w.Write(info.miny);
                w.Write(info.maxx);
                w.Write(info.maxy);
                w.Write(g.cellSize);
                w.Write(g.rows);
                w.Write(g.cols);
                var buffer = new byte[g.speed.Length * 4];
                Buffer.BlockCopy(g.speed, 0, buffer, 0, buffer.Length);
                w.Write(buffer);
                w.Write(g.hasHeights);
                Buffer.BlockCopy(g.height, 0, buffer, 0, buffer.Length);
                w.Write(buffer);
                // The steps that cross a wall and where runners stand in partly covered cells (StepWalls, 2026-12-02)
                StepWalls.Write(w, g);
                w.Flush();
                return ms.ToArray();
            }
        }

        // ---- Map objects for the game (points and lines), as GeoJSON in metres ----

        // The game's miss logic looks for these Swedish names, so other symbol sets get them too
        static readonly Dictionary<int, string> SwedishNames = new Dictionary<int, string>
        {
            { 101, "Höjdkurva" }, { 102, "Stödkurva" }, { 103, "Hjälpkurva" },
            { 109, "Punkthöjd" }, { 110, "Avlång punkthöjd" }, { 111, "Liten naturlig grop" }, { 112, "Liten grävd grop" },
            { 201, "Opasserbar brant" }, { 202, "Passerbar brant/Skrent" }, { 204, "Sten" }, { 205, "Stor sten" },
            { 206, "Jättestor sten" }, { 207, "Grupp av stenar" }, { 208, "Blockterräng" }, { 210, "Stenig mark" },
            { 304, "Större bäck" }, { 305, "Passerbart litet vattendrag" }, { 306, "Mindre dike" }, { 309, "Smal sankmark, surdrag" },
            { 415, "Exakt begränsningslinje" }, { 416, "Beståndsgräns" },
            { 502, "Större väg 0.5" }, { 503, "Smal väg" }, { 504, "Körväg" }, { 505, "Stor stig" }, { 506, "Liten stig" },
            { 507, "Liten otydlig stig" }, { 508, "Rågång/Drivningsväg" }, { 509, "Järnväg" },
            { 513, "Stenmur" }, { 516, "Staket / stängsel" }, { 518, "Högt stängsel" }
        };

        public static string LayerName(MapSymbol s)
        {
            // Always the ISOM 2017 number, also for maps drawn with the old numbering, so the game reads every map alike
            int major = SymbolRules.Isom2017Major(s);
            string name = SwedishNames.TryGetValue(major, out string sv) ? sv : s.ownName == null ? s.name : s.name + " (" + s.ownName + ")";
            return (major * 1000 + Math.Min(s.minor, 999)).ToString("000000", CultureInfo.InvariantCulture) + " " + name;
        }

        public static void WriteLayers(MapFile map, double offsetEast, double offsetNorth, out string pointsJson, out string linesJson)
        {
            double mpm = map.MetersPerMm;
            var points = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
            var lines = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
            bool firstPoint = true, firstLine = true;
            foreach (MapObject o in map.objects)
            {
                if (!MapExtent.IsTerrain(o.symbol)) continue;
                double[] edge = map.boundary != null && map.boundary.Length >= 6 ? map.boundary : null;
                if (edge != null && o.kind == SymbolKind.Point && !MapBoundary.Inside(edge, o.parts[0][0], o.parts[0][1])) continue;
                string layer = Escape(LayerName(o.symbol));
                if (o.kind == SymbolKind.Point)
                {
                    if (!firstPoint) points.Append(',');
                    firstPoint = false;
                    points.Append("{\"type\":\"Feature\",\"properties\":{\"Layer\":\"").Append(layer).Append('"');
                    // A slope tick of a contour or form line: the way it points (downhill), so the 3D ground knows a
                    // knoll from a hollow (2026-11-23, Anders wanted the heights right everywhere)
                    if (o.symbol != null && (SymbolRules.IsSlopeTick(o.symbol) || o.symbol.major == 103)
                        && ContourHeights.TickDirection(o.symbol, out double tx, out double ty))
                    {
                        double a = o.angle * Math.PI / 180;
                        double dx = tx * Math.Cos(a) - ty * Math.Sin(a), dy = tx * Math.Sin(a) + ty * Math.Cos(a);
                        points.Append(",\"Down\":[").Append(dx.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                              .Append(dy.ToString("0.###", CultureInfo.InvariantCulture)).Append(']');
                    }
                    points.Append("},\"geometry\":{\"type\":\"Point\",\"coordinates\":[");
                    AppendCoord(points, o.parts[0][0] * mpm + offsetEast, o.parts[0][1] * mpm + offsetNorth);
                    points.Append("]}}");
                }
                else if (o.kind == SymbolKind.Line)
                {
                    List<double[]> lineParts = o.parts;
                    if (edge != null)
                    {
                        lineParts = new List<double[]>();
                        foreach (double[] part in o.parts) lineParts.AddRange(MapBoundary.ClipLine(part, edge));
                    }
                    foreach (double[] p in lineParts)
                    {
                        if (p.Length < 4) continue;
                        if (!firstLine) lines.Append(',');
                        firstLine = false;
                        lines.Append("{\"type\":\"Feature\",\"properties\":{\"Layer\":\"").Append(layer)
                             .Append("\"},\"geometry\":{\"type\":\"LineString\",\"coordinates\":[");
                        // Curves were flattened finely for drawing; every metre or so is plenty for the colliders
                        double lastX = double.NaN, lastY = double.NaN;
                        int n = p.Length / 2;
                        bool firstCoord = true;
                        for (int i = 0; i < n; i++)
                        {
                            double x = p[2 * i] * mpm + offsetEast, y = p[2 * i + 1] * mpm + offsetNorth;
                            bool last = i == n - 1;
                            if (!last && !double.IsNaN(lastX) && MapGeometry.Dist(x, y, lastX, lastY) < 1.0) continue;
                            if (!firstCoord) lines.Append(',');
                            firstCoord = false;
                            lines.Append('[');
                            AppendCoord(lines, x, y);
                            lines.Append(']');
                            lastX = x; lastY = y;
                        }
                        lines.Append("]}}");
                    }
                }
            }
            points.Append(']');
            AppendAnswers(points, map.heightAnswers);
            points.Append('}');
            lines.Append("]}");
            pointsJson = points.ToString();
            linesJson = lines.ToString();
        }

        // The player's answers about uncertain contours (Edit map) after the features of points.json, where
        // RunContourField.ReadAnswers finds them: ,"HeightAnswers":[...]
        static void AppendAnswers(StringBuilder sb, double[] heightAnswers)
        {
            double[] answers = HeightAnswers.Clean(heightAnswers);
            if (answers == null) return;
            sb.Append(",\"HeightAnswers\":[");
            for (int k = 0; k < answers.Length; k++) sb.Append(k > 0 ? "," : "").Append(answers[k].ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(']');
        }

        // The contour interval a race counts with (TvWorldData.ContourInterval)
        public static float RunInterval(double interval) => interval > 0.5 ? (float)interval : 5f;

        // New answers about uncertain contours for a map package on disk, without building the map again: they go into
        // points.json and the 3D ground (runheights.bytes) is made again with them. Slow on a big map: background thread.
        public static void ApplyHeightAnswers(string folder, MapPackageInfo info, double[] answers, Action<string, float> progress = null)
        {
            string pointsFile = Path.Combine(folder, "points.json");
            if (!File.Exists(pointsFile)) throw new FileNotFoundException("The map has no points.json.");
            string text = Encoding.UTF8.GetString(Plain(File.ReadAllBytes(pointsFile)));
            int old = text.LastIndexOf(",\"HeightAnswers\":[", StringComparison.Ordinal);
            int end = text.LastIndexOf('}');
            if (end < 0) throw new InvalidDataException("points.json could not be read.");
            var sb = new StringBuilder(text, 0, old >= 0 ? old : end, text.Length + 64 + (answers != null ? answers.Length * 10 : 0));
            AppendAnswers(sb, answers);
            sb.Append('}');
            File.WriteAllText(pointsFile, sb.ToString());
            info.heightAnswers = HeightAnswers.Clean(answers);

            string runHeights = Path.Combine(folder, "runheights.bytes");
            byte[] grid = ReadPlain(Path.Combine(folder, "grid.bytes")), lines = ReadPlain(Path.Combine(folder, "lines.json"));
            if (!info.hasHeights || grid == null || lines == null) return;
            progress?.Invoke("Shaping the 3D ground from the contours", 0.5f);
            byte[] world = ReadPlain(Path.Combine(folder, "world.bytes"));
            // (from the land's heights, not a town's streets and bridges)
            byte[] land = File.Exists(runHeights) ? GridWithGroundHeights(grid, File.ReadAllBytes(runHeights)) : null;
            byte[] made = global::RunContours.Bake(global::TvHeights.Read(land ?? grid), lines, Encoding.UTF8.GetBytes(sb.ToString()),
                                                   info.contourInterval > 0.5f ? info.contourInterval : 5f, null,
                                                   WorldLayer.LakeTest(world != null ? WorldLayer.FromBytes(world) : null));
            if (made != null)
            {
                if (info.mapType != "forest" && world != null)
                {
                    progress?.Invoke("Shaping the streets, bridges and tunnels", 0.8f);
                    made = global::RunTownGround.AddTo(made, world, lines, RunInterval(info.contourInterval));
                }
                File.WriteAllBytes(runHeights, made);
                info.groundVersion = global::RunTownGround.Newest(info.mapType);
                // The grid's heights follow the answers too
                byte[] withHeights = GridWithGroundHeights(grid, made);
                if (withHeights != null && info.mapType != "forest" && world != null)
                    withHeights = GridWithTownHeights(withHeights, made, world, lines, RunInterval(info.contourInterval)) ?? withHeights;
                if (withHeights != null) File.WriteAllBytes(Path.Combine(folder, "grid.bytes"), withHeights);
            }
            else if (File.Exists(runHeights)) File.Delete(runHeights);   // the old one would not match the new points.json
        }

        // The grid's heights from the 3D ground worked out from the contours (RunContours.Bake), each cell the mean of
        // the ground over it (2026-12-10, Anders on Bergen: under the cliffs, whose tags say the city is low and the
        // mountain high, the ground sloped the other way. The grid's own heights (ContourHeights, a 10 m solve) had a
        // ridge along the steep slope and a hollow on the mountain, and the 3D world fell back on them). False when there
        // is no such ground.
        public static bool HeightsFromGround(float[] height, int rows, int cols, float minx, float miny, float cell, byte[] runHeights)
        {
            if (height == null || height.Length != rows * cols) return false;
            global::TvHeights ground = global::RunContours.Unpack(runHeights);
            if (ground == null || ground.h == null) return false;
            const int Sub = 3;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    double sum = 0;
                    for (int j = 0; j < Sub; j++)
                        for (int i = 0; i < Sub; i++)
                            sum += ground.At(minx + c * cell + ((i + 0.5) / Sub - 0.5) * cell, miny + r * cell + ((j + 0.5) / Sub - 0.5) * cell);
                    height[r * cols + c] = (float)(sum / (Sub * Sub));
                }
            return true;
        }

        // The heights section of a grid.bytes (version 2) put in from the 3D ground; null when it can't be
        public static byte[] GridWithGroundHeights(byte[] grid, byte[] runHeights)
        {
            if (grid == null || grid.Length < 36 || BitConverter.ToInt32(grid, 0) != 0x4452474F || BitConverter.ToInt32(grid, 4) != 2) return null;
            float minx = BitConverter.ToSingle(grid, 8), miny = BitConverter.ToSingle(grid, 12), cell = BitConverter.ToSingle(grid, 24);
            int rows = BitConverter.ToInt32(grid, 28), cols = BitConverter.ToInt32(grid, 32);
            long heightsAt = 36L + (long)rows * cols * 4 + 1;
            if (heightsAt + (long)rows * cols * 4 > grid.Length || grid[heightsAt - 1] == 0) return null;
            var height = new float[rows * cols];
            if (!HeightsFromGround(height, rows, cols, minx, miny, cell, runHeights)) return null;
            var copy = (byte[])grid.Clone();
            Buffer.BlockCopy(height, 0, copy, (int)heightsAt, height.Length * 4);
            return copy;
        }

        // The same on a town's map: each cell as high as the street is where the runner stands in it (2026-12-26, Anders
        // on ML test: a route along the foot of a high wall was reckoned 9 s slower than it should be. A cell's mean took in
        // the ground on top of the wall, so the runner climbed and came down again beside it). Null when it can't be.
        public static byte[] GridWithTownHeights(byte[] grid, byte[] runHeights, byte[] world, byte[] linesJson, float interval)
        {
            if (grid == null || grid.Length < 36 || world == null || linesJson == null || runHeights == null
                || BitConverter.ToInt32(grid, 0) != 0x4452474F || BitConverter.ToInt32(grid, 4) != 2) return null;
            float minx = BitConverter.ToSingle(grid, 8), miny = BitConverter.ToSingle(grid, 12), cell = BitConverter.ToSingle(grid, 24);
            int rows = BitConverter.ToInt32(grid, 28), cols = BitConverter.ToInt32(grid, 32);
            long heightsAt = 36L + (long)rows * cols * 4 + 1, after = heightsAt + (long)rows * cols * 4;
            if (after > grid.Length || grid[heightsAt - 1] == 0) return null;
            byte[] plain = Plain(runHeights);
            global::TvHeights ground = global::RunContours.Unpack(plain);
            WorldLayer layer = WorldLayer.FromBytes(Plain(world));
            if (ground == null || ground.h == null || layer == null) return null;
            global::TvTown drawn = global::TvTown.Make(layer, linesJson, null);   // (it changes the layer, as when the town's ground was made)
            global::TvHeights town = global::RunTownGround.FromPackage(plain, ground, layer, linesJson, interval);
            if (town == null || town.h == null) return null;
            global::GridSteps steps;
            using (var reader = new BinaryReader(new MemoryStream(grid)))
            {
                reader.BaseStream.Position = after;
                steps = global::GridSteps.Read(reader, rows, cols);
            }
            var height = new float[rows * cols];
            // (on a town with floors its ramps too, which are narrower than the ground's cells)
            bool floors = global::RunTownFloors.Of(layer) != null && town.landings != null;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    UnityEngine.Vector2 spot = steps != null ? steps.Offset(c, r) : UnityEngine.Vector2.zero;
                    // (whole centimetres pack much smaller)
                    double e = minx + (c + spot.x) * cell, n = miny + (r + spot.y) * cell;
                    global::TvLanding on = floors ? town.landings.Find(l => l.At(e, n)) : null;
                    if (on != null && on.climb == null && global::RunTownFloors.OnFlight(layer, e, n)) on = null;
                    height[r * cols + c] = (float)Math.Round(on != null ? on.LevelAt(e, n) : town.At(e, n), 2);
                }
            var copy = (byte[])grid.Clone();
            Buffer.BlockCopy(height, 0, copy, (int)heightsAt, height.Length * 4);
            // The edges of streets over other streets, which the 2D race read as ways (TvTownLoneLines.Shut)
            if (steps != null && drawn != null && drawn.shutLines.Count > 0)
            {
                foreach (float[] line in drawn.shutLines)
                    for (int i = 0; i + 3 < line.Length; i += 2)
                        steps.BlockAcross(new UnityEngine.Vector2((line[i] - minx) / cell + 0.5f, (line[i + 1] - miny) / cell + 0.5f),
                                          new UnityEngine.Vector2((line[i + 2] - minx) / cell + 0.5f, (line[i + 3] - miny) / cell + 0.5f));
                copy = steps.Rewritten(copy, after) ?? copy;
            }
            return copy;
        }

        static byte[] ReadPlain(string file) => File.Exists(file) ? Plain(File.ReadAllBytes(file)) : null;

        // A file as it is, or unzipped when it was gzipped (big files of the built-in maps)
        public static byte[] Plain(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return bytes;
            using (var input = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                input.CopyTo(output);
                return output.ToArray();
            }
        }

        static void AppendCoord(StringBuilder sb, double x, double y)
        {
            sb.Append(x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(y.ToString("0.##", CultureInfo.InvariantCulture));
        }

        static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
