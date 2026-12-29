using System.Numerics;
using Dalamud.Plugin;
namespace BozjaKR;

sealed class Services(IDalamudPluginInterface api) : INavigation
{
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<byte, object> rotate = api.GetIpcSubscriber<byte, object>("RotationSolverReborn.ChangeOperatingMode");
    public string Check(bool avoid)
    {
        List<string> missing = [];
        if (!rotate.HasAction) missing.Add("RSR ChangeOperatingMode");
        if (!api.GetIpcSubscriber<uint, bool>("Lifestream.AethernetTeleportByPlaceNameId").HasFunction) missing.Add("Lifestream");
        if (!api.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").HasFunction ||
           !api.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind").HasFunction ||
           !api.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").HasFunction ||
           !api.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints").HasFunction ||
           !api.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo").HasAction ||
           !api.GetIpcSubscriber<object>("vnavmesh.Path.Stop").HasAction) missing.Add("vnavmesh");
        if (avoid && !api.GetIpcSubscriber<Vector3, Vector3, bool, Vector3, float, Task<List<Vector3>>>("vnavmesh.Nav.PathfindAvoid").HasFunction) missing.Add("vnavmesh 우회 기능");
        return string.Join(", ", missing);
    }
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<byte, byte, byte, byte, byte, object> manual = api.GetIpcSubscriber<byte, byte, byte, byte, byte, object>("RotationSolverReborn.ChangeOperatingModeWithOverrides");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<byte, float, object> defense = api.GetIpcSubscriber<byte, float, object>("RotationSolverReborn.TriggerSpecialStateWithDuration");
    public bool HasDefense => defense.HasAction;
    public bool HasOverrides => manual.HasAction;
    public bool RequestDefense()
    {
        if (!HasDefense) return false;
        defense.InvokeAction(Defense.DefenseSingle, 3f);
        return true;
    }
    public void SetRotation(Mode m)
    {
        // Manual, all attackable, no free targeting or automatic combat-end cancel. Leave NPC healing unchanged.
        if (m == Mode.Manual && HasOverrides) manual.InvokeAction((byte)m, 0, 1, 1, 0);
        else rotate.InvokeAction((byte)m);
    }
    // Bozjan Southern Front map 606, X 25.1 Y 15.0, scale 100, offsets -127/-424.
    public Vector3? Resolve1617()
    {
        try
        {
            var floor = api.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
            if (!floor.HasFunction) return null;
            Vector3 point = new((25.1f - 1) * 2048 / 41 - 1024 + 127, 1024, (15f - 1) * 2048 / 41 - 1024 + 424);
            var found = floor.InvokeFunc(point, false, 6f);
            return found is Vector3 hit && Arrival.Horizontal(point, hit) <= 8 ? hit : null;
        }
        catch { return null; }
    }
    public bool TransferBusy()
    {
        var busy = api.GetIpcSubscriber<bool>("Lifestream.IsBusy");
        return busy.HasFunction && busy.InvokeFunc();
    }
    public bool Teleport(uint id) => api.GetIpcSubscriber<uint, bool>("Lifestream.AethernetTeleportByPlaceNameId").InvokeFunc(id);
    public bool Ready => api.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc();
    public bool Running => api.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc();
    public List<Vector3> Path => api.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints").InvokeFunc();
    public bool HasFarmGround => api.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable").HasFunction;
    public Vector3? FarmGround(Vector3 p)
    {
        var query = api.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
        return query.HasFunction ? query.InvokeFunc(p, 16f, 120f) : null;
    }
    public Vector3? Snap(Vector3 p)
    {
        var query = api.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
        return query.HasFunction ? query.InvokeFunc(p, 2f, 8f) : p;
    }
    public void Stop() => api.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    public void Move(List<Vector3> route) => api.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo").InvokeAction(route, false);
    public Task<List<Vector3>> Query(Vector3 from, Vector3 dest, Vector3? avoid, float radius) => avoid is Vector3 center
        ? api.GetIpcSubscriber<Vector3, Vector3, bool, Vector3, float, Task<List<Vector3>>>("vnavmesh.Nav.PathfindAvoid").InvokeFunc(from, dest, false, center, radius)
        : api.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind").InvokeFunc(from, dest, false);
}

sealed class Presets(IDalamudPluginInterface api) : IPresets
{
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string, string?> get = api.GetIpcSubscriber<string, string?>("BossMod.Presets.Get");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string, bool, bool> create = api.GetIpcSubscriber<string, bool, bool>("BossMod.Presets.Create");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string, bool> set = api.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string?> active = api.GetIpcSubscriber<string?>("BossMod.Presets.GetActive");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> clear = api.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> disabled = api.GetIpcSubscriber<bool>("BossMod.Presets.GetForceDisabled");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<int> zones = api.GetIpcSubscriber<int>("BossMod.Hints.ForbiddenZonesCount");
    readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<Vector3, bool> safe = api.GetIpcSubscriber<Vector3, bool>("BossMod.Hints.IsPositionSafe");
    public bool HasHints => zones.HasFunction && safe.HasFunction;
    public bool ClearRally(Vector3 pos,Vector3 goal)
    {
        try
        {
            if (!HasHints || zones.InvokeFunc()==0) return true;
            return Footing.Hazard(pos,[goal],10,p=>safe.InvokeFunc(p))==null;
        }
        catch { return false; }
    }
    public Vector3? Hazard(Vector3 pos, Travel travel, Vector3? step, float lookahead)
    {
        try
        {
            if (!zones.HasFunction || zones.InvokeFunc() == 0 || !safe.HasFunction) return null;
            var route = travel.Ahead();
            if (route.Count == 0 && step.HasValue) route = [step.Value];
            return Footing.Hazard(pos, route, lookahead, point => safe.InvokeFunc(point));
        }
        catch { return null; }
    }
    public bool Available => get.HasFunction && create.HasFunction && set.HasFunction && active.HasFunction && clear.HasFunction;
    public bool Disabled => disabled.HasFunction && disabled.InvokeFunc();
    public string? Active => active.InvokeFunc();
    public bool Ensure(string name, string json) => get.InvokeFunc(name) != null || create.InvokeFunc(json, false);
    public bool Activate(string name) => set.InvokeFunc(name);
    public bool Clear() => clear.InvokeFunc();
}
