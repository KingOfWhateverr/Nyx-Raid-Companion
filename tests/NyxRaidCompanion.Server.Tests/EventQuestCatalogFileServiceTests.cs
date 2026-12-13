using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class EventQuestCatalogFileServiceTests
{
    private const string FirstQuestId = "111111111111111111111111";
    private const string SecondQuestId = "222222222222222222222222";
    private const string ThirdQuestId = "333333333333333333333333";

    [Fact]
    public void VersionThreeCatalogNormalizesTypedGatesAndOverrides()
    {
        var parsed = EventQuestCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "questId": "  {{SecondQuestId}}  ", "category": "HALLOWEEN" },
                { "questId": "{{FirstQuestId}}", "category": "general" },
                { "questId": "", "category": "christmas" },
                { "questId": "{{ThirdQuestId}}", "category": "none" }
              ],
              "chainCategoryOverrides": {
                "  {{ThirdQuestId}}  ": "mortar-strikes",
                "ignored": "none"
              }
            }
            """);

        Assert.False(parsed.IsLegacy);
        Assert.Collection(
            parsed.Catalog.AdditionalGates,
            gate =>
            {
                Assert.Equal(FirstQuestId, gate.QuestId);
                Assert.Equal("general", gate.Category);
            },
            gate =>
            {
                Assert.Equal(SecondQuestId, gate.QuestId);
                Assert.Equal("halloween", gate.Category);
            });
        Assert.Equal("mortarStrikes", parsed.Catalog.ChainCategoryOverrides[ThirdQuestId]);
        Assert.DoesNotContain("ignored", parsed.Catalog.ChainCategoryOverrides.Keys);
        Assert.Null(parsed.Catalog.HalloweenQuestIds);
    }

    [Fact]
    public void LegacyVersionTwoListsBecomeHintsWithoutBecomingGates()
    {
        var parsed = EventQuestCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 2,
              "halloweenQuestIds": [" {{FirstQuestId}} ", "{{FirstQuestId}}"],
              "christmasQuestIds": ["{{SecondQuestId}}"],
              "generalQuestIds": [],
              "mortarStrikesQuestIds": ["{{ThirdQuestId}}"]
            }
            """);
        var snapshot = EventQuestCatalogFileService.BuildClassificationSnapshot(parsed, []);

        Assert.True(parsed.IsLegacy);
        Assert.Empty(snapshot.InjectedGates);
        Assert.Empty(snapshot.AdditionalGates);
        Assert.Collection(
            snapshot.CategoryHints,
            hint => AssertHint(hint, FirstQuestId, "halloween", EventQuestCategoryHintSource.Legacy),
            hint => AssertHint(hint, SecondQuestId, "christmas", EventQuestCategoryHintSource.Legacy),
            hint => AssertHint(hint, ThirdQuestId, "mortarStrikes", EventQuestCategoryHintSource.Legacy));
    }

    [Fact]
    public void TypedAdditionalGateRetainsItsNonGeneralCategory()
    {
        var parsed = EventQuestCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "questId": "{{FirstQuestId}}", "category": "halloween" }
              ],
              "chainCategoryOverrides": {
                "{{SecondQuestId}}": "mortarStrikes"
              }
            }
            """);
        var snapshot = EventQuestCatalogFileService.BuildClassificationSnapshot(parsed, []);

        var gate = Assert.Single(snapshot.AdditionalGates);
        Assert.Equal(FirstQuestId, gate.QuestId);
        Assert.Equal("halloween", Assert.Single(gate.Categories));
        Assert.Contains(
            snapshot.CategoryHints,
            hint => hint.QuestId == FirstQuestId
                && hint.Category == "halloween"
                && hint.Source == EventQuestCategoryHintSource.Explicit);
        Assert.Contains(
            snapshot.CategoryHints,
            hint => hint.QuestId == SecondQuestId
                && hint.Category == "mortarStrikes"
                && hint.Source == EventQuestCategoryHintSource.Explicit);
    }

    [Fact]
    public void InjectedGatesAreProjectedFreshAndChangeTheRevision()
    {
        var parsed = EventQuestCatalogFileService.ParseAndNormalize(
            """
            {
              "version": 3,
              "additionalGates": [],
              "chainCategoryOverrides": {}
            }
            """);
        var firstEvents = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(FirstQuestId)] = CreateEventQuestData(SeasonalEventType.Christmas)
        };
        var secondEvents = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(SecondQuestId)] = CreateEventQuestData(SeasonalEventType.Halloween)
        };

        var first = EventQuestCatalogFileService.BuildClassificationSnapshot(parsed, firstEvents);
        var second = EventQuestCatalogFileService.BuildClassificationSnapshot(parsed, secondEvents);

        Assert.Equal(FirstQuestId, Assert.Single(first.InjectedGates).QuestId);
        Assert.Equal(SecondQuestId, Assert.Single(second.InjectedGates).QuestId);
        Assert.NotEqual(first.Revision, second.Revision);
        Assert.Empty(parsed.Catalog.AdditionalGates);
    }

    [Fact]
    public void RevisionIsStableAcrossEquivalentInputOrdering()
    {
        var firstCatalog = EventQuestCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "questId": "{{SecondQuestId}}", "category": "Christmas" },
                { "questId": "{{FirstQuestId}}", "category": "Halloween" }
              ],
              "chainCategoryOverrides": {
                "{{ThirdQuestId}}": "mortar_strikes"
              }
            }
            """);
        var secondCatalog = EventQuestCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "questId": "{{FirstQuestId}}", "category": "halloween" },
                { "questId": "{{SecondQuestId}}", "category": "christmas" }
              ],
              "chainCategoryOverrides": {
                "{{ThirdQuestId}}": "Mortar Strikes"
              }
            }
            """);
        var firstEvents = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(ThirdQuestId)] = CreateEventQuestData(SeasonalEventType.Promo),
            [new MongoId(SecondQuestId)] = CreateEventQuestData(SeasonalEventType.Christmas)
        };
        var secondEvents = firstEvents.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value);

        var first = EventQuestCatalogFileService.BuildClassificationSnapshot(firstCatalog, firstEvents);
        var second = EventQuestCatalogFileService.BuildClassificationSnapshot(secondCatalog, secondEvents);

        Assert.Equal(first.Revision, second.Revision);
    }

    private static void AssertHint(
        EventQuestCategoryHint hint,
        string questId,
        string category,
        EventQuestCategoryHintSource source)
    {
        Assert.Equal(questId, hint.QuestId);
        Assert.Equal(category, hint.Category);
        Assert.Equal(source, hint.Source);
    }

    private static EventQuestData CreateEventQuestData(SeasonalEventType season)
        => new()
        {
            Name = season.ToString(),
            Season = season,
            StartTimestamp = 0,
            EndTimestamp = 0,
            Yearly = false
        };
}
