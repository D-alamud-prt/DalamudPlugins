using System.Text.RegularExpressions;
namespace BozjaKR;

enum ProofStep { Idle, Travel, Menu, Prompt, Verify, Done }

// One committed exchange per trip. Progress only from the exact councilor menu,
// then the cost prompt, then the server's updated balance.
sealed class ProofTrade
{
    public const uint Zone = 975, Councilor = 1036725, Unlock = 69630, Dialogue = 721615;
    public const uint Cost = 20_000_000, Cap = 25_870_000;
    public ProofStep Step { get; private set; }
    public bool Active => Step != ProofStep.Idle;
    public bool Talking => Step >= ProofStep.Menu;
    public ulong Actor { get; private set; }
    uint before;
    long deadline;
    public bool Expired(long now) => Active && now >= deadline;

    public static bool CanStart(uint zone, uint amount, bool enabled, bool unlocked,
        bool fighting, bool skirmish, bool engagement, bool travelling)
        => zone == Zone && enabled && unlocked && amount is >= Cost and <= Cap &&
           !fighting && !skirmish && !engagement && !travelling;

    public void Reset() { Step = ProofStep.Idle; Actor = before = 0; deadline = 0; }
    public void Start(long now) { Reset(); Step = ProofStep.Travel; deadline = now + 120000; }
    public bool BeginTalk(uint baseId, ulong actor, long now)
    {
        if (Step != ProofStep.Travel || Expired(now) || baseId != Councilor || actor == 0) return false;
        Actor = actor; Step = ProofStep.Menu; deadline = now + 30000;
        return true;
    }
    static string Clean(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)))
        .TrimEnd('.', '。').ToLowerInvariant();
    public static int FindChoice(IReadOnlyList<string> rows, string label)
    {
        string expected = Clean(label);
        if (expected.Length == 0) return -1;
        int found = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (Clean(rows[i]) != expected) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }
    public int Choose(IReadOnlyList<string> rows, string label)
    {
        if (Step != ProofStep.Menu) return -1;
        int choice = FindChoice(rows, label);
        if (choice >= 0) Step = ProofStep.Prompt;
        return choice;
    }
    public bool Confirm(string prompt, string proofName, uint balance)
    {
        if (Step != ProofStep.Prompt || balance is < Cost or > Cap) return false;
        string text = Clean(prompt).Replace(",", "").Replace("，", "")
            .Replace("2천만", "20000000").Replace("2000만", "20000000");
        string item = Clean(proofName);
        if (item == "proofsofmettle")
        {
            text = text.Replace("proofsofmettle", "proofofmettle");
            item = "proofofmettle";
        }
        if (item.Length < 3 || !text.Contains(item) || text.Contains("훈장") || text.Contains("포기") ||
            text.Contains("취소") || text.Contains("sunof") || text.Contains("명예")) return false;
        var values = Regex.Matches(text, "[0-9]+").Select(m => m.Value).ToArray();
        // Q2 shows the current total, the cost, and the reward. Some clients omit the total.
        if (values.Length == 3 && values[0] != balance.ToString()) return false;
        if (values.Length is not (2 or 3)) return false;
        if ((values[^2], values[^1]) is not (("20000000", "3") or ("3", "20000000"))) return false;
        before = balance; Step = ProofStep.Verify;
        return true;
    }
    public bool Observe(uint? balance)
    {
        if (Step == ProofStep.Verify && balance.HasValue && balance.Value == before - Cost)
            Step = ProofStep.Done;
        return Step == ProofStep.Done;
    }
}
