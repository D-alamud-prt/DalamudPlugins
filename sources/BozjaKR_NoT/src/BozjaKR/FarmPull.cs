using System.Numerics;

namespace BozjaKR;

// Positions are estimates. The server does not expose each monster's reset radius.
internal readonly record struct PullLimit(Vector3 Origin, Vector3 Leader, float Radius)
{
    public bool Allows(Vector3 point) =>
        Arrival.Horizontal(Origin, point) <= Radius && Arrival.Horizontal(Leader, point) <= Radius &&
        Math.Abs(Origin.Y - point.Y) <= 7;

    // Restrict the player's feet, including the ground path, not the enemy's
    // centre. Consider a shot from here before proposing a closer firing point.
    public Vector3? Approach(Vector3 from, Quarry mob)
    {
        if (Math.Abs(mob.Position.Y - Origin.Y) > 7 || !float.IsFinite(mob.Reach)) return null;
        if (mob.Reach <= 0) return Allows(mob.Position) ? mob.Position : null;
        if (Allows(from) && Arrival.Horizontal(from, mob.Position) <= mob.Reach) return from;
        Vector3? best = null;
        float distance = float.PositiveInfinity;
        foreach (var anchor in new[] { from, Origin, Leader, (Origin + Leader) * .5f })
        {
            var delta = anchor - mob.Position; delta.Y = 0;
            float d = delta.Length();
            var point = d <= mob.Reach ? anchor : mob.Position + delta * (mob.Reach / d);
            float cost = Arrival.Horizontal(from,point);
            if (!Allows(point) || cost >= distance) continue;
            best = point; distance = cost;
        }
        return best;
    }
}

internal readonly record struct Quarry(ulong Id, Vector3 Position, bool Mine, bool Busy, float Reach = 0);

internal sealed class FarmPull
{
    ulong first, seeking, focus;
    Vector3 origin, seen;
    long began, seekAt, settledAt, missingAt = -1, emptyAt = -1;
    readonly HashSet<ulong> skipped = [];
    public (ulong Id, Vector3 From, Vector3 To)? NextLeg { get; private set; }
    public Vector3? Approach { get; private set; }
    public bool PendingAggro => missingAt >= 0 && !settled && first != 0;
    public static bool LowHp(uint hp, uint maximum, int threshold) =>
        hp * 100L < maximum * (long)Math.Clamp(threshold, 0, 100);
    public static bool Dismount(float gap, bool engaged) => engaged || gap < 14;
    public bool Looking => emptyAt >= 0 && !settled;
    public int Available { get; private set; }
    bool settled, within;
    public int Count { get; private set; }
    public bool Gathering => first != 0 && !settled && seeking != 0;
    public bool Settled => settled;
    public PullLimit? Limit { get; private set; }
    public readonly HashSet<ulong> Planned = [];
    public string Reason { get; private set; } = "";

    public void Reset()
    {
        first = seeking = focus = 0;
        Count = Available = 0; within = settled = false; Limit = null; Reason = "";
        missingAt = emptyAt = -1; skipped.Clear(); Approach = null;
        NextLeg = null; Planned.Clear();
    }
    public void Skip()
    {
        if (!Gathering) return;
        skipped.Add(seeking);
        seeking = 0; Approach = null; NextLeg = null; Planned.Clear();
    }
    public void Finish(long now, string reason)
    {
        if (first == 0 || settled) return;
        settled = true; settledAt = now; Reason = reason;
        seeking = 0; Limit = null; Approach = null; NextLeg = null; Planned.Clear();
    }
    public PullLimit? RallyBounds(List<Quarry> mobs,int radius)
    {
        if (!settled || Count < 2 || first == 0) return null;
        var leader = mobs.FirstOrDefault(m=>m.Mine && m.Id==first);
        var bounds = new PullLimit(origin,leader.Position,Math.Clamp(radius,8,30));
        return leader.Id!=0 && bounds.Allows(leader.Position) ? bounds : null;
    }
    public bool WaitForGroup(long now) => settled && Count > 1 && now - settledAt < 1800;
    public static uint Ranged(uint job) => job switch
    {
        1 or 19 => 24, 3 or 21 => 46, 32 => 3624, 37 => 16143, _ => 0
    };
    public static bool FreeTarget(ulong id) => id == 0 || (uint)id == 0xE0000000;
    public static bool Ours(ulong target, ulong player, bool resolvedPlayer, bool listed, bool busy)
        => resolvedPlayer || (!FreeTarget(target) && (uint)target == (uint)player) ||
            (FreeTarget(target) && listed && busy);
    public static float Range(float hitbox, bool ranged) => Math.Clamp(hitbox, 0, 8) + (ranged ? 18f : 1.8f);

