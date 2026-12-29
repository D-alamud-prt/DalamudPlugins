using Dalamud.Plugin;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Dalamud.Game.Command;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Objects.Enums;
using FateState = Dalamud.Game.ClientState.Fates.FateState;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using Lumina.Excel.Sheets;
using System.Numerics;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using Obj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows7.0")]
namespace BozjaKR;

public unsafe partial class Plugin : IDalamudPlugin
{
    readonly IDalamudPluginInterface api;
    readonly IFramework framework;
    readonly ICommandManager cmds;
    readonly IObjectTable objects;
    readonly ITargetManager targets;
    readonly IClientState client;
    readonly ICondition cond;
    readonly IFateTable fates;
    readonly IGameGui gui;
    readonly IDataManager data;
    readonly IUnlockState unlocks;
    readonly Services services;
    readonly Travel travel;
    readonly Recruitment ce;
    readonly Rotation rotation;
    readonly Presets presets;
    readonly Dodge dodge;
    readonly EngagementAi ceAi;
    bool bossAcquired;
    long nextBossCheck, ceReturnUntil;
    readonly Defense defense = new();
    bool run, home, away, returning;
    uint map;
    Rules.Pad? pad;
    ushort selected;
    readonly Options settings;
    readonly Chase chase = new();
    readonly Approach approach = new();
    readonly Landing landing = new();
    readonly RoutePreview continuation = new();
    readonly EntryPlan entry = new(), staging = new();
    readonly Patrols patrols = new();
    readonly ReturnBudget transfers = new();
    readonly CampRoute campRoute = new();
    readonly Selection selection = new();
    readonly Pace pace = new();
    readonly RoutePreview preview = new(), ridePreview = new();
    readonly ActionsLog journal = new();
    readonly SkirmishLock encounter = new();
    long retryApproach;
    Vector3? shortLeg;
    int legAttempts;
    ushort filtered, overrideOnce;
    readonly AdvancePlan advance = new();
    readonly List<Sight> sightings = [];
    ushort movingAhead;
    string upcomingName = "";
    long nextDismount, emptySince;
    readonly TripMount mount = new();
    long dismountStarted;

    // BozjaKR_NoT: set after repeated detour failures, until arrival or the next selection.
    bool direct;
    float radius => direct ? 0 : settings.Radius;
    bool GoDirect(long now)
    {
        if (direct || !travel.DetourExhausted || (encounter.Joined && !cond[ConditionFlag.Mounted])) return false;
        direct = true;
        travel.Stop(); travel.ClearDetourFailures();
        entry.Reset(); landing.Reset(); continuation.Reset(); ridePreview.Reset();
        shortLeg = null; legAttempts = 0; emptySince = 0;
        journal.Add("경로", $"우회 탐색 {Travel.DetourLimit}회 실패 · 우회 없이 이동", now);
        return true;
    }

