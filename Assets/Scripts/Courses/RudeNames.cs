using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MapImport;
using UnityEngine;

// This player's own maps and courses with a name that is not allowed (ChatFilter.RudeName; 2027-01-01, Anders).
// New ones can't get such a name (CourseBuilder, MapImportPanel, MapEditPanel), but there can be old ones. Every game
// leaves them out of what it gets from the cloud (CloudCourses, SharedMaps), so nobody else sees them, and the player who
// made them is asked for a new name at every game start (RudeNamesPopup). Nothing is deleted here or in the cloud: with a
// new name they are back for everyone.
public static class RudeNames
{
    public class Found
    {
        public MapDefinition map;       // one of these two
        public MapPackageInfo info;     // the map's
        public CourseData course;
        public string Name => course != null ? course.name : info.name;
    }

    public static List<Found> Find()
    {
        var list = new List<Found>();
        try
        {
            foreach (MapDefinition map in MapDefinition.All)
            {
                if (map == null || !map.CanEdit) continue;   // only maps imported here
                MapPackageInfo info = MapUpdates.ReadInfo(map.folder);
                if (info != null && ChatFilter.RudeName(info.name)) list.Add(new Found { map = map, info = info });
            }
            foreach (CourseData course in CourseLibrary.Mine())
                if (ChatFilter.RudeName(course.name)) list.Add(new Found { course = course });
        }
        catch (Exception e)
        {
            Debug.LogWarning("RudeNames: could not look through the names: " + e.Message);
        }
        return list;
    }

    // Why a lobby can't race on this course, or null. Alone it can be run as before.
    public static string StartProblem(CourseData course)
    {
        if (course == null) return null;
        if (ChatFilter.RudeName(course.name))
            return "The course's name has a word in it that is not allowed. Give it another name in the course builder first.";
        MapDefinition map = MapDefinition.FindExact(course.mapId);
        if (map != null && ChatFilter.RudeName(map.displayName))
            return "The map's name has a word in it that is not allowed. Give it another name in the course builder (Edit map) first.";
        return null;
    }

    // Gives it its new name, here and for the other players. Returns what to tell the player; throws when it could not be done.
    public static async Task<string> RenameAsync(Found found, string name)
    {
        return found.course != null ? await RenameCourse(found.course, name) : await RenameMap(found.map, found.info, name);
    }

    static async Task<string> RenameCourse(CourseData course, string name)
    {
        course.name = name;
        course.editedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        CourseLibrary.SaveMine(course);
        try
        {
            await CloudCourses.PublishMineAsync();
            return "The course is called " + name + " now.";
        }
        catch (Exception e)
        {
            // Newer here than in the cloud, so it goes there the next time the courses are published
            Debug.LogWarning("RudeNames: " + e);
            return "The course is called " + name + " now. The others see it when the game reaches the cloud again.";
        }
    }

    // The same as a new name in Edit map: a public map is sent in again as a new version
    static async Task<string> RenameMap(MapDefinition map, MapPackageInfo info, string name)
    {
        string folder = map.folder, oldName = info.name, note = "";
        long oldVersion = info.editedAt;
        info.name = name;
        info.editedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!info.isPrivate)
        {
            info.permissionConfirmed = true;   // confirmed when it was imported
            try
            {
                string path = PrivateMaps.SourceFile(folder, info);
                byte[] source;
                if (File.Exists(path)) source = await Task.Run(() => File.ReadAllBytes(path));
                else
                {
                    source = await CloudMaps.LoadOwnSourceAsync(info.id, Path.GetExtension(path));
                    await Task.Run(() => File.WriteAllBytes(path, source));
                }
                byte[] picture = info.ownPicture ? await Task.Run(() => File.ReadAllBytes(Path.Combine(folder, "picture.png"))) : null;
                await CloudMaps.SubmitAsync(info, source, info.sourceFile, picture);
            }
            catch (CloudLimitException)
            {
                note = " It could not be shared: you share as many maps as you can already.";   // it was only on this computer before too
            }
            catch (Exception)
            {
                // The cloud still has the old name: the map keeps it here too, so that the player is asked again
                info.name = oldName;
                info.editedAt = oldVersion;
                throw;
            }
        }
        await Task.Run(() => MapPackageBuilder.WriteInfo(folder, info));
        if (info.isPrivate) PrivateMaps.MapChanged();
        MapDefinition.Refresh();
        return "The map is called " + name + " now." + note;
    }
}
