using System;

// How much one player may have in the cloud (2026-12-31, Anders), so that nobody fills it for everyone else.
//   maps     shared and not built into the game yet; when they have been built in they are taken out of the cloud and
//            no longer count. Private maps are never in the cloud
//   courses  far more than anybody makes, but every game reads everybody's courses when it starts
// Nothing that is there already is taken away: a map that is shared can be edited, and a course that is saved too.
public static class CloudLimits
{
    public const int MaxMaps = 10;
    public const long MaxMapBytes = 100L * 1024 * 1024;      // all of a player's map files and pictures together
    public const int MaxCourses = 500;
    public const int MaxCourseBytes = 1024 * 1024;
    public const string Mail = "anders.skoglund.tranas@gmail.com";     // he builds the maps into the game

    const string Then = "\n\nWhen your maps have been built into the game they no longer count, and you can share new ones. " +
        "Wait for the next update of the game, or write to " + Mail + " and ask for your maps to be built in.";

    // Null when the map may be shared. others: how many other maps this player shares; otherBytes: all their files.
    // shared: this map is shared already, and takes oldBytes
    public static string MapProblem(int others, long otherBytes, bool shared, long oldBytes, long newBytes)
    {
        if (!shared && others >= MaxMaps)
            return "You share " + others + " maps now, and one player can share " + MaxMaps + " at a time. This keeps the cloud from filling up." + Then;
        if (otherBytes + newBytes > MaxMapBytes && newBytes > oldBytes)
            return "With this map your shared maps would take " + Megabytes(otherBytes + newBytes) + " MB in the cloud, and one player can use " +
                   Megabytes(MaxMapBytes) + " MB." + (others == 0 ? "\n\nTry without a picture of your own, or with a smaller one." : Then);
        return null;
    }

    // Null when a new course may be saved. count and bytes with the new one
    public static string CourseProblem(int count, int bytes)
    {
        if (count <= MaxCourses && bytes <= MaxCourseBytes) return null;
        return (count > MaxCourses ? "You have " + (count - 1) + " courses, and one player can have " + MaxCourses + "."
                                   : "Your courses take all the room one player has in the cloud.") + " Delete a course before you save a new one.";
    }

    static long Megabytes(long bytes) => (bytes + 1024 * 1024 - 1) / (1024 * 1024);
}

// Too much in the cloud. The message is meant for the player.
public class CloudLimitException : InvalidOperationException
{
    public CloudLimitException(string message) : base(message) { }
}
