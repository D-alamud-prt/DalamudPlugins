namespace BozjaKR;

// BozjaKR_NoT: weather forecast for the Southern Front and Zadnor.
// Weather changes every 8 Eorzean hours (1400 s) and follows from server time alone.
// Rates are WeatherRate rows 124 and 130 of the game data.
internal static class Forecast
{
    public const int Period = 1400, Count = 5;
    static readonly (byte Id, int Rate)[] south = [(2,52),(7,12),(5,12),(9,12),(11,12)];
    static readonly (byte Id, int Rate)[] zadnor = [(2,60),(7,10),(5,10),(9,10),(15,10)];

    public static bool Covers(uint zone) => zone is 920 or 975;

    public static string? Name(byte id) => id switch
    {
        2 => "맑음", 5 => "바람", 7 => "비", 9 => "번개", 11 => "모래먼지", 15 => "눈", _ => null
    };

    static int Chance(long unix)
    {
        long bell = unix / 175;
        uint seed = (uint)(unix / 4200 * 100 + (bell + 8 - bell % 8) % 24);
        uint mixed = (seed << 11) ^ seed;
        return (int)(((mixed >> 8) ^ mixed) % 100);
    }

    public static byte At(uint zone, long unix)
    {
        int chance = Chance(unix);
        foreach (var (id, rate) in zone == 920 ? south : zadnor)
            if ((chance -= rate) < 0) return id;
        return 0;
    }

    // The current weather comes first, then the following ones.
    public static byte[] Upcoming(uint zone, long unix)
        => Enumerable.Range(0, Count).Select(i => At(zone, unix + (long)i * Period)).ToArray();

    public static string Remaining(long unix)
    {
        long left = Period - unix % Period;
        return left < 60 ? "1분 이내" : $"{(left + 59) / 60}분 후";
    }
}
