using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using System.Numerics;
using Obj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
namespace BozjaKR;

public unsafe partial class Plugin
{
    readonly FarmWindow farmWindow = new();
    readonly FarmPull pull = new();
    readonly FarmSites sites = new();
    readonly Rally rally = new();
    int farmGoal;
    bool rallyMoving;
    long rangedAt, waitForTag;
    ulong lastTag;
    readonly HashSet<uint> aggro = [];
    void ReadAggro(bool combat)
    {
        aggro.Clear();
        if (!combat) return;
        var ui = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance();
        if (ui == null) return;
        ref var list = ref ui->Hater;
        int count = Math.Clamp(list.HaterCount, 0, list.Haters.Length);
        for (int i = 0; i < count; ++i) aggro.Add(list.Haters[i].EntityId);
    }
    readonly RoutePreview pullPreview = new();
    ulong previewTarget;
    void PreviewPull(Vector3 pos, Vector3 goal, List<Threat> threats, long now)
    {
        if (previewTarget == farmTarget)
        {
            pullPreview.Handoff(travel,1,pos,goal,now,3500);
            pullPreview.Reset(); previewTarget = 0;
        }
        if (pull.NextLeg is not { } leg || pull.Limit is not PullLimit bounds ||
            !bounds.Allows(leg.From) || !bounds.Allows(leg.To) ||
            Arrival.Horizontal(leg.From,leg.To)<3 ||
            Travel.FirstRisk(leg.From,leg.To,[leg.To],threats,radius) != null)
        {
            pullPreview.Reset(); previewTarget = 0;
            return;
        }
        if (leg.Id == previewTarget || !services.Ready) return;
        pullPreview.Reset(); previewTarget = leg.Id;
        pullPreview.Ready(services,leg.From,[(1,leg.To)],now);
    }
    void ClearPull()
    {
        pullPreview.Reset(); previewTarget = 0; pull.Reset(); rally.Reset(); rallyMoving = false; lastTag = 0; rangedAt = waitForTag = 0;
    }
    bool Tag(IBattleNpc aim, uint job, float gap, long now)
    {
        uint skill = FarmPull.Ranged(job);
        if (skill == 0 || !settings.FarmRanged || gap > 19.5f || gap <= 2.9f) return false;
        if (lastTag == aim.GameObjectId && now < waitForTag) return true;
        if (now < rangedAt || aim.StatusFlags.HasFlag(StatusFlags.InCombat) ||
            !FarmPull.FreeTarget(aim.TargetObjectId)) return false;
        rangedAt = now + 350;
        var manager = ActionManager.Instance();
        if (manager == null || manager->GetActionStatus(ActionType.Action, skill, aim.GameObjectId) != 0 ||
            !manager->UseAction(ActionType.Action, skill, aim.GameObjectId)) return false;
        lastTag = aim.GameObjectId;
        waitForTag = now + 2400;
        return true;
    }
    ushort farming;
    ulong farmTarget;
    readonly Dictionary<ulong,long> avoidUntil = [];
    long retryFarm;
    SummonChain? activeFarm;
    readonly FarmCircuit circuit = new();
    readonly EntryPlan farmEntry = new();
    void ChangePack(long now)
    {
        travel.Stop(); chase.Reset(); mount.Reset(); farmEntry.Reset();
        ClearPull(); circuit.Next(now); avoidUntil.Clear(); retryFarm = now + 1200;
        journal.Add("사냥 모드","다음 밀집지 탐색",now);
        state = "다음 밀집지 탐색";
    }
    readonly Dictionary<uint, string> enemyNames = [];
    string EnemyName(SummonChain row)
    {
        if (enemyNames.TryGetValue(row.Enemy, out var name)) return name;
        name = data.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>().GetRowOrDefault(row.Enemy)?.Singular.ToString();
        return string.IsNullOrEmpty(name) ? $"#{row.Enemy}" : enemyNames[row.Enemy] = name;
    }
    static bool ChainOpen(SummonChain chain)
    {
        var events = DynamicEventContainer.GetInstance();
        if (events != null)
            foreach (ref var e in events->Events)
                if (chain.LinkedCe(e.DynamicEventId) && e.State is DynamicEventState.Register or DynamicEventState.Warmup or DynamicEventState.Battle)
                    return true;
        return false;
    }
    void EndFarm()
    {
        ClearPull(); sites.Found();
        if (farming == 0) return;
        travel.Stop(); chase.Reset(); approach.Reset();
        if (farmTarget != 0 && targets.Target?.GameObjectId == farmTarget) targets.Target = null;
        if (rotation.InField) rotation.Set(Mode.Off);
        farming = 0; farmTarget = 0; avoidUntil.Clear();
        mount.Reset(); farmEntry.Reset(); circuit.Found(); retryFarm = 0;
    }
    void Farm(SummonChain chain, Vector3 pos, long now)
    {
        if (farming != chain.Ce)
        {
            EndFarm(); travel.Stop(); movingAhead = 0;
            farming = chain.Ce; mount.Reset();
        }
        if (now < retryFarm) { state = "사냥 지점 경로 재탐색 대기"; return; }
        var player = objects.LocalPlayer!;
        var mobs = Hostiles();
        string name = EnemyName(chain);
        var locations = settings.Locations(chain.Ce);
        bool pinned = locations.Count != 0;
        FarmSpot spot;
        bool combat = cond[ConditionFlag.InCombat];
        ReadAggro(combat && mobs.Count != 0);
        bool Mine(IBattleNpc mob) => FarmPull.Ours(mob.TargetObjectId, player.GameObjectId,
            mob.TargetObject?.Address == player.Address, aggro.Contains(mob.EntityId),
            mob.StatusFlags.HasFlag(StatusFlags.InCombat));
        var free = mobs.Where(m=>m.NameId==chain.Enemy && MobId(m)==0 &&
                FarmPull.FreeTarget(m.TargetObjectId) && !m.StatusFlags.HasFlag(StatusFlags.InCombat) &&
                now>=avoidUntil.GetValueOrDefault(m.GameObjectId)).Select(m=>m.Position).ToList();
        if (pinned)
            spot = locations[sites.Choose(locations,pos,free,settings.FarmSearchRadius,now)];
        else
        {
            var pack = circuit.Choose(chain,pos,free,now,settings.FarmSearchRadius);
            if (!circuit.Observed.HasValue)
                circuit.Observe(free,pos,settings.FarmSearchRadius);
            if (circuit.Observed == null && circuit.Ground == null)
            {
                if (!services.Ready) { travel.Stop(); state = "밀집지 이동 경로 준비 중"; return; }
                if (!circuit.Project(services.FarmGround(pack.World(pos.Y))))
                {
                    ChangePack(now);
                    state = "밀집지 지형 확인 실패 · 다음 지점 탐색";
                    return;
                }
            }
            spot = FarmSpot.At((circuit.Observed ?? circuit.Ground)!.Value);
        }
        farmGoal = spot.Goal(settings.FarmSize);
        var choices = new List<Quarry>();
        bool extra = false;
        bool ranged = farmGoal > 1 && settings.FarmRanged && FarmPull.Ranged(player.ClassJob.RowId) != 0;
        foreach (var m in mobs)
        {
            bool mine = Mine(m);
            bool busy = m.StatusFlags.HasFlag(StatusFlags.InCombat);
            if (!chain.Eligible(m.NameId, MobId(m), busy, mine))
            {
                extra |= mine;
                continue;
            }
            if ((!mine && (!FarmPull.FreeTarget(m.TargetObjectId) || !spot!.Contains(m.Position, settings.FarmSearchRadius) ||
                now < avoidUntil.GetValueOrDefault(m.GameObjectId))) ||
                !ActionManager.CanUseActionOnTarget(142, (Obj*)m.Address)) continue;
            choices.Add(new(m.GameObjectId, m.Position, mine, busy, FarmPull.Range(m.HitboxRadius, ranged)));
        }
        string risk = extra ? "다른 몬스터가 전투에 합류" : ce.Imminent ? "비상 교전 대기" :
            FarmPull.LowHp(player.CurrentHp, player.MaxHp, settings.FarmMinHp) ? "HP 부족" : "";
        ulong chosen = pull.Select(choices, pos, combat, risk.Length != 0, farmGoal, settings.FarmRadius, settings.FarmSeconds, now, risk);
        if (!pull.Settled)
        {
            if (rallyMoving) travel.Stop();
            rally.Reset(); rallyMoving = false;
        }
        if (risk.Length != 0) rally.Cancel();
        var aim = chosen == 0 ? null : mobs.FirstOrDefault(m => m.GameObjectId == chosen);
        if (aim == null)
        {
            if (pull.PendingAggro)
            {
                travel.Stop(); chase.Reset(); state = "적개심 정보 갱신 대기";
                if (targets.Target?.GameObjectId == farmTarget) targets.Target = null;
                return;
            }
            if (farmTarget != 0)
            {
                if (targets.Target?.GameObjectId == farmTarget) targets.Target = null;
                travel.Stop(); chase.Reset(); farmTarget = 0; mount.Reset();
            }
            rotation.Set(Mode.Off);
            if (combat) { travel.Stop(); circuit.Found(); state = "전투 종료 대기"; return; }
            var point = spot!.Point();
            float distance = Arrival.Horizontal(pos, point);
            var guards = Threats(mobs, pos, now);
            bool nearby = distance <= 12 || (!pinned && distance <= 50 && farmEntry.AtAlternate(pos));
            bool occupied = nearby && mobs.Any(m=>m.NameId==chain.Enemy && MobId(m)==0 && !Mine(m) &&
                (m.StatusFlags.HasFlag(StatusFlags.InCombat) || !FarmPull.FreeTarget(m.TargetObjectId)) &&
                spot.Contains(m.Position,settings.FarmSearchRadius));
            if ((!pinned || locations.Count>1) && sites.Empty(nearby,occupied,now))
            {
                if (pinned) sites.Leave(point,now); else sites.Found();
                ChangePack(now);
                state = occupied ? "다른 사람이 사냥 중 · 지점 변경" : "대상 없음 · 지점 변경";
                journal.Add("사냥 모드",state,now); return;
            }
            if (nearby)
            {
                travel.Stop();
                state = pinned ? $"재등장 대기 · {name}" : $"밀집지 확인 중 · {name}";
                return;
            }
            if (!pinned && !farmEntry.TrySafeGoal(pos, point, 48, guards, radius, out point))
            { ChangePack(now); return; }
            if (MountForTrip(Arrival.Horizontal(pos, point), now)) return;
            state = (pinned ? "저장 지점 이동 · " : "밀집지 이동 · ") + name;
            if (!travel.Go(pos, point, guards, radius, now, strict: distance <= 70))
            {
                if (locations.Count > 1) { sites.Leave(point,now); ChangePack(now); }
                else if (pinned) retryFarm = now + 10000;
                else ChangePack(now);
            }
            return;
        }
        sites.Found();
        combat |= pull.Count > 0;
        if (combat) circuit.Engaged(); else circuit.Found();
        farmEntry.Reset();
        if (farmTarget != aim.GameObjectId && !rallyMoving)
        {
            travel.Stop(); chase.Reset();
            if (targets.Target?.GameObjectId == farmTarget) targets.Target = null;
            if (farmTarget != 0) mount.Reset();
        }
        farmTarget = aim.GameObjectId;
        float gap = Arrival.Horizontal(pos, aim.Position) - aim.HitboxRadius;
        var threats = Threats(mobs, pos, now, farmTarget, pull.Planned, engaging: true);
        var route = pull.Approach is Vector3 approachPoint
            ? new PullRoute(approachPoint, 0)
            : PullRoute.Choose(pos, aim.Position, aim.HitboxRadius, aim.Position, 20, threats, radius);
        PreviewPull(pos,route.Point,threats,now);
        if (route.Risk == 3 && gap > 2.9f && !combat)
        {
            travel.Stop(); rotation.Set(Mode.Off); avoidUntil[farmTarget] = now + 15000;
            state = "주변에 다른 몬스터가 있어 대상 변경"; return;
        }
        if (cond[ConditionFlag.Mounted] && FarmPull.Dismount(gap, combat) && Dismount(now)) return;
        if (!combat && gap >= 20 && rotation.InField) rotation.Set(Mode.Off);
        if (!combat && MountForTrip(gap, now)) return;
        if (targets.SoftTarget is { } soft && soft.GameObjectId != farmTarget) targets.SoftTarget = null;
        if (targets.Target?.GameObjectId != farmTarget) targets.Target = aim;
        if (targets.Target?.GameObjectId != farmTarget) { rotation.Set(Mode.Off); travel.Stop(); return; }
        // Changing quarry must not toggle RSR or interrupt defensive abilities.
        bool canPull = gap <= 2.9f || combat || (gap < 20 && route.Risk == 0);
        rotation.Set(!cond[ConditionFlag.Mounted] && canPull ? Mode.Manual : Mode.Off);
        if (combat) defense.Update(settings.Defense, true, player.CurrentHp, player.MaxHp, settings.DefenseHp, now, services.RequestDefense);
        state = pull.Gathering ? $"추가 유인 · {gap:F0}m · 후보 {pull.Available}마리" :
            pull.Looking ? "추가 대상 확인 중" :
            pull.Settled && farmGoal > 1 ? $"전투 중 · {pull.Reason}" : $"몬스터 사냥 · {name}";
        if (settings.FarmRally && farmGoal > 1 && pull.Settled && risk.Length == 0 &&
            !cond[ConditionFlag.Mounted] && pull.RallyBounds(choices,settings.FarmRadius) is PullLimit bounds &&
            rally.Choose(pos,choices,bounds,threats,radius,now,services.Snap,
                p=>!settings.Dodge || presets.ClearRally(pos,p)) is Vector3 gathering)
        {
            if (!rallyMoving) { travel.Stop(); chase.Reset(); }
            rallyMoving = travel.Go(pos,gathering,threats,radius,now,strict:true,limit:bounds,shortDetour:true);
            if (rallyMoving) { state = $"집결 위치 이동 · {pull.Count}마리"; return; }
            rally.Cancel();
        }
        if (rallyMoving) { travel.Stop(); chase.Reset(); rallyMoving = false; }
        if (!settings.FarmRally && pull.WaitForGroup(now))
        {
            travel.Stop(); chase.Reset(); state = "유인한 몬스터 합류 대기"; return;
        }
        if (farmGoal > 1 && !pull.Settled && (pull.Count == 0 || pull.Gathering) && !cond[ConditionFlag.Mounted] &&
            canPull && Tag(aim, player.ClassJob.RowId, gap, now))
        {
            travel.Stop(); chase.Reset(); state = $"원거리 공격으로 유인 · {name}"; return;
        }
        if (pull.Gathering)
        {
            // A ranged tag can be on cooldown after the first hit. Stand in
            // range and retry on the same target without chasing its centre.
            if (gap <= (ranged ? 19.5f : 2.9f))
            {
                travel.Stop(); chase.Reset();
                state = ranged && gap > 2.9f ? $"원거리 공격 대기 · {gap:F0}m" : "추가 대상 공격 중";
                return;
            }
            if (!travel.Go(pos, route.Point, threats, radius, now, strict: true, limit: pull.Limit))
            {
                pull.Skip(); state = "경로가 막혀 다른 대상 탐색 중";
            }
            return;
        }
        if (pull.Looking) { travel.Stop(); chase.Reset(); return; }
        if (route.Risk < 3 && chase.Follow(farmTarget, gap))
        {
            if (!travel.Go(pos, route.Point, threats, radius, now, strict: true))
            {
                if (!combat)
                {
                    avoidUntil[farmTarget] = now + 15000;
                    rotation.Set(Mode.Off);
                }
            }
        }
        else travel.Stop();
    }
}
