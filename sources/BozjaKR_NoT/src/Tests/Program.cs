using BozjaKR;
using System.Numerics;
int checks = 0;
void Check(bool good, string label)
{
    if (!good) throw new Exception(label);
    Console.WriteLine($"PASS {++checks} {label}");
}
List<Mode> sent = [];
var r = new Rotation(sent.Add);
for (int i = 0; i < 600; i++)
{
    ushort mob = (ushort)(i % 3 == 0 ? 0 : 123);
    bool inside = i % 40 < 34;
    _ = Rules.Target(123, inside ? (ushort)123 : (ushort)0, mob);
    r.Field(inside, i * 100);
}
Check(sent.SequenceEqual([Mode.Henched]), "60s, 600 updates, 15 ID gaps, no repeated commands");
r.Field(false, 62000);
Check(sent.Count == 1, "brief dropout");
r.Field(false, 64000);
Check(sent.Count == 1, "4-second dropout preserves Henched");
r.Field(false, 67000);
Check(sent.SequenceEqual([Mode.Henched, Mode.Off]), "confirmed exit");
r.Field(true, 68000);
for (int i = 0; i < 500; i++) r.Set(Mode.Auto);
Check(sent.SequenceEqual([Mode.Henched, Mode.Off, Mode.Henched, Mode.Auto]), "direct CE switch");
Check(Rules.Target(42, 42, 42) && !Rules.Target(42, 42, 0) && !Rules.Target(42, 43, 42) && !Rules.Target(42, 42, 41) && !Rules.Target(0, 0, 0), "strict FATE IDs");
Check(!Rules.Enter(11) && Rules.Enter(10) && Rules.Enter(1) && !Rules.Enter(0), "CE timing");
Check(Enumerable.Range(1, 32).Where(i => Rules.Regular(920, i) || Rules.Regular(975, i)).SequenceEqual(Enumerable.Range(1, 32).Except([4, 8, 12, 16, 19, 23, 31, 32])), "exclude raids and duels");
Check(!Rules.Regular(920, 17) && !Rules.Regular(975, 1) && !Rules.Regular(0, 1), "territory isolation");
Check(Rules.Clearance(Vector3.Zero, new(10, 0, 0), new(5, 0, 3)) == 3, "route clearance");

var ce = new Requests();
var ask = ce.Decide(920, 1, 2, true, false, 45, 5000);
Check(ask == Request.Register, "immediate registration");
ce.Sent(2, ask, 5000);
Check(ce.Decide(920, 1, 2, true, false, 44, 6000) == Request.None, "no duplicate registration");
Check(ce.Decide(920, 1, 2, false, true, 11, 6500) == Request.None, "wait until last ten seconds");
Check(ce.Decide(920, 1, 2, false, true, 10, 6600) == Request.Enter, "switch to entry despite registration cooldown");
Check(ce.Decide(920, 2, 2, true, false, 10, 9000) == Request.Register, "multiple offers require row match");
Check(ce.Decide(920, 1, 16, true, false, 10, 9000) == Request.None, "raid blocked");
Check(Requests.Matches("시험 교전에 참가 신청하시겠습니까?", "시험 교전", Request.Register)
    && !Requests.Matches("시험 교전 참가 신청을 취소하시겠습니까?", "시험 교전", Request.Register)
    && !Requests.Matches("다른 교전에 입장하시겠습니까?", "시험 교전", Request.Enter)
    && !Requests.Matches("시험 교전에 참가 신청하시겠습니까?", "시험 교전", Request.None), "dialog checks");
var nav = new FakeNav();
var mover = new Travel(nav);
Vector3 start = Vector3.Zero, end = new(100, 0, 0), near = new(23, 0, 0), far = new(49, 0, 0);
void At(long t, params Vector3[] mobs) => mover.Go(start, end, mobs.Select(v => new Threat(v)).ToList(), 12, t);
At(100);
Check(mover.Loading && nav.Queries == 0, "navmesh load wait");
nav.Ready = true;
At(200, far, near);
Check(nav.Queries == 1 && nav.Avoid == near, "nearest risk on the segment");
nav.Pending.SetResult([start, new(23, 0, 16), end]);
At(300);
Check(nav.Running && nav.Path.Count == 2, "one continuous route");
for (int i = 4; i < 101; i++) { start = new(i * 0.04f, 0, i * 0.025f); At(i * 100); }
Check(nav.Moves == 1 && nav.Stops == 0 && nav.Queries == 1, "no restart during stable travel");
At(10200, new Vector3(35, 0, 14));
At(10300, new Vector3(35, 0, 14));
Check(nav.Running && nav.Queries == 2 && nav.Stops == 0, "keep moving while recalculating");
nav.Pending.SetResult([start, new(23, 0, 16), end]);
At(10600);
Check(nav.Moves == 1, "do not send identical route");
start = new(6, 0, 4); At(14500, new Vector3(35, 0, 14));
nav.Pending.SetResult([start, new(35, 0, -1), end]);
At(14600, new Vector3(35, 0, 14));
Check(nav.Moves == 2 && nav.Stops == 0, "replace route without stopping");
At(18000, new Vector3(40, 0, -9));
mover.Stop();
nav.Pending.SetResult([start, end]);
At(18200);
Check(nav.Stops == 1 && nav.Moves == 2, "ignore canceled movement");
Check(Travel.FirstRisk(start, end, [end], [new(new(-2, 0, 0))], 10) == null, "do not turn back when leaving detection range");
Check(Travel.FirstRisk(start, end, [end], [new(new(10, 0, 15))], 10) == null, "outside radius");

foreach (uint map in new uint[] { 920, 975 })
{
    var pads = Rules.Pads(map);
    var selected = pads[^1];
    Vector3 position = selected.Position;
    Vector3 other = new(pads[1].X, 0, pads[1].Z);
    Vector3 camp = new(pads[0].X, 0, pads[0].Z);
    Check(Sector.Ce(map, map == 920 ? 15 : 28) == selected.Area && Sector.Ce(map, map == 920 ? 6 : 22) != selected.Area, $"foreign CE by ID {map}");
    Check(Rules.AtBase(map, camp) && !Rules.AtBase(map, other) && !Rules.Arrived(selected, camp) && Rules.Arrived(selected, position), $"base and destination recognition {map}");
}

var cases = new (uint Map, int Sector, int[] Fates, int[] Ces)[]{
    (920,1,Enumerable.Range(1597,10).ToArray(),[1,2,3,5]),
    (920,2,Enumerable.Range(1607,10).ToArray(),[6,7,9,10]),
    (920,3,Enumerable.Range(1617,12).ToArray(),[11,13,14,15]),
    (975,1,Enumerable.Range(1717,8).ToArray(),[17,20,21,29]),
    (975,2,Enumerable.Range(1725,8).ToArray(),[22,24,25,26]),
    (975,3,Enumerable.Range(1733,10).ToArray(),[18,27,28,30])};
foreach (var c in cases)
    Check(c.Fates.All(f => Sector.Fate(c.Map, f) == c.Sector) && c.Ces.All(i => Sector.Ce(c.Map, i) == c.Sector), $"{c.Map} sector {c.Sector} event catalog");
Check(Sector.Fate(920, 1717) == 0 && Sector.Fate(975, 1597) == 0 && Sector.Ce(975, 31) == 0, "unknown and duel excluded");
var config = new Selection();
Candidate[] choices = [new(1, 20, 94, 180), new(2, 30, 1, 12), new(3, 50, 60, 200), new(4, 65, 5, 200)];
Check(config.Pick(choices, 0, 85, 60, 0) == 4, "avoid almost finished and expiring FATEs");
Check(config.Pick(choices, 1, 85, 60, 0) == 1, "finish active FATE");
config.Defer(4, 1000);
Check(config.Pick(choices, 0, 85, 60, 3999) == 3 && config.Pick(choices, 0, 85, 60, 4000) == 4, "three second approach retry");
var modes = new List<Mode>();
var rot = new Rotation(modes.Add);
rot.Track(true, true, false, 0);
for (int i = 1; i <= 80; i++) rot.Track(false, true, false, i * 100);
rot.Track(true, true, false, 8100);
Check(modes.SequenceEqual([Mode.Henched]), "8s without local ID, event still listed");
rot.Track(false, true, true, 8200);
Check(modes.SequenceEqual([Mode.Henched, Mode.Off]), "confirmed completion ends rotation immediately");
var chase = new Chase();
Check(chase.Follow(1, 3.1f) && chase.Follow(1, 2.2f) && !chase.Follow(1, 1.9f) && !chase.Follow(1, 2.8f), "no melee threshold oscillation");
var testNav = new FakeNav { Ready = true };
var drive = new Travel(testNav);
Vector3 zero = default;
var longEnd = new Vector3(1500, 0, 0);
for (int i = 0; i <= 1200; i++)
{
    var pos = new Vector3(i, 0, 0);
    drive.Go(pos, longEnd, [new(new Vector3(i + 30, 0, 10), Sense.Sight, 0)], 16, i * 100);
    if (testNav.Queries > 0) testNav.Pending.TrySetResult([pos, longEnd]);
}
Check(testNav.Moves == 1 && testNav.Stops == 0 && testNav.Queries == 1, "120s uninterrupted travel behind sight mobs, one move");
bool ok = true;
for (int i = 1201; i <= 1500 && ok; i++)
{
    ok = drive.Go(new(1200, 0, 0), longEnd, [], 0, i * 100);
    testNav.Pending.TrySetResult([longEnd]);
}
Check(!ok && drive.Recoveries == 2 && !testNav.Running, "stationary recovery twice then abandon");
var hung = new FakeNav { Ready = true };
var pending = new Travel(hung);
pending.Go(zero, end, [], 0, 0);
hung.Pending.SetResult([end]);
pending.Go(zero, end, [], 0, 100);
ok = true;
for (int i = 1; i <= 30 && ok; i++) ok = pending.Go(zero, new(0, 0, 90), [], 0, i * 1000);
Check(!ok && !hung.Running && hung.Queries == 4, "unresponsive replacement stops old path with limited retries");
var noMesh = new Travel(new FakeNav());
Check(noMesh.Go(zero, end, [], 0, 0) && !noMesh.Go(zero, end, [], 0, 30000), "mesh timeout");
var danger = new Vector3(30, 0, 10);
Check(!new Threat(danger, Sense.Sight, 0).Intersects(zero, end, 16) &&
    new Threat(danger, Sense.Sight, MathF.PI).Intersects(zero, end, 16), "front vs rear");
Check(new Threat(danger, Sense.Sound).Intersects(zero, end, 16) &&
    !new Threat(danger, Sense.Magic).Intersects(zero, end, 16), "sound and magic travel");
Check(Travel.FirstRisk(zero, new(50, 0, 0), [new(50, 0, 0)], [new(new(40, 0, 0))], 16) != null, "notice risk close to destination");
Offer option = new(6, "시험 교전", false, true, 10);
List<Offer> offers = [new(16, "공략전", true, false, 50), new(5, "두 번째", true, false, 20), option];
Check(RecruitmentPlan.Choose(920, offers, 5) == option, "10s CE entry takes priority over signup");
List<Widget> labels = [new("시험 교전", 3, 44), new("두 번째", 4, 55)];
List<Widget> buttons = [new("입장", 1, 55), new("입장", 2, 44)];
Check(RecruitmentPlan.Pick(Request.Enter, option, offers, labels, buttons) == 2, "match multi-row button by group not array order");
Check(RecruitmentPlan.Pick(Request.Enter, option, offers, [], buttons) == 0 &&
    RecruitmentPlan.Pick(Request.Enter, option, offers, [new("시험 교전", 3, 44), new("두 번째", 4, 44)], buttons) == 0, "no ambiguous CE clicks");
Check(!Requests.Matches("시험 교전에 참가 신청하시겠습니까?", "시험 교전", Request.Enter), "reject signup prompt while entering");
var budget = new ReturnBudget();
for (int i = 0; i < 4; i++) budget.Sent();
Check(!budget.Allow(1000), "four transfer limit");
budget.Reset();
Check(budget.Allow(1) && !budget.Allow(90001), "return timeout");

var reverseNav = new FakeNav { Ready = true };
var reverse = new Travel(reverseNav);
reverse.Go(zero, end, [], 16, 0);
reverseNav.Pending.SetResult([zero, end]);
reverse.Go(zero, end, [], 16, 100);
List<Threat> risk = [new(new(45, 0, 0))];
reverse.Go(new(10, 0, 0), end, risk, 16, 1500);
reverseNav.Pending.SetResult([new(10, 0, 0), new(11, 0, 18), end]);
reverse.Go(new(16, 0, 0), end, risk, 16, 2000);
Check(reverseNav.Moves == 1 && reverseNav.Stops == 0, "reject late detour pointing backwards");
reverse.Go(new(20, 0, 0), end, risk, 16, 4500);
reverseNav.Pending.SetResult([new(20, 0, 0), new(45, 0, 22), end]);
reverse.Go(new(22, 0, 0), end, [], 16, 4600);
Check(reverseNav.Moves == 1 && reverseNav.Stops == 0, "ignore reroute after obstacle leaves");
var noPath = new FakeNav { Ready = true };
var empty = new Travel(noPath);
for (int i = 0; i < 3; i++)
{
    empty.Go(zero, end, [], 0, i * 1500);
    noPath.Pending.SetResult([]);
    ok = empty.Go(zero, end, [], 0, i * 1500 + 80);
}
Check(!ok && noPath.Moves == 0, "empty routes capped");

