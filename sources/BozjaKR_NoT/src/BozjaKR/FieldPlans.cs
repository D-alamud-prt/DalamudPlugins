using System.Numerics;

namespace BozjaKR;

// Location, not the current steering target, determines whether we are circling.
internal sealed class RouteWatch
{
    Vector3 last, heading, start, goal;
    int turns;
    long began = -1, sample;
    float walked, best;
    public void Reset() => began = -1;
    public bool Loop(Vector3 pos, Vector3 dest, long now)
    {
        float distance = Arrival.Horizontal(pos, dest);
        if (began < 0 || now - began > 5200 || now - sample > 1100 ||
            Arrival.Horizontal(goal, dest) > 12 || distance < 4 || distance < best - 1.5f)
        {
            start = last = pos; goal = dest; best = distance; heading = default;
            began = sample = now; walked = turns = 0;
            return false;
        }
        if (now - sample < 140) return false;
        sample = now;
        var delta = pos - last; delta.Y = 0;
        float length = delta.Length();
        if (length < .8f) return false;
        if (length > 12) { Reset(); return false; }
        delta /= length;
        if (Vector3.Dot(heading, delta) < -.60f) turns++;
        last = pos; heading = delta; walked += length;
        return now - began >= 800 && walked >= 6 &&
            ((turns >= 2 && Arrival.Horizontal(start, pos) < walked * .55f) ||
             (walked >= 12 && Arrival.Horizontal(start, pos) < 2.5f));
    }
}

// Only keep the latest actions in memory. Never persist a player name or chat.
internal sealed class ActionsLog
{
    readonly Queue<string> rows = new();
    readonly Dictionary<string, (string Key, long At)> recent = [];
    public IEnumerable<string> Lines => rows.Reverse();
    public void Clear() { rows.Clear(); recent.Clear(); }
    public void Add(string channel, string message, long ms)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string key = message;
        if (channel == "교전" && message.EndsWith("초") && message.LastIndexOf(" · ", StringComparison.Ordinal) is int n && n > 0)
            key = message[..n];
        if (channel == "상태" && message.IndexOf('·') is int dot && dot > 0)
            key = message[..dot].Trim();
        if (recent.TryGetValue(channel, out var previous) &&
            (previous.Key == key || (channel == "상태" && ms - previous.At < 350))) return;
        recent[channel] = (key, ms);
        if (rows.Count >= 60) rows.Dequeue();
        rows.Enqueue($"{DateTime.Now:HH:mm:ss}  {channel} · {message}");
    }
}

internal sealed class Pace
{
    readonly Dictionary<ushort, (int Progress, long At, long Seen, float Speed)> observations = [];
    public void Reset() => observations.Clear();
    public void Observe(ushort id, int progress, long now)
    {
        if (!observations.TryGetValue(id, out var o) || now - o.Seen > 5000 || progress < o.Progress || progress >= 100)
            observations[id] = (progress, now, now, 0);
        else if (now - o.At >= 3000)
            observations[id] = (progress, now, now, .35f * o.Speed + .65f * (progress - o.Progress) * 1000f / (now - o.At));
        else observations[id] = (o.Progress, o.At, now, o.Speed);
    }
    public float Cost(Candidate c, int players, int dangers, bool linked, long now)
    {
        var o = observations.GetValueOrDefault(c.Id);
        float eta = c.Distance / (c.Distance > 25 ? 11f : 6f) + 3;
        bool late = (c.Seconds > 0 && c.Seconds <= eta) ||
            (now - o.Seen < 5000 && o.Speed > .1f && (100 - c.Progress) / o.Speed < eta);
        // Penalize likely misses, but never exclude the only eligible event.
        return (late ? 400 : 0) + Math.Min(3, dangers) * 18 - Math.Min(5, players) * 3 - (linked ? 20 : 0);
    }
}

