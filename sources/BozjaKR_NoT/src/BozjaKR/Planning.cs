using System.Numerics;
namespace BozjaKR;

// Zone assignments cross-checked against Botja's sector catalog. IDs are scoped to the territory.
static class Sector
{
    // Camp Vrdelnis is the entrance, separate from all three Zadnor sectors.
    static int? Place(uint zone, uint place) => (zone, place) switch
    {
        (920, 3529 or 3536) or (975, 3665 or 3668) => 1,
        (920, 3530 or 3531 or 3537) or (975, 3666 or 3669) => 2,
        (920, 3575 or 3538) or (975, 3667 or 3670) => 3,
        (975, 3664) => 0,
        _ => null
    };

    public static int? Current(uint zone, Vector3 pos, uint area, uint subArea, ushort fate)
    {
        foreach (var camp in Rules.Pads(zone))
            if (camp.Distance(pos) < 55) return camp.Area;
        int active = Fate(zone, fate);
        if (active > 0) return active;
        return Place(zone, subArea) ?? Place(zone, area);
    }

    public static int Fate(uint map, int id) => (map, id) switch
    {
        (920, >= 1597 and <= 1606) or (975, >= 1717 and <= 1724) => 1,
        (920, >= 1607 and <= 1616) or (975, >= 1725 and <= 1732) => 2,
        (920, >= 1617 and <= 1628) or (975, >= 1733 and <= 1742) => 3,
        _ => 0
    };
    public static int Ce(uint map, int id) => !Rules.Regular(map, id) ? 0 : (map, id) switch
    {
        (920, <= 5) or (975, 17 or 20 or 21 or 29) => 1,
        (920, <= 10) or (975, >= 22 and <= 26) => 2,
        _ => 3
    };
}

// Keep ownership independent of rotation state. A wave change, knockback or
// failed path says nothing about whether the skirmish itself has ended.
sealed class SkirmishLock
{
    public bool Joined { get; private set; }
    long missing = -1;
    public void Reset() { Joined = false; missing = -1; }
    public bool Keep(bool running, bool inside, bool finished, long now)
    {
        if (finished) { Reset(); return false; }
        if (running)
        {
            Joined |= inside;
            missing = -1;
            return true;
        }
        if (missing < 0) missing = now;
        return now - missing < (Joined ? 15000 : 6500);
    }
}

record struct Candidate(ushort Id, float Distance, int Progress, int Seconds, float Adjustment = 0);
sealed class Selection
{
    readonly Dictionary<ushort, long> retryAt = [];
    public void Reset() => retryAt.Clear();
    public void Defer(ushort id, long now) => retryAt[id] = now + 3000;
    public long RetrySeconds(ushort id, long now) => Math.Max(0, (retryAt.GetValueOrDefault(id) - now + 999) / 1000);
    public static int Remaining(long left, int start, int duration, long utc)
    {
        // A running row can be published before its timer. Distinguish that
        // from a known expired timer and preserve an actual short countdown.
        if (left > 0) return (int)Math.Min(left, int.MaxValue);
        if (start <= 0 || duration <= 0) return -1;
        return (int)Math.Clamp((long)start + duration - utc, 0, duration);
    }
    public bool Deferred(ushort id, long now) => retryAt.GetValueOrDefault(id) > now;
    public ushort Pick(IEnumerable<Candidate> events, ushort local, int maxProgress, int minSeconds, long now)
    {
        float best = float.MaxValue;
        ushort result = 0;
        foreach (var e in events)
        {
            if (e.Id == local) return local;
            if (Deferred(e.Id, now)) continue;
            if (e.Progress > maxProgress || (e.Seconds >= 0 && e.Seconds < minSeconds)) continue;
            float score = e.Distance + e.Progress * 2.5f + e.Adjustment;
            if (score < best) { result = e.Id; best = score; }
        }
        return result;
    }
}