var modeLog = new List<Mode>();
var manual = new Rotation(modeLog.Add) { Manual = true };
for (int i = 0; i < 600; i++) manual.Track(i % 30 < 25, true, false, i * 100);
Check(modeLog.SequenceEqual([Mode.Manual]), "Manual remains active through target changes and ID gaps");
manual.Manual = false;
manual.Field(true, 60000);
manual.Manual = true;
manual.Field(true, 60100);
manual.Set(Mode.Auto);
Check(modeLog.SequenceEqual([Mode.Manual, Mode.Henched, Mode.Manual, Mode.Auto]), "Manual to Henched and CE changes never insert Off");
Check((byte)Mode.Manual == 3 && (byte)Mode.Henched == 5 && (byte)Mode.Auto == 1, "RSR mode constants");
var defense = new Defense();
int defenses = 0;
bool Trigger() { defenses++; return true; }
defense.Update(true, true, 56, 100, 55, 0, Trigger);
defense.Update(false, true, 40, 100, 55, 100, Trigger);
defense.Update(true, false, 40, 100, 55, 200, Trigger);
defense.Update(true, true, 0, 100, 55, 300, Trigger);
Check(defenses == 0, "no defense request outside eligibility");
for (int i = 0; i < 150; i++) defense.Update(true, true, 55, 100, 55, 400 + i * 100, Trigger);
Check(defenses == 1, "one defense request in 15 seconds");
defense.Update(true, true, 30, 100, 55, 15400, Trigger);
Check(defenses == 2, "low HP defense re-arms without mode toggle");
defense.Update(true, true, 30, 100, 55, 30400, () => throw new Exception());
Check(defense.Status.Contains("실패"), "optional RSR error contained");
var boss = new FakePresets { Active = "Original" };
var dodge = new Dodge(boss);
Check(!dodge.Update(true, 30, false, 0), "vnavmesh retained for approach");
for (int i = 0; i < 20; i++) CheckYield(dodge.Update(true, i == 0 ? 4 : 20 + i % 5, false, 100 + i * 100));
Check(boss.History.SequenceEqual([Dodge.Evade, Dodge.Name]), "no preset churn near approach boundary");
for (int i = 0; i < 60; i++) CheckYield(dodge.Update(true, 28, i < 20 || i >= 27, 2100 + i * 100));
Check(boss.History.SequenceEqual([Dodge.Evade, Dodge.Name, Dodge.Evade]) && dodge.Avoiding, "two overlapping hazards, 700ms gap, no chase or preset reversal");
Check(dodge.Update(true, 3, false, 9100) && boss.Active == Dodge.Evade, "still holding after last unsafe frame");
Check(dodge.Update(true, 3, false, 9200) && boss.Active == Dodge.Name, "resume only after 1.2s of safety");
dodge.Release();
Check(boss.Active == "Original", "restore pre-combat preset");
boss.Active = null;
dodge.Update(true, 4, true, 10000);
dodge.Release();
Check(boss.Active == null, "release owned preset when none existed");
dodge.Update(true, 5, false, 11000);
boss.Active = "User";
dodge.Update(true, 5, false, 12500);
dodge.Release();
Check(boss.Active == "User", "preserve manual preset change");
boss.Disabled = true;
Check(!dodge.Update(true, 5, false, 13500) && boss.Active == "User", "honor BMR force disable");
dodge.Release(); boss.Available = false;
Check(!dodge.Update(true, 5, false, 15000), "fallback without BossMod");
foreach (var json in new[] { Dodge.Json, Dodge.AvoidJson })
{
    using var doc = System.Text.Json.JsonDocument.Parse(json);
    var modules = doc.RootElement.GetProperty("Modules");
    Check(!modules.TryGetProperty("BossMod.Autorotation.MiscAI.AutoTarget", out _) &&
        modules.TryGetProperty("BossMod.Autorotation.MiscAI.NormalMovement", out _), "movement preset has no target override");
}
Check(!Dodge.AvoidJson.Contains("StayCloseToTarget"), "avoidance removes return-to-hitbox goal");
Check(Activities.Ids(920, false).Count() + Activities.Ids(975, false).Count() == 58, "all skirmishes listed");
Check(Activities.Ids(920, true).Count() + Activities.Ids(975, true).Count() == 24, "all eligible CEs listed");
var visibleChoices = new[] { new Activity(1597, 1, "테스트"), new Activity(1607, 2, "테스트"), new Activity(1598, 1, "기타") };
var disabled = new HashSet<ushort> { 1607 };
Activities.SetAll(disabled, visibleChoices.Where(x => x.Matches(1, "테스")), false);
Check(disabled.SetEquals([1597, 1607]), "select none affects only filtered area and name");
Activities.SetAll(disabled, visibleChoices.Where(x => x.Matches(0, "#1597")), true);
Check(disabled.SetEquals([1607]), "enable only visible IDs, preserve old exclusions");
Check(Activities.Preferred(975, 3664)?.Name == 3665 && Activities.Preferred(920, 3531)?.Name == 3531, "remember camps, skip base");
List<Offer> openings = [new(1, "excluded", false, true, 5), new(2, "new", true, false, 40)];
Check(RecruitmentPlan.Choose(920, openings, 1, new HashSet<ushort> { 1 }).Id == 2, "exclude previously selected CE even when admission opens");
Check(RecruitmentPlan.Choose(920, openings, 1, new HashSet<ushort> { 1, 2 }).Id == 0, "all CEs disabled");
{
    // Surrounded: no detour can be planned, whatever the ground query says.
    var shut = new FakeNav { Ready = true, Immediate = true };
    var trip = new Travel(shut);
    List<Threat> ring = [];
    for (int i = 0; i < 24; i++)
        ring.Add(new Threat(30 * new Vector3(MathF.Sin(i*MathF.Tau/24),0,MathF.Cos(i*MathF.Tau/24)), Sense.Sound, 0, 0, 3));
    var awayGoal = new Vector3(200,0,0);
    long clock = 1000, begun = clock;
    while (!trip.DetourExhausted && clock < begun + 20000) { trip.Go(default, awayGoal, ring, 16, clock); clock += 50; }
    Check(trip.DetourExhausted && shut.Moves == 0, $"NoT: five failed detours counted across restarts ({clock - begun} ms)");
    trip.Stop();
    Check(trip.DetourExhausted, "NoT: stopping does not hide the failures");
    for (int i = 0; i < 4 && shut.Moves == 0; i++) { trip.Go(default, awayGoal, [], 0, clock); clock += 50; }
    Check(shut.Moves == 1 && trip.DetourFailures == 0, "NoT: direct route starts and movement clears the count");
    for (int i = 0; i < 10; i++) trip.EntryBlocked(clock + i * 100);
    Check(trip.DetourFailures == 2, "NoT: a blocked entry is not counted every tick");
}
Check(LostPlan.Refresh(null,0) && LostPlan.Refresh(null,10), "NoT: missing Reflect is always applied");
Check(!LostPlan.Refresh(.4f,0) && LostPlan.Refresh(3,3) && !LostPlan.Refresh(3.1f,3) && LostPlan.Refresh(10,10), "NoT: Reflect refresh slider 0 to 10");
Check(LostPlan.Reraise(2355,"") && LostPlan.Reraise(1,"리레이즈") && !LostPlan.Reraise(2337,"리플렉트"), "NoT: Reraise detection");
Check(LostPlan.Retype("{\"$type\": \"BozjaKR.Options, BozjaKR\", \"a\": \"x[[BozjaKR.FarmSpot, BozjaKR]], y\"}") ==
    "{\"$type\": \"BozjaKR.Options, BozjaKR_NoT\", \"a\": \"x[[BozjaKR.FarmSpot, BozjaKR_NoT]], y\"}", "NoT: imported settings types");
static void CheckYield(bool yielded) { if (!yielded) throw new Exception("competing vnavmesh movement"); }

Check(Arrival.Horizontal(new(0, 35, 0), new(3, 0, 4)) == 5, "use planar distance on sloped terrain");
Check(Arrival.Current(0, 1597) == 1597 && Arrival.Current(1598, 1597) == 1598, "use current FATE context if primary ID missing, never replace other ID");
Check(Arrival.Search(25, false, false) && !Arrival.Search(5, false, false), "continue to center after dismount, stop once near center");
Check(!Arrival.Search(25, true, false) && !Arrival.Search(25, false, true), "no center search while dodging or entering CE");
var approachTest = new Approach();
Check(!approachTest.NeedsPath(8, zero, 9, false, 0) && !approachTest.NeedsPath(8, zero, 9, false, 4400) && approachTest.NeedsPath(8, zero, 9, false, 4500), "stationary preset switches to approach after 4.5s");
Check(approachTest.NeedsPath(8, new(5, 0, 0), 4, false, 5100) && !approachTest.NeedsPath(8, new(5, 0, 0), 4, true, 5200), "fallback stays active until hazard");
Check(!approachTest.NeedsPath(8, zero, 4, false, 5400) && !approachTest.NeedsPath(8, new(2, 0, 0), 4, false, 9700) && !approachTest.NeedsPath(8, new(3, 0, 0), 4, false, 10000), "normal movement resets approach timeout");

var planner = new AdvancePlan();
var excludeNext = new HashSet<ushort>();
var pendingSelection = new Selection();
Vector3 center = new(30, 4, 70);
var preparing = new Sight(1597, center, Phase.Preparing, 0);
var endSource = preparing with { Phase = Phase.Finished, Progress = 100 };
void See(long at, params Sight[] events) => planner.Observe(920, 1, zero, events, excludeNext, pendingSelection, at, () => null);
See(0, preparing);
Check(planner.Next.Id == 1597 && planner.Next.Preparing && planner.CanMove(0, false, false), "advance to preparation before Running");
Check(!planner.CanMove(1598, false, false) && !planner.CanMove(0, true, false) && !planner.CanMove(0, false, true), "no advance during real target, combat, CE admission");
See(500);
Check(planner.Next.Id == 1597, "one missing preparation frame does not reverse course");
See(1600);
Check(planner.Next.Id == 0, "vanished event expires");
See(1800, preparing, preparing with { Id = 1598, Position = center / 2 });
Check(planner.Next.Id == 1598, "nearest preparation first");
See(2100, preparing with { Position = center / 4 }, preparing with { Id = 1598, Position = center / 2 });
Check(planner.Next.Id == 1598, "stable destination despite distance change");
excludeNext.Add(1598);
See(2200, preparing, preparing with { Id = 1598 });
Check(planner.Next.Id == 1597, "unchecked event releases its route");
See(2500, preparing with { Phase = Phase.Running });
Check(planner.Next.Id == 0, "real start hands off to normal selection");
planner.Reset();
See(3000, preparing with { Id = 1607 }, preparing with { Id = 1717 }, preparing with { Position = zero });
Check(planner.Next.Id == 0, "ignore other sectors, other zones and zero position");
See(3200, preparing with { Phase = Phase.Running, Progress = 94 });
Check(planner.Next.Id == 0, "do not forecast too early");
See(4000, preparing with { Phase = Phase.Running, Progress = 95 });
Check(planner.Next.Id == 1599 && !planner.Next.Preparing && planner.Next.Position == center, "forecast near completion, same arena");
See(4500, preparing with { Phase = Phase.Failed, Progress = 95 });
Check(planner.Next.Id == 0, "failed predecessor cancels forecast");
See(6000, endSource);
See(48000, endSource);
Check(planner.Next.Id == 1599, "forecast retained through a brief wait for successor");
See(51000, endSource);
Check(planner.Next.Id == 0, "repeated completion does not extend 45 second forecast indefinitely");
planner.Reset();
See(0, preparing);
See(91000, preparing);
Check(planner.Next.Id == 0, "stuck preparation capped at 90 seconds");
planner.Reset();
See(0, endSource);
See(100, endSource, preparing with { Id = 1602 });
Check(planner.Next.Id == 1602 && planner.Next.Preparing, "confirmed preparation takes priority over prediction");
planner.Reset();
See(0, endSource, preparing with { Id = 1599, Position = center * 2 });
Check(planner.Next.Preparing && planner.Next.Position == center * 2, "live successor location replaces any estimate");
planner.Reset();
excludeNext.Add(1599);
See(0, endSource);
Check(planner.Next.Id == 0, "disabled successor skipped");
excludeNext.Clear();
planner.Reset();
pendingSelection.Defer(1597, 0);
See(200, preparing);
Check(planner.Next.Id == 0, "temporary avoidance applies to advance too");
planner.Reset();
planner.Observe(975, 3, zero, [endSource with { Id = 1739 }], excludeNext, pendingSelection, 0, () => null);
Check(planner.Next.Id == 1740, "Zadnor zone 3 linked skirmish");
planner.Reset();
planner.Observe(920, 3, zero, [endSource with { Id = 1622 }], excludeNext, pendingSelection, 0, () => center * 3);
Check(planner.Next.Id == 1617 && planner.Next.Position == center * 3, "distinct arena uses floor-resolved position");
planner.Reset();
planner.Observe(920, 3, zero, [endSource with { Id = 1622 }], excludeNext, pendingSelection, 0, () => null);
Check(planner.Next.Id == 0, "unresolved height skips speculative move");
planner.Reset();
planner.Observe(920, 3, zero, [preparing with { Id = 1617, Phase = Phase.Running }], excludeNext, pendingSelection, 0, () => null);
planner.Observe(920, 3, zero, [endSource with { Id = 1622 }], excludeNext, pendingSelection, 100, () => throw new Exception("should use observation"));
Check(planner.Next.Position == center, "same-instance observation takes priority over map estimate");
planner.Drop(1617);
Check(planner.Next.Id == 0 && !pendingSelection.Deferred(1617, 200), "prediction failure never blocks a real start");
int pairCount = 0;
foreach (uint z in new[] { 920u, 975u })
    foreach (ushort id in Activities.Ids(z, false))
    {
        ushort after = AdvancePlan.Successor(id);
        if (after == 0) continue;
        if (Sector.Fate(z, id) != Sector.Fate(z, after) || id == after) throw new Exception("wrong sector in chain");
        pairCount++;
    }
Check(pairCount == 14, "14 same-sector pairs without CE or duel IDs");

var ambient = new FakePresets { Active = "Saved" };
var watch = new Dodge(ambient);
for (int i = 0; i < 300; i++)
    if (watch.Update(true, float.PositiveInfinity, false, i * 100)) throw new Exception("blocked ordinary travel");
Check(ambient.History.SequenceEqual([Dodge.Evade]), "30s of travel and waiting, one ambient preset activation");
Check(watch.Update(true, float.PositiveInfinity, true, 30100) && watch.Avoiding, "ambient hazard pauses route outside skirmish");
Check(!watch.Update(true, float.PositiveInfinity, false, 31300) && ambient.Active == Dodge.Evade, "safe movement resumes without deactivating evasion");
Check(watch.Update(true, 7, false, 31400) && ambient.Active == Dodge.Name, "combat movement when clear");
Check(!watch.Update(true, float.PositiveInfinity, false, 31500) && ambient.Active == Dodge.Evade, "neutral mob detour or CE releases pursuit only");
ambient.Active = null;
watch.Update(true, float.PositiveInfinity, false, 33000);
Check(ambient.Active == Dodge.Evade, "reactivate if BMR clears preset");
watch.Update(false, float.PositiveInfinity, false, 34000);
Check(ambient.Active == "Saved", "restore original preset after full run");
Check(Summon.Resolve(0, _ => throw new Exception()) == 9, "roulette only for explicit default");
Check(Summon.Resolve(438, id => id == 438) == 438, "unlocked mount uses selected ID");
Check(!Summon.Resolve(438, _ => false).HasValue, "locked mount never becomes roulette");
var entrance = new EntryPlan();
Check(!EntryPlan.Dismount(38, 40, false) && EntryPlan.Dismount(11, 40, false) && EntryPlan.Dismount(25, 40, true), "ride through perimeter, dismount near center or actual enemy");
Check(entrance.Goal(center, 35) == center && entrance.Retry() && entrance.Goal(center, 35).X > center.X && entrance.Retry() && entrance.Goal(center, 35).X < center.X && !entrance.Retry(), "two alternate in-zone entry points then bounded exit");
entrance.Reset();
Check(entrance.Goal(center, 35) == center, "reset alternate points per skirmish");
var targetPos = new Vector3(30, 0, 0);
var idleMob = new Threat(new(16, 0, 0), Sense.Sound);
var nearSide = PullRoute.Choose(zero, targetPos, 1, targetPos, 35, [idleMob], 6);
Check(nearSide.Risk == 2 && nearSide.Point.X < targetPos.X, "detour instead of BMR straight chase through neutral aggro");
Check(PullRoute.Choose(zero, targetPos, 1, targetPos, 35, [idleMob], 0).Risk == 0, "zero radius disables extra detour");
Check(PullRoute.Choose(zero, targetPos, 1, targetPos, 35, [new(targetPos, Sense.Sound)], 12).Risk == 3, "no melee endpoint when entire hitbox is unsafe");
Check(PullRoute.Choose(zero, targetPos, 1, targetPos, 35, [new(new(30, 0, 10), Sense.Sight, 0)], 12).Risk == 0, "behind a sight mob remains traversable");
var unsafeNav = new FakeNav { Ready = true };
var safeTravel = new Travel(unsafeNav);
safeTravel.Go(zero, targetPos, [idleMob], 6, 0, true);
unsafeNav.Pending.SetResult([targetPos]);
safeTravel.Go(zero, targetPos, [idleMob], 6, 100, true);
Check(unsafeNav.Moves == 0, "reject returned combat path that still enters aggro");
for (int i = 2; i < 15 && unsafeNav.Moves == 0; i++)
{
    unsafeNav.Pending.TrySetResult([unsafeNav.Goal]);
    safeTravel.Go(zero, targetPos, [idleMob], 6, i * 100, true);
}
Check(unsafeNav.Moves == 1, "safe detour accepted after rejected path");

var mainLayout = new BozjaKR.UI.PanelLayout(false);
Check(mainLayout.Minimum == new Vector2(248,152) && mainLayout.Size == new Vector2(540,680), "main window can shrink below old minimum");
mainLayout.Remember(new(286,196));
Check(!mainLayout.ChangeMode(false) && mainLayout.Size == new Vector2(286,196), "manual drag survives next frame");
Check(mainLayout.ChangeMode(true) && mainLayout.Minimum == new Vector2(248,120), "compact mode is independently resizable");
mainLayout.Remember(new(258,126));
Check(mainLayout.ChangeMode(false) && mainLayout.Size == new Vector2(286,196), "restore previous full size after compact");
Check(mainLayout.ChangeMode(true) && mainLayout.Size == new Vector2(258,126), "restore manually resized compact size");
Check(!mainLayout.ChangeMode(true), "same mode never forces a size on the next frame");
Check(BozjaKR.UI.PanelLayout.SettingsMinimum == new Vector2(480,260), "lower settings minimum");
const string longCaption="모든 구역의 비상 교전 자동 신청 및 입장";
string Fit(string label, float width) => BozjaKR.UI.PanelLayout.Wrap(label,width,s=>s.Length*13);
Check(Fit(longCaption,500)==longCaption, "wide controls preserve layout");
var brokenCaption=Fit(longCaption,140);
Check(brokenCaption.Contains('\n')&&brokenCaption.Replace('\n',' ')==longCaption&&brokenCaption.Split('\n').All(l=>l.Length<=10), "checkbox fits the narrowest main panel");
var titleName="장문돌발이름테스트용제목";
var splitTitle=Fit(titleName,65);
Check(splitTitle.Replace("\n","")==titleName&&splitTitle.Split('\n').All(l=>l.Length<=5),"wrap an unbroken event label without losing characters");

