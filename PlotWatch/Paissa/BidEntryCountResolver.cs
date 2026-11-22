using PlotWatch.Data;
using PlotWatch.Lottery;

namespace PlotWatch.Paissa;

public sealed record PaissaBidEntryCount(long Count, DateTimeOffset ReportedAtUtc);

/// <summary>Resolves entrant counts only from a listing report observed during the bid's cycle.</summary>
public static class BidEntryCountResolver
{
    public static PaissaBidEntryCount? Resolve(BidRecord bid, PaissaHousingWorldData? snapshot)
    {
        if (snapshot is null || bid.CycleId is not { } bidCycle || snapshot.World.Id != bid.WorldId)
            return null;

        return snapshot.Listings
            .Where(listing => listing.WorldId == bid.WorldId &&
                listing.DistrictId == bid.DistrictId &&
                listing.WardNumber == bid.Ward &&
                listing.PlotNumber == bid.Plot &&
                listing.LottoPhase == 1 &&
                listing.LottoEntries is >= 0)
            .Select(listing => (Listing: listing, ReportedAt: PaissaApiParser.UnixSecondsToUtc(listing.LastUpdatedTime)))
            .Where(candidate => candidate.ReportedAt is { } observed &&
                LotterySchedule.GetSnapshot(observed).CycleId == bidCycle)
            .OrderByDescending(candidate => candidate.ReportedAt)
            .Select(candidate => new PaissaBidEntryCount(candidate.Listing.LottoEntries!.Value, candidate.ReportedAt!.Value))
            .FirstOrDefault();
    }
}
