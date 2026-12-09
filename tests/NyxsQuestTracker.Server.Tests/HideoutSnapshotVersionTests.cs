using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class HideoutSnapshotVersionTests
{
    [Fact]
    public void CatalogRequirementChangesInvalidateHideoutVersion()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 10);
        var original = ComputeVersion(profile, CreateDefinitions(requiredCount: 2));
        var changed = ComputeVersion(profile, CreateDefinitions(requiredCount: 3));

        Assert.NotEqual(original, changed);
    }

    [Fact]
    public void ParentAreaChangesInvalidateHideoutVersion()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 10);
        var root = ComputeVersion(profile, CreateDefinitions(requiredCount: 2));
        var child = ComputeVersion(profile, CreateDefinitions(requiredCount: 2, parentAreaId: "parent"));

        Assert.NotEqual(root, child);
    }

    [Fact]
    public void NonFirTotalsCompleteTimeProductionCatalogAndActiveCraftsInvalidateHideoutVersion()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 10);
        var baseCraft = new HideoutActiveCraftDto(
            RecipeId: "r1",
            AreaType: 10,
            AreaName: "Workbench",
            EndProductTpl: "tpl1",
            ProductLabel: "Ammo",
            Count: 20,
            StartTimestampUnix: 1_700_000_000L,
            ProductionTimeSeconds: 3600,
            CompleteTimeUnix: 1_700_003_600L,
            IsReadyToCollect: false,
            IsContinuous: false,
            IsScavCase: false,
            IsCultistCircle: false);

        var baseline = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft]);

        var nonFirChanged = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 6 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft]);
        Assert.NotEqual(baseline, nonFirChanged);

        var completeTimeChanged = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_002_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft]);
        Assert.NotEqual(baseline, completeTimeChanged);

        var productionCatalogChanged = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-2",
            activeCrafts: [baseCraft]);
        Assert.NotEqual(baseline, productionCatalogChanged);

        var craftReadyChanged = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft with { IsReadyToCollect = true }]);
        Assert.NotEqual(baseline, craftReadyChanged);

        var craftCleared = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: []);
        Assert.NotEqual(baseline, craftCleared);

        var craftTimerChanged = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft with { CompleteTimeUnix = 1_700_004_000L }]);
        Assert.NotEqual(baseline, craftTimerChanged);

        var craftContinuousChanged = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, true, 1_700_001_000L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft with { IsContinuous = true }]);
        Assert.NotEqual(baseline, craftContinuousChanged);

        // When not constructing, stale CompleteTimeUnix must not change the version hash.
        var notConstructingNoTime = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, false, null)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft]);
        var notConstructingStaleTime = ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            catalogVersion: "cat-1",
            areaStateByType: new Dictionary<int, (int Level, bool IsConstructing, long? CompleteTimeUnix)>
            {
                [1] = (1, false, 1_700_009_999L)
            },
            firByTpl: new Dictionary<string, int> { ["item"] = 2 },
            traderLoyaltyById: new Dictionary<string, int> { ["trader"] = 2 },
            traderStandingById: new Dictionary<string, double> { ["trader"] = 0.2 },
            skillXpById: new Dictionary<string, int> { ["Strength"] = 100 },
            localeCode: "en",
            totalByTpl: new Dictionary<string, int> { ["item"] = 5 },
            productionCatalogVersion: "prod-1",
            activeCrafts: [baseCraft]);
        Assert.Equal(notConstructingNoTime, notConstructingStaleTime);
        Assert.NotEqual(baseline, notConstructingNoTime);
    }

    private static string ComputeVersion(
        QuestStatusProfileDto profile,
        IReadOnlyList<HideoutAreaDefinition> definitions)
    {
        return ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            definitions,
            new Dictionary<int, (int Level, bool IsConstructing)> { [1] = (1, false) },
            new Dictionary<string, int> { ["item"] = 2 },
            new Dictionary<string, int> { ["trader"] = 2 },
            new Dictionary<string, double> { ["trader"] = 0.2 },
            new Dictionary<string, int> { ["Strength"] = 100 });
    }

    private static IReadOnlyList<HideoutAreaDefinition> CreateDefinitions(
        int requiredCount,
        string? parentAreaId = null)
    {
        using var document = JsonDocument.Parse($$"""
            {
              "type": "Item",
              "templateId": "item",
              "count": {{requiredCount}}
            }
            """);
        var requirement = new HideoutRequirementRaw("Item", document.RootElement.Clone());
        var stage = new HideoutStageDefinition(2, [requirement]);
        return
        [
            new HideoutAreaDefinition(
                Type: 1,
                MaxLevel: 2,
                Stages: new Dictionary<int, HideoutStageDefinition> { [2] = stage },
                ParentAreaId: parentAreaId),
        ];
    }
}
