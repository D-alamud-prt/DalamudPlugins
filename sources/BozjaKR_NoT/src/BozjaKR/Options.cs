using Dalamud.Configuration;
namespace BozjaKR;

[Serializable]
public sealed class Options : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public float Radius = 16;
    public int Limit = 85, MinTime = 60;
    public bool Mount = true, Ce = true, Advance = true;
    public HashSet<ushort> Blocked = new();
    public HashSet<ushort> BlockedCes = new();
    public bool JoinFarmChain;
    public int FarmSearchRadius = FarmSpot.DefaultSearch;
    public int FarmSize = 5, FarmRadius = 30, FarmSeconds = 15, FarmMinHp = 80;
    public bool FarmRanged = true, FarmRally = true;
    public Dictionary<ushort,List<FarmSpot>> ExtraSpots = new();
    internal List<FarmSpot> Locations(ushort id)
    {
        if (!FarmSpots.TryGetValue(id,out var first)) return [];
        return ExtraSpots.TryGetValue(id,out var extra) ? [first,..extra] : [first];
    }
    internal void RemoveSpot(ushort id,int index)
    {
        var spots = Locations(id);
        spots.RemoveAt(index);
        if (spots.Count==0) FarmSpots.Remove(id);
        else FarmSpots[id] = spots[0];
        if (spots.Count<2) ExtraSpots.Remove(id);
        else ExtraSpots[id] = spots.Skip(1).ToList();
    }
    internal void ResetFarmPull()
    {
        var defaults = new Options();
        FarmSearchRadius = defaults.FarmSearchRadius;
        FarmSize = defaults.FarmSize;
        FarmRadius = defaults.FarmRadius;
        FarmSeconds = defaults.FarmSeconds;
        FarmMinHp = defaults.FarmMinHp;
        FarmRanged = defaults.FarmRanged; FarmRally = defaults.FarmRally;
    }
    internal bool UpgradeFarm()
    {
        if (Version >= 2) return false;
        // Only migrate an untouched set. A smaller group or radius may be intentional.
        if ((FarmSize, FarmRadius, FarmSeconds, FarmMinHp, FarmRanged) == (4, 22, 12, 65, true))
            ResetFarmPull();
        Version = 2;
        return true;
    }
    internal void ClampFarm()
    {
        FarmSearchRadius = Math.Clamp(FarmSearchRadius, 10, 100);
        FarmSize = Math.Clamp(FarmSize, 1, 20);
        FarmRadius = Math.Clamp(FarmRadius, 8, 30);
        FarmSeconds = Math.Clamp(FarmSeconds, 5, 60);
        FarmMinHp = Math.Clamp(FarmMinHp, 0, 100);
    }
    public ushort SouthernFarm, ZadnorFarm;
    public ushort FarmChoice(uint zone) => zone == 920 ? SouthernFarm : ZadnorFarm;
    internal void SelectFarm(SummonChain chain, bool enabled)
    {
        chain.Select(FarmChains, enabled);
        if (!enabled && FarmChoice(chain.Zone) != chain.Ce) return;
        ushort id = enabled ? chain.Ce : (ushort)0;
        if (chain.Zone == 920) SouthernFarm = id;
        else ZadnorFarm = id;
    }
    public HashSet<ushort> FarmChains = new();
    public Dictionary<ushort, FarmSpot> FarmSpots = new();
    public uint MountId;
    public uint SouthernCamp, ZadnorCamp;
    public int SouthernAreas, ZadnorAreas;
    internal Sectors Areas(uint zone, int homeArea)
        => Sectors.ForCamp(zone == 920 ? SouthernAreas : ZadnorAreas, homeArea);
    internal void SaveAreas(uint zone, Rules.Pad camp, Sectors areas)
    {
        if (zone == 920) { SouthernCamp = camp.Name; SouthernAreas = areas.Mask; }
        if (zone == 975) { ZadnorCamp = camp.Name; ZadnorAreas = areas.Mask; }
    }
    public bool CeAi = true;
    public bool Manual = true, Dodge = true, Defense = true;
    public bool ReserveInterrupts = true;
    public int DefenseHp = 55;
    // BozjaKR_NoT
    public bool AutoReflect, AutoReraiser;
    public int ReflectRefresh = 3;
    public bool ExchangeProofs;
    // Preserve the saved opt-out from 0.4.5–0.4.7. The entry window is now the main panel.
    public bool OpenConfigOnEntry = true;
    public bool ShowCounters, Compact;
    public uint Camp(uint zone) => zone == 920 ? SouthernCamp : ZadnorCamp;
    public void Remember(uint zone, uint camp)
    {
        if (Activities.Preferred(zone, camp) is { } target)
            SaveAreas(zone, target, Areas(zone, target.Area));
    }
}
