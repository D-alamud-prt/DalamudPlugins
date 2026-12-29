using System.Text.RegularExpressions;
namespace BozjaKR;

// BozjaKR_NoT 추가 기능의 판단 규칙. 게임 없이 테스트할 수 있게 분리했다.
internal sealed class LostPlan
{
    public const ushort SikhFate = 1735;          // 시크족과 재회하다
    public const uint Reflect = 20711, Reraiser = 20736;
    public const uint ReflectStatus = 2337;
    public const float QueueWindow = .5f;
    public const long ItemHold = 60000;
    public long ReflectNext, ItemNext;
    // A death consumes the effect, so the hold after the last item no longer applies.
    public void Reset() => ReflectNext = ItemNext = 0;
    public static bool Refresh(float? left, int threshold) => left is not float t || (threshold > 0 && t <= threshold);
    public static bool Reraise(uint id, string name) => id is 2355 or 4846 ||
        name.Contains("리레이", StringComparison.Ordinal) || name.Contains("Reraise", StringComparison.OrdinalIgnoreCase);
    public static string Retype(string json) => Regex.Replace(json, @", BozjaKR(?=[""\],])", ", BozjaKR_NoT");
}