// Counts only time in which the selected encounter is genuinely missing.
sealed class Engagement
{
    long missing = -1;
    public void Reset() => missing = -1;
    public bool Keep(bool exists, bool inside, bool completed, long now)
    {
        if (completed) return false;
        if (inside) { Reset(); return true; }
        if (missing < 0) missing = now;
        return now - missing < (exists ? 15000 : 6500);
    }
}

enum Sense { Sight, Sound, Magic }
readonly record struct Threat(Vector3 Position, Sense Kind = Sense.Sound, float Facing = 0, float Extra = 0, float Rear = 2)
{
    // Bozja/Zadnor species IDs from solenmingco/Botja MobAggroData (f25c557).
    public static Sense Classify(uint id) => id switch
    {
        11801 or 11816 or 11817 or 11838 or 11854 or 11857 or 11863 or 11865 or 11871 or 11874 or 11850
        or 12916 or 12922 or 12925 or 12928 or 12934 or 12935 or 12943 or 12944 or 12949 or 12955 or 12964 or 12973 => Sense.Sound,
        11815 or 11826 or 11827 or 11828 or 11836 or 11840 or 11845 or 11849 or 11860 or 11864 or 11869 or 11873
        or 12701 or 12920 or 12924 or 12926 or 12927 or 12942 or 12947 or 12948 or 12959 or 12963 or 12968 or 12972 => Sense.Magic,
        _ => Sense.Sight
    };
    public bool Intersects(Vector3 a, Vector3 b, float radius)
    {
        if (Kind == Sense.Magic || radius <= 0) return false;
        radius += Extra;
        var d = b - a;
        var offset = a - Position;
        float lengthSq = d.LengthSquared();
        float t = lengthSq > 0 ? -Vector3.Dot(offset, d) / lengthSq : 0;
        float closestSq = (offset + Math.Clamp(t, 0, 1) * d).LengthSquared();
        if (closestSq >= radius * radius) return false;
        if (Kind == Sense.Sound || closestSq < Rear * Rear) return true;
        // Clip the segment to both edges of the 120-degree sight cone. Testing only
        // the closest point misses short diagonal crossings near the apex.
        var face = new Vector3(MathF.Sin(Facing), 0, MathF.Cos(Facing));
        var side = new Vector3(face.Z, 0, -face.X);
        float lo = 0, hi = 1;
        bool Clip(Vector3 normal)
        {
            float x = Vector3.Dot(normal, offset), slope = Vector3.Dot(normal, d);
            if (slope > 0) lo = Math.Max(lo, -x / slope);
            else if (slope < 0) hi = Math.Min(hi, -x / slope);
            else return x >= 0;
            return lo <= hi;
        }
        return Clip(face * 1.7320508f + side) && Clip(face * 1.7320508f - side) &&
            (offset + Math.Clamp(t, lo, hi) * d).LengthSquared() < radius * radius;
    }
}

sealed class ReturnBudget
{
    long start = -1;
    int attempts;
    public void Reset() { start = -1; attempts = 0; }
    public bool Allow(long now)
    {
        if (start < 0) start = now;
        return attempts < 4 && now - start < 90000;
    }
    public void Sent() => attempts++;
}