    long next, fastCheck, ceLast, travelWait, confirmUntil;
    string state = "활동 구역을 선택해 주세요.";
    public Plugin(IDalamudPluginInterface api, IFramework framework, ICommandManager cmds,
        IObjectTable objects, ITargetManager targets, IClientState client, ICondition cond,
        IFateTable fates, IGameGui gui, IDataManager data, IUnlockState unlocks)
    {
        this.api = api; this.framework = framework; this.cmds = cmds; this.objects = objects; this.targets = targets;
        this.client = client; this.cond = cond; this.fates = fates; this.gui = gui; this.data = data; this.unlocks = unlocks;
        ImportOriginal(api);
        settings = api.GetPluginConfig() as Options ?? new();
        dirty = settings.UpgradeFarm();
        settings.ClampFarm();
        services = new(api); travel = new(services); ce = new(gui);
        travel.Notice = (msg,ms) => journal.Add("경로",msg,ms);
        rotation = new(mode =>
        {
            if (mode is Mode.Manual or Mode.Henched && TankInterrupts) reserve.Update(Environment.TickCount64);
            else reserve.Release();
            services.SetRotation(mode);
        }) { Manual = settings.Manual };
        presets = new(api); dodge = new(presets); ceAi = new(command => cmds.ProcessCommand(command));
        mainWindow = new(this, false);
        configWindow = new(this, true);
        windows.AddWindow(mainWindow);
        windows.AddWindow(configWindow);
        ownsCommand = cmds.AddHandler("/bzkr", new CommandInfo((_, arg) => Command(arg)) { HelpMessage = "메인 창 · /bzkr config 설정 · /bzkr stop 중지" });
        api.UiBuilder.Draw += Draw;
        api.UiBuilder.OpenMainUi += Show;
        api.UiBuilder.OpenConfigUi += ShowConfig;
        framework.Update += Tick;
    }
    readonly bool ownsCommand;
    void Show() => mainWindow.IsOpen = true;
    void ShowConfig() => OpenPage(pageId);
    void Command(string arg)
    {
        switch (arg.Trim().ToLowerInvariant())
        {
            case "stop": Stop(); break;
            case "config": case "settings": ShowConfig(); break;
            default: mainWindow.Toggle(); break;
        }
    }
    bool Check()
    {
        try
        {
            var missing = services.Check(radius > 0);
            state = missing.Length == 0 ? "연동 확인 · RSR, vnavmesh, Lifestream" : "연동 누락 · " + missing;
            return missing.Length == 0;
        }
        catch (Exception e) { state = "연동 점검 실패 · " + e.Message; return false; }
    }
    void Stop()
    {
        try { EndFarm(); } catch (Exception e) { state = e.Message; farming = 0; }
        ResetProofs();
        patrols.Reset(); farmWindow.Reset(); circuit.Reset(); farmEntry.Reset(); activeFarm = null;
        ceAi.Update(false, Environment.TickCount64);
        dodge.Release();
        ResetAdvance();
        reserve.Release();
        if (run) journal.Add("실행","중지",Environment.TickCount64);
        preview.Reset(); pace.Reset(); sites.Reset(); travel.ResetHistory();
        selection.Reset(); filtered = overrideOnce = 0;
        lost.Reset(); reflectStatus = reraiserStatus = "대기";
        run = false; next = fastCheck = ceReturnUntil = 0; ClearSelection(); ceLast = travelWait = confirmUntil = 0; returning = away = home = false; ce.Reset();
        chase.Reset(); approach.Reset(); transfers.Reset(); campRoute.Reset(); dismountStarted = emptySince = 0; mount.Reset();
        state = "중지";
        try { travel.Stop(); } catch (Exception e) { state = e.Message; }
        try { rotation.Set(Mode.Off); } catch (Exception e) { state = e.Message; }
    }
    public void Dispose()
    {
        framework.Update -= Tick;
        api.UiBuilder.Draw -= Draw;
        api.UiBuilder.OpenConfigUi -= ShowConfig;
        api.UiBuilder.OpenMainUi -= Show;
        windows.RemoveAllWindows();
        SaveChanges();
        // Leave the command alone when the original plugin registered it first.
        if (ownsCommand) cmds.RemoveHandler("/bzkr");
        Stop();
    }
    uint visitedZone;
    void OpenMainOnEntry()
    {
        if (!client.IsLoggedIn) { visitedZone = 0; return; }
        uint zone = client.TerritoryType;
        // A temporary zero or missing player during an aethernet transfer is not an exit.
        if (zone == 0 || zone == visitedZone) return;
        if (zone is not (920 or 975)) { visitedZone = zone; return; }
        if (objects.LocalPlayer == null || cond[ConditionFlag.BetweenAreas] || cond[ConditionFlag.BetweenAreas51] ||
            cond[ConditionFlag.WatchingCutscene] || cond[ConditionFlag.WatchingCutscene78] ||
            cond[ConditionFlag.OccupiedInCutSceneEvent]) return;

        visitedZone = zone;
        if (!settings.OpenConfigOnEntry) return;
        // Expose the camp controls once without changing the saved compact preference.
        expandOnEntry = settings.Compact;
        selectAutoTab = true;
        Show();
    }
    void Tick(IFramework _)
    {
        OpenMainOnEntry();
        if (!run) return;
        try
        {
            long now = Environment.TickCount64;
            if (!client.IsLoggedIn) { Stop(); return; }
            bool loading = cond[ConditionFlag.BetweenAreas] || cond[ConditionFlag.BetweenAreas51];
            if (client.TerritoryType != map && !(loading && client.TerritoryType == 0)) { Stop(); return; }
            var me = objects.LocalPlayer;
            travel.PauseRecovery = loading || cond[ConditionFlag.Casting] || cond[ConditionFlag.InCombat];
            if (me == null || loading)
            {
                travel.Pause(); continuation.Reset(); landing.Reset();
                ridePreview.Reset(); preview.Reset();
                filtered = overrideOnce = 0;
                if (rotation.Active == Mode.Auto || ce.Entering(now)) rotation.Set(Mode.Off);
                patrols.Reset(); campRoute.Reset();
                if (home) state = $"{pad!.Area}구역 이동 · 로딩 중";
                travel.Stop(); dodge.Update(settings.Dodge, float.PositiveInfinity, false, now);
                return;
            }
            if (me.IsDead) { lost.Reset(); ceAi.Update(false, now); ResetProofs(); EndFarm(); ResetAdvance(); approach.Reset(); dodge.Update(settings.Dodge, float.PositiveInfinity, false, now); dismountStarted = emptySince = 0; travel.Stop(); rotation.Set(Mode.Off); state = "부활 대기"; return; }
            SupportWithLost(me, now);
            bool routeDue = travel.Urgent(now) || preview.DecisionReady(now);
            if (now < fastCheck && !routeDue) return;
            // Wait at most one short poll when entering or replacing a dead target.
            // Keep idle scans and ordinary movement on the slower cadence.
            bool acquiring = selected != 0 && (dismountStarted != 0 ||
                (!cond[ConditionFlag.Mounted] && (!rotation.InField ||
                targets.Target is not IBattleNpc { IsDead: false, IsTargetable: true, CurrentHp: > 0 })));
            if (now < next && !routeDue && !acquiring && !(encounter.Joined && selected is 1738 or 1736 or 1728 or 1720)) return;
            filtered = 0;
            fastCheck = now + 33;
            next = now + (travel.Moving ? 50 : 100);
            if (rotation.InField)
            {
                if (TankInterrupts) reserve.Update(now);
                else reserve.Release();
            }
            var pos = me.Position;
            if (!cond[ConditionFlag.Mounted]) dismountStarted = 0;
            var container = DynamicEventContainer.GetInstance();
            var current = container == null || container->CurrentEventIndex is < 0 or >= 16 ? null : container->GetCurrentEvent();
            bool localCe = current != null && Rules.Regular(map, current->DynamicEventId) &&
                current->DynamicEventId == container->CurrentEventId;
            bool insideCe = localCe && CeAdmission.Inside(map, current->DynamicEventId, container->CurrentEventIndex,
                container->CurrentEventId, current->State == DynamicEventState.Warmup, current->State == DynamicEventState.Battle, cond[ConditionFlag.Mounted],
                pos, current->MapMarker.Position, current->MapMarker.Radius);
            if (!insideCe && rotation.Active == Mode.Auto) rotation.Set(Mode.Off);
            if (insideCe)
            {
                if (ceLast == 0)
                {
                    bossAcquired = false; nextBossCheck = 0;
                    if (targets.Target is IBattleNpc) targets.Target = null;
                    if (targets.SoftTarget is IBattleNpc) targets.SoftTarget = null;
                    ResetProofs(); EndFarm(); ResetAdvance(); emptySince = 0; ce.Reset();
                    transfers.Reset(); campRoute.Reset(); chase.Reset(); travelWait = confirmUntil = 0;
                    returning = false; mount.Reset();
                }
                travel.Stop(); ClearSelection(); ceLast = now;
                away = CampRoute.AwayAfterCe(map, current->DynamicEventId, pad!.Area);
                ceReturnUntil = 0;
                home = false;
                state = "비상 교전 · " + current->Name.ToString();
                bool participate = !settings.BlockedCes.Contains(current->DynamicEventId) &&
                    FarmMode.Allows(activeFarm, settings.JoinFarmChain, current->DynamicEventId, true);
                if (participate)
                    AcquireBoss(current->DynamicEventId, current->MapMarker.Position, current->MapMarker.Radius,
                        current->State == DynamicEventState.Battle, now);
                rotation.Set(participate ? Mode.Auto : Mode.Off);
                bool useAi = participate && settings.Dodge && settings.CeAi;
                if (useAi && ceAi.Starting(now)) dodge.Release();
                if (!ceAi.Update(useAi, now)) Guard(pos, now);
                ce.Info = participate ? (bossAcquired ? "교전 대상 선택 완료" : "교전 대상 확인 중") : "자동 전투 제외";
                return;
            }
            if (ceAi.Started) ceAi.Update(false, now);
            if (ceLast != 0)
            {
                Guard(pos, now); rotation.Set(Mode.Off);
                if (now - ceLast < 2500) return;
                ceLast = 0; home = away; travelWait = 0; ce.Info = "";
                ceReturnUntil = away ? now + 20000 : 0;
            }
            // The game can already have opened the return prompt before
            // our own Return action. Only accept the exact current zone.
            if (home && away && now < ceReturnUntil && !Rules.AtBase(map, pos) &&
                Recruitment.Confirm(gui, s => CampRoute.StartPointPrompt(map, s)))
            {
                ceReturnUntil = confirmUntil = 0;
                returning = true; travelWait = now + 12000;
                state = "비상 교전 종료 · 시작 지점 복귀 중";
                return;
            }
            if (proofs.Talking)
            {
                HandleProofs(pos, now);
                return;
            }
            bool register = activeFarm == null ? settings.Ce : settings.JoinFarmChain;
            if (!register && (ce.Info.Length > 0 || ce.Pending)) ce.Reset();
            // A local warmup slot may be assigned before teleport. Keep polling
            // until the local slot AND the player's position confirm arrival.
            bool fighting = register && InSkirmish();
            bool entering = register &&
                (ce.Poll(map, now, settings.BlockedCes, activeFarm, fighting) || ce.Entering(now));
            bool waiting = localCe && (current->State == DynamicEventState.Battle ||
                (current->State == DynamicEventState.Warmup && (!fighting || ce.Imminent))) &&
                !settings.BlockedCes.Contains(current->DynamicEventId) &&
                FarmMode.Allows(activeFarm, settings.JoinFarmChain, current->DynamicEventId, true);
            if (entering || waiting)
            {
                overrideOnce = 0;
                bool field = rotation.InField;
                EndFarm(); ResetAdvance(); travel.Stop();
                rotation.Set(Mode.Off);
                if (field && targets.Target is IBattleNpc) targets.Target = null;
                Guard(pos, now);
                state = waiting && current->State == DynamicEventState.Battle
                    ? "비상 교전 위치 확인 중 · 전투 정지" : "비상 교전 입장 대기";
                return;
            }
            if ((!rotation.InField || farming != 0) && Guard(pos, now))
            {
                travel.Stop(); state = "범위 공격 회피 중"; return;
            }
            if (activeFarm == null && HandleProofs(pos, now)) return;
            // Returning to the entrance (including after revival) must not leave
            // an idle runner waiting at the wrong camp.
            if (!home && selected == 0 && farming == 0 && movingAhead == 0 &&
                !cond[ConditionFlag.InCombat] && CampRoute.NeedsTransferFromBase(map, pad!, pos) &&
                !(activeFarm == null && map == 920 && settings.Areas(map, pad!.Area).Contains(1)))
            {
                home = true;
                transfers.Reset(); campRoute.Reset();
                travelWait = confirmUntil = 0;
            }
            if (home)
            {
                if (ce.Imminent) { travel.Stop(); state = "교전 입장 대기"; return; }
                ReturnHome(pos, now); return;
            }
            Field(pos, now);
        }
        catch (Exception e) { Stop(); state = "중단 · " + e.Message; Show(); }
        finally
        {
            long stamp = Environment.TickCount64;
            if (lastStatus != state) { lastStatus = state; journal.Add("상태",state.StartsWith("중단 ·") ? "오류로 중단" : state,stamp); }
            if (lastCe != ce.Info) { lastCe = ce.Info; journal.Add("교전",ce.Info,stamp); }
        }
    }
    string lastStatus = "", lastCe = "";
    Vector3? blockedStep;
    bool Danger(Vector3 pos, Vector3? target = null, float hitbox = 0)
    {
        if (!settings.Dodge) { blockedStep = null; return false; }
        Vector3? step = blockedStep;
        if (step.HasValue && Arrival.Horizontal(pos, step.Value) > 12) step = null;
        if (!step.HasValue && target.HasValue)
        {
            var delta = target.Value - pos;
            float distance = delta.Length();
            if (distance > hitbox + .5f) step = pos + delta * ((distance - hitbox - .5f) / distance);
        }
        var hazard = presets.Hazard(pos, travel, step, cond[ConditionFlag.Mounted] ? 10 : 7);
        blockedStep = hazard.HasValue && hazard.Value != pos ? hazard : null;
        return hazard.HasValue;
    }
    void AcquireBoss(ushort id, Vector3 center, float radius, bool battle, long now)
    {
        // Wait for a selectable enemy. Once acquired, leave mechanic swaps to
        // RSR/the player, but retry if the target disappears between waves.
        if (now < nextBossCheck) return;
        nextBossCheck = now + 150;
        if (bossAcquired && targets.Target is IBattleNpc { IsDead: false, IsTargetable: true, CurrentHp: > 0 } target &&
            target.StatusFlags.HasFlag(StatusFlags.Hostile)) return;
        var mobs = Hostiles();
        bossAcquired = false;
        if (id is 17 or 27) ReadAggro(battle);
        float extent = CeAdmission.Extent(radius);
        var boss = mobs.Where(m => m.CurrentHp > 0 && EngagementTarget.Eligible(id, m.BaseId, MobId(m),
                Arrival.Horizontal(center, m.Position), extent, battle, aggro.Contains(m.EntityId)))
            .OrderByDescending(m => m.MaxHp).ThenBy(m => Arrival.Horizontal(center, m.Position)).FirstOrDefault();
        if (boss == null) return;
        if (targets.SoftTarget != null) targets.SoftTarget = null;
        if (targets.Target?.GameObjectId != boss.GameObjectId) targets.Target = boss;
        bossAcquired = true;
    }
    bool Guard(Vector3 pos, long now)
        => dodge.Update(settings.Dodge, float.PositiveInfinity, Danger(pos), now);
    void ReturnHome(Vector3 pos, long now)
    {
        var target = proofs.Active ? Rules.Pads(map)[0] : pad!;
        string destination = proofs.Active ? "의정관 진지" : $"{target.Area}구역";
        if (Rules.Arrived(target, pos))
        {
            mount.Reset();
            returning = home = away = false; ceReturnUntil = 0;
            travel.Stop(); campRoute.Reset(); transfers.Reset();
            travelWait = confirmUntil = 0;
            state = $"{destination} 에테라이트 도착";
            return;
        }
        if (cond[ConditionFlag.InCombat]) { travel.Stop(); state = "전투 종료 대기"; return; }
        if (!transfers.Allow(now) && now >= travelWait) { Stop(); state = "거점 이동 실패 · 에테라이트 해금, Lifestream 및 데존 확인"; Show(); return; }
        if (returning && now < confirmUntil && Recruitment.Confirm(gui, s => CampRoute.StartPointPrompt(map, s) ||
            (!s.Contains("취소") && (s.Contains("데존") || s.Contains("귀환하시겠") || s.Contains("귀환하겠")))))
        {
            ceReturnUntil = confirmUntil = 0;
            state = "시작 지점 복귀 중";
            return;
        }
        bool atBase = Rules.AtBase(map, pos);
        if (atBase)
        {
            away = false; ceReturnUntil = 0;
            if (returning) { travelWait = confirmUntil = 0; returning = false; }
        }
        if (now < travelWait) return;
        var plan = campRoute.Next(map, target, pos, away, now);
        if (plan.Step == CampStep.Approach)
        {
            if (MountForTrip(Arrival.Horizontal(pos, plan.Point), now)) return;
            state = $"{destination} 이동 · 에테라이트 접근 중";
            if (!travel.Go(pos, plan.Point, [], 0, now))
            { Stop(); state = "에테라이트 접근 실패 · 이동 경로 확인"; Show(); }
            return;
        }
        travel.Stop();
        if (Dismount(now)) return;
        if (plan.Step == CampStep.Settle)
        {
            state = $"{destination} 이동 · 에테라이트 연결 중";
            return;
        }
        if (plan.Step == CampStep.Transfer)
        {
            if (services.TransferBusy())
            {
                state = "Lifestream 작업 완료 대기";
                travelWait = now + 500;
                return;
            }
            if (services.Teleport(target.Name))
            {
                transfers.Sent(); travelWait = now + 12000;
                state = $"{destination} 에테라이트 전송 대기";
            }
            else
            {
                travelWait = now + 1000;
                state = "에테라이트 전송 재시도";
            }
            return;
        }
        var am = ActionManager.Instance();
        state = "데존 대기";
        var existing = gui.GetAddonByName<FFXIVClientStructs.FFXIV.Client.UI.AddonSelectYesno>("SelectYesno");
        if (existing != null && existing->IsVisible) return;
        if (am != null && am->GetActionStatus(ActionType.GeneralAction, 8) == 0 && am->UseAction(ActionType.GeneralAction, 8))
        { transfers.Sent(); returning = true; confirmUntil = now + 12000; travelWait = now + 12000; state = "데존 시전"; }
    }
    static ushort MobId(IBattleNpc m) => ((Obj*)m.Address)->FateId;
    bool Dismount(long now, bool rolling = false)
    {
        if (!cond[ConditionFlag.Mounted]) { dismountStarted = 0; return false; }
        mount.Finish(); travel.Pause();
        if (dismountStarted == 0) dismountStarted = now;
        if (now - dismountStarted > 8000) { Stop(); state = "하차 실패 · 직접 하차 후 다시 시작하세요."; Show(); return true; }
        if (!rolling) travel.Stop();
        if (now >= nextDismount)
        {
            nextDismount = now + 1200;
            var am = ActionManager.Instance();
            if (am != null) am->UseAction(ActionType.GeneralAction, 23);
        }
        state = "하차 대기";
        return true;
    }

