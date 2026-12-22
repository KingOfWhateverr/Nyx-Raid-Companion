using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Maps;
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
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class Wave1AServerRegressionTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string UnknownProfileId = "999999999999999999999999";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";

    [Fact]
    public void CorruptSettingsBackOffAndUnsupportedSelectionStillResolves()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var path = IOPath.Combine(dir.FullName, "profile-selection.json");
            var localePath = IOPath.Combine(dir.FullName, "locale.json");
            File.WriteAllText(path, "{");
            File.WriteAllText(localePath, "{");
            var selection = new SelectedProfileStore(logger, path);
            var locale = new LocaleSettingsStore(logger, null, () => "en", localePath);
            Assert.Null(selection.TryGetSelectedProfileId());
            Assert.Equal("en", locale.Get().LocaleCode);

            File.WriteAllText(path, JsonSerializer.Serialize(new { ProfileId = ProfileBId }));
            File.WriteAllText(localePath, """{"LocaleCode":"ru"}""");
            Assert.Null(selection.TryGetSelectedProfileId());
            Assert.Equal("en", locale.Get().LocaleCode);
            Assert.Equal(ProfileBId, new SelectedProfileStore(logger, path).TryGetSelectedProfileId());
            Assert.Equal("ru", new LocaleSettingsStore(logger, null, () => "en", localePath).Get().LocaleCode);

            const string future = """{"schemaVersion":99}""";
            File.WriteAllText(path, future);
            var resolver = CreateProfileResolver(logger, path, CreateSptProfile(ProfileAId, "Alpha", "Usec", 1, "standard"));
            Assert.Equal(ProfileAId, resolver.Resolve(null).ProfileId);
            Assert.Equal(ProfileAId, resolver.Resolve(null).ProfileId);
            Assert.Equal(future, File.ReadAllText(path));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void TreeBuilderGatesTargetTaskIdOnQuestConditionsAndExtractsKillTargets()
    {
        var treeBuilder = CreateTreeBuilder(out _, out _, out _);

        var task = new TaskIndexTaskDto(
            TaskId: "q-combat",
            TaskName: "q-combat",
            NameLocaleKey: null,
            Name: "Combat Audit",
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
            ObjectiveLeafCount: 5,
            Objectives:
            [
                new TaskIndexObjectiveDto(
                    RootConditionId: "root-1",
                    RootConditionType: "CounterCreator",
                    Leaves:
                    [
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-sell",
                            ConditionId: "c-sell",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "SellItemToTrader",
                            Depth: 1,
                            Path: "root.c-sell",
                            Target: "544fb45d4bdc2dee738b4568,5755356824597772cb798962",
                            ConditionIndex: 0),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-quest",
                            ConditionId: "c-quest",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Quest",
                            Depth: 1,
                            Path: "root.c-quest",
                            Target: "  5936da9e86f7742d65037edf  ",
                            ConditionIndex: 1),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-boss",
                            ConditionId: "c-boss",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Kills",
                            Depth: 1,
                            Path: "root.c-boss",
                            Target: "Savage",
                            BotRoles: [" bossBully ", "BOSSBULLY", "followerBully", "   "],
                            ConditionIndex: 2),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-pmc",
                            ConditionId: "c-pmc",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Shots",
                            Depth: 1,
                            Path: "root.c-pmc",
                            Target: " Usec ",
                            BotRoles: [],
                            ConditionIndex: 3),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-any",
                            ConditionId: "c-any",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Kills",
                            Depth: 1,
                            Path: "root.c-any",
                            Target: "Any",
                            BotRoles: null,
                            ConditionIndex: 4),
                    ]),
            ],
            FailObjectives: [],
            FailRules: []);

        var index = new TaskIndexResponseDto(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: "v-tree-audit",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskIndexStatsDto(1, 1, 5),
            Tasks: [task]);

        var tree = treeBuilder.BuildTreeFromIndex(index, 1);
        var builtTask = Assert.Single(tree.Traders.SelectMany(static t => t.Tasks));
        var nodes = builtTask.Objectives.ToDictionary(static n => n.ConditionId);

        // U-24: SellItemToTrader does NOT leak target template list into TargetTaskId.
        Assert.Null(nodes["c-sell"].TargetTaskId);
        Assert.Null(nodes["c-sell"].KillTargets);

        // Quest condition preserves TargetTaskId.
        Assert.Equal("5936da9e86f7742d65037edf", nodes["c-quest"].TargetTaskId);
        Assert.Null(nodes["c-quest"].KillTargets);

        // F-44: Kills/Shots populate KillTargets (preferring BotRoles over generic Target, ignoring "Any").
        Assert.Null(nodes["c-boss"].TargetTaskId);
        Assert.Equal(["bossBully", "followerBully"], nodes["c-boss"].KillTargets);

        Assert.Equal(["Usec"], nodes["c-pmc"].KillTargets);
        Assert.Null(nodes["c-any"].KillTargets);
        Assert.DoesNotContain("killTargets", JsonSerializer.Serialize(nodes["c-any"]), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ObjectiveExtractorPopulatesFailObjectiveItemLabels()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave1a-fail-labels-");
        try
        {
            var (_, localeCatalog, displayNames) = CreateTreeBuilderWithItemLocale(
                SalewaTpl,
                "Salewa first aid kit");
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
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
            var builder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "task-visibility.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                taskConfig: new SptTaskConfigProvider(taskConfig),
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(taskConfig)),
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

            using var failConditionDoc = JsonDocument.Parse($$"""
                {
                  "id": "fail-item-1",
                  "conditionType": "HandoverItem",
                  "target": ["{{SalewaTpl}}"],
                  "value": 1
                }
                """);

            var extractor = new TaskObjectiveExtractor(builder);
            var definition = new TaskDefinitionBuildModel(
                Task: null!,
                TaskId: "q-fail-item",
                InternalTaskName: "q-fail-item",
                NameLocaleKey: "q-fail-item name",
                DisplayTaskName: "Fail Item Test",
                TraderId: PraporId,
                DbLocation: "any",
                RequiredSide: "any",
                MinLevel: 1,
                StartConditions: [],
                FinishConditions: [],
                FailConditions: [failConditionDoc.RootElement.Clone()]);

            var extracted = extractor.Extract(
                definition,
                new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase),
                new MapResolutionCounters(),
                new TaskIndexBuilder.BuildDiagnostics());

            var failLeaf = Assert.Single(Assert.Single(extracted.FailObjectives).Leaves);
            var failReq = Assert.Single(failLeaf.RequiredItems!);
            Assert.Equal(["Salewa first aid kit"], failReq.TargetItemLabels);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LocaleSettingsStoreDoesNotLatchWhileDiscoveryEmptyOrLockedAndHonorsSchemaBounds()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave1a-locale-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var localePath = IOPath.Combine(tempDir.FullName, "locale.json");
            File.WriteAllText(localePath, """{"LocaleCode":"ru","schemaVersion":1}""");

            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var localeTable = new LocaleTable
            {
                Global = [],
                Menu = [],
                Languages = languages,
            };
            var discovery = new SptGlobalLocaleDiscovery(localeTable);
            var store = new LocaleSettingsStore(logger, discovery, desiredLocaleProvider: () => "ru", localePath);

            // 1) Before LocaleTable.Languages is populated, Get() falls back to "en" WITHOUT latching _loaded.
            Assert.Equal("en", store.Get().LocaleCode);

            // Once SPT populates Languages, the same store instance re-reads locale.json and resolves "ru".
            languages["en"] = "English";
            languages["ru"] = "Русский";
            Assert.Equal("ru", store.Get().LocaleCode);

            // 2) Transient lock does not latch "en" on a fresh store instance, and Save throws IOException while locked.
            var lockedStore = new LocaleSettingsStore(logger, discovery, desiredLocaleProvider: null, localePath);
            using (var lockStream = new FileStream(localePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal("en", lockedStore.Get().LocaleCode);
                Assert.Throws<IOException>(() => lockedStore.Save(new LocaleSettingsStore.LocaleSettingsDto("en")));
            }

            Assert.Equal("en", lockedStore.Get().LocaleCode);
            await Task.Delay(TimeSpan.FromSeconds(5.1));
            Assert.Equal("ru", lockedStore.Get().LocaleCode);

            // 3) Future schemaVersion > 1 refuses to overwrite on Save.
            var futurePath = IOPath.Combine(tempDir.FullName, "future-locale.json");
            File.WriteAllText(futurePath, """{"LocaleCode":"ru","schemaVersion":99}""");
            var futureStore = new LocaleSettingsStore(logger, discovery, desiredLocaleProvider: null, futurePath);
            Assert.Equal("en", futureStore.Get().LocaleCode);
            Assert.Throws<IOException>(() => futureStore.Save(new LocaleSettingsStore.LocaleSettingsDto("ru")));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SettingsEndpointsReturn503WhenStoresUnavailableValidateProfileIdTypes400AndUnknownProfiles404AndBound64Profiles()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave1a-settings-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var pinsPath = IOPath.Combine(tempDir.FullName, "pins.json");
            var notesPath = IOPath.Combine(tempDir.FullName, "notes.json");
            File.WriteAllText(pinsPath, "{corrupt-pins");
            File.WriteAllText(notesPath, "{corrupt-notes");

            var corruptPinsStore = new PinnedTasksStore(logger, pinsPath);
            var corruptNotesStore = new TaskNotesStore(notesPath, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "profile-selection.json"),
                CreateSptProfile(ProfileAId, "Alpha", "Usec", 20, "standard"),
                CreateSptProfile(ProfileBId, "Bravo", "Bear", 25, "edge_of_darkness"));

            await using (var corruptServices = new ServiceCollection()
                .AddSingleton(corruptPinsStore)
                .AddSingleton(corruptNotesStore)
                .AddSingleton(profileResolver)
                .BuildServiceProvider())
            {
                // F-14: Corrupt/unreadable stores return HTTP 503 settings_store_unavailable instead of empty 200 OK.
                var pinsGet503 = CreateGetContext(corruptServices, $"?profileId={ProfileAId}");
                await RaidBoardSettingsEndpoints.HandlePinsGetAsync(pinsGet503, logger);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, pinsGet503.Response.StatusCode);
                using (var doc = ReadResponseJson(pinsGet503))
                {
                    Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
                }

                var notesGet503 = CreateGetContext(corruptServices, $"?profileId={ProfileAId}");
                await RaidBoardSettingsEndpoints.HandleNotesGetAsync(notesGet503, logger);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, notesGet503.Response.StatusCode);
                using (var doc = ReadResponseJson(notesGet503))
                {
                    Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
                }
            }

            // Clean stores for F-22 validation tests.
            var cleanPinsPath = IOPath.Combine(tempDir.FullName, "clean-pins.json");
            var cleanNotesPath = IOPath.Combine(tempDir.FullName, "clean-notes.json");
            var pinsStore = new PinnedTasksStore(logger, cleanPinsPath);
            var notesStore = new TaskNotesStore(cleanNotesPath, logger);

            await using (var services = new ServiceCollection()
                .AddSingleton(pinsStore)
                .AddSingleton(notesStore)
                .AddSingleton(profileResolver)
                .BuildServiceProvider())
            {
                // F-22: Non-string / non-null profileId in POST JSON bodies returns HTTP 400 invalid_profile_id.
                foreach (var badProfileValue in new[] { "123", "true", "[]", "{}" })
                {
                    var badPinsPost = CreateJsonPostContext(
                        services,
                        $$"""{"profileId":{{badProfileValue}},"pinnedTaskIds":["q1"]}""");
                    await RaidBoardSettingsEndpoints.HandlePinsPostAsync(badPinsPost, logger);
                    Assert.Equal(StatusCodes.Status400BadRequest, badPinsPost.Response.StatusCode);
                    using (var doc = ReadResponseJson(badPinsPost))
                    {
                        Assert.Equal("invalid_profile_id", doc.RootElement.GetProperty("error").GetString());
                    }

                    var badNotesPost = CreateJsonPostContext(
                        services,
                        $$"""{"profileId":{{badProfileValue}},"taskId":"q1","note":"hi"}""");
                    await RaidBoardSettingsEndpoints.HandleNotesPostAsync(badNotesPost, logger);
                    Assert.Equal(StatusCodes.Status400BadRequest, badNotesPost.Response.StatusCode);
                    using (var doc = ReadResponseJson(badNotesPost))
                    {
                        Assert.Equal("invalid_profile_id", doc.RootElement.GetProperty("error").GetString());
                    }

                    var badSelectPost = CreateJsonPostContext(
                        services,
                        $$"""{"profileId":{{badProfileValue}}}""");
                    await RaidBoardSettingsEndpoints.HandleProfilePostAsync(badSelectPost, logger);
                    Assert.Equal(StatusCodes.Status400BadRequest, badSelectPost.Response.StatusCode);
                    using (var doc = ReadResponseJson(badSelectPost))
                    {
                        Assert.Equal("invalid_profile_id", doc.RootElement.GetProperty("error").GetString());
                    }
                }

                // F-22: Explicit unknown profileId returns HTTP 404 profile_not_found across GET & POST /settings/pins and /settings/notes.
                var unknownPinsGet = CreateGetContext(services, $"?profileId={UnknownProfileId}");
                await RaidBoardSettingsEndpoints.HandlePinsGetAsync(unknownPinsGet, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownPinsGet.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownPinsGet))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                var unknownPinsPost = CreateJsonPostContext(
                    services,
                    $$"""{"profileId":"{{UnknownProfileId}}","pinnedTaskIds":["q1"]}""");
                await RaidBoardSettingsEndpoints.HandlePinsPostAsync(unknownPinsPost, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownPinsPost.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownPinsPost))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                var unknownNotesGet = CreateGetContext(services, $"?profileId={UnknownProfileId}");
                await RaidBoardSettingsEndpoints.HandleNotesGetAsync(unknownNotesGet, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownNotesGet.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownNotesGet))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                var unknownNotesPost = CreateJsonPostContext(
                    services,
                    $$"""{"profileId":"{{UnknownProfileId}}","taskId":"q1","note":"hello"}""");
                await RaidBoardSettingsEndpoints.HandleNotesPostAsync(unknownNotesPost, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownNotesPost.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownNotesPost))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                // Locked file on GET returns HTTP 503 settings_store_unavailable.
                pinsStore.SetPinnedTaskIds(ProfileAId, ["q1"]);
                var freshLockedPins = new PinnedTasksStore(logger, cleanPinsPath);
                await using var lockedServices = new ServiceCollection()
                    .AddSingleton(freshLockedPins)
                    .AddSingleton(profileResolver)
                    .BuildServiceProvider();
                using (var exclusive = new FileStream(cleanPinsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var lockedGet = CreateGetContext(lockedServices, $"?profileId={ProfileAId}");
                    await RaidBoardSettingsEndpoints.HandlePinsGetAsync(lockedGet, logger);
                    Assert.Equal(StatusCodes.Status503ServiceUnavailable, lockedGet.Response.StatusCode);
                    using var doc = ReadResponseJson(lockedGet);
                    Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
                }
            }

            // F-22: MaxProfiles = 64 cap bounds distinct profiles on both stores while retaining the latest written profile.
            for (var i = 1; i <= 70; i++)
            {
                pinsStore.SetPinnedTaskIds($"profile-{i:D3}", [$"task-{i}"]);
                notesStore.SetNote($"profile-{i:D3}", "task-1", $"note-{i}");
            }

            using (var pinsDoc = JsonDocument.Parse(File.ReadAllText(cleanPinsPath)))
            {
                var persistedProfiles = pinsDoc.RootElement.GetProperty("byProfileId").EnumerateObject().ToList();
                Assert.Equal(PinnedTasksStore.MaxProfiles, persistedProfiles.Count);
                Assert.Contains(persistedProfiles, static p => p.Name == "profile-070");
            }

            using (var notesDoc = JsonDocument.Parse(File.ReadAllText(cleanNotesPath)))
            {
                var persistedProfiles = notesDoc.RootElement.GetProperty("profiles").EnumerateObject().ToList();
                Assert.Equal(TaskNotesStore.MaxProfiles, persistedProfiles.Count);
                Assert.Contains(persistedProfiles, static p => p.Name == "profile-070");
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task UnifiedRuntimeCachePreservesFailedStateMultiFilterLiveProgressAndColdBuild503And500Guards()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave1a-cache-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            // 1) U-23: MarkReadyIfNotReady NEVER overwrites BuildState.Failed even when HasCachedIndex == true.
            var state = new TaskIndexRuntimeState();
            state.StoreSuccessfulBuild(CreateEmptyIndex("v-preserved"), "v-preserved", "side=usec|standard");
            Assert.True(state.HasCachedIndex);
            state.MarkFailed("manual rebuild failed");

            state.MarkReadyIfNotReady();
            var failedSnapshot = state.GetBuildStateSnapshot();
            Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, failedSnapshot.State);
            Assert.Equal("manual rebuild failed", failedSnapshot.LastError);

            // 2) F-02: Switching between two cached PMCs with different side|edition retains live condition progress for BOTH.
            var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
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
            var indexBuilder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: new ProfileSelectionService(
                    static () => new Dictionary<MongoId, SptProfile>(),
                    new ActiveProfileTracker(profileActivityService: null!),
                    new SelectedProfileStore(logger, IOPath.Combine(tempDir.FullName, "empty-sel.json"))),
                taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "task-visibility.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                taskConfig: new SptTaskConfigProvider(taskConfig),
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(taskConfig)),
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

            // Switch Bear -> back to Usec: Usec must STILL evaluate live Level progress (25/30) from v-usec!
            var bearStatus = statusProvider.BuildStatusSnapshot(ProfileBId);
            var usecStatus = statusProvider.BuildStatusSnapshot(ProfileAId);
            Assert.Equal(12d, Assert.Single(Assert.Single(bearStatus.Tasks).Objectives).Progress!.Current);
            Assert.Equal(25d, Assert.Single(Assert.Single(usecStatus.Tasks).Objectives).Progress!.Current);

            // F-02: ProfileHideoutProgressSnapshotProvider.ResolveTaskDisplayName uses profile-resolved tree.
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
            var hideoutTable = InternalVersioningAndSchemasTests.CreateEmptyHideoutTable();
            hideoutTable.Areas.Add(jsonUtil.Deserialize<HideoutArea>(hideoutAreaJson)!);
            // Inject task "6600000000000000000000bb" with distinct titles into Usec vs Bear trees.
            var usecNamedIndex = CreateLiveLevelTaskIndex("v-usec-named", "6600000000000000000000bb", "Usec Exclusive Task", 10);
            var bearNamedIndex = CreateLiveLevelTaskIndex("v-bear-named", "6600000000000000000000bb", "Bear Exclusive Task", 10);
            multiFilterState.StoreSuccessfulBuild(usecNamedIndex, usecNamedIndex.IndexVersion, pipeline.GetFilterSignature(resolvedUsec));
            multiFilterState.StoreSuccessfulBuild(bearNamedIndex, bearNamedIndex.IndexVersion, pipeline.GetFilterSignature(resolvedBear));
            _ = indexProvider.GetOrBuildTree(resolvedUsec);
            _ = indexProvider.GetOrBuildTree(resolvedBear);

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
            var usecHideout = hideoutProvider.Build(ProfileAId);
            var bearHideout = hideoutProvider.Build(ProfileBId);
            Assert.Equal("Usec Exclusive Task", Assert.Single(Assert.Single(usecHideout.Areas).NextStage!.Requirements).Display);
            Assert.Equal("Bear Exclusive Task", Assert.Single(Assert.Single(bearHideout.Areas).NextStage!.Requirements).Display);

            // 3) F-33 & U-29: HandleVersionsAsync emits SettingsVersion and updates when pins, notes, or visibility change.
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

            await using (var fullServices = new ServiceCollection()
                .AddSingleton(saves)
                .AddSingleton(profileResolver)
                .AddSingleton(indexProvider)
                .AddSingleton(statusProvider)
                .AddSingleton(itemsProvider)
                .AddSingleton(hideoutProvider)
                .AddSingleton(skillsProvider)
                .AddSingleton(achProvider)
                .AddSingleton(pinsStore)
                .AddSingleton(notesStore)
                .AddSingleton(visibilityStore)
                .BuildServiceProvider())
            {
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

            // 4) U-07 & F-15: Building state returns 503 index_unavailable_building across meta, versions, status, items, skills;
            // failed cold build returns 500 index_build_failed.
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
                         })
                {
                    var ctx = CreateGetContext(buildingServices, $"?profileId={ProfileAId}");
                    await handler(ctx, logger);
                    Assert.Equal(StatusCodes.Status503ServiceUnavailable, ctx.Response.StatusCode);
                    using var doc = ReadResponseJson(ctx);
                    Assert.Equal("index_unavailable_building", doc.RootElement.GetProperty("error").GetString());
                }
            }

            // NotStarted cold DB-not-ready state also returns 503 index_unavailable_building (never empty 200 OK).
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
                eventTaskCatalogFile: new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(taskConfig)),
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
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static TaskIndexResponseDto CreateEmptyIndex(string version)
        => new(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: version,
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(0, 0, 0),
            Tasks: []);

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

    private static TaskIndexTreeBuilder CreateTreeBuilder(
        out SptLocaleCatalog localeCatalog,
        out SptDisplayNameResolver displayNames,
        out TemplateTable templateTable)
    {
        var (builder, loc, disp) = CreateTreeBuilderWithItemLocale(SalewaTpl, "Salewa");
        localeCatalog = loc;
        displayNames = disp;
        templateTable = CreateEmptyTemplateTable();
        return builder;
    }

    private static (TaskIndexTreeBuilder Builder, SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNames)
        CreateTreeBuilderWithItemLocale(string itemTpl, string itemLabel)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var english = new GlobalLocaleDictionary
        {
            [$"{itemTpl} Name"] = itemLabel,
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => english, cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var templateTable = CreateEmptyTemplateTable();
        var itemCatalog = new SptItemTemplateCatalog(templateTable);
        var traders = new TradersTable();
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var displayNames = new SptDisplayNameResolver(
            localeCatalog,
            new TaskLocaleTextResolver(localeCatalog),
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var rewardExtractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            hideoutLocale,
            new SkillDisplayNameResolver(displayNames));
        var hideout = InternalVersioningAndSchemasTests.CreateEmptyHideoutTable();
        var prodUnlocks = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, new JsonUtil([new SptJsonConverterRegistrator()])),
            hideoutLocale,
            displayNames);

        var treeBuilder = new TaskIndexTreeBuilder(
            rewardExtractor,
            new TraderTaskAssortUnlockIndex(traders, templateTable, static _ => "Trader", static id => id, static id => id),
            new TraderTaskServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Trader", static (s, _) => s),
            prodUnlocks);

        return (treeBuilder, localeCatalog, displayNames);
    }

    private static QuestConfig CreateEmptyQuestConfig()
        => new()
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
            LocationIdMap = [],
        };

    private static TemplateTable CreateEmptyTemplateTable()
        => new()
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = [],
            CustomAchievements = [],
            LocationServices = null!,
            MainQuestNotes = [],
            MainQuests = null!,
            QuestChains = null!,
            VariableGroups = [],
            QuestVariables = [],
            SubtitleTracks = [],
            Tapes = [],
            Endings = null!,
            LeagueRanks = []
        };

    private static SelectedPmcProfileResolver CreateProfileResolver(
        ISptLogger<NyxRaidCompanionMod> logger,
        string selectionPath,
        params SptProfile[] profiles)
        => CreateProfileResolver(out _, logger, selectionPath, profiles);

    private static SelectedPmcProfileResolver CreateProfileResolver(
        out SaveServer saveServer, ISptLogger<NyxRaidCompanionMod> logger, string selectionPath, params SptProfile[] profiles)
    {
        saveServer = new SaveServer(
            fileUtil: null!,
            saveLoadRouters: [],
            jsonUtil: null!,
            hashUtil: null!,
            profileValidatorService: null!,
            backupService: null!,
            logger: TestLoggerFactory.Create<SaveServer>(),
            coreConfig: null!);
        foreach (var profile in profiles)
        {
            saveServer.AddProfile(profile);
        }

        var profileHelper = new ProfileHelper(
            logger: TestLoggerFactory.Create<ProfileHelper>(),
            templateTable: null!,
            globalTable: null!,
            cloner: null!,
            saveServer: saveServer,
            watermark: null!,
            timeUtil: new TimeUtil(),
            serverLocalisationService: null!,
            inventoryConfig: null!);

        return new SelectedPmcProfileResolver(
            new ProfileSelectionService(
                profileHelper,
                new ActiveProfileTracker(new ProfileActivityService(new TimeUtil(), saveServer)),
                new SelectedProfileStore(logger, selectionPath)));
    }

    private static SptProfile CreateSptProfile(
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

    private static DefaultHttpContext CreateGetContext(IServiceProvider services, string? queryString = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        context.Response.Body = new MemoryStream();
        return context;
    }

    private static DefaultHttpContext CreateJsonPostContext(IServiceProvider services, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }
}
