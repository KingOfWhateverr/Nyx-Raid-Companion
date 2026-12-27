using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

[Collection("MetadataCache")]
public sealed class TaskIndexProgressEndpointTests : IDisposable
{
    internal const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";

    private const string PraporId = "54cb50c76803fa8b248b4571";

    [Fact]
    public void CachedIndexDoesNotHideFailedRebuild()
    {
        var state = new TaskIndexRuntimeState();
        state.StoreSuccessfulBuild(CreateEmptyIndex("v-preserved"), "v-preserved", "side=usec|standard");
        Assert.True(state.HasCachedIndex);
        state.MarkFailed("manual rebuild failed");

        state.MarkReadyIfNotReady();
        var failedSnapshot = state.GetBuildStateSnapshot();
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, failedSnapshot.State);
        Assert.Equal("manual rebuild failed", failedSnapshot.LastError);
    }

    [Fact]
    public void SwitchingProfilesPreservesLiveProgress()
    {
        using var services = CreateServices(out _, includeHideoutTasks: false);
        var statusProvider = services.GetRequiredService<ProfileTaskStatusSnapshotProvider>();
        var bearStatus = statusProvider.BuildStatusSnapshot(ProfileBId);
        var usecStatus = statusProvider.BuildStatusSnapshot(ProfileAId);
        Assert.Equal(12d, Assert.Single(Assert.Single(bearStatus.Tasks).Objectives).Progress!.Current);
        Assert.Equal(25d, Assert.Single(Assert.Single(usecStatus.Tasks).Objectives).Progress!.Current);
    }

    [Fact]
    public void HideoutRequirementsUseSelectedProfileTree()
    {
        using var services = CreateServices(out _);
        var hideoutProvider = services.GetRequiredService<ProfileHideoutProgressSnapshotProvider>();
        var usecHideout = hideoutProvider.Build(ProfileAId);
        var bearHideout = hideoutProvider.Build(ProfileBId);
        Assert.Equal("Usec Exclusive Task", Assert.Single(Assert.Single(usecHideout.Areas).NextStage!.Requirements).Display);
        Assert.Equal("Bear Exclusive Task", Assert.Single(Assert.Single(bearHideout.Areas).NextStage!.Requirements).Display);
    }

    [Fact]
    public async Task SettingsVersionTracksProfilePinsNotesAndVisibility()
    {
        await using var fullServices = CreateServices(out _);
        var pinsStore = fullServices.GetRequiredService<PinnedTasksStore>();
        var notesStore = fullServices.GetRequiredService<TaskNotesStore>();
        var visibilityStore = fullServices.GetRequiredService<TaskVisibilityStore>();
        async Task<string> ReadSettingsVersionAsync(string profileId = ProfileAId)
        {
            var ctx = CreateGetContext(fullServices, $"?profileId={profileId}");
            await RaidBoardProgressEndpoints.HandleVersionsAsync(ctx, logger);
            Assert.Equal(StatusCodes.Status200OK, ctx.Response.StatusCode);
            using var doc = ReadResponseJson(ctx);
            if (profileId == ProfileAId)
            {
                Assert.True(doc.RootElement.GetProperty("inRaid").GetBoolean());
                Assert.Equal("factory4_day", doc.RootElement.GetProperty("inRaidLocation").GetString());
                Assert.Equal("scav", doc.RootElement.GetProperty("inRaidCharacter").GetString());
            }
            return doc.RootElement.GetProperty("settingsVersion").GetString()!;
        }

        var sv0 = await ReadSettingsVersionAsync();
        Assert.False(string.IsNullOrWhiteSpace(sv0));
        Assert.NotEqual(sv0, await ReadSettingsVersionAsync(ProfileBId));
        pinsStore.SetPinnedTaskIds(ProfileAId, ["q-1"]);
        var sv1 = await ReadSettingsVersionAsync();
        Assert.NotEqual(sv0, sv1);

        notesStore.SetNote(ProfileAId, "q-1", "Check roof");
        var sv2 = await ReadSettingsVersionAsync();
        Assert.NotEqual(sv1, sv2);

        visibilityStore.Save(visibilityStore.Get() with { ShowArenaTasks = false });
        var sv3 = await ReadSettingsVersionAsync();
        Assert.NotEqual(sv2, sv3);
    }

    private readonly TempTestDirectory tempDir = new();
    private readonly ISptLogger<NyxRaidCompanionMod> logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
    public void Dispose() => tempDir.Dispose();
    private ServiceProvider CreateServices(out TaskIndexBuilder indexBuilder, bool includeHideoutTasks = true)
        => CreateProgressServices(tempDir, logger, out indexBuilder, includeHideoutTasks);

    internal static ServiceProvider CreateProgressServices(TempTestDirectory tempDir, ISptLogger<NyxRaidCompanionMod> logger,
        out TaskIndexBuilder indexBuilder, bool includeHideoutTasks = true, Action<IServiceCollection>? configureServices = null)
    {
        var jsonUtil = CreateJsonUtil();
        var profileResolver = CreateProfileResolver(out var saves,
            logger,
            IOPath.Combine(tempDir.FullName, "profile-selection.json"),
            CreateSptProfile(ProfileAId, "UsecAlpha", "Usec", 25, "standard"),
            CreateSptProfile(ProfileBId, "BearBravo", "Bear", 12, "edge_of_darkness"));
        saves.GetProfiles()[new MongoId(ProfileAId)].InraidData = new() { Location = "factory4_night", Character = "Savage" };
        var (treeBuilder, localeCatalog, displayNames) = CreateTreeBuilderWithItemLocale(SalewaTpl, "Salewa");
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var skillNames = new SkillDisplayNameResolver(displayNames);
        var rewardExtractor = new TaskIndexRewardExtractor(displayNames, traderLocale, hideoutLocale, skillNames);
        var taskConfig = CreateEmptyQuestConfig();
        var assigner = new ObjectiveMapAssigner(
            new ObjectiveMapTables(
                TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                SptLocationMapSignalCatalog.CreateForTests(),
                mapLocale),
            mapLocale);

        var multiFilterState = new TaskIndexRuntimeState();
        indexBuilder = new TaskIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: new ProfileSelectionService(
                static () => new Dictionary<MongoId, SptProfile>(),
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger, IOPath.Combine(tempDir.FullName, "empty-sel.json"))),
            taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "task-visibility.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            taskConfig: new SptTaskConfigProvider(taskConfig),
            objectiveMapAssigner: assigner,
            eventTaskCatalogFile: CreateEventTaskCatalogFileService(logger, taskConfig, tempDir.FullName),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            taskAssortUnlockIndex: null!,
            taskServiceUnlockIndex: null!,
            hideoutLocale: hideoutLocale,
            taskProductionUnlockIndex: null!,
            taskSourceReader: null!,
            rewardExtractor: rewardExtractor,
            logger: logger,
            displayNameResolver: displayNames);
        var pipeline = new TaskIndexBuildPipeline(multiFilterState, indexBuilder, treeBuilder, logger);
        var warmup = new TaskIndexWarmupService(multiFilterState, pipeline, logger);
        var indexProvider = new TaskIndexProvider(multiFilterState, pipeline, warmup);

        var resolvedUsec = new SelectedPmcProfileResult(profileResolver.Resolve(ProfileAId));
        var resolvedBear = new SelectedPmcProfileResult(profileResolver.Resolve(ProfileBId));
        var usecIndex = CreateLiveLevelTaskIndex("v-usec", "q-level", "Usec Level Gate", requiredLevel: 30);
        var bearIndex = CreateLiveLevelTaskIndex("v-bear", "q-level", "Bear Level Gate", requiredLevel: 30);

        multiFilterState.StoreSuccessfulBuild(usecIndex, usecIndex.IndexVersion, pipeline.GetFilterSignature(resolvedUsec));
        multiFilterState.StoreSuccessfulBuild(bearIndex, bearIndex.IndexVersion, pipeline.GetFilterSignature(resolvedBear));
        _ = indexProvider.GetOrBuildTree(resolvedUsec);
        _ = indexProvider.GetOrBuildTree(resolvedBear);

        var snapshotCache = new RaidBoardSnapshotCache();
        var statusProvider = new ProfileTaskStatusSnapshotProvider(
            profileResolver,
            indexProvider,
            new TaskStatusVersionCache(),
            snapshotCache);

        var hideoutAreaJson = """
                {
                  "_id": "6600000000000000000000aa",
                  "type": 10,
                  "enabled": true,
                  "displayLevel": true,
                  "needsFuel": false,
                  "takeFromSlotLocked": false,
                  "craftGivesExp": false,
                  "enableAreaRequirements": false,
                  "requirements": [],
                  "stages": {
                    "0": {
                      "requirements": [],
                      "bonuses": [],
                      "improvements": [],
                      "autoUpgrade": false,
                      "container": "000000000000000000000000",
                      "displayInterface": false,
                      "slots": 0,
                      "constructionTime": 0,
                      "description": ""
                    },
                    "1": {
                      "requirements": [
                        { "type": "QuestComplete", "questId": "6600000000000000000000bb" }
                      ],
                      "bonuses": [],
                      "improvements": [],
                      "autoUpgrade": false,
                      "container": "000000000000000000000000",
                      "displayInterface": false,
                      "slots": 0,
                      "constructionTime": 0,
                      "description": ""
                    }
                  }
                }
                """;
        var hideoutTable = CreateHideoutTable();
        hideoutTable.Areas.Add(jsonUtil.Deserialize<HideoutArea>(hideoutAreaJson)!);
        if (includeHideoutTasks)
        {
            // Inject task "6600000000000000000000bb" with distinct titles into Usec vs Bear trees.
            var usecNamedIndex = CreateLiveLevelTaskIndex("v-usec-named", "6600000000000000000000bb", "Usec Exclusive Task", 10);
            var bearNamedIndex = CreateLiveLevelTaskIndex("v-bear-named", "6600000000000000000000bb", "Bear Exclusive Task", 10);
            multiFilterState.StoreSuccessfulBuild(usecNamedIndex, usecNamedIndex.IndexVersion, pipeline.GetFilterSignature(resolvedUsec));
            multiFilterState.StoreSuccessfulBuild(bearNamedIndex, bearNamedIndex.IndexVersion, pipeline.GetFilterSignature(resolvedBear));
            _ = indexProvider.GetOrBuildTree(resolvedUsec);
            _ = indexProvider.GetOrBuildTree(resolvedBear);

        }
        var hideoutCatalog = new HideoutCatalogFileService(hideoutTable, jsonUtil);
        var hideoutProvider = new ProfileHideoutProgressSnapshotProvider(
            profileResolver,
            hideoutCatalog,
            hideoutLocale,
            displayNames,
            new FirInventoryCounter(),
            skillNames,
            snapshotCache,
            taskIndexProvider: indexProvider);
        var pinsStore = new PinnedTasksStore(logger, IOPath.Combine(tempDir.FullName, "ver-pins.json"));
        var notesStore = new TaskNotesStore(IOPath.Combine(tempDir.FullName, "ver-notes.json"), logger);
        var visibilityStore = new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "ver-vis.json"));
        var emptyTemplates = CreateEmptyTemplateTable();
        var itemsProvider = new ProfileRequiredItemInventorySnapshotProvider(
            profileResolver,
            indexProvider,
            new ProfileInventoryCounter(),
            hideoutCatalog,
            snapshotCache);
        var skillsProvider = new ProfileSkillProgressSnapshotProvider(
            profileResolver,
            indexProvider,
            new TaskSkillRequirementCatalog(emptyTemplates, jsonUtil),
            skillNames,
            snapshotCache);
        var achCatalog = new SptAchievementCatalog(emptyTemplates, jsonUtil, displayNames, rewardExtractor, mapLocale);
        var achProvider = new ProfileAchievementProgressSnapshotProvider(
            profileResolver,
            achCatalog,
            new AchievementIconResolver(achCatalog, new ImageRouterService(), new FileUtil(), tempDir.FullName),
            displayNames,
            snapshotCache);

        var collection = new ServiceCollection()
                        .AddSingleton(saves)
                        .AddSingleton(mapLocale)
                        .AddSingleton(traderLocale)
                        .AddSingleton(displayNames)
                        .AddSingleton(new TraderAvatarResolver(new TradersTable(), new ImageRouterService(), new FileUtil()))
                        .AddSingleton(new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)))
                        .AddSingleton(profileResolver)
                        .AddSingleton(indexProvider)
                        .AddSingleton(statusProvider)
                        .AddSingleton(itemsProvider)
                        .AddSingleton(hideoutProvider)
                        .AddSingleton(skillsProvider)
                        .AddSingleton(achProvider)
                        .AddSingleton(pinsStore)
                        .AddSingleton(notesStore)
                        .AddSingleton(visibilityStore);
        configureServices?.Invoke(collection);
        return collection.BuildServiceProvider();
    }

    [Fact]
    public async Task BuildingIndexReturnsServiceUnavailable()
    {
        var profileResolver = CreateProfileResolver(out var saves,
            logger,
            IOPath.Combine(tempDir.FullName, "profile-selection.json"),
            CreateSptProfile(ProfileAId, "UsecAlpha", "Usec", 25, "standard"),
            CreateSptProfile(ProfileBId, "BearBravo", "Bear", 12, "edge_of_darkness"));
        var buildingState = new TaskIndexRuntimeState();
        Assert.True(buildingState.TryBeginBuild(blockIfReady: false));
        var buildingProvider = new TaskIndexProvider(
            buildingState,
            null!,
            new TaskIndexWarmupService(buildingState, null!, logger));

        await using (var buildingServices = new ServiceCollection()
            .AddSingleton(buildingProvider)
            .AddSingleton(profileResolver)
            .BuildServiceProvider())
        {
            foreach (var handler in new Func<HttpContext, ISptLogger<NyxRaidCompanionMod>, Task>[]
                     {
                             RaidBoardIndexEndpoints.HandleIndexTreeAsync,
                             RaidBoardUiEndpoints.WriteMetaAsync,
                             RaidBoardProgressEndpoints.HandleVersionsAsync,
                             RaidBoardProgressEndpoints.HandleStatusAsync,
                             RaidBoardProgressEndpoints.HandleItemsAsync,
                             RaidBoardProgressEndpoints.HandleSkillsAsync,
                             RaidBoardProgressEndpoints.HandleHideoutAsync,
                             RaidBoardProgressEndpoints.HandleAchievementsAsync,
                             RaidBoardStoryEndpoints.HandleIndexAsync,
                             RaidBoardStoryEndpoints.HandleStatusAsync,
                     })
            {
                var ctx = CreateGetContext(buildingServices, $"?profileId={ProfileAId}");
                await handler(ctx, logger);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, ctx.Response.StatusCode);
                Assert.Equal("no-store", ctx.Response.Headers.CacheControl.ToString());
                using var doc = ReadResponseJson(ctx);
                Assert.Equal("index_unavailable_building", doc.RootElement.GetProperty("error").GetString());
            }
        }
    }

    [Fact]
    public async Task ColdDatabaseReturnsServiceUnavailable()
    {
        var profileResolver = CreateProfileResolver(out var saves,
            logger,
            IOPath.Combine(tempDir.FullName, "profile-selection.json"),
            CreateSptProfile(ProfileAId, "UsecAlpha", "Usec", 25, "standard"),
            CreateSptProfile(ProfileBId, "BearBravo", "Bear", 12, "edge_of_darkness"));
        var jsonUtil = CreateJsonUtil();
        var (treeBuilder, localeCatalog, displayNames) = CreateTreeBuilderWithItemLocale(SalewaTpl, "Salewa");
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var skillNames = new SkillDisplayNameResolver(displayNames);
        var rewardExtractor = new TaskIndexRewardExtractor(displayNames, traderLocale, hideoutLocale, skillNames);
        var taskConfig = CreateEmptyQuestConfig();
        var assigner = new ObjectiveMapAssigner(
            new ObjectiveMapTables(
                TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                SptLocationMapSignalCatalog.CreateForTests(),
                mapLocale),
            mapLocale);

        var hideoutTable = CreateHideoutTable();
        var notStartedState = new TaskIndexRuntimeState();
        var questHelperType = typeof(SptQuestSourceReader).GetConstructors()[0].GetParameters()[0].ParameterType;
        var dbNotReadyReader = (SptQuestSourceReader)Activator.CreateInstance(
            typeof(SptQuestSourceReader),
            System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(questHelperType),
            notStartedState,
            logger)!;
        var emptyTemplatesForDbNotReady = CreateEmptyTemplateTable();
        var emptyTradersForDbNotReady = new TradersTable();
        var dbNotReadyBuilder = new TaskIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: new ProfileSelectionService(
                static () => new Dictionary<MongoId, SptProfile>(),
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger, IOPath.Combine(tempDir.FullName, "dbnr-sel.json"))),
            taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "dbnr-vis.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            taskConfig: new SptTaskConfigProvider(taskConfig),
            objectiveMapAssigner: assigner,
            eventTaskCatalogFile: CreateEventTaskCatalogFileService(logger, taskConfig, tempDir.FullName),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            taskAssortUnlockIndex: new TraderTaskAssortUnlockIndex(emptyTradersForDbNotReady, emptyTemplatesForDbNotReady, static _ => "Trader", static id => id, static id => id),
            taskServiceUnlockIndex: new TraderTaskServiceUnlockIndex(new TraderServiceCatalog(emptyTradersForDbNotReady), static _ => "Trader", static (s, _) => s),
            hideoutLocale: hideoutLocale,
            taskProductionUnlockIndex: new HideoutTaskProductionUnlockIndex(logger, new HideoutProductionCatalogFileService(hideoutTable, jsonUtil), hideoutLocale, displayNames),
            taskSourceReader: dbNotReadyReader,
            rewardExtractor: rewardExtractor,
            logger: logger,
            displayNameResolver: displayNames);
        var dbNotReadyPipeline = new TaskIndexBuildPipeline(notStartedState, dbNotReadyBuilder, treeBuilder, logger);
        var dbNotReadyProvider = new TaskIndexProvider(
            notStartedState,
            dbNotReadyPipeline,
            new TaskIndexWarmupService(notStartedState, dbNotReadyPipeline, logger));

        await using (var dbNotReadyServices = new ServiceCollection()
            .AddSingleton(dbNotReadyProvider)
            .AddSingleton(profileResolver)
            .BuildServiceProvider())
        {
            foreach (var handler in new Func<HttpContext, ISptLogger<NyxRaidCompanionMod>, Task>[]
                     {
                             RaidBoardIndexEndpoints.HandleIndexTreeAsync,
                             RaidBoardUiEndpoints.WriteMetaAsync,
                             RaidBoardProgressEndpoints.HandleVersionsAsync,
                     })
            {
                var ctx = CreateGetContext(dbNotReadyServices, $"?profileId={ProfileAId}");
                await handler(ctx, logger);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, ctx.Response.StatusCode);
                using var doc = ReadResponseJson(ctx);
                Assert.Equal("index_unavailable_building", doc.RootElement.GetProperty("error").GetString());
            }
        }
    }

    [Fact]
    public async Task FailedColdBuildReturnsServerError()
    {
        var profileResolver = CreateProfileResolver(out var saves,
            logger,
            IOPath.Combine(tempDir.FullName, "profile-selection.json"),
            CreateSptProfile(ProfileAId, "UsecAlpha", "Usec", 25, "standard"),
            CreateSptProfile(ProfileBId, "BearBravo", "Bear", 12, "edge_of_darkness"));
        await using var services = CreateServices(out var indexBuilder);
        var (treeBuilder, localeCatalog, displayNames) = CreateTreeBuilderWithItemLocale(SalewaTpl, "Salewa");
        var failedState = new TaskIndexRuntimeState();
        var brokenPipeline = new TaskIndexBuildPipeline(failedState, indexBuilder, treeBuilder, logger);
        var failedProvider = new TaskIndexProvider(
            failedState,
            brokenPipeline,
            new TaskIndexWarmupService(failedState, brokenPipeline, logger));

        await using (var failedServices = new ServiceCollection()
            .AddSingleton(failedProvider)
            .AddSingleton(profileResolver)
            .BuildServiceProvider())
        {
            foreach (var handler in new Func<HttpContext, ISptLogger<NyxRaidCompanionMod>, Task>[]
                     {
                             RaidBoardIndexEndpoints.HandleIndexTreeAsync,
                             RaidBoardUiEndpoints.WriteMetaAsync,
                             RaidBoardProgressEndpoints.HandleVersionsAsync,
                     })
            {
                var ctx = CreateGetContext(failedServices, $"?profileId={ProfileAId}");
                await handler(ctx, logger);
                Assert.Equal(StatusCodes.Status500InternalServerError, ctx.Response.StatusCode);
                using var doc = ReadResponseJson(ctx);
                Assert.Equal("index_build_failed", doc.RootElement.GetProperty("error").GetString());
            }
        }
    }
    private static TaskIndexResponseDto CreateLiveLevelTaskIndex(
        string version,
        string taskId,
        string title,
        int requiredLevel)
        => new(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: version,
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskIndexStatsDto(1, 1, 1),
            Tasks:
            [
                new TaskIndexTaskDto(
                    TaskId: taskId,
                    TaskName: title,
                    NameLocaleKey: null,
                    Name: title,
                    TraderId: PraporId,
                    TraderName: "Prapor",
                    DbLocation: "any",
                    DisplayLocation: new TaskDisplayLocationDto("AnyLocation"),
                    MinLevel: 1,
                    StartRequirements: [],
                    RequiredSide: "any",
                    AcceptDelaySecondsMin: null,
                    AcceptDelaySecondsMax: null,
                    Rewards: [],
                    StartingItems: [],
                    FailRewards: [],
                    Links: [],
                    Status: 0,
                    ObjectiveRootCount: 1,
                    ObjectiveLeafCount: 1,
                    Objectives:
                    [
                        new TaskIndexObjectiveDto(
                            RootConditionId: "c-lvl",
                            RootConditionType: "Level",
                            Leaves:
                            [
                                new TaskIndexObjectiveLeafDto(
                                    ObjectiveId: $"{taskId}:c-lvl",
                                    ConditionId: "c-lvl",
                                    ConditionGuid: null,
                                    MissingConditionGuid: false,
                                    ConditionType: "Level",
                                    Depth: 0,
                                    Path: "c-lvl",
                                    ObjectiveText: $"Reach level {requiredLevel}",
                                    RequiredCount: requiredLevel,
                                    Map: new MapRefDto("any", "Any location", MapSource.Resolved),
                                    LiveCondition: new TaskLiveConditionDto(null, requiredLevel, ">=")),
                            ]),
                    ],
                    FailObjectives: [],
                    FailRules: []),
            ]);
}
