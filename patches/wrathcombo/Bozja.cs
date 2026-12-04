using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.GameFunctions;
using WrathCombo.Data;
using static WrathCombo.CustomComboNS.Functions.CustomComboFunctions;
using static WrathCombo.CustomComboNS.Functions.Jobs;
using ContentHelper = ECommons.GameHelpers;
using IntendedUse = ECommons.ExcelServices.TerritoryIntendedUseEnum;
using WrathCombo.Extensions;
using WrathCombo.CustomComboNS;
using WrathCombo.Core;

namespace WrathCombo.Combos.PvE;

// D-alamud-prt 패치판 (DalamudPlugins/patches/wrathcombo/Bozja.cs 로 덮어씀)
// - 탱커 / 힐러 / 딜러 별로 보즈야 옵션 구간을 나누고, 로스트 액션 전부를 옵션으로 넣었다.
// - 로스트 액션마다 "특정 돌발/비상 임무에서만 사용" 목록을 둘 수 있다 (Bozja_Config.cs EventFilter).
// - 델루브룸 레기나이(지역 용도가 대규모 레이드)에서도 동작하게 IsInBozja 를 고쳤다.
internal static partial class Bozja
{
    /// 델루브룸 레기나이 (일반·영웅) — 지역 용도가 Bozja 가 아니라 따로 넣음
    private static readonly HashSet<uint> DelubrumTerritories = [936, 937];

    /// 보즈야 옵션을 쓰는 곳: 남부 보즈야 전선·자트노르 고원(지역 용도 Bozja) 과 델루브룸 레기나이만.
    /// (예전엔 "필드 레이드" 전부였는데, 다른 인스턴스에서도 켜지는 문제가 있었음)
    public static bool IsInBozja
    {
        get
        {
            try
            {
                if (ContentHelper.Content.TerritoryIntendedUse == IntendedUse.Bozja) return true;
                return DelubrumTerritories.Contains(Svc.ClientState.TerritoryType);
            }
            catch
            {
                return false;
            }
        }
    }

    internal static readonly string[] Roles = ["Tank", "Healer", "DPS"];

    /// <summary>로스트 액션 하나: 상수 이름(= 프리셋 이름 뒷부분), 액션 ID, GCD 사이에만 쓸지, 조건.</summary>
    internal sealed record LostDef(string Key, uint Action, bool Weave, Func<string, bool> Condition, bool Item = false);

    private static bool Combat => InCombat();
    private static bool Hostile => HasBattleTarget();
    private static bool NoBuff(ushort id) => !LocalPlayer.HasStatus(id);
    /// 효과가 없거나 남은 시간이 seconds 이하
    private static bool BuffEnding(ushort id, float seconds) =>
        !LocalPlayer.HasStatus(id, out var st) || st is null || st.RemainingTime <= seconds;
    private static bool TargetNoDebuff(ushort id) => Hostile && !HasStatusEffect(id, CurrentTarget, true);
    private static bool HpBelow(string role, string key) => PlayerHealthPercentageHp() <= Config.Health(role, key);
    // 대상이 쓰러진 "파티원(플레이어)"일 때만. 쓰러진 적을 잡고 있을 때 부활을 끼워 넣어 연계가 멈추던 것 방지
    private static bool TargetDead => CurrentTarget is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter pc
                                      && pc.IsDead && !pc.IsHostile() && !HasStatusEffect(RoleActions.Magic.Buffs.Raise, pc, true);

