using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardMapRaidPrepTests
{
    [Fact]
    public void ConcreteRaidMapRendersRaidPrepSummaryWithGroupedItemsAndConstraints()
    {
        var customsMap = new MapRefDto("bigmap", "Customs", MapSource.LocationId);
        var trader = new QuestTreeTraderDto("54cb50c76803fa8b248b4571", "Prapor", []);

        var plantObj = new QuestConditionNodeDto(
            ObjectiveId: "o1",
            ConditionId: "c1",
            RootConditionId: "c1",
            QuestId: "5967379186f77463860dadd6",
            Map: customsMap,
            QuestType: "PlaceBeacon",
            TargetQuestId: null,
            ConditionText: "Mark the <fuel> tanker with MS2000 Marker",
            RequiredCount: 1,
            RequiredItems:
            [
                new QuestItemRequirementDto(["tpl-marker"], ["MS2000 Marker"], 1, FoundInRaid: false, TargetMatch: "Exact")
            ],
            CompletionState: "Unknown",
            ConditionIndex: 0,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

        var findObj = new QuestConditionNodeDto(
            ObjectiveId: "o2",
            ConditionId: "c2",
            RootConditionId: "c2",
            QuestId: "5967379186f77463860dadd6",
            Map: customsMap,
            QuestType: "FindItem",
            TargetQuestId: null,
            ConditionText: "Use Dorm room 206 key to grab folder",
            RequiredCount: 2,
            RequiredItems:
            [
                new QuestItemRequirementDto(["tpl-salewa"], ["Salewa"], 2, FoundInRaid: true, TargetMatch: "Exact")
            ],
            CompletionState: "Unknown",
            ConditionIndex: 1,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

        var quest = new QuestBranchDto(
            QuestId: "5967379186f77463860dadd6",
            QuestName: "Customs <Prep>",
            Title: "Customs <Prep>",
            TraderId: trader.TraderId,
            MinLevel: 3,
            RequiredSide: "any",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: [plantObj, findObj],
            FailConditions: [],
            FailRules: []);

        var rows = new List<Row>
        {
            new(trader, quest, plantObj, 0, 0, "1", false, false, false, 0, [], []),
            new(trader, quest, findObj, 1, 0, "2", false, false, false, 0, [], []),
        };

        var sb = new StringBuilder();
        QuestBoardByMapViewRenderer.Render(sb, rows, rows, selectedMapFilter: "bigmap");
        var html = sb.ToString();

        Assert.Contains("data-qb-raid-prep='1'", html, StringComparison.Ordinal);
        Assert.Contains("Raid Prep: Customs", html, StringComparison.Ordinal);
        Assert.Contains("Bring / Plant", html, StringComparison.Ordinal);
        Assert.Contains("MS2000 Marker", html, StringComparison.Ordinal);
        Assert.Contains("Find / Hand Over", html, StringComparison.Ordinal);
        Assert.Contains("2x</span> <span class='qbRaidPrepLabel'>Salewa</span> <span class='qbRaidPrepBadge'>FiR</span>", html, StringComparison.Ordinal);
        Assert.Contains("Keys &amp; Gear", html, StringComparison.Ordinal);
        Assert.Contains("Customs &lt;Prep&gt;", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("any")]
    [InlineData(MapConstants.AnyLocationId)]
    [InlineData(MapConstants.SkillId)]
    [InlineData(MapConstants.NoMapId)]
    public void NonConcreteOrUnfilteredMapOmitsRaidPrepSummary(string? selectedMap)
    {
        var customsMap = new MapRefDto("bigmap", "Customs", MapSource.LocationId);
        var trader = new QuestTreeTraderDto("54cb50c76803fa8b248b4571", "Prapor", []);
        var obj = new QuestConditionNodeDto(
            ObjectiveId: "o1",
            ConditionId: "c1",
            RootConditionId: "c1",
            QuestId: "5967379186f77463860dadd6",
            Map: customsMap,
            QuestType: "PlaceBeacon",
            TargetQuestId: null,
            ConditionText: "Place marker",
            RequiredCount: 1,
            RequiredItems: null,
            CompletionState: "Unknown",
            ConditionIndex: 0,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

        var quest = new QuestBranchDto(
            QuestId: "5967379186f77463860dadd6",
            QuestName: "Customs Task",
            Title: "Customs Task",
            TraderId: trader.TraderId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: [obj],
            FailConditions: [],
            FailRules: []);

        var rows = new List<Row> { new(trader, quest, obj, 0, 0, "1", false, false, false, 0, [], []) };
        var sb = new StringBuilder();
        QuestBoardByMapViewRenderer.Render(sb, rows, rows, selectedMap);

        Assert.DoesNotContain("data-qb-raid-prep='1'", sb.ToString(), StringComparison.Ordinal);
    }
}
