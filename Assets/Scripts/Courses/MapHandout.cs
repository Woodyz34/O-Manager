using System.Collections.Generic;

// Who sends the host's private map to whom in the lobby (PrivateMaps, 2026-12-30). The host used to send every guest a
// copy, 99 of them in a full lobby. Now it sends two at a time, and every guest who has the map passes it on to two at a
// time, so the number who have it grows quickly and the host sends only the first few. The host's game decides it all
// here; the guests only do as they are told. No Unity in here, so it can be tried out by itself.
public class MapHandout
{
    public const int Host = -1;
    const int AtOnce = 2;              // copies one player sends at the same time
    const float Silent = 60f;          // passed on by a guest, and nothing has come in this time: the guest does not send
    const float Stalled = 240f;        // no more of it has come in this time (a big map on a slow line takes long)

    public struct Guest
    {
        public int id;
        public bool ready;             // has built the map
        public bool held;              // has it, builds it or has built it, and can pass it on
        public bool refused;           // got something else than the host's map
        public int progress;           // 0-100, how far it has come
    }

    public struct Send { public int from, to; }

    class Going { public int from, progress; public float begun, moved; }

    readonly Dictionary<int, Going> going = new Dictionary<int, Going>();   // by the guest who gets it
    readonly HashSet<int> bad = new HashSet<int>();                         // guests who did not pass it on as asked
    readonly Dictionary<int, float> waitUntil = new Dictionary<int, float>();
    readonly Dictionary<int, int> load = new Dictionary<int, int>();
    readonly HashSet<int> here = new HashSet<int>();
    readonly List<int> over = new List<int>();
    readonly List<Send> sends = new List<Send>();

    public void Clear()
    {
        going.Clear();
        bad.Clear();
        waitUntil.Clear();
    }

    // The host could not send it to this guest: again in a while
    public void Failed(int to, float now)
    {
        going.Remove(to);
        waitUntil[to] = now + 10f;
    }

    // What to send now. Called a few times a second with everyone else in the lobby
    public List<Send> Plan(List<Guest> guests, float now)
    {
        sends.Clear();
        here.Clear();
        load.Clear();
        foreach (Guest g in guests) here.Add(g.id);
        over.Clear();
        foreach (int id in going.Keys) if (!here.Contains(id)) over.Add(id);
        foreach (int id in over) going.Remove(id);

        foreach (Guest g in guests)
        {
            if (!going.TryGetValue(g.id, out Going way)) continue;
            if (g.ready || g.held)
            {
                going.Remove(g.id);
                continue;
            }
            if (g.progress != way.progress)
            {
                way.progress = g.progress;
                way.moved = now;
            }
            bool byGuest = way.from != Host;
            bool gone = byGuest && !here.Contains(way.from);
            bool wrong = g.refused && now - way.begun > 5f;
            bool silent = byGuest && g.progress <= 0 && now - way.begun > Silent;
            if (gone || wrong || silent || now - way.moved > Stalled)
            {
                if (byGuest) bad.Add(way.from);
                going.Remove(g.id);
            }
        }
        foreach (Going way in going.Values)
        {
            load.TryGetValue(way.from, out int n);
            load[way.from] = n + 1;
        }

        foreach (Guest g in guests)
        {
            if (g.ready || g.held || going.ContainsKey(g.id)) continue;
            if (waitUntil.TryGetValue(g.id, out float until) && now < until) continue;
            // A guest who has it and sends the least; the host only when none of them can
            int from = Host, least = AtOnce;
            foreach (Guest s in guests)
            {
                if (!s.held || bad.Contains(s.id)) continue;
                load.TryGetValue(s.id, out int n);
                if (n < least) { least = n; from = s.id; }
            }
            load.TryGetValue(from, out int busy);
            if (busy >= AtOnce) break;   // everyone who has it is sending: the next one waits its turn
            load[from] = busy + 1;
            going[g.id] = new Going { from = from, progress = g.progress, begun = now, moved = now };
            sends.Add(new Send { from = from, to = g.id });
        }
        return sends;
    }
}