    /// 우선순위 순서. 조건은 ActionReady(장착·재사용 가능) 이후에 본다.
    internal static readonly LostDef[] LostActions =
    [
        // 이동·전투 밖
        new("LostStealth", LostStealth, false, _ => !Combat),
        new("LostImpetus", LostImpetus, false, _ => !Combat && IsMoving()),
        new("LostPerception", LostPerception, false, _ => !Combat),

        // 위급 회복·부활
        new("LostReraise", LostReraise, false, r => !LocalPlayer.HasStatus(Buffs.Reraise) && HpBelow(r, "LostReraise")),
        new("LostFullCure", LostFullCure, false, r => Combat && HpBelow(r, "LostFullCure")),
        new("LostAethershield", LostAethershield, true, r => Combat && NoBuff(Buffs.LostAethershield) && HpBelow(r, "LostAethershield")),
        new("LostCure4", LostCure4, true, r => HpBelow(r, "LostCure4")),
        new("LostCure2", LostCure2, true, r => HpBelow(r, "LostCure2")),
        new("LostCure3", LostCure3, false, r => HpBelow(r, "LostCure3")),
        new("LostCure", LostCure, false, r => HpBelow(r, "LostCure")),
        new("LostArise", LostArise, false, _ => TargetDead),
        new("LostSacrifice", LostSacrifice, false, _ => TargetDead),

        // 전투 버프·공격 (GCD 사이)
        new("LostFocus", LostFocus, true, _ => Combat && Hostile),
        new("LostFontOfPower", LostFontOfPower, true, _ => Combat && Hostile),
        new("LostFontOfMagic", LostFontOfMagic, true, _ => Combat && Hostile && NoBuff(Buffs.LostFontOfMagic)),
        new("LostFontOfSkill", LostFontOfSkill, true, _ => Combat),
        new("LostChainspell", LostChainspell, true, _ => Combat && Hostile && NoBuff(Buffs.LostChainspell)),
        new("LostDervish", LostDervish, true, _ => Combat && NoBuff(Buffs.LostDervish)),
        new("LostSwift", LostSwift, true, _ => Combat && NoBuff(Buffs.LostSwift)),
        new("LostExcellence", LostExcellence, true, _ => Combat && NoBuff(Buffs.LostExcellence)),
        new("LostBloodRage", LostBloodRage, true, _ => Combat && NoBuff(Buffs.LostBloodRage) && NoBuff(Buffs.BloodRush)),
        new("LostManawall", LostManawall, true, _ => Combat && NoBuff(Buffs.LostManawall)),
        new("LostIncense", LostIncense, true, _ => Combat && Hostile),
        new("Mimic", Mimic, true, _ => Combat && Hostile),
        new("LostSlash", LostSlash, true, _ => Hostile),
        new("LostFairTrade", LostFairTrade, true, _ => Hostile),
        new("LostAssassination", LostAssassination, true, _ => Hostile),
        new("LostRampage", LostRampage, true, _ => Hostile),
        new("LostBurst", LostBurst, true, _ => Hostile),
        new("LostRendArmor", LostRendArmor, true, _ => TargetNoDebuff(Debuffs.LostRendArmor)),
        new("BannerOfNobleEnds", BannerOfNobleEnds, true, r => Combat && Hostile && PowerOk(r, "PowerEnds")),
        new("BannerOfHonoredSacrifice", BannerOfHonoredSacrifice, true, r => Combat && Hostile && PowerOk(r, "PowerSacrifice")),
        // 배너는 겹쳐 쓰면 중첩이 쌓여 상위 효과가 되므로, 상위 효과가 없을 때 계속 쓴다 (원본 Honed Acuity 와 같은 방식)
        new("BannerOfHonedAcuity", BannerOfHonedAcuity, true, _ => Combat && NoBuff(Buffs.BannerOfTranscendentFinesse)),
        new("BannerOfTirelessConviction", BannerOfTirelessConviction, true, _ => Combat && NoBuff(Buffs.BannerOfUnyieldingDefense)),
        new("BannerOfFirmResolve", BannerOfFirmResolve, true, _ => Combat && NoBuff(Buffs.BannerOfUnyieldingDefense)),
        new("BannerOfSolemnClarity", BannerOfSolemnClarity, true, _ => Combat && NoBuff(Buffs.BannerOfLimitlessGrace)),

        // GCD 공격·약화
        new("LostDeath", LostDeath, false, _ => Hostile),
        new("LostFlareStar", LostFlareStar, false, _ => TargetNoDebuff(Debuffs.LostFlareStar)),
        new("LostSeraphStrike", LostSeraphStrike, false, _ => Hostile),
        new("LostParalyze3", LostParalyze3, false, _ => Hostile && !JustUsed(LostParalyze3, 60f)),
        new("LostBanish3", LostBanish3, false, _ => Hostile && !JustUsed(LostBanish3, 30f)),
        new("LostDispel", LostDispel, false, _ => Hostile && !JustUsed(LostDispel, 15f)),

        // 아이템 (자동 포션·자동 에테르 효과가 없을 때)
        // 아이템은 연계 버튼에 끼워 넣어도 써지지 않아서, 로스트 보관함에서 직접 쓴다 (UseHolsterItem)
        new("ResistancePotionKit", ResistancePotionKit, false, _ => NoBuff(Buffs.Autopotion), Item: true),
        new("ResistanceEtherKit", ResistanceEtherKit, false, _ => NoBuff(Buffs.Autoether), Item: true),
        new("ResistanceReraiser", ResistanceReraiser, false, _ => !HasAnyReraise(), Item: true),

        // 강화 유지 (버프가 없을 때)
        new("LostProtect2", LostProtect2, false, _ => NoBuff(Buffs.LostProtect2) && NoBuff(Buffs.LostProtect)),
        new("LostProtect", LostProtect, false, _ => NoBuff(Buffs.LostProtect) && NoBuff(Buffs.LostProtect2)),
        new("LostShell2", LostShell2, false, _ => NoBuff(Buffs.LostShell2) && NoBuff(Buffs.LostShell)),
        new("LostShell", LostShell, false, _ => NoBuff(Buffs.LostShell) && NoBuff(Buffs.LostShell2)),
        new("LostBravery", LostBravery, false, _ => NoBuff(Buffs.LostBravery)),
        new("LostBubble", LostBubble, false, _ => NoBuff(Buffs.LostBubble)),
        new("LostReflect", LostReflect, false, _ => BuffEnding(Buffs.LostReflect, 3f)),
        new("LostStoneskin2", LostStoneskin2, false, _ => Combat && !JustUsed(LostStoneskin2, 30f)),
        new("LostStoneskin", LostStoneskin, false, _ => Combat && !JustUsed(LostStoneskin, 30f)),
        new("LostSpellforge", LostSpellforge, false, _ => NoBuff(Buffs.LostSpellforge) && NoBuff(Buffs.LostSteelsting)),
        new("LostSteelsting", LostSteelsting, false, _ => NoBuff(Buffs.LostSpellforge) && NoBuff(Buffs.LostSteelsting)),
    ];

