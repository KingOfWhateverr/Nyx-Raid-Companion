using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class GunsmithProgressRendererTests
{
    [Fact]
    public void BuildQuestListOrdersNumberedPartsBeforeAlphabeticalSpecialOrders()
    {
        var snapshot = CreateSnapshot(
            CreateQuest("part-10", "Gunsmith - Part 10"),
            CreateQuest("special-z", "Gunsmith - Special Order"),
            CreateQuest("other", "The Tarkov Shooter - Part 1"),
            CreateQuest("part-2", "Gunsmith - Part 2"),
            CreateQuest("special-a", "Gunsmith - Old Friends Request"));

        var quests = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(snapshot, static _ => null);

        Assert.Equal(
            ["part-2", "part-10", "special-a", "special-z"],
            quests.Select(static quest => quest.Quest.QuestId));
        Assert.Equal([2, 10, null, null], quests.Select(static quest => quest.PartNumber));
    }

    [Fact]
    public void BuildQuestListUsesLocalizedTitleAndFlattensLeafObjectives()
    {
        var leaf = CreateObjective("leaf-objective", "leaf-condition", "Install the requested parts");
        var root = CreateObjective("root-objective", "root-condition", null, [leaf]);
        var snapshot = CreateSnapshot(CreateQuest("localized", "Internal quest name", [root]));

        var quests = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(
            snapshot,
            key => key == "localized name" ? "Gunsmith - Part 3" : null);

        var quest = Assert.Single(quests);
        Assert.Equal(3, quest.PartNumber);
        var objective = Assert.Single(quest.Objectives);
        Assert.Equal("leaf-objective", objective.ObjectiveId);
        Assert.Equal("Install the requested parts", objective.ConditionText);
    }

    private static QuestTreeIndexResponseDto CreateSnapshot(params QuestBranchDto[] quests)
    {
        return new QuestTreeIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: "test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, quests.Length, 0, 0),
            Traders: [new QuestTreeTraderDto("mechanic", "Mechanic", quests)]);
    }

    private static QuestBranchDto CreateQuest(
        string questId,
        string title,
        IReadOnlyList<QuestConditionNodeDto>? objectives = null)
    {
        return new QuestBranchDto(
            QuestId: questId,
            QuestName: title,
            Title: title,
            TraderId: "mechanic",
            MinLevel: 1,
            RequiredSide: "Pmc",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Success",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: objectives ?? [],
            FailConditions: [],
            FailRules: []);
    }

    private static QuestConditionNodeDto CreateObjective(
        string objectiveId,
        string conditionId,
        string? conditionText,
        List<QuestConditionNodeDto>? children = null)
    {
        return new QuestConditionNodeDto(
            ObjectiveId: objectiveId,
            ConditionId: conditionId,
            RootConditionId: conditionId,
            QuestId: "localized",
            Map: null,
            QuestType: null,
            TargetQuestId: null,
            ConditionText: conditionText,
            RequiredCount: null,
            RequiredItems: null,
            CompletionState: "Success",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: children ?? []);
    }
}
