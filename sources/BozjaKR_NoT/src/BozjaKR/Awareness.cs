using System.Numerics;

namespace BozjaKR;

// Keep the current footprint and a short forecast together. Never extrapolate
// across a teleport, a new spawn or a long gap in observations.
internal sealed class Patrols
{
    readonly record struct Sample(Vector3 Position, float Facing, long Time, Vector3 Lead, float Turn, bool Steady = false);
    readonly Dictionary<ulong, Sample> seen = [];
    long sweep;
    public void Reset() { seen.Clear(); sweep = 0; }

    public void Observe(List<Threat> result, ulong id, Vector3 position, float facing, Sense kind,
        float hitbox, bool engaging, long now)
    {
        if (now >= sweep)
        {
            sweep = now + 2000;
            foreach (var key in seen.Where(p => now - p.Value.Time > 1500).Select(p => p.Key).ToArray())
                seen.Remove(key);
        }
        if (kind == Sense.Magic)
        {
            if (!engaging) return;
            kind = Sense.Sound;
        }
        float extra = (engaging ? .85f : .35f) + Math.Clamp(hitbox - 1.5f, 0, 2);
        var current = new Threat(position, kind, facing, extra, Math.Clamp(hitbox + 1.4f, 2.6f, 6));
        result.Add(current);
        var sample = new Sample(position, facing, now, default, 0);
        if (seen.TryGetValue(id, out var prev) && now - prev.Time is >= 0 and <= 600)
        {
            var move = position - prev.Position;
            move.Y = 0;
            float dt = (now - prev.Time) / 1000f;
            if (dt < .12f && move.LengthSquared() < 1) sample = prev;
            else if (dt >= .12f && move.Length() <= 8 * dt)
            {
                var lead = Vector3.Lerp(prev.Lead, move * (.95f / dt), .7f);
                if (lead.LengthSquared() > 12.25f) lead = Vector3.Normalize(lead) * 3.5f;
                float angle = MathF.IEEERemainder(facing - prev.Facing, MathF.Tau);
                float turn = kind == Sense.Sight ? Math.Clamp(angle * (.35f / dt), -.65f, .65f) : 0;
                sample = sample with { Lead = lead, Turn = turn, Steady = Vector3.Dot(lead,prev.Lead)>1 };
            }
        }
        seen[id] = sample;
        if (sample.Lead.LengthSquared() >= .25f || MathF.Abs(sample.Turn) > .1f)
            result.Add(current with { Position = position + sample.Lead, Facing = facing + sample.Turn });
        // Give longer trips an extra look ahead once two samples agree on direction.
        if (sample.Lead.LengthSquared() > 1 && sample.Steady)
            result.Add(current with { Position = position + sample.Lead*(engaging ? 1.35f : 1.7f), Facing = facing + sample.Turn });
    }
}

// IsPositionSafe checks a destination. Probe along the actual upcoming path,
// including short legs around corners, rather than across the corner.
internal static class Footing
{
    public static Vector3? Hazard(Vector3 pos, IReadOnlyList<Vector3> path, float lookahead, Func<Vector3, bool> safe)
    {
        if (!safe(pos)) return pos;
        float remaining = lookahead;
        int probes = 0;
        foreach (var to in path)
        {
            float length = Vector3.Distance(pos, to);
            if (length < .01f) continue;
            float distance = Math.Min(length, remaining);
            int count = (int)MathF.Ceiling(distance);
            for (int i = 1; i <= count; ++i)
            {
                var point = Vector3.Lerp(pos, to, distance / length * i / count);
                if (!safe(point)) return point;
                if (++probes >= 14) return null;
            }
            remaining -= distance;
            if (remaining < .01f) break;
            pos = to;
        }
        return null;
    }
}
