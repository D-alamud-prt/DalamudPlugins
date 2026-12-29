using System.Numerics;
namespace BozjaKR;

// A small visibility graph on the horizontal plane. The graph only proposes bends.
// Each leg still has to pass a ground path query and a fresh aggro check before MoveTo.
static class Detours
{
    const float Margin = .55f;

    public static bool Blocked(Vector3 a, Vector3 b, Threat mob, float radius)
    {
        // Escape from an existing overlap, but never use it to re-enter on the next leg.
        if (Vector3.DistanceSquared(a, mob.Position) < (radius + mob.Extra) * (radius + mob.Extra) &&
            Vector3.Dot(a - mob.Position, b - a) >= 0 && mob.Intersects(a, a, radius)) return false;
        return mob.Intersects(a, b, radius);
    }

    public static bool Unsafe(Vector3 p, List<Threat> mobs, float radius)
    {
        foreach (var m in mobs) if (m.Intersects(p, p, radius)) return true;
        return false;
    }

    // After a full route fails, try a short, forward diagonal through a local
    // opening. This is only a proposal. Travel must still validate the mesh path.
    public static Vector3? Step(Vector3 from, Vector3 dest, List<Threat> mobs, float radius,
        int attempt, Func<Vector3,Vector3?> snap)
    {
        var axis = dest - from; axis.Y = 0;
        float distance = axis.Length();
        if (distance < 22 || !float.IsFinite(distance)) return null;
        axis /= distance;
        var side = new Vector3(-axis.Z,0,axis.X) * (attempt % 2 == 0 ? 1 : -1);
        foreach (int angle in new[] { 32, 52, 70, -32, -52, -70 })
        {
            float radians = angle * MathF.PI / 180;
            var heading = axis * MathF.Cos(radians) + side * MathF.Sin(radians);
            foreach (float length in new[] { Math.Min(24, distance * .45f), 9f })
            {
                var guess = from + heading * length;
                if (Unsafe(guess,mobs,radius) || Travel.FirstRisk(from,guess,[guess],mobs,radius) != null) continue;
                if (snap(guess) is not Vector3 point || !float.IsFinite(point.LengthSquared()) ||
                    Arrival.Horizontal(guess,point) > 3 || Math.Abs(from.Y-point.Y) > 8 ||
                    Arrival.Horizontal(dest,point) > distance - 2 || Unsafe(point,mobs,radius) ||
                    Travel.FirstRisk(from,point,[point],mobs,radius) != null) continue;
                return point;
            }
        }
        return null;
    }

    public static List<Vector3>? Find(Vector3 start, Vector3 end, Vector3 obstacle,
        List<Threat> mobs, float radius, Vector3? rejected = null, int preferred = 0)
    {
        var path = Search(start, end, obstacle, mobs, radius, rejected, 16, preferred);
        if (path is not { Count: > 9 }) return path;
        // Every bend costs another ground query. For a long chain, try a
        // coarser outer ring with the same clearance and full segment checks.
        var shorter = Search(start, end, obstacle, mobs, radius, rejected, 8, preferred);
        static float Length(Vector3 p, List<Vector3> route)
        {
            float distance = 0;
            foreach (var q in route) { distance += Vector3.Distance(p, q); p = q; }
            return distance;
        }
        return shorter != null && shorter.Count < path.Count && Length(start,shorter) <= Length(start,path) * 1.12f
            ? shorter : path;
    }

    static List<Vector3>? Search(Vector3 start, Vector3 end, Vector3 obstacle,
        List<Threat> mobs, float radius, Vector3? rejected, int samples, int preferred)
    {
        if (radius <= 0 || Unsafe(end, mobs, radius)) return null;
        var axis = end - start;
        axis.Y = 0;
        if (axis.LengthSquared() < 1) return null;
        var side = Vector3.Normalize(new Vector3(-axis.Z, 0, axis.X));
        float exclude = rejected is Vector3 bad ? Math.Sign(Vector3.Dot(bad - start, side)) : 0;
        var nodes = new List<Vector3> { start, end };
        var nearby = mobs.Where(m => m.Kind != Sense.Magic)
            .OrderBy(m => m.Position == obstacle ? -1 : Rules.Clearance(start, end, m.Position))
            .Take(8).ToList();
        void Add(Vector3 p)
        {
            if (!Unsafe(p, mobs, radius) && Vector3.DistanceSquared(start, p) > .25f &&
                Vector3.DistanceSquared(end, p) > .25f) nodes.Add(p);
        }
        // Adjacent chords stay outside the configured circle. A rear pass around a
        // sight mob needs only the small collision ring, not the full hearing radius.
        foreach (var m in nearby)
        {
            float outer = (radius + m.Extra + Margin) / MathF.Cos(MathF.PI / samples);
            for (int i = 0; i < samples; i++)
            {
                float angle = m.Facing + i * MathF.Tau / samples;
                var unit = new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
                if (m.Kind == Sense.Sight && i >= samples / 4 && i <= samples * 3 / 4)
                    Add(m.Position + unit * Math.Min(outer, m.Rear + .85f));
                else Add(m.Position + unit * outer);
            }
            // Include the middle of a narrow pass even if no sample faces it exactly.
            foreach (var other in nearby)
            {
                if (other.Position.X < m.Position.X || (other.Position.X == m.Position.X && other.Position.Z <= m.Position.Z)) continue;
                float gap = Arrival.Horizontal(m.Position, other.Position) - 2 * radius - m.Extra - other.Extra;
                if (gap >= .6f && gap < 2 * radius) Add((m.Position + other.Position) * .5f);
            }
        }

        // A* with a small cost per bend to skip unnecessary steering corrections.
        var cost = new float[nodes.Count];
        Array.Fill(cost, float.PositiveInfinity);
        cost[0] = 0;
        var parent = new int[nodes.Count];
        var visited = new bool[nodes.Count];
        var queue = new PriorityQueue<int, float>();
        queue.Enqueue(0, 0);
        while (queue.TryDequeue(out int i, out _))
        {
            if (visited[i]) continue;
            visited[i] = true;
            if (i == 1)
            {
                List<Vector3> result = [];
                for (int n = 1; n != 0; n = parent[n]) result.Add(nodes[n]);
                result.Reverse();
                return result.Count <= 12 ? result : null;
            }
            for (int j = 1; j < nodes.Count; j++)
            {
                if (visited[j] || (i == 0 && j == 1)) continue;
                var a = nodes[i]; var b = nodes[j];
                if (i == 0 && exclude != 0 && Vector3.Dot(b - start, side) * exclude >= 0) continue;
                float next = cost[i] + Vector3.Distance(a, b) + .08f;
                // Keep the last safe passing side on a near tie. The penalty is
                // bounded so a materially shorter route can still win.
                if (i == 0 && preferred != 0 && Vector3.Dot(b-start,side)*preferred < 0) next += 2;
                if (next >= cost[j]) continue;
                bool blocked = false;
                foreach (var m in mobs)
                    if (Blocked(a, b, m, radius)) { blocked = true; break; }
                if (blocked) continue;
                parent[j] = i; cost[j] = next;
                queue.Enqueue(j, next + Vector3.Distance(b, end));
            }
        }
        return null;
    }
}