    void ClearSelection()
    {
        selected = 0;
        direct = false;
        ridePreview.Reset();
        blockedStep = null;
        encounter.Reset();
        retryApproach = 0; shortLeg = null; legAttempts = 0; landing.Reset(); continuation.Reset();
    }
    void LeaveField(long now, bool defer)
    {
        if (defer && encounter.Joined)
        {
            travel.Stop(); entry.Reset(); chase.Reset(); approach.Reset();
            retryApproach = now + 1500;
            state = "현재 돌발 유지 · 접근 재시도";
            return;
        }
        readProofAt = 0;
        dodge.Update(settings.Dodge, float.PositiveInfinity, false, now);
        entry.Reset();
        if (defer && selected != 0) selection.Defer(selected, now);
        if (rotation.InField)
        {
            targets.Target = null;
            rotation.Set(Mode.Off);
        }
        travel.Stop(); ClearSelection(); mount.Reset(); emptySince = 0; chase.Reset(); approach.Reset();
        state = defer ? "경로 확인 실패 · 3초 후 재시도" : "다음 돌발 확인 중";
    }
    static bool TetheredTo(IBattleNpc source, IBattleNpc target)
    {
        foreach (var tether in ((Character*)source.Address)->Vfx.Tethers)
            if (tether.Id != 0 && tether.TargetId.Id == target.GameObjectId) return true;
        return false;
    }