// Ground probes are speculative. Never wait on a task on the framework thread.
internal sealed class RoutePreview
{
    readonly Dictionary<ushort, (Vector3 End, Task<List<Vector3>> Work)> jobs = [];
    Vector3 origin;
    long started;
    public void Reset()
    {
        foreach (var item in jobs.Values)
            if (!item.Work.IsCompletedSuccessfully && !item.Work.IsCanceled)
                _ = item.Work.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        jobs.Clear();
    }
    public bool Pending => jobs.Count != 0;
    public bool DecisionReady(long now) => Pending && (now - started >= 66 || jobs.Values.All(x => x.Work.IsCompleted));
    public bool NoPath(ushort id) => jobs.TryGetValue(id, out var j) &&
        j.Work.IsCompletedSuccessfully && j.Work.Result is { Count: 0 };
    public bool Ready(INavigation nav, Vector3 pos, List<(ushort Id, Vector3 End)> points, long now)
    {
        if (points.Count == 0 || !nav.Ready) { Reset(); return true; }
        if (jobs.Count == 0)
        {
            origin = pos; started = now;
            foreach (var p in points.Take(3))
                try { jobs[p.Id] = (p.End, nav.Query(pos, p.End, null, 0)); }
                catch { break; }
        }
        return !Pending || DecisionReady(now);
    }
    // A timed-out comparison can still supply the chosen query. The caller
    // resets the preview immediately, observing any discarded async faults.
    public void Handoff(Travel travel, ushort id, Vector3 pos, Vector3 end, long now, int age=600)
    {
        if (Path(id,pos,end,now,age) is { } route)
            travel.Cache(origin,end,route,now);
        else if (jobs.TryGetValue(id,out var job) && !job.Work.IsCompleted &&
            now-started <= age && Vector3.DistanceSquared(pos,origin)<4 && Vector3.DistanceSquared(end,job.End)<1)
            travel.Adopt(origin,end,job.Work,started);
    }
    public List<Vector3>? Path(ushort id, Vector3 pos, Vector3 end, long now, int age = 600)
    {
        if (now - started > age || Vector3.Distance(origin, pos) > 2 || !jobs.TryGetValue(id, out var j) ||
            !j.Work.IsCompletedSuccessfully || Vector3.Distance(j.End, end) > 1) return null;
        var path = j.Work.Result;
        return path is { Count: > 0 } && path.All(p => float.IsFinite(p.LengthSquared())) &&
            Vector3.Distance(path[^1], end) <= 2 ? path : null;
    }
    public static float Length(Vector3 pos, IReadOnlyList<Vector3> path)
    {
        float total = 0;
        foreach (var point in path) { total += Vector3.Distance(pos, point); pos = point; }
        return total;
    }
}

internal sealed class FarmSites
{
    readonly Dictionary<Vector3, long> resting = [];
    public int Index { get; private set; } = -1;
    long empty = -1;
    public void Reset() { Index = -1; resting.Clear(); empty = -1; }
    public int Choose(IReadOnlyList<FarmSpot> sites, Vector3 pos, List<Vector3> free, int radius, long now)
    {
        if (Index >= 0 && Index < sites.Count) return Index;
        Index = Enumerable.Range(0, sites.Count)
            .OrderBy(i => Math.Max(0, resting.GetValueOrDefault(sites[i].Point()) - now))
            .ThenByDescending(i => free.Count(p => sites[i].Contains(p, radius)))
            .ThenBy(i => Arrival.Horizontal(sites[i].Point(), pos)).First();
        return Index;
    }
    public bool Empty(bool reached, bool occupied, long now)
    {
        if (!reached) { Found(); return false; }
        if (empty < 0) empty = now;
        return now - empty >= (occupied ? 2500 : 6000);
    }
    public void Found() => empty = -1;
    public void Leave(Vector3 pos, long now)
    {
        resting[pos] = now + 25000;
        Found(); Index = -1;
    }
}

internal sealed class Rally
{
    Vector3? point;
    long started = -1;
    bool done;
    public void Reset() { done = false; point = null; started = -1; }
    public void Cancel() { point = null; done = true; }
    public Vector3? Choose(Vector3 pos, List<Quarry> mobs, PullLimit bounds, List<Threat> threats, float radius,
        long now, Func<Vector3, Vector3?> snap, Func<Vector3, bool> safe)
    {
        if (done) return null;
        if (started < 0) started = now;
        var ours = mobs.Where(m => m.Mine).ToList();
        bool Valid(Vector3 p) => bounds.Allows(p) && Arrival.Horizontal(pos, p) <= 9 &&
            Math.Abs(p.Y - pos.Y) < 3 && (radius <= 0 || !Detours.Unsafe(p, threats, radius + .5f)) &&
            Travel.FirstRisk(pos, p, [p], threats, radius) == null && safe(p);
        if (ours.Count < 2 || now - started >= 2200 || !bounds.Allows(pos) ||
            ours.All(m => Arrival.Horizontal(m.Position, pos) <= 5))
        { Cancel(); return null; }
        if (point is Vector3 saved)
        {
            if (!Valid(saved) || Arrival.Horizontal(pos, saved) < 1.5f) { Cancel(); return null; }
            return saved;
        }
        // Choose a single point which reduces the spread. Don't chase a moving centroid.
        float Score(Vector3 p) => ours.Sum(m => Math.Max(0, Arrival.Horizontal(p, m.Position) - 4)) +
            .6f * ours.Max(m => Arrival.Horizontal(p,m.Position)) + .35f * Arrival.Horizontal(p, pos);
        float best = Score(pos) - 1;
        var candidates = new List<Vector3>();
        var midpoint = ours.Aggregate(Vector3.Zero,(sum,m)=>sum+m.Position)/ours.Count;
        midpoint.Y = pos.Y;
        if (Arrival.Horizontal(midpoint,pos) is > 1.5f and <= 8) candidates.Add(midpoint);
        for (int i = 0; i < 12; i++)
        {
            float a = i * MathF.Tau / 12;
            var dir = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            candidates.Add(pos + dir * 4); candidates.Add(pos + dir * 7);
        }
        foreach (var p in candidates.OrderBy(Score).Where(bounds.Allows).Take(5))
        {
            if (Score(p) >= best) break;
            if (snap(p) is Vector3 ground && Vector3.Distance(ground, p) <= 2.5f && Score(ground) < best && Valid(ground))
                return point = ground;
        }
        Cancel(); return null;
    }
}
