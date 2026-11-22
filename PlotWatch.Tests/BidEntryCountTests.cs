using PlotWatch.Data;
using PlotWatch.Lottery;
using PlotWatch.Paissa;

internal static class BidEntryCountTests
{
    private static readonly PaissaWorld World = new(73, "Adamantoise", 1, "Aether");

    public static readonly (string Name, Action Test)[] Cases =
    [
        ("bid entry count resolves only matching plot and cycle", MatchingReport),
        ("bid entry count preserves reported zero", ZeroEntries),
        ("bid entry count rejects reports from another cycle", RejectOtherCycle),
        ("bid entry count rejects wrong address, phase, and missing source time", RejectInvalidReports),
        ("bid entry count requires matching world snapshot", RejectWrongWorld),
    ];

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected {expected}; got {actual}.");
    }

    private static PaissaHousingWorldData Snapshot(PaissaPlotListing listing, PaissaWorld? world = null)
        => new(world ?? World, DateTimeOffset.UtcNow, [listing], []);

    private static PaissaPlotListing Listing(DateTimeOffset observedAt, long? entries = 17, int? phase = 1,
        int? ward = 2, int? plot = 9, int? district = 339, int? worldId = 73, double? updatedAt = null)
        => new(worldId, district, "Mist", ward - 1, plot - 1, ward, plot, 0, 3_000_000, 5,
            entries, phase, null, observedAt.ToUnixTimeSeconds() - 120,
            updatedAt ?? observedAt.ToUnixTimeSeconds(), null, null);

    private static BidRecord Bid(long cycle)
        => new()
        {
            Id = Guid.NewGuid(), CharacterContentId = 1, WorldId = 73, WorldName = World.Name,
            DistrictId = 339, Ward = 2, Plot = 9, CycleId = cycle,
        };

    private static void MatchingReport()
    {
        var cycle = LotterySchedule.GetSnapshot(LotterySchedule.ApplicationAnchorUtc.AddDays(2)).CycleId;
        var observed = LotterySchedule.ApplicationAnchorUtc.AddTicks(cycle * LotterySchedule.CycleLength.Ticks).AddDays(2);
        var result = BidEntryCountResolver.Resolve(Bid(cycle), Snapshot(Listing(observed)));
        Equal(17L, result?.Count);
        Equal(observed.ToUnixTimeSeconds(), result?.ReportedAtUtc.ToUnixTimeSeconds());
    }

    private static void ZeroEntries()
    {
        var observed = LotterySchedule.ApplicationAnchorUtc.AddDays(1);
        var cycle = LotterySchedule.GetSnapshot(observed).CycleId;
        Equal(0L, BidEntryCountResolver.Resolve(Bid(cycle), Snapshot(Listing(observed, entries: 0)))?.Count);
    }

    private static void RejectOtherCycle()
    {
        var oldTime = LotterySchedule.ApplicationAnchorUtc.AddDays(1);
        var newCycle = LotterySchedule.GetSnapshot(oldTime.Add(LotterySchedule.CycleLength)).CycleId;
        Equal<PaissaBidEntryCount?>(null,
            BidEntryCountResolver.Resolve(Bid(newCycle), Snapshot(Listing(oldTime))));
    }

    private static void RejectInvalidReports()
    {
        var observed = LotterySchedule.ApplicationAnchorUtc.AddDays(1);
        var cycle = LotterySchedule.GetSnapshot(observed).CycleId;
        foreach (var listing in new[]
        {
            Listing(observed, ward: 3),
            Listing(observed, plot: 10),
            Listing(observed, district: 340),
            Listing(observed, phase: 2),
            Listing(observed, updatedAt: null) with { LastUpdatedTime = null },
            Listing(observed, entries: null),
        })
            Equal<PaissaBidEntryCount?>(null,
                BidEntryCountResolver.Resolve(Bid(cycle), Snapshot(listing)));
    }

    private static void RejectWrongWorld()
    {
        var observed = LotterySchedule.ApplicationAnchorUtc.AddDays(1);
        var cycle = LotterySchedule.GetSnapshot(observed).CycleId;
        var wrongWorld = World with { Id = 54, Name = "Faerie" };
        Equal<PaissaBidEntryCount?>(null,
            BidEntryCountResolver.Resolve(Bid(cycle), Snapshot(Listing(observed), wrongWorld)));
    }
}
