using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class EventTaskCatalogFileServiceTests
{
    private const string FirstTaskId = "111111111111111111111111";
    private const string SecondTaskId = "222222222222222222222222";
    private const string ThirdTaskId = "333333333333333333333333";

    [Theory]
    [InlineData(2, """{"version":2,"halloweenQuestIds":["111111111111111111111111"]}""")]
    [InlineData(3, """{"version":3,"additionalGates":[{"questId":"111111111111111111111111","category":"halloween"}],"chainCategoryOverrides":{"222222222222222222222222":"christmas"}}""")]
    public void RuntimeCatalogSeedsFromLegacyFileWithoutLosingHintsOrGates(int version, string legacy)
    {
        var directory = Directory.CreateTempSubdirectory("nrc-event-tasks-");
        try
        {
            var legacyPath = Path.Combine(directory.FullName, "event-quests.json");
            var canonicalPath = Path.Combine(directory.FullName, "event-tasks.json");
            File.WriteAllText(legacyPath, legacy);
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var config = new QuestConfig
            {
                WithheldQuests = [],
                HiddenVariableGates = [],
                MailRedeemTimeHours = [],
                UsecOnlyQuests = [],
                BearOnlyQuests = [],
                ProfileBlacklist = [],
                ProfileWhitelist = [],
                RepeatableQuestTemplates = null!,
                ShowNonSeasonalEventQuests = false,
                EventQuests = [],
                RepeatableQuests = [],
                LocationIdMap = []
            };
            var service = new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(config), canonicalPath);

            service.LoadOrCreate();
            var snapshot = service.GetClassificationSnapshot();

            Assert.Equal(legacy, File.ReadAllText(legacyPath));
            Assert.Equal(legacy, File.ReadAllText(canonicalPath));
            if (version == 2)
            {
                Assert.Empty(snapshot.AdditionalGates);
                AssertHint(Assert.Single(snapshot.CategoryHints), FirstTaskId, "halloween", EventTaskCategoryHintSource.Legacy);
            }
            else
            {
                Assert.Equal(FirstTaskId, Assert.Single(snapshot.AdditionalGates).TaskId);
                Assert.Contains(snapshot.CategoryHints, hint => hint.TaskId == SecondTaskId && hint.Category == "christmas");
            }

            File.WriteAllText(legacyPath, """{"version":3}""");
            service.LoadOrCreate();
            Assert.Equal(snapshot.Revision, service.GetClassificationSnapshot().Revision);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void VersionThreeCatalogNormalizesTypedGatesAndOverrides()
    {
        var parsed = EventTaskCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "taskId": "  {{SecondTaskId}}  ", "category": "HALLOWEEN" },
                { "taskId": "{{FirstTaskId}}", "category": "general" },
                { "taskId": "", "category": "christmas" },
                { "taskId": "{{ThirdTaskId}}", "category": "none" }
              ],
              "chainCategoryOverrides": {
                "  {{ThirdTaskId}}  ": "mortar-strikes",
                "ignored": "none"
              }
            }
            """);

        Assert.False(parsed.IsLegacy);
        Assert.Collection(
            parsed.Catalog.AdditionalGates,
            gate =>
            {
                Assert.Equal(FirstTaskId, gate.TaskId);
                Assert.Equal("general", gate.Category);
            },
            gate =>
            {
                Assert.Equal(SecondTaskId, gate.TaskId);
                Assert.Equal("halloween", gate.Category);
            });
        Assert.Equal("mortarStrikes", parsed.Catalog.ChainCategoryOverrides[ThirdTaskId]);
        Assert.DoesNotContain("ignored", parsed.Catalog.ChainCategoryOverrides.Keys);
        Assert.Null(parsed.Catalog.HalloweenTaskIds);
    }

    [Fact]
    public void LegacyVersionTwoListsBecomeHintsWithoutBecomingGates()
    {
        var parsed = EventTaskCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 2,
              "halloweenTaskIds": [" {{FirstTaskId}} ", "{{FirstTaskId}}"],
              "christmasTaskIds": ["{{SecondTaskId}}"],
              "generalTaskIds": [],
              "mortarStrikesTaskIds": ["{{ThirdTaskId}}"]
            }
            """);
        var snapshot = EventTaskCatalogFileService.BuildClassificationSnapshot(parsed, []);

        Assert.True(parsed.IsLegacy);
        Assert.Empty(snapshot.InjectedGates);
        Assert.Empty(snapshot.AdditionalGates);
        Assert.Collection(
            snapshot.CategoryHints,
            hint => AssertHint(hint, FirstTaskId, "halloween", EventTaskCategoryHintSource.Legacy),
            hint => AssertHint(hint, SecondTaskId, "christmas", EventTaskCategoryHintSource.Legacy),
            hint => AssertHint(hint, ThirdTaskId, "mortarStrikes", EventTaskCategoryHintSource.Legacy));
    }

    [Fact]
    public void TypedAdditionalGateRetainsItsNonGeneralCategory()
    {
        var parsed = EventTaskCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "taskId": "{{FirstTaskId}}", "category": "halloween" }
              ],
              "chainCategoryOverrides": {
                "{{SecondTaskId}}": "mortarStrikes"
              }
            }
            """);
        var snapshot = EventTaskCatalogFileService.BuildClassificationSnapshot(parsed, []);

        var gate = Assert.Single(snapshot.AdditionalGates);
        Assert.Equal(FirstTaskId, gate.TaskId);
        Assert.Equal("halloween", Assert.Single(gate.Categories));
        Assert.Contains(
            snapshot.CategoryHints,
            hint => hint.TaskId == FirstTaskId
                && hint.Category == "halloween"
                && hint.Source == EventTaskCategoryHintSource.Explicit);
        Assert.Contains(
            snapshot.CategoryHints,
            hint => hint.TaskId == SecondTaskId
                && hint.Category == "mortarStrikes"
                && hint.Source == EventTaskCategoryHintSource.Explicit);
    }

    [Fact]
    public void InjectedGatesAreProjectedFreshAndChangeTheRevision()
    {
        var parsed = EventTaskCatalogFileService.ParseAndNormalize(
            """
            {
              "version": 3,
              "additionalGates": [],
              "chainCategoryOverrides": {}
            }
            """);
        var firstEvents = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(FirstTaskId)] = CreateEventTaskData(SeasonalEventType.Christmas)
        };
        var secondEvents = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(SecondTaskId)] = CreateEventTaskData(SeasonalEventType.Halloween)
        };

        var first = EventTaskCatalogFileService.BuildClassificationSnapshot(parsed, SptTaskConfigProvider.ProjectEventTaskGates(firstEvents));
        var second = EventTaskCatalogFileService.BuildClassificationSnapshot(parsed, SptTaskConfigProvider.ProjectEventTaskGates(secondEvents));

        Assert.Equal(FirstTaskId, Assert.Single(first.InjectedGates).TaskId);
        Assert.Equal(SecondTaskId, Assert.Single(second.InjectedGates).TaskId);
        Assert.NotEqual(first.Revision, second.Revision);
        Assert.Empty(parsed.Catalog.AdditionalGates);
    }

    [Fact]
    public void RevisionIsStableAcrossEquivalentInputOrdering()
    {
        var firstCatalog = EventTaskCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "taskId": "{{SecondTaskId}}", "category": "Christmas" },
                { "taskId": "{{FirstTaskId}}", "category": "Halloween" }
              ],
              "chainCategoryOverrides": {
                "{{ThirdTaskId}}": "mortar_strikes"
              }
            }
            """);
        var secondCatalog = EventTaskCatalogFileService.ParseAndNormalize(
            $$"""
            {
              "version": 3,
              "additionalGates": [
                { "taskId": "{{FirstTaskId}}", "category": "halloween" },
                { "taskId": "{{SecondTaskId}}", "category": "christmas" }
              ],
              "chainCategoryOverrides": {
                "{{ThirdTaskId}}": "Mortar Strikes"
              }
            }
            """);
        var firstEvents = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(ThirdTaskId)] = CreateEventTaskData(SeasonalEventType.Promo),
            [new MongoId(SecondTaskId)] = CreateEventTaskData(SeasonalEventType.Christmas)
        };
        var secondEvents = firstEvents.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value);

        var first = EventTaskCatalogFileService.BuildClassificationSnapshot(firstCatalog, SptTaskConfigProvider.ProjectEventTaskGates(firstEvents));
        var second = EventTaskCatalogFileService.BuildClassificationSnapshot(secondCatalog, SptTaskConfigProvider.ProjectEventTaskGates(secondEvents));

        Assert.Equal(first.Revision, second.Revision);
    }

    private static void AssertHint(
        EventTaskCategoryHint hint,
        string taskId,
        string category,
        EventTaskCategoryHintSource source)
    {
        Assert.Equal(taskId, hint.TaskId);
        Assert.Equal(category, hint.Category);
        Assert.Equal(source, hint.Source);
    }

    private static EventQuestData CreateEventTaskData(SeasonalEventType season)
        => new()
        {
            Name = season.ToString(),
            Season = season,
            StartTimestamp = 0,
            EndTimestamp = 0,
            Yearly = false
        };
}
