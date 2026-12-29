using System.Numerics;
namespace BozjaKR;

// BNpcName IDs identify field enemies across languages. The same species in
// another territory may have a different ID. Duels and raids are never selected.
internal sealed record SummonChain(uint Zone, uint Enemy, ushort Ce, ushort FollowCe, params ushort[] Fates)
{
    public int Area => Sector.Ce(Zone, Ce);
    public bool LinkedCe(ushort id) => id != 0 && (id == Ce || id == FollowCe);
    public bool Eligible(uint name, ushort fate, bool engaged, bool mine)
        => name == Enemy && fate == 0 && (!engaged || mine);
    public static readonly SummonChain[] All =
    [
        new(920, 9522, 2, 0),
        new(920, 9523, 5, 0),
        new(920, 9519, 1, 0, 1604),
        new(920, 9517, 3, 0, 1601),
        new(920, 9547, 9, 10),
        new(920, 9544, 6, 0, 1609),
        new(920, 9539, 7, 0, 1608),
        new(920, 9430, 11, 15),
        new(920, 9564, 13, 0, 1625, 1626),
        new(920, 9559, 14, 0, 1620),
        new(975, 10122, 21, 0),
        new(975, 10124, 20, 0),
        new(975, 10132, 17, 0, 1719),
        new(975, 10131, 29, 0, 1722),
        new(975, 10145, 24, 0),
        new(975, 10146, 26, 0),
        new(975, 10143, 22, 0, 1729),
        new(975, 10138, 25, 0, 1727),
        new(975, 10163, 27, 0),
        new(975, 10162, 30, 0),
        new(975, 10155, 28, 0, 1733),
        new(975, 10160, 18, 0, 1739, 1740)
    ];
    public static SummonChain? Pick(uint zone, int area, HashSet<ushort> enabled)
        => Array.Find(All, c => c.Zone == zone && c.Area == area && enabled.Contains(c.Ce));
    public void Select(HashSet<ushort> enabled, bool value)
    {
        foreach (var c in All) if (c.Zone == Zone && c.Area == Area) enabled.Remove(c.Ce);
        if (value) enabled.Add(Ce);
    }
}

// The cooldown and instance kill counter aren't exposed. Pause on observable signals only.
internal sealed class FarmWindow
{
    ushort chain;
    long resume;
    public void Reset() { chain = 0; resume = 0; }
    public bool Available(SummonChain row, bool fate, bool ce, long now)
    {
        if (chain != row.Ce) { chain = row.Ce; resume = 0; }
        if (fate || ce) resume = now + 90000;
        return now >= resume;
    }
}

[Serializable]
public sealed class FarmSpot
{
    public float X, Y, Z;
    public int TargetCount;
    public int Goal(int standard) => TargetCount is >= 1 and <= 20 ? TargetCount : standard;
    public Vector3 Point() => new(X, Y, Z);
    public static FarmSpot At(Vector3 p) => new() { X = p.X, Y = p.Y, Z = p.Z };
    public const int DefaultSearch = 50;
    public bool Contains(Vector3 p, int searchRadius) =>
        Arrival.Horizontal(Point(), p) <= searchRadius;
}