// Simulate a mesh that can walk straight between bends but cannot avoid a pack by itself.
static FakeNav Walk(List<Threat> group, float radius, Func<Vector3, Vector3, bool>? blocked = null, Vector3? via = null, int interval = 100)
{
    var n = new FakeNav { Ready = true };
    var t = new Travel(n);
    for (int i = 0; i < 80 && !n.Running; i++)
    {
        if (!t.Go(Vector3.Zero, new(100, 0, 0), group, radius, i * interval)) break;
        if (n.Queries == 0 || n.Pending.Task.IsCompleted) continue;
        n.Pending.SetResult(blocked?.Invoke(n.From, n.Goal) == true ? [] :
            via.HasValue && n.Avoid.HasValue ? [n.From, via.Value, n.Goal] : [n.From, n.Goal]);
    }
    return n;
}
static float Total(List<Vector3> route)
{
    var p = Vector3.Zero;
    float length = 0;
    foreach (var q in route) { length += Vector3.Distance(p, q); p = q; }
    return length;
}
List<Threat> single = [new(new(50, 0, 0))];
var tight = Walk(single, 16);
double ideal = 2 * Math.Sqrt(50 * 50 - 16 * 16) + 32 * Math.Asin(16.0 / 50);
Console.WriteLine($"Flat 100m route, centered 16m sound radius, exact {ideal:F2}m, planned {Total(tight.Path):F2}m");
Check(tight.Moves == 1 && tight.Stops == 0 && tight.Path[^1] == end && Total(tight.Path) >= ideal && Total(tight.Path) < ideal + 1, "near-tangent path within one metre of optimum");
Check(Travel.FirstRisk(zero,end,tight.Path,single,16) == null, "all legs clear configured detection radius");
var tooLong = Walk(single,16,via:new(50,0,43),interval:33);
Check(tooLong.Moves == 1 && Total(tooLong.Path) <= ideal + 1, "replace over-wide mesh detour");
List<Threat> pack = [new(new(32,0,0)),new(new(48,0,7)),new(new(65,0,0))];
var multi = Walk(pack,12,via:new(32,0,17));
Check(multi.Moves == 1 && Travel.FirstRisk(zero,end,multi.Path,pack,12) == null && multi.Path.Min(p=>p.Z)<-11, "reject first mesh path crossing second mob, skirt cluster once");
var narrow = Walk([new(new(50,0,16.5f)),new(new(50,0,-16.5f))],16);
Check(narrow.Queries == 1 && narrow.Path.SequenceEqual([end]), "one metre open lane stays straight");
var rear = Walk([new(new(50,0,0),Sense.Sight,0)],16);
Check(rear.Moves == 1 && rear.Path.Min(p=>p.Z) is < -2 and > -4 && Total(rear.Path)<101,"slip behind sight mob");
var sideSign = Math.Sign(tight.Path[0].Z);
var alternateSide = Walk(single,16,(a,b)=>b.Z*sideSign>0);
Check(alternateSide.Moves == 1 && alternateSide.Path[0].Z*sideSign<0 && Total(alternateSide.Path)<ideal+1,"blocked terrain switches side");
var full = Walk(single,16,(a,b)=>true);
Check(full.Moves == 0 && full.Queries<=9,"no unsafe fallback on total obstruction");
Check(Walk(single,0).Path.SequenceEqual([end]), "disabled avoidance leaves mesh alone");
Check(Walk([new(new(50,0,0),Sense.Magic)],16).Path.SequenceEqual([end]), "no ordinary movement detour for magic");
Check(Travel.FirstRisk(zero,end,[new(-15,0,0),end],[new(new(3,0,0))],10)!=null,"outward escape cannot authorize later re-entry");
var approachGoal = new EntryPlan();
Check(approachGoal.TrySafeGoal(zero,end,32,[new(end)],16,out var displaced), "centre occupied but alternate exists");
Check(Arrival.Horizontal(end,displaced) is > 16 and < 32 && approachGoal.AtAlternate(displaced),"enter arena on safe side of occupied centre");
var movingNav = new FakeNav { Ready = true };
var guardTrip = new Travel(movingNav);
guardTrip.Go(zero,end,[],16,0);
movingNav.Pending.SetResult([end]);
guardTrip.Go(zero,end,[],16,100);
guardTrip.Go(new(10,0,0),end,single,16,600);
Check(movingNav.Running,"safe prefix remains active");
guardTrip.Go(new(31,0,0),end,single,16,900);
Check(!movingNav.Running && movingNav.Stops == 1,"stop before entering range during delayed query");
guardTrip.Stop();
movingNav.Pending.SetResult([end]);
guardTrip.Go(zero,new(0,0,66),[],16,1000);
Check(movingNav.Moves == 1,"discard delayed detour after cancellation");

var groups = SummonChain.All;
Check(groups.Count(c => c.Zone == 920) == 10 && groups.Count(c => c.Zone == 975) == 12, "10 southern front and 12 Zadnor chains");
Check(groups.SelectMany(c => new[] { c.Ce, c.FollowCe }).Where(id => id > 0).Order().SequenceEqual(
    Activities.Ids(920, true).Concat(Activities.Ids(975, true))), "all 24 ordinary CEs exactly once, no duels or raids");
Check(groups.All(c => c.Area > 0 && c.Fates.All(f => Sector.Fate(c.Zone,f) == c.Area) &&
    (c.FollowCe == 0 || Sector.Ce(c.Zone,c.FollowCe) == c.Area)), "all linked skirmish and CE sectors consistent");
var scorpion = groups.Single(c => c.Enemy == 9564);
var rearGuard = groups.Single(c => c.Enemy == 10160);
Check(scorpion.Fates.SequenceEqual(new ushort[] {1625,1626}) && scorpion.LinkedCe(13), "Scorpion > For Absent Friends > Of Steel and Flame > Metal Fox Chaos");
Check(rearGuard.Fates.SequenceEqual(new ushort[] {1739,1740}) && rearGuard.LinkedCe(18), "Rearguard > Hypertuned Havoc > Attack of the Supersoldiers > Feeling the Burn");
Check(groups.Single(c => c.Enemy == 9547).LinkedCe(10) && groups.Single(c => c.Enemy == 9430).LinkedCe(15),"second CE in linked pair pauses farming");
Check(!rearGuard.Eligible(9564,0,false,false) && !rearGuard.Eligible(10160,1739,false,true), "reject wrong species and matching enemy inside FATE");
Check(!rearGuard.Eligible(10160,0,true,false) && rearGuard.Eligible(10160,0,true,true) && rearGuard.Eligible(10160,0,false,false),"skip other players' battles and keep own");
HashSet<ushort> farmChoices = [];
scorpion.Select(farmChoices,true);
rearGuard.Select(farmChoices,true);
Check(SummonChain.Pick(920,3,farmChoices)==scorpion && SummonChain.Pick(975,3,farmChoices)==rearGuard &&
    SummonChain.Pick(975,1,farmChoices)==null, "independent farm selection by zone and area");
groups.Single(c=>c.Enemy==10155).Select(farmChoices,true);
Check(farmChoices.SetEquals([13,28]), "replace only one sector's summon");
var pause = new FarmWindow();
Check(pause.Available(scorpion,false,false,0) && !pause.Available(scorpion,true,false,10) &&
    !pause.Available(scorpion,false,false,50000), "pause through skirmish and follow-up gap");
Check(!pause.Available(scorpion,false,true,60000) && !pause.Available(scorpion,false,false,149999)
    && pause.Available(scorpion,false,false,150000), "CE restarts grace window, resume without permanent block");
Check(!pause.Available(scorpion,true,false,150010) && pause.Available(rearGuard,false,false,150020),"changing chain clears stale hold");
Check(FarmSpot.At(zero).Contains(new(65,12,0),65) && !FarmSpot.At(zero).Contains(new(66,0,0),65), "custom search radius keeps 65m boundary");

List<Threat> turns = [new(new(30,0,8)),new(new(53,0,-8)),new(new(75,0,8))];
var zig = Walk(turns,10);
Check(zig.Moves==1 && zig.Stops==0 && zig.Path.Any(v=>v.Z < -1) && zig.Path.Any(v=>v.Z > 1)
    && Total(zig.Path)<104 && Travel.FirstRisk(zero,end,zig.Path,turns,10)==null, "short alternating gaps in one continuous move");
int completeDetours = 0;
var layoutRandom = new Random(224);
for(int i=0;i<120;i++)
{
    var obstacles = Enumerable.Range(0,4).Select(k => new Threat(new(22 + k*18,0,layoutRandom.Next(-14,15)))).ToList();
    var simulated = Walk(obstacles,10);
    if (simulated.Moves==0) continue;
    var lastPos = Vector3.Zero;
    foreach(var turn in simulated.Path)
    {
        if(obstacles.Any(m => Rules.Clearance(lastPos,turn,m.Position)<9.999f)) throw new Exception("unsafe pack crossing");
        lastPos=turn;
    }
    if(lastPos!=end || simulated.Moves !=1) throw new Exception("partial path or repeated move");
    completeDetours++;
}
Console.WriteLine($"Flat seeded packs passed {completeDetours}/120");
Check(completeDetours==120,"120 four-mob layouts, one safe move each");

foreach (uint zoneId in new uint[] { 920, 975 })
{
    var network = Rules.Pads(zoneId);
    var sourceCamp = network[0];
    var third = network[^1];
    var trip = new CampRoute();
    var spawn = sourceCamp.Position + new Vector3(14, .2f, 20);
    Check(CampRoute.NeedsTransferFromBase(zoneId, third, spawn) &&
        !CampRoute.NeedsTransferFromBase(zoneId, sourceCamp, spawn), $"recover only when waiting at wrong base {zoneId}");
    var firstStep = trip.Next(zoneId, third, spawn, false, 0);
    Check(firstStep.Step == CampStep.Approach && sourceCamp.Distance(firstStep.Point) is > 3.2f and < 3.6f &&
        firstStep.Point.Y == sourceCamp.Y, $"walk to crystal edge without object table {zoneId}");
    Check(trip.Next(zoneId, third, firstStep.Point, false, 1000).Step == CampStep.Settle &&
        trip.Next(zoneId, third, firstStep.Point, false, 1399).Step == CampStep.Settle &&
        trip.Next(zoneId, third, firstStep.Point, false, 1400).Step == CampStep.Transfer, $"settle before transfer {zoneId}");
    Check(!Rules.Arrived(third, firstStep.Point) && !Rules.Arrived(third, third.Position + new Vector3(0, 20, 0)) &&
        trip.Next(zoneId, third, third.Position + new Vector3(5,0,1), false, 2000).Step == CampStep.Arrived,
        $"verify destination coordinates after transfer {zoneId}");
    Check(trip.Next(zoneId, third, third.Position + new Vector3(20,0,0),false,3000).Step == CampStep.Approach,
        $"walk toward nearby destination without self-teleport {zoneId}");
    Check(trip.Next(zoneId, third, network[1].Position, true, 4000).Step == CampStep.Return &&
        trip.Next(zoneId, third, spawn, true, 5000).Step == CampStep.Approach, $"return from foreign CE before using source crystal {zoneId}");
}
Check(CampRoute.CanSelect(true,0,0,100) && !CampRoute.CanSelect(true,0,200,100)
    && !CampRoute.CanSelect(true,10,0,100), "click active area again except pending transfer or CE");

static bool ReadyForProof(uint balance = 20_000_000, uint zone = 975, bool enabled = true, bool unlocked = true,
    bool battle = false, bool fate = false, bool ce = false, bool transfer = false)
    => ProofTrade.CanStart(zone, balance, enabled, unlocked, battle, fate, ce, transfer);
Check(!ReadyForProof(19_999_999) && ReadyForProof() && ReadyForProof(20_500_000), "exchange at or above 20 million mettle");
Check(!ReadyForProof(uint.MaxValue) && ReadyForProof(25_870_000), "reject invalid mettle above game cap");
Check(!ReadyForProof(zone: 920) && !ReadyForProof(zone: 0), "no councilor trip outside Zadnor");
Check(!ReadyForProof(enabled: false) && !ReadyForProof(unlocked: false), "exchange requires opt-in and honors unlock");
Check(!ReadyForProof(battle: true) && !ReadyForProof(fate: true) && !ReadyForProof(ce: true) && !ReadyForProof(transfer: true), "defer during combat, skirmish, CE, or transfer");
var exchange = new ProofTrade();
exchange.Start(0);
Check(!exchange.BeginTalk(1036756, 42, 100) && !exchange.BeginTalk(1036725, 0, 100), "reject quest NPC and missing actor");
Check(exchange.BeginTalk(1036725, 42, 100) && exchange.Actor == 42 && exchange.Talking, "only exchange councilor starts dialogue");
const string entryProof = "전과 인증서 교환";
const string proofNameKr = "전과 인증서";
const string promptKr = "보유 전과 21,000,000. 전과 20,000,000을 사용하여 전과 인증서 3장을 받겠습니까?";
Check(!exchange.Confirm(promptKr, proofNameKr, 21_000_000), "no approval without menu selection");
Check(exchange.Choose(["훈장 교환","전과 인증서에 관해 묻기"], entryProof)==-1 &&
    exchange.Choose([entryProof, entryProof], entryProof)==-1, "no guessing missing or ambiguous entry");
Check(exchange.Choose(["훈장 교환", "전과 인증서  교환", "취소"], entryProof)==1 &&
    exchange.Choose([entryProof],entryProof)==-1, "exact localized menu once regardless of order");
Check(!exchange.Confirm("전과 인증서 3장을 사용하여 훈장을 받겠습니까?", proofNameKr, 21_000_000) &&
    !exchange.Confirm("소지품을 교환하겠습니까?", proofNameKr, 21_000_000), "reject honor spend and unrelated confirmation");
Check(!exchange.Confirm(promptKr.Replace("3장","2장"), proofNameKr, 21_000_000) &&
    !exchange.Confirm(promptKr.Replace("20,000,000","21,000,000"),proofNameKr,21_000_000) &&
    !exchange.Confirm(promptKr,proofNameKr,20_999_999), "reject mismatched cost, quantity or changed balance");
Check(exchange.Confirm(promptKr, proofNameKr, 21_000_000) && !exchange.Confirm(promptKr,proofNameKr,21_000_000), "submit exactly once");
Check(!exchange.Observe(null) && !exchange.Observe(21_000_000) && !exchange.Observe(20_990_000) && !exchange.Observe(0),
    "no success on missing data, stale value or unrelated loss");
Check(exchange.Observe(1_000_000) && exchange.Step == ProofStep.Done, "verify exact mettle delta");
exchange.Reset();
Check(!exchange.Active && !exchange.Observe(1_000_000) && exchange.Actor == 0, "stop clears pending exchange");
exchange.Start(500);
Check(!exchange.Expired(120499) && exchange.Expired(120500) && !exchange.BeginTalk(1036725, 42, 120500), "bound the camp trip");
exchange.Start(0);
exchange.BeginTalk(1036725,42,1000);
Check(exchange.Expired(31000), "dialogue timeout");
exchange.Reset();
exchange.Start(0);
exchange.BeginTalk(1036725,42,100);
exchange.Choose([entryProof],entryProof);
Check(exchange.Confirm("전과 2천만으로 전과 인증서 3장을 교환하시겠습니까?",proofNameKr,20_000_000) &&
    exchange.Observe(0), "20 million to zero is a valid confirmed exchange");

foreach (uint zone in new[] { 920u, 975u })
{
    var fieldPoint = new Vector3(201,20,-500);
    for (int area = 1; area <= 3; ++area)
    {
        uint place = (uint)(zone == 920 ? 3535 : 3667) + (uint)area;
        Check(Sector.Current(zone,fieldPoint,place,0,0) == area, $"field sector {zone}/{area} far from crystal");
        Check(Sector.Current(zone,fieldPoint,0,place,0) == area, $"subarea sector {zone}/{area}");
        var eventId = Activities.Ids(zone,false).First(id => Sector.Fate(zone,id) == area);
        Check(Sector.Current(zone,fieldPoint,0,0,eventId) == area, $"local event fallback {zone}/{area}");
    }
    foreach (var camp in Rules.Pads(zone))
        Check(Sector.Current(zone,camp.Position,3670,0,0) == camp.Area, $"camp beats stale area {camp.Name}");
    Check(Sector.Current(zone,fieldPoint,0,0,0) == null, $"unknown location {zone}");
}
var ride = new TripMount();
MountStep Ride(long now, float distance = 20, bool enabled = true, bool mounted = false,
    bool combat = false, bool imminent = false, bool casting = false)
    => ride.Plan(distance,enabled,mounted,combat,imminent,casting,now);
Check(Ride(0,19.9f) == MountStep.Move && Ride(0) == MountStep.Try, "20m travel threshold");
Check(Ride(1,enabled:false) == MountStep.Move && Ride(1,combat:true) == MountStep.Move &&
      Ride(1,imminent:true) == MountStep.Move, "respect opt out, combat, imminent CE");
