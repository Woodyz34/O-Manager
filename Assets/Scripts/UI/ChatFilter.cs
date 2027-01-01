using System.Collections.Generic;
using System.Text;
using UnityEngine;

// Hides rude words in the chat, Swedish and English (2027-01-01, Anders). Unity's Safe Text does not know Swedish, so this
// is the game's own list. Each word of a message is compared after it is made plain (lower case, 4 -> a, 0 -> o, @ -> a,
// the same letter many times -> once), so "F1TTAAA" is caught too. A hidden word is shown as stars, on the computer that
// shows it: the setting (Settings > General) works at once, also for old messages and players with older versions.
// Only hard words: sexual words, slurs and insults. Mild swearing like "fan", "skit", "damn" goes through.
public static class ChatFilter
{
    const string Key = "Chat.Filter";

    public static bool On
    {
        get => PlayerPrefs.GetInt(Key, 1) == 1;
        set { PlayerPrefs.SetInt(Key, value ? 1 : 0); PlayerPrefs.Save(); Changed?.Invoke(); }
    }

    public static event System.Action Changed;

    // A word is made plain twice: as it is, and with no letter twice in a row ("fuuuck" -> "fuck", "fitta" -> "fita").
    // It is rude when either form is in Words, starts like one of Starts, or has one of Inside in it.
    static readonly HashSet<string> Words = new HashSet<string>
    {
        // Swedish
        "hora", "horan", "horor", "hororna", "slyna", "slynan", "slynor", "subba", "subban", "subbor",
        "neger", "negern", "negrer", "negrerna", "blatte", "blatten", "blattar", "mongo", "mongot", "mongon",
        "kuk", "kuken", "kukar", "fita", "fitan", "fitor", "pedo", "pedofil", "bogjavel",
        // English
        "cunt", "cunts", "whore", "whores", "bitch", "bitches", "fag", "fags", "faggot", "faggots",
        "retard", "retards", "retarded", "cock", "cocks", "pussy", "pussies", "dick", "dicks", "rape", "raped", "rapist",
        "nigga", "niggas", "wanker", "wankers", "twat", "twats",
    };

    // Ordinary words that become a rude one when they are made plain ("Kan du höra mig?"), found with a Swedish and an English
    // word list. "slut" is not in the list above for the same reason: it is Swedish for "the end" (2027-01-01).
    static readonly HashSet<string> Innocent = new HashSet<string> 
    {
        "höra", "horror", "rapped", "snigger", "sniggers", "sniggered", "sniggering",
    };

    static readonly string[] Starts =
    {
        "fitun", "fitsk", "fitjavel", "kuksug", "kukhuv", "kukjav", "knul", "runka", "runkar", "horung", "horjavel",
        "valdta", "dickhead", "cocksuck", "motherf", "bitchass",
    };

    static readonly string[] Inside = { "fuck", "nigger", "nigga", "fitta", "kuksug", "cunt", "whore" };

    // The message with every rude word as stars (the text as it is when the filter is off)
    public static string Clean(string text)
    {
        if (!On || string.IsNullOrEmpty(text)) return text;
        StringBuilder sb = null;
        int i = 0;
        while (i < text.Length)
        {
            if (!IsWordChar(text[i])) { i++; continue; }
            int start = i;
            while (i < text.Length && IsWordChar(text[i])) i++;
            if (!Rude(text.Substring(start, i - start))) continue;
            sb ??= new StringBuilder(text);
            for (int k = start; k < i; k++) sb[k] = '*';
        }
        return sb != null ? sb.ToString() : text;
    }

    public static bool Rude(string word) =>
        !Innocent.Contains(word.ToLowerInvariant()) && (Matches(Plain(word, false)) || Matches(Plain(word, true)));

    // ---- Names of maps, courses and lobbies (2027-01-01, Anders) ----
    // Everybody sees them, so the same words are not allowed there at all, whatever the setting for the chat is.

    public const string NameProblem = "That name has a word in it that is not allowed. Choose another name.";

    // Harder than the chat: "k u k", "k.u.k" and "kuk_1" are caught too
    public static bool RudeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var letters = new StringBuilder();   // letters that stand one by one, put together
        int i = 0;
        while (i < name.Length)
        {
            if (!InName(name[i])) { i++; continue; }
            int start = i;
            while (i < name.Length && InName(name[i])) i++;
            string word = name.Substring(start, i - start);
            if (Rude(word)) return true;
            if (word.Length == 1) letters.Append(word);
            else
            {
                if (letters.Length > 2 && Rude(letters.ToString())) return true;
                letters.Clear();
            }
        }
        return letters.Length > 2 && Rude(letters.ToString());
    }

    static bool InName(char c) => char.IsLetterOrDigit(c) || c == '@' || c == '$';

    // A name another player wrote, or instead when it is not allowed
    public static string SafeName(string name, string instead) => RudeName(name) ? instead : name;

    static bool Matches(string plain)
    {
        if (plain.Length < 2) return false;
        if (Words.Contains(plain)) return true;
        foreach (string s in Starts) if (plain.StartsWith(s, System.StringComparison.Ordinal)) return true;
        foreach (string s in Inside) if (plain.IndexOf(s, System.StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '@' || c == '$' || c == '*' || c == '_';

    // Lower case, Swedish letters and look-alike digits as plain letters (once: no letter twice in a row)
    static string Plain(string word, bool once)
    {
        var sb = new StringBuilder(word.Length);
        char last = '\0';
        foreach (char raw in word.ToLowerInvariant())
        {
            char c = raw switch
            {
                'å' or 'ä' or 'à' or 'á' or '4' or '@' => 'a',
                'ö' or 'ø' or 'ó' or '0' => 'o',
                'é' or 'è' or '3' => 'e',
                '1' or 'í' => 'i',
                '5' or '$' => 's',
                '7' => 't',
                'ü' => 'u',
                _ => raw,
            };
            if (!char.IsLetter(c)) continue;
            if (once && c == last) continue;
            sb.Append(c);
            last = c;
        }
        return sb.ToString();
    }
}
