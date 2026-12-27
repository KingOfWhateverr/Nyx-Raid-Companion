using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Traders;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskQuestPoolTests
{
    private const string PraporId = TraderIdentityRegistry.Prapor;
    private const string MechanicId = TraderIdentityRegistry.Mechanic;

    [Fact]
    public void ResolveTaskQuestPoolDistinguishesMemberNonMemberAndCrossTraderAndPluralizesLabels()
    {
        using var tempDir = new TempTestDirectory();
        var poolId = "660000000000000000000001";
        var builder = CreateBuilder(tempDir.FullName);
        var meta = new TaskIndexBuilder.QuestPoolMeta(
            poolId,
            PraporId,
            LoyaltyLevel: 2,
            MemberTaskIds: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "q-member-w0", "q-member-w1" });
        var catalog = new TaskIndexBuilder.QuestPoolCatalog(
            new Dictionary<string, TaskIndexBuilder.QuestPoolMeta>(StringComparer.OrdinalIgnoreCase) { [poolId] = meta },
            new Dictionary<string, TaskIndexBuilder.QuestPoolMeta>(StringComparer.OrdinalIgnoreCase)
            {
                ["q-member-w0"] = meta,
                ["q-member-w1"] = meta,
            });

        // 1. Ungated pool member -> waveThreshold 0, isMember true
        var (w0Pool, w0Reqs) = builder.ResolveTaskQuestPool(MakeDefinition("q-member-w0", PraporId), [], catalog);
        Assert.NotNull(w0Pool);
        Assert.True(w0Pool!.IsMember);
        Assert.Equal(0, w0Pool.WaveThreshold);
        Assert.Equal(2, w0Pool.PoolTaskCount);
        Assert.Empty(w0Reqs);

        // 2. Wave-1 pool member -> singular label "Complete 1 Prapor LL2 task"
        var w1Conds = ParseStartConditions($$"""[{"conditionType":"GlobalVariableValue","target":"{{poolId}}","compareMethod":">=","value":1}]""");
        var (w1Pool, w1Reqs) = builder.ResolveTaskQuestPool(MakeDefinition("q-member-w1", PraporId), w1Conds, catalog);
        Assert.NotNull(w1Pool);
        Assert.True(w1Pool!.IsMember);
        Assert.Equal(1, w1Pool.WaveThreshold);
        Assert.Equal("Complete 1 Prapor LL2 task", Assert.Single(w1Reqs).Label);

        // 3. Same-trader non-member gate -> isMember false, plural label "Complete 2 Prapor LL2 tasks"
        var w2Conds = ParseStartConditions($$"""[{"conditionType":"GlobalVariableValue","target":"{{poolId}}","compareMethod":">=","value":2}]""");
        var (nonMemberPool, nonMemberReqs) = builder.ResolveTaskQuestPool(MakeDefinition("q-chain-nonmember", PraporId), w2Conds, catalog);
        Assert.NotNull(nonMemberPool);
        Assert.False(nonMemberPool!.IsMember);
        Assert.Equal(2, nonMemberPool.WaveThreshold);
        Assert.Equal("Complete 2 Prapor LL2 tasks", Assert.Single(nonMemberReqs).Label);

        // 4. Cross-trader gate -> QuestPool null, but PoolStartRequirements still populated
        var (crossPool, crossReqs) = builder.ResolveTaskQuestPool(MakeDefinition("q-mechanic-cross", MechanicId), w2Conds, catalog);
        Assert.Null(crossPool);
        var crossReq = Assert.Single(crossReqs);
        Assert.Equal("GlobalVariableValue", crossReq.Kind);
        Assert.Equal(PraporId, crossReq.TraderId);
        Assert.Equal(poolId, crossReq.TargetId);
        Assert.Equal("Complete 2 Prapor LL2 tasks", crossReq.Label);
    }

    [Fact]
    public void BuildQuestPoolCatalogReturnsEmptyOnSpt41()
    {
        using var tempDir = new TempTestDirectory();
        var builder = CreateBuilder(tempDir.FullName);
        var catalog = builder.BuildQuestPoolCatalog([], new Dictionary<string, IReadOnlyList<string>>());
        Assert.Empty(catalog.PoolById);
        Assert.Empty(catalog.PoolByMemberTaskId);
    }

    private static TaskIndexBuilder CreateBuilder(string tempDir)
    {
        var jsonUtil = CreateJsonUtil();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{PraporId} Nickname"] = "Prapor",
            [$"{MechanicId} Nickname"] = "Mechanic",
        });
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var rewardExtractor = new TaskIndexRewardExtractor(
            displayNames,
            traderLocale,
            hideoutLocale,
            new SkillDisplayNameResolver(displayNames));
        var taskConfig = CreateEmptyQuestConfig();
        var assigner = new ObjectiveMapAssigner(
            new ObjectiveMapTables(
                TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                SptLocationMapSignalCatalog.CreateForTests(),
                mapLocale),
            mapLocale);
        var templates = CreateEmptyTemplateTable();

        return new TaskIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: new ProfileSelectionService(
                static () => new Dictionary<MongoId, SptProfile>(),
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger, IOPath.Combine(tempDir, "sel.json"))),
            taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir, "vis.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            taskConfig: new SptTaskConfigProvider(taskConfig),
            objectiveMapAssigner: assigner,
            eventTaskCatalogFile: CreateEventTaskCatalogFileService(logger, taskConfig, tempDir),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            taskAssortUnlockIndex: null!,
            taskServiceUnlockIndex: null!,
            hideoutLocale: hideoutLocale,
            taskProductionUnlockIndex: null!,
            taskSourceReader: null!,
            rewardExtractor: rewardExtractor,
            logger: logger,
            displayNameResolver: displayNames,
            templates: templates);
    }

    private static TaskDefinitionBuildModel MakeDefinition(string taskId, string traderId)
        => new(
            Task: null!,
            TaskId: taskId,
            InternalTaskName: taskId,
            NameLocaleKey: $"{taskId} name",
            DisplayTaskName: taskId,
            TraderId: traderId,
            DbLocation: "any",
            RequiredSide: "any",
            MinLevel: 1,
            StartConditions: [],
            FinishConditions: [],
            FailConditions: []);

    private static IReadOnlyList<JsonElement> ParseStartConditions(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().Select(static e => e.Clone()).ToArray();
    }
}
