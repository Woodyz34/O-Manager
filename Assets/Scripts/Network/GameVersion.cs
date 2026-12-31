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
    const string LayoutKey = "net";

    // The versions up to 2.7 do not send theirs and can not be asked to check. They are kept apart by Photon itself,
    // which only lets those with the same text here see each other. Not to be changed for new versions.
    public const string PhotonGroup = "versions-checked";

    public static void AddTo(Dictionary<string, SessionProperty> properties)
    {
        properties[Key] = Application.version;
        properties[LayoutKey] = Layout;
    }

    // 2026-12-31 (Anders: "Behaviour count mismatch 3 2" when a player joined): the version text is only set by
    // Build release, so the Editor on a newer branch still says the last released version. 2.9.0 took a script off
    // the player prefab, so an Editor on 2.9.0 and a built 2.8.0 both said "2.8.0", met in one lobby, and Fusion
    // could not make the other's player. This fingerprint of what the players send (every NetworkBehaviour and how
    // many words it holds) tells such builds apart even when their version texts are the same.
    static string layout;
    public static string Layout
    {
        get
        {
            if (layout != null) return layout;
            var parts = new List<string>();
            foreach (System.Type t in typeof(NetworkPlayer).Assembly.GetTypes())
            {
                if (t.IsAbstract || !typeof(NetworkBehaviour).IsAssignableFrom(t)) continue;
                var weaved = (NetworkBehaviourWeavedAttribute)System.Attribute.GetCustomAttribute(t, typeof(NetworkBehaviourWeavedAttribute), false);
                parts.Add(t.FullName + ":" + (weaved != null ? weaved.WordCount : -1));
            }
            parts.Sort(System.StringComparer.Ordinal);
            uint hash = 2166136261; // FNV-1a: the same on every computer, unlike string.GetHashCode
            foreach (char c in string.Join(";", parts)) { hash ^= c; hash *= 16777619; }
            layout = hash.ToString("x8");
            return layout;
        }
    }

    // The lobby's version when it is another than this game's, else null
    public static string Other(SessionInfo info)
    {
        if (info == null || !info.IsValid) return null;
        var props = info.Properties;
        if (props == null || !props.TryGetValue(Key, out SessionProperty value) || !value.IsString) return null;
        string version = CourseData.SafeText((string)value, 16);
        if ((string)value != Application.version) return version;
        // Same version text: still another build when what the players send differs (or is not said, as by 2.8.0)
        bool sameLayout = props.TryGetValue(LayoutKey, out SessionProperty net) && net.IsString && (string)net == Layout;
        return sameLayout ? null : version + " (another build)";
    }

    public static string Why(string other)
    {
        if (other.EndsWith(" (another build)"))
            return "This lobby was started with another build of version " + Application.version
                   + " (for example one from the Unity Editor). Everyone in a lobby needs the same build of the game.";
        return "This lobby plays version " + other + " of the game and you have " + Application.version
               + ". Everyone in a lobby needs the same version: update the game from the main menu.";
    }
}