record struct Offer(ushort Id, string Name, bool Register, bool Enter, uint Seconds, bool InSkirmish = true)
{
    public bool Ready => Enter && Rules.Enter(Seconds, InSkirmish);
}
record struct Widget(string Text, nint Node, nint Group, bool Enabled = true, float Y = float.NaN);
static class RecruitmentPlan
{
    public static string Clean(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormKC)
        .Where(c => !char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format))
        .Replace('‘', (char)39).Replace('’', (char)39).ToLowerInvariant();
    public static Offer Choose(uint map, List<Offer> offers, ushort selected, IReadOnlySet<ushort>? blocked = null, SummonChain? farm = null)
    {
        var eligible = offers.Where(o => FarmMode.Allows(farm, true, o.Id, true) && Rules.Regular(map, o.Id) && blocked?.Contains(o.Id) != true && (o.Register || o.Enter));
        return eligible.OrderByDescending(o => o.Ready)
            .ThenByDescending(o => o.Id == selected)
            .ThenByDescending(o => o.Enter)
            .ThenBy(o => o.Seconds).FirstOrDefault();
    }
    public static nint Pick(Request action, Offer desired, List<Offer> offers, List<Widget> labels, List<Widget> buttons)
    {
        var possible = buttons.Where(b => b.Enabled).Where(b => action switch
        {
            Request.Enter => Clean(b.Text) is "전투입장" or "입장" or "참가" or "돌입" or "이동" or "출격" or "참전" or "전장이동" or "전장입장" or "전투참가" or "commence" or "enter",
            Request.Register => Clean(b.Text) is "참가신청" or "신청" or "등록" or "참전신청" or "register" or "requestdeployment",
            _ => false
        }).ToList();
        var matches = InRow(desired, offers, labels, possible);
        return matches.Count == 1 ? matches[0].Node : 0;
    }

    // Read the status independently from the clickable allowlist. The game still
    // reports Register for the event after the local player has signed up.
    public static bool SignedUp(Offer desired, List<Offer> offers, List<Widget> labels, List<Widget> buttons)
    {
        if (!desired.Register || desired.Enter) return false;
        var status = buttons.Concat(labels).Where(b => Clean(b.Text) is
            "참가취소" or "참가신청취소" or "신청취소" or "등록취소" or "참전취소" or "withdraw" or "cancelregistration").ToList();
        return InRow(desired, offers, labels, status).Count > 0;
    }
    static List<Widget> InRow(Offer desired, List<Offer> offers, List<Widget> labels, List<Widget> possible)
    {
        if (offers.Count == 0 || !offers.Any(o => o.Id == desired.Id)) return [];
        if (offers.Count == 1) return possible;
        // Never infer the row from array order or a lone enabled button.
        if (string.IsNullOrWhiteSpace(desired.Name)) return [];
        var titles = labels.Where(l => Clean(l.Text) == Clean(desired.Name)).ToList();
        if (titles.Count != 1) return [];
        var title = titles[0];
        if (title.Group != 0 && !labels.Any(l => l.Group == title.Group &&
            offers.Any(o => o.Id != desired.Id && Clean(o.Name) == Clean(l.Text))))
        {
            var grouped = possible.Where(b => b.Group == title.Group).ToList();
            if (grouped.Count != 0) return grouped;
        }
        // Some layouts put all entries under a shared parent. Bound each row
        // by live title positions, never by list order or a fixed screen point.
        if (possible.Count == 0 || !float.IsFinite(title.Y)) return [];
        var ys = new HashSet<float>();
        float end = float.PositiveInfinity;
        foreach (var row in offers)
        {
            if (string.IsNullOrWhiteSpace(row.Name)) return [];
            var found = labels.Where(l => Clean(l.Text) == Clean(row.Name)).ToArray();
            if (found.Length != 1 || !float.IsFinite(found[0].Y) || !ys.Add(found[0].Y)) return [];
            if (found[0].Y > title.Y) end = Math.Min(end,found[0].Y);
        }
        return possible.Where(b => b.Y > title.Y && b.Y < end).ToList();
    }
}

