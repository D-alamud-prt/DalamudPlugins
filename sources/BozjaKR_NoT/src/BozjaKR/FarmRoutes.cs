using System.Numerics;

namespace BozjaKR;

// Approximate pack centres derived from 330 map markers in ClassicRagu/xivfo,
// revision ff154e5f73f08816f83ae7b80c9399e161d5efc0 (see README). The markers
// describe groups, not species. Only a live BNpcName match is eligible to pull.
internal readonly record struct Pack(uint Zone, int Area, float X, float Y, int Markers, string Lane)
{
    public Vector3 World(float height) => new(
        (X - 21.5f) * 2048 / 41 + (Zone == 920 ? 127 : 0), height,
        (Y - 21.5f) * 2048 / 41 + (Zone == 920 ? 424 : 0));

    public static readonly Pack[] All =
    [
        new(920, 1, 18.01f, 26.45f, 10, "A"),
        new(920, 1, 20.17f, 26.80f, 10, "A"),
        new(920, 1, 24.39f, 27.50f, 10, "B"),
        new(920, 1, 27.53f, 28.87f, 10, "B"),
        new(920, 1, 28.56f, 26.17f, 10, "B"),
        new(920, 1, 33.60f, 29.36f, 10, "동쪽"),
        new(920, 2, 18.06f, 20.71f, 9, "C"),
        new(920, 2, 17.50f, 23.34f, 7, "C"),
        new(920, 2, 25.30f, 22.96f, 7, "동부"),
        new(920, 2, 26.80f, 18.39f, 8, "동부"),
        new(920, 2, 31.30f, 16.80f, 7, "동부"),
        new(920, 2, 30.41f, 22.19f, 7, "동부"),
        new(920, 3, 11.29f, 14.96f, 7, "D"),
        new(920, 3, 13.88f, 18.22f, 6, "D"),
        new(920, 3, 14.09f, 15.50f, 7, "D"),
        new(920, 3, 11.24f, 20.24f, 5, "외곽"),
        new(920, 3, 20.70f, 18.02f, 6, "외곽"),
        new(920, 3, 20.87f, 14.59f, 7, "외곽"),
        new(920, 3, 24.43f, 17.19f, 7, "외곽"),
        new(975, 1, 28.09f, 29.20f, 12, "남부"),
        new(975, 1, 24.85f, 31.03f, 12, "남부"),
        new(975, 1, 22.88f, 34.20f, 12, "남부"),
        new(975, 1, 24.00f, 37.43f, 12, "남부"),
        new(975, 1, 29.38f, 35.33f, 12, "남부"),
        new(975, 2, 8.57f, 34.48f, 12, "서부"),
        new(975, 2, 7.14f, 28.79f, 12, "서부"),
        new(975, 2, 4.72f, 25.28f, 12, "서부"),
        new(975, 2, 8.03f, 24.03f, 12, "서부"),
        new(975, 2, 11.58f, 27.65f, 12, "서부"),
        new(975, 3, 12.00f, 13.60f, 12, "북부"),
        new(975, 3, 14.58f, 10.30f, 12, "북부"),
        new(975, 3, 25.51f, 14.27f, 12, "북부"),
        new(975, 3, 20.34f, 16.48f, 12, "북부"),
        new(975, 3, 16.70f, 16.73f, 12, "북부"),
    ];
}

