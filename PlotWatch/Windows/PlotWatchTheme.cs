using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;

namespace PlotWatch.Windows;

/// <summary>
/// PlotWatch window themes. The two icon palettes (Sapphire &amp; Gold, Ivory &amp; Sapphire) replace Dalamud's
/// colours; the Dalamud theme pushes no colours. Same structure as Retainer Repricer and Tradesies: controls are a
/// step lighter than the cards and outlined, gold marks the selected tab and focus. Push in <c>PreDraw</c>, pop in <c>PostDraw</c>.
/// </summary>
internal sealed class PlotWatchTheme
{
    internal const string SapphireGoldId = "sapphire-gold";
    internal const string IvorySapphireId = "ivory-sapphire";
    internal const string DalamudId = "dalamud";

    // Icon palette: sapphire blue arrows and roof, antique gold trim, copper and cognac wood, grass green.
    internal static readonly PlotWatchTheme SapphireGold = new(SapphireGoldId, "Sapphire & Gold", "Sapphire", new Palette(
        Background: 0x0D1226, Surface: 0x151D3A, Hover: 0x222F5C, Active: 0x2B3C72,
        Header: 0x111830, Border: 0x3A4A82, Line: 0x2A3560,
        Text: 0xF2E8D1, Dim: 0xA9B0C6, Gold: 0xE9B24A, Accent: 0x4D7CE0,
        Good: 0x6BBF6A, Warn: 0xD8801E, Bad: 0xD0634E, TabSelected: 0x5C4A22,
        Control: 0x1E2A52, ControlHover: 0x283766, ControlActive: 0x32447B,
        TableHeader: 0x222E58, TitleBg: 0x111830, TitleActive: 0x2B3C72, ScrollGrab: 0x2A3560, Knob: 0xF2E8D1));

    // Light variant: warm ivory surfaces and navy text. Accents are deeper than the dark theme's so gold headings and
    // pill text keep their contrast on cream; large surfaces stay pale (ImGui draws title text in the shared text colour).
    internal static readonly PlotWatchTheme IvorySapphire = new(IvorySapphireId, "Ivory & Sapphire", "Ivory", new Palette(
        Background: 0xF4EEE1, Surface: 0xFFFBF2, Hover: 0xE8DFCB, Active: 0xDED2B7,
        Header: 0xFBF6EA, Border: 0xC7B993, Line: 0xE3D9C3,
        Text: 0x14204A, Dim: 0x5F6784, Gold: 0xA2761C, Accent: 0x0A2E9A,
        Good: 0x2E7D3A, Warn: 0xB26A10, Bad: 0xB0442E, TabSelected: 0xE9D6A3,
        Control: 0xF1EBDD, ControlHover: 0xE8DFCB, ControlActive: 0xDED2B7,
        TableHeader: 0xECE3CD, TitleBg: 0xE6DCC4, TitleActive: 0xDCCBA0, ScrollGrab: 0xC7B993, Knob: 0xFFFFFF));

    internal static readonly PlotWatchTheme Dalamud = new(DalamudId, "Dalamud", "Dalamud", null);

    internal static readonly PlotWatchTheme[] All = [SapphireGold, IvorySapphire, Dalamud];

    /// <summary>Theme used by the shared helpers for the window currently being drawn.</summary>
    internal static PlotWatchTheme Current { get; private set; } = SapphireGold;

    internal static PlotWatchTheme Get(string? id) => All.FirstOrDefault(theme => theme.Id == id) ?? SapphireGold;

    internal string Id { get; }
    internal string Label { get; }

    /// <summary>One word for the theme selector.</summary>
    internal string Short { get; }

    private readonly Palette? palette;
    private readonly (ImGuiCol Slot, Vector4 Color)[] colors;
    private int pushedVars;
    private int pushedColors;
    private PlotWatchTheme? previous;

