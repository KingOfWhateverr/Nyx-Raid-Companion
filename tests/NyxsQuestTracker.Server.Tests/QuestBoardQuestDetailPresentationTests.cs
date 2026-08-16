using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardQuestDetailPresentationTests
{
    [Fact]
    public void DetailInlinesStatusMetadataAndOmitsEmptyFailConditions()
    {
        var detail = CreateDetail(failRules: []);
        var html = new StringBuilder();

        QuestBoardQuestDetailRenderer.AppendQuestDetail(
            html,
            static value => value ?? string.Empty,
            static value => value,
            Labels,
            detail,
            isActive: true);

        var rendered = html.ToString();
        Assert.Contains("qbQuestPaneDetailHeadingLine", rendered, StringComparison.Ordinal);
        Assert.Contains("qbQuestPaneDetailMeta qbQuestPaneDetailMetaInline", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Fail Conditions", rendered, StringComparison.Ordinal);
        Assert.Contains("view=tree&amp;quest=prerequisite", rendered, StringComparison.Ordinal);
        Assert.Contains("view=tree&amp;quest=unlocked", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void DetailOmitsThePrerequisiteSectionWhenThereAreNoPrerequisites()
    {
        var detail = CreateDetail(failRules: []) with { Prerequisites = [] };
        var html = new StringBuilder();

        QuestBoardQuestDetailRenderer.AppendQuestDetail(
            html,
            static value => value ?? string.Empty,
            static value => value,
            Labels,
            detail,
            isActive: true);

        var rendered = html.ToString();
        Assert.DoesNotContain("Prerequisites", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbQuestPaneDetailColumnsSingle", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("(None)", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void FailConditionUsesOneInlineOrangeTriggerAndLinksItsQuestReference()
    {
        var detail = CreateDetail(
            [new QuestBoardFailRuleGroupModel(
                [new QuestBoardFailRuleModel(
                    "KILL",
                    "FAILS QUEST",
                    "Fail if Delivery from the Past is completed.",
                    null,
                    "delivery",
                    "Delivery from the Past")])]);
        var html = new StringBuilder();

        QuestBoardQuestDetailRenderer.AppendQuestDetail(
            html,
            static value => value ?? string.Empty,
            static value => value,
            Labels,
            detail,
            isActive: true);

        var rendered = html.ToString();
        Assert.Contains("qbQuestPaneFailConditionsWrap", rendered, StringComparison.Ordinal);
        Assert.Contains("qbQuestPaneFailBadgeTrigger'>KILL</span><span class='qbQuestPaneFailRulePrimary'>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbQuestPaneFailBadgeEffect", rendered, StringComparison.Ordinal);
        Assert.Contains("view=tree&amp;quest=delivery", rendered, StringComparison.Ordinal);
        Assert.Contains(">Delivery from the Past</a>", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void PrerequisiteLabelsOmitTheLevelAlreadyShownInTheQuestHeader()
    {
        var prerequisite = CreateQuest("prior", []);
        var quest = CreateQuest(
            "quest",
            [
                new QuestStartRequirementDto("Level", Value: 15),
                new QuestStartRequirementDto("Quest", QuestId: prerequisite.QuestId),
            ]);
        var questById = new Dictionary<string, QuestBranchDto>(StringComparer.OrdinalIgnoreCase)
        {
            [quest.QuestId] = quest,
            [prerequisite.QuestId] = prerequisite,
        };

        var labels = QuestPrerequisiteDisplayBuilder.ResolvePrerequisiteLabels(quest, questById, static _ => null);

        var label = Assert.Single(labels);
        Assert.Equal("prior", label.Label);
        Assert.Equal("prior", label.QuestId);

        var levelOnly = quest with { StartRequirements = [new QuestStartRequirementDto("Level", Value: 15)] };
        Assert.Empty(QuestPrerequisiteDisplayBuilder.ResolvePrerequisiteLabels(levelOnly, questById, static _ => null));
    }

    private static readonly QuestPaneSectionLabelsModel Labels = new(
        "Prerequisites",
        "Fail Conditions",
        "Initial equipment",
        "Rewards",
        "{0}/{1}");

    private static QuestBoardQuestDetailModel CreateDetail(
        System.Collections.Generic.IReadOnlyList<QuestBoardFailRuleGroupModel> failRules)
        => new(
            PaneKey: "quest",
            QuestId: "quest",
            Title: "Test quest",
            TraderName: "Prapor",
            MinLevel: 5,
            IsEventQuest: false,
            StartDelay: null,
            Prerequisites: [new QuestReferenceDisplayModel("Prior quest", "prerequisite")],
            FailRuleGroups: failRules,
            StartingItems: [],
            Objectives: [],
            ObjectiveProgressSummary: "0 / 0 complete",
            RewardGroups:
            [
                new QuestRewardDisplayGroupModel(
                    null,
                    [new QuestRewardDisplayModel(QuestRewardPresentationKind.QuestUnlock, "QUEST", string.Empty, "Unlocked quest", "unlocked")])
            ],
            StatusQuestIds: ["quest"]);

    private static QuestBranchDto CreateQuest(string questId, IReadOnlyList<QuestStartRequirementDto> startRequirements)
        => new(
            QuestId: questId,
            QuestName: questId,
            Title: questId,
            TraderId: "trader",
            MinLevel: 15,
            RequiredSide: "Any",
            PrerequisiteQuestIds: [],
            StartRequirements: startRequirements,
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "AvailableForStart",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: [],
            FailConditions: [],
            FailRules: []);
}
