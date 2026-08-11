using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardInitialLoadTests
{
    [Theory]
    [InlineData("map")]
    [InlineData("trader")]
    [InlineData("name")]
    public void TableViewStartsGatedAndRendersStatusSurface(string view)
    {
        var writer = new HtmlWriter();

        QuestBoardLayoutRenderer.RenderDocumentStart(writer, CreateContext(view));

        var html = writer.ToString();
        Assert.Contains("<body class=\"test-body qb-prehide\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"qbInitialLoad\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"qbInitialLoadMessage\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"qbInitialLoadRetry\" hidden", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("progress")]
    [InlineData("globalgraph")]
    [InlineData("settings")]
    public void NonTableViewDoesNotRenderStatusGate(string view)
    {
        var writer = new HtmlWriter();

        QuestBoardLayoutRenderer.RenderDocumentStart(writer, CreateContext(view));

        var html = writer.ToString();
        Assert.DoesNotContain("qb-prehide", html, StringComparison.Ordinal);
        Assert.DoesNotContain("qbInitialLoad", html, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveStateRevealsTableOnlyAfterStatusAndVisibilityAreApplied()
    {
        var script = QuestBoardLiveStateScript.Value;
        var statusAssignment = script.IndexOf("lastQuestStatusById=qst;", StringComparison.Ordinal);
        var visibilityPass = script.IndexOf(
            "applyQuestVisibility(); applyProgressQuestStats();",
            statusAssignment,
            StringComparison.Ordinal);
        var revealCall = script.IndexOf("revealInitialTableView();", visibilityPass, StringComparison.Ordinal);

        Assert.True(statusAssignment >= 0, "The full status payload must populate the quest status map.");
        Assert.True(visibilityPass > statusAssignment, "Visibility must run after status maps are populated.");
        Assert.True(revealCall > visibilityPass, "The table must reveal only after visibility and pane state are applied.");
        Assert.Contains("window.requestAnimationFrame(reveal)", script, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "if(document.body){ document.body.classList.remove('qb-prehide'); }",
            script,
            StringComparison.Ordinal);
    }

    [Fact]
    public void LiveStateKeepsGateAndOffersRetryWhenInitialStatusFails()
    {
        var script = QuestBoardLiveStateScript.Value;

        Assert.Contains("showInitialLoadError('The server returned HTTP '", script, StringComparison.Ordinal);
        Assert.Contains("showInitialLoadError('The quest status response could not be loaded.", script, StringComparison.Ordinal);
        Assert.Contains("retry.hidden=false", script, StringComparison.Ordinal);
        Assert.Contains("retry.addEventListener('click'", script, StringComparison.Ordinal);
        Assert.Contains("setInitialLoadPending(); schedule(0);", script, StringComparison.Ordinal);
    }

    private static RenderContext CreateContext(string view)
    {
        var selection = QuestBoardViewSelection.Parse(view, null);
        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: "test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);

        return RenderContext.ForQuestBoardPage(
            bodyClass: "test-body",
            flags: new RenderContext.RenderFlags(false, false, false, false),
            hideCompleted: true,
            hideLocked: true,
            snapshot: snapshot,
            allRows: Array.Empty<Row>(),
            rows: Array.Empty<Row>(),
            viewSelection: selection,
            trader: null,
            map: null,
            traderIds: Array.Empty<string>(),
            traderNameById: new Dictionary<string, string>(),
            mapIds: Array.Empty<string>(),
            hasUnresolvedMapBucket: false,
            mapDisplayName: static _ => "Unknown",
            globalLocaleValue: static _ => null,
            isSpecialItemTpl: static _ => false,
            traderAvatarById: new Dictionary<string, string>());
    }
}