// Registration, selection and an entry request are not proof of arrival.
// Require the player's live battle slot and arena position together.
static class CeAdmission
{
    public static bool Fighting(ushort local, ushort selected, bool joined, bool? live)
        => local != 0 && (live ?? (joined && selected == local));
    public static uint Seconds(uint shown, uint warmup)
    {
        if (warmup is 0 or > 180) return shown;
        return shown is 0 or > 180 ? warmup : Math.Min(shown, warmup);
    }
    public static bool Inside(uint map, ushort id, int slot, ushort localId, bool warmup, bool battle, bool mounted,
        Vector3 position, Vector3 center, float radius)
        => (warmup || battle) && AtArena(map, id, slot, localId, mounted, position, center, radius);
    public static float Extent(float radius) => radius is >= 15 and <= 45 ? radius : 30f;
    public static bool AtArena(uint map, ushort id, int slot, ushort localId, bool mounted,
        Vector3 position, Vector3 center, float radius)
    {
        if (mounted || !Rules.Regular(map, id) || slot is < 0 or >= 16 || localId != id ||
            !float.IsFinite(center.LengthSquared()) || (center.X == 0 && center.Z == 0)) return false;
        // The radius may be zero. Account for corners of square arenas, but
        // never interpret a map-wide marker as proof of being inside.
        float extent = Extent(radius);
        return Math.Abs(position.X - center.X) <= extent && Math.Abs(position.Z - center.Z) <= extent;
    }
}

sealed class RecruitmentWatch
{
    Offer row;
    long inspectAt, reopenAt;
    bool sent, missing;
    string detail = "";
    public bool Confirmed { get; private set; }
    public bool Waiting => row.Register && (Confirmed || sent);
    public ushort Id => row.Id;
    public string Status => $"{row.Name} · {Phase} · {row.Seconds}초";
    string Phase => Confirmed ? "신청 완료" : missing ? detail :
        row.Enter ? (sent ? "입장 요청 중" : row.Ready ? "입장 버튼 확인 중" : "돌발 참여 중 · 10초 전 입장") : sent ? "신청 확인 중" : "모집";
    public void Reset()
    {
        row = default; inspectAt = reopenAt = 0;
        Confirmed = sent = missing = false;
    }
    public void Observe(Offer current)
    {
        if (current.Id != row.Id || current.Enter != row.Enter || current.Register != row.Register ||
            (current.Register && row.Seconds is > 0 and <= 180 && current.Seconds > row.Seconds + 5 && current.Seconds <= 180))
            Reset();
        row = current;
    }
    public bool Due(long now) => !Confirmed && now >= inspectAt &&
        (row.Register || row.Ready);
    public bool OpenIfHidden(long now)
    {
        if (Waiting || now < reopenAt || !Due(now)) return false;
        reopenAt = now + (row.Enter ? 1200 : 2000);
        return true;
    }
    public void Delay(long until) => inspectAt = until;
    public void Sent(long now)
    {
        sent = true; missing = false; inspectAt = now + 250;
        if (row.Enter) reopenAt = now + 3000;
    }
    public void Unavailable(long now, string reason = "버튼 확인 필요")
    {
        detail = reason; missing = true;
        inspectAt = now + (row.Enter ? 350 : 1000);
    }
    public bool Read(List<Offer> offers, List<Widget> labels, List<Widget> buttons)
    {
        if (!RecruitmentPlan.SignedUp(row, offers, labels, buttons)) return false;
        Confirmed = true; missing = false;
        return true;
    }
}

// Leave a dead band// Leave a dead band between stopping and resuming pursuit to avoid tiny steps at melee range.
sealed class Chase
{
    ulong target;
    bool moving;
    public void Reset() { target = 0; moving = false; }
    public bool Follow(ulong id, float gap)
    {
        if (id != target) { moving = false; target = id; }
        moving = gap > (moving ? 2.0f : 2.9f);
        return moving;
    }
}

