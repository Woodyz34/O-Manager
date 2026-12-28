using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Only players with the same version of the game race together (2026-12-28, Anders: after a 3D race everyone but the
// last one in got an empty results page). What the players tell each other lies in a fixed order (the [Networked]
// values of NetworkPlayer), and 2.7.0 put one value more in the middle: a 2.6 and a 2.7 in the same lobby saw each
// other run, but read each other's names and times from the wrong places.
// The version goes with the lobby (a session property), so the lobby list can say which one it needs.
public static class GameVersion
{
    const string Key = "version";

    // The versions up to 2.7 do not send theirs and can not be asked to check. They are kept apart by Photon itself,
    // which only lets those with the same text here see each other. Not to be changed for new versions.
    public const string PhotonGroup = "versions-checked";

    public static void AddTo(Dictionary<string, SessionProperty> properties)
    {
        properties[Key] = Application.version;
    }

    // The lobby's version when it is another than this game's, else null
    public static string Other(SessionInfo info)
    {
        if (info == null || !info.IsValid) return null;
        var props = info.Properties;
        if (props == null || !props.TryGetValue(Key, out SessionProperty value) || !value.IsString) return null;
        string version = (string)value;
        return version == Application.version ? null : CourseData.SafeText(version, 16);
    }

    public static string Why(string other)
    {
        return "This lobby plays version " + other + " of the game and you have " + Application.version
               + ". Everyone in a lobby needs the same version: update the game from the main menu.";
    }
}