    // The shield can make the boss untargetable. Inspect both endpoints before
    // ranking legal attack targets, without treating an unrelated Koja as a link.
    HashSet<ulong>? LinkedKoja(List<IBattleNpc> mobs, Vector3 center, float range)
    {
        var boss = objects.OfType<IBattleNpc>().FirstOrDefault(m => m.Address != 0 && !m.IsDead &&
            m.NameId == Yamatsumi.Boss && (MobId(m) == selected || MobId(m) == 0) &&
            Arrival.Horizontal(m.Position, center) <= range);
        if (boss == null) return null;
        HashSet<ulong>? links = null;
        foreach (var add in mobs)
        {
            if (!Yamatsumi.Koja(add.NameId) || Arrival.Horizontal(add.Position, center) > range ||
                !Yamatsumi.Linked(selected, MobId(boss), MobId(add), TetheredTo(boss, add), TetheredTo(add, boss)) ||
                !ActionManager.CanUseActionOnTarget(142, (Obj*)add.Address)) continue;
            (links ??= []).Add(add.GameObjectId);
        }
        return links;
    }

    List<IBattleNpc> Hostiles() => objects.OfType<IBattleNpc>().Where(o => o.Address != 0 && (o.BattleNpcKind == BattleNpcSubKind.Combatant ||
            (selected != 0 && MobId(o) == selected) || (Yamatsumi.Encounter(map, selected) && Yamatsumi.Koja(o.NameId))) &&
            !o.IsDead && o.IsTargetable && o.StatusFlags.HasFlag(StatusFlags.Hostile) &&
            (o.StatusFlags & (StatusFlags.PartyMember | StatusFlags.AllianceMember | StatusFlags.Friend)) == 0).ToList();
    List<Threat> Threats(List<IBattleNpc> mobs, Vector3 pos, long now, ulong skip = 0,
        HashSet<ulong>? linked = null, bool engaging = false)
    {
        List<Threat> result = [];
        if (radius <= 0) return result;
        foreach (var m in mobs)
        {
            if (m.GameObjectId == skip || MobId(m) != 0 || linked?.Contains(m.GameObjectId) == true ||
                m.StatusFlags.HasFlag(StatusFlags.InCombat) || Vector3.DistanceSquared(m.Position, pos) >= 8100) continue;
            patrols.Observe(result, m.GameObjectId, m.Position, m.Rotation, Threat.Classify(m.BaseId),
                m.HitboxRadius, engaging, now);
        }
        return result;
    }
    bool MountUnlocked(uint id) => client.IsLoggedIn && data.GetExcelSheet<Mount>().GetRowOrDefault(id) is { } row && unlocks.IsMountUnlocked(row);
    bool MountForTrip(float distance, long now)
    {
        var step = mount.Plan(distance, settings.Mount, cond[ConditionFlag.Mounted], cond[ConditionFlag.InCombat],
            ce.Imminent, cond[ConditionFlag.Casting], now);
        if (step == MountStep.Move) return false;
        travel.Stop();
        state = "탑승 대기";
        if (step == MountStep.Wait) return true;
        var info = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
        uint chosen = settings.MountId;
        var summon = Summon.Resolve(chosen, MountUnlocked);
        if (!summon.HasValue || (info != null && info->MountsAndOrnamentsDisabled))
        {
            mount.Finish();
            return false;
        }
        var am = ActionManager.Instance();
        var type = chosen == 0 ? ActionType.GeneralAction : ActionType.Mount;
        mount.Record(am != null && am->GetActionStatus(type, summon.Value) == 0 &&
            am->UseAction(type, summon.Value), now);
        return true;
    }
    void ResetAdvance()
    {
        advance.Reset(); entry.Reset(); blockedStep = null; ridePreview.Reset();
        movingAhead = 0;
        upcomingName = "";
    }
    void MoveAhead(Vector3 pos, long now)
    {
        if (!settings.Advance || !advance.CanMove(selected, cond[ConditionFlag.InCombat], ce.Imminent))
        {
            travel.Stop();
            if (movingAhead != 0) { mount.Reset(); movingAhead = 0; }
            state = ce.Imminent ? "비상 교전 입장 대기" : Rules.Arrived(pad!, pos)
                ? $"{pad!.Area}구역 에테라이트 · 돌발 대기" : "돌발 대기";
            return;
        }
        var goal = advance.Next;
        if (movingAhead != goal.Id)
        {
            travel.Stop();
            staging.Reset();
            movingAhead = goal.Id;
            mount.Reset();
        }
        float distance = Arrival.Horizontal(pos, goal.Position);
        var threats = Threats(Hostiles(), pos, now);
        if ((distance <= 12 || staging.AtAlternate(pos)) && EntryPlan.CanLand(pos, threats, radius))
        {
            travel.Stop(); state = "예정 위치 도착 · 시작 대기"; return;
        }
        if (!staging.TrySafeGoal(pos, goal.Position, 30, threats, radius, out var approachPoint))
        {
            travel.Stop(); advance.Drop(goal.Id); movingAhead = 0; mount.Reset();
            state = "예정 위치 주변 혼잡 · 실제 돌발 대기"; return;
        }
        if (MountForTrip(Arrival.Horizontal(pos, approachPoint), now)) return;
        state = "다음 돌발로 미리 이동 중";
        if (!travel.Go(pos, approachPoint, threats, radius, now))
        {
            // A speculative route must never block the actual skirmish.
            advance.Drop(goal.Id);
            movingAhead = 0; mount.Reset();
            state = "미리 이동 실패 · 실제 돌발 대기";
        }
    }
    void EnterField(Vector3 pos, Vector3 center, float extent, List<Threat> threats, long now, Vector3? landingPoint = null)
    {
        if (GoDirect(now)) { threats = []; landingPoint = null; }
        float remaining = Arrival.Horizontal(pos, center);
        var goal = landingPoint.GetValueOrDefault();
        if (!landingPoint.HasValue && !entry.TrySafeGoal(pos, center, extent, threats, radius, out goal))
        {
            travel.EntryBlocked(now);
            travel.Stop(); continuation.Reset(); shortLeg = null;
            state = "주변 몬스터를 피해 진입 지점 탐색 중";
            if (emptySince == 0) emptySince = now;
            if (!encounter.Joined && now - emptySince >= 4000) LeaveField(now, true);
            return;
        }
        if (shortLeg is Vector3 via)
        {
            float distance = Vector3.Distance(pos,via);
            if (!encounter.Joined && remaining > extent + 8 && distance > 1.6f &&
                !Detours.Unsafe(via, threats, radius) && travel.Go(pos, via, threats, radius, now, strict: true, shortDetour: true))
            {
                if (distance < 22 && !continuation.Pending && services.Ready &&
                    Travel.FirstRisk(via,goal,[goal],threats,radius) == null)
                    continuation.Ready(services,via,[(selected,goal)],now);
                if (distance < 12 && continuation.Path(selected,via,goal,now,4000) is { } nextPath &&
                    travel.Extend(pos,via,goal,nextPath,threats,radius,now))
                {
                    shortLeg = null; continuation.Reset();
                    return;
                }
                state = "짧은 우회 이동 · " + state;
                return;
            }
            if (distance <= 1.6f) continuation.Handoff(travel,selected,pos,goal,now,4000);
            else travel.Stop();
            shortLeg = null; continuation.Reset();
        }
        if (Vector3.Distance(pos, goal) <= 2.5f && EntryPlan.CanLand(pos, threats, radius))
        {
            travel.Stop();
            if (emptySince == 0) emptySince = now;
            state = "돌발 참가 ID 확인 중";
            if (now - emptySince < 900) return;
        }
        else
        {
            emptySince = 0;
            if (travel.Go(pos, goal, threats, radius, now, strict: remaining < extent + 30)) return;
            if (GoDirect(now)) return;
            if (!encounter.Joined && remaining <= extent + 12 && services.Ready &&
                entry.TryRim(pos, center, extent, goal, threats, radius, services.Snap, out var rim) &&
                travel.Go(pos, rim, threats, radius, now, strict: true, shortDetour: true))
            {
                landing.Reset();
                state = "돌발 가장자리로 진입 · " + state;
                return;
            }
            if (!encounter.Joined && remaining > extent + 12 && legAttempts < 2 && services.Ready &&
                Detours.Step(pos, goal, threats, radius, travel.PreferredSide(pos,goal,now,legAttempts++), services.Snap) is Vector3 step &&
                travel.Go(pos, step, threats, radius, now, strict: true, shortDetour: true))
            {
                shortLeg = step;
                state = "진입 경로 변경 · " + state;
                return;
            }
        }
        travel.Stop();
        emptySince = 0;
        landing.Reset();
        if (!entry.Retry()) LeaveField(now, true);
        else state = "돌발 안쪽 경로 재탐색";
    }
    bool InSkirmish()
    {
        // A chosen destination, mob farming and ordinary field aggro do not
        // count as participating. A finished row overrides a stale local ID.
        ushort local = CurrentFate();
        if (local == 0) return false;
        var row = fates.FirstOrDefault(f => f.FateId == local);
        return CeAdmission.Fighting(local, selected, encounter.Joined, row == null ? null :
            row.State == FateState.Running && row.Progress < 100);
    }
    static ushort CurrentFate()
    {
        var manager = FateManager.Instance();
        return manager == null ? (ushort)0 : Arrival.Current(manager->GetCurrentFateId(),
            manager->CurrentFate == null ? (ushort)0 : manager->CurrentFate->FateId);
    }
    void Field(Vector3 pos, long now)
    {
        var chain = activeFarm;
        if (chain != null && !settings.JoinFarmChain)
        {
            Farm(chain, pos, now);
            return;
        }
        long utc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var rows = fates.Where(f => Sector.Fate(map, f.FateId) > 0).Select(f =>
            new SkirmishRow(f.FateId, f.State, f.Position, f.Radius, f.Progress,
                Selection.Remaining(f.TimeRemaining, f.StartTimeEpoch, f.Duration, utc), f.Name.TextValue)).ToArray();
        RunSkirmishes(pos, now, CurrentFate(), rows);
    }

