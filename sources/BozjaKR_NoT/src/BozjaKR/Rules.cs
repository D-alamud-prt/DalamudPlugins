using System.Numerics;
namespace BozjaKR;

public static class Rules
{
    public record Pad(uint Name, float X, float Z, int Area, float Y)
    {
        public Vector3 Position => new(X, Y, Z);
        public float Distance(Vector3 p) => Vector2.Distance(new(X, Z), new(p.X, p.Z));
    }
    public static Pad[] Pads(uint map) => map switch
    {
        920 => [new(3529, -202, 847, 1, 5.02f), new(3530, 486.8f, 531.3f, 2, 34.93f),
                new(3531, -258, 534.4f, 2, 35.93f), new(3575, 169.8f, 192.3f, 3, 2.95f)],
        975 => [new(3664, 679.7f, 660, 0, 297.29f), new(3665, -356.5f, 758.4f, 1, 286.03f),
                new(3666, -689.4f, -292.2f, 2, 276.54f), new(3667, 106.4f, -130.8f, 3, 300.95f)],
        _ => []
    };
    public static bool Arrived(Pad pad, Vector3 pos) => pad.Distance(pos) <= 12 && Math.Abs(pos.Y - pad.Y) < 8;
    public static bool AtBase(uint map, Vector3 pos)
        => (map is 920 or 975) && Pads(map)[0].Distance(pos) < 55;
    public static bool Regular(uint map, int id) => map switch
    {
        920 => id is >= 1 and <= 15 and not (4 or 8 or 12),
        975 => id is >= 17 and <= 31 and not (19 or 23 or 31),
        _ => false
    };
    public static bool Enter(uint seconds, bool inSkirmish = true) => !inSkirmish || seconds is > 0 and <= 10;
    public static bool Target(ushort selected, ushort current, ushort mob) => selected != 0 && current == selected && mob == selected;
    public static float Clearance(Vector3 a, Vector3 b, Vector3 mob)
    {
        var d = b - a;
        var t = Math.Clamp(Vector3.Dot(mob - a, d) / Math.Max(.001f, d.LengthSquared()), 0, 1);
        return Vector3.Distance(a + t * d, mob);
    }
}

public enum Mode : byte { Off = 0, Auto = 1, Manual = 3, Henched = 5 }
public sealed class Rotation(Action<Mode> send)
{
    public Mode Active { get; private set; }
    public bool Manual { get; set; }
    public bool InField => Active is Mode.Henched or Mode.Manual;
    public int Commands { get; private set; }
    readonly Engagement engagement = new();
    public void Set(Mode m)
    {
        if (Active == m) return;
        send(m);
        Commands++;
        Active = m;
        engagement.Reset();
    }
    public bool Field(bool inside, long now) => Track(inside, false, false, now);
    public bool Track(bool inside, bool listed, bool completed, long now)
    {
        if (inside && !completed) Set(Manual ? Mode.Manual : Mode.Henched);
        if (InField && !engagement.Keep(listed, inside, completed, now)) Set(Mode.Off);
        return InField;
    }
}

public enum Request { None, Register, Enter }

public sealed class Requests
{
    int previousId;
    Request previous;
    long sent;
    public Request Decide(uint map, int count, int id, bool registering, bool canEnter, uint seconds, long now, bool inSkirmish = true)
    {
        if (count is < 1 or > 3 || !Rules.Regular(map, id)) return Request.None;
        Request want = canEnter && Rules.Enter(seconds, inSkirmish) ? Request.Enter :
                        registering && !canEnter ? Request.Register : Request.None;
        if (previousId == id && previous == want && now - sent < 3000) return Request.None;
        return want;
    }
    public void Sent(int id, Request action, long now)
    {
        previousId = id; previous = action; sent = now;
    }
    // Recover a delayed or manually opened Korean dialog only for the
    // currently eligible event. A partial title is never sufficient.
    public static bool EntryPrompt(string prompt, string name)
    {
        var clean = RecruitmentPlan.Clean(prompt);
        var title = RecruitmentPlan.Clean(name);
        return title.Length >= 3 && (clean == $"'{title}'전투에입장하시겠습니까?" ||
            clean == $"「{title}」전투에입장하시겠습니까?" || clean == $"{title}전투에입장하시겠습니까?");
    }
    public static bool Matches(string prompt, string name, Request action)
    {
        prompt = RecruitmentPlan.Clean(prompt);
        name = RecruitmentPlan.Clean(name);
        if (name.Length < 3 || !prompt.Contains(name, StringComparison.Ordinal) ||
            new[] { "취소", "포기", "철회", "탈퇴", "이탈", "퇴장", "불참", "기권", "소모", "사용", "cancel", "withdraw", "leave" }.Any(w => prompt.Contains(w, StringComparison.OrdinalIgnoreCase))) return false;
        if (action == Request.Enter && prompt.Contains("전투에입장")) return EntryPrompt(prompt, name);
        return action switch
        {
            Request.Register => prompt.Contains("신청") || prompt.Contains("등록") || prompt.Contains("register", StringComparison.OrdinalIgnoreCase),
            Request.Enter => !prompt.Contains("신청") && !prompt.Contains("등록") && (prompt.Contains("입장") || prompt.Contains("참전") || prompt.Contains("출격") || prompt.Contains("돌입") || prompt.Contains("이동") || prompt.Contains("참가") || prompt.Contains("commence", StringComparison.OrdinalIgnoreCase)),
            _ => false
        };
    }
}
