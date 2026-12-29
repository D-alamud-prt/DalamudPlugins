using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Obj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace BozjaKR;

public unsafe partial class Plugin
{
    readonly ProofTrade proofs = new();
    long readProofAt, clickProofAt, quietSince;
    string proofStatus = "", proofChoice = "", proofExit = "", proofName = "";

    void ResetProofs()
    {
        if (proofs.Actor != 0 && targets.Target?.GameObjectId == proofs.Actor) targets.Target = null;
        proofs.Reset();
        readProofAt = clickProofAt = quietSince = 0;
        proofStatus = "";
    }
    bool HaltProofs(string message)
    {
        Stop();
        state = "인증서 교환 중단 · " + message;
        Show();
        return true;
    }
    void LoadCouncilorText()
    {
        if (proofChoice.Length > 0) return;
        // The custom dialogue sheet stores keys in column 0 and localized text in 1.
        // Use the client's labels instead of selecting row 0 in the live menu.
        try
        {
            var sheet = data.GetExcelSheet<RawRow>(name: "custom/007/CtsMycMedal_00719");
            proofChoice = sheet.GetRow(3).ReadStringColumn(1).ExtractText();
            proofExit = sheet.GetRow(6).ReadStringColumn(1).ExtractText();
        }
        catch (Exception) { /* Korean fallback for clients without custom sheets. */ }
        if (string.IsNullOrWhiteSpace(proofChoice)) proofChoice = "전과 인증서 교환";
        proofName = data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(13990)?.Text.ExtractText() ?? "전과 인증서";
    }
    bool HandleProofs(Vector3 pos, long now)
    {
        if (!settings.ExchangeProofs) return false;
        if (!proofs.Active && now < readProofAt) return false;
        readProofAt = now + 1000;
        if (proofs.Expired(now)) return HaltProofs("시간 초과 · 의정관 대화와 전과를 확인하세요");
        var info = PublicContentBozja.GetState();
        if (info == null)
        {
            if (proofs.Active) travel.Stop();
            return proofs.Active;
        }
        uint amount = info->CurrentExperience;
        if (!proofs.Active)
        {
            proofStatus = $"전과 {amount:N0} / 20,000,000";
            if (amount < ProofTrade.Cost) return false;
            if (map != ProofTrade.Zone) { proofStatus += " · 자트노르에서 교환 가능"; return false; }
            bool unlocked = QuestManager.IsQuestComplete(ProofTrade.Unlock);
            if (!unlocked) { proofStatus += " · 의정관 교환 미해금"; return false; }
            if (!ProofTrade.CanStart(map, amount, settings.ExchangeProofs, unlocked, cond[ConditionFlag.InCombat],
                selected != 0, ce.Pending, now < travelWait || returning))
            {
                proofStatus += " · 교환 대기";
                return false;
            }
            if (DialogueVisible() || cond[ConditionFlag.OccupiedInEvent] || cond[ConditionFlag.OccupiedInQuestEvent]) return false;
            EndFarm(); ResetAdvance(); travel.Stop(); mount.Reset();
            rotation.Set(Mode.Off);
            proofs.Start(now);
            transfers.Reset(); campRoute.Reset();
            home = away = returning = false;
            travelWait = confirmUntil = 0;
        }
        if (proofs.Talking)
        {
            if (cond[ConditionFlag.InCombat]) return HaltProofs("전투 중");
            return CouncilorDialogue(amount, now);
        }
        if (amount < ProofTrade.Cost)
        {
            ResetProofs(); travel.Stop(); home = true;
            return true;
        }
        if (cond[ConditionFlag.InCombat] || ce.Pending)
        {
            travel.Stop(); state = "교전 종료 후 인증서 교환"; return true;
        }
        if (!Rules.AtBase(map, pos))
        {
            ReturnHome(pos, now);
            return true;
        }
        returning = away = false;
        travelWait = confirmUntil = 0;
        var npc = objects.FirstOrDefault(o => o.ObjectKind == ObjectKind.EventNpc &&
            o.BaseId == ProofTrade.Councilor && o.Address != 0 && o.IsTargetable);
        if (npc == null) { travel.Stop(); state = "진지 의정관 확인 중"; return true; }
        var offset = pos - npc.Position;
        if (offset.Length() > 3.4f)
        {
            state = "전과 인증서 · 의정관에게 이동 중";
            offset.Y = 0;
            var direction = offset.LengthSquared() < .01f ? Vector3.UnitX : Vector3.Normalize(offset);
            var goal = npc.Position + direction * 2.1f;
            if (MountForTrip(Arrival.Horizontal(pos, goal), now)) return true;
            if (!travel.Go(pos, goal, [], 0, now))
                return HaltProofs("의정관에게 접근할 수 없습니다");
            return true;
        }
        travel.Stop();
        if (Dismount(now)) return true;
        if (DialogueVisible() || cond[ConditionFlag.OccupiedInEvent] || cond[ConditionFlag.OccupiedInQuestEvent])
            return HaltProofs("다른 대화창이 열려 있습니다");
        LoadCouncilorText();
        var system = TargetSystem.Instance();
        if (system == null || !proofs.BeginTalk(npc.BaseId, npc.GameObjectId, now)) return HaltProofs("의정관 확인 실패");
        targets.Target = npc;
        system->InteractWithObject((Obj*)npc.Address, true);
        clickProofAt = now + 500;
        state = "의정관 · 전과 인증서 교환";
        return true;
    }

