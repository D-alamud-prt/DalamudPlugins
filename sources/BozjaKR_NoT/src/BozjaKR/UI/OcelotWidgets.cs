// Adapted from OhKannaDuh/Ocelot cd9742f, MIT, Copyright (c) 2025 Faye. See Ocelot-LICENSE.txt.
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace BozjaKR.UI;

// Easing, sliding bar, page fade, gradients and card depth are from WrathCombo.
public static class OcelotWidgets
{
    private static readonly Dictionary<uint, float> Eased = [];
    private static readonly Dictionary<string, Vector2> NavBars = [];
    private static readonly Dictionary<string, (string Key, float Fade)> PageFades = [];
    private static readonly List<Vector2> OutlinePoints = [];
    private static Vector2? navTarget;

    private static float Scale => ImGuiHelpers.GlobalScale;

    internal static float CardPadding => MathF.Round((ImGui.GetWindowWidth() < 350f * Scale ? 8f : 12f) * Scale);

    public sealed record MenuPage(string Heading, string Id, string Label, FontAwesomeIcon Icon);

    public sealed record MenuTexts(string SearchHint, string NoResults, string Collapse, string Expand);

    public sealed class MenuState
    {
        public string Search = string.Empty;

        public bool Collapsed;

        public bool FocusSearch;
    }

    public static void SideMenu(
        string id,
        IReadOnlyList<MenuPage> pages,
        ref string selected,
        MenuState state,
        MenuTexts texts,
        IReadOnlyDictionary<string, int>? hits)
    {
        bool iconsOnly = state.Collapsed;
        if (iconsOnly)
        {
            state.Search = string.Empty;
        }

        float rowHeight = 30f * Scale;
        float labelWidth = pages.Select(p => ImGui.CalcTextSize(p.Label).X).DefaultIfEmpty(0f).Max();
        float menuWidth = Math.Clamp(ImGui.GetContentRegionAvail().X - 370f * Scale, 128f * Scale, 200f * Scale);
        float width = iconsOnly ? 60f * Scale : MathF.Max(menuWidth, labelWidth + rowHeight + 32f * Scale);
        DrawMenuPanel(width);

        using var menu = ImRaii.Child($"{id}Menu", new Vector2(width, 0), false);
        if (!menu)
        {
            return;
        }

        DrawSearch(id, state, texts, rowHeight);

        float listHeight = ImGui.GetContentRegionAvail().Y - rowHeight - ImGui.GetStyle().ItemSpacing.Y;
        using (var list = ImRaii.Child($"{id}MenuList", new Vector2(0, listHeight), false))
        {
            if (list)
            {
                DrawPages(id, pages, ref selected, texts, iconsOnly, rowHeight, hits);
            }
        }

        if (MenuRow(
                "CollapseMenu",
                state.Collapsed ? FontAwesomeIcon.AngleDoubleRight : FontAwesomeIcon.AngleDoubleLeft,
                state.Collapsed ? texts.Expand : texts.Collapse,
                false,
                iconsOnly,
                rowHeight))
        {
            state.Collapsed = !state.Collapsed;
        }
    }

    public static PageScope Page(string id, string title, string version) => new(id, title, version);

    public static CardScope Card(string? title, bool highlighted = false)
    {
        if (title != null)
        {
            ImGui.Spacing();
            ImGui.TextColored(highlighted ? OcelotTheme.GoldBright : OcelotTheme.Header, title.ToUpperInvariant());
        }

        return new CardScope(highlighted ? OcelotTheme.GoldBright with { W = 0.86f } : OcelotTheme.PanelBorder);
    }

    public static void TabUnderline()
    {
        Vector2 min = ImGui.GetItemRectMin();
        Vector2 max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddRectFilled(new Vector2(min.X, max.Y - (2f * Scale)), max, ToU32(OcelotTheme.Gold));
    }

