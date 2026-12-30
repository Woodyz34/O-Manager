using System;
using System.Collections.Generic;

// Searching and filtering course lists (the lobby's course page and the single-player page)
public static class CourseFilter
{
    public enum Kind { All, Individual, Relay, Forest, Sprint }

    public static bool MatchesTypes(CourseData course, HashSet<string> types)
    {
        if (course == null) return false;
        if (types == null || types.Count == 0) return true;
        bool format = types.Contains("Individual") || types.Contains("Relay");
        if (format && !types.Contains(course.IsRelay() ? "Relay" : "Individual")) return false;
        bool ground = types.Contains("Forest") || types.Contains("Sprint");
        if (ground && !types.Contains(course.IsSprint() ? "Sprint" : "Forest")) return false;
        return true;
    }

    public static bool Matches(CourseData course, string search, HashSet<string> types)
    {
        return MatchesTypes(course, types) && Matches(course, search, Kind.All);
    }

    public static Kind Next(Kind kind) => (Kind)(((int)kind + 1) % 5);

    // The search matches the course name, the author, the map and words like "relay" or "forked"
    public static bool Matches(CourseData course, string search, Kind kind)
    {
        if (course == null) return false;
        if (kind == Kind.Relay && !course.IsRelay()) return false;
        if (kind == Kind.Individual && course.IsRelay()) return false;
        if (kind == Kind.Forest && course.IsSprint()) return false;
        if (kind == Kind.Sprint && !course.IsSprint()) return false;
        if (string.IsNullOrWhiteSpace(search)) return true;
        MapDefinition map = MapDefinition.FindExact(course.mapId);
        string text = (course.name + " " + course.author + " " + (map != null ? map.displayName + " " : "") + (course.IsRelay() ? "relay stafett " + course.legs + " legs" + (course.AnyForks() ? " forked gafflad" : "") : "individual") + (course.IsSprint() ? " sprint" : " forest skog")).ToLowerInvariant();
        foreach (string word in search.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!text.Contains(word)) return false;
        }
        return true;
    }

    public static string Facts(CourseData course)
    {
        return course.IsRelay()
            ? "Relay, " + course.legs + " legs" + (course.AnyForks() ? ", forked" : "")
            : course.controls.Count + " controls  ·  " + course.LengthText();
    }
}
