using System.Reflection;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace BozjaKR;

// RSR's ToggleActions writes job settings. Instead hold just these two
// CanTarget predicates while running a field rotation, then put them back.
// No persisted setting, chat command, or interception of manual key presses.
internal sealed class RoleReserve
{
    readonly List<(object Setting, PropertyInfo Property, Func<IBattleChara, bool> Original)> held = [];
    readonly Func<IBattleChara, bool> reserved = _ => false;
    object? active;
    long next;
    public string Status { get; private set; } = "대기";

    public void Release()
    {
        foreach (var (setting, property, original) in held)
        {
            if (ReferenceEquals(property.GetValue(setting), reserved))
                property.SetValue(setting, original);
        }
        held.Clear();
        active = null;
        next = 0;
        Status = "대기";
    }

    public void Update(long now)
    {
        if (now < next) return;
        try
        {
            var rotation = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name is "RotationSolver" or "RotationSolver.Basic")
                .Select(a => a.GetType("RotationSolver.Engine.State.DataCenter")?.GetProperty("CurrentRotation")?.GetValue(null))
                .FirstOrDefault(r => r != null);
            Bind(rotation);
        }
        catch
        {
            Release();
            Status = "RSR 자동 사용 제한 미지원";
        }
        next = now + 2000;
    }

    internal void Bind(object? rotation)
    {
        if (rotation != null && ReferenceEquals(rotation, active) && held.Count == 2 &&
            held.All(h => ReferenceEquals(h.Property.GetValue(h.Setting), reserved))) return;
        Release();
        Status = "RSR 자동 사용 제한 미지원";
        if (rotation?.GetType().GetProperty("AllBaseActions")?.GetValue(rotation) is not Array actions) return;
        var seen = new HashSet<uint>();
        foreach (var action in actions)
        {
            if (action?.GetType().GetProperty("ID")?.GetValue(action) is not uint id ||
                id is not (InterruptPlan.Interject or InterruptPlan.LowBlow) || !seen.Add(id)) continue;
            var setting = action.GetType().GetProperty("Setting")?.GetValue(action);
            var property = setting?.GetType().GetProperty("CanTarget");
            if (property?.CanWrite != true || property.GetValue(setting) is not Func<IBattleChara, bool> original) continue;
            held.Add((setting!, property, original));
        }
        if (held.Count != 2) { held.Clear(); return; }
        foreach (var h in held) h.Property.SetValue(h.Setting, reserved);
        active = rotation;
        Status = "말참견 · 비열한 기습 보존 중";
    }
}

public unsafe partial class Plugin
{
    readonly RoleReserve reserve = new();
    readonly InterruptPlan interrupts = new();
    bool TankInterrupts => settings.ReserveInterrupts && objects.LocalPlayer?.ClassJob.RowId is 1 or 3 or 19 or 21 or 32 or 37;

    static bool FamiliarCasting(IBattleNpc m)
        => m.IsCasting && m.IsCastInterruptible && m.CastActionId != 0 && m.TotalCastTime > m.CurrentCastTime &&
            InterruptPlan.Familiar(MobId(m), m.NameId, m.Name.TextValue);

    void InterruptFamiliar(List<IBattleNpc> mobs, long now)
    {
        if (!TankInterrupts || map != 975 || selected != 1738 || ce.Imminent ||
            objects.LocalPlayer is not { } self || self.IsCasting || cond[ConditionFlag.Mounted]) return;
        var am = ActionManager.Instance();
        if (am == null || am->ActionQueued || am->AnimationLock > 0) return;
        var casts = mobs.Where(m => FamiliarCasting(m) &&
            Arrival.Horizontal(self.Position, m.Position) <= 3 + self.HitboxRadius + m.HitboxRadius)
            .OrderBy(m => m.TotalCastTime - m.CurrentCastTime);
        foreach (var mob in casts)
        {
            ulong id = mob.GameObjectId;
            if (!interrupts.Ready(id, mob.CastActionId, mob.CurrentCastTime, now)) continue;
            uint skill = InterruptPlan.Pick(am->GetActionStatus(ActionType.Action, InterruptPlan.Interject, id) == 0,
                am->IsRecastTimerActive(ActionType.Action, InterruptPlan.Interject),
                am->GetActionStatus(ActionType.Action, InterruptPlan.LowBlow, id) == 0);
            if (skill == 0 || !mob.IsCasting || !mob.IsCastInterruptible) continue;
            if (am->UseAction(ActionType.Action, skill, id))
            {
                interrupts.Sent(id, mob.CastActionId, mob.CurrentCastTime, now);
                return;
            }
        }
    }
}
