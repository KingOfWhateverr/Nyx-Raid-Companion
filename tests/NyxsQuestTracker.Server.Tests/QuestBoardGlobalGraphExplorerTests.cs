using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardGlobalGraphExplorerTests
{
    [Fact]
    public void RendererStacksFocusedControlsBeforeTheGraphWithoutAnOverviewHeader()
    {
        var snapshot = CreateSnapshot();
        var html = new StringBuilder();

        QuestBoardGlobalGraphViewRenderer.Render(html, snapshot);

        var rendered = html.ToString();
        Assert.Contains("<section class=\"qbGraphExplorer\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Quest explorer", rendered, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Trace unlock paths by trader", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbGraphOverview", rendered, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Prapor, 1 quest\"", rendered, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Therapist, 1 quest\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-trader-context=\"1\" aria-live", rendered, StringComparison.Ordinal);
        Assert.Contains("id='qbQuestGraphViewport' role='region' tabindex='0'", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-trader-key='prapor'", rendered, StringComparison.Ordinal);
        Assert.Contains("aria-label='First Steps, Lv 1+'", rendered, StringComparison.Ordinal);

        Assert.Contains("id=\"qbToggleCollectorEdges\"", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbToggleNetworkProviderEdges\"", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbToggleCrossTraderEdges\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-graph-center-selection=\"1\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-graph-inspector-toggle=\"1\"", rendered, StringComparison.Ordinal);
        Assert.Contains("Main progression", rendered, StringComparison.Ordinal);
        Assert.Contains("Related / cross-trader", rendered, StringComparison.Ordinal);

        var traderFocusIndex = rendered.IndexOf("qbTraderNav", StringComparison.Ordinal);
        var connectionsIndex = rendered.IndexOf("qbGraphControls", StringComparison.Ordinal);
        var legendIndex = rendered.IndexOf("qbGraphLegend", StringComparison.Ordinal);
        var graphIndex = rendered.IndexOf("qbGraphPane", StringComparison.Ordinal);
        Assert.True(traderFocusIndex >= 0);
        Assert.True(connectionsIndex > traderFocusIndex);
        Assert.True(legendIndex > connectionsIndex);
        Assert.True(graphIndex > legendIndex);
    }

    [Fact]
    public void RendererUsesTraderIdsWhenLocalizedDisplayNamesShareACssSlug()
    {
        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: "trader-key-test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(2, 2, 0, 0),
            Traders:
            [
                new QuestTreeTraderDto("custom-a", "Foo Bar", [CreateQuest("first", "First", "custom-a", [])]),
                new QuestTreeTraderDto("custom-b", "Foo-Bar", [CreateQuest("second", "Second", "custom-b", [])])
            ]);
        var html = new StringBuilder();

        QuestBoardGlobalGraphViewRenderer.Render(html, snapshot);

        var rendered = html.ToString();
        Assert.Equal(2, rendered.Split("class=\"graphtrader trader-foo-bar\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("data-qb-trader-nav-target=\"custom-a\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-trader-nav-target=\"custom-b\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-trader-key='custom-a'", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-trader-key='custom-b'", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void GraphScriptRestoresOrChoosesAnActiveQuestAndCentersInsideTheViewport()
    {
        var script = QuestBoardGraphScript.Value;
        var liveStateScript = QuestBoardLiveStateScript.Value;

        Assert.Contains("readValue('selectedQuest')", script, StringComparison.Ordinal);
        Assert.Contains("nav.closest('.qbGraphExplorer')", script, StringComparison.Ordinal);
        Assert.Contains("explorer.querySelector('.qbGraphPane')", script, StringComparison.Ordinal);
        Assert.DoesNotContain("var pane=nav.nextElementSibling", script, StringComparison.Ordinal);
        Assert.Contains("new URLSearchParams(window.location.search).get('quest')", script, StringComparison.Ordinal);
        Assert.Contains(".graphStatusBadge.is-status-active", script, StringComparison.Ordinal);
        Assert.Contains("node.getBBox()", script, StringComparison.Ordinal);
        Assert.Contains("scrollToNode(scroller,active,behavior,true)", script, StringComparison.Ordinal);
        Assert.Contains("node.dispatchEvent(new MouseEvent('click'", script, StringComparison.Ordinal);
        Assert.DoesNotContain("node.click()", script, StringComparison.Ordinal);
        Assert.Contains("data-qb-active-trader-key", script, StringComparison.Ordinal);
        Assert.Contains("if(lastTraderKey===activeTraderKey&&lastTraderIndex===activeIndex) return;", script, StringComparison.Ordinal);
        Assert.Contains("event.key==='Enter'||event.key===' '", script, StringComparison.Ordinal);
        Assert.DoesNotContain("scrollIntoView", script, StringComparison.Ordinal);
        Assert.Contains("if(isGraphPane) return;", liveStateScript, StringComparison.Ordinal);
    }

    [Fact]
    public void GraphSurfacesStayBoundedAndInspectorRemainsAvailableAcrossLayouts()
    {
        var graphCss = QuestBoardGraphCss.Value;
        var responsiveCss = QuestBoardResponsiveCss.Value;

        Assert.Contains("--qb-graph-surface-height: clamp(460px, 62dvh, 660px)", graphCss, StringComparison.Ordinal);
        Assert.Contains("height: var(--qb-graph-surface-height)", graphCss, StringComparison.Ordinal);
        Assert.Contains(".qbGraphInspector { position: sticky", graphCss, StringComparison.Ordinal);
        Assert.Contains(".qbGraphInspector { position: static; height: auto", responsiveCss, StringComparison.Ordinal);
        Assert.DoesNotContain(".qbGraphCanvasCard .graphwrap { height: calc(100dvh", graphCss, StringComparison.Ordinal);
    }

    private static QuestTreeIndexResponseDto CreateSnapshot()
        => new(
            ApiVersion: "1",
            IndexVersion: "graph-test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(2, 2, 1, 0),
            Traders:
            [
                new QuestTreeTraderDto("prapor", "Prapor", [CreateQuest("first", "First Steps", "prapor", [])]),
                new QuestTreeTraderDto("therapist", "Therapist", [CreateQuest("second", "Medical Follow-up", "therapist", ["first"])])
            ]);

    private static QuestBranchDto CreateQuest(
        string questId,
        string title,
        string traderId,
        IReadOnlyList<string> prerequisiteQuestIds)
        => new(
            QuestId: questId,
            QuestName: questId,
            Title: title,
            TraderId: traderId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteQuestIds: prerequisiteQuestIds,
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
            Objectives: [],
            FailConditions: [],
            FailRules: []);
}
