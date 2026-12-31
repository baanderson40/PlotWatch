using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using PlotWatch.Data;
using PlotWatch.Lottery;
using PlotWatch.Paissa;
using PlotWatch.Travel;

namespace PlotWatch.Windows;

public sealed partial class MainWindow
{
    private bool bidsCurrentCharacterOnly = true;
    private int bidView;
    private bool bidNewestFirst = true;
    private BidRecord? editingBid;
    private bool openBidEditor;
    private string editorWorldName = "";
    private int editorWorldId;
    private int editorDistrict;
    private int editorWard = 1;
    private int editorPlot = 1;
    private int editorSize;
    private int editorPurchase;
    private int editorOutcome;
    private int editorTicket;
    private ulong editorCharacter;
    private string editorEntry = "";
    private string editorCycle = "";
    private string editorResults = "";
    private string editorClaim = "";
    private bool editorAllowDuplicate;
    private string? editorError;
    private Guid? deleteBidId;
    private Guid? editingRecoveryId;
    private bool recoveryAcknowledged;
    private ulong? removeCharacterId;
    private bool removeAndExclude;

    private string CharacterLabel(ulong id)
    {
        var character = bidTracker.Data.Characters.FirstOrDefault(item => item.ContentId == id);
        return character is null ? "Unknown character" : $"{character.Name} @ {character.HomeWorldName}";
    }

    private string BidDate(BidTimestamp? timestamp)
        => timestamp is null ? "Unknown" : FormatTimestampForDisplay(timestamp.Value);