    bool DialogueVisible()
    {
        var talk = gui.GetAddonByName<AddonTalk>("Talk");
        var menu = gui.GetAddonByName<AddonSelectString>("SelectString");
        var box = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        return (talk != null && talk->IsVisible) || (menu != null && menu->IsVisible) || (box != null && box->IsVisible);
    }

    void FinishExchange(uint amount, long now)
    {
        if (proofs.Step != ProofStep.Done) return;
        ResetProofs();
        home = true; transfers.Reset(); campRoute.Reset();
        travelWait = confirmUntil = 0;
        readProofAt = now + 5000;
        proofStatus = $"인증서 3장 교환 완료 · 남은 전과 {amount:N0}";
        state = $"{pad!.Area}구역 복귀 준비";
    }

    bool CouncilorDialogue(uint amount, long now)
    {
        bool done = proofs.Observe(amount);
        if (now < clickProofAt) return true;
        var events = EventFramework.Instance();
        bool ours = events != null && (events->EventState1.EventId.Id == ProofTrade.Dialogue ||
            events->EventState2.EventId.Id == ProofTrade.Dialogue);
        if (!DialogueVisible())
        {
            if (!done || cond[ConditionFlag.OccupiedInEvent] || cond[ConditionFlag.OccupiedInQuestEvent])
            { quietSince = 0; return true; }
            if (quietSince == 0) quietSince = now;
            if (now - quietSince < 600) return true;
            FinishExchange(amount, now);
            return true;
        }
        quietSince = 0;
        if (!ours) return true;
        clickProofAt = now + 500;
        var box = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (box != null && box->IsVisible)
        {
            if (proofs.Step != ProofStep.Prompt) return true;
            if (box->PromptText == null || box->YesButton == null || !box->YesButton->IsEnabled) return true;
            string prompt = box->PromptText->NodeText.ToString();
            if (!proofs.Confirm(prompt, proofName, amount)) return HaltProofs("교환 금액과 인증서 수량을 확인할 수 없습니다");
            box->FireCallbackInt(0);
            state = "전과 차감 확인 중";
            return true;
        }
        var menu = gui.GetAddonByName<AddonSelectString>("SelectString");
        if (menu != null && menu->IsVisible)
        {
            if (!done && proofs.Step != ProofStep.Menu) return true;
            var list = menu->PopupMenu.PopupMenu;
            if (list.EntryNames == null || list.EntryCount is < 1 or > 12) return true;
            var names = new string[list.EntryCount];
            for (int i = 0; i < names.Length; i++)
            {
                var ptr = list.EntryNames[i].Value;
                if (ptr == null) return true;
                names[i] = MemoryHelper.ReadSeStringNullTerminated((nint)ptr).TextValue;
            }
            int index = done ? ProofTrade.FindChoice(names, proofExit) : proofs.Choose(names, proofChoice);
            if (index < 0) return HaltProofs("의정관 메뉴를 확인할 수 없습니다");
            menu->FireCallbackInt(index);
            return true;
        }
        var talk = gui.GetAddonByName<AddonTalk>("Talk");
        var stage = AtkStage.Instance();
        if (talk != null && talk->IsVisible && stage != null)
        {
            AtkEvent ev = default;
            ev.Listener = (AtkEventListener*)talk;
            ev.Target = &stage->AtkEventTarget;
            ev.State.StateFlags = (AtkEventStateFlags)132;
            AtkEventData input = default;
            talk->ReceiveEvent(AtkEventType.MouseDown, 0, &ev, &input);
            talk->ReceiveEvent(AtkEventType.MouseClick, 0, &ev, &input);
            talk->ReceiveEvent(AtkEventType.MouseUp, 0, &ev, &input);
        }
        return true;
    }
}
