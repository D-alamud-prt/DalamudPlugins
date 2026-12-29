using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using Lumina.Excel.Sheets;
using FateState = Dalamud.Game.ClientState.Fates.FateState;

namespace BozjaKR;

// BozjaKR_NoT 추가 기능 (2026-12-30)
// - '시크족과 재회하다' 참여 중 로스트 리플렉트 유지
// - 리레이즈 효과가 없으면 로스트 보관함의 저항군용 리레이저 사용
public unsafe partial class Plugin
{
    readonly LostPlan lost = new();
    string reflectStatus = "대기", reraiserStatus = "대기";

    // Called every frame while the helper runs: the end of a GCD is easy to miss at the 100 ms cadence.
    void SupportWithLost(IPlayerCharacter me, long now)
    {
        try { if (settings.AutoReflect) KeepReflect(me, now); }
        catch (Exception e) { reflectStatus = "확인 실패 · " + e.Message; lost.ReflectNext = now + 5000; }
        try { if (settings.AutoReraiser) KeepReraise(me, now); }
        catch (Exception e) { reraiserStatus = "확인 실패 · " + e.Message; lost.ItemNext = now + 5000; }
    }

    void KeepReflect(IPlayerCharacter me, long now)
    {
        if (now < lost.ReflectNext) return;
        if (map != 975 || CurrentFate() != LostPlan.SikhFate ||
            !fates.Any(f => f.FateId == LostPlan.SikhFate && f.State == FateState.Running && f.Progress < 100))
        { reflectStatus = "대기"; lost.ReflectNext = now + 200; return; }
        if (cond[ConditionFlag.Mounted]) { reflectStatus = "대기 · 하차 후 사용"; return; }

        float? left = null;
        foreach (var s in me.StatusList)
            if (s.StatusId == LostPlan.ReflectStatus) left = Math.Max(left ?? 0, Math.Abs(s.RemainingTime));
        if (!LostPlan.Refresh(left, settings.ReflectRefresh)) { reflectStatus = "효과 유지 중"; return; }

        var duty = DutyActionManager.GetInstanceIfReady();
        int slot = duty == null ? -1 : duty->ActionId[0] == LostPlan.Reflect ? 0 : duty->ActionId[1] == LostPlan.Reflect ? 1 : -1;
        if (slot < 0) { reflectStatus = "임무 기술 칸에 로스트 리플렉트가 없습니다"; return; }
        if (duty->CurCharges[slot] == 0) { reflectStatus = "남은 횟수 없음"; return; }

        reflectStatus = "사용 대기";
        var am = ActionManager.Instance();
        if (am == null) return;
        int group = am->GetRecastGroup((int)ActionType.Action, LostPlan.Reflect);
        var recast = am->GetRecastGroupDetail(group);
        float wait = recast == null || !recast->IsActive ? 0 : Math.Max(0, recast->Total - recast->Elapsed);
        if (wait > LostPlan.QueueWindow) return;
        if (am->ActionQueued)
        {
            if (am->QueuedActionId == LostPlan.Reflect) return;
            // RSR fills the queue first almost every time. Give up only a queued GCD; leave abilities alone.
            if (am->GetRecastGroup((int)am->QueuedActionType, am->QueuedActionId) != group) return;
            am->ActionQueued = false;
        }
        am->UseAction(ActionType.Action, LostPlan.Reflect, me.GameObjectId);
        lost.ReflectNext = now + 60;
    }

    void KeepReraise(IPlayerCharacter me, long now)
    {
        if (now < lost.ItemNext) return;
        foreach (var s in me.StatusList)
            if (s.StatusId != 0 && LostPlan.Reraise(s.StatusId, s.GameData.ValueNullable?.Name.ToString() ?? ""))
            { reraiserStatus = "효과 유지 중"; lost.ItemNext = now + 500; return; }

        var director = PublicContentBozja.GetInstance();
        var bozja = PublicContentBozja.GetState();
        if (director == null || bozja == null) { reraiserStatus = "보관함 정보 대기"; lost.ItemNext = now + 1000; return; }
        var sheet = data.GetExcelSheet<MYCTemporaryItem>();
        int index = -1;
        for (int i = 0; i < bozja->HolsterActions.Length && index < 0; i++)
            if (bozja->HolsterActions[i] is var row && row != 0 &&
                sheet.GetRowOrDefault(row)?.Action.RowId == LostPlan.Reraiser) index = i;
        if (index < 0) { reraiserStatus = "로스트 보관함에 리레이저가 없습니다"; lost.ItemNext = now + 1000; return; }

        reraiserStatus = "사용 대기";
        var am = ActionManager.Instance();
        if (am == null || am->AnimationLock > 0 || me.IsCasting || cond[ConditionFlag.Casting] ||
            cond[ConditionFlag.Mounted] || cond[ConditionFlag.Mounting] || cond[ConditionFlag.Jumping] ||
            cond[ConditionFlag.OccupiedInQuestEvent] || cond[ConditionFlag.OccupiedInEvent]) return;
        // An accepted request needs time to show up as a status. Never spend a second item on a late update.
        bool sent = director->UseFromHolster((uint)index, 0);
        lost.ItemNext = now + (sent ? LostPlan.ItemHold : 1000);
        if (sent) { reraiserStatus = "사용함"; journal.Add("전투", "리레이저 사용", now); }
    }

    void DrawReflectOption()
    {
        ImGuiIndent(true);
        try
        {
            dirty |= ImGui.Checkbox(
                ControlLabel("참여 중 로스트 리플렉트 자동 사용", "AutoReflect"), ref settings.AutoReflect);
            if (!settings.AutoReflect) return;
            SliderWidth("재사용 시점");
            dirty |= ImGui.SliderInt("재사용 시점", ref settings.ReflectRefresh, 0, 10, "%d초 남았을 때");
            settings.ReflectRefresh = Math.Clamp(settings.ReflectRefresh, 0, 10);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0이면 효과가 끝난 뒤에 다시 사용합니다. 기본 지속 시간이 10초라 10으로 두면 쉬지 않고 사용합니다.");
            ImGui.TextDisabled("로스트 리플렉트 · " + (run ? reflectStatus : "대기"));
        }
        finally { ImGuiIndent(false); }
    }
    static void ImGuiIndent(bool on)
    {
        float width = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X;
        if (on) ImGui.Indent(width);
        else ImGui.Unindent(width);
    }
    void DrawReraiserOption()
    {
        dirty |= ImGui.Checkbox(ControlLabel("리레이저 자동 사용", "AutoReraiser"), ref settings.AutoReraiser);
        if (!settings.AutoReraiser) return;
        ImGui.TextWrapped("내 버프에 리레이즈 효과가 없으면 로스트 보관함의 리레이저를 사용합니다. 비상 교전에서도 작동합니다.");
        ImGui.TextDisabled("리레이저 · " + (run ? reraiserStatus : "대기"));
    }

    // First launch only: carry over the original plugin's settings.
    static void ImportOriginal(Dalamud.Plugin.IDalamudPluginInterface api)
    {
        try
        {
            var mine = api.ConfigFile;
            if (mine?.DirectoryName == null || mine.Exists) return;
            var original = Path.Combine(mine.DirectoryName, "BozjaKR.json");
            if (File.Exists(original)) File.WriteAllText(mine.FullName, LostPlan.Retype(File.ReadAllText(original)));
        }
        catch { }
    }
}
