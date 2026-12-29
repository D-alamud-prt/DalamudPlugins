using System.Numerics;

namespace BozjaKR;

enum CampStep { Approach, Settle, Transfer, Return, Arrived }
internal readonly record struct CampPlan(CampStep Step, Vector3 Point = default);

// Lifestream accepts a request before the game has actually moved the player.
// Only a position check at the requested pad completes a trip.
internal sealed class CampRoute
{
    uint near;
    long since;

    public static bool AwayAfterCe(uint zone, ushort id, int preferred)
    {
        int area = Sector.Ce(zone, id);
        return preferred is >= 1 and <= 3 && area > 0 && area != preferred;
    }

    public static bool StartPointPrompt(uint zone, string prompt)
    {
        string text = RecruitmentPlan.Clean(prompt);
        if (text.EndsWith('?')) text = text[..^1];
        return (zone, text) is (975, "자트노르고원시작지점으로돌아가시겠습니까")
            or (920, "보즈야남부전선시작지점으로돌아가시겠습니까");
    }

    public static bool CanSelect(bool active, long ceLast, long waitUntil, long now)
        => !active || (ceLast == 0 && now >= waitUntil);

    public static bool NeedsTransferFromBase(uint zone, Rules.Pad target, Vector3 pos)
        => Rules.AtBase(zone, pos) && target.Name != Rules.Pads(zone)[0].Name;

    public void Reset() { near = 0; since = 0; }

    public CampPlan Next(uint zone, Rules.Pad target, Vector3 pos, bool returnFirst, long now)
    {
        if (Rules.Arrived(target, pos)) { Reset(); return new(CampStep.Arrived); }
        var pads = Rules.Pads(zone);
        var source = pads.MinBy(p => p.Distance(pos))!;
        bool entrance = source == pads[0] && source.Distance(pos) <= 100;
        if (!entrance && (returnFirst || source.Distance(pos) > 65))
        {
            Reset();
            return new(CampStep.Return);
        }
        // The crystal can be absent from the object table while the zone loads.
        // Approach a walkable point on the near side, outside its collision volume.
        var delta = pos - source.Position;
        delta.Y = 0;
        if (Vector3.Distance(source.Position, pos) > 4.1f || source == target)
        {
            Reset();
            var dir = delta.LengthSquared() < .01f ? Vector3.UnitX : Vector3.Normalize(delta);
            return new(CampStep.Approach, source.Position + dir * 3.35f);
        }
        if (near != source.Name) { near = source.Name; since = now; }
        return new(now - since < 400 ? CampStep.Settle : CampStep.Transfer);
    }
}
