using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace PlotWatch.Windows;

/// <summary>
/// Shared PlotWatch widgets: rounded cards, pills, switches, segmented controls, chevron and section headers,
/// table header rows and destructive buttons. Colours come from <see cref="PlotWatchTheme.Current"/>.
/// Every size here is multiplied by <see cref="ImGuiHelpers.GlobalScale"/>.
/// </summary>
internal static class PlotWatchUi
{
    // WindowPos identifies the owning window: popups opened inside a card must not inherit its edges.
    private readonly record struct CardFrame(uint Id, Vector2 Min, float Right, float Inset, Vector2 WindowPos);

    private static readonly Stack<CardFrame> Cards = new();
    // Card heights from the previous frame, so the background can be drawn before the content.
    private static readonly Dictionary<uint, float> CardHeights = new();
    private static readonly Dictionary<uint, bool> HeaderOpen = new();

    private static float Scale => ImGuiHelpers.GlobalScale;
    private static PlotWatchTheme Theme => PlotWatchTheme.Current;

    /// <summary>Normal width of a field or segmented control.</summary>
    internal static float ControlWidth => 220f * Scale;

    /// <summary>Drop any card left open by an early return in the previous window.</summary>
    internal static void ResetCards() => Cards.Clear();

    /// <summary>Show a tooltip for the item just drawn. Also shows while the item is disabled.</summary>
    internal static void Tip(string? text)
    {
        if (!string.IsNullOrEmpty(text) && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            PlotWatchTooltips.Show(text);
    }

    /// <summary>Tooltip for a control that can be greyed out: the reason replaces the help text while disabled.</summary>
    internal static void Tip(string text, string? disabledReason)
        => Tip(disabledReason ?? text);

    internal static Vector4 Tint(Vector4 color, float amount) => PlotWatchTheme.Blend(Theme.Card, color, amount);

    // ---------------------------------------------------------------- combos

    /// <summary>Rounder corners for a combo box and its dropdown. Pair with <see cref="PopComboRound"/> right after BeginCombo/Combo.</summary>
    internal static void PushComboRound()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8f * Scale);
    }

    internal static void PopComboRound() => ImGui.PopStyleVar(2);

    // ---------------------------------------------------------------- cards

    private static CardFrame? CurrentCard()
        => Cards.Count > 0 && Cards.Peek().WindowPos == ImGui.GetWindowPos() ? Cards.Peek() : null;

    /// <summary>Open a rounded card with an optional gold title. Pair with <see cref="EndCard"/>.</summary>
    internal static void BeginCard(string id, string? title = null, string? pill = null, Vector4? pillColor = null, string? pillTooltip = null)
    {
        var s = Scale;
        var style = ImGui.GetStyle();
        var key = ImGui.GetID($"##pw_card_{id}");
        var start = ImGui.GetCursorScreenPos();
        var inCard = CurrentCard() is not null;
        var inset = !inCard ? MathF.Floor(style.WindowPadding.X * 0.5f) : 0f;
        var min = new Vector2(start.X - inset, start.Y);
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X + inset;
        if (inCard)
            right = start.X + ImGui.GetContentRegionAvail().X;

        if (CardHeights.TryGetValue(key, out var height) && height > 0f)
        {
            var dl = ImGui.GetWindowDrawList();
            var max = new Vector2(right, min.Y + height);
            dl.PushClipRect(ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize(), true);
            dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Card), 5f * s);
            dl.AddRect(min, max, ImGui.GetColorU32(Theme.Grid), 5f * s);
            dl.PopClipRect();
        }

        Cards.Push(new CardFrame(key, min, right, inset, ImGui.GetWindowPos()));
        var pad = 8f * s;
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad - inset, start.Y + pad * 0.85f));
        ImGui.Indent(pad - inset);
        ImGui.BeginGroup();

        if (title is not null)
        {
            ImGui.TextColored(Theme.Gold, title);
            if (pill is not null)
                RightAlignedPill(pill, pillColor, pillTooltip);
            ImGui.Dummy(new Vector2(1f, 1f * s));
        }
    }

    internal static void EndCard()
    {
        if (Cards.Count == 0)
            return;

        var s = Scale;
        var frame = Cards.Pop();
        var pad = 8f * s;
        ImGui.EndGroup();
        ImGui.Unindent(pad - frame.Inset);
        var bottom = ImGui.GetItemRectMax().Y + pad * 0.85f;
        CardHeights[frame.Id] = bottom - frame.Min.Y;
        ImGui.SetCursorScreenPos(new Vector2(frame.Min.X + frame.Inset, bottom));
        ImGui.Dummy(new Vector2(1f, 5f * s));
    }

    /// <summary>Right content edge in window-local coordinates: the open card's inner edge, or the window's content edge.</summary>
    internal static float ContentRight()
    {
        if (CurrentCard() is not { } card)
            return ImGui.GetWindowContentRegionMax().X;
        return card.Right - 8f * Scale - ImGui.GetWindowPos().X;
    }

    /// <summary>Width from the cursor to <see cref="ContentRight"/>.</summary>
    internal static float AvailableWidth() => Math.Max(1f, ContentRight() - ImGui.GetCursorPosX());

    // ---------------------------------------------------------------- headers

    /// <summary>Gold section title with a thin gold rule, for groups that are not wrapped in a card.</summary>
    internal static void SectionHeader(string title)
    {
        ImGui.TextColored(Theme.Gold, title);
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var y = p.Y - ImGui.GetStyle().ItemSpacing.Y * 0.5f;
        dl.AddLine(new Vector2(p.X, y), new Vector2(p.X + width, y),
            ImGui.GetColorU32(Theme.HeaderDivider), Math.Max(1f, Scale));
        ImGui.Dummy(new Vector2(1f, 1f * Scale));
    }

    /// <summary>
    /// Collapsible header: gold chevron and title with optional dim detail text after it. Replaces
    /// CollapsingHeader and TreeNode. Open state is remembered per label. Returns true while open.
    /// </summary>
    internal static bool ChevronHeader(string label, bool defaultOpen, string? detail = null, string? tooltip = null)
    {
        var s = Scale;
        var id = ImGui.GetID(label);
        if (!HeaderOpen.TryGetValue(id, out var open))
            open = defaultOpen;

        var display = VisibleLabel(label);
        var height = ImGui.GetTextLineHeight();
        var width = Math.Max(1f, ContentRight() - ImGui.GetCursorPosX());
        var p = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(label, new Vector2(width, height)))
            open = !open;
        HeaderOpen[id] = open;
        var hovered = ImGui.IsItemHovered();
        Tip(tooltip);

        var dl = ImGui.GetWindowDrawList();
        var color = ImGui.GetColorU32(hovered ? Theme.Text : Theme.Gold);
        ImGui.PushFont(UiBuilder.IconFont);
        var chevron = (open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString();
        var chevronSize = ImGui.CalcTextSize(chevron);
        dl.AddText(new Vector2(p.X, p.Y + (height - chevronSize.Y) * 0.5f), color, chevron);
        ImGui.PopFont();
        var textX = p.X + Math.Max(chevronSize.X, 10f * s) + 6f * s;
        dl.AddText(new Vector2(textX, p.Y), color, display);
        if (!string.IsNullOrEmpty(detail))
            dl.AddText(new Vector2(textX + ImGui.CalcTextSize(display).X + 8f * s, p.Y), ImGui.GetColorU32(Theme.Dim), detail);
        if (ImGui.IsItemFocused() && ImGui.GetIO().NavVisible)
            dl.AddRect(p - new Vector2(2f * s), p + new Vector2(width, height) + new Vector2(2f * s),
                ImGui.GetColorU32(Theme.Gold), 3f * s);
        return open;
    }

    /// <summary>
    /// Replacement for <c>ImGui.TableHeadersRow()</c>: same per-column <c>TableHeader</c> calls (sorting and
    /// resizing unchanged) with muted labels, a tinted band and a faint gold line underneath.
    /// </summary>
    internal static void HeadersRow()
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Band));
        var columns = ImGui.TableGetColumnCount();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
        for (var i = 0; i < columns; i++)
        {
            if (!ImGui.TableSetColumnIndex(i))
                continue;

            var cellTop = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            ImGui.PushID(i);
            ImGui.TableHeader(ImGui.TableGetColumnName(i));
            ImGui.PopID();
            var pad = ImGui.GetStyle().CellPadding;
            var y = MathF.Floor(cellTop.Y + ImGui.GetTextLineHeight() + pad.Y) - 1f;
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(cellTop.X - pad.X, y), new Vector2(cellTop.X + width + pad.X, y),
                ImGui.GetColorU32(Theme.HeaderDivider), Math.Max(1f, MathF.Round(Scale)));
        }
        ImGui.PopStyleColor();
    }

    // ---------------------------------------------------------------- pills

    internal static Vector2 PillSize(string text)
    {
        var textSize = ImGui.CalcTextSize(text);
        return new Vector2(textSize.X + 12f * Scale, textSize.Y + 2f * Scale);
    }

    /// <summary>Draw a pill at a screen position without adding an item.</summary>
    internal static void DrawPill(ImDrawListPtr dl, Vector2 p, string text, Vector4 color)
    {
        var size = PillSize(text);
        var radius = size.Y * 0.5f;
        dl.AddRectFilled(p, p + size, ImGui.GetColorU32(Tint(color, 0.18f)), radius);
        dl.AddRect(p, p + size, ImGui.GetColorU32(Tint(color, 0.55f)), radius);
        dl.AddText(p + new Vector2(6f * Scale, 1f * Scale), ImGui.GetColorU32(color), text);
    }

    /// <summary>Read-only badge centred on the current line's frame height (beside buttons and switches).</summary>
    internal static void Pill(string text, Vector4? color = null, string? tooltip = null)
    {
        var size = PillSize(text);
        var p = ImGui.GetCursorScreenPos();
        p.Y += MathF.Max(0f, (ImGui.GetFrameHeight() - size.Y) * 0.5f);
        ImGui.Dummy(new Vector2(size.X, ImGui.GetFrameHeight()));
        DrawPill(ImGui.GetWindowDrawList(), p, text, color ?? Theme.Gold);
        Tip(tooltip);
    }

    /// <summary>Read-only badge aligned to a text line (table cells and beside labels).</summary>
    internal static void InlinePill(string text, Vector4? color = null, string? tooltip = null)
    {
        var size = PillSize(text);
        var p = ImGui.GetCursorScreenPos();
        p.Y += MathF.Round((ImGui.GetTextLineHeight() - size.Y) * 0.5f);
        ImGui.Dummy(new Vector2(size.X, ImGui.GetTextLineHeight()));
        DrawPill(ImGui.GetWindowDrawList(), p, text, color ?? Theme.Gold);
        Tip(tooltip);
    }

    /// <summary>Pill on the current line, pinned to the right content edge.</summary>
    internal static void RightAlignedPill(string text, Vector4? color, string? tooltip = null)
    {
        ImGui.SameLine();
        var x = ContentRight() - PillSize(text).X;
        if (x > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(x);
        InlinePill(text, color, tooltip);
    }

    // ---------------------------------------------------------------- switches

    /// <summary>Width of a <see cref="Switch"/> with <paramref name="label"/>.</summary>
    internal static float SwitchWidth(string label)
    {
        var frame = ImGui.GetFrameHeight();
        var trackW = MathF.Round(MathF.Round(frame * 0.72f) * 1.85f);
        var display = VisibleLabel(label);
        return trackW + (display.Length > 0 ? ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(display).X : 0f);
    }

    /// <summary>
    /// Checkbox replacement drawn as an on/off switch with its label. One item, so clicking the label toggles it and
    /// <c>ImGui.IsItemHovered()</c> afterwards covers both. Returns true when toggled.
    /// </summary>
    internal static bool Switch(string label, ref bool value, string? tooltip = null)
    {
        var s = Scale;
        var style = ImGui.GetStyle();
        var display = VisibleLabel(label);
        var frame = ImGui.GetFrameHeight();
        var trackH = MathF.Round(frame * 0.72f);
        var trackW = MathF.Round(trackH * 1.85f);
        var textSize = display.Length > 0 ? ImGui.CalcTextSize(display) : Vector2.Zero;
        var size = new Vector2(trackW + (display.Length > 0 ? style.ItemInnerSpacing.X + textSize.X : 0f), frame);

        var p = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(label, size);
        if (clicked)
            value = !value;
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        Tip(tooltip);

        var dl = ImGui.GetWindowDrawList();
        var trackMin = p + new Vector2(0f, (frame - trackH) * 0.5f);
        var trackMax = trackMin + new Vector2(trackW, trackH);
        var on = value;
        var line = Math.Max(1f, MathF.Round(s));
        if (on)
        {
            dl.AddRectFilled(trackMin, trackMax, ImGui.GetColorU32(Tint(Theme.Accent, hovered || held ? 0.95f : 0.80f)), trackH * 0.5f);
        }
        else
        {
            dl.AddRectFilled(trackMin, trackMax, ImGui.GetColorU32(hovered || held ? Theme.ControlHover : Theme.Control), trackH * 0.5f);
            dl.AddRect(trackMin, trackMax, ImGui.GetColorU32(Theme.Grid), trackH * 0.5f, ImDrawFlags.None, line);
        }
        if (ImGui.IsItemFocused() && ImGui.GetIO().NavVisible)
            dl.AddRect(trackMin - new Vector2(2f * s), trackMax + new Vector2(2f * s),
                ImGui.GetColorU32(Theme.Gold), trackH * 0.5f + 2f * s, ImDrawFlags.None, line);

        var knobR = trackH * 0.5f - 2.5f * s;
        var knobX = on ? trackMax.X - trackH * 0.5f : trackMin.X + trackH * 0.5f;
        dl.AddCircleFilled(new Vector2(knobX, trackMin.Y + trackH * 0.5f), knobR,
            ImGui.GetColorU32(on ? Theme.Knob : Theme.Dim));

        if (display.Length > 0)
            dl.AddText(new Vector2(trackMax.X + style.ItemInnerSpacing.X, p.Y + (frame - textSize.Y) * 0.5f),
                ImGui.GetColorU32(ImGuiCol.Text), display);
        return clicked;
    }

    // ---------------------------------------------------------------- segmented control

    /// <summary>
    /// Adjacent equal-width segments acting as one choice. Each segment is the widest label plus about 16 px; the whole
    /// control is at least <see cref="ControlWidth"/>. With <paramref name="fitWidth"/> it never exceeds the available width.
    /// <paramref name="tooltips"/> gives one tooltip per segment (full wording for shortened labels).
    /// </summary>
    internal static bool Segmented(string id, IReadOnlyList<string> labels, ref int selected,
        IReadOnlyList<string>? tooltips = null, string? tooltip = null, bool fitWidth = false)
    {
        var s = Scale;
        var count = labels.Count;
        var widest = 0f;
        foreach (var label in labels)
            widest = Math.Max(widest, ImGui.CalcTextSize(label).X);
        var segment = MathF.Round(Math.Max(widest + 16f * s, ControlWidth / count));
        if (fitWidth)
            segment = MathF.Floor(Math.Min(segment, Math.Max(1f, AvailableWidth() / count)));

        var height = ImGui.GetFrameHeight();
        var radius = 4f * s;
        var changed = false;
        ImGui.PushID(id);
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
                ImGui.SameLine(0f, 0f);

            var text = labels[i];
            var p = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##seg{i}", new Vector2(segment, height)) && selected != i)
            {
                selected = i;
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            Tip(tooltips is not null && i < tooltips.Count ? tooltips[i] : tooltip);
            var isSelected = selected == i;
            var dl = ImGui.GetWindowDrawList();
            var flags = count == 1 ? ImDrawFlags.RoundCornersAll
                : i == 0 ? ImDrawFlags.RoundCornersLeft
                : i == count - 1 ? ImDrawFlags.RoundCornersRight
                : ImDrawFlags.RoundCornersNone;
            var bg = isSelected ? Tint(Theme.Gold, hovered ? 0.42f : 0.34f) : hovered ? Theme.ControlHover : Theme.Control;
            var max = p + new Vector2(segment, height);
            var line = Math.Max(1f, MathF.Round(s));
            dl.AddRectFilled(p, max, ImGui.GetColorU32(bg), radius, flags);
            dl.AddRect(p, max, ImGui.GetColorU32(isSelected ? Theme.Gold : Theme.Grid), radius, flags, line);
            if (ImGui.IsItemFocused() && ImGui.GetIO().NavVisible)
                dl.AddRect(p - new Vector2(1f * s), max + new Vector2(1f * s), ImGui.GetColorU32(Theme.Gold), radius, flags, line);
            var textSize = ImGui.CalcTextSize(text);
            dl.PushClipRect(p, max, true);
            dl.AddText(p + new Vector2((segment - textSize.X) * 0.5f, (height - textSize.Y) * 0.5f),
                ImGui.GetColorU32(isSelected ? Theme.Text : Theme.Dim), text);
            dl.PopClipRect();
        }
        ImGui.PopID();
        return changed;
    }

    // ---------------------------------------------------------------- buttons

    /// <summary>Button tinted with <paramref name="color"/>: fill 30%, 45% on hover, 60% pressed, border 70%.</summary>
    internal static bool TintButton(string label, Vector4 color, bool small = false, string? tooltip = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Tint(color, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Tint(color, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Tint(color, 0.60f));
        ImGui.PushStyleColor(ImGuiCol.Border, Tint(color, 0.70f));
        var clicked = small ? ImGui.SmallButton(label) : ImGui.Button(label);
        ImGui.PopStyleColor(4);
        Tip(tooltip);
        return clicked;
    }

    /// <summary>Red button for destructive actions (delete, clear, remove, discard).</summary>
    internal static bool DangerButton(string label, bool small = false, string? tooltip = null)
        => TintButton(label, Theme.Bad, small, tooltip);

    /// <summary>Button with a chevron drawn from the icon font (plain glyphs such as "▾" are missing from the game font).</summary>
    internal static bool DropdownButton(string id, string label, string? tooltip = null, bool small = false)
    {
        var style = ImGui.GetStyle();
        ImGui.PushFont(UiBuilder.IconFont);
        var icon = FontAwesomeIcon.ChevronDown.ToIconString();
        var iconSize = ImGui.CalcTextSize(icon);
        ImGui.PopFont();
        var padY = small ? 0f : style.FramePadding.Y;
        var gap = 6f * Scale;
        var textSize = ImGui.CalcTextSize(label);
        var size = new Vector2(textSize.X + gap + iconSize.X + style.FramePadding.X * 2f, ImGui.GetTextLineHeight() + padY * 2f);
        var clicked = ImGui.Button($"##{id}", size);
        var min = ImGui.GetItemRectMin();
        Tip(tooltip);
        var dl = ImGui.GetWindowDrawList();
        var color = ImGui.GetColorU32(ImGuiCol.Text);
        dl.AddText(new Vector2(min.X + style.FramePadding.X, min.Y + padY), color, label);
        ImGui.PushFont(UiBuilder.IconFont);
        dl.AddText(new Vector2(min.X + style.FramePadding.X + textSize.X + gap, min.Y + (size.Y - iconSize.Y) * 0.5f), color, icon);
        ImGui.PopFont();
        return clicked;
    }

    /// <summary>Regular or small button followed by a tooltip.</summary>
    internal static bool Button(string label, string? tooltip = null, bool small = false)
    {
        var clicked = small ? ImGui.SmallButton(label) : ImGui.Button(label);
        Tip(tooltip);
        return clicked;
    }

    // ---------------------------------------------------------------- text and fields

    /// <summary>Wrapped text that stops at <see cref="ContentRight"/> (the card's inner edge inside cards).</summary>
    internal static void Wrapped(string text, Vector4? color = null)
    {
        ImGui.PushTextWrapPos(ContentRight());
        if (color is { } c) ImGui.PushStyleColor(ImGuiCol.Text, c);
        ImGui.TextUnformatted(text);
        if (color is not null) ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    /// <summary>Pill on its own line, pinned to the right content edge (no SameLine).</summary>
    internal static void PillAtRight(string text, Vector4? color = null, string? tooltip = null)
    {
        var x = ContentRight() - PillSize(text).X;
        if (x > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(x);
        InlinePill(text, color, tooltip);
    }

    /// <summary>
    /// One-line text cut with "..." to fit the room left in the current cell or card. Hover shows the full text
    /// unless <paramref name="hoverFullText"/> is false (callers that show their own tooltip). Returns true when cut.
    /// </summary>
    internal static bool TruncatedText(string text, Vector4? color = null, bool hoverFullText = true)
    {
        var available = Math.Max(0f, ImGui.GetContentRegionAvail().X);
        var display = text;
        var truncated = ImGui.CalcTextSize(text).X > available;
        if (truncated)
        {
            const string ellipsis = "...";
            var room = available - ImGui.CalcTextSize(ellipsis).X;
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (ImGui.CalcTextSize(text[..mid]).X <= room) lo = mid;
                else hi = mid - 1;
            }
            if (lo > 0 && char.IsHighSurrogate(text[lo - 1])) lo--;
            display = text[..lo].TrimEnd() + ellipsis;
        }

        if (color is { } c) ImGui.PushStyleColor(ImGuiCol.Text, c);
        ImGui.TextUnformatted(display);
        if (color is not null) ImGui.PopStyleColor();
        if (truncated && hoverFullText)
            Tip(text);
        return truncated;
    }

    // Text of the number field being edited; ImGui only lets one item be active at a time.
    private static uint numberEditId;
    private static string numberEditBuffer = string.Empty;

    /// <summary>
    /// Integer field. While editing, only digits are read, so "5,000,000" can be typed or pasted; the value is clamped to
    /// <paramref name="min"/>–<paramref name="max"/>. Amounts show thousands separators; ports and IDs pass
    /// <paramref name="separators"/> false. Returns true when <paramref name="value"/> changed.
    /// </summary>
    internal static bool NumberField(string label, ref int value, int min, int max, bool separators = false, string? tooltip = null)
    {
        var id = ImGui.GetID(label);
        var editing = numberEditId == id;
        var buffer = editing ? numberEditBuffer
            : separators ? value.ToString("N0", CultureInfo.CurrentCulture) : value.ToString(CultureInfo.InvariantCulture);
        var edited = ImGui.InputText(label, ref buffer, 16, ImGuiInputTextFlags.AutoSelectAll);
        var active = ImGui.IsItemActive();
        Tip(tooltip);
        var source = edited ? buffer : editing && !active ? numberEditBuffer : null;
        if (active)
        {
            numberEditId = id;
            numberEditBuffer = buffer;
        }
        else if (editing)
        {
            numberEditId = 0;
            numberEditBuffer = string.Empty;
        }

        if (source is null)
            return false;
        var clamped = NumberInput.Parse(source, min, max);
        if (clamped == value)
            return false;
        value = clamped;
        return true;
    }

    /// <summary>
    /// Slider with its value drawn inside the bar, at the end away from the thumb (right-aligned while the thumb is in
    /// the left half, left-aligned in the right half). <paramref name="valueFormat"/> is a .NET format such as "{0:0}%".
    /// </summary>
    internal static bool SliderValue(string label, ref float value, float min, float max, float width, string valueFormat, string? tooltip = null)
    {
        var p = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(width);
        var changed = ImGui.SliderFloat(label, ref value, min, max, "");
        Tip(tooltip);
        var text = string.Format(CultureInfo.InvariantCulture, valueFormat, value);
        var textSize = ImGui.CalcTextSize(text);
        var frac = max > min ? (value - min) / (max - min) : 0f;
        var pad = ImGui.GetStyle().FramePadding.X;
        var x = frac < 0.5f ? p.X + width - pad - textSize.X : p.X + pad;
        ImGui.GetWindowDrawList().AddText(new Vector2(x, p.Y + (ImGui.GetFrameHeight() - textSize.Y) * 0.5f),
            ImGui.GetColorU32(ImGuiCol.Text), text);
        return changed;
    }

    private static string VisibleLabel(string label)
    {
        var hash = label.IndexOf("##", StringComparison.Ordinal);
        return hash < 0 ? label : label[..hash];
    }
}
