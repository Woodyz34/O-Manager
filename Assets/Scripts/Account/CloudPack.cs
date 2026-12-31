using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Makes what goes to Unity Cloud smaller, without losing any of it (2026-12-31, Anders: "så lite data som möjligt i
// molnet"). What was sent before this, or by an older game, is read as it is.
//   map files   gzip
//   texts       "z1:" + deflate + base64, only when that is shorter
//   replays     each point is written as the step from the one before, then packed like a text (a fifth or less)
public static class CloudPack
{
    const string Mark = "z1:";
    // What another player's game wrote is not trusted: a small file can unpack to gigabytes
    const int MaxText = 8 * 1024 * 1024;
    public const long MaxFile = 150L * 1024 * 1024;

    // ---- Files ----

    public static byte[] Zip(byte[] bytes)
    {
        if (IsZip(bytes)) return bytes;
        using (var output = new MemoryStream())
        {
            using (var zip = new GZipStream(output, CompressionLevel.Optimal, true)) zip.Write(bytes, 0, bytes.Length);
            return output.Length < bytes.Length ? output.ToArray() : bytes;
        }
    }

    // A file as it was before Zip
    public static byte[] Unzip(byte[] bytes)
    {
        if (!IsZip(bytes)) return bytes;
        using (var zip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress)) return ReadAll(zip, MaxFile);
    }

    static bool IsZip(byte[] bytes) => bytes != null && bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b;

    static byte[] ReadAll(Stream from, long most)
    {
        using (var output = new MemoryStream())
        {
            var piece = new byte[81920];
            for (int n; (n = from.Read(piece, 0, piece.Length)) > 0;)
            {
                if (output.Length + n > most) throw new InvalidDataException("Too big when unpacked.");
                output.Write(piece, 0, n);
            }
            return output.ToArray();
        }
    }

    // ---- Texts ----

    public static string Pack(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        using (var output = new MemoryStream())
        {
            using (var zip = new DeflateStream(output, CompressionLevel.Optimal, true)) zip.Write(bytes, 0, bytes.Length);
            string packed = Mark + Convert.ToBase64String(output.GetBuffer(), 0, (int)output.Length);
            return packed.Length < bytes.Length ? packed : text;
        }
    }

    public static string Unpack(string text)
    {
        if (text == null || !text.StartsWith(Mark, StringComparison.Ordinal)) return text;
        byte[] bytes = Convert.FromBase64String(text.Substring(Mark.Length));
        using (var zip = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress))
            return Encoding.UTF8.GetString(ReadAll(zip, MaxText));
    }

    // ---- Replays (ContestRun.EncodeRace and EncodeChoices) ----

    const string Steps = "d";     // in the packed text: the points are steps

    public static string PackReplay(string json)
    {
        if (json == null || !(json.StartsWith("{\"v\":1,\"k\":\"race\"", StringComparison.Ordinal) || json.StartsWith("{\"v\":1,\"k\":\"rc\"", StringComparison.Ordinal)))
            return Pack(json);
        JObject o = JObject.Parse(json);
        Walk(o, false);
        o[Steps] = 1;
        return Pack(o.ToString(Formatting.None));
    }

    public static string UnpackReplay(string packed)
    {
        string json = Unpack(packed);
        if (json == null || !json.EndsWith(",\"" + Steps + "\":1}", StringComparison.Ordinal)) return json;
        JObject o = JObject.Parse(json);
        o.Remove(Steps);
        Walk(o, true);
        return o.ToString(Formatting.None);
    }

    // Times (t), controls (c) and points (p: east, north, east, north ...) of the race, or of every route
    static void Walk(JObject o, bool back)
    {
        Turn(o["t"] as JArray, 1, back);
        Turn(o["c"] as JArray, 1, back);
        Turn(o["p"] as JArray, 2, back);
        foreach (string list in new[] { "legs", "r" })
            if (o[list] is JArray parts)
                foreach (JToken part in parts) Walk((JObject)part, back);
    }

    static void Turn(JArray numbers, int stride, bool back)
    {
        if (numbers == null) return;
        var last = new long[stride];
        for (int i = 0; i < numbers.Count; i++)
        {
            long n = (long)numbers[i], was = last[i % stride];
            long turned = back ? was + n : n - was;
            last[i % stride] = back ? turned : n;
            numbers[i] = turned;
        }
    }
}
