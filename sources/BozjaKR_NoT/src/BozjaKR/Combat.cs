namespace BozjaKR;

internal static class Yamatsumi
{
    public const uint Boss = 10182;
    public static bool Encounter(uint zone, ushort selected)
        => zone == 975 && selected is 1720 or 1728 or 1736;
    public static bool Koja(uint name) => name is 10239 or 6529;
    public static bool Linked(ushort selected, ushort bossFate, ushort addFate, bool fromBoss, bool fromAdd)
        => (bossFate == selected || bossFate == 0) && (addFate == selected || addFate == 0) &&
            (fromBoss || fromAdd);
    public static int Priority(uint name, bool linked) => linked ? 0 : name == Boss ? 1 : 2;
}

internal sealed class Defense
{
    public const byte DefenseSingle = 4;
    long next;
    public string Status { get; private set; } = "대기";
    public void Update(bool enabled, bool combat, uint hp, uint max, int threshold, long now, Func<bool> trigger)
    {
        if (!enabled || !combat || hp == 0 || max == 0) { Status = enabled ? "대기" : "꺼짐"; return; }
        if (now < next) return;
        if (hp * 100L > max * (long)threshold) { Status = "대기"; return; }
        next = now + 15000;
        try { Status = trigger() ? "단일 방어 요청 전송" : "RSR 요청 기능 없음"; }
        catch { Status = "RSR 요청 실패"; }
    }
}

internal interface IPresets
{
    bool Available { get; }
    string? Active { get; }
    bool Disabled { get; }
    bool Ensure(string name, string json);
    bool Activate(string name);
    bool Clear();
}

// Only movement. Never give BMR a second targeting or damage rotation.
internal sealed class Dodge(IPresets ipc)
{
    public const string Name = "BozjaKR · Skirmish";
    public const string Json = """
    {
      "Name": "BozjaKR · Skirmish",
      "Modules": {
        "BossMod.Autorotation.MiscAI.StayCloseToTarget": [
          {"Track":"range","Option":"OnHitbox"}
        ],
        "BossMod.Autorotation.MiscAI.NormalMovement": [
          {"Track":"Destination","Option":"Pathfind"},
          {"Track":"ForbiddenZoneCushion","Option":"Small"},
          {"Track":"Range","Option":"Any"},
          {"Track":"Cast","Option":"Leeway"}
        ]
      }
    }
    """;
    public const string Evade = "BozjaKR · Evade";
    public const string AvoidJson = """
    {
      "Name": "BozjaKR · Evade",
      "Modules": {
        "BossMod.Autorotation.MiscAI.NormalMovement": [
          {"Track":"Destination","Option":"Pathfind"},
          {"Track":"ForbiddenZoneCushion","Option":"Small"},
          {"Track":"Range","Option":"Any"},
          {"Track":"Cast","Option":"DropMove"}
        ]
      }
    }
    """;
    bool owned, paused;
    string? previous, current;
    long next, holdUntil, retryAt;
    public string Status { get; private set; } = "대기";
    public bool Avoiding { get; private set; }
    // Return true while vnavmesh must yield, including short breaks between overlapping casts.
    public bool Update(bool enabled, float gap, bool danger, long now)
    {
        if (!enabled) { Release(); return false; }
        if (danger) holdUntil = now + 1200;
        Avoiding = now < holdUntil;
        // The no-target preset stays armed while travelling, waiting and in CEs.
        bool follow = !Avoiding && gap <= (current == Name ? 25 : 18);
        string desired = follow ? Name : Evade;
        bool yieldMovement = Avoiding || current == Name;
        if (paused) return Avoiding;
        if (now < retryAt || (now < next && (desired == current || current == null))) return yieldMovement;
        next = now + 1000;
        try
        {
            if (!ipc.Available) { Status = "연결되지 않음"; return Avoiding; }
            var active = ipc.Active;
            if (current != null && active != current && !string.IsNullOrEmpty(active))
            {
                paused = true; owned = false; Status = "외부 변경 · 연동 일시 정지"; return Avoiding;
            }
            if (active != desired)
            {
                if (ipc.Disabled) { Status = "강제 중지 상태"; return Avoiding; }
                if (!ipc.Ensure(desired, follow ? Json : AvoidJson)) { retryAt = now + 2000; Status = "프리셋 확인 실패"; return yieldMovement; }
                if (!owned) previous = active;
                if (!ipc.Activate(desired)) { retryAt = now + 2000; Status = "프리셋 전환 실패"; return yieldMovement; }
                owned = true;
                current = desired;
                if (ipc.Active != desired) { Status = "프리셋 확인 실패"; return true; }
            }
            current = desired;
            Status = Avoiding ? "회피 우선 · 추적 중지" : follow ? "전투 이동 활성" : "상시 회피 활성";
            return Avoiding || follow;
        }
        catch { retryAt = now + 2000; Status = "연동 실패"; return yieldMovement; }
    }
    public void Release()
    {
        if (owned)
        {
            try
            {
                if (ipc.Active == current && !(string.IsNullOrEmpty(previous) ? ipc.Clear() : ipc.Activate(previous)))
                { Status = "기존 프리셋 복구 실패"; return; }
            }
            catch { Status = "기존 프리셋 복구 실패"; return; }
        }
        owned = paused = Avoiding = false; previous = current = null; next = holdUntil = retryAt = 0; Status = "대기";
    }
}

