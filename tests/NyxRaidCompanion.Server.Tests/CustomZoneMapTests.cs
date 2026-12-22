using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;

namespace NyxRaidCompanion.Server.Tests;

public sealed class CustomZoneMapTests
{
    [Fact]
    public void ObjectiveMapTablesResolvesCustomWttZonesAcrossVisitPlaceAndMultiInZone()
    {
        // Custom WTT zones in SptLocationMapSignalCatalog resolve on Visit, PlaceItem, and InZone (including multi-zone).
        var (localeCatalog, _) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["56f40101d2720b2a4d8b45d6 Name"] = "Customs",
            ["5704e3c2d2720bac5b8b4567 Name"] = "Woods",
        });
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var signals = SptLocationMapSignalCatalog.CreateForTests(
            customZoneToMaps: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["wtt_customs_bunker"] = ["bigmap"],
                ["wtt_woods_cabin"] = ["woods"],
            });
        var tables = new ObjectiveMapTables(
            TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
            signals,
            mapLocale);

        var visit = tables.ResolveVisitZoneId("wtt_customs_bunker", "task-1", "cond-1");
        Assert.Equal("bigmap", visit.Id);
        Assert.Equal(MapSource.ZoneId, visit.Source);

        var place = tables.ResolvePlaceItemZoneId("wtt_woods_cabin", "task-1", "cond-2");
        Assert.Equal("woods", place.Id);
        Assert.Equal(MapSource.ZoneId, place.Source);

        var singleInZone = tables.ResolveInZoneZoneId("wtt_customs_bunker", "task-1", "cond-3");
        Assert.Equal("bigmap", singleInZone.Id);
        Assert.Equal(MapSource.ZoneId, singleInZone.Source);

        var multiInZone = tables.ResolveInZoneZoneId("wtt_customs_bunker, wtt_woods_cabin", "task-1", "cond-4");
        Assert.Equal(MapSource.MultipleMaps, multiInZone.Source);
        Assert.NotNull(multiInZone.Ids);
        Assert.Contains("bigmap", multiInZone.Ids!);
        Assert.Contains("woods", multiInZone.Ids!);
    }
}