    public ulong Select(List<Quarry> nearby, Vector3 pos, bool combat, bool danger,
        int wanted, int radius, int seconds, long now, string risk = "추가 유인 중지")
    {
        wanted = Math.Clamp(wanted, 1, 20);
        radius = Math.Clamp(radius, 8, 30);
        seconds = Math.Clamp(seconds, 5, 60);
        NextLeg = null; Planned.Clear();
        Approach = null;
        Available = 0;
        var ours = nearby.Where(m => m.Mine).ToList();
        Count = ours.Count;
        float Distance(Quarry m) => Arrival.Horizontal(pos, m.Position);
        if (Count == 0)
        {
            // Never continue down the list while an existing pull has lost aggro.
            if (combat)
            {
                if (missingAt < 0) missingAt = now;
                if (now - missingAt >= 1200) Finish(now, "적개심 확인 불가");
                return 0;
            }
            if (first != 0) Reset();
            missingAt = -1;
            var free = nearby.Where(m => !m.Busy).OrderBy(m => m.Id == seeking ? 0 : 1)
                .ThenBy(Distance).ToList();
            if (free.Count == 0) { seeking = 0; return 0; }
            var opener = free[0];
            // Prefer a cluster over an isolated opener only when it is close by.
            if (!danger && wanted > 1 && opener.Id != seeking)
            {
                float reach = Distance(opener) + 10;
                opener = free.Where(m => Distance(m) <= reach)
                    .OrderByDescending(m => Math.Min(wanted, free.Count(n =>
                        Arrival.Horizontal(n.Position,m.Position) <= radius + n.Reach && Math.Abs(n.Position.Y-m.Position.Y) <= 7)))
                    .First();
            }
            seeking = opener.Id; seen = opener.Position;
            if (!danger)
                foreach (var m in free.Where(m => m.Id != seeking && Arrival.Horizontal(m.Position, seen) <= radius + m.Reach &&
                    Math.Abs(m.Position.Y - seen.Y) <= 7).Take(wanted - 1)) Planned.Add(m.Id);
            return seeking;
        }
        missingAt = -1;
        if (first == 0)
        {
            var lead = ours.FirstOrDefault(m => m.Id == seeking);
            if (lead.Id == 0) lead = ours.MinBy(Distance);
            first = lead.Id;
            origin = first == seeking ? seen : lead.Position;
            began = now; seeking = 0;
        }
        if (!settled)
        {
            var leader = ours.FirstOrDefault(m => m.Id == first);
            var limit = new PullLimit(origin, leader.Position, radius);
            Limit = limit;
            if (Count >= wanted) Finish(now, "목표 달성");
            else if (danger) Finish(now, risk);
            else if (leader.Id == 0 || !limit.Allows(leader.Position)) Finish(now, "첫 대상과의 거리 제한");
            else if (!limit.Allows(pos))
            {
                // A large first enemy can be tagged at the edge of its hitbox
                // before the player is inside the centre-based leash. Close on
                // that first enemy only. Never extend a pull already underway.
                if (within || now - began >= 3500) Finish(now, "첫 대상과의 거리 제한");
                else { Limit = null; return first; }
            }
            else if (now - began >= seconds * 1000L) Finish(now, "시간 제한");
            else
            {
                within = true;
                if (seeking != 0 && now - seekAt >= 4500 && !ours.Any(m => m.Id == seeking))
                    Skip();
                var free = nearby.Where(m => !m.Mine && !m.Busy && !skipped.Contains(m.Id)).ToList();
                var options = free.Select(m => (Mob:m, Point:limit.Approach(pos,m)))
                    .Where(q => q.Point.HasValue)
                    .OrderBy(q => q.Mob.Id == seeking ? 0 : 1)
                    .ThenBy(q => Arrival.Horizontal(pos,q.Point!.Value))
                    .ThenBy(q => Distance(q.Mob) + .5f * Arrival.Horizontal(q.Mob.Position,origin)).ToList();
                Available = options.Count;
                if (options.Count > 0)
                {
                    emptyAt = -1;
                    // Compare the travel needed for two tags. Do not switch
                    // away from a pending hit or give up a shot already in range.
                    var next = options[0];
                    if (Count+1 < wanted && options.Count > 1)
                    {
                        float best = float.PositiveInfinity;
                        bool pinned = next.Mob.Id == seeking;
                        bool inRange = Arrival.Horizontal(pos,next.Point!.Value) < .1f;
                        foreach (var candidate in options.Take(pinned ? 1 : 8))
                        {
                            var point = candidate.Point!.Value;
                            float walk = Arrival.Horizontal(pos,point);
                            if (inRange && walk >= .1f) continue;
                            var after = options.Take(12).Where(q => q.Mob.Id != candidate.Mob.Id)
                                .Select(q => (q.Mob.Id, Goal:limit.Approach(point,q.Mob)))
                                .Where(q => q.Goal.HasValue)
                                .MinBy(q => Arrival.Horizontal(point,q.Goal!.Value));
                            if (after.Goal is not Vector3 to) continue;
                            float cost = walk + .65f*Arrival.Horizontal(point,to);
                            if (cost >= best) continue;
                            best = cost;
                            NextLeg = (after.Id,point,to);
                            next = candidate;
                        }
                    }
                    if (seeking != next.Mob.Id) { seeking = next.Mob.Id; seekAt = now; }
                    Approach = next.Point;
                    Planned.Add(seeking);
                    if (NextLeg is { } leg) Planned.Add(leg.Id);
                    foreach (var q in options)
                    {
                        if (Planned.Count >= wanted-Count) break;
                        Planned.Add(q.Mob.Id);
                    }
                    return seeking;
                }
                if (skipped.Count > 0) Finish(now, "추가 접근 종료");
                else
                {
                    // A single empty frame can occur between the cast and the
                    // first aggro update. Keep fighting without closing the pack.
                    if (emptyAt < 0) emptyAt = now;
                    seeking = 0;
                    if (now - emptyAt >= 1500)
                        Finish(now, free.Count == 0 ? "추가 대상 없음" :
                            $"사거리 밖 · 다음 대상 {free.Min(Distance):F0}m");
                }
            }
        }
        // One-way transition: kills do not open slots for another pull.
        var target = ours.FirstOrDefault(m => m.Id == focus && Distance(m) <= 6);
        if (target.Id == 0)
            target = ours.OrderBy(m => Distance(m) > 6)
                .ThenByDescending(m => ours.Count(n => Arrival.Horizontal(n.Position, m.Position) <= 5))
                .ThenBy(Distance).First();
        return focus = target.Id;
    }
}
