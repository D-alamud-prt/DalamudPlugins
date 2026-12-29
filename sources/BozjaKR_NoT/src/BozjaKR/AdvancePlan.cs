using System.Numerics;
namespace BozjaKR;

internal enum Phase { Preparing, Running, Finished, Failed, Other }
internal readonly record struct Sight(ushort Id, Vector3 Position, Phase Phase, int Progress);
internal readonly record struct Upcoming(ushort Id, Vector3 Position, bool Preparing, long Until);

// Keep predictions separate from the active combat selection. Never attack from a forecast.
internal sealed class AdvancePlan
{
    readonly Dictionary<ushort, Upcoming> pending = [];
    readonly Dictionary<ushort, int> milestones = [];
    readonly Dictionary<ushort, long> lastSeen = [];
    readonly Dictionary<ushort, Vector3> positions = [];
    readonly HashSet<ushort> seen = [];
    readonly List<ushort> expired = [];
    public Upcoming Next { get; private set; }

    // Skirmish-to-skirmish links only. CEs have their own registration flow.
    public static ushort Successor(ushort id) => id switch
    {
        1597 => 1599,
        1598 => 1600,
        1602 => 1605,
        1603 => 1606,
        1607 => 1612,
        1610 => 1614,
        1613 => 1611,
        1615 => 1616,
        1622 => 1617,
        1623 => 1618,
        1625 => 1626,
        1627 => 1621,
        1628 => 1624,
        1739 => 1740,
        _ => 0
    };

    public void Reset()
    {
        pending.Clear(); milestones.Clear(); positions.Clear(); lastSeen.Clear();
        Next = default;
    }

    public void Drop(ushort id)
    {
        pending.Remove(id);
        if (Next.Id == id) Next = default;
    }

    public void Observe(uint zone, int sector, Vector3 player, IReadOnlyList<Sight> rows,
        IReadOnlySet<ushort> excluded, Selection selection, long now, Func<Vector3?> resolve1617)
    {
        ObserveSelected(zone, Sectors.One(sector), player, rows, excluded, selection, now, resolve1617);
    }
    public void ObserveSelected(uint zone, Sectors sectors, Vector3 player, IReadOnlyList<Sight> rows,
        IReadOnlySet<ushort> excluded, Selection selection, long now, Func<Vector3?> resolve1617)
    {
        seen.Clear();
        foreach (var row in rows)
        {
            if (!sectors.Contains(Sector.Fate(zone, row.Id)) || row.Position == Vector3.Zero ||
                !float.IsFinite(row.Position.LengthSquared())) continue;
            seen.Add(row.Id);
            positions[row.Id] = row.Position;

            lastSeen[row.Id] = now;
            if (row.Phase == Phase.Preparing)
            {
                if (milestones.GetValueOrDefault(row.Id) != -1)
                    pending[row.Id] = new(row.Id, row.Position, true, now + 90000);
                else if (pending.TryGetValue(row.Id, out var known))
                    pending[row.Id] = known with { Position = row.Position };
                milestones[row.Id] = -1;
                continue;
            }
            if (row.Phase == Phase.Other) continue;
            Drop(row.Id);
            ushort next = Successor(row.Id);
            if (next == 0 || !sectors.Contains(Sector.Fate(zone, next))) continue;
            if (row.Phase == Phase.Failed)
            {
                if (pending.TryGetValue(next, out var forecast) && !forecast.Preparing) Drop(next);
                milestones.Remove(row.Id);
                continue;
            }
            int step = row.Progress >= 100 ? 2 : row.Progress >= 95 && row.Phase == Phase.Running ? 1 : 0;
            if (step == 0) { milestones.Remove(row.Id); continue; }
            if (milestones.GetValueOrDefault(row.Id) >= step) continue;
            milestones[row.Id] = step;
            if (excluded.Contains(next) || rows.Any(f => f.Id == next)) continue;
            // Most pairs share an arena. 1617 starts further north than 1622.
            // Prefer a position observed in this run to a map estimate.
            if (!positions.TryGetValue(next, out var dest))
                dest = next == 1617 ? resolve1617() ?? default : row.Position;
            if (dest != Vector3.Zero && float.IsFinite(dest.LengthSquared()))
                pending[next] = new(next, dest, false, now + 45000);
        }

        foreach (var pair in lastSeen)
            if (!sectors.Contains(Sector.Fate(zone, pair.Key)) ||
                (!seen.Contains(pair.Key) && now - pair.Value > 1500 && milestones.GetValueOrDefault(pair.Key) == -1))
                milestones.Remove(pair.Key);
        expired.Clear();
        Upcoming best = default;
        float bestDistance = float.PositiveInfinity;
        foreach (var item in pending.Values)
        {
            if (now >= item.Until || (item.Preparing && !seen.Contains(item.Id) && now - lastSeen[item.Id] > 1500)
                || !sectors.Contains(Sector.Fate(zone, item.Id)) || selection.Deferred(item.Id, now))
            { expired.Add(item.Id); continue; }
            if (excluded.Contains(item.Id)) continue;
            // Prefer a live preparing event, then keep the current route within its tier.
            float distance = item.Id == Next.Id ? -1 : Arrival.Horizontal(player, item.Position);
            if (best.Id == 0 || (item.Preparing && !best.Preparing) ||
               (item.Preparing == best.Preparing && distance < bestDistance))
            { best = item; bestDistance = distance; }
        }
        foreach (ushort id in expired) pending.Remove(id);
        Next = best;
    }

    public bool CanMove(ushort active, bool combat, bool imminent)
        => Next.Id != 0 && active == 0 && !combat && !imminent;
}
