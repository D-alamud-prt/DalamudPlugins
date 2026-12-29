using System.Numerics;

namespace BozjaKR;

// Only run the clock while a route is actually being followed. A new path
// command isn't progress. Reset on measured displacement, not on reissue.
internal sealed class ProgressWatch
{
    Vector3 anchor;
    long since = -1;
    int stage;
    public void Reset() { since = -1; stage = 0; }
    public int Observe(Vector3 pos, long now, bool walking)
    {
        if (!walking) { Reset(); return 0; }
        if (since < 0 || Vector3.DistanceSquared(anchor,pos) >= .09f)
        {
            anchor = pos; since = now; stage = 0;
            return 0;
        }
        int next = (now - since) switch { >= 4000 => 4, >= 2000 => 3, >= 1000 => 2, >= 500 => 1, _ => 0 };
        if (next <= stage) return 0;
        return stage = next;
    }
}

// Session-local samples of short stretches actually travelled. They only
// nominate waypoints. The current mesh, height and patrol checks still apply.
internal sealed class Trail
{
    readonly Queue<(Vector3 Start, Vector3 End, long At)> segments = new();
    readonly Queue<(Vector3 Start, Vector3 Goal, long At)> failures = new();
    Vector3? last;
    long stamp;
    public void Break() => last = null;
    public void Reset() { Break(); segments.Clear(); failures.Clear(); }
    public void Observe(Vector3 pos, long now)
    {
        if (last is Vector3 a && now-stamp <= 2500)
        {
            float d = Arrival.Horizontal(pos,a);
            if (d < 6) return;
            if (d <= 13 && Math.Abs(a.Y-pos.Y) < 4)
            {
                if (segments.Count >= 256) segments.Dequeue();
                segments.Enqueue((a,pos,now));
            }
        }
        last = pos; stamp = now;
    }
    public void Reject(Vector3 pos, Vector3 dest, long now)
    {
        if (failures.Count >= 24) failures.Dequeue();
        failures.Enqueue((pos,dest,now));
    }
    public bool FailedHere(Vector3 pos, Vector3 dest, long now)
        => failures.Any(f => now-f.At < 90000 && Vector3.DistanceSquared(f.Start,pos) < 49 &&
            Vector3.DistanceSquared(f.Goal,dest) < 144);
    public Vector3? Waypoint(Vector3 pos, Vector3 dest, List<Threat> mobs, float radius, long now,
        Func<Vector3,Vector3?> snap, int side)
    {
        var dir = dest-pos; dir.Y = 0;
        float gap = dir.Length();
        if (gap < 5 || !float.IsFinite(gap)) return null;
        dir /= gap;
        var left = new Vector3(-dir.Z,0,dir.X)*side;
        bool Clear(Vector3 p) => float.IsFinite(p.LengthSquared()) && Math.Abs(pos.Y-p.Y) <= 4 &&
            Arrival.Horizontal(pos,p) is >= 3 and <= 14 && Arrival.Horizontal(dest,p) < gap-.8f &&
            !Detours.Unsafe(p,mobs,radius) && Travel.FirstRisk(pos,p,[p],mobs,radius) == null;
        var guesses = segments.Reverse().Where(s => now-s.At < 600000 &&
            Vector3.DistanceSquared(s.Start,pos) < 25 && Math.Abs(Vector3.Dot(s.End-pos,left)) > 2)
            .Select(s=>s.End).Where(Clear).Take(3);
        float forward = Math.Min(gap*.5f,6);
        foreach (var p in guesses.Concat(new[]{pos+dir*forward+left*3, pos+dir*forward-left*3}))
        {
            if (Clear(p) && snap(p) is Vector3 ground && Vector3.Distance(ground,p) < 2 && Clear(ground))
                return ground;
        }
        return null;
    }
}

internal readonly record struct EntryEnemy(ulong Id, Vector3 Position, float Hitbox);

// Choose the near side of a real enemy group. The caller supplies only
// targetable enemies belonging to the selected skirmish, never field mobs.
internal sealed class Landing
{
    ulong chosen;
    Vector3 point;
    long reconsider;
    public void Reset() { chosen = 0; reconsider = 0; }
    public Vector3? Pick(Vector3 pos, Vector3 center, float extent, List<EntryEnemy> enemies,
        List<Threat> mobs, float radius, long now)
    {
        if (extent < 6 || enemies.Count == 0) { Reset(); return null; }
        bool Clear(Vector3 p) => EntryPlan.CanLand(p,mobs,radius) &&
            Travel.FirstRisk(pos,p,[p],mobs,radius) == null;
        if (chosen != 0 && now < reconsider && enemies.Any(e => e.Id==chosen &&
            Arrival.Horizontal(point,e.Position) <= e.Hitbox+5) && Clear(point)) return point;
        var best = float.PositiveInfinity;
        ulong next = 0;
        Vector3 goal = default;
        foreach (var e in enemies)
        {
            if (!float.IsFinite(e.Position.LengthSquared()) || Arrival.Horizontal(e.Position,center) > extent+2) continue;
            var dir = pos-e.Position; dir.Y = 0;
            if (dir.LengthSquared() < .01f) dir = Vector3.UnitZ;
            var p = e.Position + Vector3.Normalize(dir)*(Math.Clamp(e.Hitbox,0,8)+1.8f);
            float edge = Arrival.Horizontal(p,center);
            if (edge > extent-3)
            {
                var offset = p-center; offset.Y = 0;
                p = center+offset*((extent-3)/edge);
                p.Y = e.Position.Y;
            }
            if (!EntryPlan.CanLand(p,mobs,radius)) continue;
            int density = Math.Min(5,enemies.Count(n=>Arrival.Horizontal(e.Position,n.Position)<9));
            float score = Arrival.Horizontal(pos,p) - density*3 - (chosen == e.Id ? 5 : 0);
            if (!Clear(p)) score += 35;
            if (score >= best) continue;
            best = score; next = e.Id; goal = p;
        }
        chosen = next; point = goal; reconsider = now+800;
        return next == 0 ? null : goal;
    }
}
