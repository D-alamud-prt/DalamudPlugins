using BozjaKR.UI;
using Dalamud.Game.ClientState.Conditions;
using FateState = Dalamud.Game.ClientState.Fates.FateState;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using System.Numerics;
using static BozjaKR.UI.OcelotWidgets;
namespace BozjaKR;

public unsafe partial class Plugin
{
    static readonly string displayVersion = "v" + typeof(Plugin).Assembly.GetName().Version!.ToString(3);
    readonly WindowSystem windows = new("BozjaKR_NoT");
    readonly PanelWindow mainWindow, configWindow;
    readonly MenuState menu = new();
    readonly Dictionary<(uint, bool), Activity[]> catalog = [];
    static readonly MenuPage[] pages = [
        new("자동화","automation","자동 모드",FontAwesomeIcon.Play),
        new("자동화","movement","이동",FontAwesomeIcon.Running),
        new("자동화","combat","전투",FontAwesomeIcon.ShieldAlt),
        new("활동 선택","fate","일반 돌발",FontAwesomeIcon.Flag),
        new("활동 선택","ce","비상 교전",FontAwesomeIcon.Bolt),
        new("활동 선택","farm","사냥 모드",FontAwesomeIcon.Crosshairs),
        new("일반","ui","화면",FontAwesomeIcon.Desktop),
        new("일반","deps","플러그인 연동",FontAwesomeIcon.Plug)];
    static readonly MenuTexts labels = new("설정 검색", "검색 결과 없음", "메뉴 접기", "메뉴 펼치기");
    string pageId = "automation", filter = "", checkResult = "";
    int area;
    uint editZone;
    bool dirty, expandOnEntry, selectAutoTab, selectFarmTab;
    int browseArea;
    bool Compact => settings.Compact && !expandOnEntry;
    void CompactToggle()
    {
        bool compact = Compact;
        if (!ImGui.Checkbox("간략히", ref compact)) return;
        expandOnEntry = false;
        settings.Compact = compact;
        dirty = true;
    }
    void Draw() { windows.Draw(); if (dirty && !ImGui.IsAnyItemActive()) SaveChanges(); }
    void SaveChanges() { if (dirty) { api.SavePluginConfig(settings); dirty = false; } }
    void OpenPage(string id)
    {
        if (!configWindow.IsOpen || id != pageId) { editZone = client.TerritoryType == 975 ? 975u : 920u; area = 0; filter = ""; menu.Search = ""; }
        pageId = id; configWindow.IsOpen = true;
    }
    sealed class PanelWindow : Window
    {
        readonly Plugin p;
        readonly bool config;
        readonly PanelLayout layout;
        public PanelWindow(Plugin owner, bool settings) : base(settings ? "BozjaKR_NoT 설정###bznot.config" : "BozjaKR_NoT###bznot.main")
        {
            p = owner; config = settings;
            layout = new(owner.settings.Compact);
            Size = config ? new Vector2(760, 620) : layout.Size;
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = config ? PanelLayout.SettingsMinimum : layout.Minimum };
            if (!config) TitleBarButtons.Add(new TitleBarButton
            {
                Icon = FontAwesomeIcon.Cog,
                IconOffset = new Vector2(2, 2),
                Click = m => { if (m == ImGuiMouseButton.Left) { if (p.configWindow.IsOpen) p.configWindow.IsOpen = false; else p.ShowConfig(); } },
                ShowTooltip = () => ImGui.SetTooltip("설정")
            });
        }
        public override void OnClose()
        {
            if (!config) p.expandOnEntry = p.selectAutoTab = p.selectFarmTab = false;
        }
        public override void PreDraw()
        {
            OcelotTheme.Push();
            if (config) return;
            layout.Extra = Forecast.Covers(p.client.TerritoryType) ? 3 * ImGui.GetTextLineHeightWithSpacing() / ImGuiHelpers.GlobalScale : 0;
            // Apply a remembered size only once per switch. Reapplying every frame
            // prevents the native bottom-right resize grip from tracking the mouse.
            SizeCondition = layout.ChangeMode(p.Compact) ? ImGuiCond.Always : ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = layout.Minimum };
            Size = layout.Size;
        }
        public override void PostDraw() => OcelotTheme.Pop();
        public override void Draw()
        {
            if (config) { p.DrawConfig(); return; }
            layout.Remember(ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale);
            p.DrawMain();
        }
    }
    void StartFromField(uint zone, Rules.Pad camp, SummonChain? farm = null)
    {
        if (objects.LocalPlayer is not { } me || cond[ConditionFlag.BetweenAreas] ||
            cond[ConditionFlag.BetweenAreas51]) return;
        var info = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
        int? sector = Sector.Current(zone, me.Position, info == null ? 0 : info->AreaPlaceNameId,
            info == null ? 0 : info->SubAreaPlaceNameId, CurrentFate());
        if (farm != null) StartFarmInSector(zone, farm, sector);
        else StartInSector(zone, camp, sector);
    }
    void StartInSector(uint zone, Rules.Pad camp, int? sector)
    {
        if (settings.Camp(zone) == 0 && sector > 0)
            camp = Rules.Pads(zone).First(c => c.Area == sector);
        // Unknown field position during a map update must not trigger Return.
        Start(zone, camp, sector.HasValue && !settings.Areas(zone, camp.Area).Contains(sector.Value));
    }
    void SetArea(uint zone, int area, bool enabled)
    {
        if (activeFarm != null || Activities.Preferred(zone, settings.Camp(zone)) is not { } camp) return;
        var areas = settings.Areas(zone, camp.Area).Toggle(area, enabled);
        if (!areas.Contains(camp.Area)) camp = Rules.Pads(zone).First(c => areas.Contains(c.Area));
        settings.SaveAreas(zone, camp, areas);
        dirty = true;
        if (!run || map != zone) return;
        pad = camp;
        preview.Reset();
        overrideOnce = 0;
        if (movingAhead != 0 && !areas.Contains(Sector.Fate(map, movingAhead)))
        {
            travel.Stop(); mount.Reset(); ResetAdvance();
        }
    }
    void Start(uint zone, Rules.Pad camp, bool transfer)
    {
        if (activeFarm == null) BeginSession(zone, camp, transfer, null);
    }
    void StartFarmInSector(uint zone, SummonChain row, int? sector)
    {
        if (run || zone != row.Zone || !settings.FarmChains.Contains(row.Ce)) return;
        var camp = FarmMode.Destination(row, settings.Camp(zone));
        BeginSession(zone, camp, sector.HasValue && sector != row.Area, row);
    }
    void BeginSession(uint zone, Rules.Pad camp, bool transfer, SummonChain? farm)
    {
        if (!client.IsLoggedIn || client.TerritoryType != zone || camp.Area == 0) return;
        Stop(); if (!Check()) return;
        if (farm != null && !settings.FarmSpots.ContainsKey(farm.Ce) && !services.HasFarmGround)
        {
            state = "밀집지 지형 확인 불가 · vnavmesh를 업데이트하거나 사냥 지점을 저장해 주세요.";
            return;
        }
        if (farm == null) settings.Remember(zone, camp.Name);
        else settings.SelectFarm(farm, true);
        dirty = true;
        journal.Add("실행", farm == null ? $"{settings.Areas(zone,camp.Area).Label}구역 · 자동 모드 시작" :
            $"{camp.Area}구역 · 사냥 시작",Environment.TickCount64);
        activeFarm = farm;
        pad = camp; map = zone; run = true; home = transfer;
        state = home ? "이동 준비" : farm == null ? "돌발 대기" : "밀집지 탐색";
        if (farm != null) browseArea = farm.Area;
        selectFarmTab = farm != null;
        selectAutoTab = farm == null;
    }
    SummonChain? FarmSelection(uint zone)
        => FarmMode.Resolve(zone, settings.FarmChoice(zone), Activities.Preferred(zone, settings.Camp(zone))?.Area ?? 0,
            settings.FarmChains);
    void FarmButton(uint zone, SummonChain? row)
    {
        bool stop = activeFarm != null;
        using var disabled = ImRaii.Disabled((run && !stop) || (!stop && (zone is not (920 or 975) || client.TerritoryType != zone)));
        if (!ImGuiComponents.IconButtonWithText(stop ? FontAwesomeIcon.Stop : FontAwesomeIcon.Play, stop ? "사냥 중지" : "사냥 시작")) return;
        if (stop) { Stop(); return; }
        if (row == null)
        {
            selectFarmTab = true; selectAutoTab = false; expandOnEntry = true; Show();
            state = "사냥 모드 탭에서 사냥 대상을 선택해 주세요.";
            return;
        }
        StartFromField(zone, FarmMode.Destination(row, settings.Camp(zone)), row);
    }
    string CampName(Rules.Pad camp) => data.GetExcelSheet<Lumina.Excel.Sheets.PlaceName>().GetRowOrDefault(camp.Name)?.Name.ToString() ?? $"#{camp.Name}";
    void DrawMain()
    {
        TitleBarPill("BozjaKR_NoT", run ? activeFarm != null ? "사냥 중" : "자동 실행 중" : "대기", run ? OcelotTheme.GoldBright : OcelotTheme.Slate);
        uint zone = client.TerritoryType;
        var camp = Activities.Preferred(zone, settings.Camp(zone));
        bool auto = run && activeFarm == null;
        using (ImRaii.Disabled(activeFarm != null || (!auto && camp == null)))
        {
            if (ImGuiComponents.IconButtonWithText(auto ? FontAwesomeIcon.Stop : FontAwesomeIcon.Play, auto ? "자동 모드 중지" : "자동 모드 시작"))
            { if (auto) Stop(); else if (camp != null) StartFromField(zone, camp); }
        }
        ContinueRow("▶  사냥 시작");
        FarmButton(zone, FarmSelection(zone));
        ContinueRow("□  간략히"); CompactToggle();
        string mode = $"RSR · {rotation.Active}";
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(mode).X
            <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X) ImGui.SameLine();
        ImGui.TextColored(OcelotTheme.GoldBright, mode);
        WeatherLines(zone);

        // Keep the controls and the gold frame outside the scrolling content.
        float scale = ImGuiHelpers.GlobalScale;
        using var outline = ImRaii.PushColor(ImGuiCol.Border, OcelotTheme.Gold with { W = 0.82f })
            .Push(ImGuiCol.ChildBg, OcelotTheme.NavyDark with { W = 0.38f });
        using var style = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8f * scale)
            .Push(ImGuiStyleVar.ChildBorderSize, MathF.Max(1f, scale))
            .Push(ImGuiStyleVar.WindowPadding, new Vector2(MathF.Round(8f * scale)));
        using var body = ImRaii.Child(Compact ? "bz.summary" : "bz.details", Vector2.Zero, true);
        if (!body) return;
        using var controlBorder = ImRaii.PushColor(ImGuiCol.Border, OcelotTheme.Border);
        using var wrap = ImRaii.TextWrapPos(0);
        ImGui.TextUnformatted(travel.Loading ? "이동 경로 준비 중" : travel.DetourStatus ?? state);
        if (run && activeFarm == null && selected == 0 && !ce.Imminent && filtered != 0)
        {
            if (ImGui.Button("이번 돌발로 이동##bz.force")) { overrideOnce = filtered; filtered = 0; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("이번 한 번만 진행률과 남은 시간 제한을 건너뜁니다.");
        }
        if (activeFarm is { } farm)
        {
            ImGui.TextUnformatted($"{farm.Area}구역 · {EnemyName(farm)}");
            if (sites.Index >= 0 && settings.FarmSpots.ContainsKey(farm.Ce))
                ImGui.TextUnformatted($"저장 지점 {sites.Index+1} / {settings.Locations(farm.Ce).Count}");
            if (farmGoal > 1 && pull.Count > 0)
                ImGui.TextColored(OcelotTheme.GoldBright, $"유인 {pull.Count}/{farmGoal}마리 · 이동 {settings.FarmRadius}m");
            if (circuit.Current is Pack pack && !settings.FarmSpots.ContainsKey(farm.Ce))
                ImGui.TextColored(OcelotTheme.GoldBright, $"{pack.Lane} 순환 · X {pack.X:F1}  Y {pack.Y:F1}");
        }
        if (ce.Info.Length > 0) ImGui.TextUnformatted(ce.Info);
        if (run && activeFarm == null && settings.ExchangeProofs && proofStatus.Length > 0) ImGui.TextWrapped(proofStatus);
        if (settings.Advance && advance.Next.Id != 0)
        {
            using var color = ImRaii.PushColor(ImGuiCol.Text, OcelotTheme.GoldBright);
            ImGui.TextUnformatted($"다음 돌발 · {(advance.Next.Preparing ? "준비 중" : "연계 예상")} · {upcomingName}");
        }
        if (rotation.InField) CombatStatus();
        else if (run && settings.Dodge && !Compact) ImGui.TextWrapped("BossMod Reborn · " + (ceLast != 0 && ceAi.Status.Length > 0 ? ceAi.Status : dodge.Status));
        if (settings.ShowCounters) ImGui.TextUnformatted($"경로 {travel.Moves}  ·  복구 {travel.Recoveries}  ·  RSR 전환 {rotation.Commands}");
        if (Compact) return;
        ImGui.Separator();
        using var tabs = ImRaii.TabBar("bz.tabs");
        if (!tabs) return;
        var modeFlags = selectAutoTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        selectAutoTab = false;
        using (var tab = ImRaii.TabItem("자동 모드", modeFlags))
            if (tab)
            {
                TabUnderline();
                using (Card("활동 구역", true))
                {
                    if (activeFarm != null) ImGui.TextWrapped("사냥을 중지한 뒤 자동 모드의 거점을 선택해 주세요.");
                    else if (camp == null) ImGui.TextUnformatted("보즈야 남부전선 또는 자트노르 고원에서 사용할 수 있습니다.");
                    else
                    {
                        ImGui.TextUnformatted(zone == 920 ? "보즈야 남부전선 · 돌발 탐색" : "자트노르 고원 · 돌발 탐색");
                        var areas = settings.Areas(zone, camp.Area);
                        for (int area = 1; area <= 3; ++area)
                        {
                            bool enabled = areas.Contains(area);
                            if (area > 1) ContinueRow("□   " + area + "구역");
                            using var locked = ImRaii.Disabled(areas == Sectors.One(area) || home || ceLast != 0 || proofs.Active);
                            if (ImGui.Checkbox($"{area}구역##area{area}", ref enabled))
                                SetArea(zone, area, enabled);
                        }
                        ImGui.TextDisabled("복귀 거점 · 누르면 바로 이동합니다.");
                        foreach (var c in Rules.Pads(zone).Where(p => p.Area > 0))
                        {
                            bool active = run && activeFarm == null && zone == map && pad == c;
                            string label = $"{c.Area}구역   {CampName(c)}" + (active ? (home ? "   · 이동 중" : "   · 복귀 거점") : "");
                            if (ImGui.RadioButton(ControlLabel(label, $"camp{c.Name}"), camp == c) &&
                                CampRoute.CanSelect(active, ceLast, travelWait, Environment.TickCount64))
                                Start(zone, c, true);
                        }
                    }
                }
                using (Card("빠른 설정"))
                {
                    Quick();
                    if (activeFarm == null && selected != 0 && ImGui.Button("현재 돌발 제외")) dirty |= settings.Blocked.Add(selected);
                }
            }
        var farmFlags = selectFarmTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        selectFarmTab = false;
        using (var tab = ImRaii.TabItem("사냥 모드", farmFlags))
            if (tab) { TabUnderline(); DrawMainFarm(zone); }
        using (var tab = ImRaii.TabItem("현황"))
            if (tab) { TabUnderline(); World(zone); }
        using (var tab = ImRaii.TabItem("기록"))
            if (tab)
            {
                TabUnderline();
                using (Card("최근 행동",true))
                {
                    if (ImGui.Button("기록 지우기")) journal.Clear();
                    ImGui.TextDisabled("최근 60건 · 최신순");
                    foreach (var line in journal.Lines)
                    {
                        ImGui.Separator();
                        ImGui.TextUnformatted(line);
                    }
                }
            }
    }
    string WeatherName(byte id) => Forecast.Name(id) ??
        data.GetExcelSheet<Lumina.Excel.Sheets.Weather>().GetRowOrDefault(id)?.Name.ToString() ?? $"#{id}";
    void WeatherLines(uint zone)
    {
        if (!Forecast.Covers(zone)) return;
        long now = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime();
        var upcoming = Forecast.Upcoming(zone, now);
        // Trust the game for the current weather; an engagement may override the forecast.
        var manager = FFXIVClientStructs.FFXIV.Client.Game.WeatherManager.Instance();
        byte shown = manager == null ? (byte)0 : manager->GetCurrentWeather();
        string current = WeatherName(shown != 0 ? shown : upcoming[0]);
        using var wrap = ImRaii.TextWrapPos(0);
        ImGui.TextUnformatted($"현재 날씨: {current}");
        ImGui.TextUnformatted($"다음 날씨: {WeatherName(upcoming[1])} ({Forecast.Remaining(now)})");
        ImGui.TextUnformatted($"날씨 변경: {current}(지금) > " + string.Join(" > ", upcoming.Skip(1).Select(WeatherName)));
    }
    void World(uint zone)
    {
        if (!client.IsLoggedIn || objects.LocalPlayer == null || zone is not (920 or 975)) { ImGui.TextDisabled("대상 지역 밖입니다."); return; }
        ImGui.TextColored(OcelotTheme.GoldBright, "일반 돌발");
        foreach (var f in fates)
        {
            int sector = Sector.Fate(zone, f.FateId);
            if (sector == 0) continue;
            Choice(new(f.FateId, sector, f.Name.TextValue), false);
            if (f.State == FateState.Preparing) ImGui.TextColored(OcelotTheme.GoldBright, "준비 중");
            else ImGui.ProgressBar(f.Progress / 100f, new Vector2(-1, 0), $"{f.Progress}%   ·   {Math.Max(0, f.TimeRemaining)}초");
        }
        ImGui.Separator(); ImGui.TextColored(OcelotTheme.GoldBright, "비상 교전");
        var container = DynamicEventContainer.GetInstance();
        if (container == null) return;
        foreach (ref var ev in container->Events)
        {
            int sector = Sector.Ce(zone, ev.DynamicEventId);
            if (sector == 0 || ev.State is not (DynamicEventState.Register or DynamicEventState.Warmup or DynamicEventState.Battle)) continue;
            Choice(new(ev.DynamicEventId, sector, ev.Name.ToString()), true);
            ImGui.TextUnformatted($"{ev.State} · {ev.SecondsLeft}초");
        }
    }
    static string ControlLabel(string label, string id)
    {
        float width = ImGui.GetContentRegionAvail().X - CardPadding - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X;
        return PanelLayout.Wrap(label, width, static value => ImGui.CalcTextSize(value).X) + "###" + id;
    }
    static void SliderWidth(string label)
    {
        float width = ImGui.GetContentRegionAvail().X - CardPadding - ImGui.CalcTextSize(label).X - ImGui.GetStyle().ItemInnerSpacing.X;
        ImGui.SetNextItemWidth(Math.Max(1, Math.Min(ImGui.CalcItemWidth(), width)));
    }
    static void ContinueRow(string label)
    {
        var style = ImGui.GetStyle();
        float next = ImGui.GetItemRectMax().X + style.ItemSpacing.X;
        float end = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - CardPadding;
        if (next + ImGui.CalcTextSize(label).X + 2 * style.FramePadding.X <= end)
            ImGui.SameLine();
    }
    void Quick()
    {
        dirty |= ImGui.Checkbox(ControlLabel("이동 시 탈것 자동 탑승", "Mount"), ref settings.Mount);
        if (ImGui.Checkbox(ControlLabel("전과 2천만 달성 시 인증서 3장 교환", "ExchangeProofs"), ref settings.ExchangeProofs))
        {
            dirty = true;
            if (!settings.ExchangeProofs && proofs.Active) Stop();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("자트노르 고원에서만 작동합니다. 의정관에게 전과 2천만을 사용한 뒤 선택 구역으로 복귀합니다.");
        dirty |= ImGui.Checkbox(ControlLabel("다음 돌발 위치로 미리 이동", "Advance"), ref settings.Advance);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("진행할 돌발이 없을 때 선택 구역의 준비 중인 돌발이나 연계 예상 위치로 이동합니다.");
        dirty |= ImGui.Checkbox(ControlLabel("모든 구역의 비상 교전 자동 신청 및 입장", "Ce"), ref settings.Ce);
    }
    void CombatStatus() => ImGui.TextWrapped($"BossMod Reborn · {(settings.Dodge ? dodge.Status : "꺼짐")}   |   방어 기술 · {defense.Status}");
    string mountFilter = "";
    string MountName(uint id) => data.GetExcelSheet<Lumina.Excel.Sheets.Mount>().GetRowOrDefault(id)?.Singular.ToString() ?? $"#{id}";
    void MountPicker()
    {
        var selectedId = settings.MountId;
        string preview = selectedId == 0 ? "무작위 호출" : MountName(selectedId);
        ImGui.SetNextItemWidth(-CardPadding);
        if (ImGui.BeginCombo("##mount", preview))
        {
            try
            {
                if (ImGui.IsWindowAppearing()) { mountFilter = ""; ImGui.SetKeyboardFocusHere(); }
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##mountFilter", "보유 탈것 검색", ref mountFilter, 80);
                if (ImGui.Selectable("무작위 호출##roulette", selectedId == 0)) { settings.MountId = 0; dirty = true; }
                if (client.IsLoggedIn)
                {
                    foreach (var mount in data.GetExcelSheet<Lumina.Excel.Sheets.Mount>()
                        .Where(m => m.RowId != 0 && unlocks.IsMountUnlocked(m))
                        .Select(m => (Id: m.RowId, Name: m.Singular.ToString()))
                        .Where(m => !string.IsNullOrWhiteSpace(m.Name) && m.Name.Contains(mountFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                        .OrderBy(m => m.Name))
                        if (ImGui.Selectable($"{mount.Name}##mount{mount.Id}", selectedId == mount.Id)) { settings.MountId = mount.Id; dirty = true; }
                }
                else ImGui.TextDisabled("로그인 후 보유 탈것을 선택할 수 있습니다.");
            }
            finally { ImGui.EndCombo(); }
        }
        if (selectedId != 0) ImGui.TextDisabled("선택한 탈것을 부를 수 없으면 걸어서 이동합니다.");
    }
    void DrawConfig()
    {
        string[] keywords = ["시작 진행률 시간 탑승 다음 돌발 위치로 미리 이동 연계 전과 의정관 인증서 교환", "탈것 우회 반경", "RSR BossMod Reborn 방어 기술 Manual Henched 회피 HP 리레이저 자동 사용", "돌발 제외 시크족과 재회하다 로스트 리플렉트 자동 사용", "신청 입장", "몬스터 사냥 지점 유인 집결 연계", "간략히 통계 입장 메인 창 자동 열기", "의존성 점검"];
        var hits = string.IsNullOrWhiteSpace(menu.Search) ? null : pages.Where((p, i) => (p.Label + " " + keywords[i]).Contains(menu.Search.Trim(), StringComparison.OrdinalIgnoreCase)).ToDictionary(p => p.Id, p => 1);
        string previous = pageId;
        SideMenu("bz", pages, ref pageId, menu, labels, hits);
        if (previous != pageId) { filter = ""; area = 0; }
        ImGui.SameLine();
        using var page = Page("bz." + pageId, pages.First(p => p.Id == pageId).Label, displayVersion);
        if (!page.Visible) return;
        switch (pageId)
        {
            case "automation":
                using (Card("빠른 설정")) Quick();
                using (Card("새 돌발 참여 조건"))
                {
                    SliderWidth("최대 진행률");
                    dirty |= ImGui.SliderInt("최대 진행률", ref settings.Limit, 0, 100, "%d%%");
                    SliderWidth("최소 남은 시간");
                    dirty |= ImGui.SliderInt("최소 남은 시간", ref settings.MinTime, 0, 600, "%d초");
                }
                break;
            case "movement":
                using (Card("경로 설정"))
                {
                    dirty |= ImGui.Checkbox(ControlLabel("이동 시 탈것 자동 탑승", "Mount"), ref settings.Mount);
                    if (settings.Mount)
                    {
                        MountPicker();
                        ImGui.TextDisabled("20m 이상 이동할 때 탑승합니다. 전투 중에는 타지 않습니다.");
                    }
                    SliderWidth("우회 반경");
                    dirty |= ImGui.SliderFloat("우회 반경", ref settings.Radius, 0, 35, "%.1f m");
                    ImGui.TextWrapped("돌발 진입과 하차 중에도 일반 몬스터의 이동 방향과 감지 범위를 확인합니다. 0으로 설정하면 우회를 끕니다. 돌발로 이동할 때 우회 탐색이 5회 실패하면 우회 없이 바로 이동합니다.");
                }
                break;
            case "combat":
                using (Card("일반 돌발 · RSR", true))
                {
                    bool manual = Switch("rotation", settings.Manual ? 0 : 1, "Manual", "Henched") == 0;
                    if (manual != settings.Manual) { settings.Manual = manual; dirty = true; }
                    ImGui.TextWrapped("참여 중인 돌발의 적만 선택합니다. 비상 교전은 전장에 도착하면 바로 Auto로 전환합니다.");
                    dirty |= ImGui.Checkbox(ControlLabel("BossMod Reborn 자동 회피 및 전투 이동", "Dodge"), ref settings.Dodge);
                    if (settings.Dodge)
                    {
                        dirty |= ImGui.Checkbox(ControlLabel("비상 교전 입장 시 BossMod Reborn AI 켜기", "CeAi"), ref settings.CeAi);
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip("전장 도착 시 /bmrai on, 교전 종료 또는 중지 시 /bmrai off를 보냅니다. 직접 관리하려면 꺼 주세요.");
                    }
                    dirty |= ImGui.Checkbox(ControlLabel("바위사역마 시전 차단을 위해 말참견과 비열한 기습 사용 제한", "ReserveInterrupts"), ref settings.ReserveInterrupts);
                    if (settings.ReserveInterrupts)
                    {
                        ImGui.TextWrapped("‘술사대대의 반격’에서 말참견을 우선 사용합니다. 재사용 대기 중이면 비열한 기습을 시도합니다.");
                        ImGui.TextDisabled(reserve.Status);
                    }
                    dirty |= ImGui.Checkbox(ControlLabel("체력이 낮을 때 단일 방어 요청", "Defense"), ref settings.Defense);
                    if (settings.Defense)
                    {
                        SliderWidth("남은 HP");
                        dirty |= ImGui.SliderInt("남은 HP", ref settings.DefenseHp, 10, 95, "%d%%");
                    }
                    ImGui.TextWrapped("15초에 한 번, RSR에 3초간 단일 방어를 요청합니다. 실제 기술 사용은 직업과 RSR 설정에 따라 달라집니다.");
                }
                using (Card("리레이저")) DrawReraiserOption();
                using (Card("현재 상태")) { CombatStatus(); ImGui.TextUnformatted($"RSR 요청 · {rotation.Active}"); }
                break;
            case "farm": DrawFarm(); break;
            case "ui":
                using (Card("메인 창"))
                {
                    dirty |= ImGui.Checkbox(ControlLabel("보즈야·자트노르 입장 시 메인 창 자동 열기", "OpenMainOnEntry"), ref settings.OpenConfigOnEntry);
                    CompactToggle();
                    dirty |= ImGui.Checkbox(ControlLabel("경로 및 모드 전환 횟수 표시", "ShowCounters"), ref settings.ShowCounters);
                }
                break;
            case "deps":
                using (Card("플러그인 연동"))
                {
                    if (ImGui.Button("연동 점검")) checkResult = services.Check(radius > 0) is { Length: > 0 } result ? "누락 · " + result : "필수 연동 확인 완료";
                    ImGui.TextUnformatted(checkResult);
                    ImGui.TextUnformatted("BossMod Reborn · " + (presets.Available ? "연결" : "미연결"));
                    ImGui.TextUnformatted("BossMod Reborn 위험 지역 확인 · " + (presets.HasHints ? "지원" : "미지원"));
                    ImGui.TextUnformatted("RSR 단일 방어 요청 · " + (services.HasDefense ? "지원" : "미지원"));
                    ImGui.TextUnformatted("RSR 전투 종료 자동 해제 방지 · " + (services.HasOverrides ? "지원" : "미지원"));
                }
                break;
            default: DrawChoices(pageId == "ce"); break;
        }
    }
    void FarmJoinOption()
    {
        using var disabled = ImRaii.Disabled(activeFarm != null);
        if (ImGui.Button("유인 설정 초기화"))
        {
            settings.ResetFarmPull();
            dirty = true;
        }
        SliderWidth("탐색 반경");
        dirty |= ImGui.SliderInt("탐색 반경", ref settings.FarmSearchRadius, 10, 100, "%dm");
        ImGui.TextWrapped("저장한 지점이나 현재 밀집지를 중심으로 새 대상을 찾습니다.");
        SliderWidth("목표 마릿수");
        dirty |= ImGui.SliderInt("목표 마릿수", ref settings.FarmSize, 1, 20, "%d마리");
        if (settings.FarmSize > 1 || settings.FarmSpots.Values.Any(s=>s.TargetCount>1) ||
            settings.ExtraSpots.Values.Any(spots=>spots.Any(s=>s.TargetCount>1)))
        {
            SliderWidth("이동 제한");
            dirty |= ImGui.SliderInt("이동 제한", ref settings.FarmRadius, 8, 30, "%dm");
            SliderWidth("유인 시간");
            dirty |= ImGui.SliderInt("유인 시간", ref settings.FarmSeconds, 5, 60, "%d초");
            SliderWidth("최소 HP");
            dirty |= ImGui.SliderInt("최소 HP", ref settings.FarmMinHp, 0, 100, "%d%%");
            dirty |= ImGui.Checkbox(ControlLabel("방어 역할의 원거리 공격으로 유인", "farmTag"), ref settings.FarmRanged);
            dirty |= ImGui.Checkbox(ControlLabel("유인 후 자동 집결", "farmRally"), ref settings.FarmRally);
            ImGui.TextWrapped("처음 유인한 몬스터를 기준으로 이동 거리를 제한합니다. 몬스터가 이미 모였거나 HP가 낮으면 집결을 생략합니다.");
        }
        else ImGui.TextWrapped("한 마리씩 사냥합니다.");
        settings.ClampFarm();
        ImGui.Separator();
        dirty |= ImGui.Checkbox(ControlLabel("연계 돌발 및 비상 교전 자동 참가", "joinFarm"), ref settings.JoinFarmChain);
        ImGui.TextWrapped(settings.JoinFarmChain ? "선택한 몬스터와 연결된 교전에만 참가합니다. 제외한 교전은 건너뜁니다." :
            "지정한 몬스터만 사냥합니다. 돌발과 비상 교전에 자동 참가하지 않습니다.");
    }
    void DrawMainFarm(uint zone)
    {
        if (zone is not (920 or 975)) { ImGui.TextWrapped("보즈야 남부전선 또는 자트노르 고원에서 사용할 수 있습니다."); return; }
        var row = FarmSelection(zone);
        using (Card("사냥 대상", true))
        {
            if (row != null) ImGui.TextColored(OcelotTheme.GoldBright, $"선택 · {row.Area}구역 {EnemyName(row)}");
            else ImGui.TextWrapped("사냥 대상을 선택한 뒤 상단의 ‘사냥 시작’을 눌러 주세요.");
            using (ImRaii.Disabled(activeFarm != null))
            {
                int view = browseArea == 0 ? row?.Area ?? 1 : browseArea;
                int nextArea = Switch("farmArea", view - 1, "1구역", "2구역", "3구역") + 1;
                if (nextArea != view) browseArea = nextArea;
                foreach (var choice in SummonChain.All.Where(c => c.Zone == zone && c.Area == nextArea))
                    if (ImGui.RadioButton(ControlLabel(EnemyName(choice), $"pick{choice.Ce}"), choice == row))
                    { settings.SelectFarm(choice, true); dirty = true; row = choice; }
            }
            if (row != null)
            {
                int count = settings.Locations(row.Ce).Count;
                ImGui.TextWrapped(count switch { 0 => "이 구역의 밀집지를 순환합니다.", 1 => "저장한 지점에서 사냥합니다.",
                    _ => $"저장한 {count}곳 중 사냥 가능한 몬스터가 많은 곳을 우선합니다." });
                ImGui.TextWrapped("연계 · " + string.Join(" → ", row.Fates.Select(id => ActivityName(id, false))
                    .Append(ActivityName(row.Ce, true)).Concat(row.FollowCe == 0 ? [] : new[] {ActivityName(row.FollowCe, true)})));
            }
            if (ImGui.Button("사냥 지점 및 연계 설정")) OpenPage("farm");
        }
        using (Card("사냥 설정")) FarmJoinOption();
    }
    void DrawFarm()
    {
        using (Card("사냥 대상과 연계 교전", true))
        {
            FarmJoinOption();
            ImGui.TextWrapped("구역마다 한 종류씩 지정할 수 있습니다. 사냥을 시작하면 마지막으로 선택한 대상을 먼저 찾습니다.");
            editZone = Switch("territory", editZone == 975 ? 1 : 0, "보즈야 남부전선", "자트노르 고원") == 0 ? 920u : 975u;
            area = Switch("area", area, "전체", "1구역", "2구역", "3구역");
            var selectedFarm = FarmSelection(editZone);
            FarmButton(editZone, selectedFarm);
            if (selectedFarm != null) ImGui.TextWrapped($"선택 · {selectedFarm.Area}구역 {EnemyName(selectedFarm)}");
            using var locked = ImRaii.Disabled(activeFarm != null);
            ImGui.SetNextItemWidth(-CardPadding);
            ImGui.InputTextWithHint("##farmSearch", "몬스터 또는 교전 이름 검색", ref filter, 100);
            foreach (var row in SummonChain.All)
            {
                if (row.Zone != editZone || (area != 0 && area != row.Area)) continue;
                var title = $"{row.Area}구역   {EnemyName(row)}";
                var steps = row.Fates.Select(id => "돌발 · " + ActivityName(id, false))
                    .Append("비상 교전 · " + ActivityName(row.Ce, true));
                if (row.FollowCe != 0) steps = steps.Append("비상 교전 · " + ActivityName(row.FollowCe, true));
                string path = string.Join(" → ", steps);
                if (!(title + " " + path).Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                ImGui.Separator();
                bool chosen = settings.FarmChains.Contains(row.Ce);
                if (ImGui.Checkbox(ControlLabel(title, $"farm{row.Ce}"), ref chosen))
                {
                    settings.SelectFarm(row, chosen); browseArea = row.Area;
                    dirty = true;
                }
                ImGui.TextWrapped(path);
                if (!chosen) continue;
                if (settings.JoinFarmChain && (row.Fates.Any(settings.Blocked.Contains) || settings.BlockedCes.Contains(row.Ce)
                    || (row.FollowCe != 0 && settings.BlockedCes.Contains(row.FollowCe))))
                    ImGui.TextWrapped("이 연계에 자동 참가가 꺼진 교전이 있습니다.");
                var spots = settings.Locations(row.Ce);
                if (spots.Count==0) ImGui.TextWrapped("지점을 저장하지 않으면 이 구역의 IV군단 밀집지를 순환합니다.");
                else ImGui.TextWrapped("지점별 목표를 0으로 설정하면 공통 목표 마릿수를 적용합니다. 두 곳 이상 저장하면 빈 지점이나 다른 사람이 사냥 중인 지점을 건너뜁니다.");
                for (int i=0;i<spots.Count;i++)
                {
                    var spot = spots[i];
                    float x = 21.5f + (spot.X - (row.Zone == 920 ? 127 : 0)) * 41 / 2048;
                    float y = 21.5f + (spot.Z - (row.Zone == 920 ? 424 : 0)) * 41 / 2048;
                    ImGui.TextColored(OcelotTheme.GoldBright,$"지점 {i+1}  ·  X {x:F1}  Y {y:F1}");
                    SliderWidth("지점별 목표");
                    dirty |= ImGui.SliderInt($"지점별 목표##count{row.Ce}.{i}",ref spot.TargetCount,0,20,"%d마리");
                    spot.TargetCount = Math.Clamp(spot.TargetCount,0,20);
                    if (ImGui.Button($"지점 해제##clear{row.Ce}.{i}"))
                    { settings.RemoveSpot(row.Ce,i); dirty = true; break; }
                }
                if (client.TerritoryType == row.Zone && !cond[ConditionFlag.BetweenAreas] &&
                    !cond[ConditionFlag.BetweenAreas51] && objects.LocalPlayer is { } me)
                {
                    bool duplicate = spots.Any(s=>Vector3.Distance(s.Point(),me.Position)<5);
                    var info = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
                    var currentSector = Sector.Current(row.Zone,me.Position,info==null?0:info->AreaPlaceNameId,
                        info==null?0:info->SubAreaPlaceNameId,CurrentFate());
                    bool wrongArea = currentSector.HasValue && currentSector != row.Area;
                    using var duplicateLock = ImRaii.Disabled(duplicate || wrongArea);
                    if (ImGui.Button($"현재 위치를 사냥 지점으로 추가##save{row.Ce}"))
                    {
                        var added = FarmSpot.At(me.Position);
                        if (spots.Count==0) settings.FarmSpots[row.Ce] = added;
                        else
                        {
                            if (!settings.ExtraSpots.TryGetValue(row.Ce,out var extra))
                                settings.ExtraSpots[row.Ce] = extra = [];
                            extra.Add(added);
                        }
                        dirty = true;
                    }
                    if (wrongArea) ImGui.TextDisabled($"{row.Area}구역에서 지점을 추가해 주세요.");
                    else if (duplicate) ImGui.TextDisabled("5m 안에 저장된 지점이 있습니다.");
                }
            }
        }
    }
    string ActivityName(ushort id, bool isCe)
    {
        var name = isCe ? data.GetExcelSheet<Lumina.Excel.Sheets.DynamicEvent>().GetRowOrDefault(id)?.Name.ToString() :
            data.GetExcelSheet<Lumina.Excel.Sheets.Fate>().GetRowOrDefault(id)?.Name.ToString();
        return string.IsNullOrWhiteSpace(name) ? (isCe ? "비상 교전" : "돌발") : name;
    }
    void Choice(Activity row, bool isCe)
    {
        var blocked = isCe ? settings.BlockedCes : settings.Blocked;
        bool enabled = !blocked.Contains(row.Id);
        if (ImGui.Checkbox(ControlLabel($"{row.Area}구역   {row.Name}  (#{row.Id})", $"act{row.Id}"), ref enabled))
            dirty |= Activities.Toggle(blocked, row.Id, enabled);
    }
    void DrawChoices(bool isCe)
    {
        var blocked = isCe ? settings.BlockedCes : settings.Blocked;
        using (Card("참여할 활동", true))
        {
            if (isCe)
            {
                dirty |= ImGui.Checkbox(ControlLabel("비상 교전 자동 신청 및 입장", "Ce"), ref settings.Ce);
                ImGui.TextWrapped("모집 즉시 신청합니다. 일반 돌발 중에는 시작 10초 전부터, 그 외에는 입장이 열리면 바로 들어갑니다.");
            }
            editZone = Switch("territory", editZone == 975 ? 1 : 0, "보즈야 남부전선", "자트노르 고원") == 0 ? 920u : 975u;
            area = Switch("area", area, "전체", "1구역", "2구역", "3구역");
            ImGui.SetNextItemWidth(-CardPadding); ImGui.InputTextWithHint("##search", "이름 또는 ID 검색", ref filter, 100);
            if (!catalog.TryGetValue((editZone, isCe), out var list))
                catalog[(editZone, isCe)] = list = Activities.Ids(editZone, isCe).Select(id => new Activity(id, isCe ? Sector.Ce(editZone, id) : Sector.Fate(editZone, id), ActivityName(id, isCe))).ToArray();
            var rows = list.Where(i => i.Matches(area, filter.Trim())).ToArray();
            if (ImGui.Button("목록 전체 선택")) dirty |= Activities.SetAll(blocked, rows, true);
            ContinueRow("목록 선택 해제"); if (ImGui.Button("목록 선택 해제")) dirty |= Activities.SetAll(blocked, rows, false);
            string count = $"{rows.Count(i => !blocked.Contains(i.Id))} / {rows.Length}";
            ContinueRow(count); ImGui.TextUnformatted(count);
            ImGui.Separator();
            foreach (var row in rows)
            {
                Choice(row, isCe);
                if (!isCe && row.Id == LostPlan.SikhFate) DrawReflectOption();
            }
            if (rows.Length == 0) ImGui.TextDisabled("검색 결과 없음");
        }
    }
}
