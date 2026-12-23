using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;

// Reads the files of the map that is about to be raced while the players are still in the lobby (2026-12-23, Anders:
// short loading times matter very much). A map picture is up to 350 MB on the disk, and reading it was a large part of
// the wait on the loading page. The computer keeps files it has just read in its spare memory, so when the race loads
// the same files a little later they are there at once.
//
// Nothing is kept by the game itself: the files are read in small pieces and let go. A computer short of memory simply
// drops them again, and the race loads as before.
public static class MapWarmUp
{
    const int WaitMs = 1500;                    // a player looking through courses should not start a read for each
    static string wanted;                       // the last map asked for
    static readonly HashSet<string> done = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        lock (done) done.Clear();
        wanted = null;
    }

    // The course chosen for the next race. Quick, may be called every frame. Main thread.
    public static void Soon(CourseData course)
    {
        if (course == null || course.mapId == wanted) return;
        wanted = course.mapId;
        MapDefinition map = MapDefinition.FindExact(course.mapId);
        if (map == null)
        {
            wanted = null;      // perhaps still on its way from the host: look again next time
            return;
        }
        string id = course.mapId;
        lock (done) if (done.Contains(id)) return;
        MapBackground background = map.GetBackground(course.background);
        var files = new List<string>();
        string folder = null;
        if (MapPackages.IsFile(map.gridName)) folder = Path.GetDirectoryName(map.gridName.Substring(MapPackages.FilePrefix.Length));
        string builtIn = background != null ? MapPictureFiles.BuiltInId(background.spritePath) : null;
        if (builtIn != null)
        {
            files.Add(MapPack.ReadyFile(builtIn));
            files.Add(MapPictureFiles.ReadyFile(builtIn));
        }
        var thread = new Thread(() => Read(id, folder, files)) { IsBackground = true, Name = "Map warm-up", Priority = System.Threading.ThreadPriority.BelowNormal };
        thread.Start();
    }

    static void Read(string id, string folder, List<string> files)
    {
        try
        {
            Thread.Sleep(WaitMs);
            if (wanted != id) return;
            if (folder != null && Directory.Exists(folder))
            {
                foreach (string file in Directory.GetFiles(folder))
                {
                    string ending = Path.GetExtension(file);
                    if (ending == ".tmp") continue;
                    // The picture is read from its ready file when there is one
                    if (ending == ".png" && File.Exists(file + MapPictureFiles.Extension)) continue;
                    files.Add(file);
                }
            }
            var piece = new byte[1 << 20];
            foreach (string file in files)
            {
                if (!File.Exists(file)) continue;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1))
                    while (stream.Read(piece, 0, piece.Length) > 0)
                        if (wanted != id) return;       // another map was chosen
            }
            lock (done) done.Add(id);
        }
        catch (Exception)
        {
            // Only a head start: the race reads the files itself and says what is wrong
        }
    }
}
