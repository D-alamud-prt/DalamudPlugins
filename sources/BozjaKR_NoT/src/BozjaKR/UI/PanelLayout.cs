using System.Numerics;
using System.Text;

namespace BozjaKR.UI;

// Sizes are in Dalamud's unscaled window units.
internal sealed class PanelLayout(bool compact)
{
    public static readonly Vector2 SettingsMinimum = new(480, 260);
    Vector2 fullSize = new(540, 680);
    Vector2? compactSize;
    public bool Compact { get; private set; } = compact;
    // BozjaKR_NoT: height of the weather lines while they are shown.
    public float Extra { get; set; }
    public Vector2 Minimum => (Compact ? new Vector2(248, 120) : new Vector2(248, 152)) + new Vector2(0, Extra);
    public Vector2 Size => Compact ? compactSize ?? new Vector2(Math.Min(fullSize.X, 360), 165) : fullSize;

    public bool ChangeMode(bool next)
    {
        if (next == Compact) return false;
        Compact = next;
        return true;
    }

    public void Remember(Vector2 size)
    {
        if (Compact) compactSize = Vector2.Max(Minimum, size);
        else fullSize = Vector2.Max(Minimum, size);
    }

    // ImGui does not apply the text wrap stack to native radio and checkbox labels.
    public static string Wrap(string text, float width, Func<string, float> measure)
    {
        if (measure(text) <= width) return text;
        var result = new StringBuilder();
        string line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = line.Length == 0 ? word : line + " " + word;
            if (measure(candidate) <= width) { line = candidate; continue; }
            if (line.Length != 0) result.Append(line).Append('\n');
            line = "";
            foreach (var rune in word.EnumerateRunes())
            {
                if (line.Length != 0 && measure(line + rune) > width)
                {
                    result.Append(line).Append('\n');
                    line = "";
                }
                line += rune;
            }
        }
        return result.Append(line).ToString();
    }
}
