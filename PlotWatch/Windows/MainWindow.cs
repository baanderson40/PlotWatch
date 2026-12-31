using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using PlotWatch.Data;
using PlotWatch.Diagnostics;
using PlotWatch.Lottery;
using PlotWatch.Paissa;
using PlotWatch.Travel;

namespace PlotWatch.Windows;

public sealed partial class MainWindow : Window
{
    private readonly Configuration configuration;
    private readonly BidTracker bidTracker;
    private readonly PluginDiagnostics diagnostics;
    private readonly Action saveConfiguration;
    private readonly ConfigurationResetConfirmation resetConfirmation;
    private readonly Action openDebugWindow;
    private readonly Action fetchHousingWorlds;
    private readonly Action refreshHousingWorlds;
    private readonly Action cancelHousingRequest;
    private readonly Dictionary<int, PaissaHousingWorldData> housingCache = [];
    private readonly Dictionary<int, string> housingWorldStatuses = [];
    private IReadOnlyList<PaissaWorld> housingWorlds = [];
    private string housingDirectoryStatus = "Not fetched";
    private readonly HashSet<int> selectedHousingWorldIds = [];
    private int? homeWorldId;
    private bool requestedHousingWorlds;
    private bool housingRequestPending;
    private DateTimeOffset refreshCooldownUntilUtc;
    private DateTimeOffset nextAutomaticRefreshUtc;
    private int refreshProgressCompleted;
    private int refreshProgressTotal;
    private readonly HashSet<int?> selectedDistrictIds = [];
    private readonly HashSet<int?> selectedSizes = [];
    private readonly HashSet<PaissaEligibilityFilter> selectedEligibility = [];
    private readonly HashSet<PaissaPhaseFilter> selectedPhases = [];
    private readonly HashSet<PaissaStatusFilter> selectedStatuses = [];
    private bool includeOutdatedReports;
    private bool initializedPlotFilters;
    private int tableSortColumn;
    private bool tableSortAscending = true;
    private static readonly (int? Id, string Name)[] HousingDistricts =
    [
        (339, "Mist"), (340, "The Lavender Beds"), (341, "The Goblet"),
        (641, "Shirogane"), (979, "Empyreum"),
    ];
    private PlotWatchTab? requestedTab;
    private PlotWatchTheme? activeTheme;
    private LotteryScheduleSnapshot? lotterySnapshot;
    private Vector2 scheduleDetailsPopupPosition;

