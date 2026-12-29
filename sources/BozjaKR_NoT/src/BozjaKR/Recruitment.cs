using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
namespace BozjaKR;

unsafe sealed class Recruitment(IGameGui gui)
{
    public string Info = "";
    public bool Pending => selected != 0 || Imminent;
    public bool Imminent { get; private set; }
    long next, until, arrivingUntil;
    public bool Entering(long now) => lastRequest == Request.Enter && now < arrivingUntil;
    string name = "";
    Request lastRequest;
    Requests requests = new();
    readonly RecruitmentWatch watch = new();
    public void Reset() { watch.Reset(); next = until = arrivingUntil = missingSince = 0; selected = 0; Imminent = false; Info = name = ""; lastRequest = Request.None; requests = new(); }
    public static bool Confirm(IGameGui gui, Func<string, bool> matches)
    {
        var box = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (box == null || !box->IsVisible || box->PromptText == null || box->YesButton == null || !box->YesButton->IsEnabled) return false;
        if (!matches(box->PromptText->NodeText.ToString())) return false;
        box->FireCallbackInt(0);
        return true;
    }

    ushort selected;
    long missingSince;
    static void Collect(AtkUldManager* manager, nint group, List<Widget> labels, List<Widget> buttons, HashSet<nint> visited, int depth = 0)
    {
        if (depth > 5 || manager == null || manager->NodeList == null || manager->NodeListCount > 1024) return;
        for (int i = 0; i < manager->NodeListCount && visited.Count < 1024; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !visited.Add((nint)node) || !node->IsVisible()) continue;
            nint parent = group != 0 ? group : (nint)node->ParentNode;
            var text = node->GetAsAtkTextNode();
            if (text != null) { labels.Add(new(text->NodeText.ToString(), (nint)node, parent, Y: node->ScreenY)); continue; }
            var component = node->GetAsAtkComponentNode();
            if (component == null || component->Component == null) continue;
            var button = node->GetAsAtkComponentButton();
            if (button != null)
            {
                if (button->ButtonTextNode != null)
                    buttons.Add(new(button->ButtonTextNode->NodeText.ToString(), (nint)node, parent, button->IsEnabled, node->ScreenY));
                continue;
            }
            Collect(&component->Component->UldManager, (nint)node, labels, buttons, visited, depth + 1);
        }
    }
    static bool Click(AtkResNode* node)
    {
        var ev = node->AtkEventManager.Event;
        for (int i = 0; i < 24 && ev != null; i++, ev = ev->NextEvent)
        {
            if (ev->State.EventType is not (AtkEventType.MouseClick or AtkEventType.ButtonClick)) continue;
            AtkEventDispatcher.Event click = default;
            click.State.EventType = ev->State.EventType;
            node->DispatchEvent(&click);
            return true;
        }
        return false;
    }
    void ConfirmedEntry(long now)
    {
        requests.Sent(selected, Request.Enter, now);
        watch.Delay(now + 3000);
        until = 0; arrivingUntil = now + 14000;
        Info = name + " · 입장 확인 완료 · 전장 이동 대기";
    }

    public bool Poll(uint map, long now, IReadOnlySet<ushort> blocked, SummonChain? farm, bool inSkirmish)
    {
        if (selected != 0 && blocked.Contains(selected)) Reset();
        Imminent = false;
        if (now < until)
        {
            if (Confirm(gui, s => Requests.Matches(s, name, lastRequest)))
            {
                until = 0;
                if (lastRequest == Request.Enter) ConfirmedEntry(now);
            }
            if (lastRequest == Request.Enter) return true;
        }
        var agent = AgentMycBattleAreaInfo.Instance();
        if (agent == null) { Info = "모집창 대기"; return false; }
        var events = DynamicEventContainer.GetInstance();
        bool active = false, stillRegistering = false;
        Dictionary<ushort, uint> timers = [];
        if (events != null)
        {
            foreach (ref var ev in events->Events)
            {
                if (!FarmMode.Allows(farm, true, ev.DynamicEventId, true) || blocked.Contains(ev.DynamicEventId) || !Rules.Regular(map, ev.DynamicEventId) || ev.State is not (DynamicEventState.Register or DynamicEventState.Warmup)) continue;
                active = true;
                if (ev.DynamicEventId == watch.Id && ev.State == DynamicEventState.Register) stillRegistering = true;
                if (ev.State == DynamicEventState.Warmup)
                {
                    var remaining = ev.StartTimestamp - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    timers[ev.DynamicEventId] = remaining is > 0 and <= 180 ? (uint)remaining : ev.SecondsLeft;
                }
            }
        }
        List<Offer> rows = [];
        var data = agent->MycDynamicEventData;
        if (data != null && data->Count is > 0 and <= 3)
        {
            foreach (ref var row in data->Array)
            {
                if (row.Id == 0 || row.State == MycDynamicEventState.None) continue;
                bool commence = row.State == MycDynamicEventState.Commence;
                uint seconds = commence ? CeAdmission.Seconds(row.TimeLeft, timers.GetValueOrDefault(row.Id)) : row.TimeLeft;
                rows.Add(new(row.Id, row.Name.ToString(), row.State == MycDynamicEventState.Register,
                    commence, seconds, inSkirmish));
            }
            if (rows.Count != data->Count) rows.Clear();
        }
        var chosen = RecruitmentPlan.Choose(map, rows, selected, blocked, farm);
        // Some clients clear the agent rows when the player closes the window.
        // Keep the subscription while the live event is still recruiting.
        if (watch.Waiting && stillRegistering && chosen.Id == 0)
        {
            missingSince = 0;
            Info = name + (watch.Confirmed ? " · 신청 완료" : " · 신청 확인 중");
            return false;
        }
        if (chosen.Id == 0 || (chosen.Register && timers.ContainsKey(chosen.Id)))
        {
            if (missingSince == 0) missingSince = now;
            if (now - missingSince > 5000) { selected = 0; watch.Reset(); }
            Info = active ? "모집 정보 확인 중" : "모집 대기";
            if (active && now >= next)
            {
                var ui = RaptureAtkUnitManager.Instance();
                var existing = ui == null ? null : ui->GetAddonById((ushort)agent->GetAddonId());
                if (existing == null || !existing->IsVisible) agent->Show();
                next = now + 1500;
            }
            return false;
        }
        missingSince = 0;
        bool join = chosen.Ready;
        Imminent = join;
        watch.Observe(chosen);
        Info = watch.Status;
        if (!watch.Due(now)) return false;
        var action = requests.Decide(map, rows.Count, chosen.Id, chosen.Register, chosen.Enter, chosen.Seconds, now, chosen.InSkirmish);
        if (action == Request.None && !chosen.Register) return false;
        var dialog = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (dialog != null && dialog->IsVisible)
        {
            if (action != Request.Enter || !join || !Confirm(gui, s => Requests.EntryPrompt(s, chosen.Name))) return false;
            selected = chosen.Id; name = chosen.Name; lastRequest = Request.Enter;
            watch.Sent(now);
            ConfirmedEntry(now);
            return true;
        }
        var units = RaptureAtkUnitManager.Instance();
        if (units == null) return false;
        var window = units->GetAddonById((ushort)agent->GetAddonId());
        if (window == null || !window->IsVisible)
        {
            if (watch.OpenIfHidden(now)) agent->Show();
            return false;
        }
        List<Widget> labels = [], buttons = [];
        Collect(&window->UldManager, 0, labels, buttons, []);
        if (watch.Read(rows, labels, buttons))
        {
            selected = chosen.Id; name = chosen.Name;
            lastRequest = Request.None; until = 0;
            Info = watch.Status;
            return false;
        }
        // An acknowledgment can arrive during the duplicate request cooldown.
        // Inspect passively without clicking until the cooldown expires.
        if (action == Request.None) { watch.Delay(now + 400); return false; }
        nint node = RecruitmentPlan.Pick(action, chosen, rows, labels, buttons);
        if (node == 0 || !Click((AtkResNode*)node))
        {
            string reason = node != 0 ? "클릭 이벤트 확인 불가" :
                RecruitmentPlan.Pick(action,chosen,rows,labels,buttons.Select(b=>b with { Enabled=true }).ToList())!=0
                ? "버튼 비활성" : buttons.Count == 0 ? "버튼 표시 대기" :
                join && buttons.Any(b => RecruitmentPlan.Clean(b.Text) == "전투입장") ? "교전 이름과 버튼 위치 확인 필요" : "대상 버튼 식별 불가";
            watch.Unavailable(now,(join ? "입장 " : "신청 ") + reason);
            Info = watch.Status;
            return false;
        }
        name = chosen.Name;
        selected = chosen.Id;
        lastRequest = action;
        requests.Sent(selected, action, now);
        watch.Sent(now); until = now + 2200;
        if (join) arrivingUntil = now + 14000;
        Info = join ? "입장 요청 · " + name : watch.Status;
        return join;
    }
}
