using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using PlotWatch.Data;
using PlotWatch.Diagnostics;
using PlotWatch.Lottery;
using PlotWatch.Paissa;

namespace PlotWatch.Windows;

public sealed class DebugWindow : Window
{
    private static readonly (DiagnosticSection Section, string Label, string Description)[] Sections =
    [
        (DiagnosticSection.Overview, "Overview", "Overall plugin and subsystem state."),
        (DiagnosticSection.Configuration, "Configuration", "Read-only inspection of current settings and persistence state."),
        (DiagnosticSection.CommandsAndUi, "Commands & UI", "Command ownership, callback registration, and window lifecycle."),
        (DiagnosticSection.Dependencies, "Dependencies", "Installed/loaded metadata for optional companion plugins."),
        (DiagnosticSection.LotteryClock, "Lottery Clock", "Calculated 9-day housing-lottery schedule and timezone display."),
        (DiagnosticSection.PaissaApi, "PaissaDB Stream", "Live WebSocket connection and delta activity."),
        (DiagnosticSection.HousingCapture, "Housing Capture", "Read-only, opt-in evidence probe. No automatic capture, bid writes, or game actions."),
        (DiagnosticSection.LogsAndErrors, "Logs & Errors", "Recent diagnostic results retained for this session."),
    ];

    private readonly Configuration configuration;
    private readonly PluginDiagnostics diagnostics;
    private readonly Action<DiagnosticAction> enqueueAction;
    private DiagnosticSection selectedSection = DiagnosticSection.Overview;
    private LotteryScheduleSnapshot? lotterySnapshot;
    private readonly HousingProbeState housingProbe;
    private readonly Action<HousingProbeOptions> armHousingProbe;
    private bool probeAllLogIds;
    private bool probeAddonNames = true;
    private bool probeNativeSuccess;
    private int probeNumericId;
    private string paissaStreamStatus = "Waiting for stream status...";
    private PlotWatchTheme? activeTheme;