    private void DrawBidStorageStatus()
    {
        if (bidTracker.Error is { } error) ImGui.TextWrapped(error);
        if (!bidTracker.IsReadOnly) return;
        ImGui.TextWrapped("Bid records are read-only. Settings and the housing cache are separate files.");
        if (bidTracker.CanRestoreBackup && PlotWatchUi.Button("Restore bid backup...", "Choose to restore the readable backup of your bid records."))
            ImGui.OpenPopup("Restore bid backup");
        if (ImGui.BeginPopupModal("Restore bid backup", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextWrapped("Restore the displayed backup? The unreadable original will be preserved in a separate file.");
            if (bidTracker.Error is { } recoveryError) ImGui.TextWrapped(recoveryError);
            if (PlotWatchUi.Button("Restore backup", "Restore the backup. The unreadable original is kept in a separate file.") && bidTracker.RestoreBackup()) ImGui.CloseCurrentPopup();
            ImGui.SameLine();
            if (PlotWatchUi.Button("Cancel", "Close without restoring.")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawBids()
    {
        DrawBidStorageStatus();
        if (bidTracker.PendingCaptures.Count > 0)
        {
            ImGui.TextWrapped("Unsaved captures — retained only until plugin unload. Retry after resolving storage/conflicts, or record manually before dismissing.");
            foreach (var pending in bidTracker.PendingCaptures.ToArray())
            {
                var captured = pending.Bid;
                ImGui.PushID(captured.Id.ToString());
                ImGui.TextUnformatted($"{pending.Character.Name} / {captured.WorldName} / {DistrictLabel(captured.DistrictId)} W{captured.Ward} P{captured.Plot} / ticket {captured.TicketNumber} / cycle {captured.CycleId}");
                if (PlotWatchUi.Button("Retry save", "Try saving this capture again.", small: true)) bidTracker.RetryCapture(captured.Id);
                ImGui.SameLine();
                if (PlotWatchUi.DangerButton("Dismiss pending...", small: true, tooltip: "Throw this unsaved capture away. Asks for confirmation.")) ImGui.OpenPopup("dismiss-capture");
                if (ImGui.BeginPopup("dismiss-capture"))
                {
                    ImGui.TextWrapped("Discard this unsaved capture? Record it manually first if needed.");
                    if (PlotWatchUi.DangerButton("Discard capture", tooltip: "Permanently discard this unsaved capture.")) { bidTracker.DismissCapture(captured.Id); ImGui.CloseCurrentPopup(); }
                    ImGui.EndPopup();
                }
                ImGui.PopID();
            }
        }
        if (bidTracker.PendingResultRecoveries.Count > 0)
        {
            ImGui.Separator();
            ImGui.TextWrapped("Result recovery candidates — session only; nothing saved yet. Check address, outcome, and cycle before saving.");
            foreach (var recovery in bidTracker.PendingResultRecoveries.ToArray())
            {
                var candidate = recovery.Bid;
                ImGui.PushID(recovery.Id.ToString());
                ImGui.TextWrapped($"{recovery.Character.Name} / {candidate.WorldName} / {DistrictLabel(candidate.DistrictId)} W{candidate.Ward} P{candidate.Plot} / {candidate.Outcome} / ticket {candidate.TicketNumber?.ToString() ?? "Unknown"} / cycle {candidate.CycleId?.ToString() ?? "Unknown"}. {recovery.Reason}");
                if (PlotWatchUi.Button("Review candidate", "Open the bid editor with this recovered result to check and save.", small: true)) StartRecoveryEditor(recovery);
                ImGui.SameLine();
                if (PlotWatchUi.DangerButton("Dismiss", small: true, tooltip: "Discard this recovery candidate. Nothing is saved.")) bidTracker.DismissResultRecovery(recovery.Id);
                ImGui.PopID();
            }
        }
        PlotWatchUi.Switch("Current character only", ref bidsCurrentCharacterOnly, "Show only bids recorded for the character you are logged in as.");
        ImGui.SameLine();
        PlotWatchUi.Segmented("bid-view", new[] { "All", "Active", "History" }, ref bidView,
            new[] { "Show every record.", "Show bids that are still pending or unclaimed.", "Show finished bids." });
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("View");
        ImGui.SameLine();
        PlotWatchUi.Switch("Newest cycle first", ref bidNewestFirst, "Sort the newest lottery cycle to the top.");
        var cannotAdd = bidTracker.IsReadOnly || bidTracker.Data.Characters.Count == 0;
        ImGui.BeginDisabled(cannotAdd);
        var addBid = ImGui.Button("Add bid");
        ImGui.EndDisabled();
        PlotWatchUi.Tip("Record a bid by hand. Records can also be captured automatically (Settings). Outcomes change only from explicit edits or complete matching result dialogs.", bidTracker.IsReadOnly ? "Bid records are read-only until storage is recovered." : cannotAdd ? "No character has been discovered yet. Log in first." : null);
        if (addBid) StartBidEditor(null);
        if (bidTracker.Data.Characters.Count == 0)
            ImGui.TextWrapped("Log in to discover a character, or re-enable an excluded character in Settings.");

        var bids = bidTracker.Data.Bids.Where(bid =>
            (!bidsCurrentCharacterOnly || bid.CharacterContentId == bidTracker.CurrentCharacterId) &&
            (bidView == 0 || BidPolicy.IsActive(bid) == (bidView == 1)));
        var ordered = bidNewestFirst
            ? bids.OrderBy(bid => bid.CycleId is null).ThenByDescending(bid => bid.CycleId)
            : bids.OrderBy(bid => bid.CycleId is null).ThenBy(bid => bid.CycleId);
        var tableHeight = Math.Max(1, ImGui.GetContentRegionAvail().Y);
        if (ImGui.BeginTable("##bid-records", 8, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable,
                new Vector2(0, tableHeight)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            foreach (var column in new[] { "Character", "Address", "Ticket", "Entries", "Outcome", "Results", "Claim deadline", "Actions" })
                ImGui.TableSetupColumn(column);
            PlotWatchUi.HeadersRow();
            foreach (var bid in ordered.ThenBy(bid => bid.WorldName).ThenBy(bid => bid.DistrictId).ThenBy(bid => bid.Ward).ThenBy(bid => bid.Plot).ThenBy(bid => bid.Id).ToArray())
            {
                ImGui.PushID(bid.Id.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); PlotWatchUi.TruncatedText(CharacterLabel(bid.CharacterContentId));
                ImGui.TableNextColumn();
                var addressText = $"{bid.WorldName} / {DistrictLabel(bid.DistrictId)} / W{bid.Ward} P{bid.Plot}";
                var addressCut = PlotWatchUi.TruncatedText(addressText, hoverFullText: false);
                var addressHovered = ImGui.IsItemHovered();
                if (BeginPlotContextPopup("bid-travel"))
                {
                    DrawTravelAction(new PlotDestination(bid.WorldId, bid.WorldName, bid.DistrictId, bid.Ward, bid.Plot));
                    ImGui.EndPopup();
                }
                else if (addressHovered)
                    PlotWatchTooltips.Show((addressCut ? addressText + "\n" : "") + $"Size: {FormatHousingSize(bid.Size)} ({(bid.SizeFromCache ? "PaissaDB cache" : "manual/unknown")})\nCached price: {bid.Price?.ToString("N0") ?? "Unknown"} (not verified deposit)\nEntered: {BidDate(bid.EnteredAt)}\nCycle: {bid.CycleId?.ToString() ?? "Unknown"}" +
                        (bid.MessageEvidence is { } evidence ? $"\nSuccessful-entry message received: {FormatTimestampForDisplay(evidence.ObservedAtUtc)}\nEntry time uses message receipt time as an estimate.\n{evidence.Language}; {evidence.TimeZoneId}; date parameter={evidence.DateFormat}\nMatched localized template shape, not native message identity.\nPurchase type unverified unless recorded manually." : "") +
                        (bid.ResultEvidence is { } result ? $"\nResult dialog row: Addon/{result.TemplateRow}; observed: {FormatTimestampForDisplay(result.ObservedAtUtc)}\nWinning number: {bid.WinningNumber?.ToString() ?? "not displayed"}\n{result.Language}; complete localized dialog match." : "") +
                        (bid.CacheEvidence is { } cache ? $"\nAPI cache downloaded: {FormatTimestampForDisplay(cache.FetchedAtUtc)}\nAPI report timestamp (Unix): {cache.ReportUpdatedAtUnix?.ToString(CultureInfo.InvariantCulture) ?? "Unknown"}" : ""));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(bid.TicketNumber?.ToString() ?? "Unknown");
                ImGui.TableNextColumn();
                var entryCount = BidEntryCountResolver.Resolve(bid, housingCache.GetValueOrDefault(bid.WorldId));
                ImGui.TextUnformatted(entryCount?.Count.ToString(CultureInfo.InvariantCulture) ?? "—");
                if (entryCount is { } entries && ImGui.IsItemHovered())
                    PlotWatchTooltips.Show($"PaissaDB reported {entries.Count} entries at {FormatTimestampForDisplay(entries.ReportedAtUtc)}. Count shown only when report timestamp matches this bid's lottery cycle.");
                ImGui.TableNextColumn(); PlotWatchUi.InlinePill(bid.Outcome.ToString(), OutcomeColor(bid.Outcome), OutcomeTip(bid.Outcome));
                var dates = BidPolicy.GetDates(bid);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(BidDate(dates.Results));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(BidDate(dates.Claim));
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(bidTracker.IsReadOnly);
                if (PlotWatchUi.Button("Edit", bidTracker.IsReadOnly ? "Bid records are read-only until storage is recovered." : "Edit this bid record.", small: true)) StartBidEditor(bid);
                ImGui.SameLine();
                if (PlotWatchUi.DangerButton("Delete", small: true, tooltip: bidTracker.IsReadOnly ? "Bid records are read-only until storage is recovered." : "Delete this bid record. Asks for confirmation.")) deleteBidId = bid.Id;
                ImGui.EndDisabled();
                if (PlotWatchUi.Button("Travel...", "Travel to this plot with Lifestream.", small: true)) ImGui.OpenPopup("bid-action-travel");
                if (ImGui.BeginPopup("bid-action-travel"))
                {
                    DrawTravelAction(new PlotDestination(bid.WorldId, bid.WorldName, bid.DistrictId, bid.Ward, bid.Plot));
                    ImGui.EndPopup();
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        DrawBidEditor();
        DrawBidDeleteConfirmation();
    }

    private static Vector4 OutcomeColor(BidOutcome outcome)
    {
        var theme = PlotWatchTheme.Current;
        return outcome switch
        {
            BidOutcome.Pending => theme.Accent,
            BidOutcome.Won => theme.Good,
            BidOutcome.Lost => theme.Bad,
            _ => theme.Gold,
        };
    }

    private static string OutcomeTip(BidOutcome outcome) => outcome switch
    {
        BidOutcome.Pending => "Waiting for the lottery result.",
        BidOutcome.Won => "Won the lottery. Claim the plot before the deadline.",
        BidOutcome.Lost => "Did not win this lottery.",
        _ => "Plot claimed.",
    };

    private static string DistrictLabel(int id) => HousingDistricts.FirstOrDefault(item => item.Id == id).Name ?? "Unknown";
    private static string EditDate(BidTimestamp? timestamp) => timestamp?.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    private void StartBidEditor(BidRecord? bid)
    {
        editingRecoveryId = null;
        recoveryAcknowledged = false;
        editingBid = bid ?? new BidRecord { Id = Guid.NewGuid() };
        var character = bidTracker.Data.Characters.FirstOrDefault(item => item.ContentId == (bid?.CharacterContentId ?? bidTracker.CurrentCharacterId))
            ?? bidTracker.Data.Characters.FirstOrDefault();
        editorCharacter = character?.ContentId ?? 0;
        editorWorldId = bid?.WorldId ?? character?.HomeWorldId ?? 0;
        editorWorldName = bid?.WorldName ?? character?.HomeWorldName ?? "";
        editorDistrict = Math.Max(0, Array.FindIndex(HousingDistricts, item => item.Id == bid?.DistrictId));
        editorWard = bid?.Ward ?? 1;
        editorPlot = bid?.Plot ?? 1;
        editorSize = bid?.Size is { } size ? size + 1 : 0;
        editorPurchase = (int)(bid?.PurchaseType ?? BidPurchaseType.Personal);
        editorOutcome = (int)(bid?.Outcome ?? BidOutcome.Pending);
        editorTicket = bid?.TicketNumber ?? 0;
        editorEntry = EditDate(bid?.EnteredAt);
        var cycle = bid is null ? lotterySnapshot?.CycleId : bid.CycleId;
        editorCycle = cycle is { } cycleId
            ? LotterySchedule.ApplicationAnchorUtc.AddTicks(checked(cycleId * LotterySchedule.CycleLength.Ticks)).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "";
        editorResults = EditDate(bid?.ResultsAt);
        editorClaim = EditDate(bid?.ClaimDeadline);
        editorAllowDuplicate = false;
        editorError = null;
        openBidEditor = true;
    }

    private void StartRecoveryEditor(PendingBidRecovery recovery)
    {
        StartBidEditor(recovery.Bid);
        editingRecoveryId = recovery.Id;
        editorCharacter = recovery.Character.ContentId;
        recoveryAcknowledged = false;
        openBidEditor = true;
    }

    private void DrawBidEditor()
    {
        if (openBidEditor) { ImGui.OpenPopup("Bid editor"); openBidEditor = false; }
        if (!ImGui.BeginPopupModal("Bid editor", ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.TextWrapped("Dates: UTC, yyyy-MM-dd HH:mm. Blank means unknown. Cycle reference selects a lottery cycle, not an observed entry time.");
        PlotWatchUi.PushComboRound();
        var characterOpen = ImGui.BeginCombo("Character", CharacterLabel(editorCharacter));
        PlotWatchUi.PopComboRound();
        if (characterOpen)
        {
            foreach (var character in bidTracker.Data.Characters)
                if (ImGui.Selectable($"{character.Name} @ {character.HomeWorldName}", editorCharacter == character.ContentId))
                    editorCharacter = character.ContentId;
            ImGui.EndCombo();
        }
        PlotWatchUi.Tip("The character this bid belongs to.");
        var hasWorlds = housingWorlds.Count > 0;
        ImGui.BeginDisabled(!hasWorlds);
        PlotWatchUi.PushComboRound();
        var worldOpen = ImGui.BeginCombo("World directory", editorWorldName);
        PlotWatchUi.PopComboRound();
        if (worldOpen)
        {
            foreach (var world in housingWorlds.OrderBy(item => item.Name))
                if (ImGui.Selectable(world.Name, editorWorldId == world.Id))
                { editorWorldId = world.Id; editorWorldName = world.Name; }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        PlotWatchUi.Tip("Pick the world from PaissaDB's list; this fills the world ID and name.", hasWorlds ? null : "The world list has not loaded yet. Enter the world ID and name by hand.");
        PlotWatchUi.NumberField("World ID (manual/offline)", ref editorWorldId, 0, 99999, tooltip: "The numeric world ID. Use the directory above when it is available.");
        ImGui.InputText("World name", ref editorWorldName, 100);
        PlotWatchUi.Tip("The world's name, as shown in game.");
        PlotWatchUi.PushComboRound();
        ImGui.Combo("District", ref editorDistrict, HousingDistricts.Select(item => item.Name).ToArray(), HousingDistricts.Length);
        PlotWatchUi.PopComboRound();
        PlotWatchUi.Tip("The residential district of the plot.");
        PlotWatchUi.NumberField("Ward (1–30)", ref editorWard, 1, 30, tooltip: "The ward number, 1 to 30.");
        PlotWatchUi.NumberField("Plot (1–60)", ref editorPlot, 1, 60, tooltip: "The plot number, 1 to 60.");
        PlotWatchUi.Segmented("editor-size", new[] { "Unknown", "Small", "Medium", "Large" }, ref editorSize,
            new[] { "Plot size not known.", "Small house plot.", "Medium house plot.", "Large house plot." });
        ImGui.SameLine(0f, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Size");
        PlotWatchUi.Segmented("editor-purchase", new[] { "Personal", "FC", "Unknown" }, ref editorPurchase,
            new[] { "Entered as a personal purchase.", "Entered as a Free Company purchase.", "Purchase type not known." });
        ImGui.SameLine(0f, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Purchase type");
        PlotWatchUi.NumberField("Ticket (0 = unknown)", ref editorTicket, 0, int.MaxValue, tooltip: "Your lottery ticket number. 0 means unknown.");
        ImGui.InputText("Entered at (UTC, optional)", ref editorEntry, 40);
        PlotWatchUi.Tip("When you entered, as UTC yyyy-MM-dd HH:mm. Blank means unknown.");
        ImGui.InputText("Cycle reference (UTC, optional)", ref editorCycle, 40);
        PlotWatchUi.Tip("Any UTC time inside the lottery cycle, to pick which cycle this bid belongs to. Not an entry time.");
        ImGui.InputText("Results start (UTC override)", ref editorResults, 40);
        PlotWatchUi.Tip("Override for when results start. Blank uses the calculated cycle estimate.");
        ImGui.InputText("Claim deadline (UTC override)", ref editorClaim, 40);
        PlotWatchUi.Tip("Override for the claim deadline. Blank uses the calculated cycle estimate.");
        ImGui.TextWrapped("Blank deadline overrides use calculated cycle estimates when a cycle is known. Game-observed fields take precedence over manual edits.");
        if (editingRecoveryId is not null)
        {
            ImGui.TextWrapped("Recovery evidence is not proof of ticket, entry time, or purchase type. Confirm details before saving.");
            if (string.IsNullOrWhiteSpace(editorCycle))
                PlotWatchUi.Switch("I reviewed evidence; cycle remains unknown", ref recoveryAcknowledged, "Confirm you checked the recovered details before saving.");
            else
                PlotWatchUi.Switch("I reviewed evidence and selected a cycle", ref recoveryAcknowledged, "Confirm you checked the recovered details before saving.");
        }
        PlotWatchUi.Segmented("editor-outcome", Enum.GetNames<BidOutcome>(), ref editorOutcome,
            new[] { OutcomeTip(BidOutcome.Pending), OutcomeTip(BidOutcome.Won), OutcomeTip(BidOutcome.Lost), OutcomeTip(BidOutcome.Claimed) });
        ImGui.SameLine(0f, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Outcome");
        PlotWatchUi.Switch("Save duplicate deliberately", ref editorAllowDuplicate, "Allow saving a record that matches an existing bid.");
        if (editorError is { } error) ImGui.TextWrapped(error);
        var cannotSave = bidTracker.IsReadOnly || (editingRecoveryId is not null && !recoveryAcknowledged);
        ImGui.BeginDisabled(cannotSave);
        var saveBid = ImGui.Button("Save bid");
        ImGui.EndDisabled();
        PlotWatchUi.Tip("Save this bid record.", bidTracker.IsReadOnly ? "Bid records are read-only until storage is recovered." : cannotSave ? "Tick the review switch above to confirm the recovered details first." : null);
        if (saveBid)
        {
            if (TryBuildBid(out var bid) && bidTracker.SaveBid(bid!, editorAllowDuplicate))
                ImGui.CloseCurrentPopup();
            else if (editorError is null) editorError = bidTracker.Error;
        }
        ImGui.SameLine();
        if (PlotWatchUi.Button("Cancel", "Close the editor without saving.")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private bool TryBuildBid(out BidRecord? bid)
    {
        bid = null;
        editorError = null;
        if (!ParseBidDate(editorEntry, out var entry) || !ParseBidDate(editorCycle, out var cycleReference) ||
            !ParseBidDate(editorResults, out var results) || !ParseBidDate(editorClaim, out var claim))
        {
            editorError = "Dates must use UTC yyyy-MM-dd HH:mm, or be blank.";
            return bidTracker.RejectBidEntry(editorError);
        }
        if (editorTicket < 0)
        {
            editorError = "Ticket must be positive, or 0 for unknown.";
            return bidTracker.RejectBidEntry(editorError);
        }
        bid = editingBid! with
        {
            CharacterContentId = editorCharacter, WorldId = editorWorldId, WorldName = editorWorldName.Trim(),
            DistrictId = HousingDistricts[editorDistrict].Id!.Value, Ward = editorWard, Plot = editorPlot,
            Size = editorSize == 0 ? null : editorSize - 1, PurchaseType = (BidPurchaseType)editorPurchase,
            SizeFromCache = editingBid!.SizeFromCache && editingBid.Size == (editorSize == 0 ? null : editorSize - 1),
            TicketNumber = editorTicket == 0 ? null : editorTicket, Outcome = (BidOutcome)editorOutcome,
            TicketSource = editingBid.TicketNumber == (editorTicket == 0 ? null : editorTicket) ? editingBid.TicketSource : BidFieldSource.Manual,
            OutcomeSource = BidFieldSource.Manual,
            DetailsSource = BidFieldSource.Manual,
            CycleId = (cycleReference ?? entry) is { } reference ? LotterySchedule.GetSnapshot(reference.Value).CycleId : null,
            EnteredAt = entry, ResultsAt = results, ClaimDeadline = claim,
        };
        return true;
    }

    private static bool ParseBidDate(string text, out BidTimestamp? timestamp)
    {
        timestamp = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateTimeOffset.TryParseExact(text.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value)) return false;
        timestamp = new(value, BidFieldSource.Manual);
        return true;
    }

    private void DrawBidDeleteConfirmation()
    {
        if (deleteBidId is not null && !ImGui.IsPopupOpen("Delete bid record"))
            ImGui.OpenPopup("Delete bid record");
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        if (!ImGui.BeginPopupModal("Delete bid record", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings)) return;
        ImGui.TextWrapped("Permanently delete this bid record? This cannot be undone from the UI.");
        if (PlotWatchUi.DangerButton("Delete record", tooltip: "Permanently delete this bid record.") && deleteBidId is { } id && bidTracker.DeleteBid(id))
        { deleteBidId = null; ImGui.CloseCurrentPopup(); }
        ImGui.SameLine();
        if (PlotWatchUi.Button("Cancel", "Keep the record.")) { deleteBidId = null; ImGui.CloseCurrentPopup(); }
        ImGui.EndPopup();
    }

    private void DrawCharacterManagement()
    {
        PlotWatchUi.BeginCard("characters");
        var open = PlotWatchUi.ChevronHeader("Characters", false, $"{bidTracker.Data.Characters.Count}", "Manage the characters PlotWatch has discovered.");
        if (open)
        {
            PlotWatchUi.Wrapped("Exclude stops discovery/new records but keeps existing bids. Remove deletes saved bids; the character can return on next login unless excluded.");
            ImGui.BeginDisabled(bidTracker.IsReadOnly);
            var index = 0;
            foreach (var character in bidTracker.Data.Characters.OrderBy(item => item.Name).ThenBy(item => item.HomeWorldName).ToArray())
            {
                ImGui.PushID(index++);
                ImGui.TextUnformatted($"{character.Name} @ {character.HomeWorldName}");
                ImGui.SameLine();
                PlotWatchUi.InlinePill($"{bidTracker.Data.Bids.Count(bid => bid.CharacterContentId == character.ContentId)} bids", PlotWatchTheme.Current.Gold,
                    "Bid records saved for this character.");
                ImGui.SameLine();
                var excluded = bidTracker.Data.ExcludedCharacters.Contains(character.ContentId);
                if (PlotWatchUi.Button(excluded ? "Re-enable" : "Exclude", excluded ? "Allow PlotWatch to record bids for this character again." : "Stop discovering and recording bids for this character. Existing bids are kept.", small: true))
                    bidTracker.SetExcluded(character.ContentId, !excluded);
                ImGui.SameLine();
                if (PlotWatchUi.DangerButton("Remove...", small: true, tooltip: "Delete this character and its saved bids. Asks for confirmation."))
                { removeCharacterId = character.ContentId; removeAndExclude = excluded; }
                ImGui.PopID();
            }
            foreach (var id in bidTracker.Data.ExcludedCharacters.Where(id => !bidTracker.Data.Characters.Any(character => character.ContentId == id)).ToArray())
            {
                ImGui.PushID(index++);
                ImGui.TextUnformatted("Removed character · discovery excluded");
                ImGui.SameLine();
                if (PlotWatchUi.Button("Allow rediscovery", "Let this removed character be discovered again on its next login.", small: true)) bidTracker.SetExcluded(id, false);
                ImGui.PopID();
            }
            ImGui.EndDisabled();
        }
        PlotWatchUi.EndCard();
        if (open && removeCharacterId is not null) ImGui.OpenPopup("Remove character records");
        if (ImGui.BeginPopupModal("Remove character records", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextWrapped($"Remove {CharacterLabel(removeCharacterId ?? 0)} and all associated bid records? This cannot be undone from the UI.");
            PlotWatchUi.Switch("Also exclude future discovery", ref removeAndExclude, "Also stop this character from being discovered again.");
            if (PlotWatchUi.DangerButton("Remove character and bids", tooltip: "Permanently delete the character and all of its bid records.") && removeCharacterId is { } id && bidTracker.RemoveCharacter(id, removeAndExclude))
            { removeCharacterId = null; ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (PlotWatchUi.Button("Cancel", "Keep the character and its bids.")) { removeCharacterId = null; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
    }

    private void DrawBidSummary(DateTimeOffset now)
    {
        var theme = PlotWatchTheme.Current;
        var active = bidTracker.Data.Bids.Where(BidPolicy.IsActive).ToArray();
        PlotWatchUi.BeginCard("bid-summary");
        ImGui.TextColored(theme.Gold, "My bids");
        ImGui.SameLine();
        PlotWatchUi.InlinePill($"{active.Count(bid => bid.Outcome == BidOutcome.Pending)} pending", theme.Accent, "Active bids still waiting for a result.");
        ImGui.SameLine();
        PlotWatchUi.InlinePill($"{active.Count(bid => bid.Outcome == BidOutcome.Won)} won / unclaimed", theme.Good, "Winning bids that have not been claimed yet.");
        if (bidTracker.IsReadOnly) PlotWatchUi.Wrapped("Bid storage needs recovery. Open My Bids for details.");
        var upcoming = active.Select(bid => (Bid: bid, Dates: BidPolicy.GetDates(bid)))
            .Select(item => (item.Bid, Deadline: item.Bid.Outcome == BidOutcome.Won ? item.Dates.Claim : item.Dates.Results))
            .OrderBy(item => item.Deadline is null ? 2 : item.Deadline.Value > now ? 0 : 1)
            .ThenBy(item => item.Deadline?.Value).ThenBy(item => item.Bid.Id)
            .Take(5);
        foreach (var (bid, deadline) in upcoming)
        {
            var status = deadline is null ? "Deadline unknown" : deadline.Value > now
                ? $"In {LotterySchedule.FormatRemaining(deadline.Value - now)}" : "Time reached; outcome unconfirmed";
            if (bid.Outcome == BidOutcome.Won && deadline is not null && deadline.Value <= now) status = "Claim deadline passed; claim status unconfirmed";
            PlotWatchUi.Wrapped($"{CharacterLabel(bid.CharacterContentId)} · {bid.WorldName} / {DistrictLabel(bid.DistrictId)} W{bid.Ward} P{bid.Plot} · {(bid.Outcome == BidOutcome.Won ? "Claim" : "Results")}: {BidDate(deadline)} · {status}");
        }
        if (PlotWatchUi.Button("Open My Bids", "Switch to the My Bids tab.", small: true)) requestedTab = PlotWatchTab.Bids;
        PlotWatchUi.EndCard();
    }
}
