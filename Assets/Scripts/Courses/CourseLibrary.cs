using System;
using System.Collections.Generic;
using System.IO;
using Fusion;
using Newtonsoft.Json;
using UnityEngine;

// Where courses come from: the ones shipped with the game (Resources/Courses), the ones this player has made
// (saved on this computer and published to the cloud) and the ones other players have published.
public static class CourseLibrary
{
    static List<CourseData> builtIn;
    static List<CourseData> community = new List<CourseData>();

    // The course the next competition is run on. The host picks it in the lobby and the other players
    // receive it from the host; the competition scene reads it when it loads.
    public static CourseData Current { get; set; }

    public static CourseData CurrentOrDefault
    {
        get
        {
            if (Current == null)
            {
                Current = BuiltIn.Count > 0 ? BuiltIn[0] : null;
            }
            return Current;
        }
    }

    // Why a competition can't start on this course, or null. Used by Start game in the lobby (and the same texts in single player).
    public static string StartProblem(CourseData course)
    {
        if (course == null) return "You haven't chosen a course to run. Press Change course and pick one.";
        if (!MapDefinition.Exists(course.mapId)) return "This course is on a map that is not on this computer. Pick another course.";
        return null;
    }

    static string lastLobbyString;
    // The host's course text this computer has set up last (LobbySettingsUI: the player has the course)
    public static string LastLobbyString => lastLobbyString;

    // A player who is not the host takes the course the host has published in the lobby
    public static void ApplyLobbyString(string text)
    {
        if (string.IsNullOrEmpty(text) || text == lastLobbyString)
        {
            return;
        }
        CourseData course = CourseData.FromLobbyString(text);
        if (course != null)
        {
            lastLobbyString = text;
            Current = course;
        }
    }

    // Reads the host's course straight from the host's player object. Used when the competition scene loads,
    // in case the host changed course just before starting.
    public static void ApplyFromHost()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        // A player who joins a lobby that is out racing comes straight into the race, before its own player is there
        // (2026-11-24): the runner of the session tells whether we are the host
        NetworkRunner runner = local != null && local.Runner != null ? local.Runner : UnityEngine.Object.FindAnyObjectByType<NetworkRunner>();
        if (runner == null || !runner.IsRunning || runner.GameMode == GameMode.Single || runner.IsSharedModeMasterClient)
        {
            return;
        }
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player != local && player.Object != null && player.Object.IsValid && !player.Object.HasStateAuthority && player.lobbyCourse.Length > 0)
            {
                ApplyLobbyString(player.LobbyCourseText());
                return;
            }
        }
    }

    // ---- Shipped with the game ----

    public static List<CourseData> BuiltIn
    {
        get
        {
            if (builtIn == null)
            {
                builtIn = new List<CourseData>();
                foreach (TextAsset asset in Resources.LoadAll<TextAsset>("Courses"))
                {
                    CourseData course = Parse(asset.text);
                    if (course != null)
                    {
                        course.builtIn = true;
                        builtIn.Add(course);
                    }
                }
                builtIn.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            }
            return builtIn;
        }
    }

    public static CourseData FindBuiltIn(string id)
    {
        foreach (CourseData course in BuiltIn)
        {
            if (course.id == id) return course;
        }
        return null;
    }

    // ---- Made by this player ----

    static string Folder => Path.Combine(Application.persistentDataPath, "Courses");

    // The ids of deleted courses, one on each line: a course that is still in the cloud, or on another computer with the
    // same account, must not come back (CloudCourses.PublishMineAsync)
    static string DeletedFile => Path.Combine(Folder, "deleted.txt");

    public static HashSet<string> Deleted()
    {
        HashSet<string> ids = new HashSet<string>();
        if (!File.Exists(DeletedFile)) return ids;
        foreach (string line in File.ReadAllLines(DeletedFile)) if (line.Trim().Length > 0) ids.Add(line.Trim());
        return ids;
    }

    public static void SetDeleted(HashSet<string> ids)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllLines(DeletedFile, ids);
    }

    // Another player uses this computer now (CloudProgress): the courses of the one before are put aside until they are
    // back. Not in the Editor, which has the same folder as the built game but is another player.
    public static void SwitchOwner(string before, string now)
    {
        if (Application.isEditor) return;
        try
        {
            string aside = Folder + " " + before, theirs = Folder + " " + now;
            if (Directory.Exists(Folder))
            {
                // (an old one is in the way only if the game was closed in the middle of this)
                if (Directory.Exists(aside)) Directory.Move(aside, aside + " " + DateTime.UtcNow.Ticks);
                Directory.Move(Folder, aside);
            }
            if (Directory.Exists(theirs)) Directory.Move(theirs, Folder);
        }
        catch (Exception e)
        {
            Debug.LogWarning("CourseLibrary: could not put the courses aside: " + e.Message);
        }
    }

    public static List<CourseData> Mine()
    {
        List<CourseData> courses = new List<CourseData>();
        if (!Directory.Exists(Folder))
        {
            return courses;
        }
        foreach (string file in Directory.GetFiles(Folder, "*.json"))
        {
            try
            {
                CourseData course = Parse(File.ReadAllText(file));
                if (course != null) courses.Add(course);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CourseLibrary: could not read " + file + ": " + e.Message);
            }
        }
        courses.Sort((a, b) => b.createdAt.CompareTo(a.createdAt));
        return courses;
    }

    public static void SaveMine(CourseData course)
    {
        Directory.CreateDirectory(Folder);
        // Written beside the old file and then swapped in, so a crash or a full disk can't leave half a course
        string file = Path.Combine(Folder, course.id + ".json");
        string fresh = file + ".tmp";
        File.WriteAllText(fresh, JsonConvert.SerializeObject(course, Formatting.Indented));
        if (File.Exists(file)) File.Replace(fresh, file, null);
        else File.Move(fresh, file);
    }

    public static void DeleteMine(string id)
    {
        string file = Path.Combine(Folder, id + ".json");
        if (File.Exists(file))
        {
            File.Delete(file);
        }
        HashSet<string> deleted = Deleted();
        if (deleted.Add(id)) SetDeleted(deleted);
    }

    // ---- Published by other players ----

    public static List<CourseData> Community => community;

    public static void SetCommunity(List<CourseData> courses)
    {
        community = courses ?? new List<CourseData>();
    }

    // ---- JSON ----

    public static CourseData Parse(string json)
    {
        try
        {
            CourseData course = JsonConvert.DeserializeObject<CourseData>(json);
            if (course == null || course.controls == null) return null;
            course.Normalize();
            return course;
        }
        catch (Exception e)
        {
            Debug.LogWarning("CourseLibrary: could not read course: " + e.Message);
            return null;
        }
    }

    public static string ToJson(CourseData course)
    {
        return JsonConvert.SerializeObject(course, Formatting.Indented);
    }
}
