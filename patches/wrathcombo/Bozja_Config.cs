using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using ImGuiNET = Dalamud.Bindings.ImGui.ImGui;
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
                        DrawSliderInt(1, 100, Values[$"Bozja_{role}_{key}_Health"],
                            Generics.StopFriendlyHpPercent100, 200);

            // 로스트 액션 옵션마다: 특정 돌발(FATE)·비상 임무(CE)에서만 쓰기
            foreach (var role in Roles)
                foreach (var def in LostActions)
                    if (name == $"Bozja_{role}_{def.Key}")
                    {
                        EventFilter.Draw(name);
                        return;
                    }
        }
    }

    /// <summary>
    /// 로스트 액션별 "이 돌발/비상 임무에서만 사용" 목록. 플러그인 설정 폴더의 BozjaEventFilter.json 에 저장한다.
    /// 목록이 비어 있으면 어디서나 쓴다. 이름 일부만 적어도 된다(포함 여부로 비교).
    /// </summary>
    internal static class EventFilter
    {
        private static Dictionary<string, string>? _data;
        private static readonly Dictionary<string, string> Inputs = new();

        private static string FilePath =>
            Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "BozjaEventFilter.json");

        private static Dictionary<string, string> Data
        {
            get
            {
                if (_data is not null) return _data;
                try
                {
                    _data = File.Exists(FilePath)
                        ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new()
                        : new();
                }
                catch (Exception e)
                {
                    Svc.Log.Warning($"[Bozja] BozjaEventFilter.json 읽기 실패: {e.Message}");
                    _data = new();
                }
                return _data;
            }
        }

        private static void Save()
        {
            try
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e)
            {
                Svc.Log.Warning($"[Bozja] BozjaEventFilter.json 저장 실패: {e.Message}");
            }
        }

        private static List<string> Lines(string key) =>
            Data.TryGetValue(key, out var v)
                ? v.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList()
                : [];

        /// 이 프리셋을 지금 써도 되는가 (목록이 비었거나, 지금 참여 중인 돌발/CE 이름이 목록과 맞을 때)
        internal static bool Allows(string key)
        {
            var lines = Lines(key);
            if (lines.Count == 0) return true;
            var current = CurrentEventNames();
            return current.Any(c => lines.Any(l => c.Contains(l, StringComparison.OrdinalIgnoreCase)));
        }

        /// 지금 참여 중인 돌발(FATE)과 비상 임무(CE) 이름
        internal static List<string> CurrentEventNames()
        {
            var list = new List<string>();
            try { AddFate(list); } catch { /* 구조체가 맞지 않으면 무시 */ }
            try { AddCriticalEngagement(list); } catch { /* 구조체가 맞지 않으면 무시 */ }
            return list;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void AddFate(List<string> list)
        {
            var fm = FateManager.Instance();
            if (fm is null || fm->CurrentFate is null) return;
            var name = fm->CurrentFate->Name.ToString();
            if (!string.IsNullOrWhiteSpace(name)) list.Add(name);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void AddCriticalEngagement(List<string> list)
        {
            if (!IsInBozja) return;
            var container = DynamicEventContainer.GetInstance();
            if (container is null) return;
            var ev = container->GetCurrentEvent();
            if (ev is null) return;
            var name = ev->Name.ToString();
            if (!string.IsNullOrWhiteSpace(name)) list.Add(name);
        }

        internal static void Draw(string key)
        {
            var count = Lines(key).Count;
            var label = count == 0
                ? "특정 돌발/비상 임무에서만 사용 (지금: 어디서나)"
                : $"특정 돌발/비상 임무에서만 사용 (지금: {count}곳에서만)";
            if (!ImGuiNET.TreeNode($"{label}##bozjaev_{key}")) return;

            ImGuiNET.TextWrapped("한 줄에 하나씩 이름을 적으면 그 돌발/비상 임무에 참여 중일 때만 이 기술을 씁니다. 이름 일부만 적어도 됩니다. 비우면 어디서나 씁니다.");
            if (!Inputs.TryGetValue(key, out var text))
                text = Data.TryGetValue(key, out var v) ? v : "";
            if (ImGuiNET.InputTextMultiline($"##bozjaevtext_{key}", ref text, 2000, new System.Numerics.Vector2(320, 70)))
            {
                Inputs[key] = text;
                Data[key] = text;
                Save();
            }

            var current = CurrentEventNames();
            if (current.Count == 0)
                ImGuiNET.TextDisabled("지금 참여 중인 돌발/비상 임무 없음");
            foreach (var c in current)
            {
                if (ImGuiNET.Button($"지금 참여 중: {c} → 추가##bozjaevadd_{key}_{c}"))
                {
                    text = (text.TrimEnd() + "\n" + c).Trim();
                    Inputs[key] = text;
                    Data[key] = text;
                    Save();
                }
            }
            ImGuiNET.TreePop();
        }
    }
}
