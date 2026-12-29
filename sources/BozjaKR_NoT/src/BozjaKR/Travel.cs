using System.Numerics;
namespace BozjaKR;

interface INavigation
{
    bool Ready { get; }
    bool Running { get; }
    List<Vector3> Path { get; }
    Vector3? Snap(Vector3 point) => point;
    void Stop();
    void Move(List<Vector3> route);
    Task<List<Vector3>> Query(Vector3 from, Vector3 dest, Vector3? avoid, float radius);
}

sealed class Travel(INavigation nav)
{
    Task<List<Vector3>>? pending;
    (Task<List<Vector3>> Task, Vector3 From)? nativeAvoid;
    Vector3 destination, requested, origin, checkpoint;
    Vector3? risk;
    Vector3 sideGoal;
    int passSide;
    long sideUntil;
    readonly RouteWatch motion = new();
    public Action<string,long>? Notice;
    Vector3 rejectedGoal, rejectedPoint, rejectedFrom;
    long avoidUntil;
    readonly Trail trail = new();
    readonly ProgressWatch progress = new();
    Vector3? via;
    Vector3 onward;
    long viaUntil;
    public bool PauseRecovery { get; set; }
    public void ResetHistory() { avoidUntil = 0; trail.Reset(); ClearDetourFailures(); }
    // BozjaKR_NoT: failed detour searches since the last movement command.
    // Survives Stop() because one blocked trip stops and restarts the search.
    public const int DetourLimit = 5;
    public int DetourFailures { get; private set; }
    public bool DetourExhausted => DetourFailures >= DetourLimit;
    long nextBlocked;
    public void ClearDetourFailures() { DetourFailures = 0; nextBlocked = 0; }
    // No safe entry point at all counts as a failed search, but not on every tick.
    public void EntryBlocked(long now)
    {
        if (now < nextBlocked) return;
        nextBlocked = now + 800;
        DetourFailures++;
    }
    public void Pause() { progress.Reset(); trail.Break(); motion.Reset(); }
    void RememberFailure(Vector3 pos, Vector3 goal, long now)
    {
        rejectedGoal = goal; rejectedFrom = pos;
        rejectedPoint = nav.Running && nav.Path is { Count: > 0 } pathNow ? pathNow[0] : pos;
        avoidUntil = now+8000;
        trail.Reject(pos,goal,now);
    }
    (Vector3 Start, Vector3 End, List<Vector3> Path,long Until)? preview;
    (Vector3 Start, Vector3 End, Task<List<Vector3>> Task, long Sent)? warming;
    public void Cache(Vector3 from, Vector3 goal, List<Vector3> path, long now)
    {
        warming = null;
        preview = (from,goal,new(path),now+3000);
    }
    public void Adopt(Vector3 from, Vector3 goal, Task<List<Vector3>> job, long sent)
    {
        preview = null;
        warming = (from,goal,job,sent);
    }
    // Extend a short escape leg before its final waypoint is consumed.
    // Connect only at the same ground point and recheck both segments.
    public bool Extend(Vector3 from, Vector3 turn, Vector3 goal, List<Vector3> tail,
        List<Threat> mobs, float radius, long now)
    {
        if (!active || pending != null || pullLimit.HasValue || via.HasValue ||
            !nav.Ready || !nav.Running || Vector3.DistanceSquared(turn,destination) > .25f ||
            nav.Path is not { Count: > 0 } head || Vector3.DistanceSquared(head[^1],turn) > .25f ||
            tail.Count == 0 || Vector3.DistanceSquared(tail[^1],goal) > 2.25f) return false;
        var path = new List<Vector3>(head);
        path.AddRange(tail.SkipWhile(p=>Vector3.DistanceSquared(p,turn) < .01f));
        if (path.Count == head.Count || !path.All(p=>float.IsFinite(p.LengthSquared())) ||
            FirstRisk(from,goal,path,mobs,radius) != null) return false;
        origin = from; requested = goal;
        risk = null; detour = recovery = false;
        return Finish(from,path,mobs,radius,now);
    }
    bool Rejected(Vector3 from,Vector3 goal,long now) => now < avoidUntil &&
        Arrival.Horizontal(from,rejectedFrom)<14 && Arrival.Horizontal(goal,rejectedGoal)<12;
    public int PreferredSide(Vector3 from, Vector3 goal, long now, int attempt)
    {
        if (!Rejected(from,goal,now)) return attempt;
        var dir = goal-from;
        return Vector3.Dot(rejectedPoint-from,new Vector3(-dir.Z,0,dir.X)) >= 0 ? attempt+1 : attempt;
    }
    List<Vector3>? bends, fallback;
    readonly List<Vector3> joined = [];
    int leg;
    Vector3 legEnd;
    bool opposite;
    public bool PlanningDetour => pending != null && risk.HasValue;
    public bool Moving => active;
    public bool AnswerReady => pending?.IsCompleted == true;
    // Reserve one framework tick for handing control back within a second.
    // Clearing a query, drifting goals and switching sides never buy more time.
    const int InitialAvoidWait = 66, LegWait = 200, PlanBudget = 950, ShortenBudget = 150, StallBudget = 6000;
    int AvoidWait => bends == null ? InitialAvoidWait : LegWait;
    bool brake;
    public bool Urgent(long now) => AnswerReady || nativeAvoid?.Task.IsCompleted == true || DetourDue(now) ||
        (failures > 0 && pending == null && now >= lastCheck);
    long detourSince = -1, fallbackAt, stalledSince = -1;
    public bool DetourDue(long now) => detourSince >= 0 &&
        (now - detourSince >= PlanBudget ||
         (pending != null && risk.HasValue && now - sentAt >= AvoidWait) ||
         (fallback != null && now - fallbackAt >= ShortenBudget));
    void BeginDetour(long now)
    {
        if (detourSince < 0) detourSince = now;
        if (stalledSince < 0) stalledSince = now;
    }
    public string? DetourStatus => !PlanningDetour ? null : fallback != null ? "안전 경로 확보 · 지름길 확인 중" :
        bends == null ? "일반 몬스터 우회 경로 탐색 중" :
        $"{(opposite ? "반대편" : "우회")} 경로 확인 중 · {leg + 1}/{bends.Count}";
    bool active, recovery, detour;
    int failures, interruptions;
    long since = -1, loadingSince = -1, lastCheck, sentAt, progressAt;
    public List<Vector3> Ahead() => active && nav.Running ? nav.Path : [];