ride.Record(false,100);
Check(Ride(899) == MountStep.Wait && Ride(900) == MountStep.Try, "retry transient mount lock");
ride.Record(true,900);
Check(Ride(3800) == MountStep.Wait && Ride(3900,casting:true) == MountStep.Wait, "no movement during summon");
Check(Ride(4000,mounted:true) == MountStep.Move && Ride(5000) == MountStep.Move, "no remount loop after dismount");
ride.Reset();
for (int i = 0; i < 3; ++i) ride.Record(false,i*800);
Check(Ride(2400) == MountStep.Move, "walk after bounded retries");
ride.Reset();
Check(Ride(3000) == MountStep.Try, "fresh trip can mount");

var locked = new SkirmishLock();
Check(locked.Keep(true,true,false,0) && locked.Joined, "join locks before first enemy");
Check(locked.Keep(true,false,false,30000) && locked.Joined, "no timeout while still listed");
Check(locked.Keep(false,false,false,31000) && locked.Keep(false,false,false,45999), "brief table dropout");
Check(locked.Keep(true,true,false,46000) && !locked.Keep(true,true,true,46001) && !locked.Joined, "finish releases lock");
locked.Keep(true,true,false,47000);
locked.Keep(false,false,false,48000);
Check(!locked.Keep(false,false,false,63000), "missing for 15s permits next event");
foreach (var id in new ushort[] {1720,1728,1736})
{
    Check(Yamatsumi.Encounter(975,id) && !Yamatsumi.Encounter(920,id), $"Zadnor encounter {id} only");
    Check(Yamatsumi.Linked(id,id,0,true,false) && Yamatsumi.Linked(id,id,id,false,true), $"either tether direction {id}");
    Check(!Yamatsumi.Linked(id,id,1738,true,true) && !Yamatsumi.Linked(id,id,id,false,false), $"no cross-event or unrelated link {id}");
}
Check(Yamatsumi.Koja(10239) && !Yamatsumi.Koja(10242) && !Yamatsumi.Encounter(975,1738), "specific Koja only");
Check(Yamatsumi.Priority(10239,true) < Yamatsumi.Priority(10182,false) &&
    Yamatsumi.Priority(10182,false) < Yamatsumi.Priority(10239,false), "Koja on tether, boss on release");
Check(InterruptPlan.Familiar(1738,10242,"바위 사역마") && !InterruptPlan.Familiar(1738,10250,"돌 사역마") &&
    !InterruptPlan.Familiar(1720,10242,"바위사역마"), "only rock familiar in When Mages Rage");
Check(InterruptPlan.Pick(true,false,true) == 7538 && InterruptPlan.Pick(false,true,true) == 7540,
    "Interject first, Low Blow only on cooldown");
Check(InterruptPlan.Pick(false,false,true) == 0 && InterruptPlan.Pick(false,true,false) == 0, "skip transient lock and unavailable stun");
var counter = new InterruptPlan();
counter.Sent(44,123,.3f,1000);
Check(!counter.Ready(44,123,1.5f,2200) && !counter.Ready(45,123,0,1100), "no double use on a single cast");
Check(counter.Ready(44,123,.1f,2800) && counter.Ready(45,123,1,2200), "new cast or caster");
var quick = new Rotation(_ => {}) { Manual = true };
quick.Field(true,0);
Check(quick.Active == Mode.Manual && quick.Commands == 1, "immediate Manual on first joined tick");
for (int t = 33; t < 30000; t += 33) quick.Field(true,t);
Check(quick.Commands == 1, "no repeated Manual on fast polls");

var forecast = new Patrols();
List<Threat> Scan(long time, float x, float z, float facing = 0, Sense kind = Sense.Sound, bool engage = true, ulong id = 1)
{
    List<Threat> result = [];
    forecast.Observe(result,id,new(x,0,z),facing,kind,1,engage,time);
    return result;
}
Scan(0,38,19);
var crossingPatrol = Scan(200,38,18);
Check(crossingPatrol.Count == 2 && !crossingPatrol[0].Intersects(zero,end,16) &&
    crossingPatrol[1].Intersects(zero,end,16), "incoming patrol recognized before current footprint crosses path");
var patrolWalk = Walk(crossingPatrol,16);
Check(patrolWalk.Moves == 1 && patrolWalk.Path.Count > 1 &&
    Travel.FirstRisk(zero,end,patrolWalk.Path,crossingPatrol,16) == null, "single safe detour around current and projected footprints");
Check(Scan(233,38,18).Count == 2, "short polling interval retains estimate");
Check(Scan(400,38,18,id:2).Count == 1 && Scan(420,70,5).Count == 1, "no forecast across spawns or teleport");
Scan(600,70,4);
Check(Scan(1300,70,3).Count == 1, "observation gap discards motion");
forecast.Reset();
Scan(0,50,9,MathF.PI-.02f,Sense.Sight);
Check(Scan(200,50,9,-MathF.PI+.02f,Sense.Sight).Count == 1, "angle wrapping does not produce a false turn");
Check(Scan(400,50,9,-2.65f,Sense.Sight).Count == 2, "turning mob keeps current and approaching cones");
Check(Scan(500,45,7,0,Sense.Magic,false).Count == 0 && Scan(500,45,7,0,Sense.Magic,true).Any(t=>t.Intersects(zero,end,16)),
    "magic detection guarded near combat without changing ordinary travel");
Check(Scan(700,45,7,0,Sense.Sight,true,id:3).Count == 1 && !Scan(750,45,7,0,Sense.Sight,true,id:3)[0].Intersects(zero,end,16),
    "clear rear lane is not treated as a full circle");
var flank = new EntryPlan();
List<Threat> lineBlocked = [new(new(68,0,0))];
Check(flank.TrySafeGoal(new(40,0,0),end,36,lineBlocked,10,out var corner) && corner != end &&
    Arrival.Horizontal(corner,end) <= 32.01f && Travel.FirstRisk(new(40,0,0),corner,[corner],lineBlocked,10) == null,
    "clear centre behind patrol selects reachable flank inside event");
Check(flank.TrySafeGoal(new(41,0,0),end,36,[new(new(68,0,28))],10,out var sameCorner) && corner == sameCorner,
    "keep safe entry instead of flipping as patrol moves away");
Check(flank.TrySafeGoal(new(41,0,0),end,36,[new(corner)],10,out var newCorner) &&
    corner != newCorner && EntryPlan.CanLand(newCorner,[new(corner)],10), "invalidated flank replanned immediately");
Check(!flank.TrySafeGoal(zero,end,15,[new(end)],16,out _), "no blind rush into fully covered skirmish");
Check(flank.TrySafeGoal(zero,end,15,[new(end)],0,out var unrestricted) && unrestricted == end,
    "zero radius still disables aggro avoidance");
Check(!EntryPlan.CanLand(new(38,0,0),crossingPatrol,16) && EntryPlan.CanLand(new(38,0,-8),crossingPatrol,16),
    "no dismount where a patrol is about to walk");
var coastNav = new FakeNav { Ready = true };
var coast = new Travel(coastNav);
coast.Go(zero,end,[],16,0);
coastNav.Pending.SetResult([end]);
coast.Go(zero,end,[],16,100);
Check(coast.CanCoast(zero,crossingPatrol,16) && !coast.CanCoast(new(22,0,0),crossingPatrol,16),
    "recheck active route through dismount");
coast.Go(new(25,0,0),end,crossingPatrol,16,130,strict:true);
Check(!coastNav.Running && coastNav.Stops == 1, "brake before entering forecast footprint during approach");
Check(Footing.Hazard(zero,[new(2,0,0),new(2,0,18)],10,p => p.Z is < 4.8f or > 5.2f) == new Vector3(2,0,5),
    "narrow hazard after waypoint detected");
Check(Footing.Hazard(zero,[new(2,0,0),new(2,0,18)],10,p => p.Z < 11) == null, "bounded hazard checks");
Check(Footing.Hazard(zero,[end],7,p=>p.X is < 1.9f or > 2.1f) == new Vector3(2,0,0), "thin hazard missed by endpoint and midpoint probes");
Check(Footing.Hazard(zero,[],7,_=>false) == zero, "current position tested while idle");
var layouts410 = new Random(944);
int reachable410 = 0, direct410 = 0, verified410 = 0;
for (int i = 0; i < 240; ++i)
{
    var layout = Enumerable.Range(0,5).Select(k => new Threat(new(60+k*10,0,layouts410.Next(-30,31)),
        k%2==0?Sense.Sight:Sense.Sound,layouts410.NextSingle()*MathF.Tau,.85f,3)).ToList();
    var landing = new EntryPlan();
    if (!landing.TrySafeGoal(new(30,0,0),end,35,layout,16,out var spot410)) continue;
    if (!EntryPlan.CanLand(spot410,layout,16) || Arrival.Horizontal(spot410,end)>31.01f) throw new Exception("invalid landing");
    ++reachable410;
    Vector3 origin410 = new(30,0,0);
    if (Travel.FirstRisk(origin410,spot410,[spot410],layout,16)==null) ++direct410;
    var mesh410 = new FakeNav { Ready = true };
    var route410 = new Travel(mesh410);
    for (int tick = 0; tick <= 10 && !mesh410.Running; tick++)
    {
        if (!route410.Go(origin410,spot410,layout,16,tick * 100,strict:true)) break;
        if (mesh410.Queries > 0) mesh410.Pending.TrySetResult([mesh410.From,mesh410.Goal]);
    }
    if (!mesh410.Running) continue;
    if (Travel.FirstRisk(origin410,spot410,mesh410.Path,layout,16) != null ||
        Arrival.Horizontal(mesh410.Path[^1],spot410) > .1f) throw new Exception("unsafe arena entry command");
    ++verified410;
}
Console.WriteLine($"Verified complete approaches: {verified410}/240");
Check(verified410 == 240, "all five-mob approaches finish within one second at 100ms polls");
var wrapPull = PullRoute.Choose(zero,new(30,0,0),1,new(30,0,0),30,[new(new(19,0,0))],12);
Check(wrapPull.Risk == 2 && wrapPull.Point.X > 30 && !Detours.Unsafe(wrapPull.Point,[new(new(19,0,0))],12),
    "use far side if neutral covers whole near half of melee ring");
Console.WriteLine($"Entry simulation: {reachable410}/240 safe destinations, {direct410} clear approaches");
Check(reachable410 >= 220 && direct410 >= 90, "mixed five-mob arena entrances retain safe landing options");

Check(Pack.All.Length == 34 && Pack.All.Sum(p => p.Markers) == 330,
    "330 IVth Legion markers grouped into 34 destinations");
var allLanes = Pack.All.GroupBy(p => (p.Zone,p.Area)).ToList();
Check(allLanes.Count == 6 && allLanes.All(g => g.Count() >= 5), "patrols for both zones, sectors 1-3");
foreach (var row411 in SummonChain.All)
{
    var pool = Pack.All.Where(p => p.Zone == row411.Zone && p.Area == row411.Area).ToArray();
    var route = new FarmCircuit();
    var origin = FarmMode.Destination(row411,0).Position;
    var visited = new HashSet<Pack>();
    Pack? last = null;
    for (int i = 0; i < pool.Length; ++i)
    {
        var here = route.Choose(row411,origin);
        if (!visited.Add(here) || !pool.Contains(here)) throw new Exception("patrol repeated early or left sector");
        if (route.Choose(row411,Vector3.Zero) != here) throw new Exception("unstable pack selection");
        origin = here.World(origin.Y);
        if (!route.Project(origin)) throw new Exception("rejecting ground position");
        route.Next();
        last = here;
    }
    Check(visited.SetEquals(pool) && route.Choose(row411,origin) != last,
        $"scan all packs then wrap without repeating {row411.Zone}/{row411.Area} {row411.Enemy}");
}
foreach (var name411 in new[]{"A","B","C","D"})
{
    var lane = Pack.All.Where(p => p.Zone == 920 && p.Lane == name411).ToArray();
    var chain411 = SummonChain.All.First(c => c.Zone == 920 && c.Area == lane[0].Area);
    var circuit411 = new FarmCircuit();
    var origin = lane[0].World(0);
    for (int i = 0; i < lane.Length; ++i)
    {
        if (circuit411.Choose(chain411,origin) != lane[i]) throw new Exception("wrong circuit order");
        circuit411.Engaged();
        circuit411.Next();
    }
    Check(circuit411.Choose(chain411,origin) == lane[0], $"productive southern circuit {name411} repeats");
}
var helldiver411 = SummonChain.All.Single(c => c.Enemy == 10163);
var tour411 = new FarmCircuit();
var spot411 = tour411.Choose(helldiver411,Rules.Pads(975)[3].Position).World(300);
Check(!tour411.Project(null) && !tour411.Project(new(float.NaN,0,0)) && !tour411.Project(spot411+new Vector3(60,0,0)),
    "unavailable, invalid and distant mesh results are never used for navigation");
tour411.Observe([spot411+new Vector3(100,0,0)],spot411);
Check(tour411.Observed == null, "ignore a stray outside the current pack");
var dense411 = spot411 + new Vector3(-35,0,0);
tour411.Observe([spot411+new Vector3(60,0,0),dense411,dense411+new Vector3(0,0,6)],spot411+new Vector3(60,0,0));
Check(tour411.Observed == dense411, "prefer actual local group over nearer isolated enemy");
Check(!tour411.Empty(true,0) && !tour411.Empty(true,5999) && tour411.Empty(true,6000), "allow six seconds for spawn data");
tour411.Found();
Check(!tour411.Empty(true,6200) && !tour411.Empty(false,14000) && !tour411.Empty(true,14001), "do not rotate during approach or combat");
tour411.Next();
Check(tour411.Observed == null && tour411.Ground == null, "clear old observations and projection between packs");
Check(FarmMode.Resolve(975,27,1,[21,27]) == helldiver411 && FarmMode.Resolve(920,27,3,[27]) == null,
    "last selected monster independent of automatic camp and territory");
Check(!FarmMode.Allows(rearGuard,false,1739,false) && !FarmMode.Allows(rearGuard,false,18,true) &&
    FarmMode.Allows(rearGuard,true,1740,false) && !FarmMode.Allows(rearGuard,true,1736,false),
    "farm only or explicit linked skirmishes, never unrelated events");
List<Offer> offers411 = [new(27,"other",false,true,5),new(18,"linked",true,false,30)];
Check(RecruitmentPlan.Choose(975,offers411,0,null,rearGuard).Id == 18 &&
    RecruitmentPlan.Choose(975,offers411,0,new HashSet<ushort>{18},rearGuard).Id == 0 &&
    RecruitmentPlan.Choose(975,offers411,0).Id == 27, "farm CE filters and auto priority independent");
Check(FarmMode.Allows(groups.Single(c => c.Enemy == 9547),true,10,true), "second CE eligible in linked mode");

// Delay only the first vnavmesh answer, as on a crowded approach.
var slowMesh = new FakeNav { Ready = true };
var quick411 = new Travel(slowMesh);
quick411.Go(zero,end,single,16,0);
var staleAnswer = slowMesh.Pending;
quick411.Go(zero,end,single,16,65);
Check(slowMesh.Queries == 1 && quick411.PlanningDetour && !quick411.AnswerReady,"allow the initial avoid query a short window");
quick411.Go(zero,end,single,16,66);
Check(slowMesh.Queries == 2 && slowMesh.Avoid == null && quick411.DetourStatus!.Contains("1/"),"slow avoid switches to terrain-checked bends at 66ms");
staleAnswer.SetResult([end]);
Check(!quick411.AnswerReady && !slowMesh.Running, "late unsafe avoid answer is ignored");
int resumedAt = 66;
while (!slowMesh.Running && resumedAt < 2000)
{
    slowMesh.Pending.TrySetResult([slowMesh.From,slowMesh.Goal]);
    if (!quick411.AnswerReady) break;
    resumedAt += 33;
    quick411.Go(zero,end,single,16,resumedAt);
}
Check(slowMesh.Moves == 1 && slowMesh.Path[^1]==end && resumedAt < 1000 &&
    Travel.FirstRisk(zero,end,slowMesh.Path,single,16) == null, $"safe single move at {resumedAt} ms with 33ms simulated leg polls");
