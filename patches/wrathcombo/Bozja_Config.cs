using System.Collections.Generic;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Resources.Localization.JobConfigs;
using static WrathCombo.Window.Functions.UserConfig;

namespace WrathCombo.Combos.PvE;

// D-alamud-prt 패치판 (DalamudPlugins/patches/wrathcombo/Bozja_Config.cs 로 덮어씀)
internal static partial class Bozja
{
    internal static class Config
    {
        /// HP 기준이 있는 로스트 액션과 기본값(%). 설정 이름은 원본과 같은 "Bozja_{역할}_{이름}_Health".
        private static readonly (string Key, int Default)[] HealthKeys =
        [
            ("LostCure", 50),
            ("LostCure2", 50),
            ("LostCure3", 50),
            ("LostCure4", 50),
            ("LostFullCure", 30),
            ("LostAethershield", 70),
            ("LostReraise", 10),
        ];

        private static readonly Dictionary<string, UserInt> Values = Build();

        private static Dictionary<string, UserInt> Build()
        {
            var d = new Dictionary<string, UserInt>();
            foreach (var role in Roles)
                foreach (var (key, def) in HealthKeys)
                {
                    var name = $"Bozja_{role}_{key}_Health";
                    d[name] = new UserInt(name, def);
                }
            return d;
        }

        internal static int Health(string role, string key) =>
            Values.TryGetValue($"Bozja_{role}_{key}_Health", out var v) ? v : 50;

        internal static void Draw(Preset preset)
        {
            var name = preset.ToString();
            foreach (var role in Roles)
                foreach (var (key, _) in HealthKeys)
                    if (name == $"Bozja_{role}_{key}")
                    {
                        DrawSliderInt(1, 100, Values[$"Bozja_{role}_{key}_Health"],
                            Generics.StopFriendlyHpPercent100, 200);
                        return;
                    }
        }
    }
}
