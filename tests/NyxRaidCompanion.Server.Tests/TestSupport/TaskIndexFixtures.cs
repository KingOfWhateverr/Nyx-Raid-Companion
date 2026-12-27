using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class TaskIndexFixtures
{
    private const string PraporId = "54cb50c76803fa8b248b4571";

    internal static TaskIndexProvider CreatePreloadedTaskIndexProvider(
        TaskTreeIndexResponseDto tree,
        string tempDirectory,
        JsonUtil jsonUtil,
        ISptLogger<NyxRaidCompanionMod> logger)
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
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

        var runtimeState = new TaskIndexRuntimeState();
        var builder = new TaskIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: new ProfileSelectionService(
                static () => new Dictionary<MongoId, SptProfile>(),
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger, IOPath.Combine(tempDirectory, "empty-sel.json"))),
            taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDirectory, "vis.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            taskConfig: new SptTaskConfigProvider(taskConfig),
            objectiveMapAssigner: assigner,
            eventTaskCatalogFile: CreateEventTaskCatalogFileService(logger, taskConfig, tempDirectory),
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

        var pipeline = new TaskIndexBuildPipeline(runtimeState, builder, null!, logger);
        var warmup = new TaskIndexWarmupService(runtimeState, pipeline, logger);
        var provider = new TaskIndexProvider(runtimeState, pipeline, warmup);

        var indexDto = new TaskIndexResponseDto(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: tree.IndexVersion,
            GeneratedAtUtc: tree.GeneratedAtUtc,
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(tree.Stats.TaskCount, 0, tree.Stats.LeafCount),
            Tasks: []);

        var usecStandardSignature = builder.GetCurrentFilterSignature("usec|standard");
        runtimeState.StoreSuccessfulBuild(indexDto, tree.IndexVersion, usecStandardSignature);
        runtimeState.StoreTree(usecStandardSignature, tree.IndexVersion, tree);
        return provider;
    }

    internal static TaskTreeIndexResponseDto CreateEmptyTree(string version)
        => new(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: version,
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new TaskTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);

    internal static SptProfile CreateSptProfile(
        string profileId,
        string nickname,
        string side,
        int level,
        string edition)
        => new()
        {
            ProfileInfo = new SptProfileInfo
            {
                ProfileId = new MongoId(profileId),
                Edition = edition,
            },
            CharacterData = new Characters
            {
                PmcData = new PmcData
                {
                    Info = new SptInfo
                    {
                        Nickname = nickname,
                        Side = side,
                        Level = level,
                        Experience = 1000,
                        GameVersion = edition,
                    },
                },
            },
        };

    internal static (TaskIndexTreeBuilder Builder, SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNames)
        CreateTreeBuilderWithItemLocale(string itemTpl, string itemLabel)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var english = new GlobalLocaleDictionary
        {
            [$"{itemTpl} Name"] = itemLabel,
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var templateTable = CreateEmptyTemplateTable();
        var traders = new TradersTable();
        var (localeCatalog, displayNames) = CreateLocalizationStack(english, templateTable, traders);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var rewardExtractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            hideoutLocale,
            new SkillDisplayNameResolver(displayNames));
        var hideout = CreateHideoutTable();
        var prodUnlocks = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, CreateJsonUtil()),
            hideoutLocale,
            displayNames);

        var treeBuilder = new TaskIndexTreeBuilder(
            rewardExtractor,
            new TraderTaskAssortUnlockIndex(traders, templateTable, static _ => "Trader", static id => id, static id => id),
            new TraderTaskServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Trader", static (s, _) => s),
            prodUnlocks);

        return (treeBuilder, localeCatalog, displayNames);
    }

    internal static TaskIndexResponseDto CreateEmptyIndex(string version)
        => new(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: version,
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(0, 0, 0),
            Tasks: []);
}