foreach (bool newMob in new[]{false,true})
{
    var mesh = new FakeNav {Ready=true};
    var shortcut = new Travel(mesh);
    shortcut.Go(zero,end,single,16,0);
    Vector3 corner411 = new(50,0,43);
    mesh.Pending.SetResult([corner411,end]);
    shortcut.Go(zero,end,single,16,100);
    Check(mesh.Moves==0 && shortcut.DetourStatus!.Contains("확보"), "shortening a verified mesh path");
    shortcut.Go(zero,end,newMob ? [..single,new(corner411)] : single,16,250);
    Check(!shortcut.PlanningDetour && (newMob ? mesh.Moves==0 : mesh.Moves==1 && mesh.Path[0]==corner411),
        newMob ? "discard newly occupied fallback" : "use verified route after 150ms shortening limit");
}
var slowLegs = new FakeNav {Ready=true};
var limited = new Travel(slowLegs);
limited.Go(zero,end,single,16,0);
for (int i=1;i<=3;++i)
{
    slowLegs.Pending.SetResult([slowLegs.Goal]);
    limited.Go(zero,end,single,16,i*300);
}
Check(limited.PlanningDetour && slowLegs.Moves==0,"slow legs still pending before total deadline");
Check(!limited.Go(zero,end,single,16,950), "hand back control before one second");
Check(!limited.PlanningDetour && slowLegs.Moves==0,"sub-second total limit across all bends, never move along a partial path");
var oscillating = new FakeNav {Ready=true};
var stationary = new Travel(oscillating);
bool continuing = true;
for (int t=0; t<=1000 && continuing; t+=100)
    continuing = stationary.Go(zero,t%200==0 ? end : end+new Vector3(0,0,9),single,16,t);
Check(!continuing && oscillating.Moves==0 && !stationary.PlanningDetour,"moving entry point cannot keep a stationary detour alive past 1s");
var retrySide = new EntryPlan();
Check(retrySide.TrySafeGoal(zero,end,30,[new(end)],16,out var firstChoice) && retrySide.Retry() &&
    retrySide.TrySafeGoal(zero,end,30,[new(end)],16,out var nextChoice) && Arrival.Horizontal(firstChoice,nextChoice)>=5,
    "avoid selecting the same blocked staging point on approach retry");
var finished411 = new SkirmishLock();
finished411.Keep(true,true,false,0);
Check(!finished411.Keep(false,false,true,100) && !finished411.Joined && AdvancePlan.Successor(1734)==0 &&
    new Selection().Pick([new(1738,85,15,280)],1734,85,60,100)==1738, "Zadnor 1734 completion releases selection for the next live event");

// A confirmed aggro switch, not an attempted cast, advances the pack.
static Quarry Mob412(ulong id, float x, bool ours = false, bool busy = false) =>
    new(id, new(x,0,0),ours,ours || busy);
var group412 = new FarmPull();
ulong Pick412(long ms, params Quarry[] list) =>
    group412.Select(list.ToList(),zero,list.Any(q => q.Mine),false,4,22,12,ms);
Check(Pick412(0,Mob412(1,1),Mob412(2,8),Mob412(3,12),Mob412(4,16))==1 &&
    group412.Planned.SetEquals([2UL,3UL,4UL]),"plan four matching enemies on the initial approach");
Check(Pick412(300,Mob412(1,3),Mob412(2,1),Mob412(3,12))==1 && group412.Count==0,"hold unconfirmed target even if another walks closer");
Check(Pick412(500,Mob412(1,3,true),Mob412(2,8),Mob412(3,12),Mob412(4,16))==2 &&
    group412.Count==1 && group412.Gathering,"first confirmed aggro selects second enemy");
Check(Pick412(900,Mob412(1,2,true),Mob412(2,8),Mob412(3,4))==2,"hold second pending pull");
Check(Pick412(1200,Mob412(1,2,true),Mob412(2,7,true),Mob412(3,12),Mob412(4,16))==3 &&
    Pick412(2000,Mob412(1,2,true),Mob412(2,4,true),Mob412(3,8,true),Mob412(4,16))==4,"successive tags gather three then four");
Check(Pick412(3000,Mob412(1,2,true),Mob412(2,3,true),Mob412(3,4,true),Mob412(4,10,true),Mob412(5,4))==1 &&
    group412.Count==4 && group412.Settled && group412.WaitForGroup(4799) && !group412.WaitForGroup(4800),
    "four confirmed mobs stop pulling and allow followers to converge");
Check(Pick412(5000,Mob412(2,3,true),Mob412(3,4,true),Mob412(5,1)) is 2 or 3 &&
    !group412.Gathering && group412.Planned.Count==0,"no replacement pulling as pack dies");
Check(Pick412(6500,Mob412(5,2))==5 && !group412.Settled && group412.Count==0,"next group only after combat ends");
group412.Reset();
Check(Pick412(0,Mob412(7,1),Mob412(8,10),Mob412(9,30),Mob412(10,31),Mob412(11,32))==8,
    "prefer a slightly farther opener with more neighbours");
group412.Reset();
Check(Pick412(10,Mob412(1,0,true),Mob412(2,10,false,true),Mob412(3,23))==1 && group412.Looking &&
    Pick412(1510,Mob412(1,0,true),Mob412(2,10,false,true),Mob412(3,23))==1 && group412.Settled,
    "ignore busy and out-of-radius additional enemies");
group412.Reset();
Pick412(0,Mob412(1,0),Mob412(2,12));
Pick412(100,Mob412(1,0,true),Mob412(2,12));
Check(group412.Select([Mob412(1,11,true),Mob412(2,24)],new(11,0,0),true,false,4,22,12,600)==1 &&
    group412.Looking && group412.Select([Mob412(1,11,true),Mob412(2,24)],new(11,0,0),true,false,4,22,12,2100)==1 &&
    group412.Settled,"first origin never slides forward with the leader");
group412.Reset();
Pick412(100,Mob412(1,0,true),Mob412(2,12));
Check(group412.Select([Mob412(1,-14,true),Mob412(2,12)],new(10,0,0),true,false,4,22,12,200)==1 &&
    group412.Settled,"stop gathering if the live first mob falls behind");
group412.Reset();
Pick412(0,Mob412(1,0,true),Mob412(2,12));
Check(Pick412(100,Mob412(2,10,true),Mob412(3,5))==2 && group412.Settled,
    "loss of first monster never rebases an active pack");
group412.Reset();
Pick412(0,Mob412(1,0,true),Mob412(2,12));
Check(group412.Select([Mob412(1,0,true),Mob412(2,12)],zero,true,true,4,22,12,300)==1 &&
    group412.Settled,"low HP, other aggro or pending CE ends pulling");
group412.Reset();
Pick412(0,Mob412(1,0,true),Mob412(2,12));
Check(Pick412(4500,Mob412(1,0,true),Mob412(2,12))==1 && group412.Settled,"unresponsive second monster times out");
group412.Reset();
Pick412(0,Mob412(1,0,true),Mob412(2,12));
Check(Pick412(12000,Mob412(1,0,true),Mob412(2,2,true),Mob412(3,4))==1 && group412.Settled,
    "overall time cap applies even after a successful additional tag");
group412.Reset();
Check(group412.Select([Mob412(1,0,true),Mob412(2,12)],zero,true,false,1,22,12,20)==1 &&
    group412.Settled && group412.Planned.Count==0, "size one keeps single-target farming");
Check(group412.Select([Mob412(3,1)],zero,true,false,4,22,12,100)==0,"no idle pull while waiting for combat to end");
Check(FarmPull.FreeTarget(0) && FarmPull.FreeTarget(0xE0000000) && !FarmPull.FreeTarget(1234),
    "exclude another player's target even before combat flag");
Check(FarmPull.Ranged(19)==24 && FarmPull.Ranged(21)==46 && FarmPull.Ranged(32)==3624 &&
    FarmPull.Ranged(37)==16143 && FarmPull.Ranged(30)==0,"tank ranged tags, no direct cast on other jobs");
var tether412 = new PullLimit(zero,zero,22);
Check(!tether412.Allows(new(5,12,0)) && !tether412.Allows(new(23,0,0)) && tether412.Allows(new(22,0,0)),
    "reject other floors and respect exact horizontal pull radius");
var mesh412 = new FakeNav {Ready=true};
var move412 = new Travel(mesh412);
var step412 = new Vector3(15,0,0);
move412.Go(zero,step412,[],16,0,true,tether412);
mesh412.Pending.SetResult([new(4,0,25),step412]);
Check(!move412.Go(zero,step412,[],16,100,true,tether412) && mesh412.Moves==0,"reject wide mesh detour even with legal pull endpoints");
move412.Go(zero,step412,[],16,200,true,tether412);
mesh412.Pending.SetResult([step412]);
Check(move412.Go(zero,step412,[],16,300,true,tether412) && mesh412.Moves==1,"allow safe gathering route");
Check(!move412.Go(zero,step412,[],16,400,true,new(zero,new(-12,0,0),22)) && !mesh412.Running,
    "stop active navigation as leader falls behind");

// KR register state persists after the button changes to 참가 취소.
Offer row413 = new(27, "모조 밀고자 'IV군단 세미하자'", true, false, 43);
Widget cancel413 = new("참가 취소", 91, 7);
var watch413 = new RecruitmentWatch();
watch413.Observe(row413);
Check(watch413.Due(0) && watch413.OpenIfHidden(0) && !watch413.OpenIfHidden(500) && watch413.Due(100),
    "open recruitment once and inspect immediately when visible");
Check(RecruitmentPlan.Pick(Request.Register,row413,[row413],[],[new("참가 신청",90,7)]) == 90,
    "KR signup button remains actionable");
watch413.Sent(100);
Check(!watch413.OpenIfHidden(5000) && watch413.Due(400) && watch413.Read([row413],[],[cancel413]),
    "KR cancel button confirms signup during click cooldown without reopening");
int scans413 = 0;
for (int ms = 500; ms <= 43500; ms += 100)
{
    watch413.Observe(row413 with { Seconds = (uint)(43-(ms-500)/1000) });
    if (watch413.Due(ms) || watch413.OpenIfHidden(ms)) scans413++;
    if (!watch413.Status.Contains("신청 완료") || watch413.Status.Contains("버튼 확인 필요")) throw new Exception("flickering signup status");
}
Check(scans413 == 0,"43s at 100ms polls: no scan, reopening or error flicker after confirmation");
Check(RecruitmentPlan.Pick(Request.Register,row413,[row413],[],[cancel413])==0 &&
    RecruitmentPlan.Pick(Request.Enter,row413,[row413],[],[cancel413])==0 &&
    RecruitmentPlan.Pick(Request.Register,row413,[row413],[],[new("참가 신청",90,7,false)])==0,
    "never click withdrawal or disabled buttons");
Check(RecruitmentPlan.SignedUp(row413,[row413],[],[new(" 참가\n취소 ",91,7,false)]) &&
    !RecruitmentPlan.SignedUp(row413,[row413],[],[new("취소",91,7)]),
    "read disabled signup status but ignore unrelated cancel text");
Offer other413 = new(28,"다른 교전",true,false,25);
List<Offer> two413 = [row413,other413];
List<Widget> titles413 = [new(row413.Name,11,7),new(other413.Name,21,8)];
Check(RecruitmentPlan.SignedUp(row413,two413,titles413,[cancel413]) &&
    !RecruitmentPlan.SignedUp(other413,two413,titles413,[cancel413]) &&
    !RecruitmentPlan.SignedUp(row413,two413,[],[cancel413]) &&
    !RecruitmentPlan.SignedUp(row413,two413,[new(row413.Name,11,7),new(other413.Name,21,7)],[cancel413]),
    "multiple offers require an unambiguous matching row for signup status");
var open413 = row413 with {Register=false, Enter=true, Seconds=11};
watch413.Observe(open413);
Check(!watch413.Confirmed && !watch413.Due(44000) && !watch413.OpenIfHidden(44000) &&
    !watch413.Read([open413],[],[cancel413]),"warmup discards old status and waits at eleven seconds");
open413 = open413 with { Seconds=10 };
watch413.Observe(open413);
Check(watch413.Due(45000) && watch413.OpenIfHidden(45000) &&
    RecruitmentPlan.Pick(Request.Enter,open413,[open413],[],[new("입장",92,7)])==92,
    "entry at ten seconds works after registration was confirmed");
watch413.Sent(45100);
Check(!watch413.OpenIfHidden(48099) && watch413.OpenIfHidden(48100) &&
    !watch413.OpenIfHidden(48200),"retry a failed entry after 3s, no immediate reopen or flicker");
watch413.Observe(other413);
watch413.Unavailable(49000);
var msg413 = watch413.Status;
Check(watch413.Status.Contains("버튼 확인 필요") && !watch413.Due(49400) && watch413.Due(50000) && watch413.Status==msg413,
    "unrecognized button message stable across polling frames");
watch413.Read([other413],[],[cancel413]);
watch413.Observe(other413 with { Seconds=55 });
Check(!watch413.Confirmed && watch413.Due(55000), "new registration period for same event can sign up again");
watch413.Reset();
Check(!watch413.Waiting && !watch413.Due(60000),"stop clears signup state");

Vector3 center413 = new(-200,0,-580);
bool In413(bool battle, Vector3 at, int slot=2, ushort current=27, bool mounted=false) =>
    CeAdmission.Inside(975,27,slot,current,!battle,battle,mounted,at,center413,25);
Check(!In413(false,zero) && In413(false,center413),"warmup enables Auto only at verified arena");
Check(!In413(true,zero) && !In413(true,center413,-1) && !In413(true,center413,16) &&
    !In413(true,center413,2,28) && !In413(true,center413,2,27,true),
    "battle outside arena, invalid slot, mismatched event or mount cannot enable Auto");
Check(!CeAdmission.Inside(975,27,2,27,false,true,false,zero,zero,25) &&
    !CeAdmission.Inside(975,27,2,27,false,true,false,center413,new(float.NaN,0,1),25) &&
    !CeAdmission.Inside(975,27,2,27,false,true,false,zero,center413,9999),
    "missing or invalid markers and oversized ranges do not authorize field combat");
Check(In413(true,center413) && CeAdmission.Inside(920,1,0,1,false,true,false,center413,center413,0),
    "battle inside matching CE enables combat in both zones");
List<Mode> commands413 = [];
var modes413 = new Rotation(commands413.Add);
foreach (var (battle,at) in new[]{ (false,zero),(false,center413),(true,center413),(true,center413),(true,zero) })
    modes413.Set(In413(battle,at) ? Mode.Auto : Mode.Off);
Check(commands413.SequenceEqual([Mode.Auto, Mode.Off]),"one Auto after verified entry and immediate Off on exit");

// Realistic spacing: the second enemy can be outside the leash while the player is inside.
static Quarry Ranged414(ulong id, float x, bool ours=false) =>
    new(id,new(x,0,0),ours,ours,FarmPull.Range(1,true));
var gather414 = new FarmPull();
ulong Queue414(float x, long ms, params Quarry[] mobs) =>
    gather414.Select(mobs.ToList(),new(x,0,0),true,false,4,22,12,ms);
Check(Queue414(0,0,Ranged414(1,0,true),Ranged414(2,31))==2 &&
    gather414.Approach is Vector3 shot414 && Math.Abs(shot414.X-12)<.001 &&
    gather414.Limit!.Value.Allows(shot414), "31m enemy reachable with 12m walk and tank ranged attack");
Check(Queue414(12,2100,Ranged414(1,8,true),Ranged414(2,31))==2 &&
    gather414.Approach==new Vector3(12,0,0), "hold firing position while waiting for the next GCD");
Check(Queue414(12,2650,Ranged414(1,11,true),Ranged414(2,26,true),Ranged414(3,34))==3 &&
    Queue414(15,5200,Ranged414(1,14,true),Ranged414(2,17,true),Ranged414(3,30,true),Ranged414(4,38))==4 &&
    Queue414(19,7800,Ranged414(1,16,true),Ranged414(2,20,true),Ranged414(3,19,true),Ranged414(4,32,true))!=0 &&
    gather414.Count==4 && gather414.Settled,"four confirmed pulls across 38m without exceeding 22m of movement");
gather414.Reset();
Check(Queue414(0,0,Ranged414(1,0,true),Ranged414(2,42))==1 && gather414.Looking &&
    Queue414(0,1600,Ranged414(1,0,true),Ranged414(2,42))==1 && gather414.Settled,
    "no tank shot when the player would have to break leash");
Check(tether412.Approach(zero,new(2,new(30,0,0),false,false,FarmPull.Range(1,false)))==null &&
    tether412.Approach(zero,new(2,new(24,0,0),false,false,FarmPull.Range(1,false))) is { X: <22 },
    "melee approach uses hitbox reach without claiming tank range");
Check(tether412.Approach(zero,Ranged414(3,28) with {Position=new(28,10,0)})==null,"no ranged shortcut to another floor");
gather414.Reset();
Check(Queue414(0,0,Ranged414(1,0,true))==1 && gather414.Looking &&
    Queue414(0,800,Ranged414(1,0,true),Ranged414(2,26))==2 && gather414.Gathering,
    "do not settle on a single empty scan at the first aggro update");
