using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardProgressPresentationTests
{
    [Fact]
    public void TraderCardsLinkToTheTraderViewAndUseCompactLoyaltyLabels()
    {
        var context = CreateContext("quests");
        var html = new StringBuilder();

        QuestBoardProgressQuestsViewRenderer.Render(html, context);
        var rendered = html.ToString();

        Assert.Contains(
            "href=\"/questboard/?view=trader&amp;trader=ragman&amp;hideCompleted=1&amp;hideLocked=0\"",
            rendered,
            StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Open Ragman quests\"", rendered, StringComparison.Ordinal);
        Assert.Contains(">LL—</span>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Loyalty Level:", rendered, StringComparison.Ordinal);
        Assert.Contains("lvl===1?'I':lvl===2?'II':lvl===3?'III'", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains("el.textContent=isMax?'♛':roman?'LL'+roman:'LL—'", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void SkillsUseSelectableSummaryCardsAndOneDetailedRequirementsTable()
    {
        var html = new StringBuilder();

        QuestBoardProgressSkillsViewRenderer.Render(html);

        Assert.Contains("class=\"qbSkillsCards\" role=\"listbox\"", html.ToString(), StringComparison.Ordinal);
        Assert.Contains("class=\"qbSkillsInfo\"", html.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("qbSkillsListHeader", html.ToString(), StringComparison.Ordinal);
        Assert.Contains("class=\"qbSkillsCard", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains("class=\"qbSkillsSummaryGrid\"", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains("<th>Required</th><th>Current progress</th>", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains("Related quests", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Progress toward the next skill level", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        var retiredLabel = string.Concat("quest ", "gate");
        Assert.DoesNotContain(retiredLabel, QuestBoardLiveStateScript.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HideoutUsesAreaCardsAndAFlatUpgradeRequirementsTable()
    {
        var html = new StringBuilder();

        QuestBoardProgressHideoutViewRenderer.Render(html, CreateContext("hideout"));

        Assert.Contains("class=\"qbHideoutAreaGrid\" role=\"listbox\"", html.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("qbHideoutListHeader", html.ToString(), StringComparison.Ordinal);
        Assert.Contains("class=\"qbHideoutAreaCard", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains("qbHideoutRequirementTable", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains("<th>Upgrade</th><th>Progress</th><th>Requirement</th>", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>Type</th>", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Current station progress", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("qbHideoutStageList", QuestBoardLiveStateScript.Value, StringComparison.Ordinal);
        Assert.Contains(".qbHideoutAreaCard { min-width: 0; overflow: hidden;", QuestBoardPageCss.Css, StringComparison.Ordinal);
        Assert.Contains(".qbHideoutBar { box-sizing: border-box; width: 100%; min-width: 0;", QuestBoardPageCss.Css, StringComparison.Ordinal);
    }

    private static RenderContext CreateContext(string progressTab)
    {
        var quest = new QuestBranchDto(
            QuestId: "ragman-quest",
            QuestName: "Ragman quest",
            Title: "Ragman quest",
            TraderId: "ragman",
            MinLevel: 1,
            RequiredSide: "Any",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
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
        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: "presentation",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, 1, 0, 0),
            Traders: [new QuestTreeTraderDto("ragman", "Ragman", [quest])]);

        return RenderContext.ForQuestBoardPage(
            bodyClass: "view-progress",
            flags: new RenderContext.RenderFlags(false, false, false, false),
            hideCompleted: true,
            hideLocked: false,
            snapshot: snapshot,
            allRows: Array.Empty<Row>(),
            rows: Array.Empty<Row>(),
            viewSelection: QuestBoardViewSelection.Parse("progress", progressTab),
            trader: null,
            map: null,
            traderIds: ["ragman"],
            traderNameById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["ragman"] = "Ragman" },
            mapIds: Array.Empty<string>(),
            hasUnresolvedMapBucket: false,
            mapDisplayName: static value => value,
            globalLocaleValue: static _ => null,
            isSpecialItemTpl: static _ => false,
            traderAvatarById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }
}
