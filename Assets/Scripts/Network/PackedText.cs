using System.Text;
using Fusion;
using UnityEngine;

// Text kept in a [Networked] NetworkArray<int>: the byte count in the first int, then the UTF-8 bytes, four to an int.
// A NetworkString takes four bytes for every character, and the player object's long lobby texts made it ~21 KB.
// Fusion keeps a copy of every changed player object for every tick, and with 15 players racing its network memory
// ran out and the race never started (2026-12-07). Packed, the same texts take a quarter of the room.
public sealed class PackedText
{
    int[] seen = new int[0];
    string value = "";

    // The text, read again only when the ints have changed (no new string every frame)
    public string Read(NetworkArray<int> packed)
    {
        int room = (packed.Length - 1) * 4;
        int bytes = Mathf.Clamp(packed[0], 0, room);
        int words = 1 + (bytes + 3) / 4;
        bool same = seen.Length == words;
        for (int i = 0; same && i < words; i++) same = seen[i] == packed[i];
        if (same) return value;
        if (seen.Length != words) seen = new int[words];
        for (int i = 0; i < words; i++) seen[i] = packed[i];
        byte[] buffer = new byte[bytes];
        for (int i = 0; i < bytes; i++) buffer[i] = (byte)(seen[1 + i / 4] >> (8 * (i % 4)));
        value = Encoding.UTF8.GetString(buffer);
        return value;
    }

    // Writes only the ints that change. Text longer than the room is cut, never in the middle of a character.
    public static void Write(NetworkArray<int> packed, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
        int room = (packed.Length - 1) * 4;
        int n = bytes.Length;
        if (n > room)
        {
            n = room;
            while (n > 0 && (bytes[n] & 0xC0) == 0x80) n--;
        }
        for (int w = 0; w < packed.Length - 1; w++)
        {
            int v = 0;
            for (int k = 0; k < 4; k++)
            {
                int i = w * 4 + k;
                if (i < n) v |= bytes[i] << (8 * k);
            }
            if (packed[w + 1] != v) packed.Set(w + 1, v);
        }
        if (packed[0] != n) packed.Set(0, n);
    }

    // How many bytes a text takes (CourseData.MaxLobbyChars counts these)
    public static int Size(string text) => string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);
}