    // Dismount may take several ticks. Don't keep an old movement command
    // alive through a newly occupied approach, even when Go is not being polled.
    public bool CanCoast(Vector3 from, List<Threat> mobs, float radius)
    {
        if (!active || pending != null || !nav.Running) return false;
        var path = nav.Path;
        return path.Count != 0 && (radius <= 0 || !Imminent(from, path, mobs, radius + 1, 14));
    }
    public bool Loading { get; private set; }
    public int Moves { get; private set; }
    public int Recoveries { get; private set; }

    // Only discard a pending query from this plugin. Never cancel other vnavmesh clients.
    public void Stop()
    {
        ClearPlan();
        Pause(); via = null; preview = null; warming = null; sideUntil = 0;
        since = loadingSince = stalledSince = detourSince = -1;
        lastCheck = failures = interruptions = 0;
        Loading = false;
        if (active) { nav.Stop(); active = false; }
    }
    bool Failed() { Stop(); return false; }
    bool Retry(Vector3 from, List<Threat> mobs, float radius, long now)
    {
        if (risk.HasValue || detourSince >= 0) DetourFailures++;
        ClearPlan();
        // A failed replacement should not interrupt a safe forward route.
        // Retain only a short overlap, never an old command heading away.
        if (active && !detour && (brake || !Forward(from,requested,mobs,radius)))
        {
            nav.Stop(); active = false;
        }
        lastCheck = now + (detourSince >= 0 ? 50 : 100);
        return ++failures < 3 || Failed();
    }
    bool Forward(Vector3 from, Vector3 goal, List<Threat> mobs, float radius)
    {
        if (!nav.Running || nav.Path is not { Count: > 0 } path) return false;
        var delta = goal-from;
        if (delta.LengthSquared() < 16 || Vector3.DistanceSquared(destination,goal) > 900) return false;
        var heading = path.FirstOrDefault(p=>Vector3.DistanceSquared(from,p)>.25f,from)-from;
        return Vector3.Dot(heading,delta) > .65f * heading.Length() * delta.Length() &&
            (radius <= 0 || !Imminent(from,path,mobs,radius,14));
    }
    PullLimit? pullLimit;
    public bool Go(Vector3 from, Vector3 dest, List<Threat> mobs, float radius, long now,
        bool strict = false, PullLimit? limit = null, bool shortDetour = false)
    {
        int previousMoves = Moves;
        brake = false;
        bool ok = Step(from,dest,mobs,radius,now,strict,limit,shortDetour);
        // Consume immediately available replies on the framework thread.
        // Never block on a Task or allow an unbounded chain of queries.
        for (int i=0; ok && i<6 && AnswerReady; ++i)
            ok = Poll(from,requested,mobs,radius,now);
        // A verified replacement can take over in this same tick without a
        // Stop/Move pair. Otherwise brake before returning control to the game.
        if (brake && active && Moves == previousMoves)
        {
            nav.Stop(); active = false; lastCheck = 0;
        }
        return ok;
    }
    bool Step(Vector3 from, Vector3 dest, List<Threat> mobs, float radius, long now,
        bool strict, PullLimit? limit, bool shortDetour)
    {
        pullLimit = limit;
        if (limit is PullLimit bounds && (!bounds.Allows(from) || !bounds.Allows(dest) ||
            (active && nav.Running && !nav.Path.All(bounds.Allows)))) return Failed();
        if (since < 0) { since = progressAt = now; checkpoint = from; }
        if (now - since > 300000) return Failed();
        if (!nav.Ready)
        {
            if (loadingSince < 0) loadingSince = now;
            Pause(); via = null; Loading = true; stalledSince = detourSince = -1; ClearPlan();
            if (active) { nav.Stop(); active = false; }
            return now - loadingSince < 30000 || Failed();
        }
        Loading = false; loadingSince = -1;
        bool monitor = !PauseRecovery && !limit.HasValue;
        if (!monitor) { Pause(); via = null; }
        bool walking = monitor && active && nav.Running;
        if (walking) trail.Observe(from,now);
        if (walking && motion.Loop(from,dest,now))
        {
            RememberFailure(from,dest,now);
            Notice?.Invoke("왕복 감지 · 다른 방향 탐색", now);
            Recoveries++;
            return Failed();
        }
        int stage = progress.Observe(from,now,walking && Arrival.Horizontal(from,dest)>2);
        if (stage == 1) Notice?.Invoke("이동 진행 확인 중",now);
        if (stage == 4)
        {
            RememberFailure(from,dest,now);
            Notice?.Invoke("정체 지속 · 접근 방향 변경", now);
            return Failed();
        }
        if (via.HasValue && (now >= viaUntil || Vector3.Distance(onward,dest)>6 ||
            Arrival.Horizontal(from,via.Value)<2 || Detours.Unsafe(via.Value,mobs,radius)))
        {
            via = null; ClearPlan(); lastCheck = 0;
        }
        if (stage is 2 or 3 && detourSince < 0)
        {
            ClearPlan(); lastCheck = 0; Recoveries++;
            if (!shortDetour && (stage == 3 || trail.FailedHere(from,dest,now)))
            {
                via = trail.Waypoint(from,dest,mobs,radius,now,nav.Snap,stage == 3 ? -1 : 1);
                onward = dest; viaUntil = now+2600;
                if (via.HasValue) Notice?.Invoke("정체 감지 · 가까운 경유지로 이동",now);
            }
        }
        if (via.HasValue) dest = via.Value;
        if (Vector3.DistanceSquared(checkpoint, from) > 2.25f)
        {
            progressAt = now; checkpoint = from; interruptions = 0; stalledSince = -1;
        }
        // Keep moving while there is safe ground ahead. Never run into a mob
        // while IPC is busy or an earlier route is waiting for a retry.
        if (active && radius > 0 && mobs.Count != 0 && nav.Running &&
            Imminent(from, nav.Path, mobs, radius, strict ? 11 : 6))
        {
            brake = true; lastCheck = 0;
        }
        // Repeatedly stopping for a moving pack or changing entry point must
        // not keep the same stationary approach alive for five minutes.
        if (stalledSince >= 0 && now - stalledSince >= StallBudget) return Failed();
        // The 66 ms head start is not a reason to throw away a usable path.
        // Only the current plan owns this reply. Recheck it against this frame.
        if (nativeAvoid is { } original && original.Task.IsCompleted)
        {
            nativeAvoid = null;
            if (original.Task.IsCompletedSuccessfully && now - detourSince <= 1000 &&
                Vector3.DistanceSquared(requested, dest) <= 1 && Vector3.DistanceSquared(from, original.From) <= 4)
            {
                var route = new List<Vector3>(original.Task.Result);
                if (route.Count > 0 && route.All(p => float.IsFinite(p.LengthSquared())) &&
                    Vector3.DistanceSquared(route[^1], requested) <= 2.25f &&
                    (!limit.HasValue || route.All(limit.Value.Allows)))
                {
                    var legOrigin = origin;
                    origin = original.From;
                    Trim(route, from);
                    if (FirstRisk(from, requested, route, mobs, radius) == null)
                        return Finish(from, route, mobs, radius, now);
                    origin = legOrigin;
                }
            }
        }
        if (detourSince >= 0 && now - detourSince >= PlanBudget)
        {
            // Never issue another retry at expiry, even if no query is in flight.
            if (!brake && active && nav.Running && Vector3.Distance(dest, destination) < 4 &&
                nav.Path is { Count: > 0 } current)
            {
                bool clear = FirstRisk(from, dest, current, mobs, radius) == null;
                // A moving character can still have a safe prefix. Don't brake
                // on a distant obstacle. The imminent check above runs every poll.
                if (clear || (fallback == null && progressAt > detourSince))
                {
                    ClearPlan(); detourSince = -1; failures = 0; lastCheck = clear ? now + 250 : now;
                    return true;
                }
            }
            // A completed final leg can be consumed on the deadline tick.
            // Never start another query or accept a partial route here.
            if (now - detourSince <= 1000 && pending?.IsCompletedSuccessfully == true &&
                (bends == null || leg == bends.Count - 1) && Vector3.Distance(requested, dest) <= 1)
            {
                var tail = pending.Result;
                if (tail.Count > 0 && tail.All(p => float.IsFinite(p.LengthSquared())) &&
                    Vector3.DistanceSquared(tail[^1], requested) <= 2.25f)
                {
                    var full = bends == null ? new List<Vector3>() : new List<Vector3>(joined);
                    full.AddRange(tail);
                    Trim(full, from);
                    if (FirstRisk(from, requested, full, mobs, radius) == null)
                        return Finish(from, full, mobs, radius, now);
                }
            }
            if (fallback == null || Vector3.Distance(requested, dest) > 6)
            {
                DetourFailures++;
                Notice?.Invoke("우회 시간 만료 · 안전 경로 없음",now);
                return Failed();
            }
            Trim(fallback, from);
            if (FirstRisk(from, requested, fallback, mobs, radius) != null) { DetourFailures++; return Failed(); }
            return Finish(from, fallback, mobs, radius, now);
        }
        // A pack can walk into a previously clear route during a slow ground query.
        if (pending != null && !pending.IsCompleted && !risk.HasValue &&
            FirstRisk(from, dest, [dest], mobs, radius) != null)
        {
            ClearPlan(); lastCheck = 0;
            BeginDetour(now);
        }
        if (pending != null && Vector3.DistanceSquared(requested,dest) > 36)
        {
            // Supersede and resubmit in one tick. Retain the detour deadline.
            ClearPlan(); lastCheck = 0;
        }
        if (pending != null) return Poll(from, dest, mobs, radius, now);
        bool running = active && nav.Running;
        // Inspect the next stretch between periodic checks. Start the mesh
        // query before reaching the braking distance, keeping safe motion.
        if (now < lastCheck && preview == null && warming == null)
        {
            if (!running && (!active || Vector3.DistanceSquared(dest,destination)<16)) return true;
            if (failures > 0 && Vector3.DistanceSquared(dest,requested)<16) return true;
            bool newGoal = Vector3.Distance(dest,destination) >= 4;
            bool closing = running && radius > 0 && mobs.Count > 0 && Imminent(from,nav.Path,mobs,radius,28);
            if (!newGoal && !closing) return true;
        }
        bool same = running && Vector3.Distance(dest, destination) < 4;
        recovery = stage is 2 or 3;
        if (!running && active && ++interruptions >= 3) return Failed();
        if (running && !same && nav.Path is {Count: > 0} old &&
            Vector3.Dot(old[0]-from,dest-from) < 0)
        {
            nav.Stop(); active = running = false;
        }
        if (same && !recovery && (radius <= 0 || mobs.Count == 0))
        {
            detourSince = -1; failures = 0; lastCheck = now + 300; return true;
        }
        var path = same ? nav.Path : [dest];
        risk = FirstRisk(from, dest, path, mobs, radius);
        detour = same && !recovery;
        if (detour && risk == null) { detourSince = -1; failures = 0; lastCheck = now + 250; return true; }
        sentAt = now;
        if (risk.HasValue || shortDetour) BeginDetour(now);
        requested = dest;
        origin = from;
        var reusable = preview;
        var started = warming;
        preview = null; warming = null;
        if (!recovery && !risk.HasValue && started is { } prior && now-prior.Sent < 1000 &&
            Vector3.DistanceSquared(from,prior.Start)<4 && Vector3.DistanceSquared(dest,prior.End)<1)
        {
            origin = prior.Start; pending = prior.Task; sentAt = prior.Sent;
            return true;
        }
        if (!recovery && reusable is { } cached && now <= cached.Until &&
            Vector3.Distance(from,cached.Start)<2 && Vector3.Distance(dest,cached.End)<1 &&
            cached.Path.Count>0 && Vector3.Distance(cached.Path[^1],dest)<2 &&
            (!limit.HasValue || cached.Path.All(limit.Value.Allows)) &&
            FirstRisk(from,dest,cached.Path,mobs,radius)==null)
        {
            origin = cached.Start;
            Trim(cached.Path,from);
            Notice?.Invoke("미리 확인한 경로 사용",now);
            return Finish(from,cached.Path,mobs,radius,now);
        }
        if (risk.HasValue) Notice?.Invoke("이동 경로에 몬스터 감지 · 우회 탐색", now);
        pending = nav.Query(from, dest, risk, radius);
        return true;
    }
    void ClearPlan()
    {
        if (pending != null) ObserveFault(pending);
        nativeAvoid = null; pending = null; fallback = bends = null; joined.Clear(); opposite = false;
    }
    // PathfindAvoid has no per-request cancellation. Only observe a late
    // error. A discarded response can never move the player or stop other clients.
    static void ObserveFault(Task task)
    {
        if (!task.IsCompletedSuccessfully && !task.IsCanceled)
            _ = task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
    }
    bool Poll(Vector3 from, Vector3 dest, List<Threat> mobs, float radius, long now)
    {
        var job = pending!;
        if (risk.HasValue)
        {
            if (fallback != null && (brake || now - fallbackAt >= ShortenBudget))
                return Finish(from, fallback, mobs, radius, now);
            if (bends == null && !job.IsCompleted && now - sentAt >= AvoidWait &&
                FirstRisk(from, requested, [requested], mobs, radius) == null)
            {
                // The pack moved on. Ask for a ground path again, never walk
                // the apparent straight line without mesh confirmation.
                ClearPlan(); lastCheck = 0; return true;
            }
        }
        if (!job.IsCompleted && now - sentAt < (risk.HasValue ? AvoidWait : 1500)) return true;
        pending = null;
        if (!job.IsCompletedSuccessfully)
        {
            ObserveFault(job);
            if (bends != null) return OtherSide(from, mobs, radius, now);
            if (risk.HasValue)
            {
                if (!job.IsCanceled && !job.IsFaulted) nativeAvoid = (job, origin);
                return Plan(from, mobs, radius, now);
            }
            return Retry(from,mobs,radius,now);
        }
        if (detour && active && nav.Running && FirstRisk(from, dest, nav.Path, mobs, radius) == null)
        {
            ClearPlan(); detourSince = -1; failures = 0; lastCheck = now + 250; return true;
        }
        var path = new List<Vector3>(job.Result);
        var goal = bends == null ? requested : legEnd;
        bool valid = path.Count > 0 && path.All(p => float.IsFinite(p.LengthSquared())) &&
            Arrival.Horizontal(path[^1], goal) <= 1.5f;
        if (bends == null)
        {
            Trim(path, from);
            var crossing = valid ? FirstRisk(from, requested, path, mobs, radius) : null;
            if (valid && crossing == null) { fallback = path; fallbackAt = now; }
            risk = crossing ?? FirstRisk(from, requested, [requested], mobs, radius);
            if (risk == null || (fallback != null && (brake || Length(from, fallback) <= Vector3.Distance(from, requested) + .6f)))
                return Finish(from, fallback, mobs, radius, now);
            return Plan(from, mobs, radius, now);
        }
        // Intermediate turns are terrain-checked independently. Link from the
        // actual end of each answer, never from an assumed waypoint on the map.
        var start = joined.Count == 0 ? origin : joined[^1];
        if (!valid || FirstRisk(start, goal, path, mobs, radius) != null)
            return OtherSide(from, mobs, radius, now);
        foreach (var point in path)
            if (joined.Count == 0 || Vector3.DistanceSquared(point, joined[^1]) > .0025f) joined.Add(point);
        if (++leg < bends.Count) return NextLeg(from, mobs, radius, now);
        var route = new List<Vector3>(joined);
        Trim(route, from);
        if (FirstRisk(from, requested, route, mobs, radius) != null)
            return OtherSide(from, mobs, radius, now);
        if (fallback != null && Length(from, fallback) <= Length(from, route) + .4f &&
            FirstRisk(from, requested, fallback, mobs, radius) == null) route = fallback;
        return Finish(from, route, mobs, radius, now);
    }
    void Trim(List<Vector3> path, Vector3 from)
    {
        // Project onto the first few metres actually covered while awaiting
        // the query. Never skip a corner just because its endpoint is closer.
        float budget = Math.Min(32, Vector3.Distance(origin,from)*1.25f + 1);
        float walked = 0;
        var prev = origin;
        int skip = 0;
        for (int i = 0; i < path.Count && walked <= budget; ++i)
        {
            var point = path[i];
            var edge = point-prev;
            float length = edge.Length();
            if (length > .01f)
            {
                float t = Math.Clamp(Vector3.Dot(from-prev,edge)/(length*length),0,1);
                if (walked+t*length <= budget && Vector3.DistanceSquared(prev+t*edge,from) <= .64f)
                    skip = i + (Vector3.DistanceSquared(point,from) < .25f ? 1 : 0);
            }
            else if (Vector3.DistanceSquared(point,from)<.25f) skip = i+1;
            walked += length; prev = point;
        }
        if (skip > 0) path.RemoveRange(0,Math.Min(skip,path.Count-1));
    }
    bool Plan(Vector3 from, List<Threat> mobs, float radius, long now, Vector3? rejected = null)
    {
        BeginDetour(now);
        leg = 0; joined.Clear(); origin = from;
        if (rejected == null && Rejected(from,requested,now)) rejected = rejectedPoint;
        bends = Detours.Find(from, requested, risk!.Value, mobs, radius, rejected,
            now < sideUntil && Vector3.Distance(requested,sideGoal)<8 ? passSide : 0);
        if (bends == null || (fallback != null && Length(from, bends) + 1.5f >= Length(from, fallback)))
            return Finish(from, fallback, mobs, radius, now);
        return NextLeg(from, mobs, radius, now);
    }
    bool NextLeg(Vector3 from, List<Threat> mobs, float radius, long now)
    {
        var start = joined.Count == 0 ? origin : joined[^1];
        var point = leg == bends!.Count - 1 ? requested : nav.Snap(bends[leg]);
        if (point is not Vector3 next || !float.IsFinite(next.LengthSquared()) || Detours.Unsafe(next, mobs, radius))
            return OtherSide(from, mobs, radius, now);
        legEnd = next;
        sentAt = now;
        pending = nav.Query(start, next, null, 0);
        return true;
    }
    bool OtherSide(Vector3 from, List<Threat> mobs, float radius, long now)
    {
        if (opposite) return Finish(from, fallback, mobs, radius, now);
        opposite = true;
        return Plan(from, mobs, radius, now, bends![0]);
    }
    bool Finish(Vector3 from, List<Vector3>? route, List<Threat> mobs, float radius, long now)
    {
        ClearPlan();
        if (route == null || route.Count == 0) return Retry(from,mobs,radius,now);
        Trim(route,from);
        if (FirstRisk(from, requested, route, mobs, radius) != null) return Retry(from,mobs,radius,now);
        detourSince = -1;
        if (detour && active && nav.Running)
        {
            var current = nav.Path;
            lastCheck = now + 250;
            if (SamePath(current, route) ||
                (current.Count > 0 && Vector3.Dot(current[0] - from, route[0] - from) < 0)) return true;
        }
        // A ground path can go around a hill well outside both valid endpoints.
        if (pullLimit is PullLimit bounds && !route.All(bounds.Allows)) return Failed();
        nav.Move(route);
        ClearDetourFailures();
        if (risk.HasValue)
        {
            var axis = requested-from;
            passSide = Math.Sign(Vector3.Dot(route[0]-from,new Vector3(-axis.Z,0,axis.X)));
            sideGoal = requested; sideUntil = now+3500;
            Notice?.Invoke("우회 이동 시작",now);
        }
        else if (recovery) Notice?.Invoke("정체 감지 · 경로 다시 요청",now);
        else Notice?.Invoke("이동 시작",now);
        Moves++;
        if (!active && !PauseRecovery && !pullLimit.HasValue) progress.Observe(from,now,true);
        if (!active || recovery) { checkpoint = from; progressAt = now; }
        active = true;
        destination = requested;
        failures = 0;
        lastCheck = now + 250;
        return true;
    }
    static bool Imminent(Vector3 from, List<Vector3> path, List<Threat> mobs, float radius, float remaining)
    {
        foreach (var point in path)
        {
            float length = Vector3.Distance(from, point);
            if (length < .01f) continue;
            var end = length > remaining ? Vector3.Lerp(from, point, remaining / length) : point;
            foreach (var mob in mobs) if (Detours.Blocked(from, end, mob, radius)) return true;
            if (length >= remaining) break;
            remaining -= length;
            from = point;
        }
        return false;
    }
    static float Length(Vector3 from, List<Vector3> route)
    {
        float d = 0;
        foreach (var to in route) { d += Vector3.Distance(from, to); from = to; }
        return d;
    }
    static bool SamePath(List<Vector3> a, List<Vector3> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (Vector3.DistanceSquared(a[i], b[i]) > 0.25f) return false;
        return true;
    }
    public static Vector3? FirstRisk(Vector3 from, Vector3 dest, List<Vector3> path, List<Threat> mobs, float radius)
    {
        if (radius <= 0) return null;
        var a = from;
        foreach (var b in path)
        {
            Vector3? first = null;
            float nearest = float.PositiveInfinity;
            foreach (var mob in mobs)
            {
                var m = mob.Position;
                float along = Vector3.Dot(m - a, b - a);
                if (along < nearest && Detours.Blocked(a, b, mob, radius)) { nearest = along; first = m; }
            }
            if (first != null) return first;
            a = b;
        }
        return null;
    }
}