    // 배너 하위 옵션: "로스트 힘의 원천 상태일 때만"
    private static bool PowerOk(string role, string sub) =>
        !On(P(role, sub)) || JustUsed(LostFontOfPower, 5f) || LocalPlayer.HasStatus(Buffs.LostFontOfPower);

    // ── 끼임 방지 ────────────────────────────────────────────
    // 같은 로스트 액션을 연계에 계속 끼워 넣는데 실제로 써지지 않으면(사거리·MP·조건 등) 딜 사이클이 멈춘 것처럼 보인다.
    // 4초 넘게 계속 끼워 넣었는데 그동안 한 번도 안 써졌으면 20초 동안 건너뛴다.
    private const double StuckSeconds = 4, SuppressSeconds = 20;
    private static uint _stuckAction;
    private static DateTime _stuckSince;
    private static DateTime _lastReturned;
    private static readonly Dictionary<uint, DateTime> SuppressedUntil = new();

    private static bool Suppressed(uint action) =>
        SuppressedUntil.TryGetValue(action, out var until) && DateTime.UtcNow < until;

    /// 이번에 action 을 연계에 끼워 넣어도 되는가 (true = 끼우지 말 것)
    private static bool StuckGuard(uint action)
    {
        var now = DateTime.UtcNow;
        // 0.5초 넘게 다른 걸 했으면 새로 셈
        if (action != _stuckAction || (now - _lastReturned).TotalSeconds > 0.5)
        {
            _stuckAction = action;
            _stuckSince = now;
        }
        _lastReturned = now;

        if (JustUsed(action, (float)StuckSeconds))
        {
            _stuckSince = now; // 써졌으면 정상
            return false;
        }

        if ((now - _stuckSince).TotalSeconds < StuckSeconds) return false;

        SuppressedUntil[action] = now.AddSeconds(SuppressSeconds);
        _stuckAction = 0;
        Svc.Log.Information($"[Bozja] {action.ActionName()} 을(를) {StuckSeconds:0}초 동안 연계에 넣었는데 써지지 않아서 {SuppressSeconds:0}초 동안 건너뜀");
        return true;
    }

    /// 나에게 쓰는 로스트 액션 (회복·강화). 연계 버튼에 끼우지 않고 TryUseOnSelf 로 직접 쓴다.
    private static readonly HashSet<string> SelfTargeted =
    [
        "LostCure", "LostCure2", "LostCure3", "LostCure4", "LostFullCure", "LostReraise", "LostAethershield",
        "LostProtect", "LostProtect2", "LostShell", "LostShell2", "LostBravery", "LostBubble", "LostReflect",
        "LostStoneskin", "LostStoneskin2", "LostSpellforge", "LostSteelsting",
    ];

    private static bool Equipped(uint action)
    {
        try { return action == Action1 || action == Action2; }
        catch { return true; }
    }