    public static void DrawCard(Vector2 min, Vector2 max, Vector4 border)
    {
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        float rounding = MathF.Round(8f * Scale);
        Vector2 drop = new(0, MathF.Round(2f * Scale));
        drawList.AddRectFilled(min + drop, max + drop, ToU32(new Vector4(0, 0, 0, 0.18f)), rounding);
        drawList.AddRectFilled(min, max, ToU32(OcelotTheme.NavyRaised), rounding);
        drawList.AddRect(min, max, ToU32(border), rounding, ImDrawFlags.None, MathF.Max(1f, Scale));
    }

    public static void TitleBarPill(string windowTitle, string text, Vector4 color)
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        float barHeight = ImGui.GetFrameHeight();
        Vector2 window = ImGui.GetWindowPos();
        Vector2 textSize = ImGui.CalcTextSize(text);
        float dot = 3f * Scale;
        float padding = 7f * Scale;
        float height = Math.Min(textSize.Y + (3f * Scale), barHeight - (4f * Scale));
        float arrow = style.WindowMenuButtonPosition == ImGuiDir.Left ? ImGui.GetFontSize() + style.ItemInnerSpacing.X : 0f;
        Vector2 min = window + new Vector2(
            style.FramePadding.X + arrow + ImGui.CalcTextSize(windowTitle).X + (10f * Scale),
            (barHeight - height) / 2f);
        Vector2 max = min + new Vector2((padding * 2f) + (dot * 2f) + (4f * Scale) + textSize.X, height);

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(window, window + new Vector2(ImGui.GetWindowWidth(), barHeight), false);
        drawList.AddRectFilled(min, max, ToU32(color with { W = 0.15f }), height / 2f);
        drawList.AddCircleFilled(new Vector2(min.X + padding + dot, (min.Y + max.Y) / 2f), dot, ToU32(color));
        drawList.AddText(
            new Vector2(max.X - padding - textSize.X, min.Y + ((height - textSize.Y) / 2f)),
            ToU32(color),
            text);
        drawList.PopClipRect();
    }

    public static bool SectionHeader(string label, string id)
    {
        using var colors = ImRaii.PushColor(ImGuiCol.Header, Vector4.Zero)
            .Push(ImGuiCol.HeaderHovered, OcelotTheme.Control with { W = 0.4f })
            .Push(ImGuiCol.HeaderActive, OcelotTheme.Control with { W = 0.6f })
            .Push(ImGuiCol.Text, OcelotTheme.Header);
        using var border = ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 0f);
        return ImGui.CollapsingHeader($"{label.ToUpperInvariant()}###{id}", ImGuiTreeNodeFlags.DefaultOpen);
    }

    public static int Switch(string id, int selected, params string[] labels)
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { X = Scale });
        int result = selected;
        for (int i = 0; i < labels.Length; i++)
        {
            if (i > 0 && ImGui.GetItemRectMax().X + Scale + ImGui.CalcTextSize(labels[i]).X + 2 * ImGui.GetStyle().FramePadding.X
                <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - CardPadding)
                ImGui.SameLine();

            using var colors = ImRaii.PushColor(ImGuiCol.Button, i == selected ? OcelotTheme.Gold with { W = 0.2f } : OcelotTheme.NavyDark)
                .Push(ImGuiCol.Text, i == selected ? OcelotTheme.GoldBright : OcelotTheme.Slate);
            if (ImGui.Button($"{labels[i]}###{id}{i}"))
            {
                result = i;
            }
        }

        return result;
    }

    private static void DrawSearch(string id, MenuState state, MenuTexts texts, float rowHeight)
    {
        if (state.Collapsed)
        {
            if (MenuRow("SearchMenu", FontAwesomeIcon.Search, texts.SearchHint, false, true, rowHeight))
            {
                state.Collapsed = false;
                state.FocusSearch = true;
            }

            return;
        }

        ImGui.SetNextItemWidth(-1);
        if (state.FocusSearch)
        {
            ImGui.SetKeyboardFocusHere();
            state.FocusSearch = false;
        }

        ImGui.InputTextWithHint($"##{id}Search", texts.SearchHint, ref state.Search, 64, ImGuiInputTextFlags.AutoSelectAll);
        GradientOutline(
            ImGui.GetItemRectMin(),
            ImGui.GetItemRectMax(),
            ImGui.GetStyle().FrameRounding,
            1.5f * Scale,
            Ease($"{id}SearchFocus", ImGui.IsItemActive()));
    }

    private static void DrawPages(
        string id,
        IReadOnlyList<MenuPage> pages,
        ref string selected,
        MenuTexts texts,
        bool iconsOnly,
        float rowHeight,
        IReadOnlyDictionary<string, int>? hits)
    {
        if (hits is { Count: 0 })
        {
            ImGui.TextColored(OcelotTheme.Slate, texts.NoResults);
        }

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { Y = 2f * Scale });
        navTarget = null;
        string? heading = null;
        foreach (MenuPage page in pages)
        {
            if (hits != null && !hits.ContainsKey(page.Id))
            {
                continue;
            }

            if (page.Heading != heading)
            {
                heading = page.Heading;
                ImGui.Spacing();
                if (iconsOnly)
                {
                    ImGui.Separator();
                }
                else if (heading.Length > 0)
                {
                    ImGui.SetWindowFontScale(0.85f);
                    ImGui.TextColored(OcelotTheme.Header, heading.ToUpperInvariant());
                    ImGui.SetWindowFontScale(1f);
                }
            }

            if (MenuRow(page.Id, page.Icon, page.Label, page.Id == selected, iconsOnly, rowHeight, hits?[page.Id].ToString()))
            {
                selected = page.Id;
            }
        }

        DrawNavBar(id, rowHeight);
    }

    // The window's own clip rect stops at its padding.
    private static void DrawMenuPanel(float width)
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        Vector2 window = ImGui.GetWindowPos();
        float left = window.X + style.WindowBorderSize;
        float top = window.Y + ImGui.GetCursorStartPos().Y - style.WindowPadding.Y;
        float right = ImGui.GetCursorScreenPos().X + width + (style.ItemSpacing.X / 2f);
        float bottom = window.Y + ImGui.GetWindowSize().Y - style.WindowBorderSize;

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(new Vector2(left, top), new Vector2(right + 1, bottom), false);
        drawList.AddRectFilled(
            new Vector2(left, top),
            new Vector2(right, bottom),
            ToU32(OcelotTheme.NavyDark),
            style.WindowRounding,
            ImDrawFlags.RoundCornersBottomLeft);
        drawList.AddLine(new Vector2(right, top), new Vector2(right, bottom), ToU32(OcelotTheme.Border));
        drawList.PopClipRect();
    }

    private static bool MenuRow(
        string id,
        FontAwesomeIcon icon,
        string label,
        bool active,
        bool iconsOnly,
        float height,
        string? badge = null)
    {
        Vector2 pos = ImGui.GetCursorScreenPos();
        Vector2 size = new(ImGui.GetContentRegionAvail().X, height);
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();
        float hover = Ease(id + "Hover", hovered);
        float selected = Ease(id + "Active", active);

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        float rounding = 8f * Scale;
        drawList.AddRectFilled(pos, pos + size, ToU32(OcelotTheme.Control with { W = 0.6f * hover * (1f - selected) }), rounding);
        drawList.AddRectFilled(pos, pos + size, ToU32(OcelotTheme.Gold with { W = 0.17f * selected }), rounding);
        if (active)
        {
            navTarget = pos - ImGui.GetWindowPos();
        }

        string glyph = icon.ToIconString();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            Vector4 color = Vector4.Lerp(Vector4.Lerp(OcelotTheme.Slate, OcelotTheme.Ivory, hover), OcelotTheme.GoldBright, selected);
            drawList.AddText(pos + ((new Vector2(height) - ImGui.CalcTextSize(glyph)) / 2f), ToU32(color), glyph);
        }

        if (iconsOnly)
        {
            if (hovered)
            {
                ImGui.SetTooltip(label);
            }

            return clicked;
        }

        float textY = pos.Y + ((height - ImGui.GetTextLineHeight()) / 2f);
        drawList.AddText(
            new Vector2(pos.X + height + (2f * Scale), textY),
            ToU32(Vector4.Lerp(OcelotTheme.Slate, OcelotTheme.Ivory, MathF.Max(hover, selected))),
            label);
        if (badge != null)
        {
            float badgeX = pos.X + size.X - ImGui.CalcTextSize(badge).X - (10f * Scale);
            drawList.AddText(new Vector2(badgeX, textY), ToU32(OcelotTheme.Slate), badge);
        }

        return clicked;
    }

    private static void DrawNavBar(string id, float rowHeight)
    {
        if (navTarget is not { } target)
        {
            return;
        }

        Vector2 at = NavBars.TryGetValue(id, out Vector2 last) ? last + ((target - last) * Step(22f)) : target;
        if (Vector2.Distance(at, target) < 0.3f)
        {
            at = target;
        }

        NavBars[id] = at;

        float barHeight = rowHeight / 2f;
        Vector2 topLeft = ImGui.GetWindowPos() + at + new Vector2(0, (rowHeight - barHeight) / 2f);
        uint top = ToU32(OcelotTheme.GoldBright);
        uint bottom = ToU32(OcelotTheme.GoldDark);
        ImGui.GetWindowDrawList().AddRectFilledMultiColor(topLeft, topLeft + new Vector2(3f * Scale, barHeight), top, top, bottom, bottom);
    }

    private static float Step(float rate) => 1f - MathF.Exp(-rate * Math.Min(ImGui.GetIO().DeltaTime, 0.1f));

    private static float Ease(string id, bool on)
    {
        uint key = ImGui.GetID(id);
        float target = on ? 1f : 0f;
        float value = Eased.GetValueOrDefault(key, target);
        value += (target - value) * Step(18f);
        if (MathF.Abs(target - value) < 0.005f)
        {
            value = target;
        }

        Eased[key] = value;
        return value;
    }

    private static float PageFade(string id, string key)
    {
        if (!PageFades.TryGetValue(id, out (string Key, float Fade) page) || page.Key != key)
        {
            page = (key, PageFades.ContainsKey(id) ? 0f : 1f);
        }
        else
        {
            page.Fade = page.Fade > 0.995f ? 1f : page.Fade + ((1f - page.Fade) * Step(14f));
        }

        PageFades[id] = page;
        return page.Fade;
    }

    private static void GradientOutline(Vector2 min, Vector2 max, float rounding, float thickness, float alpha)
    {
        if (alpha < 0.01f)
        {
            return;
        }

        min += new Vector2(thickness / 2f);
        max -= new Vector2(thickness / 2f);
        float width = Math.Max(1f, max.X - min.X);
        float r = Math.Clamp(rounding - (thickness / 2f), 0f, Math.Min(width, max.Y - min.Y) / 2f);

        List<Vector2> points = OutlinePoints;
        points.Clear();
        Vector2 tl = min + new Vector2(r), br = max - new Vector2(r);
        Vector2 tr = new(br.X, tl.Y), bl = new(tl.X, br.Y);
        Arc(tl, 180f);
        Edge(new Vector2(tl.X, min.Y), new Vector2(tr.X, min.Y));
        Arc(tr, 270f);
        Arc(br, 0f);
        Edge(new Vector2(br.X, max.Y), new Vector2(bl.X, max.Y));
        Arc(bl, 90f);

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        for (int i = 0; i < points.Count; i++)
        {
            Vector2 a = points[i], b = points[(i + 1) % points.Count];
            float at = Math.Clamp((((a.X + b.X) / 2f) - min.X) / width, 0f, 1f);
            drawList.AddLine(a, b, ToU32(Vector4.Lerp(OcelotTheme.GoldBright, OcelotTheme.GoldDark, at) with { W = alpha }), thickness);
        }

        return;

        void Arc(Vector2 centre, float fromDegrees)
        {
            for (int i = 0; i <= 6; i++)
            {
                (float sin, float cos) = MathF.SinCos((fromDegrees + (15f * i)) * MathF.PI / 180f);
                points.Add(centre + (new Vector2(cos, sin) * r));
            }
        }

        void Edge(Vector2 from, Vector2 to)
        {
            int count = Math.Max(1, (int)(Vector2.Distance(from, to) / (10f * Scale)));
            for (int i = 1; i < count; i++)
            {
                points.Add(Vector2.Lerp(from, to, i / (float)count));
            }
        }
    }

    private static uint ToU32(Vector4 color) => ImGui.GetColorU32(color);

    public sealed class PageScope : IDisposable
    {
        private readonly ImRaii.StyleDisposable fade;

        public bool Visible { get; }

        internal PageScope(string id, string title, string version)
        {
            float padding = CardPadding;
            ImGui.BeginGroup();

            float top = ImGui.GetCursorPosY();
            float left = ImGui.GetCursorPosX() + padding;
            float right = ImGui.GetContentRegionMax().X - padding;
            float barHeight = 46f * Scale;
            float textTop = top + ((barHeight - ImGui.GetTextLineHeight()) / 2f);
            ImGui.SetCursorPos(new Vector2(left, textTop));
            ImGui.TextColored(OcelotTheme.GoldBright, title);
            ImGui.SetCursorPos(new Vector2(right - ImGui.CalcTextSize(version).X, textTop));
            ImGui.TextColored(OcelotTheme.Slate, version);

            ImGui.SetCursorPos(new Vector2(left, top + barHeight));
            Vector2 line = ImGui.GetCursorScreenPos();
            uint bright = ToU32(OcelotTheme.GoldBright with { W = 0.85f });
            uint dim = ToU32(OcelotTheme.GoldDark with { W = 0.2f });
            ImGui.GetWindowDrawList().AddRectFilledMultiColor(line, line + new Vector2(right - left, 1.5f * Scale), bright, dim, dim, bright);

            float progress = PageFade(id, title);
            ImGui.SetCursorPos(new Vector2(left - padding, top + barHeight + (2f * Scale) + ((1f - progress) * 8f * Scale)));
            fade = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.15f + (0.85f * progress));
            using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(padding)))
            {
                Visible = ImGui.BeginChild($"{id}Page", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            }
        }

        public void Dispose()
        {
            ImGui.EndChild();
            fade.Dispose();
            ImGui.EndGroup();
        }
    }

    public sealed class CardScope : IDisposable
    {
        private readonly Vector2 min;
        private readonly float width;
        private readonly float padding;
        private readonly Vector4 border;

        internal CardScope(Vector4 border)
        {
            this.border = border;
            padding = CardPadding;
            // The region already excludes window padding and the scrollbar.
            // Inset the contents, never extend the frame past the available width.
            min = ImGui.GetCursorScreenPos();
            width = MathF.Floor(ImGui.GetContentRegionAvail().X);

            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);
            ImGui.SetCursorScreenPos(min + new Vector2(padding));
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - 2f * padding);
            ImGui.PushClipRect(new Vector2(min.X + 2f, min.Y),
                new Vector2(min.X + width - 2f, float.MaxValue), true);
        }

        public void Dispose()
        {
            ImGui.PopClipRect();
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();
            Vector2 max = new(min.X + width, ImGui.GetItemRectMax().Y + padding);

            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSetCurrent(0);
            DrawCard(min, max, border);
            drawList.ChannelsMerge();

            ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y));
            ImGui.Dummy(Vector2.Zero);
        }
    }
}
