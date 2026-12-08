using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestSourceClassifierTests
{
    [Fact]
    public void ClassifiesVanillaVsModdedQuestsByTraderAndIdShape()
    {
        var vanilla = QuestSourceClassifier.Classify("5967379186f77463860dadd6", "54cb50c76803fa8b248b4571");
        Assert.False(vanilla.IsModded);
        Assert.Equal("vanilla_heuristic", vanilla.Reason);

        var customTrader = QuestSourceClassifier.Classify("5967379186f77463860dadd6", "custom_mod_trader_01");
        Assert.True(customTrader.IsModded);
        Assert.Equal("custom_trader", customTrader.Reason);

        var nonMongoQuest = QuestSourceClassifier.Classify("mod_quest_alpha", "54cb50c76803fa8b248b4571");
        Assert.True(nonMongoQuest.IsModded);
        Assert.Equal("non_standard_id", nonMongoQuest.Reason);
    }

    [Fact]
    public void RenderersEmitModdedBadgeAndAttributeForModdedQuests()
    {
        var trader = new QuestTreeTraderDto("custom_trader", "Custom Trader", []);
        var obj = new QuestConditionNodeDto(
            ObjectiveId: "o1",
            ConditionId: "c1",
            RootConditionId: "c1",
            QuestId: "mod_quest_1",
            Map: new MapRefDto("bigmap", "Customs", MapSource.LocationId),
            QuestType: "Kills",
            TargetQuestId: null,
            ConditionText: "Eliminate scavs",
            RequiredCount: 3,
            RequiredItems: null,
            CompletionState: "Unknown",
            ConditionIndex: 0,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

        var moddedQuest = new QuestBranchDto(
            QuestId: "mod_quest_1",
            QuestName: "Modded Quest",
            Title: "Modded Quest",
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
            FailRules: [],
            IsModded: true);

        var rows = new List<Row> { new(trader, moddedQuest, obj, 0, 0, "1", false, false, false, 0, [], []) };

        var mapHtml = new StringBuilder();
        QuestBoardByMapViewRenderer.Render(mapHtml, rows, rows, null);
        Assert.Contains("data-qb-modded='1'", mapHtml.ToString(), StringComparison.Ordinal);
        Assert.Contains("<span class='qbModdedTag'>Modded</span>", mapHtml.ToString(), StringComparison.Ordinal);

        var traderHtml = new StringBuilder();
        QuestBoardByTraderViewRenderer.Render(traderHtml, rows);
        Assert.Contains("data-qb-modded='1'", traderHtml.ToString(), StringComparison.Ordinal);
        Assert.Contains("<span class='qbModdedTag'>Modded</span>", traderHtml.ToString(), StringComparison.Ordinal);

        var nameHtml = new StringBuilder();
        QuestBoardByNameViewRenderer.Render(nameHtml, rows);
        Assert.Contains("data-qb-modded=\"1\"", nameHtml.ToString(), StringComparison.Ordinal);
        Assert.Contains("<span class=\"qbModdedTag\">Modded</span>", nameHtml.ToString(), StringComparison.Ordinal);
    }
}