    private static readonly Dictionary<string, Preset?> PresetCache = new();

    /// "Bozja_{역할}_{이름}" 프리셋 (key 가 null 이면 역할 루트 "Bozja_{역할}"). 없으면 null.
    internal static Preset? P(string role, string? key)
    {
        var name = key is null ? $"Bozja_{role}" : $"Bozja_{role}_{key}";
        lock (PresetCache)
        {
            if (!PresetCache.TryGetValue(name, out var p))
                PresetCache[name] = p = Enum.TryParse<Preset>(name, out var parsed) ? parsed : null;
            return p;
        }
    }

    private static bool On(Preset? p) => p is { } x && IsEnabled(x);

    internal static string RoleOf(Job job) => GetRoleFromJob(job) switch
    {
        JobRole.Tank => "Tank",
        JobRole.Healer => "Healer",
        JobRole.MeleeDPS or JobRole.RangedDPS or JobRole.MagicalDPS => "DPS",
        _ => "",
    };

    public static bool TryGetBozjaAction(ref uint actionID)
    {
        if (!IsInBozja) return false;

        LogBuffIdsOnce();

        var role = RoleOf(Player.Job);
        if (role == "" || !On(P(role, null))) return false;

        var canWeave = CanWeave();
        foreach (var def in LostActions)
        {
            if (def.Weave && !canWeave) continue;
            if (!On(P(role, def.Key))) continue;
            if (!EventFilter.Allows($"Bozja_{role}_{def.Key}")) continue;
            if (def.Item)
            {
                // 버튼을 바꾸지 않고 보관함에서 바로 쓴 뒤, 연계는 그대로 진행
                if (def.Condition(role)) TryUseHolsterItem(def.Action);
                continue;
            }
            // 임무 액션 칸(1·2)에 꽂혀 있는 로스트 액션만. 보관함에만 있는 액션은 버튼에 끼워도 써지지 않아서
            // 연계가 그 액션에서 멈춘 것처럼 보인다.
            if (!Equipped(def.Action)) continue;
            if (Suppressed(def.Action)) continue;
            if (!ActionReady(def.Action)) continue;
            if (!def.Condition(role)) continue;

            // 회복·강화 마법(케알·리플렉트 등)은 연계 버튼을 바꾸지 않고 나에게 바로 쓴다.
            // 예전엔 Retarget(나) 로 버튼에 끼웠는데, 자동 회전이 그 대상(나)을 그대로 잡아서
            //  - 내 하드 타겟이 나로 바뀌고 (적을 놓침)
            //  - 다음 연계 계산이 "대상 = 나" 로 돌아 공격 스킬이 안 나가 딜 사이클이 멈췄다.
            // 지금은 적 대상·바라보는 방향을 그대로 두고 연계는 계속 진행한다.
            if (SelfTargeted.Contains(def.Key))
            {
                TryUseOnSelf(def);
                continue;
            }

            if (StuckGuard(def.Action)) continue;
            actionID = def.Action;
            return true;
        }

        return false;
    }

    // ── 나에게 쓰는 로스트 액션 직접 사용 ─────────────────────

    private static readonly Dictionary<uint, DateTime> SelfTriedAt = new();

    /// 대상(적)·연계 버튼은 그대로 두고, 나를 대상으로 바로 사용
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void TryUseOnSelf(LostDef def)
    {
        if (LocalPlayer is not { } me || me.IsCasting) return;
        var now = DateTime.UtcNow;
        // 한 번 시도하면 1.5초는 다시 안 함 (시전·큐에 들어가는 동안 반복해서 누르지 않게)
        if (SelfTriedAt.TryGetValue(def.Action, out var tried) && now - tried < TimeSpan.FromSeconds(1.5)) return;
        // GCD 사이용은 끼울 틈이 있을 때, GCD 스킬은 GCD가 거의 끝났을 때만 (큐에 넣음)
        if (def.Weave ? !CanWeave() : RemainingGCD > 0.5f) return;

        var am = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance();
        if (am == null) return;
        var type = FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action;
        if (IsMoving() && FFXIVClientStructs.FFXIV.Client.Game.ActionManager.GetAdjustedCastTime(type, def.Action) > 0) return;

        SelfTriedAt[def.Action] = now;
        try
        {
            if (am->UseAction(type, def.Action, me.GameObjectId))
                Svc.Log.Debug($"[Bozja] 나에게 사용: {def.Action.ActionName()}");
        }
        catch (Exception e)
        {
            Svc.Log.Warning($"[Bozja] 나에게 사용 실패 ({def.Action}): {e.Message}");
        }
    }

