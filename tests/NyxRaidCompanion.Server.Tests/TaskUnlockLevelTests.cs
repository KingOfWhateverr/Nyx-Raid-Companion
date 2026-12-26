using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;
using SptQuestStatus = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskUnlockLevelTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string PraporId = "54cb50c76803fa8b248b4571";

    [Fact]
    public void IntoTheInfernoOverrideTargetsCustoms()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();

        // Shipped TaskMapOverrideCatalog resolves Into the Inferno (66e01aca214f88109006a4b5:66e19b019f1774a3038c0c67)
        // to include "bigmap" (Customs) and NOT "lighthouse".
        var overrideCatalog = new TaskMapOverrideCatalog(logger);
        Assert.True(overrideCatalog.TryResolveScoped(
            "66e01aca214f88109006a4b5",
            "66e19b019f1774a3038c0c67",
            out var infernoMaps));
        Assert.Contains("bigmap", infernoMaps, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("lighthouse", infernoMaps, StringComparer.OrdinalIgnoreCase);

    }

    [Fact]
    public void InferredLevelsUseMinimumForAlternativesAndMaximumForPrerequisites()
    {
        // ApplyInferredMinLevels uses Math.Min within disjunctive OR multi-target Quest conditions
        // and Math.Max across conjunctive AND conditions.
        using var orOnlyDoc = JsonDocument.Parse("""
            [
              {
                "id": "cond-or-multi",
                "conditionType": "Quest",
                "target": ["q-lvl-12", "q-lvl-30"],
                "status": [4]
              }
            ]
            """);
        using var orAndDoc = JsonDocument.Parse("""
            [
              {
                "id": "cond-or-shared",
                "conditionType": "Quest",
                "target": "q-lvl-12",
                "status": [4]
              },
              {
                "id": "cond-or-shared",
                "conditionType": "Quest",
                "target": "q-lvl-30",
                "status": [4]
              },
              {
                "id": "cond-and-gate",
                "conditionType": "Quest",
                "target": "q-lvl-20",
                "status": [4]
              }
            ]
            """);
        using var pureAndDoc = JsonDocument.Parse("""
            [
              {
                "id": "cond-and-1",
                "conditionType": "Quest",
                "target": "q-lvl-12",
                "status": [4]
              },
              {
                "id": "cond-and-2",
                "conditionType": "Quest",
                "target": "q-lvl-30",
                "status": [4]
              }
            ]
            """);

        var prereqGroupsByTaskId = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["q-or-only"] = TaskConditionTreeScanner.ExtractPrerequisiteGroups(orOnlyDoc.RootElement.EnumerateArray()),
            ["q-or-and"] = TaskConditionTreeScanner.ExtractPrerequisiteGroups(orAndDoc.RootElement.EnumerateArray()),
            ["q-pure-and"] = TaskConditionTreeScanner.ExtractPrerequisiteGroups(pureAndDoc.RootElement.EnumerateArray()),
        };

        var rawTasks = new List<TaskIndexTaskDto>
        {
            CreateSimpleIndexTask("q-lvl-12", minLevel: 12),
            CreateSimpleIndexTask("q-lvl-20", minLevel: 20),
            CreateSimpleIndexTask("q-lvl-30", minLevel: 30),
            CreateSimpleIndexTask("q-or-only", minLevel: 1, prereqIds: ["q-lvl-12", "q-lvl-30"]),
            CreateSimpleIndexTask("q-or-and", minLevel: 1, prereqIds: ["q-lvl-12", "q-lvl-30", "q-lvl-20"]),
            CreateSimpleIndexTask("q-pure-and", minLevel: 1, prereqIds: ["q-lvl-12", "q-lvl-30"]),
        };

        var inferred = TaskIndexBuilder.ApplyInferredMinLevels(rawTasks, prereqGroupsByTaskId)
            .ToDictionary(static t => t.TaskId, static t => t.MinLevel);
        Assert.Equal(12, inferred["q-or-only"]);
        Assert.Equal(20, inferred["q-or-and"]);
        Assert.Equal(30, inferred["q-pure-and"]);

    }

    [Fact]
    public void InferredLevelsCombineTraderLoyaltyMinLevelsAndPrerequisiteChains()
    {
        const string mechanicId = "5a7c2eca46aef81a7ca2145d";
        const string ragmanId = "5ac3b934156ae10c4430e83c";

        var traderLoyaltyMinLevels = new Dictionary<string, IReadOnlyDictionary<int, int>>(StringComparer.OrdinalIgnoreCase)
        {
            [mechanicId] = new Dictionary<int, int> { [1] = 1, [2] = 20, [3] = 30, [4] = 40 },
            [ragmanId] = new Dictionary<int, int> { [1] = 1, [2] = 17, [3] = 32, [4] = 42 },
        };

        var prereqGroupsByTaskId = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["q-after-ll4"] = [["q-ll4-loyalty"]],
        };

        var ll4LoyaltyTask = CreateSimpleIndexTask("q-ll4-loyalty", minLevel: 1) with
        {
            TraderId = mechanicId,
            TraderName = "Mechanic",
            StartRequirements =
            [
                new TaskStartRequirementDto(Kind: "TraderLoyalty", CompareMethod: ">=", Value: 4, TraderId: mechanicId),
            ],
        };
        var ll3PoolTask = CreateSimpleIndexTask("q-ll3-pool", minLevel: 10) with
        {
            TraderId = ragmanId,
            TraderName = "Ragman",
            QuestPool = new TaskQuestPoolDto("pool-ragman-3", ragmanId, 3, 2, 0),
        };
        var followUpAfterLl4 = CreateSimpleIndexTask("q-after-ll4", minLevel: 15, prereqIds: ["q-ll4-loyalty"]);

        var inferred = TaskIndexBuilder.ApplyInferredMinLevels(
            [ll4LoyaltyTask, ll3PoolTask, followUpAfterLl4],
            prereqGroupsByTaskId,
            traderLoyaltyMinLevels)
            .ToDictionary(static t => t.TaskId, static t => t.MinLevel);

        Assert.Equal(40, inferred["q-ll4-loyalty"]);
        Assert.Equal(32, inferred["q-ll3-pool"]);
        Assert.Equal(40, inferred["q-after-ll4"]);
    }

    [Fact]
    public void DispersedDelaysRequireAuthoritativeUnlockTimestamps()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        // ProfileTaskStatusSnapshotProvider does not synthesize exact fallback AvailableAfterUnlockUnix
        // when AvailableAfterSecondsMax > AvailableAfterSeconds, while preserving direct profile AvailableAfter timestamps.
        var tempDir = Directory.CreateTempSubdirectory("nrc-availafter-");
        try
        {
            const string prereqId = "660000000000000000000a01";
            const string dispersedNoDirectId = "660000000000000000000a02";
            const string dispersedWithDirectId = "660000000000000000000a03";
            const string fixedDelayNoDirectId = "660000000000000000000a04";
            const long prereqCompletedUnix = 1_700_000_000L;
            const long authoritativeDirectUnix = 1_700_005_432L;

            var tree = new TaskTreeIndexResponseDto(
                ApiVersion: RaidBoardVersions.ApiVersion,
                IndexVersion: "idx-avail-after",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new TaskTreeIndexStatsDto(1, 4, 0, 0),
                Traders:
                [
                    new TaskTreeTraderDto(
                        TraderId: PraporId,
                        Name: "Prapor",
                        Tasks:
                        [
                            CreateSimpleTreeTask(prereqId, unlockedBy: []),
                            CreateSimpleTreeTask(
                                dispersedNoDirectId,
                                unlockedBy:
                                [
                                    new TaskLinkDtoV2("OnComplete", prereqId, dispersedNoDirectId, PraporId, [4], availableAfterSeconds: 3600, availableAfterSecondsMax: 7200),
                                ]),
                            CreateSimpleTreeTask(
                                dispersedWithDirectId,
                                unlockedBy:
                                [
                                    new TaskLinkDtoV2("OnComplete", prereqId, dispersedWithDirectId, PraporId, [4], availableAfterSeconds: 3600, availableAfterSecondsMax: 7200),
                                ]),
                            CreateSimpleTreeTask(
                                fixedDelayNoDirectId,
                                unlockedBy:
                                [
                                    new TaskLinkDtoV2("OnComplete", prereqId, fixedDelayNoDirectId, PraporId, [4], availableAfterSeconds: 3600, availableAfterSecondsMax: null),
                                ]),
                        ]),
                ]);

            var pmc = new PmcData
            {
                Info = new SptInfo
                {
                    Nickname = "TimerTester",
                    Side = "Usec",
                    Level = 30,
                    GameVersion = "standard",
                },
                Quests =
                [
                    new SptQuestStatus
                    {
                        QId = new MongoId(prereqId),
                        StartTime = 0,
                        Status = QuestStatusEnum.Success,
                        StatusTimers = new Dictionary<QuestStatusEnum, double>
                        {
                            [QuestStatusEnum.Success] = prereqCompletedUnix,
                        },
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(dispersedNoDirectId),
                        StartTime = 0,
                        Status = QuestStatusEnum.AvailableAfter,
                        StatusTimers = [],
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(dispersedWithDirectId),
                        StartTime = 0,
                        Status = QuestStatusEnum.AvailableAfter,
                        StatusTimers = [],
                        AvailableAfter = authoritativeDirectUnix,
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(fixedDelayNoDirectId),
                        StartTime = 0,
                        Status = QuestStatusEnum.AvailableAfter,
                        StatusTimers = [],
                    },
                ],
            };

            var jsonUtil = CreateJsonUtil();
            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "sel.json"),
                new SptProfile
                {
                    ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                    CharacterData = new Characters { PmcData = pmc },
                });
            var indexProvider = CreatePreloadedTaskIndexProvider(tree, tempDir.FullName, jsonUtil, logger);
            var statusProvider = new ProfileTaskStatusSnapshotProvider(
                profileResolver,
                indexProvider,
                new TaskStatusVersionCache(),
                new RaidBoardSnapshotCache());

            var status = statusProvider.BuildStatusSnapshot(ProfileAId);
            var statusById = status.Tasks.ToDictionary(static t => t.TaskId, StringComparer.OrdinalIgnoreCase);

            Assert.Equal(TaskStatus.AvailableAfter, statusById[dispersedNoDirectId].Status);
            Assert.Null(statusById[dispersedNoDirectId].AvailableAfterUnlockUnix);

            Assert.Equal(TaskStatus.AvailableAfter, statusById[dispersedWithDirectId].Status);
            Assert.Equal(authoritativeDirectUnix, statusById[dispersedWithDirectId].AvailableAfterUnlockUnix);

            Assert.Equal(TaskStatus.AvailableAfter, statusById[fixedDelayNoDirectId].Status);
            Assert.Equal(prereqCompletedUnix + 3600L, statusById[fixedDelayNoDirectId].AvailableAfterUnlockUnix);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static TaskIndexTaskDto CreateSimpleIndexTask(
        string taskId,
        int? minLevel,
        IReadOnlyList<string>? prereqIds = null)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            NameLocaleKey: null,
            Name: taskId,
            TraderId: PraporId,
            TraderName: "Prapor",
            DbLocation: "any",
            DisplayLocation: new TaskDisplayLocationDto("AnyLocation"),
            MinLevel: minLevel,
            StartRequirements: [],
            RequiredSide: "any",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            Links: (prereqIds ?? []).Select(static id => new TaskLinkDto(TaskLinkKinds.Prerequisite, id, [4])).ToArray(),
            Status: 0,
            ObjectiveRootCount: 0,
            ObjectiveLeafCount: 0,
            Objectives: [],
            FailObjectives: [],
            FailRules: []);

    private static TaskBranchDto CreateSimpleTreeTask(string taskId, IReadOnlyList<TaskLinkDtoV2> unlockedBy)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            Title: taskId,
            TraderId: PraporId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteTaskIds: unlockedBy.Select(static l => l.SourceTaskId).ToArray(),
            StartRequirements: [],
            StartingItems: [],
            Rewards: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: unlockedBy,
            LinkedOtherTraderTasks: [],
            Objectives: [],
            FailConditions: [],
            FailRules: []);
}