Check(Queue414(0,900,Ranged414(2,26))==0 && gather414.PendingAggro &&
    Queue414(0,1350,Ranged414(1,1,true),Ranged414(2,26))==2 && gather414.Gathering,
    "temporary loss of enemy target does not permanently end gathering");
gather414.Skip();
Check(Queue414(0,1450,Ranged414(1,1,true),Ranged414(2,26),Ranged414(3,31))==3,
    "blocked second route selects a different reachable enemy");
Check(Queue414(0,6050,Ranged414(1,1,true),Ranged414(3,31),Ranged414(4,32))==4,
    "timed-out second cast moves to another candidate");
Check(Queue414(0,12100,Ranged414(1,1,true),Ranged414(4,32))==1 && gather414.Settled,"alternative candidates do not renew the gathering deadline");
Check(FarmPull.Ours(0xE0000000,123,false,true,true) && FarmPull.Ours(0x10000007B,123,false,false,true) &&
    FarmPull.Ours(0,123,true,false,true) && !FarmPull.Ours(222,123,false,true,true) &&
    !FarmPull.Ours(0,123,false,false,true), "use player target, resolved address or personal enmity, never a different player");
Check(FarmPull.Dismount(35,true) && !FarmPull.Dismount(35,false) && FarmPull.Dismount(10,false),
    "dismount on first aggro even after selecting a distant second target");
int reachable414=0;
var rand414 = new Random(414);
for (int i=0;i<3000;i++)
{
    var lead = new Vector3(rand414.Next(-14,15),0,rand414.Next(-14,15));
    var bound = new PullLimit(zero,lead,22);
    var candidate = Ranged414(2,0) with { Position = new(rand414.Next(-43,44),0,rand414.Next(-43,44)) };
    if (bound.Approach(zero,candidate) is not Vector3 point) continue;
    if (!bound.Allows(point) || Arrival.Horizontal(point,candidate.Position)>candidate.Reach+.001)
        throw new Exception("invalid firing point");
    reachable414++;
}
Check(reachable414 > 1000,$"3000 seeded tank approaches, {reachable414} firing points in both leash circles and attack range");

gather414.Reset();
Check(Queue414(-23,0,Ranged414(1,0,true),Ranged414(2,26))==1 && !gather414.Settled &&
    Queue414(-15,850,Ranged414(1,-3,true),Ranged414(2,26))==2 && gather414.Gathering,
    "a large opener's hitbox does not prematurely close gathering before the first approach");
var positions414 = new Vector3[] {
    new(19.7f,0,16.8f),new(19.7f,0,17f),new(19.9f,0,17.2f),new(20.2f,0,17.2f),
    new(20.9f,0,17f),new(21.2f,0,16.8f),new(21.3f,0,16.5f),new(21f,0,16.3f),
    new(20.5f,0,15.7f),new(20.1f,0,15.6f),new(20f,0,15.8f),new(19.6f,0,15.9f)
}.Select(p=>p*2048/41).ToArray();
int before414=0,after414=0;
foreach(var origin414 in positions414)
{
    var zone414 = new PullLimit(origin414,origin414,22);
    foreach(var target414 in positions414.Where(p=>p!=origin414))
    {
        if(zone414.Allows(target414)) before414++;
        if(zone414.Approach(origin414,new(2,target414,false,false,19))!=null) after414++;
    }
}
Check(after414>before414,$"Zadnor pack spacing only, same 22m radius: {before414} centre pairs vs {after414} possible shot pairs before terrain and species checks");

Check(Selection.Remaining(0,1000,600,1050)==550 && Selection.Remaining(0,1000,600,1610)==0 &&
    Selection.Remaining(0,0,0,1050)==-1 && Selection.Remaining(23,1000,600,1050)==23,
    "distinguish missing, valid short and expired skirmish timers");
config.Defer(1738,1000);
Check(config.Pick([new(1738,4,90,20)],1738,85,60,1050)==1738,"actual arrival bypasses a stale movement retry");
config.Reset();
Check(!config.Deferred(1738,1100),"session restart clears failed approaches");
Vector3 Place415(float x,float y) => new((x-21.5f)*2048/41,300,(y-21.5f)*2048/41);
var slope415 = Place415(17.2f,13.6f);
var dest415 = Place415(20.3f,16.5f);
List<Threat> harpies415 = [new(Place415(18.2f,15)),new(Place415(17.2f,15)),new(Place415(16.5f,14.3f)),
    new(Place415(17,13.1f)),new(Place415(17.3f,12.9f)),new(Place415(18.4f,13.8f)),new(Place415(18.4f,14.4f))];
Check(Detours.Step(slope415,dest415,harpies415,16,0,p=>p) is Vector3 hop415 &&
    Arrival.Horizontal(hop415,dest415) < Arrival.Horizontal(slope415,dest415) &&
    Travel.FirstRisk(slope415,hop415,[hop415],harpies415,16)==null,
    "Zadnor 3 seven harpy marker simulation: safe progress toward When Mages Rage");
var studentDest415 = Place415(14.5f,10.4f);
Check(Detours.Step(slope415,studentDest415,harpies415,16,0,p=>p) is Vector3 back415 &&
    Arrival.Horizontal(back415,studentDest415)<Arrival.Horizontal(slope415,studentDest415) &&
    Travel.FirstRisk(slope415,back415,[back415],harpies415,16)==null,
    "Zadnor 3 seven harpy marker simulation: safe progress back toward The Student Becalms the Master");
Check(Detours.Step(slope415,dest415,harpies415,16,0,p=>null)==null &&
    Detours.Step(slope415,dest415,harpies415,16,0,p=>new Vector3(float.NaN,0,0))==null &&
    Detours.Step(slope415,dest415,harpies415,16,0,p=>p+Vector3.UnitY*15)==null,
    "do not use missing, malformed or wrong-floor recovery points");
Check(Detours.Step(zero,end,[new(new(5,0,0))],16,0,p=>p)==null,
    "no short approach through a blocked forward arc");

var saved416 = FarmSpot.At(new Vector3(25,0,0));
Check(saved416.Contains(new(75,8,0),FarmSpot.DefaultSearch) && !saved416.Contains(new(75.1f,0,0),FarmSpot.DefaultSearch),
    "50m horizontal scan around fixed spot, including edge");
Check(!saved416.Contains(new(36,0,0),10) && saved416.Contains(new(125,0,0),100) &&
    !saved416.Contains(new(125.1f,0,0),100), "custom scan boundaries 10m and 100m");
Check(!FarmPull.LowHp(80,100,80) && FarmPull.LowHp(79,100,80) &&
    FarmPull.LowHp(99,100,100) && !FarmPull.LowHp(1,100,0), "HP stops extra pulls below threshold, including 0 and 100 settings");
var gather416 = new FarmPull();
ulong Next416(int n, float x, long ms, int goal = 5, int seconds = 15)
{
    var units = Enumerable.Range(1,n).Select(i=>Ranged414((ulong)i,x,true)).ToList();
    units.Add(Ranged414((ulong)n+1,48));
    return gather416.Select(units,new(x,0,0),true,false,goal,30,seconds,ms);
}
Check(Next416(1,0,0)==2 && gather416.Approach is Vector3 walk416 &&
    Math.Abs(walk416.X-29)<.001 && gather416.Limit!.Value.Allows(walk416) &&
    !gather416.Limit!.Value.Allows(new(31,0,0)), "48m tank target with 29m movement and 30m leash");
Check(Next416(2,29,3400)==3 && Next416(3,29,6200)==4 && Next416(4,29,9000)==5 &&
    Next416(5,29,11800)<=5 && gather416.Count==5 && gather416.Settled && gather416.Reason=="목표 달성",
    "five tagged enemies stop gathering even with a sixth nearby");
gather416.Reset();
Next416(1,0,0);
Check(Next416(2,29,14999)==3 && Next416(3,29,15000)<=3 && gather416.Reason=="시간 제한",
    "15s gather limit from first confirmed aggro");
gather416.Reset();
Check(Next416(8,0,0,20,60)==9 && Next416(9,29,21000,20,60)==10 &&
    Next416(10,29,60000,20,60)<=10 && gather416.Reason=="시간 제한", "20-enemy and 60s sliders work beyond previous runtime limits");
gather416.Reset();
Check(Next416(1,0,0,1)==1 && gather416.Settled,"one target still disables group pulls");
foreach (var cadence in new[]{16,33,50,100})
{
    var fake417 = new FakeNav { Ready=true };
    var trip417 = new Travel(fake417);
    int ms417 = 0;
    while (trip417.Go(zero,end,single,16,ms417) && ms417 < 1500) ms417 += cadence;
    var abandoned417 = fake417.Pending;
    abandoned417.TrySetResult([end]);
    Check(ms417<=1000 && !trip417.PlanningDetour && !trip417.AnswerReady &&
        fake417.Moves==0 && fake417.Queries>=3 && trip417.DetourStatus==null,
        $"hung avoid, both sides and retry ended in {ms417} ms at {cadence} ms cadence, late reply ignored");
}
var plain417 = new FakeNav {Ready=true};
var plainTrip417 = new Travel(plain417);
plainTrip417.Go(zero,end,[],16,0);
Check(plainTrip417.Go(zero,end,[],16,1100) && plain417.Queries==1 && !plainTrip417.DetourDue(1100),
    "ordinary unobstructed ground query keeps existing timeout");
var oldQuery417 = plain417.Pending;
plainTrip417.Go(zero,end,single,16,1200);
oldQuery417.SetResult([end]);
Check(plain417.Queries==2 && plain417.Avoid.HasValue && !plainTrip417.AnswerReady &&
    !plainTrip417.DetourDue(1265) && plainTrip417.DetourDue(1266),
    "new mob promotes a slow ground query to timed avoidance and wakes framework polling");
Check(!plainTrip417.Go(zero,end,single,16,2150) && plain417.Moves==0,
    "new obstruction cannot inherit the long ground wait");
var short417 = new FakeNav {Ready=true};
var hop417 = new Travel(short417);
hop417.Go(zero,end,[],16,0,shortDetour:true);
Check(!hop417.Go(zero,end,[],16,950,shortDetour:true) && short417.Queries==1,
    "short diagonal recovery does not wait 5.5 seconds");
var retry417 = new FakeNav {Ready=true};
var whole417 = new Travel(retry417);
whole417.Go(zero,end,single,16,0);
whole417.Go(zero,end,single,16,200);
whole417.Go(zero,end,single,16,400);
whole417.Go(zero,end,single,16,600);
whole417.Go(zero,end,single,16,700);
Check(retry417.Queries==4 && !whole417.Go(zero,end,single,16,950) && retry417.Moves==0,
    "a retry after checking both directions inherits the original deadline");
foreach (bool blocked417 in new[]{false,true})
{
    var route417 = new FakeNav {Ready=true};
    var trip417 = new Travel(route417);
    var via417 = new Vector3(50,0,43);
    trip417.Go(zero,end,single,16,0);
    route417.Pending.SetResult([via417,end]);
    trip417.Go(zero,end,single,16,850);
    bool result417 = trip417.Go(zero,end,blocked417 ? [..single,new(via417)] : single,16,950);
    Check(!trip417.PlanningDetour && (blocked417 ? !result417 && route417.Moves==0 :
        result417 && route417.Moves==1 && route417.Path[0]==via417),
        blocked417 ? "do not walk a fallback occupied at expiry" : "send checked full route at expiry without waiting for shortcut");
}
var waiting417 = new RecruitmentWatch();
var active417 = new Requests();
var idle417 = open413 with { Seconds=62, InSkirmish=false };
var field417 = idle417 with { InSkirmish=true };
Request Act417(Offer row,long at) => active417.Decide(975,1,row.Id,row.Register,row.Enter,row.Seconds,at,row.InSkirmish);
Check(!CeAdmission.Fighting(0,1738,false,null) && !CeAdmission.Fighting(0,0,false,null) &&
    !CeAdmission.Fighting(1738,1738,true,false), "travelling, idle, or completed skirmish with stale ID allows immediate admission");
Check(CeAdmission.Fighting(1738,0,false,true) && CeAdmission.Fighting(1738,1738,true,null),
    "live local FATE even before target selection, or joined event during missing row, waits until 10s");
waiting417.Observe(row413);
Check(waiting417.Read([row413],[],[cancel413]), "signup confirmed before the early-entry sequence");
waiting417.Observe(field417);
Check(!waiting417.Due(500) && Act417(field417,500)==Request.None && waiting417.Status.Contains("돌발 참여 중"),
    "field skirmish in progress continues during warmup");
waiting417.Observe(idle417);
Check(waiting417.Due(600) && waiting417.OpenIfHidden(600) && Act417(idle417,600)==Request.Enter &&
    RecruitmentPlan.Pick(Request.Enter,idle417,[idle417],[],[new("입장",410,9)])==410,
    "skirmish finished at 62s opens window and enters immediately on same offer");
Check(RecruitmentPlan.Choose(975,[other413,idle417],other413.Id)==idle417 &&
    RecruitmentPlan.Choose(975,[other413,idle417],other413.Id,new HashSet<ushort>{27})==other413,
    "early admission wins over another signup, excluded CE stays excluded");
Check(Act417(field417 with {Seconds=11},700)==Request.None && Act417(field417 with {Seconds=10},800)==Request.Enter &&
    Act417(field417 with {Seconds=1},900)==Request.Enter && Act417(field417 with {Seconds=0},950)==Request.None,
    "active field event uses 10 through 1 second window only");
Check(CeAdmission.Seconds(36,10)==10 && CeAdmission.Seconds(9,11)==9 && CeAdmission.Seconds(0,8)==8 &&
    CeAdmission.Seconds(11,0)==11 && CeAdmission.Seconds(32,2000)==32,
    "stale window counter cannot hide last ten seconds of CE warmup");
Check(Act417(row413 with { InSkirmish=false, Seconds=10 },1000)==Request.Register &&
    Act417(idle417 with {Enter=false},1000)==Request.None,
    "no early entry during registration or underway");
Check(RecruitmentPlan.Pick(Request.Enter,idle417,[idle417],[],[new("전장 이동",99,8,false)])==0 &&
    RecruitmentPlan.Pick(Request.Enter,idle417,[idle417],[],[new("전장 이동",99,8),cancel413])==99 &&
    Requests.Matches(idle417.Name+"에 출격하시겠습니까?",idle417.Name,Request.Enter) &&
    !Requests.Matches(idle417.Name+" 참전을 취소하시겠습니까?",idle417.Name,Request.Enter),
    "KR deploy and confirmation only for enabled matching actions, never cancel");
active417.Sent(idle417.Id,Request.Enter,1000);
Check(Act417(idle417,3999)==Request.None && Act417(idle417,4000)==Request.Enter,
    "no duplicate entry while waiting for transfer, failed entry can retry");
Check(CeAdmission.AtArena(975,27,2,27,false,center413,center413,25) &&
    !CeAdmission.AtArena(975,27,2,27,false,zero,center413,25) &&
    !CeAdmission.AtArena(975,27,2,28,false,center413,center413,25) && In413(false,center413),
    "warmup arrival stops entry clicks and enables Auto");
var watch500 = new RouteWatch();
bool cycles500=false;
for(int i=0;i<7;i++) cycles500 |= watch500.Loop(new(0,0,i%2==0?0:3),end,i*220);
Check(cycles500,"repeated lateral reversals detected despite more than 1.5m displacement per tick");
watch500.Reset();
Check(Enumerable.Range(0,30).All(i=>!watch500.Loop(new(i*2,0,i%2==0?0:2),end,i*200)),
    "steering corrections with genuine progress do not trigger recovery");
watch500.Reset();
Check(Enumerable.Range(0,25).All(i=>!watch500.Loop(zero,end,i*200)),"stationary pause is not a loop");
watch500.Reset();
Check(Enumerable.Range(0,8).All(i=>!watch500.Loop(new(0,0,i%2==0?0:3),i%2==0?end:-end,i*220)),
    "new goals reset direction history");
var mesh500 = new FakeNav {Ready=true};
var travel500 = new Travel(mesh500);
var hints500 = new List<string>();
travel500.Notice=(s,_)=>hints500.Add(s);
travel500.Go(zero,end,[],16,0);
mesh500.Pending.SetResult([new(12,0,12),end]);
travel500.Go(zero,end,[],16,50);
bool moving500=true;
for(int i=0;i<9 && moving500;i++)
    moving500=travel500.Go(new(0,0,i%2==0?0:3),end,[],16,100+i*220);
Check(!moving500 && mesh500.Stops==1 && travel500.Recoveries==1 && hints500.Any(s=>s.Contains("왕복")),
    "loop stops stale movement and hands control to another entrance");
Check(travel500.PreferredSide(zero,end,1800,0)==1 && travel500.PreferredSide(zero,end,10000,0)==0,
    "temporarily prefer opposite side of failed approach");