    private PlotWatchTheme(string id, string label, string shortLabel, Palette? palette)
    {
        Id = id;
        Label = label;
        Short = shortLabel;
        this.palette = palette;
        colors = palette is { } p ? BuildColors(p) : [];
    }

    // The Dalamud theme reads its colours from the live ImGui style.
    internal Vector4 Text => palette is { } p ? Rgb(p.Text) : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
    internal Vector4 Dim => palette is { } p ? Rgb(p.Dim) : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
    internal Vector4 Gold => palette is { } p ? Rgb(p.Gold) : ImGuiColors.DalamudYellow;
    internal Vector4 Accent => palette is { } p ? Rgb(p.Accent) : ImGuiColors.TankBlue;
    internal Vector4 Good => palette is { } p ? Rgb(p.Good) : ImGuiColors.HealerGreen;
    internal Vector4 Warn => palette is { } p ? Rgb(p.Warn) : ImGuiColors.DalamudOrange;
    internal Vector4 Bad => palette is { } p ? Rgb(p.Bad) : ImGuiColors.DalamudRed;
    internal Vector4 Card => palette is { } p
        ? Rgb(p.Surface)
        : Blend(ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg], Vector4.One, 0.05f);
    // Resting and hover fills for buttons, fields and segments, one step lighter than the cards.
    internal Vector4 Control => palette is { } p ? Rgb(p.Control) : ImGui.GetStyle().Colors[(int)ImGuiCol.Button];
    internal Vector4 ControlHover => palette is { } p ? Rgb(p.ControlHover) : ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonHovered];
    internal Vector4 Edge => palette is { } p ? Rgb(p.Border) : ImGui.GetStyle().Colors[(int)ImGuiCol.Border];
    internal Vector4 Grid => palette is { } p ? Rgb(p.Line) : ImGui.GetStyle().Colors[(int)ImGuiCol.Border];
    internal Vector4 Band => palette is { } p ? Rgb(p.TableHeader) : ImGui.GetStyle().Colors[(int)ImGuiCol.TableHeaderBg];
    // Switch knob while on: must stand off the accent track in both light and dark palettes.
    internal Vector4 Knob => palette is { } p ? Rgb(p.Knob) : Text;
    internal Vector4 HeaderDivider => Gold with { W = 0.35f };

    internal void Push()
    {
        previous = Current;
        Current = this;
        PlotWatchUi.ResetCards();

        var s = ImGuiHelpers.GlobalScale;
        pushedVars = 0;
        Var(ImGuiStyleVar.WindowRounding, 6f * s);
        Var(ImGuiStyleVar.ChildRounding, 5f * s);
        Var(ImGuiStyleVar.PopupRounding, 4f * s);
        Var(ImGuiStyleVar.FrameRounding, 4f * s);
        Var(ImGuiStyleVar.GrabRounding, 4f * s);
        Var(ImGuiStyleVar.TabRounding, 4f * s);
        Var(ImGuiStyleVar.ScrollbarRounding, 6f * s);
        // PlotWatch palettes outline every frame so fields and buttons stand off the cards; Dalamud is unchanged.
        if (palette is not null)
            Var(ImGuiStyleVar.FrameBorderSize, Math.Max(1f, MathF.Round(s)));

        foreach (var (slot, color) in colors)
            ImGui.PushStyleColor(slot, color);
        pushedColors = colors.Length;
    }

    internal void Pop()
    {
        if (pushedColors > 0) ImGui.PopStyleColor(pushedColors);
        if (pushedVars > 0) ImGui.PopStyleVar(pushedVars);
        pushedColors = 0;
        pushedVars = 0;
        Current = previous ?? SapphireGold;
        previous = null;
    }

    private void Var(ImGuiStyleVar slot, float value)
    {
        ImGui.PushStyleVar(slot, value);
        pushedVars++;
    }

    private static (ImGuiCol Slot, Vector4 Color)[] BuildColors(Palette p)
    {
        var bg = Rgb(p.Background);
        var surface = Rgb(p.Surface);
        var header = Rgb(p.Header);
        var border = Rgb(p.Border);
        var line = Rgb(p.Line);
        var text = Rgb(p.Text);
        var dim = Rgb(p.Dim);
        var gold = Rgb(p.Gold);
        var tabSelected = Rgb(p.TabSelected);
        var control = Rgb(p.Control);
        var controlHover = Rgb(p.ControlHover);
        var controlActive = Rgb(p.ControlActive);
        return
        [
            (ImGuiCol.Text, text), (ImGuiCol.TextDisabled, dim),
            (ImGuiCol.WindowBg, bg), (ImGuiCol.ChildBg, Vector4.Zero), (ImGuiCol.PopupBg, header),
            (ImGuiCol.TitleBg, Rgb(p.TitleBg)), (ImGuiCol.TitleBgActive, Rgb(p.TitleActive)), (ImGuiCol.TitleBgCollapsed, Rgb(p.TitleBg)),
            (ImGuiCol.MenuBarBg, header),
            (ImGuiCol.Border, border), (ImGuiCol.BorderShadow, Vector4.Zero),
            (ImGuiCol.FrameBg, control), (ImGuiCol.FrameBgHovered, controlHover), (ImGuiCol.FrameBgActive, controlActive),
            (ImGuiCol.Button, control), (ImGuiCol.ButtonHovered, controlHover), (ImGuiCol.ButtonActive, controlActive),
            (ImGuiCol.Header, control), (ImGuiCol.HeaderHovered, controlHover), (ImGuiCol.HeaderActive, controlActive),
            (ImGuiCol.Tab, control), (ImGuiCol.TabHovered, controlHover), (ImGuiCol.TabActive, tabSelected),
            (ImGuiCol.TabUnfocused, control), (ImGuiCol.TabUnfocusedActive, tabSelected),
            (ImGuiCol.Separator, line), (ImGuiCol.SeparatorHovered, border), (ImGuiCol.SeparatorActive, gold),
            (ImGuiCol.TableHeaderBg, Rgb(p.TableHeader)), (ImGuiCol.TableBorderStrong, line), (ImGuiCol.TableBorderLight, line),
            (ImGuiCol.TableRowBg, Vector4.Zero), (ImGuiCol.TableRowBgAlt, surface with { W = 0.55f }),
            (ImGuiCol.CheckMark, gold), (ImGuiCol.SliderGrab, gold with { W = 0.75f }), (ImGuiCol.SliderGrabActive, gold),
            (ImGuiCol.ResizeGrip, line), (ImGuiCol.ResizeGripHovered, border), (ImGuiCol.ResizeGripActive, gold),
            (ImGuiCol.ScrollbarBg, bg), (ImGuiCol.ScrollbarGrab, Rgb(p.ScrollGrab)),
            (ImGuiCol.ScrollbarGrabHovered, border), (ImGuiCol.ScrollbarGrabActive, gold),
            (ImGuiCol.TextSelectedBg, gold with { W = 0.28f }),
            (ImGuiCol.DragDropTarget, gold),
            (ImGuiCol.NavHighlight, gold),
            (ImGuiCol.ModalWindowDimBg, new Vector4(0.02f, 0.03f, 0.08f, 0.55f)),
        ];
    }

    internal static Vector4 Blend(Vector4 from, Vector4 to, float t)
        => Vector4.Lerp(from, to, t) with { W = 1f };

    private static Vector4 Rgb(uint rgb) => new(
        ((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, 1f);

    private readonly record struct Palette(
        uint Background, uint Surface, uint Hover, uint Active, uint Header, uint Border, uint Line,
        uint Text, uint Dim, uint Gold, uint Accent, uint Good, uint Warn, uint Bad, uint TabSelected,
        uint Control, uint ControlHover, uint ControlActive, uint TableHeader,
        uint TitleBg, uint TitleActive, uint ScrollGrab, uint Knob);
}