internal static class Arrival
{
    public static float Horizontal(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
    public static ushort Current(ushort reported, ushort context) => reported != 0 ? reported : context;
    public static bool Search(float distance, bool avoiding, bool imminent)
        => distance > 6 && !avoiding && !imminent;
}

// If a movement preset was accepted but does not move the player, make one approach
// with vnavmesh. Yield again for hazards and once the target is in reach.
internal sealed class Approach
{
    ulong target;
    long since;
    Vector3 start;
    bool fallback;
    public void Reset() { target = 0; fallback = false; }
    public bool NeedsPath(ulong id, Vector3 pos, float gap, bool danger, long now)
    {
        if (danger || gap <= 3) { Reset(); return false; }
        if (target != id) { target = id; start = pos; since = now; fallback = false; }
        if (fallback) return true;
        if (Arrival.Horizontal(pos, start) > 1.5f) { start = pos; since = now; }
        return fallback = now - since >= 4500;
    }
}

enum MountStep { Move, Wait, Try }

internal sealed class TripMount
{
    int attempts;
    long next;
    public void Reset() { attempts = 0; next = 0; }
    public void Finish() { attempts = 3; next = 0; }
    public MountStep Plan(float distance, bool enabled, bool mounted, bool combat, bool imminent, bool casting, long now)
    {
        if (mounted) Finish();
        if (mounted || combat || imminent || !enabled) return MountStep.Move;
        if (now < next || casting) return MountStep.Wait;
        return distance >= 20 && attempts < 3 ? MountStep.Try : MountStep.Move;
    }
    public void Record(bool accepted, long now)
    {
        ++attempts;
        next = now + (accepted ? 3000 : attempts < 3 ? 800 : 0);
    }
}

internal static class Summon
{
    public static uint? Resolve(uint id, Func<uint, bool> unlocked) => id == 0 ? 9u : unlocked(id) ? id : null;
}

internal sealed class EntryPlan
{
    int attempt;
    public bool Retried => attempt != 0;
    public static bool Dismount(float distance, float radius, bool close)
        => close || distance <= Math.Min(12f, Math.Max(5f, radius * 0.55f));
    public static bool CanLand(Vector3 pos, List<Threat> threats, float radius)
        => radius <= 0 || !Detours.Unsafe(pos, threats, radius + .5f);
    Vector3? alternate, rejected;
    public void Reset() { attempt = 0; alternate = rejected = null; }
    public bool Retry() { rejected = alternate; alternate = null; return ++attempt <= 2; }
    // If the centre route failed, try the near rim of the event before
    // dropping the selection. A candidate still needs a complete mesh path.
    public bool TryRim(Vector3 from, Vector3 center, float extent, Vector3 failed,
        List<Threat> mobs, float radius, Func<Vector3,Vector3?> snap, out Vector3 goal)
    {
        goal = default;
        if (attempt >= 2 || extent <= 8 || radius <= 0 || mobs.Count == 0) return false;
        float bearing = MathF.Atan2(from.X-center.X, from.Z-center.Z);
        int probes = 0;
        for (int i = 0; i <= 12 && probes < 4; i++)
        {
            float angle = bearing + (i % 2 == 0 ? -i / 2 : (i + 1) / 2) * MathF.Tau / 24;
            var point = center + (extent-5) * new Vector3(MathF.Sin(angle),0,MathF.Cos(angle));
            bool Clear(Vector3 p) => Arrival.Horizontal(p,failed) >= 5 &&
                (!rejected.HasValue || Arrival.Horizontal(p,rejected.Value) >= 5) &&
                Arrival.Horizontal(from,p) is > 3 and <= 30 && CanLand(p,mobs,radius) &&
                !mobs.Any(m => Detours.Blocked(from,p,m,radius));
            if (!Clear(point)) continue;
            probes++;
            if (snap(point) is not Vector3 ground || !float.IsFinite(ground.LengthSquared()) ||
                Arrival.Horizontal(ground,center) > extent-3 || !Clear(ground)) continue;
            rejected = failed; alternate = goal = ground; attempt++;
            return true;
        }
        return false;
    }
    public bool AtAlternate(Vector3 pos) => alternate is Vector3 p && Arrival.Horizontal(pos, p) <= 2.5f;
    public bool TrySafeGoal(Vector3 from, Vector3 center, float extent, List<Threat> mobs, float radius, out Vector3 goal)
    {
        var intended = Goal(center, extent);
        goal = intended;
        if (radius <= 0 || mobs.Count == 0)
        {
            if (Retried && alternate is Vector3 prior && Arrival.Horizontal(prior,center) < extent) goal = prior;
            else alternate = null;
            return true;
        }
        bool Clear(Vector3 p) => !mobs.Any(m => Detours.Blocked(from, p, m, radius));
        bool Safe(Vector3 p) => CanLand(p, mobs, radius);
        bool centerSafe = Safe(intended);
        // Don't keep switching between centre and flank as a patrol crosses the line.
        if (alternate is Vector3 saved && Arrival.Horizontal(saved, center) < extent &&
            Safe(saved) && Clear(saved))
        {
            goal = saved;
            return true;
        }
        alternate = null;
        if (centerSafe && (Arrival.Horizontal(from, center) > extent + 75 || Clear(intended))) return true;

        // Prefer a clear line to a point well inside the skirmish. If a full
        // detour is needed, Travel must still validate every leg before moving.
        float best = float.PositiveInfinity;
        Vector3? choice = null;
        bool clear = false;
        float start = MathF.Atan2(from.X - center.X, from.Z - center.Z);
        for (int ring = 1; ring <= 4; ring++)
        {
            float offset = Math.Max(0, extent - 4) * ring / 4;
            for (int i = 0; i < 24; ++i)
            {
                float angle = start + i * MathF.Tau / 24;
                var point = center + offset * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
                if (rejected is Vector3 previous && Arrival.Horizontal(point, previous) < 5) continue;
                float cost = Arrival.Horizontal(from, point) + 1.15f * offset;
                if ((clear && cost >= best) || !Safe(point)) continue;
                bool direct = Clear(point);
                if (!direct && (clear || centerSafe)) continue;
                if (clear == direct && cost >= best) continue;
                clear = direct; choice = point; best = cost;
            }
        }
        if (choice is Vector3 safe)
        {
            alternate = goal = safe;
            return true;
        }
        return centerSafe;
    }
    public Vector3 Goal(Vector3 center, float radius)
    {
        float offset = Math.Min(8, Math.Max(0, radius - 3) * 0.55f);
        return attempt switch { 1 => center + new Vector3(offset, 0, 0), 2 => center - new Vector3(offset, 0, 0), _ => center };
    }
}

// Keep the melee approach on the near side of the hitbox when neutral mobs are nearby.
internal readonly record struct PullRoute(Vector3 Point, int Risk)
{
    public static PullRoute Choose(Vector3 from, Vector3 target, float hitbox, Vector3 center, float eventRadius, List<Threat> mobs, float radius)
    {
        if (radius <= 0 || mobs.Count == 0) return new(target, 0);
        var delta = from - target; delta.Y = 0;
        if (delta.LengthSquared() < .001f) delta = Vector3.UnitX;
        var unit = Vector3.Normalize(delta);
        if (!mobs.Any(m => m.Intersects(from, target, radius + 1.5f) || m.Intersects(target, target, radius + hitbox + 2)))
            return new(target, 0);
        Vector3? alternate = null;
        // Sweep both sides from near to far. A neutral can cover the entire
        // near half while leaving a safe melee position behind the target.
        for (int i = 0; i < 16; ++i)
        {
            float angle = (i % 2 == 0 ? -i / 2 : (i + 1) / 2) * (MathF.Tau / 16);
            var side = Vector3.Transform(unit, Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle));
            var point = target + side * (hitbox + 1.7f);
            if (Arrival.Horizontal(center, point) > eventRadius || mobs.Any(m => m.Intersects(point, point, radius + .5f))) continue;
            if (Travel.FirstRisk(from, point, [point], mobs, radius) == null) return new(point, 1);
            alternate ??= point;
        }
        return alternate.HasValue ? new(alternate.Value, 2) : new(from, 3);
    }
}