forecast.Reset();
Scan(0,40,23,engage:false); Scan(200,40,22,engage:false);
var ahead500=Scan(400,40,21,engage:false);
Check(ahead500.Count==3 && Travel.FirstRisk(zero,end,[end],ahead500,16)!=null,
    "continued patrol motion predicts an approaching obstacle before short forecast crosses");
var preview500 = new RoutePreview();
var path500 = new FakeNav{Ready=true};
Check(!preview500.Ready(path500,zero,[(1,end)],0) && preview500.Ready(path500,zero,[(1,end)],150) && path500.Queries==1,
    "slow previews fall back without a second query or blocking wait");
path500.Pending.SetResult([new(10,0,10),end]);
Check(preview500.Path(1,zero,end,200) is { } valid500 && RoutePreview.Length(zero,valid500)>100 &&
    preview500.Path(1,new(4,0,0),end,200)==null && preview500.Path(1,zero,end,701)==null &&
    preview500.Path(1,zero,end,2600,4000)!=null,"mesh distance, stale route and mount-time origin checks");
preview500.Reset();
preview500.Ready(path500,zero,[(2,end)],800);
path500.Pending.SetResult([]);
Check(preview500.NoPath(2) && preview500.Path(2,zero,end,850)==null,"empty path is penalized and cannot be reused");
var cache500 = new Travel(path500);
cache500.Cache(zero,end,[end],900);
Check(cache500.Go(zero,end,[],16,950) && path500.Moves==1 && path500.Queries==2,"recent verified preview reused without another query");
cache500.Stop();
cache500.Cache(zero,end,[end],1000);
cache500.Go(zero,end,single,16,1100);
Check(path500.Moves==1 && path500.Queries==3 && path500.Avoid!=null,"mob on cached route forces fresh detour");
cache500.Stop();
var pace500 = new Pace();
var score500 = new Candidate(1738,200,68,200);
for(int i=0;i<=3;i++) pace500.Observe(1738,38+10*i,i*1000);
Check(pace500.Cost(score500,0,0,false,3000)>300 && pace500.Cost(score500,0,0,false,9000)==0,
    "rapid completion before ETA penalized only while the progress sample is fresh");
Check(pace500.Cost(score500,3,0,true,9000)<0 && pace500.Cost(score500,0,2,false,9000)>0,
    "crowd, linked skirmish and threat adjustments");
Check(new Selection().Pick([score500 with { Adjustment=400 },new(1741,220,68,200)],0,85,60,1)==1741 &&
    new Selection().Pick([score500 with { Adjustment=400 }],0,85,60,1)==1738,"late arrival is a preference, never a hidden exclusion");
var routes500 = new FarmSites();
var left500=FarmSpot.At(zero); var right500=FarmSpot.At(end); right500.TargetCount=7;
List<FarmSpot> sites500=[left500,right500];
Check(left500.Goal(5)==5 && right500.Goal(5)==7,"per-location group size or global default");
Check(routes500.Choose(sites500,zero,[zero,end,end+Vector3.UnitZ],30,0)==1 &&
    routes500.Choose(sites500,zero,[zero],30,100)==1,"prefer denser free spawns, no switching mid-trip");
Check(!routes500.Empty(true,true,100) && !routes500.Empty(true,true,2599) && routes500.Empty(true,true,2600),
    "require persistent occupation before switching");
routes500.Leave(end,2600);
Check(routes500.Choose(sites500,end,[end,end],30,2700)==0,"a depleted location rests for 25s");
routes500.Leave(zero,9200);
Check(routes500.Choose(sites500,zero,[],30,9400)==1,"prefer least recently visited when all locations are resting");
routes500.Reset();
Check(!routes500.Empty(true,false,0) && !routes500.Empty(true,false,5999) && routes500.Empty(true,false,6000),
    "empty sites still wait six seconds");
var rally500 = new Rally();
List<Quarry> pack500 = [Ranged414(1,3,true),Ranged414(2,10,true),Ranged414(3,13,true),Ranged414(4,-20)];
var leash500 = new PullLimit(zero,new(3,0,0),30);
var groupPoint500 = rally500.Choose(zero,pack500,leash500,[],16,0,p=>p,_=>true);
Check(groupPoint500 is Vector3 gp500 && gp500.X>2 && gp500.X<9 && leash500.Allows(gp500),
    "one short gathering point follows own pack, excludes unclaimed mob");
Check(rally500.Choose(Vector3.UnitX,pack500,leash500,[],16,300,p=>p,_=>true)==groupPoint500,
    "hold rally point while pack moves");
Check(rally500.Choose(Vector3.UnitX,pack500,leash500,[new(groupPoint500!.Value)],16,400,p=>p,_=>true)==null &&
    rally500.Choose(Vector3.UnitX,pack500,leash500,[],16,500,p=>p,_=>true)==null,
    "new threat cancels rally permanently for this group");
rally500.Reset();
Check(rally500.Choose(zero,pack500,leash500,[],16,0,p=>p,_=>false)==null,
    "no rally through boss hints");
rally500.Reset();
Check(rally500.Choose(zero,pack500,leash500,[],16,0,p=>p+Vector3.UnitY*15,_=>true)==null,"reject another floor");
rally500.Reset();
Check(rally500.Choose(zero,[Ranged414(1,2,true),Ranged414(2,4,true)],leash500,[],16,0,p=>p,_=>true)==null,
    "already grouped pack does not cause another move");
rally500.Reset();
Check(rally500.Choose(zero,pack500,leash500,[],16,0,p=>p,_=>true)!=null &&
    rally500.Choose(zero,pack500,leash500,[],16,2200,p=>p,_=>true)==null,"bounded rally even if no progress");
var log500=new ActionsLog();
for(int i=60;i>0;i--) log500.Add("교전",$"시험 · 신청 완료 · {i}초",60000-i*1000);
Check(log500.Lines.Count()==1,"CE countdown updates do not flood journal");
for(int i=0;i<100;i++) log500.Add("경로",$"경로 {i}",60001+i);
Check(log500.Lines.Count()==60 && log500.Lines.First().EndsWith("경로 99"),"journal is bounded and newest first");
log500.Clear(); Check(!log500.Lines.Any(),"clear journal");
var inspection500=new RecruitmentWatch(); inspection500.Observe(idle417);
inspection500.Unavailable(200,"입장 버튼 비활성"); inspection500.Observe(idle417 with {Seconds=61});
Check(inspection500.Status.Contains("입장 버튼 비활성") && !inspection500.Due(300),"CE failure reason stays visible between retries");
forecast.Reset();
Scan(0,40,23,engage:false); Scan(200,40,22,engage:false);
Check(Scan(200,40,22,engage:false).Count==2,"route scoring and movement in one tick cannot manufacture a steady forecast");
var group500=new FarmPull();
group500.Select([Ranged414(1,0,true),Ranged414(2,14,true)],zero,true,false,2,30,15,0);
Check(group500.RallyBounds([Ranged414(1,0,true),Ranged414(2,14,true)],30) is { } ready500 &&
    !ready500.Allows(new(31,0,0)) && group500.RallyBounds([Ranged414(2,14,true)],30)==null,
    "rally requires the original leader and preserves the leash after the pull settles");
var crowd500=new FarmCircuit();
var zone500=Pack.All.Where(p=>p.Zone==975 && p.Area==3).ToArray();
var busy500=zone500.First().World(300);
var other500=zone500.OrderByDescending(p=>Arrival.Horizontal(p.World(300),busy500)).First();
var dense500=other500.World(300);
Check(crowd500.Choose(helldiver411,busy500,[busy500,dense500,dense500+Vector3.UnitZ],1000,30)==other500,
    "unclaimed live group outweighs closer isolated marker on first patrol");
crowd500.Next(2000);
Check(crowd500.Choose(helldiver411,busy500,[dense500,dense500+Vector3.UnitZ],3000,30)!=other500,
    "patrol avoids immediate return to depleted group");
// Korean finder with the Dalriada already underway and a CE below it.
Offer belias502 = new(26,"모조 마인 'IV군단 벨리아스'",false,true,84,false);
Offer raid502 = new(32,"기함 달리아다 공략전",false,false,1458,false);
List<Offer> offers502 = [raid502,belias502];
List<Widget> rows502 = [new(raid502.Name,1,7,Y:121),new("모조 마인 ‘Ⅳ군단 벨리아스’",2,7,Y:244)];
List<Widget> click502 = [new("전투 중",3,7,false,202),new("전투 입장",4,7,true,325)];
nint Button502() => RecruitmentPlan.Pick(Request.Enter,belias502,offers502,rows502,click502);
Check(RecruitmentPlan.Choose(975,offers502,0)==belias502 && belias502.Ready && Button502()==4,
    "KR Belias at 84s, below a raid in progress, shared UI parent");
offers502.Reverse();
Check(Button502()==4 && RecruitmentPlan.Pick(Request.Enter,belias502,[belias502],[],[new("전투\n 입장",4,1)])==4,
    "layout independent of data order, wrapped Korean button");
click502.Add(new("전투 입장",5,7,true,201));
Check(Button502()==4,"ignore unrelated entry button above Belias");
click502[1]=click502[1] with {Enabled=false};
Check(Button502()==0,"disabled own button cannot redirect to another engagement");
click502[1]=click502[1] with {Enabled=true};
click502.Add(new("전투 입장",6,7,true,324));
Check(Button502()==0,"ambiguous buttons in same entry refused");
click502.RemoveAt(3);
rows502.RemoveAt(0);
Check(Button502()==0,"no guessing from a missing title");
string prompt502="'모조 마인 'IV군단 벨리아스'' 전투에 입장하시겠습니\n까?";
Check(Requests.Matches(prompt502,belias502.Name,Request.Enter) &&
    Requests.EntryPrompt(prompt502,"모조 마인 ‘Ⅳ군단 벨리아스’"), "confirm KR entry, including wrapped or already-open exact prompt");
Check(!Requests.EntryPrompt(prompt502,raid502.Name) && !Requests.EntryPrompt(prompt502,"벨리아스") &&
    !Requests.Matches(prompt502,"벨리아스",Request.Enter) && !Requests.EntryPrompt(prompt502.Replace("입장","참가 취소"),belias502.Name),
    "reject wrong event, partial names and cancellations");
Check(!CeAdmission.Inside(975,26,2,26,false,false,false,center413,center413,25) &&
    !In413(false,center413,2,28) && !In413(false,center413,2,27,true),
    "registration, wrong slot and mounted warmup never start Auto");
Check(EngagementTarget.Eligible(26,0x31C8,0,12,25,false,false) &&
    !EngagementTarget.Eligible(26,0x31C7,0,2,25,true,true) && !EngagementTarget.Eligible(26,0x31C8,0,40,25,true,true) &&
    !EngagementTarget.Eligible(26,0x31C8,1738,12,25,true,true),"select Belias in arena, reject field enemies and other bosses");
Check(!EngagementTarget.Eligible(27,17,0,10,25,false,true) && !EngagementTarget.Eligible(27,17,0,10,25,true,false) &&
    EngagementTarget.Eligible(27,17,0,10,25,true,true),"wave target requires combat and enmity");
List<string> ai502 = [];
var manager502 = new EngagementAi(c=>{ai502.Add(c);return true;});
for(int i=0;i<200;i++) manager502.Update(In413(i>99, i<25 || i>175 ? zero : center413),i*100);
Check(ai502.SequenceEqual(["/bmrai on","/bmrai off"]),"one AI start after arrival, no toggle at pull, one stop after exit");
int fails502=0;
var retry502 = new EngagementAi(_=>++fails502>1);
Check(!retry502.Update(true,100) && !retry502.Update(true,3099) && retry502.Update(true,3100) && fails502==2,
    "failed AI request backs off before retry");
Check(CampRoute.StartPointPrompt(975,"자트노르 고원\n시작 지점으로 돌아가시겠습니까?") &&
    CampRoute.StartPointPrompt(920,"보즈야 남부전선 시작 지점으로 돌아가시겠습니까?") &&
    !CampRoute.StartPointPrompt(975,"보즈야 남부전선 시작 지점으로 돌아가시겠습니까?") &&
    !CampRoute.StartPointPrompt(975,"임무를 포기하고 시작 지점으로 돌아가시겠습니까?"),"only exact current zone return prompts");
Check(CampRoute.AwayAfterCe(975,26,3) && !CampRoute.AwayAfterCe(975,27,3) &&
    !CampRoute.AwayAfterCe(975,18,3) && !CampRoute.AwayAfterCe(975,32,3) &&
    !CampRoute.AwayAfterCe(975,26,2) && CampRoute.AwayAfterCe(920,1,2),"return only from a different sector");

var route502 = new CampRoute();
var base502 = Rules.Pads(975)[0];
var camp502 = Rules.Pads(975)[3];
Check(route502.Next(975,camp502,Rules.Pads(975)[2].Position,CampRoute.AwayAfterCe(975,26,3),10).Step==CampStep.Return &&
    route502.Next(975,camp502,base502.Position+Vector3.UnitX*3,false,2000).Step==CampStep.Settle &&
    route502.Next(975,camp502,base502.Position+Vector3.UnitX*3,false,2500).Step==CampStep.Transfer &&
    route502.Next(975,camp502,camp502.Position,false,5000).Step==CampStep.Arrived,
    "Belias in sector 2 returns via the starting point to selected sector 3");
var watch600 = new FakeNav {Ready=true};
var trip600 = new Travel(watch600);
var alerts600 = new List<string>();
trip600.Notice = (msg,t) => alerts600.Add(msg);
for (int ms=0; ms<=4100; ms+=100)
{
    bool go600=trip600.Go(zero,end,[],12,ms);
    watch600.Pending.TrySetResult([watch600.Goal]);
    if (ms==600) Check(alerts600.Contains("이동 진행 확인 중") && watch600.Queries==1,"0.5s pause observes without restarting");
    if (ms==1100) Check(watch600.Queries==2 && trip600.Recoveries==1,"1s stall requests fresh mesh path");
    if (ms==2100) Check(watch600.Queries==3 && trip600.Recoveries==2 && Math.Abs(watch600.Goal.Z)>2,
        "2s stall tries a mesh-checked lateral waypoint");
    Check600(go600, ms);
}
void Check600(bool ok600, int ms600)
{
    if (!ok600 && ms600<4100) throw new Exception("early recovery timeout");
    if (ms600==4100) Check(!ok600 && !watch600.Running && trip600.Recoveries==2,
        "4s hard stop is measured from last progress, not last steering command");
}
var inactive600 = new FakeNav{Ready=true};
var deliberate600 = new Travel(inactive600){PauseRecovery=true};
for(int t=0;t<8000;t+=100)
{
    deliberate600.Go(zero,end,[],16,t);
    inactive600.Pending.TrySetResult([end]);
}
Check(deliberate600.Recoveries==0 && inactive600.Queries==1,"combat or casting does not trigger stationary recovery");
var hand600 = new FakeNav {Ready=true};
var swap600 = new Travel(hand600);
swap600.Go(zero,end,[],12,0); hand600.Pending.SetResult([end]); swap600.Go(zero,end,[],12,100);
var goal600 = end + Vector3.UnitZ * 15;
swap600.Go(zero,goal600,[],12,400);
hand600.Pending.SetResult([zero,new(2,0,0),new(10,0,0),goal600]);
swap600.Go(new(5,0,0),goal600,[],12,850);
Check(hand600.Path.First().X==10 && hand600.Stops==0 && hand600.Moves==2,
    "rolling handoff at 5m skips passed 0m and 2m points without braking");
var corner600 = new FakeNav {Ready=true};
var keep600 = new Travel(corner600);
keep600.Go(zero,end,[],0,0);
corner600.Pending.SetResult([zero,new(2,0,5),new(6,0,5),end]);
keep600.Go(zero,end,[],0,100);
Check(corner600.Path.First()==new Vector3(2,0,5),"keep necessary mesh corners");
var early600 = new FakeNav{Ready=true};
var earlyTrip600 = new Travel(early600);
earlyTrip600.Go(zero,end,[],10,0); early600.Pending.SetResult([end]); earlyTrip600.Go(zero,end,[],10,100);
earlyTrip600.Go(Vector3.UnitX,end,[new(new(31,0,0))],10,150);
Check(early600.Running && early600.Queries==2 && early600.Stops==0 && early600.Avoid.HasValue,
    "patrol in lookahead triggers early avoid while safe prefix is still running");