    // Take one snapshot so that selection, diagnostics and movement all refer to
    // the same game frame, including a completion and a new start in one tick.
    sealed record SkirmishRow(ushort FateId, FateState State, Vector3 Position, float Radius,
        int Progress, int TimeRemaining, string Name)
    {
        public bool Located => Position != Vector3.Zero && float.IsFinite(Position.LengthSquared());
        public bool Live => State == FateState.Running && Progress < 100;
    }
    void ExplainWait(SkirmishRow[] rows, Vector3 pos, long now)
    {
        var row = rows.Where(f => f.Live || f.State == FateState.Preparing)
            .OrderBy(f => settings.Blocked.Contains(f.FateId)).ThenByDescending(f => f.Live)
            .ThenBy(f => Arrival.Horizontal(pos, f.Position)).FirstOrDefault();
        if (row == null)
        {
            var unknown = rows.FirstOrDefault(f => f.State is not (FateState.Ending or FateState.Ended or FateState.Failed) &&
                f.Progress < 100);
            if (unknown != null) state = $"{unknown.Name} · 시작 상태 확인 중 ({(int)unknown.State})";
            else if (!Rules.Arrived(pad!, pos)) state = $"{settings.Areas(map, pad!.Area).Label}구역 · 진행 중인 돌발 감지 안 됨";
            return;
        }
        string reason;
        if (settings.Blocked.Contains(row.FateId)) reason = "일반 돌발 설정에서 제외됨";
        else if (!row.Located) reason = "위치 정보 대기";
        else if (!row.Live) reason = "시작 준비 중";
        else if (selection.Deferred(row.FateId, now))
            reason = $"경로 재시도까지 {selection.RetrySeconds(row.FateId, now)}초";
        else
        {
            reason = row.Progress > settings.Limit ? $"진행률 {row.Progress}% · 최대 {settings.Limit}%" :
                $"남은 시간 {row.TimeRemaining}초 · 최소 {settings.MinTime}초";
            if (row.TimeRemaining != 0) filtered = row.FateId;
        }
        state = $"{row.Name} · {reason}";
    }
    void RunSkirmishes(Vector3 pos, long now, ushort local, SkirmishRow[] rows)
    {
        var chain = activeFarm;
        var areas = chain == null ? settings.Areas(map, pad!.Area) : Sectors.One(chain.Area);
        // A search change affects the next choice, never a fight already joined.
        if (selected != 0 && !areas.Contains(Sector.Fate(map, selected)) && !encounter.Joined && selected != local)
            LeaveField(now, false);
        rows = rows.Where(f => f.FateId == selected || areas.Contains(Sector.Fate(map, f.FateId))).ToArray();
        filtered = 0;
        rotation.Manual = settings.Manual;
        foreach (var row in rows)
            if (row.Live) pace.Observe(row.FateId,row.Progress,now);
        var list = rows.Where(f => f.Located).ToList();
        if (chain != null)
            list.RemoveAll(f => !FarmMode.Allows(chain, settings.JoinFarmChain, f.FateId, false));
        bool available = chain != null && farmWindow.Available(chain,
            list.Any(f => f.State is FateState.Preparing or FateState.Running), ChainOpen(chain), now);
        if (chain == null && settings.Advance)
        {
            sightings.Clear();
            foreach (var row in list)
            {
                var phase = row.State switch
                {
                    FateState.Preparing => Phase.Preparing,
                    FateState.Running => Phase.Running,
                    FateState.Failed => Phase.Failed,
                    FateState.Ended or FateState.Ending => Phase.Finished,
                    _ => Phase.Other
                };
                sightings.Add(new(row.FateId, row.Position, phase, row.Progress));
            }
            ushort last = advance.Next.Id;
            advance.ObserveSelected(map, areas, pos, sightings, settings.Blocked, selection, now, services.Resolve1617);
            if (last != advance.Next.Id) upcomingName = advance.Next.Id == 0 ? "" : ActivityName(advance.Next.Id, false);
        }
        else if (movingAhead != 0 || advance.Next.Id != 0)
        {
            if (movingAhead != 0) { travel.Stop(); mount.Reset(); }
            ResetAdvance();
        }
        list.RemoveAll(f => settings.Blocked.Contains(f.FateId));
        if (selected != 0 && settings.Blocked.Contains(selected)) { LeaveField(now, false); return; }
        if (selected != 0 && rows.Any(f => f.FateId == selected &&
            (f.Progress >= 100 || f.State is FateState.Ending or FateState.Ended or FateState.Failed)))
        {
            journal.Add("돌발",rows.First(f=>f.FateId==selected).Name + " 종료",now);
            LeaveField(now, false);
        }
        if (selected == 0)
        {
            var live = list.Where(f => f.Live)
                .Select(f => new Candidate(f.FateId, Vector3.Distance(pos, f.Position), f.Progress, f.TimeRemaining)).ToList();
            if (chain == null && overrideOnce != 0 && !live.Any(f => f.Id == local) &&
                live.Any(f => f.Id == overrideOnce && f.Seconds != 0) &&
                !selection.Deferred(overrideOnce, now)) selected = overrideOnce;
            overrideOnce = 0;
            bool compared = false;
            if (selected == 0 && chain == null && !live.Any(c=>c.Id==local) && live.Count>1)
            {
                var options = live.Where(c=>!selection.Deferred(c.Id,now) && c.Progress<=settings.Limit &&
                    (c.Seconds<0 || c.Seconds>=settings.MinTime)).OrderBy(c=>c.Distance+c.Progress*2.5f).ToList();
                if (options.Count>1)
                {
                    var points = options.Select(c=>(c.Id,list.First(f=>f.FateId==c.Id).Position)).ToList();
                    if (!preview.Ready(services,pos,points,now))
                    { state = "돌발 경로 비교 중"; return; }
                    var dangers = Threats(Hostiles(),pos,now);
                    var players = objects.OfType<IPlayerCharacter>().Where(p=>!p.IsDead && p.Address!=objects.LocalPlayer?.Address)
                        .Select(p=>p.Position).ToList();
                    live = options.Select(c=>
                    {
                        var row = list.First(f=>f.FateId==c.Id);
                        var path = preview.Path(c.Id,pos,row.Position,now) ?? [row.Position];
                        float distance = Math.Max(c.Distance,RoutePreview.Length(pos,path));
                        int near = players.Count(p=>Vector3.Distance(p,row.Position)<=row.Radius);
                        int risks = dangers.Count(t=>Travel.FirstRisk(pos,row.Position,path,[t],radius)!=null);
                        ushort follow = AdvancePlan.Successor(c.Id);
                        var route = c with { Distance=distance };
                        return route with { Adjustment=pace.Cost(route,near,risks,follow!=0 && !settings.Blocked.Contains(follow),now)
                            + (preview.NoPath(c.Id) ? 350 : 0) };
                    }).ToList();
                    compared = true;
                }
            }
            if (selected == 0) selected = selection.Pick(live, local, settings.Limit, settings.MinTime, now);
            if (selected != 0)
            {
                var choice = list.First(f=>f.FateId==selected);
                journal.Add("돌발",choice.Name + (compared ? " 선택 · 경로와 진행 속도 비교" : " 선택"),now);
                if (movingAhead != 0 && movingAhead != selected) { travel.Stop(); mount.Reset(); }
                if (compared) preview.Handoff(travel,selected,pos,choice.Position,now);
            }
            preview.Reset();
            if (selected == 0 && chain != null && available && !ce.Imminent)
            {
                Farm(chain, pos, now); return;
            }
            EndFarm();
            if (selected == 0)
            {
                MoveAhead(pos, now);
                if (chain == null && movingAhead == 0 && !ce.Imminent) ExplainWait(rows, pos, now);
                if (chain != null && !available && !ce.Imminent && movingAhead == 0)
                    state = "사냥 일시 중지 · 연계 교전 대기";
                return;
            }
            entry.Reset(); landing.Reset(); continuation.Reset();
            movingAhead = 0;
        }
        var fate = list.FirstOrDefault(f => f.FateId == selected);
        bool complete = fate != null && (fate.Progress >= 100 || fate.State is FateState.Ending or FateState.Ended or FateState.Failed);
        bool inside = fate != null && local == selected && fate.State == FateState.Running &&
            Arrival.Horizontal(pos, fate.Position) <= fate.Radius + 2;
        if (!encounter.Keep(fate?.State == FateState.Running, inside, complete, now))
        {
            LeaveField(now, false);
            return;
        }
        if (rotation.InField && !inside)
        {
            targets.Target = null;
            dodge.Update(settings.Dodge, float.PositiveInfinity, Danger(pos, fate?.Position), now);
            rotation.Track(false, fate != null, complete, now);
            if (dodge.Avoiding || ce.Imminent)
            { travel.Stop(); state = "돌발 재인식 대기"; return; }
        }
        if (fate == null || fate.State != FateState.Running)
        {
            travel.Stop(); state = "돌발 재인식 대기"; return;
        }
        if (now < retryApproach) { travel.Stop(); Guard(pos, now); return; }
        float distance = Arrival.Horizontal(pos, fate.Position);
        if (!inside && !encounter.Joined && !rotation.InField && MountForTrip(distance, now))
        {
            if (!ridePreview.Pending && services.Ready)
                ridePreview.Ready(services,pos,[(selected,fate.Position)],now);
            return;
        }
        if (ridePreview.Pending)
        {
            if (!inside) ridePreview.Handoff(travel,selected,pos,fate.Position,now,4000);
            ridePreview.Reset();
        }
        if (inside && !cond[ConditionFlag.Mounted] && settings.Manual && !rotation.InField)
        {
            // Clear stale targets before enabling Manual, even between spawn waves.
            if (targets.SoftTarget != null) targets.SoftTarget = null;
            if (targets.Target != null) targets.Target = null;
            rotation.Field(true, now);
        }
        if (inside && !cond[ConditionFlag.Mounted])
        {
            // Arrived on foot. Pulls inside the skirmish use the normal clearance again.
            direct = false;
            travel.ClearDetourFailures();
        }
        var mobs = Hostiles();
        bool yamatsumi = inside && Yamatsumi.Encounter(map, selected);
        var linked = yamatsumi ? LinkedKoja(mobs, fate.Position, fate.Radius + 3) : null;
        var threats = Threats(mobs, pos, now, linked: linked, engaging: inside || distance <= fate.Radius + 30);
        bool mounted = cond[ConditionFlag.Mounted];
        Vector3? landingPoint = null;
        if ((!inside || mounted) && !entry.Retried && distance <= fate.Radius + 55)
        {
            var visible = mobs.Where(m => m.CurrentHp > 0 && MobId(m) == selected &&
                    Arrival.Horizontal(m.Position, fate.Position) <= fate.Radius + 2 &&
                    ActionManager.CanUseActionOnTarget(142, (Obj*)m.Address))
                .Select(m => new EntryEnemy(m.GameObjectId,m.Position,m.HitboxRadius)).Take(40).ToList();
            landingPoint = landing.Pick(pos,fate.Position,fate.Radius,visible,threats,radius,now);
        }
        if (mounted)
        {
            bool close = inside && mobs.Any(m => MobId(m) == selected &&
                Arrival.Horizontal(pos, m.Position) <= 4 + m.HitboxRadius);
            bool land = landingPoint is Vector3 point ? close || Vector3.Distance(pos,point) <= 2.5f :
                EntryPlan.Dismount(distance, fate.Radius, close || entry.AtAlternate(pos));
            if (!land ||
                !EntryPlan.CanLand(pos, threats, radius))
            {
                state = "돌발 안쪽 진입 · " + fate.Name;
                EnterField(pos, fate.Position, fate.Radius, threats, now, landingPoint); return;
            }
            if (Dismount(now, !close && distance > 6 && travel.CanCoast(pos, threats, radius))) return;
        }
        if (inside)
        {
            bool interruptsEnabled = selected == 1738 && TankInterrupts && !ce.Imminent;
            if (interruptsEnabled) InterruptFamiliar(mobs, now);
            // Same enemy check RSR uses (Blizzard PvE, target legality only).
            var pick = mobs.Where(m => m.Address != 0 && m.CurrentHp > 0 &&
                (linked != null ? linked.Contains(m.GameObjectId) : Rules.Target(selected, local, MobId(m))) &&
                ActionManager.CanUseActionOnTarget(142, (Obj*)m.Address) &&
                Arrival.Horizontal(m.Position, fate.Position) <= fate.Radius + 3)
                .Select(m => (Mob: m, Route: PullRoute.Choose(pos, m.Position, m.HitboxRadius, fate.Position, fate.Radius, threats, radius)))
                .Where(x => x.Route.Risk < 3 || Arrival.Horizontal(pos, x.Mob.Position) <= x.Mob.HitboxRadius + 2.9f)
                .OrderBy(x => yamatsumi ? Yamatsumi.Priority(x.Mob.NameId, linked != null) : 0)
                .ThenBy(x => x.Route.Risk >= 2)
                .ThenByDescending(x => interruptsEnabled && FamiliarCasting(x.Mob))
                .ThenByDescending(x => x.Mob.GameObjectId == targets.Target?.GameObjectId)
                .ThenBy(x => x.Route.Risk)
                .ThenBy(x => Arrival.Horizontal(pos, x.Mob.Position)).FirstOrDefault();
            var aim = pick.Mob;
            if (targets.SoftTarget is { } soft && soft.GameObjectId != aim?.GameObjectId) targets.SoftTarget = null;
            if (targets.Target?.GameObjectId != aim?.GameObjectId) targets.Target = aim;
            if (aim != null || rotation.InField) rotation.Field(true, now);
            if (rotation.InField && objects.LocalPlayer is { } self) defense.Update(settings.Defense, cond[ConditionFlag.InCombat], self.CurrentHp, self.MaxHp, settings.DefenseHp, now, services.RequestDefense);
            state = aim == null ? "돌발 대상 대기" : linked != null ? "세살신 보호 연결 · " + aim.Name.TextValue : aim.Name.TextValue;
            if (aim == null)
            {
                bool yieldMove = dodge.Update(settings.Dodge, float.PositiveInfinity, Danger(pos, fate.Position), now);
                chase.Reset(); approach.Reset();
                if (!entry.AtAlternate(pos) && Arrival.Search(distance, yieldMove, ce.Imminent))
                {
                    state = "하차 후 돌발 안쪽 탐색 · " + fate.Name;
                    EnterField(pos, fate.Position, fate.Radius, threats, now, landingPoint);
                    return;
                }
                travel.Stop();
                if (yieldMove || ce.Imminent) { emptySince = 0; state = yieldMove ? "범위 공격 회피 중" : "비상 교전 입장 대기"; return; }
                state = "현재 돌발 유지 · 다음 대상 대기";
                return;
            }
            emptySince = 0; entry.Reset();
            float gap = Arrival.Horizontal(pos, aim.Position) - aim.HitboxRadius;
            if (targets.Target?.GameObjectId != aim.GameObjectId) { chase.Reset(); travel.Stop(); return; }
            bool danger = pick.Route.Risk > 0 ? Danger(pos, pick.Route.Point) : Danger(pos, aim.Position, aim.HitboxRadius);
            bool fallback = approach.NeedsPath(aim.GameObjectId, pos, gap, danger || dodge.Avoiding, now);
            bool cautious = pick.Route.Risk > 0;
            if (dodge.Update(settings.Dodge, fallback || cautious ? float.PositiveInfinity : gap, danger, now))
            {
                chase.Reset(); travel.Stop(); return;
            }
            if (fallback) state = "대상 재접근 · " + aim.Name.TextValue;
            if (pick.Route.Risk < 3 && chase.Follow(aim.GameObjectId, gap))
            {
                if (cautious) state = "일반 몬스터 우회 · " + aim.Name.TextValue;
                if (!travel.Go(pos, pick.Route.Point, threats, radius, now, strict: true)) LeaveField(now, true);
            }
            else travel.Stop();
            return;
        }
        state = (distance < fate.Radius + 8 ? "돌발 안쪽 진입 · " : direct ? "우회 없이 이동 · " : "이동 · ") + fate.Name;
        EnterField(pos, fate.Position, fate.Radius, threats, now, landingPoint);
    }
}