    public MainWindow(
        Configuration configuration,
        PluginDiagnostics diagnostics,
        Action saveConfiguration,
        ConfigurationResetConfirmation resetConfirmation,
        Action openDebugWindow,
        Action fetchHousingWorlds,
        Action refreshHousingWorlds,
        Action cancelHousingRequest,
        BidTracker bidTracker,
        PlotTravel plotTravel,
        Action<PlotDestination> requestTravel,
        Action stopTravel,
        WatchedPlotTracker watchedPlots)
        : base("PlotWatch")
    {
        this.configuration = configuration;
        this.bidTracker = bidTracker;
        this.watchedPlots = watchedPlots;
        this.plotTravel = plotTravel;
        this.requestTravel = requestTravel;
        this.stopTravel = stopTravel;
        this.diagnostics = diagnostics;
        this.saveConfiguration = saveConfiguration;
        this.resetConfirmation = resetConfirmation;
        this.openDebugWindow = openDebugWindow;
        this.fetchHousingWorlds = fetchHousingWorlds;
        this.refreshHousingWorlds = refreshHousingWorlds;
        this.cancelHousingRequest = cancelHousingRequest;
        selectedHousingWorldIds.UnionWith(configuration.HousingWorldIds);
        selectedDistrictIds.UnionWith(configuration.HousingDistrictIds.Where(id => id >= 0).Select(id => (int?)id));
        if ((configuration.HousingSizeMask & 1) != 0) selectedSizes.Add(0);
        if ((configuration.HousingSizeMask & 2) != 0) selectedSizes.Add(1);
        if ((configuration.HousingSizeMask & 4) != 0) selectedSizes.Add(2);
        AddMasked(selectedEligibility, configuration.HousingEligibilityMask);
        AddMasked(selectedPhases, configuration.HousingPhaseMask);
        AddMasked(selectedStatuses, configuration.HousingStatusMask);
        includeOutdatedReports = configuration.HousingIncludeOutdatedReports;
        initializedPlotFilters = true;
        TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Bug,
            IconOffset = new Vector2(1, 1),
            ShowTooltip = () => PlotWatchTooltips.Show("Open PlotWatch diagnostics."),
            Click = _ => openDebugWindow(),
        });
        Size = new Vector2(820, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        IsOpen = false;
    }

    public override void Draw()
    {
        ImGui.SetWindowFontScale(configuration.TextScalePercent / 100f);
        try
        {
            DrawTravelStatus();
            if (ImGui.BeginTabBar("##plotwatch-tabs"))
            {
                DrawTab(PlotWatchTab.Dashboard, "Dashboard", DrawDashboard);
                DrawTab(PlotWatchTab.Houses, "Available Houses", DrawHouses);
                DrawTab(PlotWatchTab.Bids, "My Bids", DrawBids);
                DrawTab(PlotWatchTab.Settings, "Settings", DrawSettings);
                ImGui.EndTabBar();
            }

            SaveHousingPreferencesIfChanged();

            requestedTab = null;
        }
        finally
        {
            ImGui.SetWindowFontScale(1f);
        }
    }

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

    public void SelectDefaultTab() => requestedTab = (PlotWatchTab)configuration.DefaultTab;

    public void SelectSettingsTab() => requestedTab = PlotWatchTab.Settings;

    private void DrawTab(PlotWatchTab tab, string label, Action drawContents)
    {
        var flags = requestedTab == tab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (!ImGui.BeginTabItem(label, flags))
            return;

        drawContents();
        ImGui.EndTabItem();
    }

    public void SetLotterySnapshot(LotteryScheduleSnapshot snapshot) => lotterySnapshot = snapshot;

    public void SetHousingWorlds(IReadOnlyList<PaissaWorld>? worlds, string status)
    {
        housingDirectoryStatus = status;
        if (worlds is not null)
        {
            requestedHousingWorlds = true;
            housingWorlds = worlds;
            selectedHousingWorldIds.RemoveWhere(id => worlds.All(world => world.Id != id));
            if (!initializedPlotFilters)
            {
                selectedDistrictIds.UnionWith(new int?[] { 339, 340, 341, 641, 979 });
                selectedSizes.UnionWith(new int?[] { 0, 1, 2 });
                selectedEligibility.UnionWith(Enum.GetValues<PaissaEligibilityFilter>()
                    .Where(option => option != PaissaEligibilityFilter.Unknown));
                selectedPhases.UnionWith([
                    PaissaPhaseFilter.Entry,
                    PaissaPhaseFilter.Results,
                    PaissaPhaseFilter.Unknown,
                ]);
                initializedPlotFilters = true;
            }
        }

    }

    public void SetHousingWorldData(int worldId, PaissaHousingWorldData? data, string status)
    {
        housingWorldStatuses[worldId] = status;
        if (data is not null)
        {
            housingCache[worldId] = data;
            watchedPlots.ObserveWorld(data);
        }
    }

    public void SetHomeWorld(int? worldId, ulong? characterContentId = null)
    {
        homeWorldId = worldId;
        if (HousingCharacterSelection.Apply(configuration, selectedHousingWorldIds, worldId, characterContentId))
            saveConfiguration();
    }

    public IReadOnlyList<int> GetSelectedHousingWorldIds() => selectedHousingWorldIds.Order().ToArray();

    public void SetHousingRequestPending(bool pending) => housingRequestPending = pending;

    public void SetHousingRefreshCooldown(DateTimeOffset untilUtc) => refreshCooldownUntilUtc = untilUtc;

    public void SetNextAutomaticRefresh(DateTimeOffset atUtc) => nextAutomaticRefreshUtc = atUtc;

    public void SetHousingRefreshProgress(int completed, int total)
    {
        refreshProgressCompleted = completed;
        refreshProgressTotal = total;
    }

    public PaissaWorld? GetHousingWorld(int worldId)
        => housingWorlds.FirstOrDefault(world => world.Id == worldId);

    public IReadOnlyList<PaissaWorld> GetAllHousingWorlds() => housingWorlds;

    public bool HasHousingSnapshot(int worldId) => housingCache.ContainsKey(worldId);

    private static string FormatAge(DateTimeOffset utc, DateTimeOffset nowUtc)
    {
        if (utc == default) return "unknown";
        var age = nowUtc - utc;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        if (age.TotalDays >= 1) return $"{(int)age.TotalDays}d ago";
        if (age.TotalHours >= 1) return $"{(int)age.TotalHours}h ago";
        return $"{Math.Max(1, (int)age.TotalMinutes)}m ago";
    }

    private void DrawDashboard()
    {
        if (lotterySnapshot is not { } snapshot)
        {
            ImGui.TextDisabled("Waiting for lottery schedule snapshot...");
            return;
        }

        var theme = PlotWatchTheme.Current;
        var phaseName = snapshot.CurrentPhase == LotteryPhase.Application ? "Application Period" : "Results Period";
        var activePeriod = snapshot.CurrentPhase == LotteryPhase.Application ? snapshot.Application : snapshot.Results;
        var nextPeriod = snapshot.CurrentPhase == LotteryPhase.Application ? snapshot.Results : snapshot.Application;

        PlotWatchUi.BeginCard("lottery");
        ImGui.TextColored(theme.Gold, "Housing Lottery");
        ImGui.SameLine();
        if (PlotWatchUi.DropdownButton("lottery-details-button", "Details", "Show both periods, the schedule rules and the timer source.", small: true))
        {
            scheduleDetailsPopupPosition = new(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y);
            ImGui.OpenPopup("##lottery-details");
        }
        PlotWatchUi.RightAlignedPill(phaseName, snapshot.CurrentPhase == LotteryPhase.Application ? theme.Good : theme.Accent,
            "The housing lottery's current nine-day cycle period.");
        DrawScheduleDetailsPopup(snapshot);

        ImGui.TextUnformatted($"Ends in {LotterySchedule.FormatRemaining(snapshot.Remaining)}");
        PlotWatchUi.Wrapped($"{GetActivePeriodSummary(snapshot.CurrentPhase)} until {FormatOverviewTime(activePeriod.EndsAtUtc)}");
        PlotWatchUi.Wrapped($"Next: {GetPeriodLabel(nextPeriod.Phase)} · {FormatOverviewTime(nextPeriod.StartsAtUtc)}");
        PlotWatchUi.EndCard();

        DrawBidSummary(snapshot.NowUtc);
        DrawWatchedPlots(snapshot.NowUtc);
    }

    private void DrawScheduleDetailsPopup(LotteryScheduleSnapshot snapshot)
    {
        if (ImGui.IsPopupOpen("##lottery-details"))
        {
            var viewport = ImGui.GetWindowViewport();
            var width = Math.Max(1f, Math.Min(560f * ImGuiHelpers.GlobalScale,
                viewport.WorkSize.X - 2f * ImGui.GetStyle().WindowPadding.X));
            ImGui.SetNextWindowPos(scheduleDetailsPopupPosition, ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0),
                new Vector2(width, Math.Max(ImGui.GetFrameHeightWithSpacing(), viewport.WorkSize.Y * 0.65f)));
        }
        if (!ImGui.BeginPopup("##lottery-details")) return;
        var popupViewport = ImGui.GetWindowViewport();
        var maximumPosition = Vector2.Max(popupViewport.WorkPos,
            popupViewport.WorkPos + popupViewport.WorkSize - ImGui.GetWindowSize());
        ImGui.SetWindowPos(Vector2.Clamp(scheduleDetailsPopupPosition, popupViewport.WorkPos, maximumPosition));
        PlotWatchUi.SectionHeader("Housing Lottery — Details");
        DrawPeriodDetails(snapshot.Application);
        ImGui.Spacing();
        DrawPeriodDetails(snapshot.Results);
        ImGui.Spacing();
        ImGui.TextWrapped("Schedule uses a fixed 9-day cycle: 5 application days followed by 4 results days. Individual bid deadlines may differ.");
        ImGui.TextWrapped("Source: Xenoveritas FFXIV Event/Maintenance Timers");
        if (PlotWatchUi.Button("Open source", "Open the Xenoveritas timer page in your browser.", small: true))
            Dalamud.Utility.Util.OpenLink("https://xenoveritas.org/static/ffxiv/timer.html");
        ImGui.EndPopup();
    }

    private void DrawPeriodDetails(LotteryPeriodOccurrence period)
    {
        var theme = PlotWatchTheme.Current;
        ImGui.TextUnformatted(GetPeriodLabel(period.Phase));
        ImGui.SameLine();
        PlotWatchUi.InlinePill(period.IsActive ? "ACTIVE" : "UPCOMING", period.IsActive ? theme.Good : theme.Dim,
            period.IsActive ? "This period is running now." : "This period has not started yet.");
        ImGui.TextWrapped(period.Phase == LotteryPhase.Application
            ? LotterySchedule.ApplicationExplanation
            : LotterySchedule.ResultsExplanation);
        ImGui.TextWrapped($"Starts at: {FormatScheduleTime(period.StartsAtUtc)}");
        ImGui.TextWrapped($"Ends at: {FormatScheduleTime(period.EndsAtUtc)}");
        ImGui.TextWrapped($"Next at: {FormatScheduleTime(period.NextAtUtc)}");
    }

    private string FormatScheduleTime(DateTimeOffset utc)
        => LotterySchedule.FormatTimestamp(utc, configuration.DisplayLotteryTimesInUtc, TimeZoneInfo.Local);

    private string FormatOverviewTime(DateTimeOffset utc)
    {
        var displayTime = configuration.DisplayLotteryTimesInUtc
            ? utc.ToUniversalTime()
            : TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.Local);
        return displayTime.ToString(configuration.DisplayLotteryTimesInUtc
            ? "ddd, MMM d · h:mm tt 'UTC'"
            : "ddd, MMM d · h:mm tt");
    }

    private static string GetPeriodLabel(LotteryPhase phase)
        => phase == LotteryPhase.Application ? "Applications" : "Results";

    private static string GetActivePeriodSummary(LotteryPhase phase)
        => phase == LotteryPhase.Application
            ? "Entries can be placed"
            : "Winning bids can be accepted";

    private void DrawHouses()
    {
        if (!requestedHousingWorlds)
        {
            requestedHousingWorlds = true;
            fetchHousingWorlds();
        }

        if (housingWorlds.Count == 0)
        {
            ImGui.TextDisabled("No cached listings yet. Live plot updates will populate worlds as events arrive.");
            ImGui.TextWrapped($"Housing cache: {housingDirectoryStatus}");
            return;
        }

        var availableWidth = ImGui.GetContentRegionAvail().X;
        var sidebarWidth = Math.Min(GetWorldShortcutWidth(), Math.Max(160f, availableWidth - 260f));
        if (ImGui.BeginChild("##housing-filter-sidebar", new Vector2(sidebarWidth, 0), true))
        {
            if (ImGui.BeginChild("##housing-filter-scroll", new Vector2(0, 0), false))
            {
                DrawWorldFilters();
                DrawDistrictFilters();
                DrawSizeFilters();
                DrawEligibilityFilters();
                DrawPhaseFilters();
                DrawReportedStatusFilters();
                if (PlotWatchUi.Button("Reset Filters", "Restore the default districts, sizes, eligibility, periods and statuses. World selection is kept."))
                    ResetHousingFilters();
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##housing-results", new Vector2(0, 0), false))
        {
            DrawHousingResults();
        }
        ImGui.EndChild();
    }

    private static float GetWorldShortcutWidth()
    {
        var style = ImGui.GetStyle();
        var labels = new[] { "World", "DC", "All", "Clear" };
        var textWidth = labels.Sum(label => ImGui.CalcTextSize(label).X);
        var shortcuts = textWidth + labels.Length * style.FramePadding.X * 2f
            + (labels.Length - 1) * style.ItemSpacing.X
            + style.WindowPadding.X * 2f + 20f;
        // The widest switch label must fit beside its track, plus the scrollbar.
        var switches = PlotWatchUi.SwitchWidth("Not reported / Unrecognized") + style.WindowPadding.X * 2f + 24f * ImGuiHelpers.GlobalScale;
        return Math.Max(shortcuts, switches);
    }

    private void DrawWorldFilters()
    {
        if (!PlotWatchUi.ChevronHeader("Worlds", true, tooltip: "Choose which worlds' plots appear in the table."))
            return;

        if (PlotWatchUi.Button("World", "Select only your home world.", small: true))
        {
            selectedHousingWorldIds.Clear();
            if (homeWorldId is { } home && housingWorlds.Any(world => world.Id == home))
                selectedHousingWorldIds.Add(home);
        }
        ImGui.SameLine();
        if (PlotWatchUi.Button("DC", "Select every world in your home data center.", small: true))
        {
            selectedHousingWorldIds.Clear();
            if (homeWorldId is { } home && housingWorlds.FirstOrDefault(world => world.Id == home) is { } homeWorld)
                selectedHousingWorldIds.UnionWith(housingWorlds.Where(world => world.DataCenterId == homeWorld.DataCenterId).Select(world => world.Id));
        }
        ImGui.SameLine();
        if (PlotWatchUi.Button("All", "Select every world.", small: true))
            selectedHousingWorldIds.UnionWith(housingWorlds.Select(world => world.Id));
        ImGui.SameLine();
        if (PlotWatchUi.Button("Clear", "Deselect every world.", small: true))
            selectedHousingWorldIds.Clear();

        foreach (var group in housingWorlds.GroupBy(world => world.DataCenterName).OrderBy(group => group.Key))
        {
            var groupName = group.Key;
            var worlds = group.OrderBy(world => world.Name).ToArray();
            var checkedCount = worlds.Count(world => selectedHousingWorldIds.Contains(world.Id));
            var isHome = string.Equals(groupName, HomeDataCenterName(), StringComparison.Ordinal);
            if (!PlotWatchUi.ChevronHeader($"{groupName}##dc-{groupName}", isHome, $"{checkedCount}/{worlds.Length}",
                    $"Worlds in the {groupName} data center."))
                continue;

            ImGui.Indent(8f * ImGuiHelpers.GlobalScale);
            foreach (var world in worlds)
            {
                var selected = selectedHousingWorldIds.Contains(world.Id);
                if (PlotWatchUi.Switch($"{world.Name}##world-{world.Id}", ref selected, $"Show plots from {world.Name}."))
                {
                    if (selected) selectedHousingWorldIds.Add(world.Id);
                    else selectedHousingWorldIds.Remove(world.Id);
                }
            }
            ImGui.Unindent(8f * ImGuiHelpers.GlobalScale);
        }
    }

    private string? HomeDataCenterName()
        => homeWorldId is { } home ? housingWorlds.FirstOrDefault(world => world.Id == home)?.DataCenterName : null;

    private void DrawDistrictFilters()
    {
        if (!PlotWatchUi.ChevronHeader("Districts", true, tooltip: "Residential districts to show."))
            return;
        foreach (var (id, name) in HousingDistricts)
        {
            var selected = selectedDistrictIds.Contains(id);
            if (PlotWatchUi.Switch(name, ref selected, $"Show plots in {name}."))
            {
                if (selected) selectedDistrictIds.Add(id);
                else selectedDistrictIds.Remove(id);
            }
        }
    }

    private void DrawSizeFilters()
    {
        if (!PlotWatchUi.ChevronHeader("Size", true, tooltip: "Plot sizes to show."))
            return;
        DrawNullableIntSwitch("Small", 0, selectedSizes);
        DrawNullableIntSwitch("Medium", 1, selectedSizes);
        DrawNullableIntSwitch("Large", 2, selectedSizes);
    }

    private void DrawEligibilityFilters()
    {
        if (!PlotWatchUi.ChevronHeader("Eligibility", true, tooltip: "Who can buy the plot: a Free Company, a person, or either."))
            return;
        DrawEligibilitySwitch("Free Company", PaissaEligibilityFilter.FreeCompany, "Plots only a Free Company can buy.");
        DrawEligibilitySwitch("Personal & FC", PaissaEligibilityFilter.PersonalAndFreeCompany, "Plots that either a person or a Free Company can buy.");
        DrawEligibilitySwitch("Personal", PaissaEligibilityFilter.Personal, "Plots only a person can buy.");
    }

    private void DrawEligibilitySwitch(string label, PaissaEligibilityFilter option, string tip)
    {
        var selected = selectedEligibility.Contains(option);
        if (PlotWatchUi.Switch(label, ref selected, tip))
        {
            if (selected) selectedEligibility.Add(option);
            else selectedEligibility.Remove(option);
        }
    }

    private void DrawPhaseFilters()
    {
        if (!PlotWatchUi.ChevronHeader("Period", true, tooltip: "Which lottery period each plot is calculated to be in."))
            return;
        DrawPhaseSwitch("Entry", PaissaPhaseFilter.Entry, "Plots in the application (entry) period.");
        DrawPhaseSwitch("Results", PaissaPhaseFilter.Results, "Plots in the results period.");
        DrawPhaseSwitch("Unknown / Not applicable", PaissaPhaseFilter.Unknown, "Plots whose purchase system gives no lottery period.");
    }

    private void DrawPhaseSwitch(string label, PaissaPhaseFilter option, string tip)
    {
        var selected = selectedPhases.Contains(option);
        if (PlotWatchUi.Switch(label, ref selected, tip))
        {
            if (selected) selectedPhases.Add(option);
            else selectedPhases.Remove(option);
        }
    }

    private void DrawReportedStatusFilters()
    {
        if (!PlotWatchUi.ChevronHeader("Reported status", true, tooltip: "The status PaissaDB last reported for each plot.")) return;
        foreach (var (label, option, tip) in new[]
        {
            ("Accepting entries", PaissaStatusFilter.AcceptingEntries, "Plots reported as accepting lottery entries."),
            ("Results##reported", PaissaStatusFilter.Results, "Plots reported as in the results period."),
            ("Bidding unavailable", PaissaStatusFilter.Unavailable, "Plots reported as not open for bidding."),
            ("Not reported / Unrecognized", PaissaStatusFilter.Unknown, "Plots with no status report, or one PlotWatch does not recognize."),
        })
        {
            var selected = selectedStatuses.Contains(option);
            if (!PlotWatchUi.Switch(label, ref selected, tip)) continue;
            if (selected) selectedStatuses.Add(option);
            else selectedStatuses.Remove(option);
        }
        PlotWatchUi.Switch("Include outdated reports", ref includeOutdatedReports,
            "Also show plots whose last status report has passed its deadline.");
    }

    private static void DrawNullableIntSwitch(string label, int? value, HashSet<int?> set)
    {
        var selected = set.Contains(value);
        if (PlotWatchUi.Switch(label, ref selected, $"Show {label.ToLowerInvariant()} plots."))
        {
            if (selected) set.Add(value);
            else set.Remove(value);
        }
    }

    private static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        return remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}"
            : $"{remaining.Minutes:00}:{remaining.Seconds:00}";
    }

    private void ResetHousingFilters()
    {
        selectedDistrictIds.Clear();
        selectedDistrictIds.UnionWith(new int?[] { 339, 340, 341, 641, 979 });
        selectedSizes.Clear();
        selectedSizes.UnionWith(new int?[] { 0, 1, 2 });
        selectedEligibility.Clear();
        selectedEligibility.UnionWith(Enum.GetValues<PaissaEligibilityFilter>()
            .Where(option => option != PaissaEligibilityFilter.Unknown));
        selectedPhases.Clear();
        selectedPhases.UnionWith([
            PaissaPhaseFilter.Entry, PaissaPhaseFilter.Results,
            PaissaPhaseFilter.Unknown,
        ]);
        selectedStatuses.Clear();
        selectedStatuses.UnionWith(Enum.GetValues<PaissaStatusFilter>());
        includeOutdatedReports = true;
    }

    private static void AddMasked<T>(HashSet<T> values, int mask) where T : struct, Enum
    {
        var options = Enum.GetValues<T>();
        for (var index = 0; index < options.Length; index++)
            if ((mask & (1 << index)) != 0)
                values.Add(options[index]);
    }

    private void SaveHousingPreferencesIfChanged()
    {
        var worldIds = selectedHousingWorldIds.Order().ToList();
        var districtIds = selectedDistrictIds.Select(id => id ?? -1).Order().ToList();
        var sizeMask = (selectedSizes.Contains(0) ? 1 : 0)
            | (selectedSizes.Contains(1) ? 2 : 0)
            | (selectedSizes.Contains(2) ? 4 : 0)
            | (selectedSizes.Contains(null) ? 8 : 0);
        var eligibilityMask = Mask(selectedEligibility);
        var phaseMask = Mask(selectedPhases);
        var statusMask = Mask(selectedStatuses);
        var changed = !configuration.HousingWorldIds.SequenceEqual(worldIds)
            || !configuration.HousingDistrictIds.SequenceEqual(districtIds)
            || configuration.HousingSizeMask != sizeMask
            || configuration.HousingEligibilityMask != eligibilityMask
            || configuration.HousingPhaseMask != phaseMask
            || configuration.HousingStatusMask != statusMask
            || configuration.HousingIncludeOutdatedReports != includeOutdatedReports;
        if (!changed)
            return;
        configuration.HousingWorldIds = worldIds;
        configuration.HousingDistrictIds = districtIds;
        configuration.HousingSizeMask = sizeMask;
        configuration.HousingEligibilityMask = eligibilityMask;
        configuration.HousingPhaseMask = phaseMask;
        configuration.HousingStatusMask = statusMask;
        configuration.HousingIncludeOutdatedReports = includeOutdatedReports;
        saveConfiguration();
    }

    private static int Mask<T>(IReadOnlySet<T> values) where T : struct, Enum
    {
        var mask = 0;
        var options = Enum.GetValues<T>();
        for (var index = 0; index < options.Length; index++)
            if (values.Contains(options[index]))
                mask |= 1 << index;
        return mask;
    }

    private void DrawHousingResults()
    {
        var selectedWorlds = housingWorlds.Where(world => selectedHousingWorldIds.Contains(world.Id)).ToArray();

        if (housingRequestPending)
        {
            ImGui.SameLine();
            if (PlotWatchUi.Button("Cancel", "Cancel the housing cache request in progress."))
                cancelHousingRequest();
        }

        if (selectedWorlds.Length == 0)
        {
            ImGui.TextDisabled("Select one or more worlds in the sidebar.");
            return;
        }

        var missing = selectedWorlds.Where(world => !housingCache.ContainsKey(world.Id)).ToArray();
        if (missing.Length > 0)
            ImGui.TextWrapped($"Not loaded or unavailable: {string.Join(", ", missing.Select(world => world.Name))}");

        var snapshots = selectedWorlds.Where(world => housingCache.ContainsKey(world.Id))
            .Select(world => housingCache[world.Id]).ToArray();
        if (snapshots.Length == 0)
        {
            ImGui.TextDisabled("No saved listings for selected worlds yet. Waiting for live plot events.");
            return;
        }
        foreach (var failedWorld in selectedWorlds.Where(world => housingWorldStatuses.TryGetValue(world.Id, out var state) && state.Contains("failed", StringComparison.OrdinalIgnoreCase)))
            ImGui.BulletText($"{failedWorld.Name}: {housingWorldStatuses[failedWorld.Id]}");

        DrawHousingTable(snapshots);
    }

    private void DrawHousingTable(IReadOnlyList<PaissaHousingWorldData> snapshots)
    {
        if (lotterySnapshot is not { } schedule)
        {
            ImGui.TextDisabled("Waiting for lottery schedule snapshot...");
            return;
        }
        var asOfUtc = schedule.NowUtc;
        var filters = new PaissaHousingFilters(
            selectedDistrictIds,
            selectedSizes,
            selectedEligibility,
            selectedPhases,
            selectedStatuses,
            includeOutdatedReports);
        var rows = snapshots.SelectMany(snapshot => snapshot.Listings.Select(plot => (Snapshot: snapshot, Plot: plot)))
            .Where(row => PaissaHousingPolicy.Matches(row.Plot, filters, asOfUtc))
            .ToList();

        const ImGuiTableFlags tableFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.Reorderable | ImGuiTableFlags.Hideable |
            ImGuiTableFlags.Sortable | ImGuiTableFlags.ScrollY | ImGuiTableFlags.ScrollX;
        var footerHeight = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y;
        var tableHeight = Math.Max(1f, ImGui.GetContentRegionAvail().Y - footerHeight);
        if (!ImGui.BeginTable("##paissa-housing-listings", 12, tableFlags, new Vector2(0, tableHeight)))
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.DefaultSort, 0, 0);
        ImGui.TableSetupColumn("District", ImGuiTableColumnFlags.None, 0, 1);
        ImGui.TableSetupColumn("Ward", ImGuiTableColumnFlags.None, 0, 2);
        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.None, 0, 3);
        ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.None, 0, 4);
        ImGui.TableSetupColumn("Price", ImGuiTableColumnFlags.None, 0, 5);
        ImGui.TableSetupColumn("Eligibility", ImGuiTableColumnFlags.None, 0, 6);
        ImGui.TableSetupColumn("Period", ImGuiTableColumnFlags.None, 0, 7);
        ImGui.TableSetupColumn("Reported status", ImGuiTableColumnFlags.None, 0, 11);
        ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.None, 0, 8);
        ImGui.TableSetupColumn("Period ends", ImGuiTableColumnFlags.None, 0, 9);
        ImGui.TableSetupColumn("Last observed", ImGuiTableColumnFlags.None, 0, 10);
        PlotWatchUi.HeadersRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        if (sortSpecs.SpecsCount > 0)
        {
            var spec = sortSpecs.Specs[0];
            tableSortColumn = (int)spec.ColumnUserID;
            tableSortAscending = spec.SortDirection == ImGuiSortDirection.Ascending;
            sortSpecs.SpecsDirty = false;
        }

        rows = PaissaHousingSorting.Sort(rows, tableSortColumn, tableSortAscending, asOfUtc);

        foreach (var row in rows)
        {
            var plot = row.Plot;
            var snapshot = row.Snapshot;
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.World.Name);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plot.DistrictName);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plot.WardNumber?.ToString() ?? "Unknown");
            ImGui.TableNextColumn();
            var watchAddress = WatchedPlotPolicy.AddressOf(plot);
            var tracked = watchAddress is not null && watchedPlots.Contains(watchAddress);
            ImGui.TextUnformatted((plot.PlotNumber?.ToString() ?? "Unknown") + (tracked ? " *" : ""));
            var plotHovered = ImGui.IsItemHovered();
            if (BeginPlotContextPopup($"travel-{plot.WorldId}-{plot.DistrictId}-{plot.WardNumber}-{plot.PlotNumber}"))
            {
                DrawTravelAction(new PlotDestination(snapshot.World.Id, snapshot.World.Name,
                    plot.DistrictId, plot.WardNumber, plot.PlotNumber));
                ImGui.Separator();
                DrawWatchAction(snapshot, plot, asOfUtc);
                ImGui.EndPopup();
            }
            else if (plotHovered)
                PlotWatchTooltips.Show(tracked ? "* = tracked on the shared Dashboard. Right-click to travel or untrack." : "Right-click to travel or track on the shared Dashboard. A * marks tracked plots.");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(FormatHousingSize(plot.Size));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plot.Price?.ToString("N0") ?? "Unknown");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(PaissaHousingPolicy.DescribeEligibility(plot.PurchaseSystem));
            ImGui.TableNextColumn();
            var phase = PaissaHousingPolicy.GetPhaseLabel(plot, asOfUtc);
            var displayedDeadline = PaissaHousingPolicy.GetDisplayedPhaseDeadline(plot, asOfUtc);
            var freshness = PaissaHousingPolicy.GetSourceFreshness(plot, asOfUtc);
            ImGui.TextUnformatted(freshness switch
            {
                PaissaSourceFreshness.Stale => $"{phase} · Stale",
                PaissaSourceFreshness.Unknown => $"{phase} · Unknown freshness",
                _ => phase,
            });
            if (ImGui.IsItemHovered())
            {
                PlotWatchTooltips.Show(PaissaHousingPolicy.GetPhaseExplanation(plot, asOfUtc),
                    $"Raw PaissaDB deadline: {FormatDeadline(PaissaApiParser.UnixSecondsToUtc(plot.LottoPhaseUntil))}",
                    $"Global period ends: {FormatDeadline(displayedDeadline)}",
                    $"Source freshness: {freshness}");
            }
            ImGui.TableNextColumn();
            PlotWatchUi.InlinePill(PaissaHousingPolicy.GetReportedStatusLabel(plot.LottoPhase, plot.LottoPhaseUntil, asOfUtc),
                StatusColor(plot.LottoPhase, PaissaHousingPolicy.GetReportedStatusTiming(plot.LottoPhase, plot.LottoPhaseUntil, asOfUtc) == PaissaReportTiming.Outdated));
            if (ImGui.IsItemHovered())
            {
                var lines = new List<string> { PaissaHousingPolicy.GetReportedStatusExplanation(plot.LottoPhase, plot.LottoPhaseUntil, asOfUtc) };
                if (PaissaHousingPolicy.GetReportedStatusTiming(plot.LottoPhase, plot.LottoPhaseUntil, asOfUtc) == PaissaReportTiming.Outdated)
                    lines.Add("Status updates when PaissaDB sends a live plot event.");
                lines.Add($"Raw API phase: {plot.LottoPhase?.ToString() ?? "Not reported"}");
                lines.Add($"Raw status deadline: {FormatDeadline(PaissaApiParser.UnixSecondsToUtc(plot.LottoPhaseUntil))}");
                lines.Add($"Raw deadline Unix seconds: {plot.LottoPhaseUntil?.ToString() ?? "Not reported"}");
                lines.Add($"Source observed: {FormatUnixSourceTime(plot.LastUpdatedTime)}");
                lines.Add($"Downloaded: {FormatTimestampForDisplay(snapshot.DownloadedAtUtc, includeSeconds: true)}");
                PlotWatchTooltips.Show(lines.ToArray());
            }
            ImGui.TableNextColumn(); ImGui.TextUnformatted(plot.LottoEntries?.ToString() ?? "Not reported");
            if (ImGui.IsItemHovered())
                PlotWatchTooltips.Show(plot.LottoEntries is null
                    ? "PaissaDB has not reported an entrant count. A ward sweep does not necessarily update lottery details."
                    : "PaissaDB-reported entrants. Counts may belong to an earlier period. A ward sweep does not necessarily update lottery details.");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(FormatDeadline(displayedDeadline));
            if (ImGui.IsItemHovered())
            {
                PlotWatchTooltips.Show(PaissaHousingPolicy.GetClosureCountdown(plot, asOfUtc),
                    "Calculated global period end, not a verified bidding deadline for this plot. See Reported status.");
            }
            ImGui.TableNextColumn(); ImGui.TextUnformatted(FormatUnixSourceTime(plot.LastUpdatedTime));
            if (ImGui.IsItemHovered())
            {
                var lines = new List<string>
                {
                    $"{snapshot.World.Name} / {plot.DistrictName}",
                    $"IDs: world={plot.WorldId?.ToString() ?? "Unknown"}, district={plot.DistrictId?.ToString() ?? "Unknown"}",
                    $"API address: ward={plot.ApiWardNumber?.ToString() ?? "Unknown"}, plot={plot.ApiPlotNumber?.ToString() ?? "Unknown"}",
                    $"Raw purchase flags: {plot.PurchaseSystem?.ToString() ?? "Unknown"}; raw phase: {plot.LottoPhase?.ToString() ?? "Unknown"}",
                    $"First seen: {FormatUnixSourceTime(plot.FirstSeenTime)}",
                    "PaissaDB lists plots reported for sale; continued vacancy is not guaranteed. Last observed can reflect a ward sweep without refreshed lottery details. Download time is separate.",
                    $"Downloaded: {FormatTimestampForDisplay(snapshot.DownloadedAtUtc, includeSeconds: true)}",
                };
                if (snapshot.Warnings.Count > 0)
                    lines.Add($"World response has {snapshot.Warnings.Count} schema warning(s).");
                PlotWatchTooltips.Show(lines.ToArray());
            }
        }

        ImGui.EndTable();
        var worldLabel = selectedHousingWorldIds.Count == 1 ? "world" : "worlds";
        var summary = $"{rows.Count} plots · {selectedHousingWorldIds.Count} {worldLabel}";
        PlotWatchUi.PillAtRight(summary, PlotWatchTheme.Current.Gold, "Plots matching the filters, across the selected worlds.");
    }

    private static Vector4 StatusColor(int? phase, bool outdated)
    {
        var theme = PlotWatchTheme.Current;
        return outdated ? theme.Warn : phase switch
        {
            1 => theme.Good,
            2 => theme.Accent,
            3 => theme.Warn,
            _ => theme.Dim,
        };
    }

    private static string FormatHousingSize(int? size) => size switch
    {
        0 => "Small",
        1 => "Medium",
        2 => "Large",
        null => "Unknown",
        _ => $"Unknown ({size})",
    };

    private string FormatDeadline(DateTimeOffset? deadline)
        => deadline is { } timestamp ? FormatTimestampForDisplay(timestamp) : "Unknown";

    private string FormatUnixSourceTime(double? timestamp)
        => PaissaApiParser.UnixSecondsToUtc(timestamp) is { } utc
            ? FormatTimestampForDisplay(utc)
            : "Unknown";

    private string FormatTimestampForDisplay(DateTimeOffset utc, bool includeSeconds = false)
    {
        if (configuration.DisplayLotteryTimesInUtc)
            return utc.ToUniversalTime().ToString(includeSeconds ? "MMM d HH:mm:ss 'UTC'" : "MMM d HH:mm 'UTC'");

        return TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.Local)
            .ToString(includeSeconds ? "MMM d HH:mm:ss" : "MMM d HH:mm");
    }

    private void DrawSettings()
    {
        PlotWatchUi.BeginCard("preferences", "Preferences");

        ImGui.TextUnformatted("Default opening tab");
        var currentTab = configuration.DefaultTab;
        var currentName = ((PlotWatchTab)currentTab).ToString();
        ImGui.SetNextItemWidth(PlotWatchUi.ControlWidth);
        PlotWatchUi.PushComboRound();
        var tabOpen = ImGui.BeginCombo("##default-tab", currentName);
        PlotWatchUi.PopComboRound();
        if (tabOpen)
        {
            foreach (var tab in Enum.GetValues<PlotWatchTab>())
            {
                if (tab is PlotWatchTab.Sweeps or PlotWatchTab.Alerts)
                    continue;
                var selected = currentTab == (int)tab;
                if (ImGui.Selectable(tab.ToString(), selected))
                {
                    configuration.DefaultTab = (int)tab;
                    saveConfiguration();
                }

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }
        PlotWatchUi.Tip("The tab PlotWatch shows when it opens.");

        ImGui.TextUnformatted("Theme");
        var themeIndex = Math.Max(0, Array.IndexOf(PlotWatchTheme.All, PlotWatchTheme.Get(configuration.ThemeId)));
        if (PlotWatchUi.Segmented("theme", PlotWatchTheme.All.Select(theme => theme.Short).ToArray(), ref themeIndex,
                PlotWatchTheme.All.Select(theme => theme.Id == PlotWatchTheme.DalamudId
                    ? "Dalamud: use your current Dalamud colours."
                    : $"{theme.Label}: colours taken from the PlotWatch icon.").ToArray(), fitWidth: true))
        {
            configuration.ThemeId = PlotWatchTheme.All[themeIndex].Id;
            saveConfiguration();
        }

        var textScale = configuration.TextScalePercent;
        if (PlotWatchUi.SliderValue("Text scale", ref textScale, 75f, 150f, PlotWatchUi.ControlWidth, "{0:0}%",
                "Scale the text in the PlotWatch windows."))
        {
            configuration.TextScalePercent = textScale;
            saveConfiguration();
        }

        var displayUtc = configuration.DisplayLotteryTimesInUtc;
        if (PlotWatchUi.Switch("Display times in UTC", ref displayUtc, "Show lottery and bid times in UTC instead of your local time zone."))
        {
            configuration.DisplayLotteryTimesInUtc = displayUtc;
            saveConfiguration();
        }
        PlotWatchUi.EndCard();

        PlotWatchUi.BeginCard("notifications", "Notifications");
        var chat = configuration.ChatNotificationsEnabled;
        if (PlotWatchUi.Switch("Enable chat notifications", ref chat, "Print lottery notifications to the chat window."))
        {
            configuration.ChatNotificationsEnabled = chat;
            saveConfiguration();
        }

        var toast = configuration.ToastNotificationsEnabled;
        if (PlotWatchUi.Switch("Enable toast notifications", ref toast, "Show lottery notifications as on-screen toasts."))
        {
            configuration.ToastNotificationsEnabled = toast;
            saveConfiguration();
        }

        var sound = configuration.SoundNotificationsEnabled;
        if (PlotWatchUi.Switch("Enable notification sound (off by default)", ref sound, "Play a sound with lottery notifications."))
        {
            configuration.SoundNotificationsEnabled = sound;
            saveConfiguration();
        }
        PlotWatchUi.EndCard();

        DrawDependencies();

        PlotWatchUi.BeginCard("bid-capture", "Bid capture");
        var autoRecordBids = configuration.AutomaticallyRecordBids;
        if (PlotWatchUi.Switch("Automatically record successful bids (off by default)", ref autoRecordBids,
                "Records bids you place manually from complete localized system messages, and updates matching outcomes from complete result dialogs.\n" +
                "Never places bids, claims plots, or collects refunds. Independent of diagnostics; no native success hook or Timers required.\n" +
                "Unverified entry type stays Unknown. Cached price and size are API reports, not proof of deposit paid.\n" +
                "Failed captures appear in My Bids."))
        {
            configuration.AutomaticallyRecordBids = autoRecordBids;
            saveConfiguration();
        }
        PlotWatchUi.Wrapped("Records bids you place yourself. Never places bids, claims plots, or collects refunds.", PlotWatchTheme.Current.Dim);
        PlotWatchUi.EndCard();

        DrawBidStorageStatus();
        DrawCharacterManagement();
        DrawDiagnostics();
    }

    private void DrawDiagnostics()
    {
        PlotWatchUi.BeginCard("diagnostics", "Diagnostics");
        PlotWatchUi.Wrapped("Open the separate diagnostics window for plugin status, dependency checks, and session results.");
        if (PlotWatchUi.Button("Open diagnostics", "Open the read-only PlotWatch diagnostics window."))
            openDebugWindow();

        ImGui.TextUnformatted($"Configuration state: {diagnostics.ConfigurationStatus}");
        PlotWatchUi.Wrapped($"Bid capture: {bidTracker.CaptureStatus}");

        if (diagnostics.ConfigurationStatus.StartsWith("Load failed", StringComparison.Ordinal))
        {
            ImGui.Separator();
            PlotWatchUi.Wrapped("Saved configuration could not be loaded. Changes will not overwrite it until you explicitly reset to defaults.");
            if (PlotWatchUi.DangerButton("Reset configuration to defaults", tooltip: "Replace the saved configuration with defaults. Asks for confirmation first."))
            {
                resetConfirmation.Request();
                ImGui.OpenPopup("Confirm configuration reset");
            }

            DrawResetConfirmation();
        }
        PlotWatchUi.EndCard();
    }

    private void DrawResetConfirmation()
    {
        if (!ImGui.BeginPopupModal("Confirm configuration reset", ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.TextWrapped("This replaces the saved PlotWatch configuration with defaults. This cannot be undone.");
        ImGui.Spacing();
        if (PlotWatchUi.DangerButton("Reset and save", tooltip: "Replace the saved configuration with defaults now."))
        {
            var result = resetConfirmation.Confirm();
            if (result.Succeeded)
                ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (PlotWatchUi.Button("Cancel", "Keep the saved configuration untouched."))
        {
            resetConfirmation.Cancel();
            ImGui.CloseCurrentPopup();
        }

        if (resetConfirmation.LastError is { } error)
        {
            ImGui.Spacing();
            ImGui.TextWrapped($"Reset failed: {error}");
        }

        ImGui.EndPopup();
    }
}