    private static string? _reraiserName;

    /// 리레이즈 효과(저항군용 리레이저·로스트 리레이즈 등)가 있는가 — 상태 이름으로 확인
    private static bool HasAnyReraise()
    {
        if (LocalPlayer is not { } me) return true;
        if (me.HasStatus(Buffs.Reraise)) return true;
        _reraiserName ??= Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>()
            .GetRowOrDefault(ResistanceReraiser)?.Name.ToString() ?? "";
        foreach (var s in me.StatusList)
        {
            if (s.StatusId == 0) continue;
            var name = s.GameData.Value.Name.ToString();
            if (name.Length == 0) continue;
            if ((_reraiserName.Length > 0 && name == _reraiserName) || name.Contains("리레이즈") || name.Contains("리레이저")
                || name.Contains("Reraise", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // ── 버프 확인용 로그 ─────────────────────────────────────

    private static bool _buffIdsLogged;

    /// 보즈야에 처음 들어왔을 때 한 번: 옵션이 확인하는 버프 ID 와 게임 데이터상 이름을 로그에 남긴다 (ID 가 맞는지 확인용)
    private static void LogBuffIdsOnce()
    {
        if (_buffIdsLogged) return;
        _buffIdsLogged = true;
        try
        {
            var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Status>();
            var parts = new List<string>();
            foreach (var f in typeof(Buffs).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
            {
                if (!f.IsLiteral) continue;
                var id = Convert.ToUInt32(f.GetRawConstantValue());
                var name = sheet.GetRowOrDefault(id)?.Name.ToString() ?? "(없음)";
                parts.Add($"{f.Name}={id}:{name}");
            }
            Svc.Log.Information($"[Bozja] 버프 확인 ID: {string.Join(", ", parts)}");
        }
        catch (Exception e)
        {
            Svc.Log.Warning($"[Bozja] 버프 ID 로그 실패: {e.Message}");
        }
    }

    private static string MyStatuses()
    {
        if (LocalPlayer is not { } me) return "";
        var parts = new List<string>();
        foreach (var st in me.StatusList)
            if (st.StatusId != 0)
                parts.Add($"{st.StatusId}:{st.GameData.Value.Name}({st.RemainingTime:0}s)");
        return string.Join(", ", parts);
    }

    // ── 로스트 보관함 아이템 직접 사용 ─────────────────────────

    private static readonly Dictionary<uint, DateTime> ItemTriedAt = new();
    private static readonly Dictionary<uint, DateTime> ItemUsedAt = new();

    private static void TryUseHolsterItem(uint actionId)
    {
        var now = DateTime.UtcNow;
        // 쓴 뒤 60초는 다시 쓰지 않음 (효과 확인이 늦거나 틀려도 아이템을 낭비하지 않게)
        if (ItemUsedAt.TryGetValue(actionId, out var used) && now - used < TimeSpan.FromSeconds(60)) return;
        // 실패하면 2초 뒤 다시 (GCD·시전 중이면 안 써짐)
        if (ItemTriedAt.TryGetValue(actionId, out var tried) && now - tried < TimeSpan.FromSeconds(2)) return;
        if (LocalPlayer is not { } me || me.IsCasting) return;

        ItemTriedAt[actionId] = now;
        bool ok;
        try { ok = UseHolsterItem(actionId); }
        catch (Exception e)
        {
            Svc.Log.Warning($"[Bozja] 보관함 아이템 사용 실패 ({actionId}): {e.Message}");
            return;
        }
        if (ok)
        {
            ItemUsedAt[actionId] = now;
            Svc.Log.Information($"[Bozja] 보관함에서 사용: {actionId.ActionName()} — 쓰기 전 내 버프: {MyStatuses()}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe bool UseHolsterItem(uint actionId)
    {
        var director = PublicContentBozja.GetInstance();
        var state = PublicContentBozja.GetState();
        if (director == null || state == null) return false;

        var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.MYCTemporaryItem>();
        var holster = state->HolsterActions;
        for (var i = 0; i < holster.Length; i++)
        {
            var rowId = holster[i];
            if (rowId == 0) continue;
            if (sheet.GetRowOrDefault(rowId) is { } row && row.Action.RowId == actionId)
                return director->UseFromHolster((uint)i, 0);
        }
        return false; // 보관함에 없음
    }
}