internal sealed class FarmCircuit
{
    // A/B/C/D follow the southern front pack order in BozjaBuddy's PEBE
    // cluster guide. Visit the fallback packs only after an unproductive lap.
    readonly HashSet<string> tried = [];
    readonly Dictionary<Pack,long> resting = [];
    Pack[] lap = [];
    int index, remaining;
    bool productive;
    public Pack? Current { get; private set; }
    public Vector3? Ground { get; private set; }
    public Vector3? Observed { get; private set; }
    long emptySince = -1;
    public void Reset()
    {
        tried.Clear(); resting.Clear(); lap = []; index = remaining = 0; productive = false;
        Current = null; Ground = Observed = null; emptySince = -1;
    }
    public void Next(long now = 0)
    {
        if (Current is Pack pack)
        {
            if (now>0) resting[pack] = now+25000;
            index = (index + 1) % lap.Length;
            if (--remaining == 0)
            {
                if (productive || pack.Zone == 975) remaining = lap.Length;
                else { tried.Add(pack.Lane); lap = []; }
                productive = false;
            }
        }
        Current = null; Ground = Observed = null; emptySince = -1;
    }
    public Pack Choose(SummonChain chain, Vector3 pos, List<Vector3>? free = null, long now = 0, int range = 50)
    {
        if (Current is Pack current) return current;
        if (lap.Length == 0)
        {
            var candidates = Pack.All.Where(p => p.Zone == chain.Zone && p.Area == chain.Area).ToList();
            if (candidates.All(p => tried.Contains(p.Lane))) tried.Clear();
            var first = candidates.Where(p => !tried.Contains(p.Lane))
                .OrderBy(p=>resting.GetValueOrDefault(p)>now)
                .ThenByDescending(p=>free?.Count(m=>Arrival.Horizontal(m,p.World(pos.Y))<=Math.Min(85,range))??0)
                .ThenBy(p => chain.Zone == 920 && p.Lane is not ("A" or "B" or "C" or "D"))
                .ThenBy(p => Arrival.Horizontal(pos, p.World(pos.Y))).First();
            lap = candidates.Where(p => p.Lane == first.Lane).ToArray();
            index = Array.IndexOf(lap, first);
            remaining = lap.Length;
        }
        if (free != null && now>0)
        {
            int start = index;
            index = Enumerable.Range(0,lap.Length).Select(i=>(start+i)%lap.Length)
                .OrderBy(i=>resting.GetValueOrDefault(lap[i])>now)
                .ThenByDescending(i=>free.Count(m=>Arrival.Horizontal(m,lap[i].World(pos.Y))<=Math.Min(85,range)))
                .First();
        }
        Current = lap[index];
        return lap[index];
    }
    public void Engaged() { productive = true; Found(); }
    public bool Project(Vector3? ground)
    {
        if (Current is not Pack pack || ground is not Vector3 point || !float.IsFinite(point.LengthSquared()) ||
            Arrival.Horizontal(point, pack.World(point.Y)) > 25) return false;
        Ground = point;
        return true;
    }
    public void Observe(List<Vector3> points, Vector3 pos, int searchRadius = FarmSpot.DefaultSearch)
    {
        if (points.Count == 0 || Current is not Pack pack || Observed.HasValue) return;
        // Keep a real spawn position in the densest group rather than a midpoint
        // that might lie on an obstruction. Ignore strays on the way from camp.
        var near = points.Where(p => Arrival.Horizontal(p, pack.World(p.Y)) <= 85).ToList();
        if (near.Count == 0) return;
        Observed = near.OrderByDescending(p => near.Count(q => Arrival.Horizontal(p,q) <= searchRadius))
            .ThenBy(p => Arrival.Horizontal(p,pos)).First();
    }
    public void Found() => emptySince = -1;
    public bool Empty(bool nearby, long now)
    {
        if (!nearby) { Found(); return false; }
        if (emptySince < 0) emptySince = now;
        return now - emptySince >= 6000;
    }
}

internal static class FarmMode
{
    public static SummonChain? Resolve(uint zone, ushort last, int preferred, HashSet<ushort> enabled)
        => SummonChain.All.Where(c => c.Zone == zone && enabled.Contains(c.Ce))
            .OrderByDescending(c => c.Ce == last).ThenByDescending(c => c.Area == preferred).FirstOrDefault();
    public static Rules.Pad Destination(SummonChain chain, uint saved)
        => Rules.Pads(chain.Zone).Where(p => p.Area == chain.Area).OrderByDescending(p => p.Name == saved).First();
    public static bool Allows(SummonChain? farm, bool linked, ushort id, bool ce)
        => farm == null || (linked && (ce ? farm.LinkedCe(id) : farm.Fates.Contains(id)));
}
