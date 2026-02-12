using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.RendererTests;

internal static class SnapshotFixtures
{
    public static QuestTreeIndexResponseDto EmptySnapshot()
    {
        return new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(0, 0, 0, 0),
            Traders: Array.Empty<QuestTreeTraderDto>());
    }

    public static NyxsQuestTracker.Server.Indexing.QuestIndexProvider.IndexBuildStateSnapshot IdleState()
    {
        return new NyxsQuestTracker.Server.Indexing.QuestIndexProvider.IndexBuildStateSnapshot(
            State: "Idle",
            StartedUtc: null,
            CompletedUtc: null,
            LastError: null);
    }

    // A minimal non-empty fixture to catch structural regressions.
    public static QuestTreeIndexResponseDto TinySnapshot()
    {
        var questId = "quest_test";
        var traderId = "trader_test";

        var objective = new QuestConditionNodeDto(
            ObjectiveId: "obj_test",
            ConditionId: "cond_test",
            RootConditionId: "root_test",
            QuestId: questId,
            Map: null,
            QuestType: "Kill",
            ConditionText: "Eliminate 1 scav",
            RequiredItems: null,
            CompletionState: "NotStarted",

            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());

        var quest = new QuestBranchDto(
            QuestId: questId,
            Title: "Test Quest",
            TraderId: traderId,
            MinLevel: 1,
            RequiredSide: "Any",
            PrerequisiteQuestIds: Array.Empty<string>(),
            Rewards: Array.Empty<QuestRewardDto>(),
            CompletionState: "NotStarted",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: Array.Empty<QuestLinkDtoV2>(),
            UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
            LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
            Objectives: new[] { objective },
            FailConditions: Array.Empty<QuestConditionNodeDto>());

        var trader = new QuestTreeTraderDto(
            TraderId: traderId,
            Name: "Test Trader",
            Quests: new[] { quest });

        return new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, 1, 1, 0),
            Traders: new[] { trader });
    }

    public static QuestTreeIndexResponseDto MultiTraderOrderingSnapshot()
    {
        QuestBranchDto Quest(
            string questId,
            string title,
            string traderId,
            int? minLevel,
            IReadOnlyList<string> prereqs,
            QuestConditionNodeDto[] objectives)
        {
            return new QuestBranchDto(
                QuestId: questId,
                Title: title,
                TraderId: traderId,
                MinLevel: minLevel,
                RequiredSide: "Any",
                PrerequisiteQuestIds: prereqs,
                Rewards: Array.Empty<QuestRewardDto>(),
                CompletionState: "NotStarted",
                AcceptDelaySecondsMin: null,
                AcceptDelaySecondsMax: null,
                LeadsTo: Array.Empty<QuestLinkDtoV2>(),
                UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
                LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
                Objectives: objectives,
                FailConditions: Array.Empty<QuestConditionNodeDto>());
        }

        QuestConditionNodeDto Obj(string questId, string objectiveId, string text, MapRefDto? map)
        {
            return new QuestConditionNodeDto(
                ObjectiveId: objectiveId,
                ConditionId: objectiveId + "_cond",
                RootConditionId: objectiveId + "_root",
                QuestId: questId,
                Map: map,
                QuestType: "Test",
                ConditionText: text,
                RequiredItems: null,
                CompletionState: "NotStarted",

            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());}

        var praporId = "trader_prapor";
        var skierId = "trader_skier";
        var fenceId = "trader_fence";
        var unknownId = "trader_unknown";

        var qPrapor = Quest(
            questId: "q_prapor_1",
            title: "Debut",
            traderId: praporId,
            minLevel: 1,
            prereqs: Array.Empty<string>(),
            objectives: new[]
            {
                Obj("q_prapor_1", "obj_prapor_1", "Find 2 MP-133 shotguns", new MapRefDto("bigmap", "bigmap", MapSource.RuleBased))
            });

        var qSkier = Quest(
            questId: "q_skier_1",
            title: "Supplier",
            traderId: skierId,
            minLevel: 5,
            prereqs: new[] { "q_prapor_1" },
            objectives: new[]
            {
                Obj("q_skier_1", "obj_skier_1", "Hand over 3 60-round mags", new MapRefDto("factory4_day", "factory4_day", MapSource.RuleBased))
            });

        var qFence = Quest(
            questId: "q_fence_1",
            title: "Fence Intro",
            traderId: fenceId,
            minLevel: null,
            prereqs: Array.Empty<string>(),
            objectives: new[]
            {
                Obj("q_fence_1", "obj_fence_1", "Survive and extract", null)
            });

        var qUnknown = Quest(
            questId: "q_unknown_1",
            title: "Mystery Task",
            traderId: unknownId,
            minLevel: 10,
            prereqs: Array.Empty<string>(),
            objectives: new[]
            {
                Obj("q_unknown_1", "obj_unknown_1", "Do something vague", new MapRefDto("sandbox", "sandbox", MapSource.RuleBased))
            });

        var traders = new[]
        {
            new QuestTreeTraderDto(praporId, "Prapor", new[] { qPrapor }),
            new QuestTreeTraderDto(skierId, "Skier", new[] { qSkier }),
            new QuestTreeTraderDto(fenceId, "Fence", new[] { qFence }),
            new QuestTreeTraderDto(unknownId, null, new[] { qUnknown }),
        };

        return new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(4, 4, 4, 0),
            Traders: traders);
    }

    public static QuestTreeIndexResponseDto MapEdgeCasesSnapshot()
    {
        QuestConditionNodeDto Obj(string questId, string objectiveId, MapRefDto? map, string? type, string? text)
        {
            return new QuestConditionNodeDto(
                ObjectiveId: objectiveId,
                ConditionId: objectiveId + "_cond",
                RootConditionId: objectiveId + "_root",
                QuestId: questId,
                Map: map,
                QuestType: type,
                ConditionText: text,
                RequiredItems: null,
                CompletionState: "NotStarted",

            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());}

        QuestBranchDto Quest(string questId, string title, string traderId, QuestConditionNodeDto[] objectives)
        {
            return new QuestBranchDto(
                QuestId: questId,
                Title: title,
                TraderId: traderId,
                MinLevel: 1,
                RequiredSide: "Any",
                PrerequisiteQuestIds: Array.Empty<string>(),
                Rewards: Array.Empty<QuestRewardDto>(),
                CompletionState: "NotStarted",
                AcceptDelaySecondsMin: null,
                AcceptDelaySecondsMax: null,
                LeadsTo: Array.Empty<QuestLinkDtoV2>(),
                UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
                LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
                Objectives: objectives,
                FailConditions: Array.Empty<QuestConditionNodeDto>());
        }

        var mechanicId = "trader_mechanic";

        var q1 = Quest(
            questId: "q_map_1",
            title: "Factory + Unknown",
            traderId: mechanicId,
            objectives: new[]
            {
                Obj("q_map_1", "obj_map_1a", new MapRefDto("factory4_day", "factory4_day", MapSource.RuleBased), "Plant", "Place the item"),
                Obj("q_map_1", "obj_map_1b", null, "Any", "No map provided"),
            });

        var q2 = Quest(
            questId: "q_map_2",
            title: "Ground Zero",
            traderId: mechanicId,
            objectives: new[]
            {
                Obj("q_map_2", "obj_map_2a", new MapRefDto("sandbox", "sandbox", MapSource.RuleBased), "Visit", "Go to Ground Zero"),
                Obj("q_map_2", "obj_map_2b", new MapRefDto("sandbox_high", "sandbox_high", MapSource.RuleBased), "Visit", "Go to Ground Zero (High)"),
            });

        var trader = new QuestTreeTraderDto(mechanicId, "Mechanic", new[] { q1, q2 });

        return new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, 2, 4, 0),
            Traders: new[] { trader });
    }

    public static QuestTreeIndexResponseDto ItemsAnyOfSnapshot()
    {
        QuestItemRequirementDto AnyOf(string[] tpls, string[] labels, int quantity, bool foundInRaid)
        {
            return new QuestItemRequirementDto(
                TargetItemTpls: tpls,
                TargetItemLabels: labels,
                Quantity: quantity,
                FoundInRaid: foundInRaid,
                TargetMatch: "AnyOf");
        }

        QuestItemRequirementDto Exact(string tpl, string label, int quantity, bool foundInRaid)
        {
            return new QuestItemRequirementDto(
                TargetItemTpls: new[] { tpl },
                TargetItemLabels: new[] { label },
                Quantity: quantity,
                FoundInRaid: foundInRaid,
                TargetMatch: "Exact");
        }

        QuestConditionNodeDto Obj(string questId, string objectiveId, string text, IReadOnlyList<QuestItemRequirementDto>? reqs)
        {
            return new QuestConditionNodeDto(
                ObjectiveId: objectiveId,
                ConditionId: objectiveId + "_cond",
                RootConditionId: objectiveId + "_root",
                QuestId: questId,
                Map: null,
                QuestType: "Item",
                ConditionText: text,
                RequiredItems: reqs,
                CompletionState: "NotStarted",

            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());}

        QuestBranchDto Quest(string questId, string title, string traderId, QuestConditionNodeDto[] objectives)
        {
            return new QuestBranchDto(
                QuestId: questId,
                Title: title,
                TraderId: traderId,
                MinLevel: 1,
                RequiredSide: "Any",
                PrerequisiteQuestIds: Array.Empty<string>(),
                Rewards: Array.Empty<QuestRewardDto>(),
                CompletionState: "NotStarted",
                AcceptDelaySecondsMin: null,
                AcceptDelaySecondsMax: null,
                LeadsTo: Array.Empty<QuestLinkDtoV2>(),
                UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
                LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
                Objectives: objectives,
                FailConditions: Array.Empty<QuestConditionNodeDto>());
        }

        var therapistId = "trader_therapist";

        var q = Quest(
            questId: "q_items_anyof",
            title: "Supply Plans",
            traderId: therapistId,
            objectives: new[]
            {
                Obj(
                    "q_items_anyof",
                    "obj_items_anyof_a",
                    "Hand over meds",
                    new QuestItemRequirementDto[]
                    {
                        AnyOf(
                            tpls: new[] { "tpl_analgin", "tpl_ibuprofen", "tpl_afak" },
                            labels: new[]
                            {
                                "Analgin painkillers",
                                "Ibuprofen painkillers",
                                "AFAK tactical individual first aid kit"
                            },
                            quantity: 2,
                            foundInRaid: true),
                        Exact(
                            tpl: "tpl_car",
                            label: "Car battery",
                            quantity: 1,
                            foundInRaid: false),
                    })
            });

        var trader = new QuestTreeTraderDto(therapistId, "Therapist", new[] { q });

        return new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, 1, 1, 0),
            Traders: new[] { trader });
    }

    public static QuestTreeIndexResponseDto GlobalGraphDeepSnapshot()
    {
        QuestConditionNodeDto Obj(string questId, string objectiveId, string? mapId, string? mapName, string text)
        {
            return new QuestConditionNodeDto(
                ObjectiveId: objectiveId,
                ConditionId: objectiveId + "_cond",
                RootConditionId: objectiveId + "_root",
                QuestId: questId,
                Map: mapId is null ? null : new MapRefDto(mapId, mapName, MapSource.RuleBased),
                QuestType: "Any",
                ConditionText: text,
                RequiredItems: null,
                CompletionState: "NotStarted",

            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());}

        QuestBranchDto Quest(
            string questId,
            string title,
            string traderId,
            string requiredSide,
            int? minLevel,
            IReadOnlyList<string> prereqs,
            QuestConditionNodeDto[] objectives)
        {
            return new QuestBranchDto(
                QuestId: questId,
                Title: title,
                TraderId: traderId,
                MinLevel: minLevel,
                RequiredSide: requiredSide,
                PrerequisiteQuestIds: prereqs,
                Rewards: Array.Empty<QuestRewardDto>(),
                CompletionState: "NotStarted",
                AcceptDelaySecondsMin: null,
                AcceptDelaySecondsMax: null,
                LeadsTo: Array.Empty<QuestLinkDtoV2>(),
                UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
                LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
                Objectives: objectives,
                FailConditions: Array.Empty<QuestConditionNodeDto>());
        }

        var praporId = "trader_prapor";
        var peacekeeperId = "trader_peacekeeper";

        var chainA1 = Quest(
            questId: "q_chain_a1",
            title: "Chain A1",
            traderId: praporId,
            requiredSide: "Any",
            minLevel: 1,
            prereqs: Array.Empty<string>(),
            objectives: new[] { Obj("q_chain_a1", "obj_chain_a1", "bigmap", "bigmap", "Start the chain") });

        var chainA2 = Quest(
            questId: "q_chain_a2",
            title: "Chain A2",
            traderId: praporId,
            requiredSide: "Any",
            minLevel: 2,
            prereqs: new[] { "q_chain_a1" },
            objectives: new[] { Obj("q_chain_a2", "obj_chain_a2", "woods", "woods", "Continue the chain") });

        var chainA3 = Quest(
            questId: "q_chain_a3",
            title: "Chain A3",
            traderId: peacekeeperId,
            requiredSide: "Any",
            minLevel: 3,
            prereqs: new[] { "q_chain_a2" },
            objectives: new[] { Obj("q_chain_a3", "obj_chain_a3", "shoreline", "shoreline", "Cross-trader continuation") });

        // Special-case quest collector id (renderer displays a heavy prereq list popup).
        var collectorId = "5c51aac186f77432ea65c552";
        var collector = Quest(
            questId: collectorId,
            title: "The Collector",
            traderId: peacekeeperId,
            requiredSide: "Any",
            minLevel: 55,
            prereqs: new[]
            {
                "q_chain_a1",
                "q_chain_a2",
                "q_chain_a3",
                "q_col_prereq_1",
                "q_col_prereq_2",
                "q_col_prereq_3",
                "q_col_prereq_4",
                "q_col_prereq_5",
                "q_col_prereq_6",
            },
            objectives: new[] { Obj(collectorId, "obj_collector", "laboratory", "laboratory", "Hand over all items") });

        var prereq1 = Quest(
            questId: "q_col_prereq_1",
            title: "Collector Prereq 1",
            traderId: praporId,
            requiredSide: "Any",
            minLevel: 10,
            prereqs: Array.Empty<string>(),
            objectives: new[] { Obj("q_col_prereq_1", "obj_col_prereq_1", null, null, "Prereq objective 1") });

        var prereq2 = Quest(
            questId: "q_col_prereq_2",
            title: "Collector Prereq 2",
            traderId: praporId,
            requiredSide: "Any",
            minLevel: 11,
            prereqs: new[] { "q_col_prereq_1" },
            objectives: new[] { Obj("q_col_prereq_2", "obj_col_prereq_2", null, null, "Prereq objective 2") });

        var prereq3 = Quest(
            questId: "q_col_prereq_3",
            title: "Collector Prereq 3",
            traderId: praporId,
            requiredSide: "Any",
            minLevel: 12,
            prereqs: new[] { "q_col_prereq_2" },
            objectives: new[] { Obj("q_col_prereq_3", "obj_col_prereq_3", null, null, "Prereq objective 3") });

        var prereq4 = Quest(
            questId: "q_col_prereq_4",
            title: "Collector Prereq 4",
            traderId: peacekeeperId,
            requiredSide: "Any",
            minLevel: 13,
            prereqs: new[] { "q_col_prereq_3" },
            objectives: new[] { Obj("q_col_prereq_4", "obj_col_prereq_4", null, null, "Prereq objective 4") });

        var prereq5 = Quest(
            questId: "q_col_prereq_5",
            title: "Collector Prereq 5",
            traderId: peacekeeperId,
            requiredSide: "Any",
            minLevel: 14,
            prereqs: new[] { "q_col_prereq_4" },
            objectives: new[] { Obj("q_col_prereq_5", "obj_col_prereq_5", null, null, "Prereq objective 5") });

        var prereq6 = Quest(
            questId: "q_col_prereq_6",
            title: "Collector Prereq 6",
            traderId: peacekeeperId,
            requiredSide: "Any",
            minLevel: 15,
            prereqs: new[] { "q_col_prereq_5" },
            objectives: new[] { Obj("q_col_prereq_6", "obj_col_prereq_6", null, null, "Prereq objective 6") });

        var prapor = new QuestTreeTraderDto(praporId, "Prapor", new[]
        {
            chainA1,
            chainA2,
            prereq1,
            prereq2,
            prereq3,
        });

        var peacekeeper = new QuestTreeTraderDto(peacekeeperId, "Peacekeeper", new[]
        {
            chainA3,
            prereq4,
            prereq5,
            prereq6,
            collector,
        });

        return new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(2, 10, 10, 0),
            Traders: new[] { prapor, peacekeeper });
    }
}