internal sealed class InterruptPlan
{
    public const uint Interject = 7538, LowBlow = 7540;
    ulong lastTarget;
    uint lastAction;
    long lastStart, next;
    // Rock and Stone familiars share the encounter. Trust the KR name when present.
    public static bool Familiar(ushort fate, uint name, string label)
        => fate == 1738 && name is 10242 or 10250 &&
            (label.Any(c => c is >= '가' and <= '힣') ? label.Replace(" ", "") == "바위사역마" : name == 10242);
    public static uint Pick(bool ready, bool onCooldown, bool stunReady)
        => ready ? Interject : onCooldown && stunReady ? LowBlow : 0;
    public bool Ready(ulong id, uint action, float elapsed, long now)
        => now >= next && (id != lastTarget || action != lastAction ||
            Math.Abs(now - (long)(elapsed * 1000) - lastStart) > 500);
    public void Sent(ulong id, uint action, float elapsed, long now)
    {
        lastTarget = id;
        lastAction = action;
        lastStart = now - (long)(elapsed * 1000);
        next = now + 800;
    }
}

// The AI command controls movement separately from the field presets.
// BossMod Reborn exposes no reliable "AI enabled" query. Use explicit
// commands, never Toggle, and pair OFF only with an accepted ON.
internal sealed class EngagementAi(Func<string, bool> send)
{
    public bool Started { get; private set; }
    public string Status { get; private set; } = "";
    long retry;
    bool requested;
    public bool Starting(long now) => !Started && (!requested || now >= retry);
    public bool Update(bool enable, long now)
    {
        if (requested != enable) { requested = enable; retry = 0; Status = ""; }
        if (Started == enable || now < retry) return Started;
        try
        {
            if (send(enable ? "/bmrai on" : "/bmrai off"))
            {
                Started = enable;
                Status = enable ? "AI 켜기 요청 전송" : "";
                retry = 0;
                return Started;
            }
        }
        catch { }
        Status = enable ? "AI 켜기 요청 실패" : "AI 끄기 요청 실패";
        retry = now + 3000;
        return Started;
    }
}

internal static class EngagementTarget
{
    // DynamicEvent ID -> primary BNpcBase ID, checked against the
    // BossMod Reborn CriticalEngagement modules (30dea8f).
    public static uint Boss(ushort id) => id switch
    {
        1 => 0x2E2F, 2 => 0x2E66, 3 => 0x2DBD, 5 => 0x2DA7,
        6 => 0x2DBB, 7 => 0x2E68, 9 => 0x2E75, 10 => 0x2E14,
        11 => 0x2ECF, 13 => 0x2DB5, 14 => 0x2E8C, 15 => 0x2DCB,
        18 => 0x31A0, 20 => 0x2E35, 21 => 0x31CC, 22 => 0x31C7,
        24 => 0x319A, 25 => 0x319C, 26 => 0x31C8, 28 => 0x31D0,
        29 => 0x2DD2, 30 => 0x31C9,
        _ => 0
    };
    // For wave encounters without a known primary actor, wait for combat
    // and consider only active enemies from the player's enmity list.
    public static bool Eligible(ushort id, uint npc, ushort fate, float distance, float extent,
        bool battle, bool engaged)
    {
        if (fate != 0 || !float.IsFinite(distance) || distance > extent) return false;
        uint boss = Boss(id);
        return boss != 0 ? npc == boss : id is 17 or 27 && battle && engaged;
    }
}