    public DebugWindow(Configuration configuration, PluginDiagnostics diagnostics, Action<DiagnosticAction> enqueueAction,
        HousingProbeState housingProbe, Action<HousingProbeOptions> armHousingProbe)
        : base("PlotWatch Diagnostics", ImGuiWindowFlags.NoCollapse)
    {
        this.configuration = configuration;
        this.diagnostics = diagnostics;
        this.enqueueAction = enqueueAction;
        this.housingProbe = housingProbe;
        this.armHousingProbe = armHousingProbe;
        Size = new Vector2(900, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(620, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        IsOpen = false;
    }

    public override void Draw()
    {
        ImGui.SetWindowFontScale(configuration.TextScalePercent / 100f);
        try
        {
            var available = ImGui.GetContentRegionAvail();
            var navWidth = Math.Clamp(available.X * 0.25f, 165f, 225f);

            if (ImGui.BeginChild("##plotwatch-debug-navigation", new Vector2(navWidth, 0), true))
            {
                PlotWatchUi.SectionHeader("Diagnostics");
                foreach (var item in Sections)
                {
                    if (ImGui.Selectable(item.Label, selectedSection == item.Section, ImGuiSelectableFlags.None, new Vector2(0, 28f)))
                        selectedSection = item.Section;
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();
            if (ImGui.BeginChild("##plotwatch-debug-content", new Vector2(0, 0), true))
                DrawSelectedSection();
            ImGui.EndChild();
        }
        finally
        {
            ImGui.SetWindowFontScale(1f);
        }
    }

    public void SetLotterySnapshot(LotteryScheduleSnapshot snapshot) => lotterySnapshot = snapshot;

    public void SetPaissaStreamStatus(string status) => paissaStreamStatus = status;

    public override void PreDraw()
    {
        activeTheme = PlotWatchTheme.Get(configuration.ThemeId);
        activeTheme.Push();
    }

    public override void PostDraw()
    {
        activeTheme?.Pop();
        activeTheme = null;
    }

    private void DrawSelectedSection()
    {
        var section = Sections.First(item => item.Section == selectedSection);
        PlotWatchUi.SectionHeader(section.Label);
        ImGui.TextWrapped(section.Description);
        ImGui.Separator();

        switch (selectedSection)
        {
            case DiagnosticSection.Overview:
                DrawOverview();
                break;
            case DiagnosticSection.Configuration:
                DrawConfiguration();
                break;
            case DiagnosticSection.CommandsAndUi:
                DrawCommandsAndUi();
                break;
            case DiagnosticSection.Dependencies:
                DrawDependencies();
                break;
            case DiagnosticSection.LotteryClock:
                DrawLotteryClock();
                break;
            case DiagnosticSection.PaissaApi:
                DrawPaissaApi();
                break;
            case DiagnosticSection.LogsAndErrors:
                DrawHistory();
                break;
            case DiagnosticSection.HousingCapture:
                DrawHousingCapture();
                break;
        }

        ImGui.Spacing();
        if (selectedSection != DiagnosticSection.HousingCapture)
            DrawLatestResult();
    }

    private void DrawHousingCapture()
    {
        var view = housingProbe.View;
        ImGui.TextWrapped("Probe only: no bids are created, edited, or deleted; no game actions. Native compatibility preflight is read-only; the optional native success probe installs an exact-build hook only while armed. Stop/expiry invalidates observation context.");
        ImGui.TextUnformatted($"{view.Status} Remaining: {view.Remaining.TotalSeconds:F1}s");
        ImGui.TextUnformatted($"Character available: {view.Context.CharacterAvailable}; home world: {view.Context.HomeWorld}; current world: {view.Context.CurrentWorld}");
        ImGui.TextUnformatted($"Territory: {view.Context.Territory}; client language: {view.Context.Language}");
        ImGui.TextWrapped($"Native success probe: {view.NativeProbeStatus}");
        if (PlotWatchUi.Button("Check native compatibility", "Read-only check that the game build matches what the native probe supports.")) enqueueAction(DiagnosticAction.InspectNativeCompatibility);
        ImGui.SameLine();
        ImGui.BeginDisabled(view.Armed);
        PlotWatchUi.Switch("All LogMessage IDs (metadata only, while armed)", ref probeAllLogIds, "While armed, record metadata for every LogMessage ID. Argument values are withheld.");
        PlotWatchUi.Switch("Discover addon lifecycle names (names only)", ref probeAddonNames, "While armed, record the names of addons as they open and close.");
        PlotWatchUi.Switch("Native successful-entry probe (experimental, exact game build only)", ref probeNativeSuccess, "Experimental: observe the successful-entry message at the game's formatting queue. Only on the exact supported game build.");
        ImGui.SetNextItemWidth(180f * ImGuiHelpers.GlobalScale);
        PlotWatchUi.NumberField("Numeric parameters for selected LogMessage ID (0 = off)", ref probeNumericId, 0, int.MaxValue,
            tooltip: "A LogMessage ID whose numeric parameters should be recorded. 0 turns this off.");
        if (PlotWatchUi.Button("Arm 15-second probe", view.Armed ? "The probe is already armed." : "Start observing for 15 seconds with the options above."))
            armHousingProbe(new(probeAllLogIds, probeNumericId > 0 ? (uint)probeNumericId : null, probeAddonNames, probeNativeSuccess));
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (PlotWatchUi.Button("Stop", "Stop the probe and invalidate its observation context.")) enqueueAction(DiagnosticAction.StopHousingProbe);
        ImGui.SameLine();
        if (PlotWatchUi.DangerButton("Clear results", tooltip: "Clear the recorded probe events and templates.")) enqueueAction(DiagnosticAction.ClearHousingProbe);
        if (PlotWatchUi.Button("Inspect sheet templates", "Read the localized message templates from the game's sheets.")) enqueueAction(DiagnosticAction.InspectHousingTemplates);
        ImGui.SameLine();
        if (PlotWatchUi.Button("Copy diagnostic report", "Copy the full report, including templates, to the clipboard.")) ImGui.SetClipboardText(housingProbe.BuildReport(diagnostics.BuildId));
        ImGui.SameLine();
        if (PlotWatchUi.Button("Copy events only", "Copy only the recorded events, without templates, to the clipboard.")) ImGui.SetClipboardText(housingProbe.BuildReport(diagnostics.BuildId, includeTemplates: false));
        ImGui.TextWrapped("LogMessage IDs belong to the LogMessage sheet, NOT Addon/custom row IDs. All-ID tracing withholds argument values; numeric inspection requires a selected LogMessage ID. Strings, entities, Content IDs, 64-bit values and pointers are withheld. System chat/template matches are candidates only, not native identity proof.");
        ImGui.TextWrapped("Native mode observes only an exact localized successful-entry template at the SystemTalk formatting queue. Typed int32 arguments are copied without formatting or replaying messages. No native sheet/row identity is claimed; argument mapping still needs live verification. Purchase type remains unverified.");

        if (PlotWatchUi.ChevronHeader("Sheet templates##housing-templates", false, $"({view.Templates.Count})", "Localized message templates read from the game's sheets."))
        {
            foreach (var template in view.Templates)
            {
                if (!PlotWatchUi.ChevronHeader($"{template.Sheet}/{template.Row}##housing-template-{template.Sheet}-{template.Row}", false)) continue;
                ImGui.Indent(14f * ImGuiHelpers.GlobalScale);
                ImGui.TextUnformatted($"Column {template.Column}; language={template.Language}; lnums=[{string.Join(",", template.LocalNumbers)}]");
                ImGui.TextWrapped(template.Structure);
                ImGui.TextWrapped(template.Macro);
                ImGui.Unindent(14f * ImGuiHelpers.GlobalScale);
            }
        }
        if (PlotWatchUi.ChevronHeader("Test checklist", false, tooltip: "Steps for validating the probe in game."))
        {
            ImGui.BulletText("A: inspect templates; confirm expected local-number references, not live values.");
            ImGui.BulletText("B: arm; open Duty > Timers > Estate > Housing Lottery Status; repeat and copy report.");
            ImGui.BulletText("C: arm; view known placard, close it, view a different plot; cancel claim/refund prompts.");
            ImGui.BulletText("D: unrelated UI, expiry, logout/character switch; verify context is invalidated.");
            ImGui.BulletText("E/F: wait for Entry; observe a real intended bid and its status. Verify Personal/FC separately.");
            ImGui.TextWrapped("Do not spend gil just to test. First arm native mode and open/cancel a placard: no NativeSuccess event expected. Only for a bid already intended: arm immediately before final confirmation, then compare copied ticket/address/deadline with game and Timers. Unsupported build means no native hook; never bypass the gate.");
        }
        ImGui.Separator();
        ImGui.TextUnformatted($"Events: {view.Entries.Count}/{HousingProbeState.Capacity}; oldest dropped: {view.Dropped}");
        if (ImGui.BeginChild("##housing-probe-events", new Vector2(0, 0), true, ImGuiWindowFlags.HorizontalScrollbar))
            foreach (var entry in view.Entries)
            {
                ImGui.TextUnformatted($"{entry.AtUtc:HH:mm:ss.fff} UTC [{entry.Source}]");
                ImGui.TextWrapped(entry.Detail);
            }
        ImGui.EndChild();
    }

    private void DrawOverview()
    {
        ImGui.TextUnformatted($"Version: {diagnostics.Version}");
        ImGui.TextUnformatted("Milestone: Phase 1 — Foundation and working UI");
        ImGui.TextUnformatted($"Configuration: {diagnostics.ConfigurationStatus}");
        ImGui.TextUnformatted($"Last check: {diagnostics.LastCheckLocal?.ToString("yyyy-MM-dd HH:mm:ss") ?? "Not run"}");
        ImGui.TextWrapped($"Latest error: {diagnostics.LastError}");
        ImGui.Separator();
        if (DrawActionButton("Run all checks", tooltip: "Run every diagnostic check."))
            enqueueAction(DiagnosticAction.RunAll);
    }

    private void DrawConfiguration()
    {
        ImGui.TextUnformatted($"Schema: {Configuration.CurrentVersion} (current)");
        ImGui.TextUnformatted($"Load/save state: {diagnostics.ConfigurationStatus}");
        ImGui.TextUnformatted($"Default tab: {(PlotWatchTab)configuration.DefaultTab}");
        ImGui.TextUnformatted($"Text scale: {configuration.TextScalePercent:F0}%");
        ImGui.TextUnformatted($"Chat notifications: {OnOff(configuration.ChatNotificationsEnabled)}");
        ImGui.TextUnformatted($"Toast notifications: {OnOff(configuration.ToastNotificationsEnabled)}");
        ImGui.TextUnformatted($"Sound notifications: {OnOff(configuration.SoundNotificationsEnabled)}");
        ImGui.Separator();
        if (DrawActionButton("Inspect configuration", tooltip: "Read the current settings and persistence state."))
            enqueueAction(DiagnosticAction.InspectConfiguration);
    }

    private void DrawCommandsAndUi()
    {
        ImGui.TextUnformatted($"/plotwatch: {diagnostics.MainCommandStatus}");
        ImGui.TextUnformatted($"/pw: {diagnostics.AliasCommandStatus}");
        ImGui.TextUnformatted($"Draw callback: {diagnostics.DrawCallbackStatus}");
        ImGui.TextUnformatted($"Main UI callback: {diagnostics.MainUiCallbackStatus}");
        ImGui.TextUnformatted($"Config UI callback: {diagnostics.ConfigUiCallbackStatus}");
        ImGui.TextUnformatted($"Main window: {diagnostics.MainWindowStatus}");
        ImGui.TextUnformatted($"Debug window: {diagnostics.DebugWindowStatus}");
        ImGui.TextWrapped("These statuses report PlotWatch's tracked registrations; they do not prove a command dispatched or a callback fired.");
        ImGui.Separator();
        if (DrawActionButton("Check commands and UI", tooltip: "Check command and window registrations."))
            enqueueAction(DiagnosticAction.InspectCommandsAndUi);
    }

    private void DrawDependencies()
    {
        ImGui.TextUnformatted($"Lifestream: {diagnostics.LifestreamStatus}");
        ImGui.TextWrapped("Lifestream detection reports installed and loaded metadata only. Compatibility and travel behavior are not validated.");
        ImGui.Separator();
        if (DrawActionButton("Check dependencies", tooltip: "Check whether Lifestream is installed and loaded."))
            enqueueAction(DiagnosticAction.InspectDependencies);
    }

    private void DrawLotteryClock()
    {
        ImGui.TextWrapped(diagnostics.LotteryClockStatus);
        ImGui.TextWrapped("Schedule calculations use the local system clock converted to UTC. The check is read-only and does not inspect bids or game state.");
        ImGui.Separator();
        if (DrawActionButton("Inspect lottery clock", tooltip: "Read the calculated lottery schedule and time zone display."))
            enqueueAction(DiagnosticAction.InspectLotteryClock);
    }

    private void DrawPaissaApi()
    {
        ImGui.TextWrapped("Live stream diagnostics. A connected socket confirms the handshake; received pings confirm inbound traffic. Deltas apply incrementally; no full-state request or REST fallback is used.");
        ImGui.TextDisabled($"WebSocket: {PaissaWebSocketClient.WebSocketUrl}");
        ImGui.Separator();
        ImGui.TextWrapped(paissaStreamStatus);
    }

    private void DrawHistory()
    {
        ImGui.TextWrapped($"Latest error: {diagnostics.LastError}");
        if (DrawActionButton("Clear displayed history", danger: true, tooltip: "Remove the diagnostic runs shown below. The checks themselves are unaffected."))
            enqueueAction(DiagnosticAction.ClearHistory);

        ImGui.Separator();
        if (diagnostics.Runs.Count == 0)
        {
            ImGui.TextDisabled("No diagnostic actions run this session.");
            return;
        }

        foreach (var run in diagnostics.Runs.Reverse())
        {
            ImGui.TextUnformatted($"{run.Action} — {run.Status} — {run.StartedAtLocal:yyyy-MM-dd HH:mm:ss}");
            foreach (var finding in run.Findings)
                ImGui.BulletText($"[{finding.Severity}] {finding.Message}");
            ImGui.Separator();
        }
    }

    private void DrawLatestResult()
    {
        if (diagnostics.Runs.Count == 0 || selectedSection == DiagnosticSection.LogsAndErrors)
            return;

        ImGui.Separator();
        var run = diagnostics.Runs[^1];
        ImGui.TextUnformatted($"Latest result: {run.Action} — {run.Status}");
        ImGui.TextUnformatted($"Started {run.StartedAtLocal:yyyy-MM-dd HH:mm:ss}");
        foreach (var finding in run.Findings)
            ImGui.BulletText($"[{finding.Severity}] {finding.Message}");
    }

    private bool DrawActionButton(string label, bool danger = false, string? tooltip = null)
    {
        var pending = diagnostics.IsRequestPending;
        using var disabled = ImRaii.Disabled(pending);
        var text = pending ? "Check pending..." : label;
        var clicked = danger ? PlotWatchUi.DangerButton(text) : ImGui.Button(text);
        PlotWatchUi.Tip(tooltip ?? string.Empty, pending ? "Another diagnostic check is still running." : null);
        return clicked;
    }

    private static string OnOff(bool value) => value ? "On" : "Off";
}