earlyTrip600.Go(new(16,0,0),end,[new(new(31,0,0))],10,200);
Check(!early600.Running && early600.Stops==1,"brake if the prefix is no longer safe");
var trail600 = new Trail();
var walked600 = new Vector3(7,0,4);
trail600.Observe(zero,0); trail600.Observe(walked600,900);
Check(trail600.Waypoint(zero,end,[],10,1000,p=>p,-1)==walked600,"recovery prefers locally traversed ground");
Check(trail600.Waypoint(zero,end,[new(walked600)],4,2000,p=>p,-1)!=walked600 &&
    trail600.Waypoint(zero,end,[],10,2000,p=>p+Vector3.UnitY*10,1)==null,
    "learned path cannot override threats or floor validation");
trail600.Reject(zero,end,100);
Check(trail600.FailedHere(zero,end,5000) && !trail600.FailedHere(zero,end,91000) &&
    !trail600.FailedHere(zero+Vector3.UnitY*12,end,5000),"local failed approaches age out and do not cross floors");
trail600.Reset();
Check(!trail600.FailedHere(zero,end,5000) && trail600.Waypoint(zero,end,[],10,5000,p=>p,-1)!=walked600,
    "no movement history leaks across runs");
var approach600 = new Landing();
List<EntryEnemy> wave600 = [new(1,new(91,0,0),1),new(2,new(95,0,12),2),
    new(3,new(96,0,12),1),new(4,new(96,0,13),1),new(5,new(96,0,14),1)];
var point600 = approach600.Pick(zero,end,30,wave600,[],12,0);
Check(point600.HasValue && point600.Value.Z>8 && Arrival.Horizontal(point600.Value,end)<=27,
    "entry favors a nearby cluster over an isolated enemy and stays inside");
Check(approach600.Pick(Vector3.UnitX,end,30,wave600,[],12,400)==point600,
    "minor target motion does not trigger steering churn");
var alternate600=approach600.Pick(zero,end,30,wave600,[new(point600!.Value)],6,450);
Check(alternate600.HasValue && alternate600.Value.Z==0,"new neutral threat immediately overrides previous landing");
Check(approach600.Pick(zero,end,30,[],[],12,500)==null &&
    approach600.Pick(zero,end,30,[new(7,new(50,0,0),1)],[],12,550)==null,"empty or unrelated wave falls back to field entry");
forecast.Reset();
Scan(0,40,23); Scan(200,40,22);
var near600=Scan(400,40,21);
Check(near600.Count==3 && near600[^1].Position.Z<near600[1].Position.Z,
    "stable patrol forecast extends through final approach");
var look600 = new FarmPull();
var group600 = new List<Quarry>{Mob412(1,0,true),Mob412(2,-5),Mob412(3,7),Mob412(4,10)};
Check(look600.Select(group600,zero,true,false,3,25,15,0)==3 && look600.NextLeg is { Id:4 } &&
    look600.Planned.SetEquals([3UL,4UL]),"two-tag lookahead avoids doubling back to an isolated second enemy");
Check(look600.Select(group600,zero,true,true,3,25,15,200)==1 && look600.NextLeg==null,
    "low HP or other risk immediately drops the next planned tag");
var bias600 = Detours.Find(zero,end,new(50,0,0),[new(new(50,0,0))],12,preferred:-1);
Check(bias600!=null && bias600[0].Z<0 && Travel.FirstRisk(zero,end,bias600,[new(new(50,0,0))],12)==null,
    "matching safe passing side wins near ties");

var bounded600 = new FakeNav{Ready=true};
var limitTrip600 = new Travel(bounded600);
var bound600 = new PullLimit(zero,zero,20);
var step600 = new Vector3(10,0,0);
limitTrip600.Cache(zero,step600,[new(22,0,0),step600],0);
Check(limitTrip600.Go(zero,step600,[],12,100,limit:bound600) &&
    bounded600.Moves==0 && bounded600.Queries==1,"ignore preplanned route beyond the current first-enemy leash");
bounded600.Pending.SetResult([step600]);
limitTrip600.Go(zero,step600,[],12,200,limit:bound600);
Check(bounded600.Moves==1 && bounded600.Path.All(bound600.Allows),"live path replaces stale farming preview");
// A simulated vnavmesh can finish in the caller's frame. Do not sleep for
// another framework interval between already completed ground segments.
var ready601 = new FakeNav {Ready=true, Immediate=true};
var direct601 = new Travel(ready601);
int launch601=0;
while(!ready601.Running && launch601 < 500) {
    direct601.Go(zero,end,[],16,launch601);
    if (!ready601.Running) launch601+=33;
}
Console.WriteLine($"Direct path dispatch delay: {launch601} ms");
var mesh601 = new FakeNav {Ready=true, Immediate=true, SlowAvoid=true};
var run601 = new Travel(mesh601);
int elapsed601=0;
while(!mesh601.Running && elapsed601<1000) {
    if(!run601.Go(zero,end,single,16,elapsed601)) break;
    if (!mesh601.Running) elapsed601+=33;
}
Console.WriteLine($"Delayed avoid, instant ground segments: {elapsed601} ms, {mesh601.Moves} move");
var swapNav601 = new FakeNav {Ready=true};
var swapTrip601 = new Travel(swapNav601);
swapTrip601.Go(zero,end,[],10,0);
swapNav601.Pending.SetResult([end]);
swapTrip601.Go(zero,end,[],10,50);
var new601 = new Vector3(100,0,17);
swapTrip601.Go(new(3,0,0),new601,[],10,350);
swapNav601.Pending.SetResult([new(10,0,0),new601]);
swapTrip601.Go(new(4,0,0),new601,[],10,400);
var failed601 = new FakeNav {Ready=true};
var retryTrip601 = new Travel(failed601);
retryTrip601.Go(zero,end,[],10,0);
failed601.Pending.SetResult([end]);
retryTrip601.Go(zero,end,[],10,50);
retryTrip601.Go(new(3,0,0),new601,[],10,350);
failed601.Pending.SetResult([]);
retryTrip601.Go(new(4,0,0),new601,[],10,400);
Console.WriteLine($"Empty replacement, hard stops: {failed601.Stops}");

Check(launch601==0 && ready601.Moves==1 && !direct601.AnswerReady, "completed direct reply is dispatched on the caller tick");
Check(elapsed601<=99 && mesh601.Moves==1 && mesh601.Path.Count>1 && Travel.FirstRisk(zero,end,mesh601.Path,single,16)==null,
    "slow native avoid with ready terrain legs dispatches a single verified detour within three 33ms polls");
Check(swapNav601.Stops==0 && swapNav601.Moves==2,"moving to a new nearby destination keeps a forward route alive");
Check(failed601.Stops==0 && failed601.Running && !retryTrip601.Urgent(499) && retryTrip601.Urgent(500),
    "empty replacement leaves safe forward motion intact and schedules prompt retry");
retryTrip601.Go(new(5,0,0),new601,[],10,500);
failed601.Pending.SetResult([new601]);
retryTrip601.Go(new(6,0,0),new601,[],10,516);
Check(failed601.Moves==2 && failed601.Stops==0 && failed601.Path[^1]==new601,"retry replaces route without stop/start");
var shift601 = new FakeNav {Ready=true};
var replace601 = new Travel(shift601);
replace601.Go(zero,end,[],10,0);
var obsolete601=shift601.Pending;
replace601.Go(zero,new601,[],10,16);
Check(shift601.Queries==2 && shift601.Goal==new601,"new destination resubmitted in same tick");
obsolete601.SetResult([end]);
Check(!replace601.Urgent(20),"discarded query cannot wake the current route");
shift601.Pending.SetResult([new601]);
Check(replace601.Urgent(21),"completed query bypasses the regular polling interval");
var handoff601 = new FakeNav {Ready=true};
var choice601 = new RoutePreview();
var traveler601 = new Travel(handoff601);
choice601.Ready(handoff601,zero,[(7,end)],0);
Check(!choice601.DecisionReady(65) && choice601.DecisionReady(66),"route comparison wakes on its deadline");
choice601.Handoff(traveler601,7,zero,end,66);
choice601.Reset(); traveler601.Go(zero,end,[],10,66);
handoff601.Pending.SetResult([end]);
traveler601.Go(zero,end,[],10,75);
Check(handoff601.Queries==1 && handoff601.Moves==1 && handoff601.Path[^1]==end,
    "unfinished route comparison reused without duplicate query");
var splice601 = new FakeNav{Ready=true, Immediate=true};
var extend601 = new Travel(splice601);
Vector3 turn601 = new(20,0,8);
extend601.Go(zero,turn601,[],10,0,shortDetour:true);
var here601 = turn601*.7f;
Check(!extend601.Extend(here601,turn601,end,[end],single,16,100) && splice601.Moves==1 &&
    !extend601.Extend(here601,turn601,end,[new(98,0,8)],[],16,100),"reject occupied or mismatched continuation");
Check(extend601.Extend(here601,turn601,end,[turn601,end],[],16,100) &&
    splice601.Path.SequenceEqual([turn601,end]) && splice601.Stops==0,
    "join checked continuation before reaching the turn and preserve the mesh corner");
extend601.Go(turn601,end,[],16,200);
Check(splice601.Moves==2 && splice601.Queries==1,"no extra request at the old waypoint");
var hot601 = new FakeNav{Ready=true};
var smooth601 = new Travel(hot601);
smooth601.Go(zero,end,[],10,0); hot601.Pending.SetResult([end]);
smooth601.Go(zero,end,[],10,16);
List<Threat> incoming601=[new(new(25,0,0))];
smooth601.Go(new(5,0,0),end,incoming601,10,66);
hot601.Pending.SetResult([new(11,0,25),new(30,0,25),end]);
smooth601.Go(new(10,0,0),end,incoming601,10,82);
Check(hot601.Running && hot601.Moves==2 && hot601.Stops==0 &&
    Travel.FirstRisk(new(10,0,0),end,hot601.Path,incoming601,10)==null,
    "safe replacement ready on braking tick takes over without a stop");
var hazard601 = new FakeNav {Ready=true};
var unsafe601 = new Travel(hazard601);
unsafe601.Go(zero,end,[],10,0); hazard601.Pending.SetResult([end]);
unsafe601.Go(zero,end,[],10,16); unsafe601.Go(new(5,0,0),end,incoming601,10,66);
hazard601.Pending.SetResult([end]);
unsafe601.Go(new(10,0,0),end,incoming601,10,82);
Check(!hazard601.Running && hazard601.Stops==1 && hazard601.Moves==1,
    "unsafe replacement still brakes on that same tick");

var areas602 = Sectors.ForCamp(0,3);
Check(areas602.Label=="3" && !areas602.Contains(0) && !areas602.Contains(2) && areas602.Contains(3),
    "old settings start with only the saved camp sector");
Check(areas602.Toggle(3,false)==areas602 && areas602.Toggle(4,true)==areas602,
    "cannot uncheck the last sector or add an unknown sector");
areas602=areas602.Toggle(2,true);
Check(areas602.Label=="2·3" && Sectors.ForCamp(areas602.Mask,1).Label=="1·2·3" &&
    Sectors.ForCamp(4,2).Label=="2","camp click expands multi-selection or replaces a single sector");
var forecast602 = new AdvancePlan();
Sight[] waiting602=[new(1717,near,Phase.Preparing,0),new(1725,far,Phase.Preparing,0),new(1734,end,Phase.Preparing,0)];
forecast602.ObserveSelected(975,areas602,zero,waiting602,new HashSet<ushort>(),new Selection(),100,()=>null);
Check(forecast602.Next.Id==1725,"pre-position only in checked sectors including the secondary one");
forecast602.ObserveSelected(975,Sectors.One(3),zero,waiting602,new HashSet<ushort>(),new Selection(),200,()=>null);
Check(forecast602.Next.Id==1734,"removed sector no longer owns a pending forecast");
forecast602.ObserveSelected(975,Sectors.One(2),zero,[waiting602[1]],new HashSet<ushort>(),new Selection(),300,()=>null);
Check(forecast602.Next.Id==1725,"rechecking a sector restores its preparing event immediately");
foreach (var delay602 in new[]{120,950})
{
    var mesh602=new FakeNav{Ready=true};
    var move602=new Travel(mesh602);
    move602.Go(zero,end,single,16,0);
    var first602=mesh602.Pending;
    move602.Go(zero,end,single,16,66);
    first602.SetResult([new(50,0,43),end]);
    Check(move602.Urgent(delay602) && move602.Go(zero,end,single,16,delay602) &&
        mesh602.Moves==1 && mesh602.Queries==2 && mesh602.Path[^1]==end &&
        Travel.FirstRisk(zero,end,mesh602.Path,single,16)==null,
        $"original safe avoid answer takes over stalled bend checks at {delay602} ms");
}
foreach(string reason602 in new[]{"occupied","incomplete","stopped","retarget","expired"})
{
    var mesh602=new FakeNav{Ready=true};
    var move602=new Travel(mesh602);
    move602.Go(zero,end,single,16,0);
    var first602=mesh602.Pending;
    move602.Go(zero,end,single,16,66);
    if (reason602=="stopped") move602.Stop();
    Vector3 via602=new(50,0,43);
    first602.SetResult(reason602=="incomplete" ? [via602] : [via602,end]);
    move602.Go(zero,reason602=="retarget"? -end : end,
        reason602=="occupied" ? [..single,new(via602)] : single,16,reason602=="expired"?1001:120);
    Check(mesh602.Moves==0,"discard original avoid after "+reason602);
}
var final602=new FakeNav{Ready=true};
var deadline602=new Travel(final602);
deadline602.Go(zero,end,single,16,0);
final602.Pending.SetResult([new(50,0,43),end]);
Check(deadline602.Go(zero,end,single,16,950) && final602.Moves==1 && final602.Queries==1,
    "accept a complete safe first reply on the deadline tick");
var entry602=new EntryPlan();
Vector3 approach602=new(41,0,0);
List<Threat> pack602=[new(zero)];
Check(entry602.TryRim(approach602,zero,35,zero,pack602,16,p=>p,out var rim602) &&
    entry602.Retried && rim602.Length()<=32 && EntryPlan.CanLand(rim602,pack602,16) &&
    Travel.FirstRisk(approach602,rim602,[rim602],pack602,16)==null,
    "blocked centre can switch to a safe short approach inside the event");
Check(entry602.TrySafeGoal(approach602,zero,35,[],16,out var same602) && same602==rim602,
    "a patrol disappearing does not pull an active approach back to the centre");
Check(!entry602.TryRim(approach602,zero,35,rim602,pack602,16,_=>null,out _) &&
    !entry602.TryRim(approach602,zero,35,rim602,pack602,16,_=>zero,out _) &&
    !entry602.TryRim(approach602,zero,35,rim602,pack602,16,_=>approach602,out _),
    "no rim fallback on missing, occupied or outside mesh points");

// 2027-01-01 15:57 KST: the game showed thunder in Zadnor.
const long weather650 = 1798786620;
Check(Forecast.At(975, weather650) == 9 && Forecast.At(920, weather650) == 9, "forecast matches the observed weather");
Check(Forecast.Upcoming(975, weather650).SequenceEqual(new byte[] { 9, 5, 2, 2, 2 }) &&
    Forecast.Upcoming(920, weather650).SequenceEqual(new byte[] { 9, 5, 7, 2, 7 }), "each zone uses its own rates");
Check(Forecast.Remaining(weather650) == "10분 후" && Forecast.Remaining(1400 * 5 - 30) == "1분 이내" &&
    Forecast.Remaining(1400 * 5) == "24분 후", "time until the next weather");
Check(Enumerable.Range(0, 5000).All(i => new[] { 920u, 975u }.All(z => Forecast.Name(Forecast.At(z, weather650 + i * 1400L)) != null)), "every forecast has a name");

class FakePresets : IPresets
{
    public List<string> History = new();
    public bool Disabled { get; set; }
    public bool Available { get; set; } = true;
    public string? Active { get; set; }
    public bool Ensure(string name, string json) => true;
    public bool Activate(string name) { History.Add(name); Active = name; return true; }
    public bool Clear() { Active = null; return true; }
}

class FakeNav : INavigation
{
    public bool Ready { get; set; }
    public bool Running { get; private set; }
    public List<Vector3> Path { get; private set; } = [];
    public int Queries, Moves, Stops;
    public bool Immediate, SlowAvoid;
    public Vector3 From, Goal;
    public Vector3? Avoid;
    public TaskCompletionSource<List<Vector3>> Pending = new();
    public void Move(List<Vector3> route) { Running = true; Path = route; Moves++; }
    public void Stop() { Running = false; Stops++; }
    public Task<List<Vector3>> Query(Vector3 from, Vector3 dest, Vector3? avoid, float radius)
    { Queries++; From = from; Goal = dest; Avoid = avoid; Pending = new();
        if (Immediate && !(SlowAvoid && avoid.HasValue)) Pending.SetResult([from,dest]);
        return Pending.Task; }
}
